# Daxora ETL

*From raw data to trusted warehouse.* (Formerly "BI NextGen Data Engineering".)

Standalone .NET 8 Blazor Server platform, with no dependency on BI NextGen Analytics. Technical names (solution, namespaces, the `%ProgramData%\\BI-NextGen` settings folder, `BI_NEXTGEN_CONFIG`, the `BI_NextGen_Metadata` database) are unchanged so existing installations upgrade in place.

**Status: slices 0 to 3 complete** (foundation; first pipeline; incremental, upsert, retries; profiling, relationships, AI analysis and model designer). See the delivery plan for slices 4 to 8.

## Next — Projects first: a project-bound workspace
- **Projects are the start page** (sign-in lands on Projects; the logo opens it). Open a project and you are inside it: the left menu shows the project (colour, name, "All projects" to leave) and only what is built within it: Flow, Data sources, Quick load, Pipelines, Scenarios, Runs, Dashboards, Ask your data, then Build, Run & monitor, Explore & govern and Analyse & AI. Every list is limited to the project, and what you create lands in it. Outside a project the menu holds only what spans projects: Projects, Home, Needs attention, Runs, Freshness, Monitoring, the Learning guide and Admin.
- **Flow canvas** on the project page, Dataiku-style: four lanes, Data → Preparation → Outputs → Models & insights, with lines showing what reads what. Each pipeline box lists its preparation tools as coloured chips (clean, shape, rule, compute, join, code, AI) plus its quality rules, the last run's state and a Run button. Outputs show freshness; models trained on the project's data (or scoring inside its pipelines) and the project's dashboards and charts appear on the right. "Run all" starts the project's scenario. Tabs keep Items (move things in and out), Members and Settings.
- **Project cards** carry a light tint of the project's colour, an icon chosen from the subject (predictions, weather, sales, customers, warehouse, marketing, quality…), icon counters and, at the bottom, the members as small initial circles (owners first; hover shows the name and project role; "+N" beyond six).
- **The canvas talks to the Copilot**: the + on each lane opens the Copilot with the right command ready (add data, create a pipeline from a source, load into the warehouse, train a model), "Prepare this…" on a data box starts a pipeline from it, and clicking a pipeline box chooses it, so "remove duplicate rows" opens that pipeline in the designer with the step drafted (`/pipelines/{id}?step=…`). The Copilot also understands "connect a new data source", "run all" / "run scenario X" (runs the project's scenario after a click), "create a scenario that runs X and Y in parallel", "schedule X nightly", "train a model to predict churn", "forecast the next 12 months of sales", "profile customers.csv" and "quick load", each leading to the right page or action.
- **Project roles like Dataiku's levels** (project › Members): **Owner** (members, settings, hand-over), **Editor** (builds and changes items), **Operator** (runs pipelines and scenarios, changes nothing), **Viewer** (looks only; cannot run) and **Dashboard only** (sees the project's dashboards and charts and nothing else: the menu shrinks to Project, Dashboards and Charts, and the project page lists them as cards). An owner can **hand the project over** to another member (they become an owner, the previous owner steps down to editor; audited as `project.transfer`). A project always keeps at least one owner; administrators see every project as owners.
- **Shared space**: items outside any project are listed from a card on the Projects page; opening it shows the same project menu titled "Shared space", so they can be tidied or moved into a project.

## Guided workspace (2026-10-16): one request, six stages, inside the project Overview

A person types what they want in plain words on the project Overview, for example *"Take my sales data, combine it with customer
information, clean duplicates, calculate monthly revenue, save it in SQL Server and refresh every night"*, and is walked through
**Connect → Understand → Prepare → Publish → Automate → Monitor** in one place, with a side panel that shows whatever is selected
(a table, a relationship with its evidence, a step with its editor, the failed run with its explanation). Nothing is created or
written until a person approves it.

- `GuidedInterpreter` (`Application/Platform/Guided.cs`) reads the request with rules, no LLM: table words, measures, clean,
  duplicates, join, period, destination, refresh, incremental, validation. Table words are matched against **discovered** objects
  on the project's readable connections; what does not match becomes a question in the workspace, never an invented table.
- `GuidedService` orchestrates the existing services: `AutoLoadService.AnalyzeShapeAsync` + `ModelAppService` (profiles and
  relationships with measured coverage, orphans and uniqueness; decisions are recorded), `PipelineAppService`
  (`SuggestColumnsAsync`, `DescribeOtherAsync`, `PreviewOutputAsync`, `SaveAsync`), `DeploymentAppService.RequestDeployAsync`
  (deploys, or records the request when approval is required), `ScheduleAppService.SaveAsync`, `RunAppService.RunNowAsync`,
  `RunFixService` (explanation and fixes after a failure). `GuidedPlanner` turns intent + profiles + accepted relationships into
  one ordinary `PipelineDefinition` (Clean, Deduplicate, Lookup, Derive `DATE_TRUNC`, Aggregate, quality rules, upsert/incremental
  when the key, watermark and destination allow it). There is no second engine and no new designer: the created pipeline is a
  normal versioned pipeline in the project, visible under Pipelines, in the Flow and in the designer.
- Drafts (`GuidedDraft`, `guided-drafts.json`) are project-scoped, owned, versioned (a stale save is refused with who changed it),
  resumable from the Overview ("Continue where you left off"), discardable, and listed only to people who can open the project;
  every stage checks `ManagePipelines` and the project Editor role, runs need `RunPipelines`. Approvals are explicit and audited:
  plan, destination (with the create/replace summary) and the creation itself; a run asks once more. Free SQL and Python steps
  are refused in the guided editor.
- The Copilot's plan reply offers **Open the guided workspace** inside a focused project (`/projects/{id}?guided=…`); Guided and
  Advanced modes share the same definitions (the toggle is a browser preference, `bide.pref`).
- Tests (`TEST_FILTER=guided`): interpreter; scenario A (CSV → profile → clean → export → real run, 3 rows); B+D (sales +
  customers in words → evidence-based relationship, reject/approve → join + monthly totals → nightly schedule → run; nothing exists
  before Build); C+E (PostgreSQL: upsert on the key, incremental watermark, a failing quality rule explained, edited, retried, then
  one changed row read and updated in place; needs `PG_TEST_PORT`/`PG_TEST_PASSWORD`); F (resume, stale version refused, viewers
  cannot edit, discarded drafts leave the list). Browser: `notes/guided/` screenshots of the acceptance sentence end to end.

## Workspaces (2026-10-16): five workspaces, one guided Overview, admin in the top bar
- **The project sidebar is five entries**: Overview, Data & Sources, Pipelines & Automation, Insights & AI, Monitor & Govern. Each workspace's pages are tabs in a bar under the top bar (grouped: Sources · Explore · Models · Catalog; Pipelines · Automation · Reusable tools; Explore · Dashboards · Machine learning · AI tools; Operations · Quality · Governance · Deployments). Rarely used pages sit behind **Advanced tools** at the end of the bar. The map is one file, `Components/Shared/Workspaces.cs`; it drives the sidebar, the tab bar, the admin menu, the command palette and the old → new table in `notes/workspace-map.md`.
- **Every route is unchanged.** Bookmarks, deep links and the Copilot's page names all still work; only the way a page is reached moved. The tab bar shows which workspace a deep link belongs to.
- **System administration** (Organisation, Users & Roles, Connections, LLM, AI usage, Plugins, Runtime, Email, Change capture slots, Cost, Backup, Validation, Compliance, Lineage export, Audit) is a wrench menu in the top bar, shown to administrators only. Project settings and members stay in the project.
- **Guided Overview** is the project's first tab: "What would you like to do with your data?" sends the words to the Copilot, which proposes a numbered plan (connect → prepare → publish → automate) with a button per step and runs nothing; four cards (Connect data, Build a pipeline, Automate, Explore results; viewers get Browse, Runs, Explore, Ask); the journey strip Connect → Understand → Prepare → Publish → Monitor, each stage ticked from what the project really contains; and Activity and health with real counts only (sources, pipelines, latest run, last successful run, warehouse tables fresh/stale, needs attention). The Flow canvas is the second tab, unchanged.
- **Operations hub** (`/monitor`, first tab of Monitor & Govern, also in the menu outside a project): running now, failed in 24 hours, needs attention, rows written, runtime agents, plus the attention list and the latest runs.
- **Command palette**: Ctrl+K, "/" or the search button; finds pages, pipelines, datasets (catalog), tools and actions (new pipeline, add data, run everything, train a model, ask the copilot) within the open project and the user's permissions.
- **Role-aware**: tabs and workspaces appear only when the role has the permission the page needs (`RolePermissions.Has`); pages still enforce the permission themselves, so hiding is never the security. Dashboard-only members see Overview and Insights & AI (dashboards and charts) only.
- Arabic (RTL) labels for every new string; no horizontal scroll from 390 px up; the top bar compacts to icons below 1300 px; keyboard: Tab reaches every tab and workspace link, Ctrl+K opens the palette, ↑↓ and Enter choose, Esc closes.

## Performance (2026-10-15): every screen fast on a large workspace
Every page was timed with a browser script, first on the seed data and then on a generated workspace of 300 pipelines, 5,000 runs, 53 connections and 100,000 audit lines. On the seed data every page already drew in under 0.3 s. On the large workspace the slowest pages took 1.3–2.3 s each (Overview, Runs, Deployments, Pipelines) and the whole 78-page crawl took 43 s; after the changes below the crawl takes about 7.5 s and the slowest page is under 0.3 s.

- **JSON store reads copy only what a caller asks for.** `JsonCollection<T>` used to deep-copy every item of a collection (through indented JSON) on every read, behind one lock, and many pages read several collections per render. It now keeps a compact serialized copy next to each item, filters with the caller's predicate before copying (`ListAsync(where)`, `PickAsync`, `CountAsync`) and writes compact JSON. The run repository's queries, counts and "latest run per pipeline" use the new filter-first paths, as do the thirteen stores that previously listed everything and filtered afterwards.
- **Audit log and settings are cached.** The audit log is parsed incrementally (only the bytes appended since the last read), and the settings file is reread only when its timestamp or length changes, instead of on every call.
- **The attention bell is cached.** It appeared on every page and recomputed the whole attention list per render; it now keeps a 20-second per-user result that a finished run invalidates.
- **Chart data cache is bounded** (24 tables, 2 minutes), and the Runs page lists 100 rows at a time with a "Show more" button instead of rendering every run.
- **Background timers are gentler**: Monitoring refreshes every 10 s and Runs every 5 s, and a refresh never starts while the previous one is still running.

Measured on the large workspace (cold page open, before → after): Overview 2.3 s → 0.14 s; Runs 1.4 s → 0.2–0.3 s; Audit 0.9 s → 0.17 s; Projects → 0.18 s; Attention → 0.08 s. Left for later, as they only matter at larger scale: the run page rereads the whole run log every 2 s, the scheduler lists all pipelines every 20 s, SQL-mode audit paging happens in memory, the LLM-usage and knowledge-chunk stores rewrite their file per item, and agent heartbeats save on every beat.

## Hardening (2026-10-15): project boundaries everywhere, and pages that fail softly
- **Every action respects the project roles**: schedules, API triggers, deployments (deploy, approve, reject, roll back), streaming, backfills, run retry and cancel, and scenario steps now check the pipeline's project the same way "Run now" does (members only; Operator or higher to run; Editor or higher to change). A scenario can only contain pipelines its author may open. A shared item can be moved into a project only by the person who created it (or an administrator), so nothing disappears for everyone else.
- **Dashboard-only members can actually see their dashboards**: chart data reads allow the project's tables for them.
- **Role changes reach open pages at once**: removing or demoting a member, deleting a project or changing focus refreshes every open page's cached membership on its next action.
- **Pages fail softly**: a bad link (for example a mangled id in the address bar) or an unexpected error inside one page shows "This page hit a problem" with Try again and Projects buttons, instead of dropping the whole connection. Redirects during pre-rendering are let through, so opening a project no longer flashes an "Unexpected error" notice.
- **A loader on every long action**: every page that reads before it can draw now shows a "Loading…" line (and never a misleading "No … yet" while the first read is in flight); the top progress bar and "Working…" toast cover every long action, including saving and compiling a pipeline, auto-deploy after save, generate from a model, Prepare saves, step-group updates, quality-rule reference lookups, GeoJSON uploads, the dataset picker and copilot step drafting.
- Smaller fixes: the Home data-flow picture drew one broken line; "Rebuild downstream" on a pipeline that left the flow now says so instead of crashing; the model designer no longer crashes on a table without columns or a relationship to a removed table; the project page keeps what it loaded when you switch tabs; the same copilot link is not drafted twice; hand-over no longer changes an administrator's own membership; adding a disabled account to a project is refused.

## v1.62 — New project wizard and the Copilot
- **New project** (Projects › + New project, or tell the copilot "create a project called Sales"): name the project, tick its data (any connections, like Quick load), and Daxora profiles the tables, finds how they relate, recommends a warehouse shape and writes what it found in plain words, then a **suggested plan**: load the data, quality rules for columns with empty values, de-duplication, incremental loads where a modified-date column exists, a prediction target when a two-valued outcome column exists, a forecast when a date and a measure exist, Ask your data, invite the team. Creating the project makes it the project you work in, optionally moves the chosen connections into it, and, when a warehouse is chosen, builds the pipelines, keys, quality rules, deployment and the scenario in the project (the same engine as Quick load). The plan stays on the page with a link to each step. "Quick create" keeps the old name-only form.
- **Copilot** (button in the top bar; a panel on the right of every page, remembered per browser): type what you want. Plain rules handle opening any page ("open runs"), starting a project, starting a pipeline from a table or file ("create a pipeline from customers.csv that keeps active customers" opens the designer on that source and drafts it from the goal), running a pipeline ("run the orders pipeline", with a confirm button), and, in the pipeline designer, adding steps from your words ("keep only rows where Amount > 0") using the same step assistant as Build with AI. When no rule fits and an LLM is connected, the LLM chooses one of those same actions as JSON; every page, pipeline and table it names is checked against what exists and permissions, so it can only offer what the person could do by hand. Nothing changes until an action button is clicked, drafts still go through the designer's review, and every command is audited (`copilot.ask`).

## v1.61 — Model operations, training on agents, more forecasting
- **Retraining** (Predictions › model › Retraining): on a timetable, on a timetable only if the data has shifted, or as soon as drift is found. The new version is trained the same way as the one in use, both are scored on the same new test rows, and it is promoted only if it is at least as good (and the person who set it up can deploy); otherwise it waits in Staging under Needs attention.
- **Drift alerts**: every 10 minutes the scheduler checks each model; one email when it turns to Drift, and a Needs attention item until it is stable.
- **Background training**: AutoML and retraining run in a queue, so pages never wait for them.
- **Training on agents**: a Runtime agent with `Agent:Training` on (the default) announces it can train, and then takes AutoML and retraining jobs one at a time, reading the dataset through its own connectors. Agents sample up to 1,000,000 rows and grow trees on up to 200,000 (the web server: 100,000 and 50,000). The built-in agent never trains; with no training agent online for 2 minutes, jobs train on the web server as before. The pure ML code moved to a new project, `DataEngineering.MachineLearning`, which the agent references.
- **Forecasting**: damped trend, automatic ARIMA (differencing chosen from the autocorrelation, orders up to (2,1,2) with seasonal differencing, picked by AIC) and gradient boosting on lagged values join naive, seasonal naive, Holt and Holt-Winters. The method with the lowest error on the held-out periods is used; the comparison table names the fitted form, e.g. ARIMA(1,1,0).

## v1.60 — Fuzzy lookup, areas and run reports
- **Fuzzy lookup**: the Lookup step can "match similar names, not only equal ones" (e.g. customers in CRM vs billing). Keys are compared after the same cleaning as fuzzy de-duplication (case, accents, spaces, punctuation, doubled letters, Arabic letter variants) with Jaro–Winkler similarity (0.85/0.90/0.95); a trigram index keeps it fast. Adds `match_score` (1 = equal after cleaning).
- **Area step**: upload zones as GeoJSON (Polygon/MultiPolygon, holes respected, up to 20 MB, kept with the pipeline), choose the latitude/longitude columns and which zone properties to add (district, community, sales area…). Points outside every zone get NULLs.
- **Run reports**: "Email a report after each successful run" (Load policy and alerts). The agent builds a formatted Excel (title, run facts, filter, frozen header, totals row; Arabic text) or PDF (landscape table, page numbers; Latin text) from the first N rows it loaded; the control plane emails it with Email Settings. Not sent for backfills or rolling aggregates. Turning it on or off does not create a new version.

## v1.59 — Branching pipelines
A pipeline can now split into **branches**, each with its own steps and destination, and branches can join again.
- **Design**: "⑂ Branch from here" on any step (or "⑂ Add a branch") starts a branch from the rows as they are after that step — of the main line or of another branch — or right after the column mapping. Branches appear as rows under the main line on the canvas; drag steps into them like the main line. Click a branch head (or its destination) to set its name, split point, destination, write mode and keys, preview its output, or remove it.
- **Joins**: in a branch, a Lookup or Union step can read the main line's or another branch's output ("This pipeline" in its source list). Branches are ordered automatically so each runs after what it reads; circular branches are refused.
- **Running**: the main line runs as before; rows at each split point are kept in a temporary file on the agent; each branch then loads its destination. Branch destinations are committed first and the main destination last, so nothing is changed if a step fails, and the main line's watermark only advances when everything committed. (If a commit itself fails part-way, the run log says which destinations were committed.)
- Limits: branches receive rows before the main line's quality rules; source deletes from change capture apply to the main destination only; backfills/rolling aggregates and in-database runs are not available for pipelines with branches; with incremental loads, branch destinations must use Append, Upsert or History.
- Pipelines without branches compile and run exactly as before (same package, same version).

## v1.58 — Location tools and a drag-and-drop pipeline canvas
- **Location functions**: `DISTANCE_KM(lat1, lon1, lat2, lon2)`, `WITHIN_KM(lat, lon, centre_lat, centre_lon, km)` and `GEOHASH(lat, lon [, precision])` (straight-line, WGS84 degrees).
- **Nearest-location lookup**: the Lookup step's "Match by nearest location" joins each row to the closest row of another table (e.g. each customer's nearest branch), optionally only within N km, and adds `distance_km`.
- **Map charts**: chart type Map plots each row's latitude/longitude on a street map (Leaflet + OpenStreetMap tiles loaded by the viewer's browser; offline the points still show), coloured by an optional column, up to 5,000 points.
- Drive-time areas are not included: they need road-network data.
- **Pipeline canvas**: the designer's flow now wraps left to right; drag step types from the palette onto any arrow to insert them, drag boxes to reorder, drop on 🗑 to remove (with undo). Lookup/Union boxes show the table they read; steps from a step group show 📦.
- Fixed: the Flow page's CSS forced the designer's flow into a vertical column.

## v1.57 — Parse functions, file name column, run forms
- **Parse functions** for Derive and Filter steps: `REGEX_EXTRACT(text, pattern [, group])`, `REGEX_MATCH`, `REGEX_REPLACE` (1-second limit per value), `SPLIT_PART(text, delimiter, n)` (-1 = last), `JSON_VALUE(json, 'customer.address.city' / '$.items[0].sku')`.
- **Many files as one table**: cloud and SFTP sources already read every file matching `sales_*.csv`; the new connection option "Add the file name as a column (_source_file)" records which file each row came from (off by default so existing pipelines see no schema drift).
- **Run forms** (Start here → Run forms), like Alteryx analytic apps: in the designer, "📝 Run form (inputs)" declares inputs (text, number, date or choice; default; required). Steps read them with `PARAM('name')`. Business users pick the pipeline, fill in the form and press Run; values are checked before the run is queued and shown in the run log. Scheduled runs use the defaults. The designer warns about PARAM names that are not declared.

## v1.56 — One-click cleansing and reusable step groups
- **Clean step options**: tick-boxes for line breaks/tabs → space, several spaces → one, remove all spaces, punctuation, numbers or letters, accents, standardise Arabic (diacritics, أ/إ/آ→ا, ة→ه, ى→ي), phone (digits only with a leading +; 00 becomes +; Arabic-Indic digits converted), email (lower case, no spaces), and empty text → NULL. Case now also offers Title Case.
- **Step groups** (menu: Explore & design → Step groups), like Alteryx macros. In a pipeline, "💾 Save steps as a group" stores the ticked steps as a named group (or updates an existing one, raising its version); "📦 Insert step group" adds a copy to another pipeline. The Step groups page lists where each group is used, flags outdated copies, and "Update all pipelines" replaces each copy with the latest version and saves the pipeline as a new version. A pipeline that no longer validates is reported and left unchanged. Deleting a group leaves pipelines' copies in place.

## v1.55 — Step preview and fuzzy matching
- **Preview data after this step**: in the pipeline designer, select any step and preview the first 200 source rows as they look right after it (the mapping plus every step up to it; quality rules are skipped because they apply to the final output). The design is not changed.
- **Fuzzy matching** in the Deduplicate step: tick "Fuzzy" to treat near matches as duplicates. Values are normalised (case, accents, Arabic diacritics and letter variants أ/إ/آ→ا, ة→ه, ى→ي, spaces, punctuation, doubled letters) and compared with Jaro–Winkler similarity (0.85 loose, 0.90 balanced, 0.95 strict), averaged over the chosen columns. Either remove near-duplicates (keep first or last) or keep every row and add `match_group` and `match_score` to review the groups. Blank values never match each other. Large tables are compared with a sorted-neighbourhood scan in two orders, so it stays fast.

## v1.54 — Model-wide SHAP chart
Each AutoML run (and each registered model) now also stores mean |SHAP value| per column over 100 test rows. In "What the model relies on" (Experiments and Predictions), switch between **Permutation** and **SHAP**. SHAP shows how much each column moves predictions, in the prediction's own units (value, or probability); permutation shows how much the test score drops without the column. Runs made before v1.54 show permutation only.

## v1.53 — SHAP explanations
**Predictions → Why?** now explains a row with SHAP values: how much each column pushes the prediction above or below the average for the data, with credit shared fairly between columns. The average plus all effects equals the prediction exactly (shown as a sum under the table).
Works for every model type (linear, trees, KNN, scikit-learn, XGBoost, LightGBM). Exact over all column combinations for models with up to 10 input columns, paired permutation sampling above that; 64 background rows from the scored dataset, seeded so the same row always gets the same answer. Classifiers are explained on the probability of the predicted class.

## v1.52 — XGBoost and LightGBM
The Python engine adds **XGBoost** and **LightGBM** when they are installed on the server (`pip install xgboost lightgbm`); the Experiments page lists only what is installed and shows the install command for the rest. Like the scikit-learn models they are tuned by 3-fold cross-validation, exported to Daxora ETL trees, checked against the library's own predictions, and score in pipelines without Python.

## v1.51 — Automatic date features in AutoML
Date columns chosen as AutoML features are no longer dropped: each becomes numeric parts — year, month, day, weekday (1 = Monday … 7 = Sunday) and hour when the dates have times. Parts that never vary are skipped. They appear in importance and dependence charts as e.g. "order_date (month)".
At scoring time the parts are computed from the original date column (DateTime or text), so pipelines only need that column. Linear models that use date parts run as a Score step instead of formula columns.

## v1.50 — Optional Python AutoML engine
In **Experiments → AutoML → Custom**, a "Python engine (scikit-learn)" group adds Hist gradient boosting, Random forest and Extra trees trained by scikit-learn, tuned by 3-fold cross-validated random search when "Tune settings automatically" is on.
- Needs Python 3 with scikit-learn on the server **only while training** (`pip install scikit-learn`). Set `DATAFORGE_PYTHON` to choose the interpreter; otherwise `python3` (Linux/macOS) or `python` (Windows) is used. The page shows whether it was found.
- Daxora ETL encodes the rows and the train/test split itself, so Python models are measured on exactly the same test rows as the built-in ones.
- The trained model is exported as Daxora ETL trees and checked against scikit-learn's own predictions before it is accepted. Saved models score in pipelines, explanations and drift monitoring without Python.

## v1.49 — Clustering methods and unusual-row detection
**Data IQ → Segments** offers three methods: k-means (default), **Hierarchical (Ward)** for uneven group sizes, and **Density (DBSCAN)**, which picks the number of groups itself and marks rows in sparse areas as noise (segment 0).
**Data IQ → Anomalies → Unusual rows** runs an **isolation forest** over the chosen columns together and flags rows that are odd in combination, even when each value looks normal on its own. Every flagged row lists the columns that make it unusual. The existing per-column checks stay under "Per column".

## v1.48 — More AutoML algorithms
AutoML now compares eight algorithms: Linear, **Lasso / Elastic net** (sparse linear, shows how many weights are kept), **Linear SVM**, Decision tree, Random forest, **Extra trees** (random split points, no bootstrap — faster, less overfitting), Gradient boosting and **K nearest neighbours** (distance-weighted, keeps a 3,000-row sample). All support regression and classification, automatic tuning, importance and partial dependence. High performance mode adds Extra trees; Interpretable mode adds Elastic net.

## AutoML modes, automatic tuning and decision trees (v1.47)

* **Modes** on Experiments, like the presets of data-science platforms: *Quick prototypes* (linear, random forest, gradient
  boosting with defaults), *Interpretable models* (linear and a single decision tree, tuned), *High performance* (forest and
  boosting tuned, linear as a baseline) and *Custom*.
* **Automatic tuning**: each tree algorithm tries a small grid of settings (depth, leaf size, learning rate) on 80% of the
  training rows, scores them on the other 20%, and keeps the best. The test rows are never used for choosing, so the
  leaderboard stays a fair comparison. Search uses up to 20,000 rows; the leaderboard shows "tuned: best of N settings".
* **Decision tree** algorithm: one readable tree (no bootstrap, all columns), registered and scored like the others.

## Build and run

```
BUILD.cmd                                     # restore, build, run 19 tests
dotnet run --project src\DataEngineering.Web  # https://localhost:7180
```

On first start the app opens **/setup** to create the first administrator. That page closes for good once an account exists.

Data lives under `src/DataEngineering.Web/App_Data` by default (set `DataEngineering:DataPath` in `appsettings.json` to move it):

| Folder | Contents |
| --- | --- |
| `metadata/` | `connections.json`, `users.json`, `settings.json`, `audit.jsonl` |
| `keys/` | Data Protection key ring (DPAPI-wrapped on Windows). **Back it up**: without it, stored secrets cannot be decrypted. |
| `uploads/` | Uploaded Excel and CSV files, named by opaque token |

If a v2.1 `App_Data/connections.json` exists, it is imported once on start-up: secrets are encrypted, files are copied, and the old plaintext file is renamed `connections.json.imported-<timestamp>`. Imported connections are owned by "(imported)" until an administrator transfers them (Admin › Connections).

## Running a pipeline (slice 1)

1. **Data Sources:** add a source (CSV, Excel, SQL Server or Oracle) and a destination (SQL Server, or a CSV export folder).
2. **Admin › Runtime Settings:** register an agent. Copy the token; it is shown once.
3. **Start the agent:** put the token in `src/DataEngineering.Runtime/appsettings.json` (`Agent:Token`, `Agent:ControlPlaneUrl`), then
   `dotnet run --project src\DataEngineering.Runtime`. To run it as a Windows service, publish it and use
   `sc.exe create BIDataEngineeringAgent binPath= "C:\BI\Agent\DataEngineering.Runtime.exe" start= auto`.
4. **Pipelines › New pipeline:** pick the source object; columns load with suggested types. Adjust names and types, pick the destination table, Save. Saving compiles an immutable `.pipeline` package version (only when the design changed).
5. **Run now.** The agent leases the run, verifies the package hash, streams rows in batches, rejects rows that fail conversion (with reasons in the run log), and commits. Replace and Recreate run in one transaction, so a failed run leaves the old data.

The agent only makes outbound HTTPS calls to the web app. Connection secrets reach it inside a run lease and are held in memory for that run only. Use https for `ControlPlaneUrl` (http is accepted only for localhost).

## Incremental loads, upsert and retries (slice 2)

- **Incremental:** in the pipeline's Load policy choose Incremental and a watermark column (a date, date-time or number, e.g. `ModifiedDate`). The first run loads everything; later runs read only rows above the highest value already committed. Database sources (SQL Server, Oracle, Dremio) filter at the source; files are read in full and filtered on the agent. The watermark advances only after the target commits; a failed run leaves it unchanged. Changing the source, target or watermark column resets it, and the pipeline page has a Reset button.
- **Upsert (SQL Server):** choose write mode Upsert and tick Key on the business-key columns. Rows are bulk-copied into a session temp table, then `MERGE`d in the load transaction; if the source repeats a key, the last row read wins. New tables get a primary key on the key columns. The run shows inserted and updated counts.
- **Retries:** Runtime Settings › Retries per failed step sets automatic retries; each waits the configured delay. Failures a retry cannot fix (missing columns, a target that does not match the mapping, invalid package) are not retried. Failed or cancelled runs have a Retry button.
- **Dremio as a source:** Dremio datasets can be previewed and loaded (for example Dremio → SQL Server), read through the REST SQL API in 500-row pages.

## Profiling, relationships, AI and models (slice 3)

- **Profiling** reads each object once (a sample or every row) and records per column: inferred type with evidence, null %, distinct count, uniqueness, min/max/mean/std-dev, outliers (1.5 × IQR), top values, duplicate rows, and candidate flags (PK, identifier, code, measure, dimension, date, sensitive, constant). Key-like columns also store a sorted set of 64-bit value hashes for relationship evidence.
- **Relationships** are measured, not guessed: type compatibility, target uniqueness, value coverage (referential integrity), orphans, cardinality and name similarity. Accepting one needs ≥ 90% coverage, a unique target and compatible types, or an override reason that is stored and audited.
- **AI analysis** sends a Data Intelligence Package (statistics, measured relationships and, if allowed, up to 3 representative values per column) to the LLM in Admin › LLM Settings, using the OpenAI-compatible `/chat/completions` API with temperature 0 and JSON output. Columns flagged Sensitive (names, emails, phones, ID numbers, addresses) never have values sent. Every AI item is validated against the real object and column names; invalid items are dropped and listed. AI suggestions are stored beside the design and applied only when the user clicks Apply; AI relationships are re-measured and still need a decision.
- **Model designer:** objects from one or more connections become entities with roles (fact, dimension, bridge, reference), grain, friendly names, column meaning and default aggregation, drawn as a star/snowflake diagram. The model style (Star, Snowflake, …) is recommended from the roles and relationships.

## Transformations, lineage and pushdown (slice 4)

- **Pipeline designer flow:** Source → Map columns → steps → Destination. Steps: Filter, Business rule (reject, fail or flag), Derived column, Select, Rename, Datatype conversion, Clean text, Null handling, Split, Concatenate, Deduplicate, Sort, Group by / aggregate (SUM, COUNT, COUNT DISTINCT, AVG, MIN, MAX), Lookup / join (inner, left), Union, Pivot and Unpivot. The schema after every step is checked as you edit. **Preview result** runs the whole flow on the first 200 source rows.
- **Expressions** use a small SQL-like language: `[Column]`, arithmetic, `||`, comparisons, `AND/OR/NOT`, `IS NULL`, `IN`, `CASE`, and about 45 functions (text, numbers, dates, conversion). Errors give the position and suggest close column names. NULL behaves as in SQL.
- **Pushdown:** leading Filter steps on a SQL Server or Oracle source become a `WHERE` clause, but only for the parts that translate exactly. The agent still re-checks every row, so pushdown can only reduce the rows read; it never changes the result. Joins and aggregates run in the agent; they are not pushed down.
- **Custom SQL source:** read from a single `SELECT` (or `WITH … SELECT`) on connectors that support queries. Anything that writes is refused.
- **Column lineage:** the compiler writes source → operation → target column edges into every package. The Lineage page reads them from each pipeline's current version.
- **Generate pipelines from a model:** loads each entity to the chosen destination (Upsert on the key when the target supports it). Facts with a measure also get an aggregate pipeline.

## Schedules, deployments, alerts and monitoring (slice 5)

- **Deployments:** each pipeline has a *deployed version* per environment. Schedules always run it; in QA and Production, Run now runs it too (Development runs the latest design). Deploy any compiled version, roll back to the previously deployed one, and see the full history. In QA and Production, deploying needs the Deploy permission (Administrator, Operator).
- **Promotion between environments:** *Export* writes a `.derelease` file: the design that compiled the deployed version, plus its package with a SHA-256. *Import release* in the other installation checks the checksum, asks which local connection to use for each connection in the release, compiles the design again there and can deploy it. Secrets and server names never travel in the file.
- **Schedules:** standard five-field cron in any time zone, with presets (daily, weekdays, Sun–Thu, hourly, every N minutes, monthly) and a preview of the next runs. At most every 5 minutes. A due schedule never starts a run while the previous one is queued or running, and times missed while the server was down fire once.
- **Alerts:** email on final failure (optionally after N retries), on success, and when a Runtime agent stops reporting for 3 minutes. Recipients from Email Settings plus each pipeline's own list. Every attempt is recorded on the Notifications page with the mail server's answer; a failed alert never changes a run's result.
- **Monitoring:** active runs, agents, the scheduler heartbeat, upcoming schedules, recent failures and per-pipeline success rate and duration. Refreshes every 5 seconds. Diagnostics now checks the scheduler and alert delivery.
- **Home and navigation:** a new Home page with quick actions, run activity for 14 days and recent runs. Menu groups fold, the whole menu folds to icons, and on a phone it opens as an overlay. These choices are remembered per browser.

## Data quality, schema drift and catalog (slice 6)

- **Data quality rules** (pipeline designer, section 5): Not empty, Unique (one or more key columns), Within range (numbers, dates, text), Matches pattern, Allowed values, Custom condition (same expression language as Filter), Row count, Freshness. Each has a tolerance % and a severity. **Warn** records the breach and loads; **Fail** stops the load before the target commits, so the target stays unchanged. Rules travel in the package (`quality.json`, ETL-IR 1.3, hash-checked) and run on the agent over every output row in one streaming pass. *Preview result* also runs them on the preview rows.
- **Data Quality page:** a score per run (share of rules passed), trend over the last 20 runs, current breaches with example failing values, and full history per pipeline. Rule results also show on each run.
- **Schema drift:** the package records the source columns the design was compiled against. Before reading any rows, the agent compares them with the live source and applies the pipeline's drift policy: stop on breaking changes (default: a mapped column removed or retyped), stop on any change, or warn only. A removed mapped column always stops the run. Changes are recorded once and counted on repeat. *Check all now* compares every pipeline without running it. Acknowledge with a note once handled.
- **Data Catalog:** every object the platform knows, from connection scans, profiles and pipelines (source, destination, lookup). Each has a display name, description, owner, tags, classification (Public, Internal, Confidential, Restricted) and certification, plus column descriptions, tags and sensitivity (the profiler's finding, or an explicit override). Search covers names, descriptions, tags, owners and column names; filters cover connection, classification, tag, sensitive and certified.
- **Alerts:** schema drift and quality breaches email the Email Settings recipients and the pipeline's own recipients (switches in Email Settings). When the run failed because of them, the failure alert carries the reason instead.
- A failed run now reports 0 rows written. CSV Append also rolls back rows appended by a failed run.

## Data IQ: exploration, prediction and experiments (slice 7)

Data IQ is a separate module (`DataEngineering.Intelligence`). It reads curated data through the same connectors and never runs inside the ETL compiler or the Runtime agent. All statistics and models are deterministic code in this module. The LLM only explains computed results, and numbers in its answer that were not computed are flagged.

- **Datasets:** pipeline outputs and certified catalog objects first, then any catalogued object, or any object of a source connection. Up to 100,000 rows are held in memory as a reproducible reservoir sample (fixed seed). Column types are inferred, and up to 2% stray values (for example "Call for price" in a numeric column) count as missing and are reported.
- **Explore:** per-column statistics, distribution, Pearson correlation, and time series by day, week, month, quarter or year with a fitted trend.
- **Sampling:** random, stratified, systematic, top N, time window and class-balanced, all with a seed. The sample downloads as CSV.
- **Anomalies:** robust z-scores (median and MAD) for values; for a chosen date column, residuals from a rolling median for each measure's series, row volume per period, spikes in missing values, and category share spikes.
- **Segments:** k-means++ on standardised and one-hot features, with k chosen by silhouette (or fixed). Segments are described by their distinctive features, with a warning when the structure is weak.
- **Forecasting (Predictions):** naive, seasonal naive, Holt and additive Holt-Winters with parameters fitted by grid search. The method with the lowest error on the last periods held out is chosen, with an approximate 95% interval. Totals are refused on sampled data, because they would be understated.
- **Experiments:** regression (ridge), binary and multi-class classification (L2 logistic regression, one-vs-rest), a stratified train/test split with a seed, optional top-k feature selection, test-set metrics (R², MAE, RMSE, MAPE; accuracy, AUC, precision, recall, F1, confusion matrix), the baseline to beat, and over-fitting warnings. Runs are compared side by side.
- **Model registry:** immutable versions with Staging, Production and Archived stages. Only one Production version per name; promoting to Production needs the Deploy permission. A model can score any dataset in Data IQ (CSV download), or **be added to a pipeline**: regression and binary models compile to an expression in the pipeline language, added as a Derived column step. The agent then scores every row with lineage, quality rules and schedules, and no Data IQ code runs in the runtime.

## Hardening, REST sources and quarantine (slice 8)

- **REST API (JSON) source connector:** endpoints become objects. Records are taken from a JSON path, and nested objects are flattened to dotted columns. Pagination by page number, offset/limit, next link or cursor. Bearer, API-key header or Basic authentication. An optional incremental parameter (for example `updated_since`) is sent on incremental loads, and the agent still filters every row. Link-local and cloud-metadata hosts are refused, and a next link to another host is never followed.
- **Data quality actions:** rules can now **Reject** failing rows (drop them and load the rest) or **Quarantine** them: drop them and write them, with the rule and time, to `OutputRoot/_quarantine/<pipeline>/<time>_<run>.csv` on the agent. Together with Warn and Fail, this gives the warn/reject/quarantine/fail set from the brief.
- **Security:** a Content-Security-Policy with no inline script (menu buttons use `data-action`), Permissions-Policy, and forwarded headers for TLS proxies.
- **Operations:** an unauthenticated `/healthz`; **Admin › Backup** (zip download, audited); `PUBLISH.cmd`; Windows service installers and Linux systemd/nginx files in `deploy/`; and a deployment guide in `deploy/README-deploy.md`.

### Performance (measured in the build sandbox)

One agent (Debug build, 4 vCPU Linux container), reading a 110 MB CSV of 2,000,000 rows × 8 columns and writing to the CSV export folder:

| Pipeline | Rows | Time | Throughput | Agent peak memory |
| --- | --- | --- | --- | --- |
| Map 8 columns + 1 derived column → 2,000,000 rows | 2,000,000 | 20.0 s | ~100,000 rows/s | 237 MB |
| Same + group by make, city (sum, count) → 56 rows | 2,000,000 | 11.7 s | ~171,000 rows/s | 238 MB |

Memory stays flat because rows stream in batches; only blocking steps (group by, sort, pivot, lookup tables) hold data. SQL Server bulk-copy throughput depends on the server and network and was **not** measured here. Test it with your largest table before go-live.

## 1.0: connectors, CDC, governance, observability and SSO

**Connectors.** Sources: SQL Server, Oracle, PostgreSQL, MySQL/MariaDB, ODBC (DSN or driver string; the password goes in the encrypted secret field), CSV, Excel, JSON / JSON Lines, Parquet, REST (GET or POST body templates, OAuth client credentials, retries on 429/5xx honouring Retry-After, rate limit), OData v4 (server paging, `$filter` incremental), Dremio. Destinations: SQL Server, PostgreSQL, MySQL, Oracle (array binding, MERGE upsert), Dremio (staging Iceberg table then INSERT / TRUNCATE+INSERT / CTAS / MERGE), CSV export. PostgreSQL, MySQL, ODBC and Parquet drivers are loaded by name at run time; install the NuGet packages listed in the Connectors project when building.

**Change tracking (native CDC).** Load mode *Change tracking* on a SQL Server source reads `CHANGETABLE(CHANGES …)` net changes since the last committed version: inserts and updates are upserted, deletes remove target rows by key in the same transaction (SQL Server, PostgreSQL, MySQL and Oracle destinations). The first run reads the whole table. Needs Change Tracking on the database and table, a primary key, Upsert with keys mapped from that key, and VIEW CHANGE TRACKING. If retention cleaned up past the stored version the run fails and asks for a watermark reset. Aggregate, union, pivot, unpivot and dedupe steps are refused with CDC.

**Runs.** Runtime pools (Admin › Runtime Settings) route pipelines to agents (e.g. `production`). API triggers: per-pipeline bearer tokens (`detrig_…`, stored hashed, shown once) queue the deployed version: `POST /api/trigger/{pipelineId}` with an optional `{"reason": "…"}` → 202 with `runId` and a status URL. Schedules gain *Every N hours*. Lookup and union sources can be marked *Optional* (skipped with a warning when unreadable). Loads are atomic, so a retry restarts from the last committed watermark/version, which is the checkpoint. Alerts carry the failing step, a diagnostics reference (`DE-xxxxxxxx`, also on the run page), the last warnings and, when *Public address* is set in Runtime Settings, a link to the run.

**Quality.** New rules: *Valid datatype* (text that must convert to a type), *Exists in reference* (foreign-key integrity against another object's column, read once per run), *Row-count variance* against the previous successful run, and *Custom SQL check* (a person-written, read-only SELECT returning one number, validated by the query guard; never generated by AI). Quarantine files now include `_pipeline`, `_run_id` and `_source`. The designer canvas shows the quality gate and notification nodes.

**Drift and catalog.** Drift detects nullability changes, text length changes, removed key columns and a removed source object, and lists downstream impact (the pipeline's target and every pipeline that reads it, transitively). Catalog items show freshness (last successful load), quality score, source row count and relationships (lookups and reference rules). *AI draft descriptions* asks the configured local LLM using metadata only (names, types, empty and distinct rates; no values); drafts wait for a catalog manager to approve or discard them.

**Observability.** `Logging:File:Path` writes daily JSON-lines logs (web and agent); `Logging:Format=json` switches the console to JSON. `/metrics` serves Prometheus counters (runs by status, 24 h rows and failures, p95 duration, queue age, agents, scheduler, memory); it answers local requests, or remote ones with `Authorization: Bearer <Metrics:Token>`. Run logs report approximate MB/s.

**SQL Server metadata (multi-instance).** Set `DataEngineering:MetadataProvider` to `SqlServer` and `ConnectionStrings:Metadata`. Metadata, settings and audit move to two tables (created automatically; an existing file installation is imported once into an empty database). Read-modify-write operations lock the collection so web servers cannot claim the same run; the scheduler runs on one instance at a time through `sp_getapplock` (others show *Standby* and take over if the leader stops). Put DataPath (packages, run logs, uploads, keys) on a shared folder and set `DataEngineering:KeyCertificateThumbprint` so every server can read the shared key ring.

**Single sign-on.** (Group-to-role mapping and SCIM provisioning: see `docs/SSO.md`.) `Authentication:Oidc` enables OpenID Connect (authorization code + PKCE, userinfo; id_token issuer/audience/expiry/nonce checked). Users are matched by `UserNameClaim` and, with `AutoCreateUsers`, created with `DefaultRole` (never Administrator). Keep `ClientSecret` in an environment variable (`Authentication__Oidc__ClientSecret`). `Authentication:Windows` adds *Sign in with Windows* when hosted in IIS with Windows Authentication enabled. SSO accounts have no local password.

## Name and logo (1.15)

The product is now **Daxora ETL**. The logo is a white mark (an "F" built from data rows, with a forge spark) for dark backgrounds:
- `src/DataEngineering.Web/wwwroot/img/logo-white.svg`: mark and wordmark;
- `logo-mark-white.svg`: mark only;
- `favicon.svg`: the mark on the green tile, used as the browser icon and app tile.

## REST API connector: any API as a source (1.14)

Data Sources › New connection › **REST API**. Each endpoint (`name=path`) becomes a table you can preview, profile, model and load.

- **🔍 Detect settings** calls the first endpoint once. It shows the format, where the records are, the columns and five sample rows, then suggests settings for one-click Apply:
  - pagination: Link header, a next link, a cursor (with the parameter name), or page/offset fields with total pages and page size;
  - a "has more" stop field;
  - nested lists that could become one row per item;
  - a last-changed field for incremental loads.
- **Formats**: JSON, JSON Lines, XML (attributes become `@name`; repeated elements become lists) and CSV (delimiter detected). Auto-detected from the content type or the body.
- **Records**: at a path (`data`, `result.items`, `rows[0].values`), or found automatically (the largest list in the response). A single object counts as one record.
- **Shape**: nested objects become dotted columns (depth configurable). "One row per item of" turns a nested list (e.g. order lines) into rows that keep the parent's fields.
- **Authentication**:
  - none;
  - bearer token;
  - API key in a header or in the query string;
  - basic;
  - OAuth 2.0 client credentials;
  - token from a login request (token path auto-found).

  Secrets are encrypted at rest and masked in error messages.
- **Requests**: GET or POST with a JSON body template, plus extra headers and query parameters. `{today}`, `{yesterday}`, `{now}` and `{since}` placeholders work in paths, parameters and bodies.
- **Pagination**: page number, offset/limit (advances by the records actually received), next link in the body, Link header (RFC 8288) and cursor. Paging stops on an empty page, a "has more" field set to false, or the total pages being reached. It also handles APIs that cap the page size or ignore paging (a repeated page ends the read).
- **Robustness**: rate limit (requests per second); retries on 429/5xx honouring Retry-After; next links and redirects restricted to the same host; cloud metadata addresses refused.
- **Incremental**: the watermark is sent as a query parameter or in the body (`{since}`), in a custom date format or as Unix seconds. The agent still re-checks every row.

## Home page and layout (1.13)

- **Public home page**: new sections "From tables to a trusted warehouse in four steps", "What's inside" (16 capabilities), "Built-in safeguards" and "About the product" (version, sources, destinations, load types, deployment and sign-in options). Quick load is the main call to action.
- **Workspace home**: Quick load, Needs attention (with a count), Ask your data and Add connection as the main actions. Once setup is complete, the "Getting started" checklist is replaced by the top items that need attention.
- **Layout fixes**:
  - wide tables scroll inside their panel instead of pushing the page sideways (Runs, Pipelines on phones);
  - long trigger texts are shortened;
  - checkboxes in forms line up with their labels (the destination's "Create the table if it does not exist");
  - words no longer break mid-word in tables;
  - page actions align right and wrap cleanly;
  - phones: single-column forms, two-column KPI tiles, compact header and journey bar.
- **Bug fixes**:
  - the run page's "no agent online" message was garbled;
  - scenario failure messages no longer lowercase the whole error.

## Automation: Quick load, recommended model, run order, one-click fixes, needs attention (1.12)

**⚡ Quick load** (Start here › Quick load). Tick one database or several file connections, then the tables.
- **Recommend a model**: profiles the tables, finds relationships with evidence (strong ones accepted automatically) and decides facts and dimensions. It then compares four shapes and recommends one, showing exactly which tables each would create:
  - **Star schema**: the default for a warehouse. Each dimension is one table, and parent dimensions are merged in with lookup steps.
  - **Snowflake**: recommended when a parent dimension is large or shared by three or more dimensions.
  - **One wide table**: every dimension column merged into the fact. Simplest for Excel and machine learning.
  - **Copy as they are**: when no fact table exists.
- **Build it**: generates the pipelines, adds key quality rules, deploys (or requests approval), sets freshness targets, builds one scenario in dependency order on the chosen schedule, and drafts Ask-your-data questions for fact and aggregate tables (when the destination can be read back).
- **Just copy the tables**: per table it detects the key (key-like name, unique and never empty in a sample) and a last-modified column (incremental + upsert), adds rules, deploys, and schedules with 3-minute staggering.

**Automatic run order** (Scenarios › Build run order automatically). A pipeline that reads another's destination table runs after it; otherwise staging, dimensions, facts, then aggregates. Cycles are reported. Optionally turns off the pipelines' own schedules.

**Suggested fixes** on a failed (or lossy) run:
- refresh columns after source changes (acknowledges the drift);
- widen text columns;
- Upsert or de-duplicate on duplicate keys;
- keep rows whose value cannot be read (NULL);
- quarantine or warn instead of failing on a quality rule;
- rebuild a mismatched table;
- warn instead of rolling back on reconciliation differences.

"Apply & re-run" saves a new version, deploys it and starts a run.

**Needs attention** (Start here) and the **daily summary** email (Admin › Email Settings, default 07:00). Both list failed runs (with the suggested fix), reconciliation differences, stale tables, failed scenarios, offline agents, and deploys, queries and drift waiting for someone.

**Smart defaults**:
- A schedule sets the freshness target (longest gap + 10% + 1 h).
- New pipelines reconcile totals of money-like columns.
- Scoring preselects the model whose inputs the pipeline has.

## Impact analysis, Git designs, deploy approval and Ask your data (1.11)

**Impact analysis** (Release & govern › Impact analysis). Pick a table, file or API object, and optionally a column. It lists every pipeline that reads it as a source, lookup or union. For each one it shows the output columns derived from it, the steps that use it, the quality rules on those outputs and where it writes. It then follows each destination table to the pipelines that read it, up to 5 levels deep, and also shows the scenarios and Data IQ models involved. Free-text SQL query sources are not parsed.

**Git-friendly designs** (Deployments › Export designs / Import designs).
- **Export** writes one readable JSON file per pipeline and scenario. Connections are referenced by name; there are no ids, secrets or run state. The output is byte-identical when nothing changed, so it is ready to commit.
- **Import** previews New / Changed / Unchanged per pipeline (matched by name). It saves changed pipelines as new versions; deploying stays a separate step.

**Deploy approval** (Admin › Runtime Settings, QA and Production). "Deploy" becomes "Request deploy", and a different user with deploy rights approves it. The requester can withdraw the request. Rollbacks stay immediate. Every step is audited.

**Ask your data** (Intelligence › Ask your data).
- A data engineer saves a reviewed query: a table or a read-only SELECT checked by the query guard, plus the filters a question may set, optionally with allowed values. A second person approves it; an administrator may approve their own.
- Questions in plain English are routed by the LLM to one approved query. The answer is validated: a known id, only declared filters and only allowed values. The approved query then runs, and the result is filtered, sorted and limited in the app, with a bar chart for label/number results.
- Without an LLM, questions are matched by keywords.
- The LLM never writes or changes SQL. Editing a query clears its approval.

## Reconciliation and data freshness (1.10)

**Reconciliation** (pipeline › Load policy, on by default for database destinations). Inside the load transaction, the writer runs one `COUNT(*)`/`SUM()` query on the destination before the load and again just before commit, and compares the change with what it sent:
- Append, Replace and Recreate compare rows and the totals of the columns you tick.
- Upsert compares new keys minus deletes.
- History compares new keys plus new versions.

The result is shown on the run page and on the Freshness board. With "roll back on a difference" ticked, a mismatch fails the run and nothing is committed; otherwise it warns. Supported for SQL Server, PostgreSQL, MySQL and Oracle (Oracle upserts excepted). CSV export destinations log that reconciliation is not available.

**Data freshness** (menu: Start here › Freshness). Set a freshness target per pipeline (every hour to monthly). The board lists each destination table with its last successful load, its age and its reconciliation result:
- Fresh: loaded within the target.
- Due soon: past 80% of the target.
- Stale: past the target.
- Never loaded.

The scheduler sends one "Stale data" email per outage; the next successful load re-arms it.

## Score with a model and AI data cleaning (1.9)

**Score with a model.** In the pipeline designer, click "🔮 Score with a model", pick a registered Data IQ model (Production models are listed first) and an output name. The model becomes ordinary calculated-column steps, so no Data IQ code runs in the ETL runtime. These columns load into the DWH:
- regression: `X`
- yes/no models: `X_label` (probability ≥ 0.5) and `X_probability`
- multi-class models (up to 12 classes): `X_label` (most likely class) and `X_p_<class>` per class
- every model: `X_model` (name and version)

The picker warns when the model's input columns are missing from the pipeline. The Predictions page "Add to pipeline" uses the same steps.

**AI data cleaning** (new AI enrich tasks):
- **Standardize**: maps messy values to standard ones, either from your list (for example the seven emirates) or freely (for example "ACME llc." → "Acme LLC"). Adds `X_standard` and `X_confidence`.
- **Extract**: pulls named fields out of free text (for example `order_no, amount, delivery_date`), one column per field, empty when the field is not present.

Answers are validated as for the other AI tasks, and each distinct text is sent once per run.

## Window functions, history (SCD type 2) and scenarios (1.8)

**Window step.** Adds columns to every row without removing rows. You can group by columns (optional), order within each group, and pick calculations: row number, rank, dense rank, running total, running count, previous or next value, moving average over N rows, and group total, count, average, minimum, maximum or % of group total. Input row order is kept. Rows are held in memory, up to 5 million.

**History write mode (SCD type 2, SQL Server destinations).** Tick the business key. On each run:
- If any other column changed, the current row is closed (`valid_to` = now, `is_current` = 0) and a new version is inserted.
- New keys are inserted.
- Unchanged rows are not touched.

New tables get `history_id`, `valid_from`, `valid_to` and `is_current`, plus an index on key + is_current. Reports use `WHERE is_current = 1` for today's view. Keys that disappear from the source keep their current version. Other destinations show the option disabled.

**Scenarios** (menu: Start here › Scenarios). A scenario runs pipelines one after another. Each later step runs:
- if the previous step succeeded;
- if it succeeded and breached no quality rule; or
- always.

It starts on demand or on a schedule and never overlaps itself. It follows automatic retries and stops at the first unmet condition. It can email on failure or every time. Scheduled starts run deployed versions only.

## AI enrich: sentiment, category, language, summary (1.7)

Add the "✨ AI enrich" step to a pipeline, pick a text column and a task. The step calls the LLM configured in Settings → LLM and adds normal columns to the output, for example `sentiment_label`, `sentiment_score` (-1..1), `sentiment_confidence` and `sentiment_model`. These load into the destination (DWH) table like any other column, so reports can use them directly.

- Answers are validated: only the allowed labels are accepted and scores are clamped. Invalid answers either leave the columns empty or reject the row (your choice).
- Texts are sent in batches of 20. Each distinct text is sent once per run, and empty texts are skipped.
- The model sees only the chosen text column. No SQL is generated or run.
- Preview limits AI enrich to 40 rows.

## Pipelines run inside the web app (1.5)

The web app starts a **built-in runtime agent** ("built-in · {machine}") that runs queued pipelines in the same process, so a single
install needs nothing else. Turn it off with `DataEngineering:BuiltInAgent:Enabled=false` when runs should happen on separate agent
servers (close to remote data, or to keep heavy loads off the web server); the standalone `DataEngineering.Runtime` agent uses the same engine.

## Database structure and multi-tenancy (1.4)

With `MetadataProvider=SqlServer`, metadata lives in schema `de` with one table per entity (users, connections, pipelines,
pipeline_versions, runs, agents, watermarks, schedules, deployments, notifications, schema_drift, catalog, trigger_tokens,
profiles, models, settings, audit_log) plus `tenants`. Every table is keyed by `tenant_id` + `id` and has readable columns
for SSMS and reporting. On-premises installs use the single tenant `default`; cloud deployments register a host per tenant.
See `deploy/ARCHITECTURE-multitenant.md` and `deploy/sql/01-create-metadata-database.sql`.

## Solution layout

| Project | Role | State |
| --- | --- | --- |
| Domain | Entities: connections, users, roles, audit, settings | Built |
| Application | Use cases, access guard, interfaces | Built |
| Infrastructure | File metadata store, encryption, password hashing, uploads, retention, legacy import | Built |
| Connectors | Plugin contract. Read: CSV, Excel, SQL Server, Oracle, Dremio (incremental filter pushed down for databases). Write: SQL Server (bulk copy, staged MERGE upsert), CSV export folder | Built |
| AI | OpenAI-compatible LLM health check | Built (analysis in slice 3) |
| Notifications | SMTP sender and probe; run and agent alerts (in Application/Operations) | Built |
| Web | Blazor UI, cookie sign-in | Built |
| Transformations | Type conversion, row transformer, type inference | Built |
| Compiler | ETL-IR v1 and the `.pipeline` package (6 JSON files, SHA-256 per file) | Built |
| Runtime | Separate agent: heartbeat, lease, batched execution, progress, cancel | Built |
| Profiling | Single-pass column profiler with bounded memory | Built |
| Modeling | Relationship evidence, role and style advisor | Built |
| AI | LLM health check; analysis with strict output validation | Built |
| Scheduler | Background worker that queues due schedules (cron engine in Domain/Scheduling) | Built |
| DataQuality | Quality rule evaluator and schema-drift comparison (shared by agent, compiler and web) | Built |
| Intelligence | Data IQ: statistics, sampling, anomalies, k-means, forecasting, linear/logistic models, registry (own store under App_Data/dataiq) | Built |
| Metadata | Empty project reserving the architecture (SQL metadata provider) | Slice 8 |

## Security model

- Roles: Administrator, Data Engineer, Operator, Viewer. Permissions are defined once in `Domain/Security.cs` and checked by the application services on every call (not only in the UI). The caller is reloaded on each check, so disabling or demoting someone takes effect immediately.
- Passwords: PBKDF2 (ASP.NET Identity v3 format), 10+ characters, 3 character classes; 5 failures lock the account for 15 minutes.
- Sessions end when a user's role, status or password changes (security stamp).
- Connection secrets, the LLM key and the SMTP password are encrypted with ASP.NET Data Protection, never sent to the browser, and never written to the audit trail.
- Uploaded files are referenced by server-issued tokens; users cannot supply file paths.
- Every sign-in, change, test and settings update is audited with a reference ID; retention is configurable (30 days minimum).

## Known limits

- Profiling and AI analysis run in the web server process (bounded reads). Profile large tables with a sample first; evidence from a sample is labelled a lower bound.
- Group by, sort, pivot, keep-last dedupe and lookup tables are held in agent memory and capped at 5 million rows per step; stage larger data in the database first.
- Pushdown and custom queries were tested against the translator and guard, not yet against a live SQL Server or Oracle.

- The SQL Server metadata provider, the change-tracking reader, and the PostgreSQL/MySQL/Oracle/ODBC/Parquet/Dremio write paths were built against the driver APIs but could not be run against live servers in the build sandbox (PostgreSQL SQL was run on PostgreSQL 16). Test them in QA before production.
- Change capture covers SQL Server (Change Tracking and CDC), PostgreSQL (logical replication), Oracle (Flashback Version Query) and MySQL/MariaDB (binlog). Other sources use watermark incremental loads, which cannot see deletes.
- With the SQL Server metadata provider, collections are read in full on each call; keep run-history retention reasonable (Runtime Settings).
- Excel `.xls` (pre-2007) is not supported; save as `.xlsx`. Excel sheets are loaded into memory, so very large sheets should be saved as CSV.
- Rows rejected during an incremental run are not re-read later unless they change or the watermark is reset; the run log warns when this happens.
- Dremio reads use the REST API (500 rows per call); Arrow Flight is the faster path for very large datasets.
- Each agent runs up to `MaxParallelRuns` pipelines at once (default 4), under the platform-wide cap in Runtime Settings.
- Data IQ trains on a sample: at most 100,000 rows on the web server, or 1,000,000 rows on an agent that can train. Linear models, trees, forests and gradient boosting are built in (XGBoost and LightGBM with the optional Python engine); neural networks are not included.
- Unique rules hold up to 5 million distinct keys in agent memory; beyond that the rule reports that it checked only the first 5 million.
- Quality rules check what is written in this run, not the whole target table (for Append and Upsert, earlier rows are not re-checked).
- Alerts use plain SMTP with optional STARTTLS; there is no Teams/Slack channel yet.
- Pipelines compiled before this version cannot be exported as a release for an older version; deploy the latest version, then export.
- Replace and Upsert into SQL Server hold one transaction for the whole load. Very large first loads may need a larger log or batching by partition.
- SMTP supports STARTTLS (587) but not implicit TLS (465).

## What's new in 1.16 — Flow, Prepare and Dashboards (ECharts)

- **Visual Flow** (`/flow`): one interactive graph of sources → pipelines → tables, coloured by last run status. Click a node to open, run, rebuild everything downstream, see impact, or chart a table.
- **Interactive Prepare** (`/prepare/{pipeline}`): click a column or a cell to get suggested fixes (filter, fill empties, trim/case, parse dates/numbers, split, extract, round, remove). Each click becomes a normal pipeline step, validated before it is kept; undo and save.
- **Charts** (`/charts`): bar, stacked, line, area, pie, donut, scatter, heatmap, funnel, KPI and table on any approved source, with time grains, series, measures, filters and top N.
- **Dashboards** (`/dashboards`): a 12-column grid of charts with shared filters and auto-refresh.
- Charts use Apache ECharts 5.6 (Apache-2.0), shipped in `wwwroot/lib/echarts`. It works offline and fits the strict `script-src 'self'` policy.

## What's new in 1.17: drill-down and export

- **Click to filter**: on a dashboard, click a bar, line point, slice or funnel step. Every chart then filters to that value. Click it again, or press ✕ on the chip, to undo. This works for charts grouped by exact value.
- **Export any chart**: hover over a chart to see **PNG** (picture) and **CSV** (the numbers behind it). In CSV files, text cells starting with `= + - @` get a leading `'`, so a spreadsheet can't run them as formulas.

## What's new in 1.18: sensitive-data masking and Projects

### Sensitive data is masked
- A column counts as **sensitive** if the catalog marks it so, or the profiler flagged it, or its name looks personal. Examples: email, phone/mobile, Emirates ID, passport, IBAN, card number, names, address, date of birth, salary.
- A catalog entry that says "not sensitive" always wins.
- **Administrators**, and users given **Can see sensitive data** (Admin → Users & Roles), see real values. Their views are audited as `sensitive.view`, at most once per user and object every 10 minutes.
- **Everyone else sees masked values** in previews, the Prepare grid, charts, dashboards, CSV exports, Ask your data, profiles and quality-rule samples. How values are masked:
  - Emails keep the first letter and the domain: `a••••@corp.ae`.
  - Long numbers keep the last 4 digits: `••••4567`.
  - Everything else shows as `••••`.
- The Prepare grid offers no value-based suggestions on a masked column.
- Pipelines still load real data. Masking only changes what people see.
- **Limitation:** masking matches column names. A new column that a step derives from a sensitive one (for example an email domain) is not masked automatically. Mark it sensitive in the catalog.

### Projects (workspaces)
- **Projects** (Start here → Projects) group pipelines, connections, scenarios, charts and dashboards.
- Items in a project are visible only to its members and administrators. Items in no project are **shared**, as before.
- **Member roles:**
  - **Owner** manages members and the project.
  - **Editor** changes the project's items, so team mates can edit each other's pipelines.
  - **Viewer** can only look.
- The platform role still applies on top: a Viewer account cannot edit anything, even as a project Editor.
- **Top-bar project switcher:** choose a project and Pipelines, Runs, Flow, Scenarios, Schedules, Monitoring, Freshness, Needs attention, Quality, Charts and Dashboards show only that project. Anything new you create goes into it. Shared connections stay listed.
- Impact analysis still follows pipelines in other projects, so nothing that would break is missed. It shows them without their names.
- Deleting a project keeps its items; they become shared.
- Metadata table `de.projects` is created automatically (also in `deploy/sql`).

## What's new in 1.19: SQL step and "Keep first N rows"

- **SQL step** (Add step → SQL). Write one `SELECT … FROM input` over the rows arriving at that point in the pipeline:
  - Clauses: `WHERE`, `GROUP BY` (columns, positions or expressions), `HAVING`, `ORDER BY`, `LIMIT` / `TOP`, `DISTINCT`, `CASE`.
  - Aggregates: `SUM`, `AVG`, `MIN`, `MAX`, `COUNT`, `COUNT(DISTINCT …)`, also inside expressions.
  - Window functions: `ROW_NUMBER`, `RANK`, `DENSE_RANK`, `LAG`, `LEAD`, and `SUM`/`COUNT`/`AVG`/`MIN`/`MAX … OVER (PARTITION BY … ORDER BY …)`, including moving averages with `ROWS BETWEEN n PRECEDING AND CURRENT ROW`.
  - SQL spellings: `LIKE`, `BETWEEN`, `CAST`, `ISNULL`/`IFNULL`/`NVL`, `LENGTH`, `SUBSTR`, `GETDATE()`, `CURRENT_DATE`, table aliases and comments.
- **How it runs:** the query is translated into ordinary steps (the editor lists them as you type) and run by the pipeline engine. It is never sent to a database. So it works for every source and destination, and preview, lineage, impact analysis, quality rules, masking and the agent all work unchanged.
- **Not supported**, each with a clear message:
  - joins (add a Lookup step first);
  - sub-queries and CTEs (chain several SQL steps);
  - `UNION`;
  - any statement other than `SELECT`.
- **Keep first N rows**: a streaming step that stops reading once it has enough rows. `LIMIT` uses it.
- **Change tracking:** cannot be combined with a SQL step that groups, removes duplicates or limits rows.
- **Upgrade note:** update remote agents to 1.19 before deploying pipelines that use these steps.

## What's new in 1.20: run inside the database (pushdown)

- **What it does:** tick **Load policy → Run inside the database when possible**. When the source and destination use the **same SQL Server or PostgreSQL connection**, the whole pipeline (mapping and steps, SQL steps included) becomes one `INSERT … SELECT`. The database runs it inside the normal load transaction, so no rows travel to the agent. Every write mode works: Replace, Append, Upsert and History use the existing staging and merge. Reconciliation totals are measured from the query, and a failure rolls everything back.
- **Exact results:** a pipeline only qualifies if the SQL gives exactly the engine's result.
  - Text comparisons are exact and case-sensitive. SQL Server compares the bytes, so trailing spaces count; PostgreSQL uses the `"C"` collation.
  - Empty text becomes NULL, trimming removes the same characters as the engine, division by zero gives NULL, and decimals round half away from zero.
- **What runs in the engine instead:** anything that can't be made exact. The designer lists the reasons; the main ones are:
  - SQL Server decimal division;
  - AVG;
  - text grouping or distinct on SQL Server;
  - order-dependent window functions;
  - lookups and unions;
  - conversions that could reject rows;
  - quality rules;
  - change tracking.
- **The SQL is versioned:** it is stored in the package as `indatabase.json` (ETL-IR 1.4), hashed like every other file, and shown in the designer.
- **Differences from the engine:**
  - A value too large for its column stops the run; the engine would reject that one row.
  - Rows with no value in a required (NOT NULL) column are counted and rejected as before.
- **SQL Server version:** trimming uses `TRIM(chars FROM …)`, which needs SQL Server 2017 or later.
- **Testing:** the generated PostgreSQL SQL was run on a real PostgreSQL server and matched the engine row for row. The SQL Server SQL and the driver path were not run against a live server during development. Try a pipeline on a test database first.
- **Agents:** agents older than 1.20 ignore the plan and process rows themselves, with the same result.

## What's new in 1.21: cloud files, Excel output and Snowflake

- **Cloud files** (new connection type): one connector for CSV, Excel, JSON and Parquet files. It reads from and writes to these locations:
  - **SharePoint / OneDrive**, through Microsoft Graph. It signs in as an Entra ID app with client credentials. Uploads over 4 MB use an upload session.
  - **Azure Blob Storage**, with a SAS token.
  - **Amazon S3 and S3-compatible stores** (MinIO, Wasabi, Ceph). Requests are signed with AWS Signature V4, and the signatures were checked against AWS's own botocore library.
  - **An HTTPS link**, with an optional bearer token. Read only.
- **Wildcards:** a name such as `sales_*.csv` reads every matching file as one table. Each file must have the same columns.
- **Excel worksheets:** `file.xlsx!Sheet` picks a worksheet; otherwise the first sheet is read.
- **Temporary copies:** files are downloaded to a temporary folder on the agent and deleted after the read.
- **Writing:** CSV or Excel, with write mode Replace. The file is uploaded only when the load completes, so a failed load leaves the old file in place.
- **Security:** credentials only travel over HTTPS. Plain HTTP is accepted for this machine only.
- **Excel output:** the export folder is now "File export folder (CSV or Excel)". Excel files are real .xlsx workbooks with:
  - numbers stored as numbers and dates as dates;
  - a bold, frozen header row and a filter;
  - up to 1,048,575 rows.

  They are built without third-party libraries and were verified with openpyxl.
- **Snowflake** (source): tables, views, read-only queries and incremental loads, through the Snowflake ODBC driver, which must be installed on the servers.
- **Not included yet: SFTP.** It needs an SSH library, which this release does not add.
- **Testing:** the SharePoint, Blob and S3 code was tested against a local stand-in server, not the real services. Test the connection on a real account first.

## What's new in 1.22: partitioned runs and backfill

- **Partition column:** under Load policy, pick a date column that is mapped and still in the output.
- **Backfill:** choose a date range and a partition size (day, week, month or year). Each partition becomes its own run, with its own load transaction, log and retries.
  - Up to 8 partitions run at once, spread across your agents.
  - With write mode **Replace**, a partition run deletes and reloads only its date range. The rest of the table is untouched. Append and Upsert also work.
  - The source reads only the range where it can: SQL Server and Oracle sources get the filter pushed down. The agent still checks every row.
  - Backfills never move the incremental watermark, and they don't send per-partition alerts.
- **Destinations:** backfills load into SQL Server, PostgreSQL, MySQL or Oracle.
- **Backfills page:** progress, one tile per partition (each opens its run), Cancel (queued partitions stop, running ones roll back) and **Retry failed partitions**.
- **Fixed:** saving a pipeline now keeps its project (new pipelines created while a project is chosen land in it), its "run inside the database" switch and its partition column.

## Python steps, notebooks and code library (v1.23)

- **Python step** (Designer → 🐍 Python): write `def transform(df)` returning a DataFrame (or a list of dicts). Declare the new output columns and their types; the input columns pass through unless "keep input" is off. Each run starts a fresh Python process with:
  - an approved module list (Admin → Runtime Settings → Python; the defaults are pandas, numpy and safe parts of the standard library; os, sys, subprocess and socket can't be added);
  - the code checked before it runs (no eval/exec/open/`__import__`/getattr, no double-underscore attributes);
  - network refused, files limited to the step's own temp folder, a memory cap (Linux/macOS) and a time limit (the process is killed).
- **Notebooks** (Explore & design → Notebooks): SQL and Python cells over a typed, masked sample of a project dataset. They are read-only: nothing is written back. "Add to pipeline" turns a SQL cell into a SQL step and a Python cell into a Python step, with column names mapped to the pipeline's.
- **Code library** (Explore & design → Code library): reusable `lib_*` Python modules and SQL snippets, either shared or per project. A project module wins over a shared one with the same name. Pipelines keep a copy of the modules they were saved with, so a later library edit doesn't change a deployed version.
- **Requirements:** Python 3.10+ with pandas on the web server (for checks, previews and notebooks) and on every agent that runs Python steps (`Agent:PythonPath` if it isn't on PATH). Use "Test on this server" in Runtime Settings to check the setup.
- **Honest limits:** the guards are best effort, not a security boundary. Run agents under a low-privilege account, and give pipeline-edit rights only to people you'd trust with a script. There is no package installer: modules must already be installed and on the approved list.

## Visual ML: AutoML, explanations, Score step and drift monitoring (v1.24)

- **AutoML** (Intelligence → Experiments → "Run AutoML"): trains linear (ridge / logistic), random forest and gradient boosting models on the same stratified split, measures each on the same held-out rows, and ranks them in a leaderboard (R², AUC or macro F1, plus MAE or accuracy and training time).
  - Trees are histogram-based (≤ 32 bins per feature) and written in C#, so they need no Python.
  - Results are deterministic for a given seed.
  - Gradient boosting holds back 15% of the training rows to choose its number of rounds (early stopping).
  - Trees train on at most 50,000 rows; the leaderboard says so when it samples.
- **Explanations:**
  - **Permutation importance:** the drop in the test score when one column is shuffled.
  - **Partial dependence:** the average prediction as one column varies.
  - **"Why?" for any scored row** (Predictions → Use → Score): how the prediction changes when each value alone is replaced by a typical one (the training average, or the most common category). For tree models these effects are not additive; they show direction and size.
- **Deployment:** "Add to pipeline" (or "🔮 Score with a model" in the designer) adds a **Score step**.
  - The step carries the model version in a portable form (weights or trees). The agent scores every row with a small evaluator in the runtime; no Data IQ code and no Python run there.
  - Output columns are the same as before: `X` for regression; `X_label` and `X_probability` for yes/no; `X_label` and `X_p_<class>` for multi-class; `X_model` always.
  - Adding another version of the same model replaces the step.
  - Linear models can still be added as formula columns instead. Those can run inside the database (pushdown) but are not monitored.
  - The package format is now ETL-IR 1.5. Agents older than 1.24 cannot run Score steps, so upgrade them.
- **Monitoring** (Predictions → Use → Monitor; "Data: Stable/Shift/Drift" in the registry):
  - Registering a model stores its training distributions: deciles for numbers, the top 12 values for categories, and the prediction's deciles.
  - Every successful run with a Score step records the same counts for the rows it scored.
  - The page shows the population stability index per run: under 0.1 stable, 0.1–0.25 shifting, above 0.25 drift. It names the input that moved most and compares training and run distributions side by side.
  - Models registered before 1.24 have no baseline. Register the run again to monitor them.
- **Not included yet:**
  - hyperparameter search beyond the fixed settings shown;
  - cross-validation;
  - accuracy monitoring against actual outcomes, because that needs the true values to arrive later;
  - drift alerts by email or on Needs attention;
  - real-time scoring API endpoints.

## GenAI: LLM gateway, Prompt Studio and knowledge banks (v1.25)

- **LLM gateway** (Admin → LLM Settings, Admin → AI usage): every model call from the web app goes through one gateway, and agents report their AI-step usage per run.
  - **Connections:** a Default connection plus any number of named ones. Providers are OpenAI-compatible (vLLM, Ollama, OpenAI…), Azure OpenAI (deployment name as the model) or Anthropic. Each can have an embedding model, prices per million tokens and a **monthly token budget**; once the budget is used, calls are refused and agent runs get no model for their AI steps.
  - **Personal-data redaction** (on by default): e-mails, phone numbers (international and UAE), Emirates IDs, IBANs and Luhn-valid card numbers become placeholders before text leaves the server, and are restored in the answer. This covers the web app and agents. Names and addresses are not detected; mark those columns sensitive so samples mask them.
  - **Usage log:** user, purpose, connection, model, tokens (as the provider reports them, otherwise estimated), time, failures and the number of redactions. Prompts and answers are **not stored**. The AI usage page shows totals, estimated cost, budget bars, tokens per day, and breakdowns by purpose and by user.
- **Prompt Studio** (GenAI → Prompt Studio):
  - Write a prompt over a dataset's columns (`{{Column}}`) whose answer is free text, one label from a list, or named fields.
  - Test it on 5–20 rows of a masked sample, optionally against a second model side by side (rows where the models disagree are highlighted).
  - Every answer is validated exactly as the pipeline step validates it; invalid answers are shown, not hidden.
  - "Add as a step" inserts an **AI enrich → Your own prompt** step. All AI steps in a pipeline use one model connection, chosen in the step.
- **Knowledge banks** (GenAI → Knowledge banks): upload .txt, .md, .csv, .json, .html or .docx files (up to 10 MB each, 5,000 passages per bank).
  - **Indexing:** text is split into ~1,000-character passages. Search is BM25 keyword search, blended with embedding similarity when the connection has an embedding model; changing the connection re-embeds.
  - **Answering:** answers come only from the top passages and carry numbered citations. When no passage matches (by keyword, or similarity ≥ 0.6), **the question is not sent to the model**.
  - **Checks:** citations to passages that weren't given are removed, sentences without a citation are flagged, and numbers that don't appear in the cited passages are listed.
  - **PDFs:** PDF text extraction is not included in this build; save PDFs as .docx or text first.
- **Existing AI features** (Ask your data, explanations, AI drafts, model recommendations, AI enrich steps) now also run through the gateway, and are logged with their purpose.
- **Not included yet:** agents that use tools, fine-tuning, PDF/OCR ingestion, streaming answers, and per-user or per-project budgets (budgets are per connection).

## Rolling aggregates: daily, weekly, monthly summaries kept current (v1.26)

For large fact tables where dashboards need summaries by day, week or month that include **today so far** and **this week to date**.

- **Define once** (Start here → Rolling aggregates):
  - the fact table and its date column;
  - optional group-by columns (branch, channel…);
  - measures: SUM, COUNT, COUNT DISTINCT, AVG, MIN, MAX;
  - grains: daily, weekly, monthly, quarterly, yearly;
  - when weeks start: Monday, Sunday or Saturday;
  - the time zone that decides when a day ends (default Asia/Dubai);
  - how often to refresh (default every 15 minutes);
  - a database destination and a table prefix.
- **One summary table per grain** (`<prefix>_Daily`, `_Weekly`…), built by a generated pipeline that is deployed when you save (or sent for approval where deploys need one). Columns: `PeriodStart`, `PeriodEnd` (exclusive), `Grain`, your group-by columns and measures, `Status` and `RefreshedAt`. `Status` is **Open** for the current period, still filling; it is **Final** once the period has closed.
- **How a refresh works:**
  - Each run recomputes only the open period, plus any period that closed since the last successful refresh.
  - Example (daily, every 15 minutes): at 23:50 the run refreshes today. At 00:05 it recomputes yesterday one last time, including its last 10 minutes, and starts today. From 00:20 on it reads today only.
  - Weeks and months work the same way: last week is final, this week is "week to date".
  - The fact table is read only for that date range: pushed down as a `WHERE` clause on SQL Server and Oracle; other sources are read in full and filtered by the agent.
  - The destination replaces only that range, in one transaction.
  - A failed refresh changes nothing; the next one covers the same periods again.
- **Late-arriving rows:** a late-data window of N periods recomputes the last N closed periods on every refresh. The default is 0: closed means final.
- **Rebuilds:** "Rebuild all periods" recomputes everything. Changing the source, date, grouping, measures, week start or time zone rebuilds automatically on the next refresh.
- **Status page:** for each grain, the open period, what is final, the last refresh and its rows, and what the next refresh will read. A "For front-end developers" section lists the table and column contract, with example queries.
- **Runs and alerts:** refreshes appear in Runs like any run. Only failures alert, so frequent successes don't flood mail.
- **New in the expression language:** `PARAM('name')` (run parameters), `DATE_TRUNC('week_sunday' | 'week_saturday', …)` and `DATEADD('quarter', …)`.
- **Limits:**
  - Aggregation runs in the agent, not inside the database, so very large open periods are read row by row.
  - Each refresh is one run per grain, so run history grows quickly; filter Runs by pipeline.
  - Dates in the fact table are read as local times of the chosen time zone.
  - In pipeline previews `Status` shows "Unknown", because it is only known during a refresh.

## Collaboration: Git per project, discussions and inbox, plugins (v1.27)

- **Git per project** (Projects → a project → Git): connect a repository over HTTPS with a personal access token (GitHub, GitLab, Azure DevOps, Bitbucket, company Git servers), a branch and a folder.
  - **Commit and push** writes the project's pipelines and scenarios as the same readable design files as Export designs, then commits them with your name and pushes.
  - **Compare** shows each design as Same, Changed, Only here or Only in Git.
  - **Compare and pull** previews what pulling would do; pulling saves changed pipelines as new versions. Deploying stays a separate, audited step, and pulling never deletes anything.
  - **History and branches:** see the branch's history, create a branch from the current one, and switch the project to another branch.
  - **Merging:** merge branches with a pull request in your Git service, then pull the target branch.
  - **Token security:** the token is stored encrypted and sent only as an HTTP header through git's environment, never in the remote address, a command line, `.git/config` or the repository.
  - **Requirements:** the `git` command line on the web server (Git for Windows). SSH remotes are not supported.
- **Discussions:** a Discussion panel on pipelines, rolling aggregates, prompts and knowledge banks.
  - Threads with replies; mention a colleague with `@user-name`.
  - Resolve a thread; a new reply reopens it.
  - Only authors edit their comments; authors or administrators delete them.
- **Inbox:** a bell with an unread count in the header, and an Inbox page listing mentions and replies to threads you took part in, each linking to the discussion.
- **Plugins** (Admin → Plugins): a zip with `plugin.json` and optional `python/lib_*.py` modules.
  - **Step templates** have typed parameters (column, columns, text, number, choice) and expand into ordinary steps (designer → "🧩 From a plugin"), which are validated and previewed like hand-made steps.
  - **Python modules** join the shared code library for guarded Python steps.
  - **Install checks:** installing validates every template (unknown placeholders, invalid steps and Score steps are refused). Reinstalling the same id upgrades in place; plugins can be disabled or uninstalled, and pipelines keep what they were saved with.
  - **Safety:** no plugin code runs in the server.
  - **Sample:** `deploy/plugins/uae-data-kit.zip` adds date parts with Sunday or Saturday weeks, VAT and gross, UAE phone clean-up, a drop-rows-missing-fields step, and the `lib_uae` module (`emirate()`, `local_phone()`).
- **Not included:**
  - merging inside Daxora ETL (use your Git service's pull requests);
  - Git for dashboards, prompts and knowledge banks (pipelines and scenarios only);
  - e-mail for mentions (the inbox only);
  - plugins that add new connectors or run .NET code.

## No-code steps with AI (v1.28)

Every pipeline step can be described in plain words instead of filled in by hand.

- **✨ Describe a new step** (next to Add step): for example "keep only listings in Dubai and add the price including 5% VAT" or "total revenue and number of orders per branch and month". Choose a step type, or let AI choose one or more steps. The suggestion is shown first; Add inserts it after the selected step.
- **✨ Edit this step with AI** (on every selected step): for example "make it Dubai or Sharjah" or "also exclude cancelled orders". The model sees the step's current settings and keeps its type; Apply replaces the settings.
- **What the model sees:** the request and the columns arriving at that point in the flow, with their types, including columns made by earlier steps. If you allow it, three sample values per column are also sent; sensitive columns stay masked, and samples are skipped after AI or Python steps. Personal data is redacted by the LLM gateway, and the call is logged under "step draft" on AI usage.
- **Checks:**
  - Each suggested step is read into the ordinary step definition and kept only if the pipeline's own flow check accepts it at that position. Unknown columns, wrong types and invalid expressions are refused, with the reason shown.
  - Anything that could carry code, a model, another source or a model connection is removed.
  - Nothing changes until you click Add or Apply, and Preview result shows the real effect before you save.
- **Covered step types:** Filter, Derived column, Business rule, Select, Rename, Convert, Clean text, Null handling, Split, Merge, Deduplicate, Sort, Group by / aggregate, Window, Unpivot, Pivot, AI enrich and Keep first N rows.
- **Not covered** (these keep their forms):
  - SQL and Python steps: AI never writes code that runs.
  - Lookup and Union: they need another source to be chosen.
  - Score: it needs a registered model.
  - Custom prompts: build them in Prompt Studio.

## Landing page, sign-in and organisation (v1.29)

- **Landing page (`/`)**: animated hero (live data-flow illustration, rotating headline), source marquee, six feature pillars, a live rolling-aggregate chart, a four-step "how it works", a tabbed feature tour, safeguards and count-up figures. Animations are pure CSS/SVG plus a small reveal script; content stays visible without script and nothing moves when the user prefers reduced motion. Rendered statically (no server connection needed).
- **Sign-in (`/login`)**: split layout with the animated brand panel, organisation logo/name, an optional notice and help text, show/hide password, SSO and Windows buttons when enabled, and a language menu.
- **Languages**: English today. Request localization and a culture cookie (`/culture?c=en`) are in place, `<html lang dir>` follows the language, and interface text for public pages goes through `UiText.T(key)` with English fallback. Arabic, French, Hindi and Urdu are listed as "coming soon" (Arabic and Urdu right-to-left ready). Adding a language = a translation table + marking it available in `UiLanguages`.
- **Admin › Organisation (`/admin/organization`)**: name, initials, logo (PNG/JPEG/SVG ≤ 200 KB; SVGs with scripts or event handlers are refused), industry, country, contact e-mail, currency, default language, first day of the week (default for new weekly rolling aggregates), date format, sign-in notice and help text, with a live sign-in preview. Changes are audited (`settings.organization`).
- **Admin › Users & roles**: summary tiles, search and role/status filters, and **Unlock** for accounts locked after failed sign-ins (audited `user.unlock`), alongside add, edit, role, sensitive-data access, reset password and enable/disable.

## SFTP and dashboard e-mails (v1.30)

### SFTP (source and destination)
- **Data Sources › New connection › Cloud files › Where the files are: SFTP server.** Server, port (22), user name, and sign-in with a **password** or a **private key file** (OpenSSH/PEM: RSA, ECDSA, Ed25519) stored on the server that runs the load; the key's passphrase or the password goes in Secret (encrypted).
- **Host key pinning:** the server's SHA-256 fingerprint must be entered. Leave it blank and click Test: the connection is refused and the server's fingerprint is shown, so it can be confirmed with the server owner and pasted in. A changed key is refused with a clear warning (possible interception).
- Folders: `/data/in` is an absolute path; `in` starts in the user's home folder. Read CSV, Excel, JSON and Parquet, with `*` to read many files as one table (same columns). Write CSV or Excel (Replace): uploaded as `name.part` and renamed into place, so readers never see a half-written file; a failed load leaves the old file.
- Uses the SSH.NET library (`SSH.NET` 2024.2.0, MIT). Agents that run SFTP loads need network access to the SFTP server (and the key file at the same path).

### Dashboard e-mails
- On any dashboard: **E-mail › Add a schedule.** Daily (optionally skipping days such as the weekend), weekly (day of week) or monthly (day 1–28), at a time in the platform time zone; up to 50 recipients and 10 schedules per dashboard; optional message; optional Excel attachment.
- The e-mail has the KPIs at the top, then each chart's figures (top 15 rows) as a table with bars, which displays correctly in Outlook and mobile mail apps, and a link to the live dashboard when the public address is set. The Excel attachment has one sheet per tile with all rows.
- **Preview** shows the exact e-mail before saving; **Send now** sends it immediately.
- **Security:** each schedule runs as its owner (whoever last saved it) with their current role and project access; if the owner is disabled or loses access, nothing is sent and the reason is shown. Sensitive columns are always masked in e-mails, even for people allowed to see them.
- Each scheduled time is tried once (a send missed by more than 6 hours while the server was down is skipped, not sent late). Results appear on the schedule and in Notifications; changes are audited (`dashboard.mail.*`).
- Needs e-mail set up in Admin › Email Settings.

## Hardening (v1.31)

### Charts on big tables
- Charts read at most 200,000 rows. A chart over a larger table is now **refused** with an explanation, instead of showing totals that silently cover only part of the table. The fix is to chart a **rolling aggregate** (daily, weekly or monthly totals in the warehouse).
- If a sample is genuinely acceptable, the chart editor has "Use only the first 200,000 rows…"; the chart then says "Sample: the first 200,000 rows only; totals do not cover the whole table".
- Dashboard e-mails show such a tile as "Not available" with the same reason.

### Python
- New setting (on by default): **Only administrators can add or change Python code**. It applies to Python steps, Python modules in the Code library, notebook Python cells, and previews of unsaved designs. Other users can still run and preview code an administrator saved. Changes are audited.
- **Memory limit on Windows:** Python now runs inside a Windows job object with the configured memory limit, and Python and anything it starts are killed with the job. If the limit cannot be applied, Python is stopped rather than run without it. (Linux keeps its resource limit.)
- Python is still not a security boundary. Run agents that execute Python under a low-privilege service account.

## Production readiness (v1.32)

### Destination write test (for the pilot)
- **Data Sources › Write test** (administrators) on any destination connection runs every load mode the connector offers against the real server, using new tables named `df_selftest_<id>`, and reads the results back:
  create and load, exact value comparison (Arabic text, quotes and commas, decimals, dates, date-times, NULLs), upsert on the key, append, history (SCD 2), and a timed bulk load (default 50,000 rows; up to 1,000,000) with rows per second.
- Nothing else is touched. The test tables are left empty (the report lists them to drop). Results are audited (`connection.selftest`).
- It runs from the web server; agents that load the destination need the same network access and drivers.

### Metadata and retention
- The Needs-attention list now shows a **problem** when the environment is Production but metadata is still in JSON files, with the steps to switch (`DataEngineering:MetadataProvider = SqlServer`, `ConnectionStrings:Metadata`); files are imported into SQL Server automatically on first start.
- Fixed: in SQL Server mode the health check reported the file store instead of SQL Server.
- Inbox items are trimmed (read items older than 180 days; at most 500 per person). Runs, run logs and audit already follow the retention days in Runtime Settings; notifications keep the latest 2,000 and AI usage 13 months.

### Pilot checklist (on your servers)
1. Install on a Windows server; set metadata to SQL Server (above) and restart; check Admin › Diagnostics shows "SQL Server metadata".
2. Add your SQL Server (and Oracle, if used) as a destination and run **Write test** with 200,000 bulk rows. All checks should pass; note the rows/second.
3. Add a source and a real large table; build one incremental pipeline (watermark) and one rolling aggregate (day/week/month) on it; run them on the agent and compare the totals with a query you trust.
4. Point a dashboard at the aggregate tables (not the raw table) and schedule its e-mail to yourself.
5. If you use SFTP: run **Test** on the SFTP connection, confirm the host-key fingerprint with the server owner, then load one file.
6. Python (if used): set a low memory limit (e.g. 200 MB) and confirm a heavy step is stopped with the memory-limit message.

## One-click agents (v1.33)
- **Admin › Runtime Settings › Add an agent** registers the agent, creates its token and downloads a ready-to-install package for **Windows** (service), **Linux** (systemd) or **Docker/Kubernetes**, already filled in with the Daxora ETL address, name, pool and token. See `deploy/README-deploy.md` §3.
- Single-use download link (15 minutes, the creating administrator only); the token never appears on screen.
- PUBLISH.cmd now copies the agent into `publish\web\agent-package`, which the web server packages from (or set `DataEngineering:AgentPackagePath`).

## Parallel runs and the Gulf calendar (v1.34)

### Several pipelines at once
- Each agent now runs several pipelines at the same time: `Agent:MaxParallelRuns` (default 4; the built-in agent 2, set with `DataEngineering:BuiltInAgent:MaxParallelRuns`, since it shares the web server).
- **Runtime Settings › Max pipelines running at once (all agents)** (was "Max concurrent steps", which did nothing) is now a real platform-wide cap that protects source databases when many schedules fire together.
- The same pipeline never runs twice at once (the next run waits); backfill partitions keep their own parallel limit.

### Gulf calendar and UAE data checks (functions in every step, rule and filter)
| Function | Returns |
|---|---|
| `HIJRI_YEAR(d)`, `HIJRI_MONTH(d)`, `HIJRI_DAY(d)`, `HIJRI_DATE(d)`, `HIJRI_MONTH_NAME(d [, 'ar'])` | Umm al-Qura Hijri date parts |
| `IS_RAMADAN(d)` | true during Ramadan |
| `IS_UAE_WEEKEND(d)` | Sat–Sun from 2022, Fri–Sat before (historical data stays right) |
| `IS_UAE_HOLIDAY(d)`, `UAE_HOLIDAY_NAME(d)` | New Year, Eid al-Fitr, Arafat Day, Eid al-Adha, Islamic New Year, Prophet's Birthday, Commemoration Day, National Day |
| `IS_UAE_WORKING_DAY(d)`, `UAE_WORKING_DAYS(start, end)` | working days |
| `IS_EMIRATES_ID(t)` | 784-YYYY-NNNNNNN-C with a valid check digit |
| `IS_UAE_MOBILE(t)`, `UAE_MOBILE(t)` | validation; any format to +9715XXXXXXXX |
| `IS_UAE_TRN(t)`, `IS_IBAN(t)` | VAT TRN; IBAN check digits (AE = 23 characters) |
| `EMIRATE(t)` | 'DXB', 'دبي', ' dubai ' → Dubai (all seven, English/Arabic/codes) |
| `ARABIC_NORMALIZE(t)` | diacritics removed, alef/ta marbuta/ya unified, for matching Arabic names |

Islamic holidays follow the Umm al-Qura calendar; official dates are confirmed by moon sighting and can differ by a day, and the Cabinet sometimes moves holidays.

**Rolling aggregates › Gulf calendar columns** (on by default for new aggregates) adds HijriYear, HijriMonth, HijriMonthName, IsRamadan, UaeHoliday and IsUaeWeekend to the daily table, so a dashboard can compare this Ramadan with last Ramadan. To add them to an existing aggregate, also change its table prefix (new tables are written).

## Run explanations, self-healing and the BI catalog (v1.35)

### "What happened" on every run
- Each run page opens with a plain-language explanation built from facts only (no AI): the outcome, the likely cause of a failure (login refused, no permission, timeout, unreachable server, disk full, out of memory, duplicate keys, too-long text, quality rule, reconciliation, source changed), and comparisons with the pipeline's recent successful runs: "took 3× longer because it read 3× more rows", "slower with the same rows: the servers were slow", "read no rows (usually ~10,000)", time spent waiting for an agent, retries, rejected rows and the column behind them.
- Failure e-mails start with the same explanation.

### Self-healing with consent
- **Renamed source column:** when a mapped column disappears and a similar one appears, Daxora ETL proposes reading the new column into the existing destination column (destination table, history and steps unchanged), with the evidence (same type, how alike the names are, only pair left).
- **Removed source column:** keep the destination column and fill it with NULL instead of failing.
- **Preview** shows the rows the pipeline would load after the fix, without saving anything; **Apply & re-run** saves a new version, deploys and re-runs (audited).

### BI catalog (Daxora ETL side of the NxtBI bridge)
- Rolling aggregates have **Publish to BI tools**. Admin › Organisation › **BI tools** creates a read-only key (stored as a hash, shown once).
- `GET /api/bi/v1/datasets` with `Authorization: Bearer dfbi_…` lists each published table: name, grain, database type, server, database, schema, table, columns with roles (period, dimension, measure, calendar, status), the final-through date, last refresh and refresh interval. No passwords and no data rows; the BI tool reads the tables with its own database account.
- The NxtBI side (reading this catalog, one sign-in) still has to be built in the NxtBI code base.

## Holiday corrections, cost view, compliance pack, Arabic (v1.36)

### Official holiday dates
- Admin › Organisation › **Official holiday dates**: enter the announced dates (Eid after moon sighting, holidays moved by the Cabinet), or cancel a calculated one. They take precedence in `IS_UAE_HOLIDAY`, `UAE_HOLIDAY_NAME`, `IS_UAE_WORKING_DAY`, `UAE_WORKING_DAYS` and the Gulf calendar columns, on agents too (sent with each run) and in previews.

### Cost & capacity (/cost)
- Agent hours, runs, hours spent on failed runs and rows read for the last 7, 30 or 90 days; agent minutes per hour of the day with queue waiting; every pipeline's agent time, average run, rows and share.
- Suggestions: heavy full loads that should be incremental, pipelines whose failures waste agent time, the busiest hour when runs queue for agents, slow rolling-aggregate refreshes.

### Compliance (Admin › Compliance)
- **Personal-data map** (UAE PDPL record of processing): every column flagged sensitive in profiled tables and pipeline sources, its category (Contact, Name, Identity document, Financial, Credentials, Sensitive, Personal), the table's classification, and every destination column pipelines copy it to. Download as CSV.
- **Find a person's data** (data-subject requests): enter an e-mail, UAE mobile (any format), Emirates ID or name; Daxora ETL searches the matching personal-data columns in readable source tables (up to 25 tables, 200,000 rows each) and reports where it appears. Administrators only; audited without the value.
- **Dubai Data Law labels**: Admin › Organisation › Data classification labels switches the catalog and compliance views to Open / Shared / Confidential / Secret.

### Arabic (العربية)
- Arabic can now be chosen from the language menu in the top bar and on the sign-in page, or set as the organisation's default. The layout is fully right-to-left (menu on the right).
- Translated: the menus, top bar, sign-in page, page titles, environment and role names. Page contents are still English (shown correctly inside the right-to-left layout) and follow in later rounds; a note in the language menu says so.
- Arabic uses the ar-AE culture, so dates stay in the Gregorian calendar (Hijri dates are available through the Gulf calendar functions).

## "One wide table" really builds one table (v1.46.2)

* Choosing **One wide table** now merges every related table into the fact: dimensions reached through another dimension
  (Agent → Team) and detail tables with one row per fact row (a satisfaction survey per interaction). Before, those were
  built as separate `Dim_` pipelines.
* A transaction table that other tables point at (interactions referenced by surveys) is now recognised as the fact
  when it refers to two or more tables and has a date or measure.
* A detail table with several rows per fact row is still kept separate, because joining it would multiply rows.

## Create from a project, connector search (v1.46.1)

* A project page has **New connection** and **New pipeline** buttons; the project becomes your working project, so what you create lands in it.
* "Choose a connector" has a search box that filters by name, category or description (several words narrow the list).
* Project and notebook cards now keep readable contrast in the dark theme.

## Gulf-region apps, compressed MariaDB binlogs, security hardening and overview (v1.46)

- **Four more business apps used widely in the region.** Odoo (external JSON-RPC API with an API key; any model,
  incremental on write_date), Microsoft Dynamics 365 Business Central (API v2.0 with an Entra ID app; the company can
  be given by name), Oracle Fusion Cloud (ERP and SCM, HCM, Sales; offset paging, incremental on LastUpdateDate; basic
  or OAuth) and Zoho CRM (any data centre including zoho.sa; refresh token; up to 50 fields per module, Zoho's limit).
  Tested against local servers that behave like each API; check *Test connection* and a preview on a live account.
- **Compressed MariaDB binlogs.** With `log_bin_compress = ON`, MariaDB compresses row events and statements; change
  capture now decompresses them (tested on MariaDB 10.11, including a compressed TRUNCATE being refused).
- **Security hardening.** Sign-in cookies are HTTPS-only outside development (an install reached by plain HTTP on a
  trusted network sets `DataEngineering:RequireHttps = false`; the sign-in page says so when it applies). Outbound API
  calls refuse cloud metadata addresses after DNS resolution, at connection time, so a name pointing there is refused too.
- **`docs/SECURITY.md`**: the controls as implemented, the hardening steps that depend on the install (certificate for
  the key ring, protected backups), and the known limits, for buyers' security reviews.

## Reverse ETL, six more apps, warehouse bulk loads, SAML, lineage export, dark mode (v1.45)

- **Data back into Salesforce and HubSpot.** Both are now destinations too: upsert on an external ID (Salesforce) or a
  unique property (HubSpot, contacts by e-mail), or create new records, in batches of 200 / 100. Applications have no
  transaction across batches, so records accepted before a failure stay; rejected records are counted and named, and a
  connection setting decides how many may fail before the load stops. HubSpot refuses a whole batch for one bad record,
  so a refused batch is retried record by record to keep the good ones.
- **Six more business apps.** SAP S/4HANA and Gateway OData (V2 and V4, Basic or BTP OAuth, sap-client), NetSuite
  (SuiteQL, token-based authentication signed with HMAC-SHA256), Google Analytics 4 (Data API reports with a service
  account), Google Ads (GAQL queries with a developer token and a refresh token), Xero (custom connection) and Freshdesk.
  Tested against local servers that behave like each API (NetSuite's signature against an independent implementation);
  first use against a live account should be checked with *Test connection* and a preview. Google Ads retires API
  versions about yearly: the version is a connection setting.
- **Bulk loads into Snowflake and Fabric.** Above 50,000 rows (or always, per connection) rows go to a compressed CSV on
  the agent instead of INSERTs: Snowflake uploads it to your user stage (PUT) and reads it with one COPY INTO; Fabric
  uploads it to an Azure Storage folder with the service principal and reads it with COPY INTO under the same identity.
  The COPY runs inside the load transaction, so a failed load still leaves the table as it was; the file is removed
  afterwards. The CSV format was checked by loading it into PostgreSQL; the warehouse statements were checked by
  recording them (no Snowflake or Fabric account was available).
- **SAML 2.0 sign-in**, next to OpenID Connect, for identity providers or policies that need it. Signed responses only
  (assertion or response, SHA-256), with checks against signature wrapping, duplicate IDs, the wrong audience, recipient,
  request or time, and replay. Groups in the assertion map to roles like OpenID Connect groups. Setup: `docs/SSO.md`.
- **Entra ID groups overage.** People in more than 200 groups no longer lose their mapped role: Daxora ETL asks Microsoft
  Graph for their groups with the sign-in token (needs GroupMember.Read.All).
- **Lineage export (OpenLineage).** *Admin › Lineage export* sends an OpenLineage event after each run: the job, source
  and destination datasets with their columns, column-to-column lineage from the mappings, rows written, and the error
  of a failed run. Marquez, DataHub and OpenMetadata read it directly; Collibra and Purview through their OpenLineage
  connectors. A test event and a full download (.jsonl) are on the same page. A lineage endpoint that is down never fails
  a run; the problem is shown on the page.
- **More scripts in chart pictures.** Persian and Urdu letters (joined), Hebrew (right to left), Greek, Cyrillic and
  accented Latin are now drawn. Two Urdu letters the embedded font lacks are drawn with the nearest letter (ہ as ه, ے as
  ى). Chinese, Japanese, Korean and Indic scripts are still left to the table under the picture.
- **Dark mode.** The theme button in the top bar switches between following the system, light and dark (remembered per
  browser). Charts redraw in dark colours. Every page passes the WCAG 2.1 AA contrast checks in dark too.
- **Security review fixes.** An independent review of the new sign-in code found no way to forge a SAML sign-in; it did
  lead to these changes: single sign-on (OpenID Connect or SAML) never signs into a local account that has a password
  (such as the break-glass administrator), SCIM provisioning only manages accounts that sign in through the identity
  provider, numeric or unknown SCIM role values are ignored, the SCIM "last used" time no longer rewrites the settings,
  SAML runs only over HTTPS, refresh tokens are sent only to https token addresses, and staged load files are always
  deleted. Known limit: two posts of the same SAML response racing within milliseconds could both be accepted on a
  multi-server install (the replay check is read-then-write).
- **MariaDB change capture.** The MySQL binlog reader also works with MariaDB 10.5+ (tested on 10.11): its status
  query, older row events and settings are handled. The login needs `REPLICATION SLAVE, BINLOG MONITOR` and `SELECT`.

## Business apps, warehouse targets, MySQL change capture, SSO provisioning (v1.44)

- **Eight business apps, ready to connect.** Salesforce (every queryable field through SOQL, OAuth client credentials),
  HubSpot (CRM objects with all properties), Dynamics 365 / Dataverse (Web API with an Entra ID app), Shopify (Admin
  API), Zendesk (incremental export), Jira Cloud (issues by JQL, projects, users), ServiceNow (Table API) and Stripe.
  Each form asks only for the address, credentials and objects; paging, record location and incremental filters are
  filled in (Salesforce and ServiceNow filter on the pipeline's watermark column; Shopify, Zendesk, Jira and Stripe on
  their own updated or created field). They run on the REST/OData engine, so host checks, retries, rate limits and the
  shared connection pool apply. Tested against local servers that behave like each API; first use against a live
  tenant should be checked with *Test connection* and a preview.
- **Snowflake and Microsoft Fabric as destinations.** Snowflake (ODBC driver; password or key-pair sign-in) and Fabric
  Warehouse (Entra ID: service principal, managed identity or default credential) take append, replace and upsert in one
  transaction. Snowflake commits DDL on its own, so tables and the upsert stage are created before the load transaction;
  Fabric has no inline keys or identity columns, so its stage is a uniquely named table numbered by the writer and
  dropped afterwards. Rows go in as multi-row parameterised INSERTs, which suits incremental and medium loads; very large
  initial loads are faster with the warehouse's own COPY. Verified here by recording the exact statements and running
  them on PostgreSQL; no Snowflake or Fabric account was available, so try a small pipeline first.
- **MySQL change capture.** Reads the binary log as a replica would (no slot or state is left on the server): the keys
  of inserted, updated and deleted rows are taken from the row events, then those rows are read as they are now. Needs
  `binlog_format = ROW`, a primary key, and a login with `REPLICATION SLAVE, REPLICATION CLIENT` and `SELECT`. The
  network client (TLS, caching_sha2_password and mysql_native_password) is built in. TRUNCATE or ALTER on the table, or
  a purged binlog, stops the run with a request to reset the watermark. Tested on a real MySQL 8.0 server.
- **Single sign-on: roles from groups, and SCIM 2.0.** On *Users & Roles › Single sign-on*, map Entra ID or Okta groups
  (or app roles) to Daxora ETL roles; they apply at every sign-in, and *only people in a mapped group* can be required.
  Create a SCIM token there and let Entra ID or Okta create, update and deactivate accounts at `/scim/v2`; deactivation
  disables the account and ends its sessions while history stays, and the last administrator is never removed. Setup
  for both providers: `docs/SSO.md`.

## Accessibility, streaming at volume, Arabic chart labels (v1.43)

- **Accessibility (WCAG 2.1 A/AA).** Text and brand colours meet contrast ratios; links in text are underlined; a visible
  focus ring on every control; a "Skip to content" link; every select and file picker has a label; reduced-motion users
  get no animation. The browser tests scan every page with axe-core in English and in Arabic and fail on any violation.
- **Streaming at volume.** Agents keep the last 50 verified packages by SHA-256 and say which they hold when they ask for
  work, so a stream cycle or a scheduled run of the same version no longer downloads the package again. The bytes are
  verified against the hash on every run; if a package is missing from the cache the attempt fails as retryable and
  the retry fetches it. Older agents keep working unchanged (they send no list and always get the package).
- **Arabic in chart pictures.** E-mailed chart images now draw Arabic category and series names, joined and right to
  left, with Latin words and numbers kept in order (glyphs from DejaVu Sans, embedded). Other scripts are still left to
  the table under the picture. Since v1.43.3 the Arabic letters are drawn with smooth edges, so small marks such as
  the hamza in "أبوظبي" stay visible.
- **Connection reuse (v1.43.3).** Database drivers already keep a connection pool per connection in the agent. REST
  sources now do the same: one pool per API and credentials for the life of the agent, so stream cycles and paged
  reads skip a new TLS handshake each time. Cookies never cross credentials, and connections are recycled every five
  minutes so DNS changes are picked up.

## Upgrade safety, run history at scale, more browser tests (v1.42)

- **Backups are complete with SQL Server**: Admin › Backup now exports every metadata table, the audit trail and the encryption keys from the database into the backup (before, it only zipped the data folder, which in SQL mode holds neither). The zip has the file-store layout, so it restores into either store. The Backup page lists the automatic pre-upgrade backups.
- **Backup from the command line**: `DataEngineering.Web.exe --backup D:\Backups\dataforge.zip [--with-uploads]` writes a backup and exits. `install-web.ps1` runs it before replacing anything and stops if it fails.
- **Upgrade guard**: the first start of a new version backs up the platform (`<data folder>\backups\pre-upgrade-<old>-to-<new>-….zip`, latest five kept) and records `platform.upgrade` in the audit trail. An older version refuses to start on data a newer one used (exit code 3, reason in the log); `DataEngineering:AllowDowngrade` overrides it for a checked rollback. Data from before this check counts as an upgrade and is backed up too.
- **docs/UPGRADE.md**: a step-by-step upgrade, checks after it, and rollback for both metadata stores.
- **Run history at scale**: run lists are filtered and paged in the database with the SQL Server store (new indexes on status, pipeline and time), and claiming a run locks only queued and running runs instead of the whole history. Runs, Needs attention, Freshness, Monitoring, Cost, Flow, the catalog, backfills, aggregates, streams and the health metrics read only what they show. A test fails if a page goes back to loading every run.
- **More browser flows**: the day-one test now also adds and pauses a schedule, checks Deployments, downloads a backup and looks inside it, opens Change capture slots, and signs in as a Viewer (sees pipelines, cannot run them or open admin pages).

## Streaming, SQL Server CDC, several web servers, Arabic e-mails (v1.41)

- **Streaming (near real-time)**: on a change-tracking pipeline, **Start streaming** (every 5, 10, 30, 60 or 300 seconds) runs the deployed version again that long after each run, so changes arrive within seconds plus the run time. Each cycle is an ordinary run with its own transaction and position. Cycles that find nothing are not kept (no run, log or audit entry), and only the latest 100 stream runs stay in history; totals (cycles, rows, last change) show on the pipeline. A failure (after its retries) pauses the stream and alerts as usual; **Needs attention** shows paused and stalled streams; the scheduler restarts a stream whose next cycle was lost. Start and Stop are audited and do not create a new pipeline version.
- **SQL Server Change Data Capture (CDC)**: tables with CDC but no Change Tracking are read through CDC automatically (net changes: upsert and delete). New option **Keep every change**: every insert, update and delete in commit order is appended as a row with `ChangeOperation` (I/U/D), `ChangeTime` and `ChangeSequence` (an audit history; needs Append). Positions are CDC LSNs (`cdc:0x…`). Needs `sys.sp_cdc_enable_table` and SQL Server Agent; if CDC retention (3 days by default) has removed changes since the last run, the run stops and asks for a watermark reset.
- **Several web servers**: with the SQL Server metadata store, the encryption key ring now lives in the database (table `de.dp_keys`; existing key files are imported on first start, so stored secrets stay readable; set `DataEngineering:KeysInFolder` to `true` to keep the shared keys folder instead). New table `de.shared_state` holds what every server must see alike: one-click agent download links (encrypted, single use, served by any server), the replication-slot check and stream totals. **Admin › Runtime Settings › Web servers** lists every server (version, start, last seen, which one runs the scheduler, whether it sees the same data folder); Needs attention warns about mixed versions and data folders that are not shared. Use sticky sessions on the load balancer.
- **E-mails in the organisation's language**: run, drift, quality, stale-data, scenario and agent alerts, the daily summary, dashboard e-mails (right-to-left in Arabic) and the test message follow Organisation › Interface language. Errors, ids and names are not translated.
- **Arabic role names and permissions** on Users, Account and the header.

## Replication-slot safety, Arabic round 4, browser flow tests (v1.40)

- **Change capture slots (Admin › Change capture slots)**: lists every Daxora ETL replication slot on PostgreSQL sources, the pipeline it belongs to and how much WAL it holds on the source. The scheduler checks every 15 minutes. **Needs attention** flags a slot no pipeline reads any more (pipeline deleted, or switched to another load mode) and a slot holding more than 1 GB because its pipeline has not run. **Drop slot** removes an orphaned slot (audited); a slot a pipeline still reads cannot be dropped.
- **Arabic, round 4**: Pipeline designer, Catalog and catalog items, Charts and the chart editor, Data IQ, Predictions and Experiments.
- **Browser flow tests** (`tests/e2e/flows.py`, run by the test suite when Python Playwright is installed): first-time setup, sign out and in, a CSV source by upload, an export destination, a pipeline built in the designer and run by the built-in agent (output file checked), a chart added to a new dashboard, and the designer in Arabic.
- **Fixed (found by the flow tests)**: "Save and run" on a new pipeline started two runs; the pipeline and connection name fields now keep what you type even if you go straight to another control.

## Change capture for PostgreSQL and Oracle, chart pictures, Git over SSH, model versions, Arabic admin (v1.39)

- **Change capture (CDC) for PostgreSQL**: load mode "Change tracking" now works on PostgreSQL tables through a logical replication slot per pipeline (`dataforge_<pipeline id>`, built-in `test_decoding` plugin). Each run reads the transactions committed up to the current WAL position, takes the keys of the changed rows and reads those rows as they are now (present → upsert, gone → delete). Long-running transactions are never skipped. Needs `wal_level = logical`, a primary key, a connection to the primary and a login with REPLICATION. The slot keeps WAL on the source between runs: drop it if the pipeline is retired (`SELECT pg_drop_replication_slot('dataforge_…')`) and consider `max_slot_wal_keep_size`.
- **Change capture for Oracle**: Flashback Version Query (no LogMiner, no extra option). Changed keys between the last synced SCN and the current one are joined to the table `AS OF SCN`, so each run is consistent. Needs `GRANT FLASHBACK ON owner.table` and undo retention longer than the time between runs; if the history is gone, or the table was altered or truncated, the run stops and asks for a watermark reset.
- **Chart pictures in dashboard e-mails**: bar, stacked, horizontal, funnel, line, area, pie, donut and scatter tiles are drawn as PNG pictures inside the e-mail body (inline, no external links), with the exact figures still in a table underneath. On by default per schedule ("Show charts as pictures"); the preview shows the same pictures. Labels in non-Latin scripts are left to the table.
- **Git over SSH**: projects can use `git@host:org/repo.git` or `ssh://` addresses with a deploy key (no passphrase; stored encrypted, written to a private temporary file only while git runs, then deleted). The server's host key is pinned: "Fetch the server's key" shows fingerprints to compare with your provider's, and a different key later stops the connection. Needs the OpenSSH client on the server (Windows: Optional features › OpenSSH Client).
- **Model versions in pipelines**: Predictions › a model › "Versions & pipelines" compares the versions of a model and lists the pipelines scoring with each, marks those behind the Production version, and moves a pipeline to another version in place (same output column; deploy afterwards).
- **Arabic, round 3**: Organisation, Users, Runtime, E-mail, AI model connections, AI usage, Audit, Backup, Compliance, Plugins, Connection ownership and Cost pages, plus stat tiles and status labels.

## Screen tests and Arabic, round 2 (v1.38)

- **Automated screen test**: the test suite starts the real web app, creates the first administrator, and opens every page (about 60) in English and then in Arabic. It fails if any page errors, redirects to sign-in, or (in Arabic) is not right-to-left.
- **Generated sentences in Arabic**: the "What happened" explanation on run details, the suggested-fix texts, and the Needs attention details are built from translatable templates, with durations in Arabic units.
- **More pages in Arabic**: Pipelines, the Data Sources list, and the dashboard view. Admin pages are still English.
- A coverage test makes sure every template and label used on these pages has an Arabic entry.

## Arabic page content, round 1 (v1.37)
- Fully in Arabic now: **Home (Overview)**, **Needs attention**, **Runs**, **run details** (headings, figures, status, fixes) and **Dashboards** list, plus the Connect / Build / Run / Monitor step bar, page subtitles of these pages, empty states, run statuses and the project switcher.
- Still English inside these pages: names users typed (pipelines, dashboards), error messages coming from databases, and the generated sentences of "What happened" and the Needs-attention details.
- Translation mechanics: `UiText.Tr("English text")` for labels and `UiText.F("{0} run(s) failed…", n)` for sentences with numbers. A test fails the build if any text sent through them, or any menu item, has no Arabic.
