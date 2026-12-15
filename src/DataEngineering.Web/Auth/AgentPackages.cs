using Microsoft.AspNetCore.DataProtection;
using System.Collections.Concurrent;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DataEngineering.Application;
using DataEngineering.Domain;

namespace DataEngineering.Web.Auth;

/// <summary>What goes into one agent's installer. Holds the agent's token, so it lives only in memory, briefly.</summary>
public enum AgentTarget { Windows, Linux, Docker }

public sealed record AgentPackageTicket(string AgentName, string Token, string ControlPlaneUrl, string OutputRoot, string CreatedBy, DateTimeOffset Expires, AgentTarget Target = AgentTarget.Windows);

/// <summary>
/// One-click agents: registering an agent produces a ready-to-install package (the agent program, a settings file filled
/// in with the web address, name and token, and install/uninstall scripts). The download link works once, for the
/// administrator who created it, within 15 minutes; after that the token exists only inside the downloaded file.
/// </summary>
public sealed class AgentPackageService(IConfiguration config, IWebHostEnvironment env, DataEngineering.Application.ISharedState shared,
    Microsoft.AspNetCore.DataProtection.IDataProtectionProvider protection)
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(15);
    // Tickets live in the shared metadata (any web server can serve the download), encrypted: they carry the agent's token.
    private Microsoft.AspNetCore.DataProtection.IDataProtector Protector => protection.CreateProtector("DataForge.AgentPackageTicket");

    /// <summary>The published agent program. PUBLISH.cmd copies it into the web folder as agent-package.</summary>
    public string Folder => config["DataEngineering:AgentPackagePath"] is { Length: > 0 } p ? p : Path.Combine(env.ContentRootPath, "agent-package");

    public (bool Ok, string Reason) Availability()
    {
        if (!Directory.Exists(Folder)) return (false, $"The agent program is not on this server ({Folder}). Publish with PUBLISH.cmd, which copies it there, or set DataEngineering:AgentPackagePath.");
        if (!File.Exists(Path.Combine(Folder, "DataEngineering.Runtime.dll"))) return (false, $"{Folder} does not contain DataEngineering.Runtime.dll; copy the contents of publish\\agent there.");
        return (true, "");
    }

    /// <summary>Where CSV exports go by default on each kind of server.</summary>
    public static string DefaultOutputRoot(AgentTarget target, string agentName) => target switch
    {
        AgentTarget.Linux => $"/var/lib/dataforge-agent-{SafeName(agentName)}/output",
        AgentTarget.Docker => "/data/output",
        _ => @"D:\DataForge\Exports",
    };

    public async Task<string> CreateTicketAsync(string agentName, string token, string controlPlaneUrl, string outputRoot, string createdBy, AgentTarget target = AgentTarget.Windows)
    {
        var id = Convert.ToHexString(RandomNumberGenerator.GetBytes(24)).ToLowerInvariant();
        var ticket = new AgentPackageTicket(agentName, token, controlPlaneUrl.TrimEnd('/'), outputRoot, createdBy, DateTimeOffset.UtcNow + Lifetime, target);
        var sealedTicket = Protector.Protect(System.Text.Json.JsonSerializer.Serialize(ticket));
        await shared.SetAsync("agent-package:" + id, System.Text.Json.JsonSerializer.Serialize(sealedTicket), Lifetime);
        return id;
    }

    /// <summary>Single use: the ticket is removed when taken, on whichever web server serves the download.</summary>
    public async Task<AgentPackageTicket?> TakeAsync(string id, string userName)
    {
        if (id.Length != 48 || !id.All(Uri.IsHexDigit)) return null;
        if (await shared.TakeAsync("agent-package:" + id) is not { } json) return null;
        AgentPackageTicket? t;
        try { t = System.Text.Json.JsonSerializer.Deserialize<AgentPackageTicket>(Protector.Unprotect(System.Text.Json.JsonSerializer.Deserialize<string>(json)!)); }
        catch (System.Security.Cryptography.CryptographicException) { return null; }
        return t is not null && t.Expires > DateTimeOffset.UtcNow && string.Equals(t.CreatedBy, userName, StringComparison.OrdinalIgnoreCase) ? t : null;
    }

    public static string SafeName(string name) => new(name.Select(c => char.IsLetterOrDigit(c) || c is '-' or '_' ? c : '-').ToArray());

    /// <summary>Writes the installer zip to a temporary file and returns its path.</summary>
    public async Task<string> BuildAsync(AgentPackageTicket t, CancellationToken ct)
    {
        var path = Path.Combine(Path.GetTempPath(), $"dataforge-agent-{Guid.NewGuid():N}.zip");
        await using (var fs = File.Create(path))
        using (var zip = new ZipArchive(fs, ZipArchiveMode.Create))
        {
            var root = Path.GetFullPath(Folder);
            foreach (var file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
            {
                var rel = Path.GetRelativePath(root, file).Replace('\\', '/');
                if (rel.Equals("appsettings.json", StringComparison.OrdinalIgnoreCase) || rel.StartsWith("logs/") || rel.StartsWith("work/")) continue;
                zip.CreateEntryFromFile(file, "agent/" + rel, CompressionLevel.Optimal);
            }
            var windows = t.Target == AgentTarget.Windows;
            void Text(string name, string body, bool executable = false)
            {
                var entry = zip.CreateEntry(name, CompressionLevel.Optimal);
                if (executable) entry.ExternalAttributes = Convert.ToInt32("100755", 8) << 16;   // keeps +x when unzipped on Linux
                using var w = new StreamWriter(entry.Open(), new UTF8Encoding(false));
                var lf = body.Replace("\r\n", "\n");
                w.Write(windows ? lf.Replace("\n", "\r\n") : lf);
            }
            string Fill(string body) => body.Replace("{{SERVICE}}", "dataforge-agent-" + SafeName(t.AgentName).ToLowerInvariant())
                .Replace("{{NAME}}", t.AgentName).Replace("{{SAFE}}", SafeName(t.AgentName).ToLowerInvariant()).Replace("{{URL}}", t.ControlPlaneUrl).Replace("{{OUT}}", t.OutputRoot);
            if (t.Target != AgentTarget.Windows)
            {
                // Linux and Docker: settings as environment variables in agent.env (never inside the program folder or image).
                Text("agent.env", string.Join("\n", new[]
                {
                    "# Daxora ETL agent settings. Contains the access token: keep this file private (mode 600).",
                    $"Agent__ControlPlaneUrl={t.ControlPlaneUrl}",
                    $"Agent__Token={t.Token}",
                    $"Agent__Name={t.AgentName}",
                    $"Agent__WorkPath={(t.Target == AgentTarget.Docker ? "/data/work" : $"/var/lib/dataforge-agent-{SafeName(t.AgentName).ToLowerInvariant()}/work")}",
                    $"Agent__OutputRoot={t.OutputRoot}",
                    "Agent__PollSeconds=5",
                    "",
                }));
                if (t.Target == AgentTarget.Linux)
                {
                    Text("install.sh", Fill(InstallSh), executable: true);
                    Text("uninstall.sh", Fill(UninstallSh), executable: true);
                    Text("README.txt", Fill(ReadmeLinux));
                }
                else
                {
                    Text("Dockerfile", Fill(Dockerfile));
                    Text("docker-compose.yml", Fill(Compose));
                    Text(".dockerignore", "agent.env\n*.md\nREADME.txt\n");
                    Text("README.txt", Fill(ReadmeDocker));
                }
                return path;
            }
            var settings = new
            {
                Agent = new { t.ControlPlaneUrl, t.Token, Name = t.AgentName, WorkPath = "work", t.OutputRoot, PollSeconds = 5 },
                Logging = new { LogLevel = new { Default = "Information", Microsoft = "Warning" }, Format = "simple", File = new { Path = "logs", RetainDays = 14 } },
            };
            Text("agent/appsettings.json", JsonSerializer.Serialize(settings, new JsonSerializerOptions { WriteIndented = true }));
            Text("install.cmd", InstallCmd);
            Text("install.ps1", InstallPs1.Replace("{{SERVICE}}", "DataForgeAgent-" + SafeName(t.AgentName)).Replace("{{NAME}}", t.AgentName).Replace("{{URL}}", t.ControlPlaneUrl));
            Text("uninstall.cmd", UninstallCmd.Replace("{{SERVICE}}", "DataForgeAgent-" + SafeName(t.AgentName)));
            Text("README.txt", Readme.Replace("{{NAME}}", t.AgentName).Replace("{{URL}}", t.ControlPlaneUrl).Replace("{{OUT}}", t.OutputRoot));
        }
        return path;
    }

    private const string InstallCmd = """
        @echo off
        rem Daxora ETL agent installer. Right-click and choose "Run as administrator".
        net session >nul 2>&1
        if errorlevel 1 (
          echo.
          echo Please right-click install.cmd and choose "Run as administrator".
          echo.
          pause
          exit /b 1
        )
        powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0install.ps1" %*
        echo.
        pause
        """;

    private const string UninstallCmd = """
        @echo off
        net session >nul 2>&1
        if errorlevel 1 ( echo Please right-click uninstall.cmd and choose "Run as administrator". & pause & exit /b 1 )
        sc.exe stop "{{SERVICE}}" >nul 2>&1
        timeout /t 3 /nobreak >nul
        sc.exe delete "{{SERVICE}}"
        echo The service was removed. Delete the agent folder if you no longer need it, and revoke the agent in Daxora ETL (Admin ^> Runtime Settings).
        pause
        """;

    private const string InstallPs1 = """
        # Daxora ETL agent "{{NAME}}" - installs as a Windows service that starts with Windows and restarts on failure.
        # Usage (from install.cmd, as administrator):  install.cmd [-InstallFolder D:\DataForge\Agent]
        param([string] $InstallFolder = "C:\DataForge\Agent-{{NAME}}")
        $ErrorActionPreference = "Stop"
        $service = "{{SERVICE}}"
        $source = Join-Path $PSScriptRoot "agent"

        Write-Host "Installing Daxora ETL agent '{{NAME}}' to $InstallFolder" -ForegroundColor Cyan

        # 1. .NET 8 (ASP.NET Core runtime) must be present.
        $runtimes = & dotnet --list-runtimes 2>$null
        if (-not ($runtimes | Select-String "Microsoft.AspNetCore.App 8\.")) {
          throw ".NET 8 ASP.NET Core Runtime (x64) is not installed. Install it from https://dotnet.microsoft.com/download/dotnet/8.0 and run install.cmd again."
        }

        # 2. Stop an earlier copy, then copy the program.
        if (Get-Service $service -ErrorAction SilentlyContinue) { Stop-Service $service -Force; Start-Sleep 2 }
        New-Item -ItemType Directory -Force -Path $InstallFolder | Out-Null
        Copy-Item -Path (Join-Path $source "*") -Destination $InstallFolder -Recurse -Force

        # 3. Settings: absolute work and output folders; only SYSTEM and Administrators can read the token.
        $settingsPath = Join-Path $InstallFolder "appsettings.json"
        $settings = Get-Content $settingsPath -Raw | ConvertFrom-Json
        $settings.Agent.WorkPath = Join-Path $InstallFolder "work"
        New-Item -ItemType Directory -Force -Path $settings.Agent.WorkPath, $settings.Agent.OutputRoot | Out-Null
        $settings | ConvertTo-Json -Depth 6 | Set-Content -Encoding UTF8 $settingsPath
        icacls $settingsPath /inheritance:r /grant:r "SYSTEM:R" "Administrators:F" | Out-Null

        # 4. Can this server reach Daxora ETL?
        try { Invoke-WebRequest -Uri "{{URL}}/healthz" -UseBasicParsing -TimeoutSec 15 | Out-Null; Write-Host "Reached {{URL}}." -ForegroundColor Green }
        catch { Write-Warning "Could not reach {{URL}} from this server ($($_.Exception.Message)). The service is installed anyway and keeps retrying; check the firewall or proxy." }

        # 5. The Windows service.
        $exe = Join-Path $InstallFolder "DataEngineering.Runtime.exe"
        if (Get-Service $service -ErrorAction SilentlyContinue) { sc.exe delete $service | Out-Null; Start-Sleep 2 }
        sc.exe create $service binPath= "`"$exe`" --contentRoot `"$InstallFolder`"" start= delayed-auto DisplayName= "Daxora ETL Agent ({{NAME}})" | Out-Null
        sc.exe description $service "Runs Daxora ETL pipelines. Talks to {{URL}} over HTTPS (outbound only)." | Out-Null
        sc.exe failure $service reset= 86400 actions= restart/10000/restart/30000/restart/60000 | Out-Null
        Start-Service $service
        Start-Sleep 5
        if ((Get-Service $service).Status -ne "Running") { throw "The service did not stay running. See $InstallFolder\logs for the reason." }
        Write-Host ""
        Write-Host "Done. Agent '{{NAME}}' is running and appears as Online in Daxora ETL (Admin > Runtime Settings) within a minute." -ForegroundColor Green
        Write-Host "You can delete this downloaded folder now; it contains the agent's access token."
        """;

    private const string Readme = """
        Daxora ETL agent "{{NAME}}"
        ==========================

        This package installs a Daxora ETL runtime agent: a Windows service that runs pipelines.
        It is already set up for {{URL}}; nothing needs to be typed in.

        Install
          1. Copy this folder to the server that should run pipelines (ideally close to your databases).
          2. Right-click install.cmd and choose "Run as administrator".
          Optional: install.cmd -InstallFolder D:\DataForge\Agent   (default C:\DataForge\Agent-{{NAME}})

        Needs
          - Windows Server 2016 or later with the .NET 8 ASP.NET Core Runtime (x64)
          - Outbound HTTPS to {{URL}} (no inbound ports)
          - Network access to the databases, files and APIs its pipelines use
          - CSV exports are written under {{OUT}}

        Security
          This package contains the agent's access token. Keep it like a password and delete it after installing.
          To stop the agent for good, run uninstall.cmd and click Revoke for it in Daxora ETL (Admin > Runtime Settings).
        """;

    private const string InstallSh = """
        #!/usr/bin/env bash
        # Daxora ETL agent "{{NAME}}": installs a systemd service. Run as root:  sudo ./install.sh [/opt/dataforge/agent-{{SAFE}}]
        set -euo pipefail
        DIR="${1:-/opt/dataforge/agent-{{SAFE}}}"
        SERVICE="{{SERVICE}}"
        DATA="/var/lib/dataforge-agent-{{SAFE}}"
        HERE="$(cd "$(dirname "$0")" && pwd)"
        [ "$(id -u)" -eq 0 ] || { echo "Run as root: sudo ./install.sh"; exit 1; }

        # 1. .NET 8 (ASP.NET Core runtime)
        if ! command -v dotnet >/dev/null || ! dotnet --list-runtimes | grep -q "Microsoft.AspNetCore.App 8\."; then
          echo ".NET 8 ASP.NET Core Runtime is not installed. Ubuntu/Debian: apt-get install -y aspnetcore-runtime-8.0  RHEL: dnf install -y aspnetcore-runtime-8.0"
          exit 1
        fi
        DOTNET="$(command -v dotnet)"

        # 2. A dedicated low-privilege account, the program and its data folders
        id dataforge >/dev/null 2>&1 || useradd --system --no-create-home --shell /usr/sbin/nologin dataforge
        systemctl stop "$SERVICE" 2>/dev/null || true
        mkdir -p "$DIR" "$DATA/work" "{{OUT}}" /etc/dataforge
        cp -r "$HERE/agent/." "$DIR/"
        install -m 600 -o root -g root "$HERE/agent.env" "/etc/dataforge/$SERVICE.env"
        chown -R dataforge:dataforge "$DATA" "{{OUT}}"

        # 3. Can this server reach Daxora ETL?
        if command -v curl >/dev/null; then
          curl -fsS --max-time 15 "{{URL}}/healthz" >/dev/null && echo "Reached {{URL}}." || echo "WARNING: could not reach {{URL}}; the service keeps retrying. Check the firewall or proxy."
        fi

        # 4. The service
        cat > "/etc/systemd/system/$SERVICE.service" <<UNIT
        [Unit]
        Description=Daxora ETL Agent ({{NAME}})
        After=network-online.target
        Wants=network-online.target

        [Service]
        WorkingDirectory=$DIR
        ExecStart=$DOTNET $DIR/DataEngineering.Runtime.dll --contentRoot $DIR
        EnvironmentFile=/etc/dataforge/$SERVICE.env
        Environment=Logging__File__Path=$DATA/logs
        User=dataforge
        Restart=always
        RestartSec=10
        NoNewPrivileges=true
        ProtectSystem=strict
        ReadWritePaths=$DATA {{OUT}}
        PrivateTmp=true

        [Install]
        WantedBy=multi-user.target
        UNIT
        systemctl daemon-reload
        systemctl enable --now "$SERVICE"
        sleep 5
        systemctl is-active --quiet "$SERVICE" || { echo "The service did not stay running: journalctl -u $SERVICE"; exit 1; }
        echo
        echo "Done. Agent '{{NAME}}' is running and appears as Online in Daxora ETL (Admin > Runtime Settings) within a minute."
        echo "Delete this downloaded folder now; agent.env holds the access token (a copy is in /etc/dataforge, readable by root only)."
        """;

    private const string UninstallSh = """
        #!/usr/bin/env bash
        set -euo pipefail
        [ "$(id -u)" -eq 0 ] || { echo "Run as root: sudo ./uninstall.sh"; exit 1; }
        systemctl disable --now "{{SERVICE}}" 2>/dev/null || true
        rm -f "/etc/systemd/system/{{SERVICE}}.service" "/etc/dataforge/{{SERVICE}}.env"
        systemctl daemon-reload
        echo "Removed. Delete /opt/dataforge/agent-{{SAFE}} and /var/lib/dataforge-agent-{{SAFE}} if no longer needed, and revoke the agent in Daxora ETL."
        """;

    private const string ReadmeLinux = """
        Daxora ETL agent "{{NAME}}" (Linux)
        ==================================

        Already set up for {{URL}}; nothing needs to be typed in.

        Install
          1. Copy this folder to the Linux server (Ubuntu 20.04+, Debian 11+, RHEL 8+ or similar).
          2. sudo ./install.sh                (installs to /opt/dataforge/agent-{{SAFE}}; pass another folder as the first argument)

        Needs: .NET 8 ASP.NET Core Runtime, outbound HTTPS to {{URL}}, and network access to the databases its pipelines use.
        Runs as the low-privilege user "dataforge" under systemd; restarts on failure; logs: journalctl -u {{SERVICE}}.
        CSV exports are written under {{OUT}}.

        Security: agent.env holds the access token. Delete this folder after installing.
        Remove: sudo ./uninstall.sh, then click Revoke for the agent in Daxora ETL.
        """;

    private const string Dockerfile = """
        # Daxora ETL agent "{{NAME}}". The settings (and token) come from agent.env at run time, never from the image.
        FROM mcr.microsoft.com/dotnet/aspnet:8.0
        # Optional: Python steps need Python 3 with pandas.  docker compose build --build-arg INSTALL_PYTHON=true
        ARG INSTALL_PYTHON=false
        RUN if [ "$INSTALL_PYTHON" = "true" ]; then apt-get update && apt-get install -y --no-install-recommends python3 python3-pandas && rm -rf /var/lib/apt/lists/*; fi
        WORKDIR /app
        COPY agent/ /app/
        RUN useradd --system --uid 10001 dataforge && mkdir -p /data/work /data/output /data/logs && chown -R dataforge /data
        USER dataforge
        ENV Logging__File__Path=/data/logs
        ENTRYPOINT ["dotnet", "/app/DataEngineering.Runtime.dll", "--contentRoot", "/app"]
        """;

    private const string Compose = """
        # Daxora ETL agent "{{NAME}}":  docker compose up -d --build
        services:
          agent:
            build: .
            image: dataforge-agent:latest
            container_name: dataforge-agent-{{SAFE}}
            env_file: agent.env
            restart: unless-stopped
            volumes:
              - dataforge-agent-{{SAFE}}:/data
        volumes:
          dataforge-agent-{{SAFE}}:
        """;

    private const string ReadmeDocker = """
        Daxora ETL agent "{{NAME}}" (Docker)
        ===================================

        Already set up for {{URL}}; nothing needs to be typed in.

        Run
          docker compose up -d --build
          docker compose logs -f            (it should say "Runtime agent starting")
        With Python steps:  docker compose build --build-arg INSTALL_PYTHON=true && docker compose up -d

        Kubernetes / other orchestrators: build the image from this folder and pass the variables in agent.env
        as a Secret (envFrom). The image itself contains no token.

        Needs: outbound HTTPS from the container to {{URL}}, and network access to the databases its pipelines use.
        Exports and work files are in the volume dataforge-agent-{{SAFE}} (/data/output inside the container).

        Security: agent.env holds the access token. Keep it out of source control; .dockerignore keeps it out of the image.
        Remove: docker compose down -v, then click Revoke for the agent in Daxora ETL.
        """;
}
