# Deployment and multi-tenant architecture

## Deployment shapes

| Shape | Metadata | Tenants | Web servers | Typical use |
|---|---|---|---|---|
| **On-prem, single server** | Files (`App_Data`) or SQL Server | `default` only | 1 | Department / pilot |
| **On-prem, high availability** | SQL Server | `default` only | 2+ behind a load balancer | Production for one organisation |
| **Private cloud / SaaS** | SQL Server (Azure SQL or managed) | Many, one per customer | 2+ | Several organisations on one deployment |

Runtime agents always run close to the data (on-prem servers, VMs or containers) and only make outbound HTTPS calls to the web app.

## Data separation

* **Database** `BI_NextGen_Metadata`, schema `de`: every entity table has `tenant_id` + `id` as its primary key.
  Every query the app runs filters on `tenant_id`; a tenant can never read or change another tenant's rows.
* **`de.tenants`** lists tenants: `id`, `name`, `host` (the web address that tenant uses), `is_active`.
  A request for `acme.de.example.com` works only with tenant `acme`; unknown hosts use `default`.
* **Files** (uploads, packages, run logs, profiles, Data IQ): `DataPath` for `default`, `DataPath/tenants/{id}/…` for others.
* **Secrets**: encrypted with a per-tenant key purpose, so ciphertext copied between tenants cannot be decrypted.
* **Users, roles, connections, pipelines, schedules, agents, audit**: all per tenant. An agent token belongs to one tenant.
* **Background work** (scheduler, lease sweeper, retention): one leader instance (SQL `sp_getapplock`) loops over active tenants.

## Tables (schema `de`)

`tenants`, `users`, `connections`, `pipelines`, `pipeline_versions`, `runs`, `agents`, `watermarks`, `schedules`,
`deployments`, `notifications`, `schema_drift`, `catalog`, `trigger_tokens`, `profiles`, `models`, `settings`, `audit_log`.

Each entity table: `tenant_id`, `id`, `json` (the full record, validated with `ISJSON`), `updated_utc`, plus readable
computed columns (for example `de.users.user_name, role, is_disabled, last_login_at`; `de.runs.status, rows_written, ended_at`).
Query them directly in SSMS or reporting tools, for example:

```sql
SELECT tenant_id, pipeline_name, status, rows_written, ended_at FROM de.runs ORDER BY ended_at DESC;
SELECT tenant_id, user_name, role, is_disabled, last_login_at FROM de.users;
```

## Adding a tenant (cloud)

1. `INSERT de.tenants (id, name, host) VALUES (N'acme', N'Acme LLC', N'acme.de.example.com');`
2. Point DNS for `acme.de.example.com` at the load balancer (wildcard certificate `*.de.example.com`).
3. Open `https://acme.de.example.com/setup` and create that tenant's first administrator.
4. Register that tenant's runtime agent(s) from its Admin › Runtime Settings, with `ControlPlaneUrl=https://acme.de.example.com`.

## Upgrading from 1.3 (two-table layout)

On first start, rows in `dbo.de_documents` / `dbo.de_audit` are copied into the new tables under tenant `default`.
The old tables are left untouched; drop them after checking the new ones.
