using System.Diagnostics;
using System.Net;
using System.Net.Mail;
using System.Net.Sockets;
using DataEngineering.Application;

namespace DataEngineering.Notifications;

/// <summary>SMTP delivery through System.Net.Mail (STARTTLS when UseTls is set).</summary>
public sealed class SmtpEmailSender : IEmailSender
{
    /// <summary>
    /// Checks the mail server the way a send would use it, and sends nothing: the greeting, EHLO, then (when TLS is on) STARTTLS
    /// with the server certificate validated normally, and (when a user name is set) the login. A server that does not offer
    /// STARTTLS when TLS is on fails the check: mail is never sent in clear text instead. The password is never in a message.
    /// </summary>
    public async Task<HealthResult> ProbeAsync(SmtpEndpoint smtp, CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();
        var at = $"{smtp.Host}:{smtp.Port}";
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(15));
            using var tcp = new TcpClient();
            await tcp.ConnectAsync(smtp.Host, smtp.Port, cts.Token);
            Stream stream = tcp.GetStream();
            var (code, greeting) = await ReplyAsync(stream, cts.Token);
            if (code != 220)
                return new(false, $"{at} did not send an SMTP greeting ({Truncate(greeting)}). Port 465 implicit TLS is not supported; use 587.", sw.Elapsed);
            await SendLineAsync(stream, "EHLO daxora", cts.Token);
            var (ehloCode, ehlo) = await ReplyAsync(stream, cts.Token);
            if (ehloCode != 250) return new(false, $"{at} refused EHLO: {Truncate(ehlo)}", sw.Elapsed);
            var steps = "greeting";
            if (smtp.UseTls)
            {
                if (!ehlo.Contains("STARTTLS", StringComparison.OrdinalIgnoreCase))
                    return new(false, $"{at} does not offer STARTTLS, and TLS is required in Email Settings; nothing is sent unencrypted.", sw.Elapsed);
                await SendLineAsync(stream, "STARTTLS", cts.Token);
                var (tlsCode, tlsReply) = await ReplyAsync(stream, cts.Token);
                if (tlsCode != 220) return new(false, $"{at} refused STARTTLS: {Truncate(tlsReply)}", sw.Elapsed);
                var ssl = new System.Net.Security.SslStream(stream, leaveInnerStreamOpen: false);
                try { await ssl.AuthenticateAsClientAsync(new System.Net.Security.SslClientAuthenticationOptions { TargetHost = smtp.Host }, cts.Token); }
                catch (System.Security.Authentication.AuthenticationException ex)
                {
                    return new(false, $"{at}: the server's TLS certificate was not accepted ({ex.Message}). Install the issuing CA on this server or use the certificate's host name; certificate checks are never switched off.", sw.Elapsed);
                }
                stream = ssl;
                steps += ", STARTTLS (" + ssl.SslProtocol + ", certificate valid)";
                await SendLineAsync(stream, "EHLO daxora", cts.Token);
                (ehloCode, ehlo) = await ReplyAsync(stream, cts.Token);
                if (ehloCode != 250) return new(false, $"{at} refused EHLO after STARTTLS: {Truncate(ehlo)}", sw.Elapsed);
            }
            if (!string.IsNullOrEmpty(smtp.UserName))
            {
                if (!ehlo.Contains("AUTH", StringComparison.OrdinalIgnoreCase))
                    return new(false, $"{at} does not offer a login{(smtp.UseTls ? "" : " without TLS (turn TLS on)")}; a user name is set in Email Settings.", sw.Elapsed);
                await SendLineAsync(stream, "AUTH LOGIN", cts.Token);
                var (c1, r1) = await ReplyAsync(stream, cts.Token);
                if (c1 != 334) return new(false, $"{at} refused AUTH LOGIN: {Truncate(r1)}", sw.Elapsed);
                await SendLineAsync(stream, Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(smtp.UserName)), cts.Token);
                var (c2, r2) = await ReplyAsync(stream, cts.Token);
                if (c2 != 334) return new(false, $"{at} refused the user name: {Truncate(r2)}", sw.Elapsed);
                await SendLineAsync(stream, Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(smtp.Password ?? "")), cts.Token);
                var (c3, r3) = await ReplyAsync(stream, cts.Token);
                if (c3 != 235) return new(false, $"{at}: the login as {smtp.UserName} was refused ({Truncate(r3)}). Check the user name and password in Email Settings.", sw.Elapsed);
                steps += $", login as {smtp.UserName}";
            }
            try { await SendLineAsync(stream, "QUIT", cts.Token); } catch (IOException) { }
            return new(true, $"{at} answered: {steps}.", sw.Elapsed);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return new(false, $"{at} did not respond within 15 seconds.", sw.Elapsed);
        }
        catch (Exception ex) when (ex is SocketException or IOException)
        {
            return new(false, $"{at}: {ex.Message}", sw.Elapsed);
        }
    }

    static async Task SendLineAsync(Stream s, string line, CancellationToken ct)
    {
        var bytes = System.Text.Encoding.ASCII.GetBytes(line + "\r\n");
        await s.WriteAsync(bytes, ct);
        await s.FlushAsync(ct);
    }

    /// <summary>One SMTP reply (all its lines); the code of the last line.</summary>
    static async Task<(int Code, string Text)> ReplyAsync(Stream s, CancellationToken ct)
    {
        var text = new System.Text.StringBuilder();
        var line = new System.Text.StringBuilder();
        var one = new byte[1];
        while (true)
        {
            if (await s.ReadAsync(one, ct) == 0) break;
            if (one[0] == (byte)'\n')
            {
                var l = line.ToString().TrimEnd('\r');
                text.AppendLine(l);
                line.Clear();
                if (l.Length < 4 || l[3] != '-') return (int.TryParse(l.Length >= 3 ? l[..3] : "", out var c) ? c : 0, text.ToString().Trim());
                continue;
            }
            line.Append((char)one[0]);
        }
        return (0, text.ToString().Trim());
    }

    public async Task SendAsync(SmtpEndpoint smtp, IReadOnlyList<string> to, string subject, string body, CancellationToken ct = default)
    {
        using var client = new SmtpClient(smtp.Host, smtp.Port) { EnableSsl = smtp.UseTls, Timeout = 30_000 };
        if (!string.IsNullOrEmpty(smtp.UserName))
            client.Credentials = new NetworkCredential(smtp.UserName, smtp.Password);
        using var message = new MailMessage { From = new MailAddress(smtp.FromAddress, smtp.FromName), Subject = subject, Body = body };
        foreach (var r in to) message.To.Add(r);
        await client.SendMailAsync(message, ct);
    }

    public async Task SendRichAsync(SmtpEndpoint smtp, IReadOnlyList<string> to, string subject, string text, string html, IReadOnlyList<MailAttachment> attachments, CancellationToken ct = default)
    {
        using var client = new SmtpClient(smtp.Host, smtp.Port) { EnableSsl = smtp.UseTls, Timeout = 60_000 };
        if (!string.IsNullOrEmpty(smtp.UserName))
            client.Credentials = new NetworkCredential(smtp.UserName, smtp.Password);
        using var message = new MailMessage { From = new MailAddress(smtp.FromAddress, smtp.FromName), Subject = subject, Body = text, BodyEncoding = System.Text.Encoding.UTF8, SubjectEncoding = System.Text.Encoding.UTF8 };
        var view = AlternateView.CreateAlternateViewFromString(html, System.Text.Encoding.UTF8, "text/html");
        foreach (var a in attachments.Where(a => a.ContentId is not null))
            view.LinkedResources.Add(new LinkedResource(new MemoryStream(a.Content), a.ContentType) { ContentId = a.ContentId, TransferEncoding = System.Net.Mime.TransferEncoding.Base64 });
        message.AlternateViews.Add(view);
        foreach (var r in to) message.To.Add(r);
        foreach (var a in attachments.Where(a => a.ContentId is null)) message.Attachments.Add(new Attachment(new MemoryStream(a.Content), a.FileName, a.ContentType));
        await client.SendMailAsync(message, ct);
    }

    private static string Truncate(string s) => s.Length > 80 ? s[..80] + "…" : s;
}
