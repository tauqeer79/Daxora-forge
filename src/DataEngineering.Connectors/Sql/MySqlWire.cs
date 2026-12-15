using System.Net.Security;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Text;

namespace DataEngineering.Connectors.Sql;

/// <summary>
/// The parts of the MySQL client/server protocol change capture needs, written directly (no driver exposes the
/// replication stream): handshake with TLS, mysql_native_password and caching_sha2_password sign-in (full authentication
/// over TLS, or with the server's RSA key when TLS is off), simple text queries, and the binlog dump.
/// </summary>
public sealed class MySqlWire : IAsyncDisposable
{
    private const uint LongPassword = 1, Protocol41 = 0x200, Ssl = 0x800, Transactions = 0x2000, SecureConnection = 0x8000,
        PluginAuth = 0x80000, PluginAuthLenencData = 0x200000, MultiResults = 0x20000;
    private const int MaxPayload = 0xFFFFFF;

    private readonly TcpClient _tcp;
    private Stream _stream;
    private byte _seq;
    public string ServerVersion { get; private set; } = "";
    public bool Encrypted { get; private set; }

    private MySqlWire(TcpClient tcp) { _tcp = tcp; _stream = tcp.GetStream(); }

    /// <summary>SSL modes as MySqlConnector names them: None, Preferred (TLS when offered), Required (TLS, any certificate), VerifyFull (TLS, trusted certificate for the host).</summary>
    public static async Task<MySqlWire> ConnectAsync(string host, int port, string user, string? password, string sslMode, TimeSpan timeout, CancellationToken ct)
    {
        var tcp = new TcpClient { NoDelay = true };
        using (var t = CancellationTokenSource.CreateLinkedTokenSource(ct))
        {
            t.CancelAfter(timeout);
            try { await tcp.ConnectAsync(host, port, t.Token); }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { tcp.Dispose(); throw new TimeoutException($"MySQL at {host}:{port} did not answer within {timeout.TotalSeconds:0} s."); }
        }
        var w = new MySqlWire(tcp);
        try { await w.HandshakeAsync(host, user, password ?? "", sslMode, ct); return w; }
        catch { await w.DisposeAsync(); throw; }
    }

    // ------------------------------------------------------------------ packets

    private async Task<byte[]> ReadPacketAsync(CancellationToken ct)
    {
        var all = new MemoryStream();
        while (true)
        {
            var h = new byte[4];
            await _stream.ReadExactlyAsync(h, ct);
            var len = h[0] | h[1] << 8 | h[2] << 16;
            _seq = (byte)(h[3] + 1);
            var body = new byte[len];
            await _stream.ReadExactlyAsync(body, ct);
            all.Write(body);
            if (len < MaxPayload) return all.ToArray();
        }
    }

    private async Task WritePacketAsync(byte[] payload, CancellationToken ct)
    {
        var offset = 0;
        do
        {
            var len = Math.Min(MaxPayload, payload.Length - offset);
            var frame = new byte[4 + len];
            frame[0] = (byte)len; frame[1] = (byte)(len >> 8); frame[2] = (byte)(len >> 16); frame[3] = _seq++;
            Buffer.BlockCopy(payload, offset, frame, 4, len);
            await _stream.WriteAsync(frame, ct);
            offset += len;
            if (len == MaxPayload && offset == payload.Length) { await _stream.WriteAsync(new byte[] { 0, 0, 0, _seq++ }, ct); break; }
        } while (offset < payload.Length);
        await _stream.FlushAsync(ct);
    }

    private static Exception Error(byte[] p)
    {
        var code = p.Length >= 3 ? p[1] | p[2] << 8 : 0;
        var msg = p.Length > 9 && p[3] == (byte)'#' ? Encoding.UTF8.GetString(p, 9, p.Length - 9) : p.Length > 3 ? Encoding.UTF8.GetString(p, 3, p.Length - 3) : "";
        return new MySqlWireException(code, msg);
    }

    // ------------------------------------------------------------------ handshake and sign-in

    private async Task HandshakeAsync(string host, string user, string password, string sslMode, CancellationToken ct)
    {
        _seq = 0;
        var p = await ReadPacketAsync(ct);
        if (p[0] == 0xFF) throw Error(p);
        if (p[0] != 10) throw new InvalidOperationException($"Unsupported MySQL protocol version {p[0]}.");
        var r = new BinReader(p, 1);
        ServerVersion = r.NulString();
        r.Skip(4);                                     // connection id
        var nonce1 = r.Bytes(8);
        r.Skip(1);
        uint caps = r.U16();
        r.Skip(1 + 2);                                  // charset, status
        caps |= (uint)r.U16() << 16;
        var authLen = r.U8();
        r.Skip(10);
        var nonce2 = r.Bytes(Math.Max(13, authLen - 8));
        var plugin = r.Remaining > 0 ? r.NulString() : "mysql_native_password";
        var nonce = nonce1.Concat(nonce2.Take(12)).ToArray();

        var wantTls = !sslMode.Equals("None", StringComparison.OrdinalIgnoreCase);
        var mustTls = sslMode.Equals("Required", StringComparison.OrdinalIgnoreCase) || sslMode.Equals("VerifyFull", StringComparison.OrdinalIgnoreCase) || sslMode.Equals("VerifyCA", StringComparison.OrdinalIgnoreCase);
        var useTls = wantTls && (caps & Ssl) != 0;
        if (mustTls && !useTls) throw new AuthenticationException("The MySQL server does not offer TLS, but the connection requires it.");
        var flags = LongPassword | Protocol41 | Transactions | SecureConnection | PluginAuth | PluginAuthLenencData | MultiResults | (useTls ? Ssl : 0);
        if (useTls)
        {
            var req = new byte[32];
            BitConverter.GetBytes(flags).CopyTo(req, 0);
            BitConverter.GetBytes((uint)MaxPayload).CopyTo(req, 4);
            req[8] = 45;                                // utf8mb4_general_ci: known to MySQL 8 and MariaDB alike (255 is MySQL-only)
            await WritePacketAsync(req, ct);
            var verify = sslMode.Equals("VerifyFull", StringComparison.OrdinalIgnoreCase);
            var tls = new SslStream(_stream, false, (_, _, _, errors) => !verify || errors == SslPolicyErrors.None);
            await tls.AuthenticateAsClientAsync(new SslClientAuthenticationOptions { TargetHost = host }, ct);
            _stream = tls;
            Encrypted = true;
        }
        var resp = new MemoryStream();
        resp.Write(BitConverter.GetBytes(flags));
        resp.Write(BitConverter.GetBytes((uint)MaxPayload));
        resp.WriteByte(45);
        resp.Write(new byte[23]);
        resp.Write(Encoding.UTF8.GetBytes(user)); resp.WriteByte(0);
        var auth = Scramble(plugin, password, nonce);
        WriteLenenc(resp, auth.Length); resp.Write(auth);
        resp.Write(Encoding.ASCII.GetBytes(plugin)); resp.WriteByte(0);
        await WritePacketAsync(resp.ToArray(), ct);
        await FinishAuthAsync(plugin, password, nonce, ct);
    }

    private async Task FinishAuthAsync(string plugin, string password, byte[] nonce, CancellationToken ct)
    {
        while (true)
        {
            var p = await ReadPacketAsync(ct);
            switch (p[0])
            {
                case 0x00: return;
                case 0xFF: throw Error(p);
                case 0xFE:                              // auth switch: another plugin and a fresh nonce
                {
                    var r = new BinReader(p, 1);
                    plugin = r.NulString();
                    nonce = r.Bytes(r.Remaining).TakeWhile((_, i) => i < 20).ToArray();
                    await WritePacketAsync(Scramble(plugin, password, nonce), ct);
                    break;
                }
                case 0x01 when plugin == "caching_sha2_password" && p.Length == 2 && p[1] == 0x03:
                    break;                              // fast authentication succeeded; OK follows
                case 0x01 when plugin == "caching_sha2_password" && p.Length == 2 && p[1] == 0x04:
                {
                    // Full authentication: the password in clear over TLS, otherwise encrypted with the server's RSA key.
                    var pw = Encoding.UTF8.GetBytes(password + "\0");
                    if (Encrypted) { await WritePacketAsync(pw, ct); break; }
                    await WritePacketAsync([0x02], ct);
                    var keyPacket = await ReadPacketAsync(ct);
                    if (keyPacket[0] == 0xFF) throw Error(keyPacket);
                    using var rsa = RSA.Create();
                    rsa.ImportFromPem(Encoding.ASCII.GetString(keyPacket, 1, keyPacket.Length - 1));
                    for (var i = 0; i < pw.Length; i++) pw[i] ^= nonce[i % nonce.Length];
                    await WritePacketAsync(rsa.Encrypt(pw, RSAEncryptionPadding.OaepSHA1), ct);
                    break;
                }
                default: throw new InvalidOperationException($"Unexpected reply during MySQL sign-in (0x{p[0]:X2}).");
            }
        }
    }

    public static byte[] Scramble(string plugin, string password, byte[] nonce)
    {
        if (password.Length == 0) return [];
        var pw = Encoding.UTF8.GetBytes(password);
        switch (plugin)
        {
            case "mysql_native_password":
            {
                var h1 = SHA1.HashData(pw);
                var h2 = SHA1.HashData(h1);
                var h3 = SHA1.HashData(nonce.Take(20).Concat(h2).ToArray());
                return h1.Select((b, i) => (byte)(b ^ h3[i])).ToArray();
            }
            case "caching_sha2_password":
            {
                var h1 = SHA256.HashData(pw);
                var h2 = SHA256.HashData(SHA256.HashData(h1).Concat(nonce.Take(20)).ToArray());
                return h1.Select((b, i) => (byte)(b ^ h2[i])).ToArray();
            }
            default: throw new AuthenticationException($"The MySQL account uses the {plugin} sign-in method; change capture supports caching_sha2_password and mysql_native_password.");
        }
    }

    // ------------------------------------------------------------------ queries

    /// <summary>A text-protocol query; every value comes back as text (or null).</summary>
    public async Task<List<string?[]>> QueryAsync(string sql, CancellationToken ct)
    {
        _seq = 0;
        await WritePacketAsync([0x03, .. Encoding.UTF8.GetBytes(sql)], ct);
        var p = await ReadPacketAsync(ct);
        if (p[0] == 0xFF) throw Error(p);
        if (p[0] == 0x00) return [];
        var cols = (int)new BinReader(p, 0).Lenenc();
        for (var i = 0; i < cols; i++) await ReadPacketAsync(ct);    // column definitions
        var eof = await ReadPacketAsync(ct);
        if (eof[0] != 0xFE) throw new InvalidOperationException("Unexpected MySQL result format.");
        var rows = new List<string?[]>();
        while (true)
        {
            var row = await ReadPacketAsync(ct);
            if (row[0] == 0xFF) throw Error(row);
            if (row[0] == 0xFE && row.Length < 9) return rows;
            var r = new BinReader(row, 0);
            var values = new string?[cols];
            for (var i = 0; i < cols; i++)
            {
                if (r.Peek() == 0xFB) { r.Skip(1); continue; }
                var n = (int)r.Lenenc();
                values[i] = Encoding.UTF8.GetString(r.Bytes(n));
            }
            rows.Add(values);
        }
    }

    public async Task ExecuteAsync(string sql, CancellationToken ct) => await QueryAsync(sql, ct);

    // ------------------------------------------------------------------ binlog

    /// <summary>
    /// COM_BINLOG_DUMP from a position, non-blocking (the server stops at the end of the binary log). Yields raw events
    /// (header and body, checksum included).
    /// </summary>
    public async IAsyncEnumerable<byte[]> DumpAsync(string file, long position, uint serverId, [EnumeratorCancellation] CancellationToken ct)
    {
        _seq = 0;
        var cmd = new MemoryStream();
        cmd.WriteByte(0x12);
        cmd.Write(BitConverter.GetBytes((uint)position));
        cmd.Write(BitConverter.GetBytes((ushort)0x01));      // BINLOG_DUMP_NON_BLOCK
        cmd.Write(BitConverter.GetBytes(serverId));
        cmd.Write(Encoding.UTF8.GetBytes(file));
        await WritePacketAsync(cmd.ToArray(), ct);
        while (true)
        {
            var p = await ReadPacketAsync(ct);
            if (p[0] == 0xFF) throw Error(p);
            if (p[0] == 0xFE && p.Length < 9) yield break;
            yield return p[1..];
        }
    }

    internal static void WriteLenenc(Stream s, long v)
    {
        if (v < 251) s.WriteByte((byte)v);
        else if (v < 0x10000) { s.WriteByte(0xFC); s.Write(BitConverter.GetBytes((ushort)v)); }
        else if (v < 0x1000000) { s.WriteByte(0xFD); s.Write(BitConverter.GetBytes((uint)v), 0, 3); }
        else { s.WriteByte(0xFE); s.Write(BitConverter.GetBytes((ulong)v)); }
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            if (_tcp.Connected) { _seq = 0; await WritePacketAsync([0x01], CancellationToken.None); }   // COM_QUIT
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or SocketException) { }
        await _stream.DisposeAsync();
        _tcp.Dispose();
    }
}

public sealed class MySqlWireException(int code, string message) : Exception($"MySQL error {code}: {message}")
{
    public int Code { get; } = code;
}

/// <summary>Little-endian reader over a packet or event.</summary>
public sealed class BinReader(byte[] data, int offset = 0, int? end = null)
{
    public byte[] Data { get; } = data;
    public int Pos { get; set; } = offset;
    public int End { get; } = end ?? data.Length;
    public int Remaining => End - Pos;

    private void Need(int n) { if (Pos + n > End) throw new FormatException("The MySQL data ended early."); }
    public byte Peek() { Need(1); return Data[Pos]; }
    public void Skip(int n) { Need(n); Pos += n; }
    public byte U8() { Need(1); return Data[Pos++]; }
    public ushort U16() { Need(2); var v = (ushort)(Data[Pos] | Data[Pos + 1] << 8); Pos += 2; return v; }
    public uint U24() { Need(3); var v = (uint)(Data[Pos] | Data[Pos + 1] << 8 | Data[Pos + 2] << 16); Pos += 3; return v; }
    public uint U32() { Need(4); var v = BitConverter.ToUInt32(Data, Pos); Pos += 4; return v; }
    public ulong U48() { Need(6); ulong v = 0; for (var i = 5; i >= 0; i--) v = v << 8 | Data[Pos + i]; Pos += 6; return v; }
    public ulong U64() { Need(8); var v = BitConverter.ToUInt64(Data, Pos); Pos += 8; return v; }
    public ulong UInt(int n) { Need(n); ulong v = 0; for (var i = n - 1; i >= 0; i--) v = v << 8 | Data[Pos + i]; Pos += n; return v; }
    public ulong BigEndian(int n) { Need(n); ulong v = 0; for (var i = 0; i < n; i++) v = v << 8 | Data[Pos + i]; Pos += n; return v; }
    public byte[] Bytes(int n) { Need(n); var b = Data[Pos..(Pos + n)]; Pos += n; return b; }
    public ulong Lenenc()
    {
        var b = U8();
        return b switch { < 0xFB => b, 0xFC => U16(), 0xFD => U24(), 0xFE => U64(), _ => throw new FormatException("Unexpected length marker in MySQL data.") };
    }
    public string NulString()
    {
        var i = Array.IndexOf(Data, (byte)0, Pos, End - Pos);
        if (i < 0) i = End;
        var s = Encoding.UTF8.GetString(Data, Pos, i - Pos);
        Pos = Math.Min(End, i + 1);
        return s;
    }
}
