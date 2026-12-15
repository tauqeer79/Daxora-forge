# Daxora frontend migration inventory

The adjacent JSON lists all 81 Razor page components, their routes, injected services and named handlers, plus 44 literal HTTP route registrations found in this source revision. It includes the inspected NxtBI web package manifest dependencies. Counts exclude runtime-generated routes and middleware behavior.

| User workflow | Available independently of Blazor | Remaining frontend dependency |
| --- | --- | --- |
| Source and destination | List connections, submit connection configuration, test a saved connection, discover catalog objects | Connector-specific form rendering, draft probing, file uploads and ownership-management parity |
| Intelligent discovery | Submit selected objects, request profiling and optional GovAI analysis, list job progress, cancel | Object selection and filtering, model list and progress presentation |
| Model and warehouse review | Read typed review by target, schema and aggregate policy; submit approval against the reviewed revision | Manual relationship change, evidence remeasurement, override reason, and model design edits use direct application-service calls in ModelDesigner |
| Pipeline design | Read and save editable pipeline definitions by identifier | PipelineDesigner coordinates preview, development auto-deployment on save, validation messages, quick schedules, and run-after-save navigation. The HTTP save route saves a draft and returns its version |
| Runtime and publication | Poll job summaries, cancel, request a full version refresh, read publications and individual run manifests. Existing agent endpoints and token-based triggers continue to work | Scenario builder, schedule editing, full run diagnostics, historical browser navigation |
| Governance and administration | Selected existing endpoints cover lineage, agent operations, metrics, SSO and backup | Catalog, quality triage, administration, policies, AI settings and many operation forms still inject services directly |
 
## Architecture

Keep authorization, credential handling, model approval, version selection, relationship verification, retries and warehouse activation in .NET. Reuse the warehouse v1 API from a same-origin client. Obtain the configured antiforgery header and token from the session endpoint before cookie-authenticated writes. Connection lists return capabilities and identifiers without connection settings or secrets.

Use the NxtBI frontend's React, TypeScript and Vite structure for a future client. React Router can represent the existing deep links. TanStack Query can poll durable job state and invalidate the warehouse view after activation. XYFlow can render designer nodes while the server continues to own compilation, dependency ordering and validation. Existing Daxora browser dependencies include Blazor server circuits, app.js, flow.js, theme.js and project CSS. Test diagram layout, focus, reconnect and navigation separately from API parity.

## First migration acceptance tests

1. Load the same publication in both clients and compare source mappings, table grain, dates, units and logical relationships.
2. Exercise the same project and permission boundaries with an administrator, an engineer and a viewer. Keep the application service as the authority for every endpoint.
3. Cover stale revisions, missing antiforgery tokens, rejected writes and reconnect after closing the browser.
4. Compare an edited pipeline's compiled version, environment-specific deployment result and run status with the existing designer before switching that route.
5. Repeat the held-out financial totals and cancelled multi-table replacement tests before porting additional pages.

The migration has not started. The ETL and NxtBI source trees remain separate.
