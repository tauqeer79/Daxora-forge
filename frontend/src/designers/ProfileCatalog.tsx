import { PagedTable } from "../PagedTable";
import { useState } from "react";
import { useQuery } from "@tanstack/react-query";
import { api } from "../api";
import { t } from "../i18n";
import {
  Title,
  QueryState,
  SourcePicker,
  useAction,
  type Picked,
  when,
  Jobs,
  active,
  type Job,
} from "./CatalogShared";

type ProfileRow = {
  id: string;
  connectionName: string;
  objectPath: string;
  rowsScanned: number;
  isComplete: boolean;
  columns: number;
  keys: string[];
  duplicateRows: number;
  duplicatePct: number;
  profiledBy: string;
  profiledAt: string;
};
type ProfileList = {
  canManage: boolean;
  sampleSizes: (number | null)[];
  profiles: ProfileRow[];
  jobs: Job[];
};
export function Profiles() {
  const q = useQuery({
    queryKey: ["profile-catalog"],
    queryFn: () => api<ProfileList>("/designer/catalog/profiles"),
    refetchInterval: (q) => (q.state.data?.jobs.some(active) ? 4000 : false),
  });
  const [source, src] = useState(""),
    [picked, choose] = useState<Picked[]>([]),
    [sample, limit] = useState("100000"),
    a = useAction();
  return (
    <>
      <Title
        name="Data profiling"
        text="Inspect data types, missing values, keys and duplicates before designing a model."
      />
      <QueryState loading={q.isLoading} error={q.error ?? a.error} />
      {a.message && <p role="status">{a.message}</p>}
      {q.data?.canManage && (
        <section className="panel">
          <h2>{t("Profile source objects")}</h2>
          <SourcePicker
            source={source}
            setSource={(s) => {
              src(s);
              choose([]);
            }}
            selected={picked}
            choose={choose}
          />
          <div className="toolbar">
            <label>
              {t("Rows to read")}
              <select value={sample} onChange={(e) => limit(e.target.value)}>
                {q.data.sampleSizes.map((n) => (
                  <option key={String(n)} value={n ?? ""}>
                    {n?.toLocaleString() ?? t("All rows (exact)")}
                  </option>
                ))}
              </select>
            </label>
            <button
              className="btn primary"
              disabled={a.busy || !picked.length}
              onClick={() =>
                a.run(async () => {
                  await api("/designer/catalog/profiles", "POST", {
                    connection: source,
                    paths: picked.map((v) => v.path),
                    maxRows: sample ? Number(sample) : null,
                  });
                  a.notify(t("Profiling queued. You can close this page."));
                  await q.refetch();
                })
              }
            >
              {t("Profile selected objects")} ({picked.length})
            </button>
          </div>
        </section>
      )}
      {q.data && (
        <>
          <Jobs jobs={q.data.jobs} refresh={q.refetch} />
          <section className="panel">
            <h2>{t("Saved profiles")}</h2>
            {!q.data.profiles.length ? (
              <p>{t("No profiles yet")}</p>
            ) : (
              <div className="designer-table">
                <PagedTable className="data">
                  <thead>
                    <tr>
                      {[
                        "Object",
                        "Connection",
                        "Rows",
                        "Columns",
                        "Keys",
                        "Duplicates",
                        "Profiled",
                      ].map((n) => (
                        <th key={n}>{t(n)}</th>
                      ))}
                    </tr>
                  </thead>
                  <tbody>
                    {q.data.profiles.map((v) => (
                      <tr key={v.id}>
                        <td>
                          <a href={"/profiling/" + v.id}>{v.objectPath}</a>
                        </td>
                        <td>{v.connectionName}</td>
                        <td>
                          {v.rowsScanned.toLocaleString()} ·{" "}
                          {t(v.isComplete ? "exact" : "sampled")}
                        </td>
                        <td>{v.columns}</td>
                        <td>{v.keys.join(", ")}</td>
                        <td
                          title={v.duplicateRows + " " + t("Duplicate rows")}
                          className={
                            v.duplicatePct > 0.01 ? "warn-text" : "good-text"
                          }
                        >
                          {(v.duplicatePct * 100).toFixed(1)}%
                        </td>
                        <td>
                          {when(v.profiledAt)} · {v.profiledBy}
                        </td>
                      </tr>
                    ))}
                  </tbody>
                </PagedTable>
              </div>
            )}
          </section>
        </>
      )}
    </>
  );
}
type Profile = {
  id: string;
  connectionName: string;
  connectionId: string;
  objectPath: string;
  rowsScanned: number;
  isComplete: boolean;
  seconds: number;
  profiledAt: string;
  profiledBy: string;
  duplicateRows: number;
  duplicatePct: number;
  observedCompositeKeys: string[][];
  findings: string[];
  goal: string;
  primaryColumns: string[] | null;
  catalogNote: string | null;
  columns: {
    name: string;
    sourceType: string;
    type: string;
    typeEvidence: string;
    nullPct: number;
    distinct: number;
    distinctCapped: boolean;
    unique: boolean;
    min: string | null;
    max: string | null;
    mean: number | null;
    outliers: number;
    unconvertible: number;
    topValues: { value: string; count: number }[];
    flags: string;
  }[];
};
export function ProfileDetail({ id }: { id: string }) {
  const q = useQuery({
      queryKey: ["profile", id],
      queryFn: () => api<Profile>("/designer/catalog/profiles/" + id),
    }),
    p = q.data;
  if (!p) return <QueryState loading={q.isLoading} error={q.error} />;
  const args = new URLSearchParams({ c: p.connectionId, o: p.objectPath });
  const goal = new URLSearchParams(args);
  goal.set("goal", p.goal);
  return (
    <>
      <Title
        name={p.objectPath}
        text={
          p.connectionName +
          " · " +
          when(p.profiledAt) +
          " · " +
          p.profiledBy +
          " · " +
          p.seconds.toFixed(1) +
          " s"
        }
      >
        <a className="btn" href="/profiling">
          {t("All profiles")}
        </a>
        <a className="btn" href={"/catalog/item?" + args}>
          {t("Catalog")}
        </a>
        <a className="btn" href={"/models/new?" + args}>
          {t("Add to a model")}
        </a>
        <a className="btn primary" href={"/pipelines/new?" + goal}>
          {t("Build pipeline with AI")}
        </a>
      </Title>
      <div className="next-step">
        <a href={"/pipelines/new?" + goal}>
          {t("Build a pipeline from this table")}
        </a>
        {p.findings.length > 0 && <p>{p.findings.slice(0, 3).join(" · ")}</p>}
      </div>
      <div className="kpis">
        {[
          ["Rows scanned", p.rowsScanned],
          ["Columns", p.columns.length],
          ["Duplicate rows", p.duplicateRows],
          [
            "Key candidates",
            p.columns.filter((c) =>
              c.flags.split(", ").includes("PrimaryKeyCandidate"),
            ).length,
          ],
          [
            "Sensitive columns",
            p.columns.filter((c) => c.flags.split(", ").includes("Sensitive"))
              .length,
          ],
        ].map(([s, v]) => (
          <div className="kpi" key={s}>
            <span>{t(String(s))}</span>
            <b>{v.toLocaleString()}</b>
          </div>
        ))}
      </div>
      <section className="panel">
        <h2>{t("Column profiles")}</h2>
        <p>
          {t(p.isComplete ? "All rows profiled" : "Sampled data")}
          {p.primaryColumns?.length
            ? " · " + t("Primary key") + ": " + p.primaryColumns.join(", ")
            : ""}
        </p>
        <p>
          {t("Duplicate percentage")} · {(100 * p.duplicatePct).toFixed(2)}%
        </p>
        {p.observedCompositeKeys?.map((v) => (
          <p key={v.join("|")}>
            {t("Composite key candidate")} · {v.join(", ")}
          </p>
        ))}
        {p.catalogNote && <p>{p.catalogNote}</p>}
        <div className="designer-table">
          <PagedTable className="data">
            <thead>
              <tr>
                {[
                  "Column",
                  "Physical type",
                  "Inferred type",
                  "Nulls",
                  "Distinct",
                  "Minimum",
                  "Maximum",
                  "Mean",
                  "Outliers",
                  "Frequent values",
                  "Flags",
                ].map((n) => (
                  <th key={n}>{t(n)}</th>
                ))}
              </tr>
            </thead>
            <tbody>
              {p.columns.map((c) => (
                <tr key={c.name}>
                  <td>{c.name}</td>
                  <td>{c.sourceType}</td>
                  <td>
                    {c.type}
                    <div className="muted small">
                      {c.typeEvidence}
                      {c.unconvertible
                        ? " · " + c.unconvertible + " " + t("invalid")
                        : ""}
                    </div>
                  </td>
                  <td>{(c.nullPct * 100).toFixed(1)}%</td>
                  <td>
                    {c.distinctCapped ? "> " : ""}
                    {c.distinct} {c.unique ? t("unique") : ""}
                  </td>
                  <td>{c.min}</td>
                  <td>{c.max}</td>
                  <td>{c.mean?.toFixed(2)}</td>
                  <td>{c.outliers || ""}</td>
                  <td>
                    {c.topValues.map((v, i) => (
                      <div key={i}>
                        {v.value} ×{v.count}
                      </div>
                    ))}
                  </td>
                  <td>{c.flags}</td>
                </tr>
              ))}
            </tbody>
          </PagedTable>
        </div>
      </section>
    </>
  );
}
