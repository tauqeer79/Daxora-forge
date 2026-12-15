using System.Text;
using System.Text.RegularExpressions;
using DataEngineering.Domain;

namespace DataEngineering.Application.Collaboration;

public sealed record GitFileStatus(string Path, string Status);

public sealed record GitCommitInfo(string Hash, string Author, DateTimeOffset At, string Message);

public sealed record GitStatusView(GitLink? Link, bool HasToken, bool HasSshKey, bool BranchExists, IReadOnlyList<GitFileStatus> Files, IReadOnlyList<GitCommitInfo> History, IReadOnlyList<string> Branches, string? Error);

/// <summary>
/// Git for a project's designs: commit and push the project's pipelines and scenarios (the same readable files as Export designs)
/// to a branch, compare with the branch, pull a branch back (preview, then saved as new versions), see history, create and switch
/// branches. Uses the git command line; the access token is passed as an HTTP header through the environment, never in the URL,
/// the command line or the repository; for SSH, a deploy key and a pinned host key are used.
/// </summary>
public sealed class GitService(IGitLinkRepository repo, IGitCli git, Operations.DesignRepoService designs, Platform.ProjectService projects, IUserRepository users,
    ISecretProtector secrets, AccessGuard guard, AuditWriter audit)
{
    private static readonly Regex BranchRx = new(@"^(?!-)(?!.*\.\.)(?!.*//)[A-Za-z0-9._/\-]{1,100}(?<![./])$");
    private static readonly Regex FolderRx = new(@"^(?!.*\.\.)[A-Za-z0-9._\-]+(/[A-Za-z0-9._\-]+)*$");
    private static readonly SemaphoreSlim Lock = new(1, 1);

    public async Task<GitLink?> LinkAsync(Guid? projectId, CancellationToken ct = default)
    {
        await guard.RequireAsync(Permission.ViewPipelines, ct);
        if (!(await projects.ScopeAsync(ct)).CanOpen(projectId)) throw new NotFoundException("The project no longer exists.");
        return (await repo.ListAsync(ct)).FirstOrDefault(l => l.ProjectId == projectId);
    }

    public async Task<GitLink> SaveLinkAsync(Guid? projectId, string remoteUrl, string branch, string folder, string? newToken, bool clearToken, CancellationToken ct = default) =>
        await SaveLinkAsync(projectId, remoteUrl, branch, folder, newToken, clearToken, null, null, ct);

    /// <summary>
    /// HTTPS addresses use an access token. SSH addresses (git@host:org/repo.git or ssh://…) use a deploy key without a passphrase
    /// and the server's host key, pinned: the connection is refused if the server presents any other key.
    /// </summary>
    public async Task<GitLink> SaveLinkAsync(Guid? projectId, string remoteUrl, string branch, string folder, string? newToken, bool clearToken,
        string? newSshKey, string? knownHosts, CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.ManagePipelines, ct);
        await projects.RequireEditAsync(projectId, ct);
        remoteUrl = remoteUrl.Trim(); branch = branch.Trim(); folder = folder.Trim().Trim('/');
        var link = (await repo.ListAsync(ct)).FirstOrDefault(l => l.ProjectId == projectId) ?? new GitLink { ProjectId = projectId };
        var errors = new List<string>();
        var ssh = SshAddress(remoteUrl);
        string? pinned = null;
        if (ssh is { } a)
        {
            if (!string.IsNullOrWhiteSpace(newSshKey)) { if (KeyProblem(newSshKey) is { } kp) errors.Add(kp); }
            else if (link.ProtectedSshKey is null || clearToken) errors.Add("Paste the deploy key (the private key) for this SSH address.");
            pinned = HostKeys(knownHosts ?? link.KnownHosts, a.Host, a.Port);
            if (pinned.Length == 0) errors.Add($"Add the server's host key for {a.Host} (use \"Fetch the server's key\", then compare its fingerprint with the one your Git provider publishes).");
        }
        else if (!Uri.TryCreate(remoteUrl, UriKind.Absolute, out var u) || u.Scheme is not ("https" or "file"))
            errors.Add("Use the repository's HTTPS address (https://github.com/acme/data-designs.git) or its SSH address (git@github.com:acme/data-designs.git).");
        else if (!string.IsNullOrEmpty(u.UserInfo)) errors.Add("Do not put a user name or token in the address; enter the token in its own field.");
        if (!BranchRx.IsMatch(branch)) errors.Add("Enter a valid branch name (letters, digits, . _ - /).");
        if (folder.Length == 0 || !FolderRx.IsMatch(folder)) errors.Add("Enter a folder inside the repository (e.g. dataforge or designs/sales).");
        if (errors.Count > 0) throw new ValidationException(errors);
        var moved = link.RemoteUrl != remoteUrl;
        link.RemoteUrl = remoteUrl; link.Branch = branch; link.Folder = folder; link.UpdatedBy = user.UserName;
        if (ssh is not null)
        {
            link.ProtectedToken = null;
            if (!string.IsNullOrWhiteSpace(newSshKey)) link.ProtectedSshKey = secrets.Protect(NormalizeKey(newSshKey));
            link.KnownHosts = pinned!;
        }
        else
        {
            link.ProtectedSshKey = null; link.KnownHosts = "";
            if (clearToken) link.ProtectedToken = null;
            else if (!string.IsNullOrWhiteSpace(newToken)) link.ProtectedToken = secrets.Protect(newToken.Trim());
        }
        if (moved) link.LastCommit = null;
        await repo.SaveAsync(link, ct);
        var cred = ssh is not null ? (newSshKey is { Length: > 0 } ? "; deploy key replaced" : "") + $"; host key {string.Join(", ", Fingerprints(link.KnownHosts))}" : newToken is { Length: > 0 } ? "; token replaced" : "";
        await audit.WriteAsync(user.UserName, "git.link", await ProjectNameAsync(projectId, ct), $"{remoteUrl} branch {branch}, folder {folder}{cred}", ct: ct);
        return link;
    }

    // ------------------------------------------------------------------ SSH

    private static readonly Regex ScpRx = new(@"^(?<user>[A-Za-z0-9._\-]+)@(?<host>[A-Za-z0-9.\-]+):(?!/)(?<path>[A-Za-z0-9._~/\-]+)$");

    /// <summary>Host and port of an SSH remote (scp form git@host:org/repo.git, or ssh://user@host[:port]/path), or null for anything else.</summary>
    public static (string Host, int Port)? SshAddress(string url)
    {
        var m = ScpRx.Match(url);
        if (m.Success) return (m.Groups["host"].Value.ToLowerInvariant(), 22);
        if (Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme == "ssh" && u.Host.Length > 0 && u.UserInfo.Length > 0 && !u.UserInfo.Contains(':')
            && u.AbsolutePath.Length > 1 && Regex.IsMatch(u.AbsolutePath, @"^[A-Za-z0-9._~/\-]+$"))
            return (u.Host.ToLowerInvariant(), u.IsDefaultPort || u.Port <= 0 ? 22 : u.Port);
        return null;
    }

    /// <summary>known_hosts lines that are for this host (plain, not hashed), one per key type, re-written in canonical form.</summary>
    public static string HostKeys(string? text, string host, int port)
    {
        var name = port == 22 ? host : $"[{host}]:{port}";
        var keep = new List<string>();
        foreach (var raw in (text ?? "").Replace("\r", "").Split('\n'))
        {
            var parts = raw.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 3 || parts[0].StartsWith('#')) continue;
            if (!parts[0].Split(',').Any(h => string.Equals(h, name, StringComparison.OrdinalIgnoreCase))) continue;
            if (!Regex.IsMatch(parts[1], @"^(ssh-(ed25519|rsa)|ecdsa-sha2-nistp(256|384|521)|sk-ssh-ed25519@openssh\.com|sk-ecdsa-sha2-nistp256@openssh\.com)$")) continue;
            try { if (Convert.FromBase64String(parts[2]).Length < 32) continue; } catch (FormatException) { continue; }
            keep.Add($"{name} {parts[1]} {parts[2]}");
        }
        return string.Join("\n", keep.Distinct());
    }

    /// <summary>SHA256 fingerprints as ssh shows them ("ssh-ed25519 SHA256:…"), to compare with what the Git provider publishes.</summary>
    public static IReadOnlyList<string> Fingerprints(string knownHosts) =>
        knownHosts.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.Split(' ')).Where(p => p.Length >= 3)
            .Select(p => $"{p[1]} SHA256:{Convert.ToBase64String(System.Security.Cryptography.SHA256.HashData(Convert.FromBase64String(p[2]))).TrimEnd('=')}").ToList();

    private static string NormalizeKey(string key) => key.Replace("\r\n", "\n").Replace('\r', '\n').Trim() + "\n";

    /// <summary>Why a pasted private key cannot be used, or null. Keys with a passphrase cannot be unlocked by a background service.</summary>
    public static string? KeyProblem(string key)
    {
        key = NormalizeKey(key);
        if (key.Contains("PUBLIC KEY") || key.StartsWith("ssh-") || key.StartsWith("ecdsa-"))
            return "That is the public key. Paste the private key here; the public key goes to the repository's deploy keys.";
        var m = Regex.Match(key, @"^-----BEGIN (?<kind>(OPENSSH|RSA|EC|DSA)? ?PRIVATE KEY)-----\n(?<body>[\s\S]+?)\n-----END \k<kind>-----\n$");
        if (!m.Success) return "The deploy key must be a private key in OpenSSH or PEM form (-----BEGIN OPENSSH PRIVATE KEY----- …).";
        var body = m.Groups["body"].Value;
        if (body.Contains("ENCRYPTED")) return "This key has a passphrase. Create a deploy key without one (ssh-keygen -t ed25519 -N \"\"); it is stored encrypted here.";
        if (m.Groups["kind"].Value.StartsWith("OPENSSH"))
        {
            byte[] b;
            try { b = Convert.FromBase64String(string.Concat(body.Split('\n'))); } catch (FormatException) { return "The deploy key is damaged (not valid base64)."; }
            var magic = "openssh-key-v1\0"u8.ToArray();
            if (b.Length < magic.Length + 8 || !b.AsSpan(0, magic.Length).SequenceEqual(magic)) return "The deploy key is damaged (not an OpenSSH key).";
            var len = (b[magic.Length] << 24) | (b[magic.Length + 1] << 16) | (b[magic.Length + 2] << 8) | b[magic.Length + 3];
            if (len < 0 || magic.Length + 4 + len > b.Length) return "The deploy key is damaged.";
            var cipher = Encoding.ASCII.GetString(b, magic.Length + 4, len);
            if (cipher != "none") return "This key has a passphrase. Create a deploy key without one (ssh-keygen -t ed25519 -N \"\"); it is stored encrypted here.";
        }
        return null;
    }

    /// <summary>The ssh program git runs (tests replace it). Host keys are fetched with ssh-keyscan next to it.</summary>
    public static string SshProgram { get; set; } = "ssh";
    public static Func<string, int, CancellationToken, Task<string>> KeyScan { get; set; } = DefaultKeyScanAsync;

    private static async Task<string> DefaultKeyScanAsync(string host, int port, CancellationToken ct)
    {
        var psi = new System.Diagnostics.ProcessStartInfo(SshProgram == "ssh" ? "ssh-keyscan" : Path.Combine(Path.GetDirectoryName(SshProgram) ?? "", "ssh-keyscan"))
        { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        foreach (var a in new[] { "-T", "10", "-p", port.ToString(System.Globalization.CultureInfo.InvariantCulture), "--", host }) psi.ArgumentList.Add(a);
        try
        {
            using var p = System.Diagnostics.Process.Start(psi)!;
            var output = p.StandardOutput.ReadToEndAsync(ct);
            await p.WaitForExitAsync(ct);
            return await output;
        }
        catch (System.ComponentModel.Win32Exception) { throw new ValidationException("ssh-keyscan is not installed on the server. Install the OpenSSH client (on Windows: Settings › Optional features › OpenSSH Client), or paste the host key line yourself."); }
    }

    /// <summary>Reads the server's host keys for an SSH address. They are shown with fingerprints for the user to confirm; nothing is trusted until saved.</summary>
    public async Task<(string KnownHosts, IReadOnlyList<string> Fingerprints)> ScanHostKeyAsync(string remoteUrl, CancellationToken ct = default)
    {
        await guard.RequireAsync(Permission.ManagePipelines, ct);
        var a = SshAddress(remoteUrl.Trim()) ?? throw new ValidationException("Enter an SSH address first (git@host:org/repo.git or ssh://git@host/org/repo.git).");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        var lines = HostKeys(await KeyScan(a.Host, a.Port, timeout.Token), a.Host, a.Port);
        if (lines.Length == 0) throw new ValidationException($"{a.Host} did not return a host key on port {a.Port}. Check the address and that the server allows SSH from here.");
        return (lines, Fingerprints(lines));
    }

    private async Task<string> ProjectNameAsync(Guid? projectId, CancellationToken ct) =>
        projectId is null ? "(no project)" : (await projects.VisibleAsync(ct)).FirstOrDefault(p => p.Id == projectId)?.Name ?? projectId.ToString()!;

    /// <summary>
    /// Credentials for one git command. HTTPS: the token as an HTTP header through the environment. SSH: the deploy key and the pinned
    /// host key written to a private folder only while the command runs, with strict host-key checking and no agent or user config.
    /// </summary>
    private sealed class GitEnv(Dictionary<string, string> vars, string? tempDir) : IDisposable
    {
        public Dictionary<string, string> Vars { get; } = vars;
        public void Dispose() { if (tempDir is not null) try { Directory.Delete(tempDir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
    }

    private GitEnv Env(GitLink link)
    {
        var env = new Dictionary<string, string>();
        if (link.ProtectedSshKey is not null && SshAddress(link.RemoteUrl) is not null)
        {
            var dir = Path.Combine(Path.GetTempPath(), "dataforge-git", "k" + Guid.NewGuid().ToString("N"));
            var info = Directory.CreateDirectory(dir);
            try
            {
                var key = Path.Combine(dir, "id");
                var hosts = Path.Combine(dir, "known_hosts");
                PrivateFile(key, secrets.Unprotect(link.ProtectedSshKey));
                PrivateFile(hosts, link.KnownHosts + "\n");
                static string Q(string p) => "\"" + p.Replace('\\', '/') + "\"";
                env["GIT_SSH_VARIANT"] = "ssh";
                env["GIT_SSH_COMMAND"] = $"{Q(SshProgram)} -F none -i {Q(key)} -o IdentitiesOnly=yes -o IdentityAgent=none -o BatchMode=yes -o StrictHostKeyChecking=yes -o UserKnownHostsFile={Q(hosts)} -o ConnectTimeout=20";
                return new GitEnv(env, dir);
            }
            catch { try { info.Delete(true); } catch (IOException) { } throw; }
        }
        if (link.ProtectedToken is null) return new GitEnv(env, null);
        var token = secrets.Unprotect(link.ProtectedToken);
        var basic = Convert.ToBase64String(Encoding.UTF8.GetBytes("x-access-token:" + token));
        env["GIT_CONFIG_COUNT"] = "1";
        env["GIT_CONFIG_KEY_0"] = "http.extraHeader";
        env["GIT_CONFIG_VALUE_0"] = "Authorization: Basic " + basic;
        return new GitEnv(env, null);
    }

    /// <summary>A file only the service account can read (ssh refuses private keys others can read).</summary>
    private static void PrivateFile(string path, string text)
    {
        if (!OperatingSystem.IsWindows())
        {
            using (File.Create(path)) { }
            File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            File.WriteAllText(path, text, new UTF8Encoding(false));
            return;
        }
        File.WriteAllText(path, text, new UTF8Encoding(false));
        var acl = new System.Security.AccessControl.FileSecurity();
        acl.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        acl.AddAccessRule(new System.Security.AccessControl.FileSystemAccessRule(System.Security.Principal.WindowsIdentity.GetCurrent().User!,
            System.Security.AccessControl.FileSystemRights.FullControl, System.Security.AccessControl.AccessControlType.Allow));
        new FileInfo(path).SetAccessControl(acl);
    }

    private static string WorkDir(GitLink link) => Path.Combine(Path.GetTempPath(), "dataforge-git", TenantContext.Current, link.Id.ToString("N"));

    private async Task<GitResult> Git(GitLink link, string dir, CancellationToken ct, params string[] args)
    {
        using var env = Env(link);
        return await git.RunAsync(dir, args, env.Vars, ct);
    }

    private async Task<string> Must(GitLink link, string dir, string what, CancellationToken ct, params string[] args)
    {
        var r = await Git(link, dir, ct, args);
        if (!r.Ok) throw new ValidationException($"{what} failed: {Clean(r.Error.Length > 0 ? r.Error : r.Output)}");
        return r.Output;
    }

    private static string Clean(string s)
    {
        s = Regex.Replace(s, @"Authorization: \S+ \S+", "Authorization: ***").Trim();
        return s.Length > 400 ? s[..400] + "…" : s;
    }

    /// <summary>A local working copy of the repository, fetched from the remote.</summary>
    private async Task<string> PrepareAsync(GitLink link, CancellationToken ct)
    {
        var dir = WorkDir(link);
        Directory.CreateDirectory(dir);
        if (!Directory.Exists(Path.Combine(dir, ".git")))
        {
            await Must(link, dir, "git init", ct, "init", "-q");
            await Must(link, dir, "git remote", ct, "remote", "add", "origin", link.RemoteUrl);
        }
        else await Must(link, dir, "git remote", ct, "remote", "set-url", "origin", link.RemoteUrl);
        var f = await Git(link, dir, ct, "fetch", "-q", "--prune", "origin", "+refs/heads/*:refs/remotes/origin/*");
        if (!f.Ok)
        {
            var e = Clean(f.Error);
            throw new ValidationException(
                e.Contains("Host key verification failed") || e.Contains("REMOTE HOST IDENTIFICATION HAS CHANGED")
                    ? $"The server's host key does not match the one saved for this project, so nothing was sent. If the provider really changed its key, fetch it again and compare the fingerprint before saving. {e}"
                : e.Contains("Permission denied (publickey") ? $"The server refused the deploy key. Add its public key to the repository's deploy keys, with write access. {e}"
                : e.Contains("Authentication", StringComparison.OrdinalIgnoreCase) || e.Contains("403") || e.Contains("401")
                    ? $"The repository refused the credentials. Check the token and its permissions (read and write code). {e}"
                : e.Contains("cannot run") && e.Contains("ssh") ? "The OpenSSH client is not installed on the server (on Windows: Settings › Optional features › OpenSSH Client)."
                : $"Could not reach the repository: {e}");
        }
        return dir;
    }

    private async Task<bool> BranchExistsAsync(GitLink link, string dir, string branch, CancellationToken ct) =>
        (await Git(link, dir, ct, "rev-parse", "--verify", "-q", $"refs/remotes/origin/{branch}")).Ok;

    /// <summary>Files under the link's folder on the remote branch (paths relative to the folder).</summary>
    private async Task<Dictionary<string, string>> RemoteFilesAsync(GitLink link, string dir, CancellationToken ct)
    {
        var files = new Dictionary<string, string>(StringComparer.Ordinal);
        if (!await BranchExistsAsync(link, dir, link.Branch, CancellationToken.None)) return files;
        var refName = $"refs/remotes/origin/{link.Branch}";
        var list = await Must(link, dir, "git ls-tree", ct, "ls-tree", "-r", "--name-only", refName, "--", link.Folder + "/");
        foreach (var path in list.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var rel = path[(link.Folder.Length + 1)..];
            if (!(rel.StartsWith("pipelines/") || rel.StartsWith("scenarios/") || rel == "README.md")) continue;
            files[rel] = (await Must(link, dir, "git show", ct, "show", $"{refName}:{path}")).Replace("\r\n", "\n");
        }
        return files;
    }

    public async Task<GitStatusView> StatusAsync(Guid? projectId, CancellationToken ct = default)
    {
        var link = await LinkAsync(projectId, ct);
        if (link is null) return new(null, false, false, false, [], [], [], null);
        await Lock.WaitAsync(ct);
        try
        {
            var dir = await PrepareAsync(link, ct);
            var exists = await BranchExistsAsync(link, dir, link.Branch, ct);
            var local = await designs.ExportFilesAsync(projectId, true, ct);
            var remote = await RemoteFilesAsync(link, dir, ct);
            var files = local.Keys.Union(remote.Keys).Where(k => k != "README.md").OrderBy(k => k, StringComparer.Ordinal).Select(k => new GitFileStatus(k,
                !remote.ContainsKey(k) ? "Only here" : !local.ContainsKey(k) ? "Only in Git" : remote[k] == local[k] ? "Same" : "Changed")).ToList();
            var history = new List<GitCommitInfo>();
            if (exists)
            {
                var log = await Must(link, dir, "git log", ct, "log", $"refs/remotes/origin/{link.Branch}", "-n", "30", "--format=%H%x1f%an%x1f%aI%x1f%s", "--", link.Folder);
                foreach (var line in log.Split('\n', StringSplitOptions.RemoveEmptyEntries))
                {
                    var p = line.Split('\x1f');
                    if (p.Length == 4) history.Add(new(p[0], p[1], DateTimeOffset.Parse(p[2], System.Globalization.CultureInfo.InvariantCulture), p[3]));
                }
            }
            var branches = (await Must(link, dir, "git for-each-ref", ct, "for-each-ref", "refs/remotes/origin", "--format=%(refname:short)"))
                .Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(b => b.StartsWith("origin/") ? b[7..] : b).Where(b => b != "HEAD" && b != "origin").Order().ToList();
            return new(link, link.ProtectedToken is not null, link.ProtectedSshKey is not null, exists, files, history, branches, null);
        }
        catch (ValidationException ex) { return new(link, link.ProtectedToken is not null, link.ProtectedSshKey is not null, false, [], [], [], ex.Message); }
        finally { Lock.Release(); }
    }

    /// <summary>Commits the project's current designs to the branch and pushes. Returns the commit, or null when nothing changed.</summary>
    public async Task<string?> PushAsync(Guid? projectId, string message, CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.ManagePipelines, ct);
        await projects.RequireEditAsync(projectId, ct);
        var link = await LinkAsync(projectId, ct) ?? throw new ValidationException("Connect this project to a Git repository first.");
        message = Text.Clean(message);
        if (message.Length == 0) throw new ValidationException("Describe the change in a commit message.");
        await Lock.WaitAsync(ct);
        try
        {
            var dir = await PrepareAsync(link, ct);
            if (await BranchExistsAsync(link, dir, link.Branch, ct))
                await Must(link, dir, "git checkout", ct, "checkout", "-q", "-f", "-B", link.Branch, $"refs/remotes/origin/{link.Branch}");
            else
            {
                // A new branch: from the repository's default branch when there is one, otherwise the first commit.
                var head = (await Git(link, dir, ct, "symbolic-ref", "-q", "--short", "refs/remotes/origin/HEAD")).Output.Trim();
                if (head.Length > 0) await Must(link, dir, "git checkout", ct, "checkout", "-q", "-f", "-B", link.Branch, head);
                else
                {
                    await Must(link, dir, "git checkout", ct, "checkout", "-q", "-f", "--orphan", link.Branch);
                    await Git(link, dir, ct, "rm", "-r", "-q", "-f", "--cached", "--ignore-unmatch", ".");
                }
            }
            var folder = Path.Combine(dir, link.Folder.Replace('/', Path.DirectorySeparatorChar));
            foreach (var sub in new[] { "pipelines", "scenarios" })
                if (Directory.Exists(Path.Combine(folder, sub))) Directory.Delete(Path.Combine(folder, sub), true);
            foreach (var (rel, text) in await designs.ExportFilesAsync(projectId, true, ct))
            {
                var path = Path.Combine(folder, rel.Replace('/', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                await File.WriteAllTextAsync(path, text, new UTF8Encoding(false), ct);
            }
            await Must(link, dir, "git add", ct, "add", "-A", "--", link.Folder);
            if ((await Git(link, dir, ct, "diff", "--cached", "--quiet")).Ok) return null;
            var who = await users.FindByUserNameAsync(user.UserName, ct);
            var email = who?.Email is { Length: > 3 } e ? e : $"{user.UserName}@dataforge.local";
            await Must(link, dir, "git commit", ct, "-c", $"user.name={who?.DisplayName ?? user.UserName}", "-c", $"user.email={email}", "commit", "-q", "-m", message);
            var push = await Git(link, dir, ct, "push", "-q", "origin", $"HEAD:refs/heads/{link.Branch}");
            if (!push.Ok)
                throw new ValidationException(push.Error.Contains("rejected") || push.Error.Contains("non-fast-forward")
                    ? "The branch received other commits meanwhile. Compare and pull first, then push again."
                    : $"git push failed: {Clean(push.Error)}");
            var hash = (await Must(link, dir, "git rev-parse", ct, "rev-parse", "HEAD")).Trim();
            link.LastCommit = hash; link.LastPushAt = DateTimeOffset.UtcNow; link.LastPushedBy = user.UserName;
            await repo.SaveAsync(link, ct);
            await audit.WriteAsync(user.UserName, "git.push", await ProjectNameAsync(projectId, ct), $"{link.Branch} {hash[..8]}: {message}", ct: ct);
            return hash;
        }
        finally { Lock.Release(); }
    }

    /// <summary>What pulling the branch would change (apply = false), or imports it: changed pipelines are saved as new versions; deploying stays separate.</summary>
    public async Task<IReadOnlyList<Operations.DesignImportItem>> PullAsync(Guid? projectId, bool apply, CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.ManagePipelines, ct);
        await projects.RequireEditAsync(projectId, ct);
        var link = await LinkAsync(projectId, ct) ?? throw new ValidationException("Connect this project to a Git repository first.");
        Dictionary<string, string> files;
        await Lock.WaitAsync(ct);
        try
        {
            var dir = await PrepareAsync(link, ct);
            if (!await BranchExistsAsync(link, dir, link.Branch, ct)) throw new ValidationException($"Branch '{link.Branch}' does not exist in the repository yet. Push to create it.");
            files = await RemoteFilesAsync(link, dir, ct);
        }
        finally { Lock.Release(); }
        var result = await designs.ImportFilesAsync(files, projectId, apply, ct);
        if (apply)
        {
            link.LastPullAt = DateTimeOffset.UtcNow;
            await repo.SaveAsync(link, ct);
            await audit.WriteAsync(user.UserName, "git.pull", await ProjectNameAsync(projectId, ct), $"{link.Branch}: {string.Join("; ", result.Select(r => $"{r.Pipeline} {r.Change}"))}", ct: ct);
        }
        return result;
    }

    /// <summary>Creates a branch on the remote from the current branch and switches the project to it.</summary>
    public async Task CreateBranchAsync(Guid? projectId, string name, CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.ManagePipelines, ct);
        await projects.RequireEditAsync(projectId, ct);
        var link = await LinkAsync(projectId, ct) ?? throw new ValidationException("Connect this project to a Git repository first.");
        name = name.Trim();
        if (!BranchRx.IsMatch(name)) throw new ValidationException("Enter a valid branch name (letters, digits, . _ - /).");
        await Lock.WaitAsync(ct);
        try
        {
            var dir = await PrepareAsync(link, ct);
            if (await BranchExistsAsync(link, dir, name, ct)) throw new ValidationException($"Branch '{name}' already exists; switch to it instead.");
            if (!await BranchExistsAsync(link, dir, link.Branch, ct)) throw new ValidationException($"Push to '{link.Branch}' first; the new branch starts from it.");
            var r = await Git(link, dir, ct, "push", "-q", "origin", $"refs/remotes/origin/{link.Branch}:refs/heads/{name}");
            if (!r.Ok) throw new ValidationException($"Could not create the branch: {Clean(r.Error)}");
        }
        finally { Lock.Release(); }
        var from = link.Branch;
        link.Branch = name;
        await repo.SaveAsync(link, ct);
        await audit.WriteAsync(user.UserName, "git.branch", await ProjectNameAsync(projectId, ct), $"created {name} from {from} and switched to it", ct: ct);
    }

    /// <summary>Points the project at another branch. Nothing changes in the pipelines until you pull.</summary>
    public async Task SwitchBranchAsync(Guid? projectId, string name, CancellationToken ct = default)
    {
        var user = await guard.RequireAsync(Permission.ManagePipelines, ct);
        await projects.RequireEditAsync(projectId, ct);
        var link = await LinkAsync(projectId, ct) ?? throw new ValidationException("Connect this project to a Git repository first.");
        if (!BranchRx.IsMatch(name.Trim())) throw new ValidationException("Enter a valid branch name.");
        var from = link.Branch;
        link.Branch = name.Trim();
        await repo.SaveAsync(link, ct);
        await audit.WriteAsync(user.UserName, "git.switch", await ProjectNameAsync(projectId, ct), $"{from} → {link.Branch}", ct: ct);
    }
}
