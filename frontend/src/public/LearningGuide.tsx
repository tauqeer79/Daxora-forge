import { PagedTable } from "../PagedTable";
import type { CSSProperties } from "react";
import { t } from "../i18n";
export function LearningGuide() {
  return (
    <div>
      {" "}
      <div className={"page-head"}>
        <div className={"ph-title"}>
          <div>
            <h1 tabIndex={-1}>{t("Learning guide")}</h1>
            <p className={"muted"}>
              {t(
                "Daxora ETL has about 60 screens, but daily work uses about 10 of them: connect a source, build a pipeline, run it, watch it. Learn those first, then the rest by menu group.",
              )}
            </p>
          </div>
        </div>{" "}
        <div className={"page-actions"}></div>
      </div>{" "}
      <section
        className={"panel guide-stages"}
        aria-label={"How the work flows"}
      >
        <ol className={"guide-flow"}>
          <li>
            <b>
              {"" + t("1 ·") + " "}
              {t("Connect")}
            </b>
            <span>
              {t("Data Sources")}
              {" " + t("·") + " "}
              {t("Quick load")}
              {" " + t("·") + " "}
              {t("Projects")}
            </span>
          </li>{" "}
          <li className={"main"}>
            <b>
              {"" + t("2 ·") + " "}
              {t("Build")}
            </b>
            <span>
              {t("Pipelines")}
              {" " + t("·") + " "}
              {t("Models")}
              {" " + t("·") + " "}
              {t("Data Quality")}
            </span>
          </li>{" "}
          <li>
            <b>
              {"" + t("3 ·") + " "}
              {t("Run")}
            </b>
            <span>
              {t("Schedules")}
              {" " + t("·") + " "}
              {t("Scenarios")}
              {" " + t("·") + " "}
              {t("Runs")}
            </span>
          </li>{" "}
          <li>
            <b>
              {"" + t("4 ·") + " "}
              {t("Monitor")}
            </b>
            <span>
              {t("Needs attention")}
              {" " + t("·") + " "}
              {t("Freshness")}
              {" " + t("·") + " "}
              {t("Lineage")}
            </span>
          </li>
        </ol>{" "}
        <p className={"muted small"}>
          {t(
            "Build is where you spend most time; the other menus support one of these four stages. Admin settings sit underneath all of them.",
          )}
        </p>
      </section>{" "}
      <section className={"panel"}>
        <div className={"panel-head"}>
          <h2>{t("Five-day learning path")}</h2>
        </div>{" "}
        <p className={"muted"}>
          {t(
            "One focused hour a day covers what most users need. Do each day's exercise before moving on.",
          )}
        </p>{" "}
        <div className={"table-wrap"}>
          <PagedTable className={"grid"}>
            <thead>
              <tr>
                <th>{t("Day")}</th>
                <th>{t("Learn")}</th>
                <th>{t("Screens")}</th>
                <th>{t("You can do this after")}</th>
              </tr>
            </thead>{" "}
            <tbody>
              <tr>
                <td>{t("1")}</td>
                <td>
                  <b>{t("Connect and load")}</b>
                </td>
                <td>{t("Data Sources · Quick load · Pipelines · Runs")}</td>
                <td>
                  {t("Copy a file or database table into your warehouse")}
                </td>
              </tr>
              <tr>
                <td>{t("2")}</td>
                <td>
                  <b>{t("Shape the data")}</b>
                </td>
                <td>{t("Pipelines · Transformations · Data Quality")}</td>
                <td>{t("Clean, join, derive columns and reject bad rows")}</td>
              </tr>
              <tr>
                <td>{t("3")}</td>
                <td>
                  <b>{t("Automate")}</b>
                </td>
                <td>
                  {t("Schedules · Scenarios · Backfills · Needs attention")}
                </td>
                <td>
                  {t("Run loads nightly in the right order and fix failures")}
                </td>
              </tr>
              <tr>
                <td>{t("4")}</td>
                <td>
                  <b>{t("Model and understand")}</b>
                </td>
                <td>{t("Profiling · Relationships · Models · Lineage")}</td>
                <td>
                  {t("Build a star schema or one wide table and trace data")}
                </td>
              </tr>
              <tr>
                <td>{t("5")}</td>
                <td>
                  <b>{t("Use and govern")}</b>
                </td>
                <td>
                  {t(
                    "Dashboards · Ask your data · Deployments · Users & Roles",
                  )}
                </td>
                <td>{t("Share results, release safely and control access")}</td>
              </tr>
            </tbody>
          </PagedTable>
        </div>
      </section>{" "}
      <section className={"panel"}>
        <div className={"toolbar"}>
          <input
            type={"search"}
            aria-label={"Search the guide"}
            placeholder={"Search the guide, e.g. schedule, quality, backup"}
          />
        </div>
        <h2 className={"guide-h"}>{t("Start here (daily work)")}</h2>{" "}
        <p className={"muted"}>
          {t(
            "These screens are the core of the product. The bar at the top of each page (Connect, Build, Run, Monitor) follows the same order.",
          )}
        </p>{" "}
        <div className={"table-wrap"}>
          <PagedTable className={"grid"}>
            <thead>
              <tr>
                <th>{t("Screen")}</th>
                <th>{t("What it does")}</th>
                <th>{t("Use it when")}</th>
              </tr>
            </thead>{" "}
            <tbody>
              <tr>
                <td className={"nowrap"}>
                  <a href={"/overview"}>{t("Home")}</a>
                </td>
                <td>{t("Summary of runs, failures and freshness")}</td>
                <td>{t("You start the day")}</td>
              </tr>
              <tr>
                <td className={"nowrap"}>
                  <a href={"/attention"}>{t("Needs attention")}</a>
                </td>
                <td>
                  {t(
                    "Failed runs, stale tables, broken connections and lagging change capture, each with a suggested fix",
                  )}
                </td>
                <td>{t("Something is red")}</td>
              </tr>
              <tr>
                <td className={"nowrap"}>
                  <a href={"/inbox"}>{t("Inbox")}</a>
                </td>
                <td>{t("Approvals and messages addressed to you")}</td>
                <td>{t("Someone needs your decision")}</td>
              </tr>
              <tr>
                <td className={"nowrap"}>
                  <a href={"/projects"}>{t("Projects")}</a>
                </td>
                <td>
                  {t(
                    "Group connections and pipelines by team or subject, with project roles; create new connections and pipelines from a project",
                  )}
                </td>
                <td>{t("You organise work for a team")}</td>
              </tr>
              <tr>
                <td className={"nowrap"}>
                  <a href={"/quick-load"}>{t("Quick load")}</a>
                </td>
                <td>
                  {t(
                    "Pick tables and get a warehouse built in one go: copy as-is, star schema, snowflake or one wide table",
                  )}
                </td>
                <td>{t("You want a fast first warehouse")}</td>
              </tr>
              <tr>
                <td className={"nowrap"}>
                  <a href={"/data-sources"}>{t("Data Sources")}</a>
                </td>
                <td>
                  {t(
                    "Add, search and test connections: databases, files, cloud storage, business apps and warehouses",
                  )}
                </td>
                <td>{t("You connect anything")}</td>
              </tr>
              <tr>
                <td className={"nowrap"}>
                  <a href={"/flow"}>{t("Flow")}</a>
                </td>
                <td>
                  {t("Visual map of sources, pipelines and destinations")}
                </td>
                <td>{t("You want the big picture")}</td>
              </tr>
              <tr>
                <td className={"nowrap"}>
                  <a href={"/pipelines"}>{t("Pipelines")}</a>
                </td>
                <td>
                  {t(
                    "Design loads: source, column mapping, steps, destination, write mode and incremental loading",
                  )}
                </td>
                <td>{t("You build or change a load")}</td>
              </tr>
              <tr>
                <td className={"nowrap"}>
                  <a href={"/runs"}>{t("Runs")}</a>
                </td>
                <td>
                  {t(
                    "Every run with rows read, written and rejected, logs and one-click fixes",
                  )}
                </td>
                <td>{t("You check or debug a run")}</td>
              </tr>
              <tr>
                <td className={"nowrap"}>
                  <a href={"/backfills"}>{t("Backfills")}</a>
                </td>
                <td>{t("Reload a past date range in slices")}</td>
                <td>{t("History needs reloading")}</td>
              </tr>
              <tr>
                <td className={"nowrap"}>
                  <a href={"/rolling-aggregates"}>{t("Rolling aggregates")}</a>
                </td>
                <td>
                  {t(
                    "Keep running totals such as 7-day, 30-day and month-to-date up to date",
                  )}
                </td>
                <td>{t("You need moving sums or averages")}</td>
              </tr>
              <tr>
                <td className={"nowrap"}>
                  <a href={"/schedules"}>{t("Schedules")}</a>
                </td>
                <td>{t("When each pipeline runs, with time zone")}</td>
                <td>{t("One pipeline runs on its own timer")}</td>
              </tr>
              <tr>
                <td className={"nowrap"}>
                  <a href={"/scenarios"}>{t("Scenarios")}</a>
                </td>
                <td>
                  {t(
                    "Run several pipelines in dependency order: dimensions, then facts, then aggregates",
                  )}
                </td>
                <td>{t("A whole warehouse loads together")}</td>
              </tr>
              <tr>
                <td className={"nowrap"}>
                  <a href={"/monitoring"}>{t("Monitoring")}</a>
                </td>
                <td>{t("Agents, queue, durations and trends")}</td>
                <td>{t("You watch the platform")}</td>
              </tr>
              <tr>
                <td className={"nowrap"}>
                  <a href={"/cost"}>{t("Cost & capacity")}</a>
                </td>
                <td>
                  {t("Run time, rows and AI tokens per pipeline and project")}
                </td>
                <td>{t("You plan capacity or charge teams")}</td>
              </tr>
              <tr>
                <td className={"nowrap"}>
                  <a href={"/freshness"}>{t("Freshness")}</a>
                </td>
                <td>{t("How old each table is against its target")}</td>
                <td>{t("You promise data by a time")}</td>
              </tr>
            </tbody>
          </PagedTable>
        </div>
        <h2 className={"guide-h"}>{t("Explore & design")}</h2>{" "}
        <p className={"muted"}>
          {t(
            "Use these to understand data before you load it and to design the warehouse.",
          )}
        </p>{" "}
        <div className={"table-wrap"}>
          <PagedTable className={"grid"}>
            <thead>
              <tr>
                <th>{t("Screen")}</th>
                <th>{t("What it does")}</th>
                <th>{t("Use it when")}</th>
              </tr>
            </thead>{" "}
            <tbody>
              <tr>
                <td className={"nowrap"}>
                  <a href={"/discovery"}>{t("Discovery")}</a>
                </td>
                <td>
                  {t(
                    "Browse and search every table and file across connections",
                  )}
                </td>
                <td>{t("You look for where data lives")}</td>
              </tr>
              <tr>
                <td className={"nowrap"}>
                  <a href={"/notebooks"}>{t("Notebooks")}</a>
                </td>
                <td>
                  {t(
                    "SQL and Python cells against your connections, with charts",
                  )}
                </td>
                <td>{t("You explore or prototype")}</td>
              </tr>
              <tr>
                <td className={"nowrap"}>
                  <a href={"/library"}>{t("Code library")}</a>
                </td>
                <td>
                  {t("Reusable SQL snippets, expressions and Python functions")}
                </td>
                <td>{t("You repeat the same logic")}</td>
              </tr>
              <tr>
                <td className={"nowrap"}>
                  <a href={"/run-forms"}>{t("Run forms")}</a>
                </td>
                <td>
                  {t(
                    "Run a pipeline by filling in a short form (region, dates…)",
                  )}
                </td>
                <td>
                  {t("Business users need to run a load with their own values")}
                </td>
              </tr>
              <tr>
                <td className={"nowrap"}>
                  <a href={"/step-groups"}>{t("Step groups")}</a>
                </td>
                <td>
                  {t(
                    "Reusable sets of pipeline steps; improve once, update every pipeline",
                  )}
                </td>
                <td>{t("Several pipelines clean data the same way")}</td>
              </tr>
              <tr>
                <td className={"nowrap"}>
                  <a href={"/profiling"}>{t("Profiling")}</a>
                </td>
                <td>
                  {t(
                    "Row counts, empty values, distinct values, ranges, likely keys and personal data",
                  )}
                </td>
                <td>{t("You meet a new table")}</td>
              </tr>
              <tr>
                <td className={"nowrap"}>
                  <a href={"/catalog"}>{t("Data Catalog")}</a>
                </td>
                <td>
                  {t(
                    "Descriptions, owners, tags and sensitive columns for every table",
                  )}
                </td>
                <td>{t("You document data or hide sensitive columns")}</td>
              </tr>
              <tr>
                <td className={"nowrap"}>
                  <a href={"/models"}>{t("Models")}</a>
                </td>
                <td>
                  {t(
                    "Fact and dimension roles and warehouse style; generates pipelines",
                  )}
                </td>
                <td>{t("You design a warehouse")}</td>
              </tr>
              <tr>
                <td className={"nowrap"}>
                  <a href={"/relationships"}>{t("Relationships")}</a>
                </td>
                <td>
                  {t(
                    "Links found between tables, with confidence; accept or reject them",
                  )}
                </td>
                <td>{t("A join is missing or wrong")}</td>
              </tr>
              <tr>
                <td className={"nowrap"}>
                  <a href={"/transformations"}>{t("Transformations")}</a>
                </td>
                <td>
                  {t(
                    "Step types: filter, derive, lookup, join, union, aggregate, pivot, remove duplicates, SQL, Python and AI",
                  )}
                </td>
                <td>{t("You shape data inside a pipeline")}</td>
              </tr>
              <tr>
                <td className={"nowrap"}>
                  <a href={"/aggregations"}>{t("Aggregations")}</a>
                </td>
                <td>{t("Summary tables built from facts")}</td>
                <td>{t("Reports need fast totals")}</td>
              </tr>
            </tbody>
          </PagedTable>
        </div>
        <h2 className={"guide-h"}>{t("Release & govern")}</h2>{" "}
        <p className={"muted"}>
          {t(
            "Use these to move work safely to production and keep data trustworthy.",
          )}
        </p>{" "}
        <div className={"table-wrap"}>
          <PagedTable className={"grid"}>
            <thead>
              <tr>
                <th>{t("Screen")}</th>
                <th>{t("What it does")}</th>
                <th>{t("Use it when")}</th>
              </tr>
            </thead>{" "}
            <tbody>
              <tr>
                <td className={"nowrap"}>
                  <a href={"/deployments"}>{t("Deployments")}</a>
                </td>
                <td>
                  {t("Promote a pipeline version, with optional approval")}
                </td>
                <td>{t("You release to production")}</td>
              </tr>
              <tr>
                <td className={"nowrap"}>
                  <a href={"/data-quality"}>{t("Data Quality")}</a>
                </td>
                <td>
                  {t(
                    "Rules such as not empty, unique, range and pattern, which reject, warn or fail",
                  )}
                </td>
                <td>{t("You must trust the numbers")}</td>
              </tr>
              <tr>
                <td className={"nowrap"}>
                  <a href={"/schema-drift"}>{t("Schema Drift")}</a>
                </td>
                <td>{t("Columns added, removed or retyped at the source")}</td>
                <td>{t("A source changed")}</td>
              </tr>
              <tr>
                <td className={"nowrap"}>
                  <a href={"/lineage"}>{t("Lineage")}</a>
                </td>
                <td>{t("Column-level path from source to report")}</td>
                <td>{t("You ask where a number comes from")}</td>
              </tr>
              <tr>
                <td className={"nowrap"}>
                  <a href={"/impact"}>{t("Impact analysis")}</a>
                </td>
                <td>
                  {t("What breaks downstream if a column or table changes")}
                </td>
                <td>{t("Before you change anything")}</td>
              </tr>
              <tr>
                <td className={"nowrap"}>
                  <a href={"/diagnostics"}>{t("Diagnostics")}</a>
                </td>
                <td>{t("Connection and agent health checks")}</td>
                <td>{t("Something will not connect")}</td>
              </tr>
              <tr>
                <td className={"nowrap"}>
                  <a href={"/notifications"}>{t("Notifications")}</a>
                </td>
                <td>{t("Email alerts on failure, success or staleness")}</td>
                <td>{t("You want to be told, not to look")}</td>
              </tr>
            </tbody>
          </PagedTable>
        </div>
        <h2 className={"guide-h"}>{t("Intelligence")}</h2>{" "}
        <p className={"muted"}>
          {t(
            "Use these to get value from loaded data. AI features stay off until an administrator connects a language model.",
          )}
        </p>{" "}
        <div className={"table-wrap"}>
          <PagedTable className={"grid"}>
            <thead>
              <tr>
                <th>{t("Screen")}</th>
                <th>{t("What it does")}</th>
                <th>{t("Use it when")}</th>
              </tr>
            </thead>{" "}
            <tbody>
              <tr>
                <td className={"nowrap"}>
                  <a href={"/dashboards"}>{t("Dashboards")}</a>
                </td>
                <td>
                  {t("Pages of charts and numbers, emailed on a schedule")}
                </td>
                <td>{t("You share results regularly")}</td>
              </tr>
              <tr>
                <td className={"nowrap"}>
                  <a href={"/charts"}>{t("Charts")}</a>
                </td>
                <td>{t("Single charts, with Arabic labels")}</td>
                <td>{t("You need one visual")}</td>
              </tr>
              <tr>
                <td className={"nowrap"}>
                  <a href={"/ask"}>{t("Ask your data")}</a>
                </td>
                <td>{t("Approved questions people ask in plain language")}</td>
                <td>{t("Business users want answers without SQL")}</td>
              </tr>
              <tr>
                <td className={"nowrap"}>
                  <a href={"/data-iq"}>{t("Data IQ")}</a>
                </td>
                <td>{t("Automatic insights: trends, outliers and changes")}</td>
                <td>{t("You look for what is interesting")}</td>
              </tr>
              <tr>
                <td className={"nowrap"}>
                  <a href={"/predictions"}>{t("Predictions")}</a>
                </td>
                <td>{t("Forecasts and scores on your tables")}</td>
                <td>{t("You need a forecast")}</td>
              </tr>
              <tr>
                <td className={"nowrap"}>
                  <a href={"/experiments"}>{t("Experiments")}</a>
                </td>
                <td>{t("Compare A/B groups with significance tests")}</td>
                <td>{t("You measure a change")}</td>
              </tr>
              <tr>
                <td className={"nowrap"}>
                  <a href={"/prompts"}>{t("Prompt Studio")}</a>
                </td>
                <td>{t("Write and test prompts used by AI steps")}</td>
                <td>{t("You use AI in pipelines")}</td>
              </tr>
              <tr>
                <td className={"nowrap"}>
                  <a href={"/knowledge"}>{t("Knowledge banks")}</a>
                </td>
                <td>{t("Documents the AI can search when answering")}</td>
                <td>{t("AI answers need your company's context")}</td>
              </tr>
            </tbody>
          </PagedTable>
        </div>
        <h2 className={"guide-h"}>{t("Admin")}</h2>{" "}
        <p className={"muted"}>
          {t(
            "Only administrators see this group. Set it up once, then revisit rarely.",
          )}
        </p>{" "}
        <div className={"table-wrap"}>
          <PagedTable className={"grid"}>
            <thead>
              <tr>
                <th>{t("Screen")}</th>
                <th>{t("What it does")}</th>
                <th>{t("Use it when")}</th>
              </tr>
            </thead>{" "}
            <tbody>
              <tr>
                <td className={"nowrap"}>
                  <a href={"/admin/organization"}>{t("Organisation")}</a>
                </td>
                <td>
                  {t("Name, time zone, public address, language and theme")}
                </td>
                <td>{t("First setup")}</td>
              </tr>
              <tr>
                <td className={"nowrap"}>
                  <a href={"/admin/compliance"}>{t("Compliance")}</a>
                </td>
                <td>
                  {t("Retention, personal-data redaction and audit retention")}
                </td>
                <td>{t("Auditors ask")}</td>
              </tr>
              <tr>
                <td className={"nowrap"}>
                  <a href={"/admin/users"}>{t("Users & Roles")}</a>
                </td>
                <td>
                  {t(
                    "Users, roles, single sign-on, group-to-role mapping and provisioning",
                  )}
                </td>
                <td>{t("People join or leave")}</td>
              </tr>
              <tr>
                <td className={"nowrap"}>
                  <a href={"/admin/connections"}>{t("Connections")}</a>
                </td>
                <td>{t("Every connection across projects, with owners")}</td>
                <td>{t("You review access to sources")}</td>
              </tr>
              <tr>
                <td className={"nowrap"}>
                  <a href={"/admin/llm"}>{t("LLM Settings")}</a>
                </td>
                <td>
                  {t("Connect a language model and set a monthly budget")}
                </td>
                <td>{t("You turn on AI features")}</td>
              </tr>
              <tr>
                <td className={"nowrap"}>
                  <a href={"/admin/ai-usage"}>{t("AI usage")}</a>
                </td>
                <td>{t("Tokens and cost per model and feature")}</td>
                <td>{t("You watch AI spending")}</td>
              </tr>
              <tr>
                <td className={"nowrap"}>
                  <a href={"/admin/plugins"}>{t("Plugins")}</a>
                </td>
                <td>{t("Extra connectors and steps")}</td>
                <td>{t("You extend the product")}</td>
              </tr>
              <tr>
                <td className={"nowrap"}>
                  <a href={"/admin/runtime"}>{t("Runtime Settings")}</a>
                </td>
                <td>{t("Agents, retries, time limits and Python steps")}</td>
                <td>{t("You tune how runs execute")}</td>
              </tr>
              <tr>
                <td className={"nowrap"}>
                  <a href={"/admin/change-streams"}>
                    {t("Change capture slots")}
                  </a>
                </td>
                <td>
                  {t(
                    "PostgreSQL, MySQL and MariaDB change streams and their lag",
                  )}
                </td>
                <td>{t("You use real-time change capture")}</td>
              </tr>
              <tr>
                <td className={"nowrap"}>
                  <a href={"/admin/lineage"}>{t("Lineage export")}</a>
                </td>
                <td>{t("Send lineage to OpenLineage tools")}</td>
                <td>{t("Another catalog needs your lineage")}</td>
              </tr>
              <tr>
                <td className={"nowrap"}>
                  <a href={"/admin/email"}>{t("Email Settings")}</a>
                </td>
                <td>{t("Mail server and the daily summary email")}</td>
                <td>{t("Alerts must reach people")}</td>
              </tr>
              <tr>
                <td className={"nowrap"}>
                  <a href={"/admin/audit"}>{t("Audit")}</a>
                </td>
                <td>{t("Who did what and when; cannot be edited")}</td>
                <td>{t("You investigate or prove compliance")}</td>
              </tr>
              <tr>
                <td className={"nowrap"}>
                  <a href={"/admin/backup"}>{t("Backup")}</a>
                </td>
                <td>{t("Download or restore metadata, audit and keys")}</td>
                <td>{t("Before upgrades, and regularly")}</td>
              </tr>
            </tbody>
          </PagedTable>
        </div>
      </section>{" "}
      <section className={"panel"}>
        <div className={"panel-head"}>
          <h2>{t("Practice exercises")}</h2>
        </div>{" "}
        <p className={"muted"}>
          {t("Use a test file or database, never production.")}
        </p>{" "}
        <ol className={"guide-ex"}>
          <li>
            {t(
              'Add a file in Data Sources and a destination, then use Quick load with "Copy tables as they are" and read the run log.',
            )}
          </li>
          <li>
            {t(
              "Build one pipeline by hand; change a column type and set the write mode to Upsert.",
            )}
          </li>
          <li>
            {t(
              "Add a derive, a lookup and a filter step, and check the preview.",
            )}
          </li>
          <li>
            {t(
              "Add a not-empty quality rule that rejects rows, then load a file with a blank value.",
            )}
          </li>
          <li>
            {t(
              "Schedule the pipeline nightly, break the source on purpose and fix it from Needs attention.",
            )}
          </li>
          <li>
            {t(
              "Profile four related tables, accept their links, then build a star schema with Quick load.",
            )}
          </li>
          <li>
            {t(
              "Make a dashboard from the fact table and approve one question in Ask your data.",
            )}
          </li>
          <li>
            {t(
              "Create a project, add a teammate as Viewer and deploy a pipeline.",
            )}
          </li>
        </ol>
      </section>
    </div>
  );
}
