import { PagedTable } from "../PagedTable";
import { FormEvent, useState } from "react";
import { useMutation } from "@tanstack/react-query";
import { t } from "../i18n";
import {
  ErrorNotice,
  Heading,
  Loading,
  Stats,
  ops,
  trHeaders,
  useAction,
  useScreen,
} from "./OperationUI";

type Stream = {
  name: string;
  connectionId: string;
  connection: string;
  pipelineId: string | null;
  pipeline: string | null;
  orphan: boolean;
  active: boolean;
  lagging: boolean;
  status: string;
  size: string;
};
export function ChangeStreamsScreen() {
  const q = useScreen<{
    checked: boolean;
    at: string;
    errors: string[] | null;
    items: Stream[] | null;
  }>("admin/change-streams");
  const [confirm, setConfirm] = useState<string | null>(null);
  const action = useAction(() => setConfirm(null));
  const d = q.data;
  return (
    <>
      <Heading
        title="Change capture slots"
        subtitle="Replication slots that PostgreSQL change capture keeps on your sources. A slot holds back the source's WAL until its pipeline runs again, so a slot nobody reads keeps growing on the source's disk."
      >
        <button
          className="btn"
          disabled={action.isPending || !d}
          onClick={() => action.mutate({ path: "admin/change-streams/check" })}
        >
          {t("Check now")}
        </button>
      </Heading>
      <ErrorNotice error={q.error ?? action.error} />
      {q.isLoading && <Loading />}
      {d && (
        <section className="panel">
          {!d.checked ? (
            <p className="muted">
              {t(
                "Not checked yet. The scheduler checks every 15 minutes, or press Check now.",
              )}
            </p>
          ) : (
            <>
              <p className="small muted">
                {t("Checked")} {d.at}.
              </p>
              {d.errors?.map((e, i) => (
                <p className="bad-text small" key={i}>
                  {t("Could not read")}: {e}
                </p>
              ))}
              {!d.items?.length ? (
                <div className="empty-state">
                  <h3>{t("Nothing to watch yet")}</h3>
                  <p>
                    {t(
                      "PostgreSQL change capture keeps a replication slot on the source. No slots were found.",
                    )}
                  </p>
                  <a className="btn" href="/pipelines">
                    {t("Open Pipelines")}
                  </a>
                </div>
              ) : (
                <PagedTable className="data">
                  <thead>
                    <tr>
                      {trHeaders([
                        "Slot",
                        "Source",
                        "Pipeline",
                        "Status",
                        "WAL held on the source",
                        "",
                      ])}
                    </tr>
                  </thead>
                  <tbody>
                    {d.items.map((s) => {
                      const key = s.connectionId + ":" + s.name;
                      return (
                        <tr key={key}>
                          <td>
                            <code>{s.name}</code>
                            {s.active && (
                              <div className="small muted">
                                {t("being read now")}
                              </div>
                            )}
                          </td>
                          <td>{s.connection}</td>
                          <td>
                            {s.pipelineId ? (
                              <a href={"/pipelines/" + s.pipelineId}>
                                {s.pipeline}
                              </a>
                            ) : (
                              t("deleted")
                            )}
                          </td>
                          <td>
                            <span
                              className={
                                "pill " +
                                (s.orphan ? "bad" : s.lagging ? "warn" : "ok")
                              }
                            >
                              {t(s.lagging && !s.orphan ? "Behind" : s.status)}
                            </span>
                          </td>
                          <td>{s.size}</td>
                          <td>
                            {s.orphan &&
                              (confirm === key ? (
                                <>
                                  <button
                                    className="btn small danger"
                                    disabled={action.isPending}
                                    onClick={() =>
                                      action.mutate({
                                        path: "admin/change-streams/drop",
                                        body: {
                                          connectionId: s.connectionId,
                                          name: s.name,
                                        },
                                      })
                                    }
                                  >
                                    {t("Confirm drop")}
                                  </button>
                                  <button
                                    className="btn small ghost"
                                    onClick={() => setConfirm(null)}
                                  >
                                    {t("Keep")}
                                  </button>
                                </>
                              ) : (
                                <button
                                  className="btn small"
                                  onClick={() => setConfirm(key)}
                                >
                                  {t("Drop slot")}
                                </button>
                              ))}
                          </td>
                        </tr>
                      );
                    })}
                  </tbody>
                </PagedTable>
              )}
            </>
          )}
          <p className="muted small">
            {t(
              "A slot still read by a pipeline cannot be dropped here: switch the pipeline's load mode or delete it first. On the source, max_slot_wal_keep_size (PostgreSQL 13+) caps how much WAL any slot may hold.",
            )}
          </p>
        </section>
      )}
    </>
  );
}
type Backup = {
  provider: string;
  directory: string;
  items: { name: string; length: number; written: string }[];
};
export function BackupScreen() {
  const q = useScreen<Backup>("admin/backup");
  return (
    <>
      <Heading
        title="Backup"
        subtitle="Download the platform's state. Use it before upgrades and on a schedule of your own."
      />
      <ErrorNotice error={q.error} />
      {q.isLoading && <Loading />}
      {q.data && (
        <section className="panel">
          <h2>{t("What is included")}</h2>
          <ul className="tight">
            <li>
              <b>metadata</b>:{" "}
              {t(
                "connections (secrets encrypted), users, settings, pipelines, versions, schedules, deployments, runs, catalog, quality and drift history, audit trail",
              )}
            </li>
            <li>
              <b>keys</b>:{" "}
              {t("the Data Protection keys that decrypt connection secrets.")}{" "}
              <span className="warn-text">
                {t(
                  "Without them, restored secrets cannot be read. With them, anyone holding the file can decrypt the secrets, so store it like a password vault export.",
                )}
              </span>
            </li>
            <li>
              <b>packages</b>, <b>runs</b> ({t("logs")}), <b>profiles</b> (
              {t("value hashes")}), <b>dataiq</b> ({t("experiments and models")}
              )
            </li>
            <li>
              <b>uploads</b>:{" "}
              {t("uploaded Excel and CSV files, only when requested")}
            </li>
          </ul>
          {q.data.provider === "SQL Server" && (
            <p className="small">
              {t(
                "SQL Server metadata store: the metadata tables, the audit trail and the encryption keys are exported from the database into the backup, so it restores into either store. Keep normal database backups as well.",
              )}
            </p>
          )}
          <div className="actions">
            <a
              className="btn primary"
              href="/admin/backup/download"
              target="_blank"
              rel="noreferrer"
            >
              {t("Download backup")}
            </a>
            <a
              className="btn"
              href="/admin/backup/download?uploads=true"
              target="_blank"
              rel="noreferrer"
            >
              {t("Download with uploaded files")}
            </a>
          </div>
          <h2>{t("Automatic backups before upgrades")}</h2>
          {q.data.items.length ? (
            <>
              <PagedTable className="data compact">
                <thead>
                  <tr>{trHeaders(["File", "Size", "Written"])}</tr>
                </thead>
                <tbody>
                  {q.data.items.map((f) => (
                    <tr key={f.name}>
                      <td>
                        <code>{f.name}</code>
                      </td>
                      <td>{(f.length / 1048576).toFixed(1)} MB</td>
                      <td>{f.written} UTC</td>
                    </tr>
                  ))}
                </tbody>
              </PagedTable>
              <p className="muted small">
                {q.data.directory}. {t("The latest five are kept.")}
              </p>
            </>
          ) : (
            <p>
              {t(
                "None yet. Each new version writes one on its first start, before it changes anything.",
              )}
            </p>
          )}
          <p className="small">
            <code>
              DataEngineering.Web.exe --backup D:\Backups\dataforge.zip
            </code>
            . {t("Step-by-step upgrade and rollback: docs/UPGRADE.md.")}
          </p>
          <h2>{t("Restore")}</h2>
          <ol>
            {[
              "Stop the web server (and Runtime agents, so no run is mid-flight).",
              "Move the current App_Data folder aside.",
              "Unzip the backup into a new App_Data folder at the same path.",
              "Start the web server. Agents reconnect with their existing tokens.",
            ].map((x) => (
              <li key={x}>{t(x)}</li>
            ))}
          </ol>
          <p className="small muted">
            {t("Every download is recorded in the audit trail.")}
          </p>
        </section>
      )}
    </>
  );
}
type PersonalColumn = {
  connection: string;
  object: string;
  column: string;
  category: string;
  classification: string;
  flowsTo: string;
};
type Person = {
  kind: string;
  tablesSearched: number;
  notSearched: string[];
  found: {
    connection: string;
    object: string;
    columns: string[];
    matches: number;
    rowsScanned: number;
    truncated: boolean;
  }[];
};
export function ComplianceScreen() {
  const q = useScreen<{
    items: PersonalColumn[];
    maxTables: number;
    rowsPerTable: number;
  }>("admin/compliance");
  const [term, setTerm] = useState("");
  const search = useMutation({
    mutationFn: (value: string) =>
      ops<Person>("admin/compliance/search", "POST", { value }),
    onSuccess: () => setTerm(""),
    gcTime: 0,
  });
  function find(e: FormEvent) {
    e.preventDefault();
    if (term.trim().length >= 4) search.mutate(term);
  }
  const categories = new Map<string, number>();
  for (const row of q.data?.items ?? [])
    categories.set(row.category, 1 + (categories.get(row.category) ?? 0));
  return (
    <>
      <Heading
        title="Compliance"
        subtitle="Where personal data is held and where it is copied to (UAE PDPL record of processing), and a search to answer a person's request about their data."
      />
      <ErrorNotice error={q.error ?? search.error} />
      {q.isLoading && <Loading />}
      {q.data && (
        <>
          <section className="panel">
            <h2>{t("Find a person's data")}</h2>
            <p className="small muted">
              {t(
                "Enter a person's e-mail, UAE mobile number, Emirates ID or name.",
              )}{" "}
              {t("Search limits")}: {q.data.maxTables} {t("tables")},{" "}
              {q.data.rowsPerTable.toLocaleString()} {t("rows per table")}.{" "}
              {t("The search is audited; the value you enter is not stored.")}
            </p>
            <form className="inline-form" onSubmit={find}>
              <input
                aria-label={t("Person to search for")}
                autoComplete="off"
                className="grow"
                value={term}
                onChange={(e) => setTerm(e.target.value)}
              />
              <button
                className="btn primary"
                disabled={search.isPending || term.trim().length < 4}
              >
                {t(search.isPending ? "Searching…" : "Search")}
              </button>
            </form>
            {search.data && (
              <>
                <p>
                  {t("Searched as")} <b>{search.data.kind}</b> ·{" "}
                  {search.data.tablesSearched} {t("tables searched")},{" "}
                  {search.data.found.length} {t("tables matched")}
                </p>
                {!!search.data.found.length && (
                  <>
                    <PagedTable className="data compact">
                      <thead>
                        <tr>
                          {trHeaders([
                            "Where",
                            "Columns",
                            "Matching rows",
                            "Rows searched",
                          ])}
                        </tr>
                      </thead>
                      <tbody>
                        {search.data.found.map((m, i) => (
                          <tr key={i}>
                            <td>
                              {m.connection} / {m.object}
                            </td>
                            <td>{m.columns.join(", ")}</td>
                            <td>{m.matches.toLocaleString()}</td>
                            <td>
                              {m.rowsScanned.toLocaleString()}{" "}
                              {m.truncated && t("(first rows only)")}
                            </td>
                          </tr>
                        ))}
                      </tbody>
                    </PagedTable>
                    <p className="small muted">
                      {t(
                        "Copies of these columns in destinations are listed in the map below.",
                      )}
                    </p>
                  </>
                )}
                {!!search.data.notSearched.length && (
                  <details>
                    <summary>
                      {search.data.notSearched.length}{" "}
                      {t("tables not searched")}
                    </summary>
                    <ul>
                      {search.data.notSearched.map((s, i) => (
                        <li key={i}>{s}</li>
                      ))}
                    </ul>
                  </details>
                )}
              </>
            )}
          </section>
          <section className="panel">
            <div className="panel-head">
              <h2>{t("Personal-data map")}</h2>
              {!!q.data.items.length && (
                <a
                  className="btn small"
                  href="/api/warehouse/v1/operations/admin/compliance/export"
                  download
                >
                  {t("Download CSV")}
                </a>
              )}
            </div>
            <p className="small muted">
              {t(
                "Columns flagged sensitive in the catalog, by profiling or by their name. Correct a flag in the catalog when a column is wrongly included or missed.",
              )}
            </p>
            {!q.data.items.length ? (
              <p>
                {t(
                  "No personal-data columns found yet. Profile sources or build pipelines, and flag columns in the catalog.",
                )}
              </p>
            ) : (
              <>
                <Stats
                  items={[...categories.entries()]
                    .sort((a, b) => b[1] - a[1])
                    .slice(0, 5)}
                />
                <PagedTable className="data compact">
                  <thead>
                    <tr>
                      {trHeaders([
                        "Connection",
                        "Object",
                        "Column",
                        "Category",
                        "Classification",
                        "Copied to",
                      ])}
                    </tr>
                  </thead>
                  <tbody>
                    {q.data.items.map((r, i) => (
                      <tr key={i}>
                        <td>{r.connection}</td>
                        <td>{r.object}</td>
                        <td>
                          <b>{r.column}</b>
                        </td>
                        <td>{r.category}</td>
                        <td>{r.classification}</td>
                        <td>{r.flowsTo || "—"}</td>
                      </tr>
                    ))}
                  </tbody>
                </PagedTable>
              </>
            )}
          </section>
        </>
      )}
    </>
  );
}
