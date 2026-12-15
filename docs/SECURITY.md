# Daxora ETL security overview

This describes the security controls as they are implemented (version 1.46), for security reviews and questionnaires.
Where a control depends on how Daxora ETL is installed, the hardening step is named. File references are to the source.

## Architecture in one paragraph

Daxora ETL runs on the customer's own servers. The web application holds metadata (connections, pipelines, users,
audit) in files or in SQL Server. Runtime agents run close to the data, make only outbound HTTPS calls to the web
application, and are the only component that reads source data and writes targets. No data or metadata is sent to
Daxora ETL's makers. AI features are off until an administrator connects a language model of their choice.

## Identity and access

| Control | Implementation |
|---|---|
| Local passwords | PBKDF2 with HMAC-SHA512, 100,000 iterations, random 128-bit salt (ASP.NET Core Identity v3 format); rehashed when the format improves |
| Password policy | At least 10 characters, three of four character classes, must not contain the user name |
| Lockout | 5 failed attempts lock the account for 15 minutes; failures are audited |
| Single sign-on | OpenID Connect (authorization code + PKCE; issuer, audience, expiry and nonce checked) and SAML 2.0 (signed responses only, SHA-256; signature-wrapping, duplicate-ID, audience, recipient, request and time checks; each assertion accepted once) |
| Roles from groups | Entra ID / Okta groups or app roles map to roles at every sign-in; optionally only mapped groups may sign in; Entra groups overage resolved through Microsoft Graph |
| Provisioning | SCIM 2.0 with a bearer token stored only as a SHA-256 hash; manages only accounts that sign in through the identity provider; never removes the last administrator |
| Break-glass | Single sign-on never signs into a local account that has a password, so a local administrator cannot be taken over through the identity provider |
| Sessions | Cookie `bi.de.auth`: HttpOnly, SameSite=Strict, Secure (HTTPS-only outside development), 10 hours sliding; every request re-checks a security stamp, so a role change, disable or password reset ends existing sessions |
| Authorisation | Four roles (Administrator, Data engineer, Operator, Viewer) with explicit permissions, checked server-side on every service call; project roles (Owner, Editor, Viewer) for project-scoped work |

## Secrets and encryption

* Connection passwords, API keys, client secrets and model keys are encrypted at rest with ASP.NET Core Data
  Protection (AES-256-CBC with HMAC-SHA256, rotating keys); each tenant has its own key purpose. They are decrypted only
  on the server, only for the call that needs them, and never shown again in the interface.
* Agent tokens, SCIM tokens and trigger tokens are stored only as SHA-256 hashes and compared in constant time.
* Secrets reach an agent inside its run lease over TLS and are held in memory for that run.
* **Hardening:** the Data Protection key ring itself is encrypted at rest only when a certificate is configured
  (`KeyCertificateThumbprint`), or by Windows DPAPI when keys are kept in a folder on Windows. When keys are kept in SQL
  Server, or on Linux, configure a certificate; otherwise anyone who can read both the metadata database and the key
  table can decrypt the secrets.

## Transport and browser protections

* HTTPS redirection and HSTS outside development. Sign-in cookies are HTTPS-only by default; a plain-HTTP install on a
  trusted network must opt out explicitly (`DataEngineering:RequireHttps = false`).
* Headers on every response: Content-Security-Policy (`script-src 'self'`, no inline script, `frame-ancestors 'none'`),
  X-Frame-Options DENY, X-Content-Type-Options nosniff, Referrer-Policy same-origin, Permissions-Policy denying camera,
  microphone, location and payment. Forms carry anti-forgery tokens.
* Outbound API calls (REST and business-app connectors) refuse cloud instance-metadata addresses (169.254.0.0/16,
  IPv6 link-local, fd00:ec2::254), checked after DNS resolution at connection time. Private network addresses stay
  reachable, because internal APIs are normal sources.
* Database connections use the driver's TLS settings from the connection form; SFTP host keys are pinned by
  fingerprint.

## Data protection

* Sensitive columns (flagged in the catalog, by profiling, or by name) are masked (`••••`) for everyone except
  administrators and users explicitly allowed to see them; those views are audited. Masking follows column names, not
  values copied into new columns.
* Packages (compiled pipelines) are verified by SHA-256 on the agent before running; deployments check them too.
* Loads run in one database transaction where the target supports it; a failed load leaves the previous data.

## AI and language models

* Off until an administrator configures a model endpoint (OpenAI-compatible, Azure OpenAI, Anthropic or a local model).
* By design, model output is advice shown to a person: suggested steps go through the same compiler and validation as
  hand-made ones, and SQL steps are translated by Daxora ETL rather than executed as written. This is a design rule
  verified by code review, not by a separate runtime check.
* What a model sees: column names and types, and up to three sample values per column only when allowed; personal
  data is redacted before sending (on by default, `RedactPii`). Token use is metered per model connection, with an
  optional monthly budget.

## Python steps

Off by default; only administrators may write them. They run in a separate process under the service account, with a
time limit (600 s default), a memory limit (4 GB default) and an allow-list of modules; modules that reach the
operating system, network or other processes (os, sys, subprocess, socket, requests, pickle, …) can never be allowed.
This limits mistakes; it is not a sandbox against a hostile administrator.

## Audit

Sign-ins (with failure reasons), user and role changes, settings changes, connection and pipeline changes,
deployments, runs, backups, sensitive-data views, provisioning and lineage settings are written to the audit log.
There is no interface or API to edit or delete entries; entries older than the retention period (365 days by default,
30 to 3,650) are purged, and the purge itself is audited.

## Backups and upgrades

* A backup contains the metadata, the audit trail and the Data Protection key ring (so it can be restored), optionally
  with uploaded files. **It therefore holds both the encrypted secrets and the keys to decrypt them: store backups
  like the server itself (restricted, encrypted storage).** Only administrators can download one, and every download is
  audited.
* Before an upgrade changes stored data, Daxora ETL takes a backup automatically; an older version refuses to start on
  newer data.

## Uploads

Uploaded files (up to 250 MB by default) are stored under the data folder and read only by the readers for their type
(CSV, Excel, JSON, Parquet); they are never executed.

## Known limits

* On an install with several web servers, the SAML replay check is read-then-write: two posts of the same response
  within milliseconds could both be accepted.
* The certificate-based key encryption described above is opt-in.
* Daxora ETL has not yet been through an independent penetration test or a SOC 2 / ISO 27001 audit.

## Reporting a vulnerability

Send details to the security contact of your Daxora ETL supplier. Please include the version, the steps to reproduce,
and whether the issue needs a signed-in user.
