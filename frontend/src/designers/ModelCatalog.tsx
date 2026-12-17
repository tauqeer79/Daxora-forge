import { PagedTable } from "../PagedTable";
import { useState } from "react";
import { useQuery } from "@tanstack/react-query";
import { api, useConnections } from "../api";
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

type ModelRow = {
  id: string;
  name: string;
  ownerName: string;
  style: string;
  objects: number;
  facts: number;
  accepted: number;
  proposed: number;
  aiModel: string | null;
  aiAnalyzedAt: string | null;
  updatedAt: string;
};
type ModelList = {
  canManage: boolean;
  aiAvailable: boolean;
  sampleSizes: (number | null)[];
  models: ModelRow[];
  jobs: Job[];
};
function useModels() {
  return useQuery({
    queryKey: ["designer-catalog-models"],
    queryFn: () => api<ModelList>("/designer/catalog/models"),
    refetchInterval: (q) => (q.state.data?.jobs.some(active) ? 4000 : false),
  });
}
export function Models() {
  const q = useModels();
  return (
    <>
      <Title
        name="Models"
        text="Design a warehouse from profiled source tables."
      >
        {q.data?.canManage && (
          <a className="btn primary" href="/models/new">
            {t("New model")}
          </a>
        )}
      </Title>
      <QueryState loading={q.isLoading} error={q.error} />
      {q.data && (
        <>
          <Jobs
            jobs={q.data.jobs}
            canManage={q.data.canManage}
            refresh={q.refetch}
          />
          <section className="panel">
            {!q.data.models.length ? (
              <p>{t("No models yet")}</p>
            ) : (
              <div className="designer-table">
                <PagedTable className="data">
                  <thead>
                    <tr>
                      {[
                        "Model",
                        "Style",
                        "Entities",
                        "Relationships",
                        "AI",
                        "Updated",
                      ].map((s) => (
                        <th key={s}>{t(s)}</th>
                      ))}
                    </tr>
                  </thead>
                  <tbody>
                    {q.data.models.map((m) => (
                      <tr key={m.id}>
                        <td>
                          <a href={"/models/" + m.id}>{m.name}</a>
                          <div className="muted small">{m.ownerName}</div>
                        </td>
                        <td>{m.style}</td>
                        <td>
                          {m.objects} ({m.facts} {t("facts")})
                        </td>
                        <td>
                          {m.accepted} {t("accepted")} · {m.proposed}{" "}
                          {t("proposed")}
                        </td>
                        <td>
                          {m.aiAnalyzedAt
                            ? m.aiModel + " · " + when(m.aiAnalyzedAt)
                            : t("Not analysed")}
                        </td>
                        <td>{when(m.updatedAt)}</td>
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
export function NewModel() {
  const q = useModels(),
    connections = useConnections(),
    a = useAction(),
    args = new URLSearchParams(location.search);
  const [source, src] = useState(args.get("c") ?? ""),
    [picked, choose] = useState<Picked[]>(() => {
      const path = args.get("o"),
        id = args.get("c");
      return id && path ? [{ connectionId: id, connectionName: "", path }] : [];
    });
  const [name, title] = useState(""),
    [description, describe] = useState(""),
    [target, dest] = useState(""),
    [schema, sch] = useState("warehouse"),
    [sample, limit] = useState(""),
    [reprofile, rerun] = useState(false),
    [analyze, ai] = useState(true);
  if (q.isSuccess && !q.data.canManage)
    return <p role="alert">{t("Access denied")}</p>;
  const targets = connections.data?.filter((c) => c.canWrite) ?? [];
  const effectiveTarget = target || (targets.length === 1 ? targets[0].id : "");
  return (
    <>
      <Title
        name="New model"
        text="Select source objects and review the recommended warehouse before publication."
      />
      <QueryState
        error={q.error ?? connections.error ?? a.error}
        loading={q.isLoading}
      />
      <form
        onSubmit={(e) => {
          e.preventDefault();
          void a.run(async () => {
            const first = picked[0];
            const defaultName =
              picked.length === 1
                ? first.path
                : (connections.data?.find((c) => c.id === first.connectionId)
                    ?.name ?? first.connectionName);
            const title = name.trim() || defaultName + " warehouse";
            await api("/discovery", "POST", {
              name: title,
              description,
              objects: picked.map((p) => ({
                ...p,
                connectionName:
                  connections.data?.find((c) => c.id === p.connectionId)
                    ?.name ?? p.connectionName,
              })),
              maxRows: sample ? Number(sample) : null,
              reprofile,
              analyze: analyze && q.data?.aiAvailable,
              destination:
                effectiveTarget || "00000000-0000-0000-0000-000000000000",
              schema,
            });
            location.assign("/models");
          });
        }}
      >
        <section className="panel">
          <div className="designer-fields">
            <label>
              {t("Model name")}
              <input value={name} onChange={(e) => title(e.target.value)} />
            </label>
            <label>
              {t("Description")}
              <input
                value={description}
                onChange={(e) => describe(e.target.value)}
              />
            </label>
          </div>
          <SourcePicker
            source={source}
            setSource={src}
            selected={picked}
            choose={choose}
          />
          {picked.length > 0 && (
            <details open>
              <summary>
                {picked.length} {t("selected objects")}
              </summary>
              <ul>
                {picked.map((p) => (
                  <li key={p.connectionId + p.path}>
                    <b>{p.path}</b> ·{" "}
                    {connections.data?.find((c) => c.id === p.connectionId)
                      ?.name ?? p.connectionName}{" "}
                    <button
                      type="button"
                      className="btn small"
                      onClick={() => choose(picked.filter((x) => x !== p))}
                    >
                      {t("Remove")}
                    </button>
                  </li>
                ))}
              </ul>
            </details>
          )}
        </section>
        <section className="panel">
          <div className="designer-fields">
            <label>
              {t("Destination connection")}
              <select
                value={effectiveTarget}
                onChange={(e) => dest(e.target.value)}
              >
                <option value="">{t("Choose later")}</option>
                {targets.map((c) => (
                  <option key={c.id} value={c.id}>
                    {c.name}
                  </option>
                ))}
              </select>
            </label>
            <label>
              {t("Warehouse schema")}
              <input value={schema} onChange={(e) => sch(e.target.value)} />
            </label>
            <label>
              {t("Rows to read")}
              <select value={sample} onChange={(e) => limit(e.target.value)}>
                {q.data?.sampleSizes.map((n) => (
                  <option key={String(n)} value={n ?? ""}>
                    {n?.toLocaleString() ?? t("All rows (exact)")}
                  </option>
                ))}
              </select>
            </label>
          </div>
          <label className="check">
            <input
              type="checkbox"
              checked={reprofile}
              onChange={(e) => rerun(e.target.checked)}
            />
            {t("Reprofile selected objects")}
          </label>
          <label className="check">
            <input
              type="checkbox"
              disabled={!q.data?.aiAvailable}
              checked={!!q.data?.aiAvailable && analyze}
              onChange={(e) => ai(e.target.checked)}
            />
            {t("Analyze with warehouse intelligence")}
          </label>
          <button
            className="btn primary"
            disabled={a.busy || !picked.length || !q.data?.canManage}
          >
            {t("Start discovery")}
          </button>
        </section>
      </form>
    </>
  );
}
