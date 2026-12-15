# Deploying Daxora ETL

Two programs:

| Program | Where | Needs network to |
| --- | --- | --- |
| **Web** (`DataEngineering.Web`): UI, scheduler, agent API, Data IQ | one server (run exactly one instance) | users (HTTPS), SMTP, LLM endpoint |
| **Runtime agent** (`DataEngineering.Runtime`) | one or more servers near the data | the web server (HTTPS, outbound only), source and target databases, REST APIs |

Agents only make outbound calls to the web server, so they work behind firewalls.

## 1. Build

`PUBLISH.cmd` restores, builds, runs the tests and writes `publish\web` and `publish\agent` (framework-dependent; install the .NET 8 ASP.NET Core runtime on each server).

## 2. Web server

**Windows:** `deploy\windows\install-web.ps1 -Folder <publish\web copy> -DataPath D:\BIData -Url https://+:443 -CertThumbprint <cert>`. This creates a service running as a virtual account with modify rights on the data folder only, restarts it on failure, and writes `appsettings.Production.json`.

**Linux:** copy `publish/web` to `/opt/bi-nextgen/web`, install `deploy/linux/bi-nextgen-web.service`, and put nginx in front with `deploy/linux/nginx-site.conf` (WebSockets must be passed through for Blazor).

Then open the site, complete `/setup` (first administrator), and configure Email, LLM and Runtime settings. `/healthz` answers `healthy | degraded | unhealthy` without signing in, for load balancers and monitoring.

## 3. Runtime agents

The web server includes a **built-in agent**, so pipelines run with nothing else installed. Add agents to run more pipelines at once, to run next to databases in other networks, or to keep Production runs on separate servers.

**One-click (recommended):** Admin › Runtime Settings › **Add an agent**. Choose a name, optional pool, and where it runs:

| Runs on | The download contains | The administrator runs |
|---|---|---|
| Windows server | the agent, `install.cmd` / `install.ps1`, `uninstall.cmd` | right-click `install.cmd` › Run as administrator (installs a Windows service that restarts on failure) |
| Linux server | the agent, `agent.env`, `install.sh` / `uninstall.sh` | `sudo ./install.sh` (systemd service, runs as the low-privilege user `dataforge`) |
| Docker / Kubernetes | the agent, `Dockerfile`, `docker-compose.yml`, `agent.env` | `docker compose up -d --build` (or build the image and pass `agent.env` as a Secret) |

Every package is already filled in with the Daxora ETL address, the agent's name and a new access token: nothing to type. The agent program is the same portable .NET 8 build for all three; only the installer differs. The download link works once, for the administrator who created it, within 15 minutes (audited as `agent.package`). The package holds the token: delete it after installing. To retire an agent, run its uninstaller and click **Revoke**.

The web server serves packages from `agent-package` next to the web program (PUBLISH.cmd copies `publish\agent` there). If the web app runs elsewhere (another folder, a container), point `DataEngineering:AgentPackagePath` at a copy of `publish\agent`. Set **Public address** in Runtime Settings to the HTTPS address agents should call (inside Docker or behind a proxy the browser's address may differ).

**Manual (advanced):** "Create agent, show token only", then:


- **Windows:** `deploy\windows\install-agent.ps1 -Folder <publish\agent copy> -ControlPlaneUrl https://etl.corp.local -Name etl-prod-01 -Token deagent_… -OutputRoot D:\BIExports`. The settings file holding the token is readable by SYSTEM and Administrators only.
- **Linux:** `deploy/linux/bi-nextgen-agent.service` plus `/etc/bi-nextgen/agent.env` (mode 600, from `agent.env.example`).

The agent needs network access to the databases and APIs its pipelines use. Database drivers (SqlClient, Oracle) ship inside the agent.

## 4. Environments

Install one web server per environment (Development, QA, Production) and set **Admin › Runtime Settings › This installation is** accordingly. Promote pipelines with **Deployments › Export** (a `.derelease` file) and **Import release** in the next environment, mapping connections there.

## 5. Backup and restore

**Admin › Backup** downloads metadata, encryption keys, packages, run logs, profiles and Data IQ (uploads optional). The file contains the keys that decrypt connection secrets: store it like a password vault export. To restore, stop the web server, replace the data folder with the backup's contents, and start it again.

## 6. Security checklist

- HTTPS only (Kestrel certificate or a TLS proxy). HSTS is on outside Development.
- Content-Security-Policy: no inline or third-party script, frames denied.
- Cookies: HttpOnly, SameSite=Strict, Secure over HTTPS; 10-hour sliding sessions; 5 failed sign-ins lock an account for 15 minutes.
- Secrets are encrypted at rest (ASP.NET Data Protection) and leave the web server only inside a run lease to an authenticated agent.
- Agents authenticate with hashed bearer tokens. Revoking a token stops the agent at its next call.
- REST sources refuse link-local and cloud-metadata addresses and never follow a next link to another host.
