import { PagedTable } from "../PagedTable";
import { Fragment, useState } from "react";
import { useMutation, useQueryClient } from "@tanstack/react-query";
import { api } from "../api";
import { t } from "../i18n";
import {
  ErrorNotice,
  Heading,
  Loading,
  Status,
  trHeaders,
  useAction,
  useScreen,
} from "./OperationUI";
import { PageControls } from "./QualityCost";

type History = {
  id: string;
  pipelineId: string;
  pipelineName: string;
  version: number;
  previousVersion: number | null;
  sha256: string;
  kind: string;
  environment: string;
  by: string;
  at: string;
  note: string;
};
type Row = {
  id: string;
  name: string;
  isDisabled: boolean;
  agentPool: string;
  rollbackTo: number | null;
  state: string;
  latest: number | null;
  deployed: number | null;
  latestSha: string | null;
  deployedSha: string | null;
  pending: {
    version: number;
    requestedBy: string;
    requestedAt: string;
    note: string;
  } | null;
  lastChange: History | null;
};
type Connection = { id: string; name: string; connectorKey: string };
type Page = {
  environment: string;
  approval: boolean;
  userName: string;
  canDeploy: boolean;
  canEdit: boolean;
  connections: Connection[];
  rows: Row[];
  history: History[];
};
type ImportItem = {
  file: string;
  pipeline: string;
  change: string;
  problems: string[];
};
type Release = {
  pipelineName: string;
  version: number;
  sha256: string;
  sourceEnvironment: string;
  exportedBy: string;
  exportedAt: string;
  updatesExisting: boolean;
  connections: {
    sourceId: string;
    name: string;
    connectorKey: string;
    usage: string;
    suggestedLocalId: string | null;
  }[];
};
async function upload<R>(
  route: string,
  file: File,
  extra: Record<string, string> = {},
): Promise<R> {
  const body = new FormData();
  body.append("file", file);
  for (const [k, v] of Object.entries(extra)) body.append(k, v);
  const token = await api<{ headerName: string; requestToken: string }>(
    "/session",
  );
  const response = await fetch(
    "/api/warehouse/v1/operations/deployments/" + route,
    {
      method: "POST",
      body,
      headers: {
        Accept: "application/json",
        [token.headerName]: token.requestToken,
      },
      credentials: "same-origin",
    },
  );
  if (
    response.redirected ||
    response.headers.get("content-type")?.includes("text/html")
  )
    throw Error(t("Sign in to Daxora ETL to continue."));
  if (!response.ok)
    throw Error(
      (await response.text()).slice(0, 400) || String(response.status),
    );
  return response.json();
}
function ReleaseImport({
  page,
  close,
  saved,
}: {
  page: Page;
  close: () => void;
  saved: (s: string) => void;
}) {
  const [file, setFile] = useState<File | null>(null),
    [mapping, map] = useState<Record<string, string>>({}),
    [deploy, enable] = useState(true);
  const preview = useMutation({
    mutationFn: async (f: File) => {
      if (f.size > 20 * 1024 * 1024)
        throw Error(t("A release file is at most 20 MB."));
      return upload<Release>("release/preview", f);
    },
    onSuccess: (r) =>
      map(
        Object.fromEntries(
          r.connections
            .filter((c) => c.suggestedLocalId)
            .map((c) => [c.sourceId, c.suggestedLocalId!]),
        ),
      ),
    gcTime: 0,
  });
  const apply = useMutation({
    mutationFn: () =>
      upload<{
        name: string;
        version: number;
        deployed: boolean;
        awaitingApproval: boolean;
      }>("release/import", file!, {
        ...Object.fromEntries(
          Object.entries(mapping).map(([k, v]) => ["map:" + k, v]),
        ),
        deploy: String(deploy),
      }),
    onSuccess: (r) =>
      saved(
        t("Imported") +
          " " +
          r.name +
          " v" +
          r.version +
          (r.deployed
            ? " · " + t("deployed")
            : r.awaitingApproval
              ? " · " + t("Awaiting approval")
              : ""),
      ),
    gcTime: 0,
  });
  const r = preview.data;
  return (
    <section className="panel">
      <div className="panel-head">
        <h2>
          {t("Import a release into")} {page.environment}
        </h2>
        <button
          className="btn ghost"
          disabled={apply.isPending}
          onClick={close}
        >
          {t("Cancel")}
        </button>
      </div>
      <ErrorNotice error={preview.error ?? apply.error} />
      <label>
        {t("Choose release file")}
        <input
          type="file"
          accept=".derelease,.zip"
          disabled={preview.isPending || apply.isPending}
          onChange={(e) => {
            const f = e.target.files?.[0];
            if (f) {
              setFile(f);
              preview.mutate(f);
            }
          }}
        />
      </label>
      {preview.isPending && <Loading />}
      {r && (
        <>
          <dl className="status-list">
            <dt>{t("Pipeline")}</dt>
            <dd>
              {r.pipelineName} · v{r.version} ·{" "}
              {t(r.updatesExisting ? "Update existing" : "New pipeline")}
            </dd>
            <dt>{t("Exported by")}</dt>
            <dd>
              {r.exportedBy} · {r.sourceEnvironment} ·{" "}
              {new Date(r.exportedAt).toLocaleString()}
            </dd>
            <dt>SHA-256</dt>
            <dd className="mono">{r.sha256}</dd>
          </dl>
          <h3>{t("Map connections")}</h3>
          <PagedTable className="data">
            <thead>
              <tr>
                {trHeaders([
                  "In the release",
                  "Used for",
                  "Use this connection here",
                ])}
              </tr>
            </thead>
            <tbody>
              {[
                ...new Map(r.connections.map((c) => [c.sourceId, c])).values(),
              ].map((c) => (
                <tr key={c.sourceId}>
                  <td>
                    {c.name} <small>{c.connectorKey}</small>
                  </td>
                  <td>
                    {r.connections
                      .filter((x) => x.sourceId === c.sourceId)
                      .map((x) => x.usage)
                      .join(", ")}
                  </td>
                  <td>
                    <select
                      aria-label={t("Map to") + " " + c.name}
                      value={mapping[c.sourceId] ?? ""}
                      onChange={(e) =>
                        map({ ...mapping, [c.sourceId]: e.target.value })
                      }
                    >
                      <option value="">{t("Choose…")}</option>
                      {page.connections
                        .filter((l) => l.connectorKey === c.connectorKey)
                        .map((l) => (
                          <option key={l.id} value={l.id}>
                            {l.name}
                          </option>
                        ))}
                    </select>
                    {!page.connections.some(
                      (l) => l.connectorKey === c.connectorKey,
                    ) && (
                      <p>
                        {t(
                          "Create a matching connection in Data Sources first.",
                        )}
                      </p>
                    )}
                  </td>
                </tr>
              ))}
            </tbody>
          </PagedTable>
          <label className="check">
            <input
              type="checkbox"
              checked={deploy}
              onChange={(e) => enable(e.target.checked)}
            />
            {t("Deploy after importing")} ({page.environment})
          </label>
          <button
            className="btn primary"
            disabled={
              !file ||
              apply.isPending ||
              preview.isPending ||
              r.connections.some((c) => !mapping[c.sourceId])
            }
            onClick={() => apply.mutate()}
          >
            {t(deploy ? "Import and deploy" : "Import")}
          </button>
        </>
      )}
    </section>
  );
}
function DesignImport({
  close,
  saved,
}: {
  close: () => void;
  saved: () => void;
}) {
  const [file, setFile] = useState<File | null>(null);
  const preview = useMutation({
    mutationFn: async (f: File) => {
      if (f.size > 50 * 1024 * 1024)
        throw Error(t("The designs zip is at most 50 MB."));
      return upload<ImportItem[]>("designs/preview", f);
    },
    gcTime: 0,
  });
  const apply = useMutation({
    mutationFn: () => upload<ImportItem[]>("designs/import", file!),
    onSuccess: saved,
    gcTime: 0,
  });
  const rows = apply.data ?? preview.data;
  return (
    <section className="panel">
      <div className="panel-head">
        <h2>{t("Import designs from Git")}</h2>
        <button
          className="btn ghost"
          disabled={apply.isPending}
          onClick={close}
        >
          {t("Cancel")}
        </button>
      </div>
      <p className="muted">
        {t(
          "Pipelines and connections are matched by name. Changed and new pipelines are saved as new versions.",
        )}
      </p>
      <ErrorNotice error={preview.error ?? apply.error} />
      {!rows ? (
        <label>
          {t("Choose designs .zip")}
          <input
            type="file"
            accept=".zip"
            disabled={preview.isPending}
            onChange={(e) => {
              const f = e.target.files?.[0];
              if (f) {
                setFile(f);
                preview.mutate(f);
              }
            }}
          />
        </label>
      ) : (
        <>
          <PagedTable className="data">
            <thead>
              <tr>{trHeaders(["File", "Pipeline", "Result"])}</tr>
            </thead>
            <tbody>
              {rows.map((i, n) => (
                <tr key={n}>
                  <td>{i.file}</td>
                  <td>{i.pipeline}</td>
                  <td className={i.problems.length ? "bad-text" : ""}>
                    {i.change} {i.problems.join("; ")}
                  </td>
                </tr>
              ))}
            </tbody>
          </PagedTable>
          {!apply.data && (
            <button
              className="btn primary"
              disabled={
                apply.isPending ||
                !rows.some((x) => ["Changed", "New"].includes(x.change))
              }
              onClick={() => apply.mutate()}
            >
              {t("Save pipelines")} (
              {rows.filter((x) => ["Changed", "New"].includes(x.change)).length}
              )
            </button>
          )}
        </>
      )}
    </section>
  );
}
export function DeploymentsScreen() {
  const q = useScreen<Page>("deployments"),
    d = q.data;
  const [form, open] = useState<"designs" | "release" | null>(null),
    [message, report] = useState(""),
    [search, find] = useState(""),
    [filter, show] = useState(""),
    [options, setOptions] = useState(""),
    [pick, version] = useState(1),
    [note, setNote] = useState(""),
    [confirm, ask] = useState(""),
    [page, move] = useState(1),
    [size, resize] = useState(25),
    [hp, hm] = useState(1),
    [hs, hsize] = useState(25);
  const client = useQueryClient();
  const act = useAction(() => {
    ask("");
    setOptions("");
    report(t("Deployment history updated."));
  });
  const rows = (d?.rows ?? []).filter(
    (r) =>
      r.name.toLocaleLowerCase().includes(search.trim().toLocaleLowerCase()) &&
      (!filter ||
        (filter === "none"
          ? !r.deployed
          : filter === "ok"
            ? r.state === "Up to date"
            : r.state === "Newer version available")),
  );
  const pages = Math.max(1, Math.ceil(rows.length / size)),
    current = Math.min(pages, page),
    history = d?.history ?? [],
    hPages = Math.max(1, Math.ceil(history.length / hs)),
    hCur = Math.min(hp, hPages);
  const path = (id: string) => "deployments/" + id;
  return (
    <>
      <Heading
        title="Deployments"
        subtitle="Promote a tested version, roll back or import a verified release into this environment."
      >
        {d && (
          <>
            <a
              className="btn ghost"
              download
              href="/api/warehouse/v1/operations/deployments/designs/export"
            >
              {t("Export designs (Git)")}
            </a>
            {d.canEdit && !form && (
              <button className="btn ghost" onClick={() => open("designs")}>
                {t("Import designs")}
              </button>
            )}
            {d.canDeploy && !form && (
              <button className="btn" onClick={() => open("release")}>
                {t("Import release")}
              </button>
            )}
          </>
        )}
      </Heading>
      <ErrorNotice error={q.error ?? act.error} />
      {message && <p role="status">{message}</p>}
      {q.isLoading && <Loading />}
      {form === "designs" && (
        <DesignImport
          close={() => open(null)}
          saved={() => {
            report(
              t("Designs imported. Review and deploy the new versions below."),
            );
            void client.invalidateQueries({ queryKey: ["operations"] });
          }}
        />
      )}
      {form === "release" && d && (
        <ReleaseImport
          page={d}
          close={() => open(null)}
          saved={(s) => {
            open(null);
            report(s);
            void client.invalidateQueries({ queryKey: ["operations"] });
          }}
        />
      )}
      {d && (
        <>
          <section className="panel">
            {!d.rows.length ? (
              <p>{t("No pipelines yet.")}</p>
            ) : (
              <>
                <div className="toolbar">
                  <input
                    type="search"
                    value={search}
                    placeholder={t("Search pipelines")}
                    aria-label={t("Search pipelines")}
                    onChange={(e) => {
                      find(e.target.value);
                      move(1);
                    }}
                  />
                  <select
                    aria-label={t("State")}
                    value={filter}
                    onChange={(e) => {
                      show(e.target.value);
                      move(1);
                    }}
                  >
                    {Object.entries({
                      "": "All",
                      behind: "Newer version not deployed",
                      none: "Never deployed",
                      ok: "Up to date",
                    }).map(([k, v]) => (
                      <option key={k} value={k}>
                        {t(v)}
                      </option>
                    ))}
                  </select>
                  <span>
                    {rows.length} / {d.rows.length}
                  </span>
                </div>
                <div className="table-wrap">
                  <PagedTable className="data">
                    <thead>
                      <tr>
                        {trHeaders([
                          "Pipeline",
                          "Latest version",
                          "Deployed",
                          "State",
                          "Last change",
                          "Actions",
                        ])}
                      </tr>
                    </thead>
                    <tbody>
                      {rows
                        .slice((current - 1) * size, current * size)
                        .map((r) => {
                          const mine = r.pending?.requestedBy === d.userName;
                          return (
                            <Fragment key={r.id}>
                              <tr>
                                <td>
                                  <a href={"/pipelines/" + r.id}>{r.name}</a>{" "}
                                  {r.isDisabled && <Status value="Disabled" />}
                                  <div className="small muted">
                                    {t("runtime")}:{" "}
                                    {r.agentPool || t("any agent")}
                                  </div>
                                </td>
                                <td>
                                  {r.latest ? "v" + r.latest : "—"}
                                  <div className="small mono">
                                    {r.latestSha?.slice(0, 12)}
                                  </div>
                                </td>
                                <td>
                                  {r.deployed ? "v" + r.deployed : "—"}
                                  <div className="small mono">
                                    {r.deployedSha?.slice(0, 12)}
                                  </div>
                                </td>
                                <td>
                                  <Status value={r.state} />
                                </td>
                                <td>
                                  {r.lastChange ? (
                                    <>
                                      {r.lastChange.kind} v
                                      {r.lastChange.version} · {r.lastChange.by}
                                      <div>
                                        {r.lastChange.at} · {r.lastChange.note}
                                      </div>
                                    </>
                                  ) : (
                                    t("Never")
                                  )}
                                </td>
                                <td>
                                  {r.pending && (
                                    <div className="pending-deploy small">
                                      v{r.pending.version} {t("requested by")}{" "}
                                      {r.pending.requestedBy} ·{" "}
                                      {new Date(
                                        r.pending.requestedAt,
                                      ).toLocaleString()}{" "}
                                      · {r.pending.note}
                                      {d.canDeploy && (
                                        <div className="actions">
                                          <button
                                            className="btn small primary"
                                            disabled={act.isPending || mine}
                                            onClick={() =>
                                              act.mutate({
                                                path: path(r.id) + "/approve",
                                              })
                                            }
                                          >
                                            {t("Approve & deploy")}
                                          </button>
                                          <button
                                            className="btn small ghost"
                                            disabled={act.isPending}
                                            onClick={() =>
                                              act.mutate({
                                                path: path(r.id) + "/reject",
                                              })
                                            }
                                          >
                                            {t(mine ? "Withdraw" : "Reject")}
                                          </button>
                                        </div>
                                      )}
                                    </div>
                                  )}
                                  {d.canDeploy && r.latest != null && (
                                    <>
                                      {r.latest !== r.deployed &&
                                        r.pending?.version !== r.latest && (
                                          <button
                                            className="btn small primary"
                                            disabled={act.isPending}
                                            onClick={() =>
                                              act.mutate({
                                                path: path(r.id) + "/request",
                                                body: {
                                                  version: r.latest,
                                                  note: "",
                                                },
                                              })
                                            }
                                          >
                                            {t(
                                              d.approval
                                                ? "Request deploy"
                                                : "Deploy",
                                            )}{" "}
                                            v{r.latest}
                                          </button>
                                        )}
                                      {r.rollbackTo != null && (
                                        <button
                                          className={
                                            "btn small " +
                                            (confirm === r.id ? "danger" : "")
                                          }
                                          disabled={act.isPending}
                                          onClick={() =>
                                            confirm === r.id
                                              ? act.mutate({
                                                  path:
                                                    path(r.id) + "/rollback",
                                                })
                                              : ask(r.id)
                                          }
                                        >
                                          {confirm === r.id
                                            ? t("Confirm rollback") +
                                              " v" +
                                              r.rollbackTo
                                            : t("Roll back")}
                                        </button>
                                      )}
                                      <button
                                        className="btn small ghost"
                                        onClick={() => {
                                          setOptions(
                                            options === r.id ? "" : r.id,
                                          );
                                          version(r.latest!);
                                          setNote("");
                                        }}
                                      >
                                        {t("Versions…")}
                                      </button>
                                    </>
                                  )}
                                  {r.latest !== null && (
                                    <a
                                      className="btn small ghost"
                                      href={
                                        "/api/warehouse/v1/operations/" +
                                        path(r.id) +
                                        "/export"
                                      }
                                      download
                                    >
                                      {t("Export")}
                                    </a>
                                  )}
                                </td>
                              </tr>
                              {options === r.id && r.latest && (
                                <tr className="sub-row">
                                  <td colSpan={6}>
                                    <div className="inline-form">
                                      <label>
                                        {t("Version")}
                                        <select
                                          value={pick}
                                          onChange={(e) =>
                                            version(+e.target.value)
                                          }
                                        >
                                          {Array.from(
                                            { length: r.latest },
                                            (_, i) => r.latest! - i,
                                          ).map((v) => (
                                            <option key={v} value={v}>
                                              v{v}{" "}
                                              {v === r.deployed
                                                ? t("(deployed)")
                                                : ""}
                                            </option>
                                          ))}
                                        </select>
                                      </label>
                                      <input
                                        aria-label={t("Note (optional)")}
                                        placeholder={t("Note (optional)")}
                                        value={note}
                                        onChange={(e) =>
                                          setNote(e.target.value)
                                        }
                                      />
                                      <button
                                        className="btn small primary"
                                        disabled={
                                          act.isPending || pick === r.deployed
                                        }
                                        onClick={() =>
                                          act.mutate({
                                            path: path(r.id) + "/request",
                                            body: { version: pick, note },
                                          })
                                        }
                                      >
                                        {t("Deploy")}
                                      </button>
                                    </div>
                                  </td>
                                </tr>
                              )}
                            </Fragment>
                          );
                        })}
                    </tbody>
                  </PagedTable>
                </div>
                <PageControls
                  page={current}
                  pages={pages}
                  size={size}
                  onPage={move}
                  onSize={resize}
                />
              </>
            )}
          </section>
          <section className="panel">
            <h2>{t("Deployment history")}</h2>
            {!history.length ? (
              <p>{t("Nothing deployed yet.")}</p>
            ) : (
              <>
                <PagedTable className="data">
                  <thead>
                    <tr>
                      {trHeaders(["When", "Pipeline", "Change", "By", "Note"])}
                    </tr>
                  </thead>
                  <tbody>
                    {history.slice((hCur - 1) * hs, hCur * hs).map((h) => (
                      <tr key={h.id}>
                        <td>{h.at}</td>
                        <td>
                          <a href={"/pipelines/" + h.pipelineId}>
                            {h.pipelineName}
                          </a>
                        </td>
                        <td>
                          {h.kind} v{h.version}{" "}
                          {h.previousVersion != null
                            ? "(" + t("was") + " v" + h.previousVersion + ")"
                            : ""}{" "}
                          · {h.environment}
                        </td>
                        <td>{h.by}</td>
                        <td>{h.note}</td>
                      </tr>
                    ))}
                  </tbody>
                </PagedTable>
                <PageControls
                  page={hCur}
                  pages={hPages}
                  size={hs}
                  onPage={hm}
                  onSize={hsize}
                />
              </>
            )}
          </section>
        </>
      )}
    </>
  );
}
