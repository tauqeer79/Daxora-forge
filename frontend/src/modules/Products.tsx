import { PagedTable } from "../PagedTable";
import { useState } from "react";
import { useMutation, useQueryClient } from "@tanstack/react-query";
import {
  ErrorNotice,
  Heading,
  Loading,
  ops,
  Status,
  trHeaders,
  useScreen,
} from "./OperationUI";
import { t } from "../i18n";

type Basic = {
  id: string;
  name: string;
  description: string;
  owner: string;
  domain: string;
  version: number;
  status: string;
};
type Form = {
  id?: string;
  name: string;
  description: string;
  owner: string;
  domain: string;
  pipelineIds: string[];
  tags: string[];
  consumers: string[];
};
type Pipeline = { id: string; name: string };
type List = {
  canCreate: boolean;
  pipelines: Pipeline[];
  items: (Basic & { outputs: number; health: string })[];
};
type Output = {
  pipelineId: string;
  pipeline: string;
  destination: string;
  contract?: string;
  contractVersion?: number;
  lastStatus?: string;
  lastRunAt?: string;
  lastSuccessAt?: string;
  rowsWritten?: number;
  health: string;
  reasons: string[];
};
type Details = Basic &
  Form & {
    canEdit: boolean;
    outputs: Output[];
    changeLog: {
      version: number;
      by: string;
      at: string;
      note: string;
      outputs: string[];
    }[];
  };
type Live = {
  pipeline: string;
  version: number;
  columns: string[];
  rows: unknown[][];
  masked: string[];
  sourceRowsRead: number;
  seconds: number;
  complete: boolean;
  pushedWhere?: string;
};
const empty: Form = {
  name: "",
  description: "",
  owner: "",
  domain: "",
  pipelineIds: [],
  tags: [],
  consumers: [],
};
export function ProductsScreen() {
  const list = useScreen<List>("products"),
    qc = useQueryClient();
  const [id, open] = useState(""),
    [edit, setEdit] = useState<Form>();
  const save = useMutation({
    mutationFn: (p: Form) => ops<{ id: string }>("products", "POST", p),
    onSuccess: async (p) => {
      setEdit(undefined);
      await qc.invalidateQueries({ queryKey: ["operations"] });
      open(p.id);
    },
  });
  return (
    <>
      <Heading
        title="Data Products"
        subtitle="Publish owned, versioned pipeline outputs for consumers."
      >
        {list.data?.canCreate && (
          <button className="btn" onClick={() => setEdit({ ...empty })}>
            + {t("New data product")}
          </button>
        )}
      </Heading>
      <ErrorNotice error={list.error ?? save.error} />
      {list.isPending ? (
        <Loading />
      ) : (
        list.data && (
          <>
            {edit && (
              <ProductForm
                key={edit.id ?? "new"}
                initial={edit}
                pipelines={list.data.pipelines}
                disabled={save.isPending}
                save={(p) => save.mutate(p)}
                cancel={() => setEdit(undefined)}
              />
            )}
            <section className="panel">
              <h2>{t("Data products")}</h2>
              <PagedTable className="grid">
                <thead>
                  <tr>
                    {trHeaders([
                      "Product",
                      "Domain",
                      "Owner",
                      "Outputs",
                      "Status",
                      "Health",
                      "",
                    ])}
                  </tr>
                </thead>
                <tbody>
                  {list.data.items.map((p) => (
                    <tr key={p.id}>
                      <td>
                        {p.name}
                        <small>{p.description}</small>
                      </td>
                      <td>{p.domain}</td>
                      <td>{p.owner}</td>
                      <td>{p.outputs}</td>
                      <td>
                        {p.status} {p.version ? "v" + p.version : ""}
                      </td>
                      <td>
                        <Status value={p.health} />
                      </td>
                      <td>
                        <button
                          className="btn small"
                          onClick={() => {
                            setEdit(undefined);
                            open(p.id);
                          }}
                        >
                          {t("Open")}
                        </button>
                      </td>
                    </tr>
                  ))}
                </tbody>
              </PagedTable>
              {!list.data.items.length && <p>{t("No data products yet.")}</p>}
            </section>
            {id && (
              <ProductDetail
                key={id}
                id={id}
                close={() => open("")}
                edit={setEdit}
              />
            )}
          </>
        )
      )}
    </>
  );
}
function ProductForm({
  initial,
  pipelines,
  disabled,
  save,
  cancel,
}: {
  initial: Form;
  pipelines: Pipeline[];
  disabled: boolean;
  save: (p: Form) => void;
  cancel: () => void;
}) {
  const [p, set] = useState(initial),
    [consumers, C] = useState(p.consumers.join(", ")),
    [tags, T] = useState(p.tags.join(", "));
  const split = (s: string) =>
    s
      .split(/[,;]/)
      .map((x) => x.trim())
      .filter(Boolean);
  return (
    <form id="product-editor"
      className="panel"
      onSubmit={(e) => {
        e.preventDefault();
        save({ ...p, tags: split(tags), consumers: split(consumers) });
      }}
    >
      <h2>{t(initial.id ? "Edit data product" : "New data product")}</h2>
      <div className="form-grid">
        {(["name", "domain", "owner", "description"] as const).map((k) => (
          <label key={k}>
            {t(k[0].toUpperCase() + k.slice(1))}
            <input
              required={k === "owner" || k === "name"}
              value={p[k]}
              onChange={(e) => set({ ...p, [k]: e.target.value })}
            />
          </label>
        ))}
        <label>
          {t("Consumers")}
          <input value={consumers} onChange={(e) => C(e.target.value)} />
        </label>
        <label>
          {t("Tags")}
          <input value={tags} onChange={(e) => T(e.target.value)} />
        </label>
      </div>
      <fieldset>
        <legend>{t("Pipeline outputs")}</legend>
        {pipelines.map((pl) => (
          <label className="check" key={pl.id}>
            <input
              type="checkbox"
              checked={p.pipelineIds.includes(pl.id)}
              onChange={(e) =>
                set({
                  ...p,
                  pipelineIds: e.target.checked
                    ? [...p.pipelineIds, pl.id]
                    : p.pipelineIds.filter((i) => i !== pl.id),
                })
              }
            />
            {pl.name}
          </label>
        ))}
      </fieldset>
      <button className="btn primary" disabled={disabled}>
        {t("Save")}
      </button>{" "}
      <button type="button" className="btn" onClick={cancel}>
        {t("Cancel")}
      </button>
    </form>
  );
}
function ProductDetail({
  id,
  close,
  edit,
}: {
  id: string;
  close: () => void;
  edit: (p: Form) => void;
}) {
  const base = "products/" + id,
    query = useScreen<Details>(base),
    client = useQueryClient(),
    [note, N] = useState(""),
    [reason, R] = useState("");
  const op = useMutation({
    mutationFn: (action: string) =>
      action === "delete"
        ? ops(base, "DELETE")
        : ops(base + "/" + action, "POST", {
            note: action === "publish" ? note : reason,
          }),
    onSuccess: async (_, action) => {
      if (action === "delete") close();
      await client.invalidateQueries({ queryKey: ["operations"] });
      N("");
      R("");
    },
  });
  const live = useMutation({
    mutationFn: (pipeline: string) =>
      ops<Live>(base + "/live/" + pipeline, "POST"),
  });
  const p = query.data;
  return (
    <section id="product-detail" className="panel">
      <ErrorNotice error={query.error ?? op.error ?? live.error} />
      {query.isPending ? (
        <Loading />
      ) : (
        p && (
          <>
            <h2>
              {p.name} <Status value={p.status} />{" "}
              {p.version ? "v" + p.version : ""}
            </h2>
            <p>{p.description}</p>
            <div className="chips">
              <span>
                {t("Owner")} · {p.owner}
              </span>
              <span>
                {t("Consumers")} · {p.consumers.join(", ")}
              </span>
              <span>
                {t("Tags")} · {p.tags.join(", ")}
              </span>
            </div>
            <h3>{t("Outputs")}</h3>
            <PagedTable className="grid">
              <thead>
                <tr>
                  {trHeaders([
                    "Pipeline",
                    "Destination",
                    "Contract",
                    "Last run",
                    "Last success",
                    "Rows written",
                    "Health",
                    "",
                  ])}
                </tr>
              </thead>
              <tbody>
                {p.outputs.map((o) => (
                  <tr key={o.pipelineId}>
                    <td>
                      {o.destination ? (
                        <a href={"/pipelines/" + o.pipelineId + "#contract"}>
                          {o.pipeline}
                        </a>
                      ) : (
                        o.pipeline
                      )}
                    </td>
                    <td>{o.destination}</td>
                    <td>
                      {o.contract ?? "—"}{" "}
                      {o.contractVersion ? "v" + o.contractVersion : ""}
                    </td>
                    <td>
                      {o.lastStatus}{" "}
                      {o.lastRunAt && new Date(o.lastRunAt).toLocaleString()}
                    </td>
                    <td>
                      {o.lastSuccessAt &&
                        new Date(o.lastSuccessAt).toLocaleString()}
                    </td>
                    <td>{o.rowsWritten ?? "—"}</td>
                    <td>
                      <Status value={o.health} />
                      {o.reasons.map((r) => (
                        <small key={r}>{r}</small>
                      ))}
                    </td>
                    <td>
                      {o.destination && (
                        <button
                          disabled={live.isPending}
                          className="btn small"
                          onClick={() => live.mutate(o.pipelineId)}
                        >
                          {t("Live view")}
                        </button>
                      )}
                    </td>
                  </tr>
                ))}
              </tbody>
            </PagedTable>
            {live.data && (
              <section id="live-view">
                <p>{t("Live preview only, nothing was copied or written")}</p>
                <h3>
                  {t("Live view")} · {live.data.pipeline} v{live.data.version}
                </h3>
                <p>
                  {live.data.rows.length} {t("rows")} ·{" "}
                  {live.data.sourceRowsRead} {t("source rows")} ·{" "}
                  {live.data.seconds.toFixed(1)} s ·{" "}
                  {t(
                    live.data.complete ? "Complete result" : "First rows only",
                  )}
                </p>
                {live.data.pushedWhere && <code>{live.data.pushedWhere}</code>}
                {live.data.masked.length > 0 && (
                  <p>
                    {t("Masked")} · {live.data.masked.join(", ")}
                  </p>
                )}
                <div className="table-scroll">
                  <PagedTable className="grid">
                    <thead>
                      <tr>
                        {live.data.columns.map((c, i) => (
                          <th key={i}>{c}</th>
                        ))}
                      </tr>
                    </thead>
                    <tbody>
                      {live.data.rows.map((r, i) => (
                        <tr key={i}>
                          {r.map((v, j) => (
                            <td key={j}>{v == null ? "" : String(v)}</td>
                          ))}
                        </tr>
                      ))}
                    </tbody>
                  </PagedTable>
                </div>
              </section>
            )}
            {p.canEdit && (
              <div className="actions">
                <button
                  className="btn"
                  onClick={() =>
                    edit({
                      id: p.id,
                      name: p.name,
                      description: p.description,
                      domain: p.domain,
                      owner: p.owner,
                      consumers: p.consumers,
                      tags: p.tags,
                      pipelineIds: p.pipelineIds,
                    })
                  }
                >
                  {t("Edit")}
                </button>
                {p.status !== "Retired" && (
                  <>
                    <input
                      aria-label={t("Version note")}
                      placeholder={t("What this version offers")}
                      value={note}
                      onChange={(e) => N(e.target.value)}
                    />
                    <button
                      className="btn"
                      disabled={op.isPending}
                      onClick={() => op.mutate("publish")}
                    >
                      {t("Publish version")} {p.version + 1}
                    </button>
                  </>
                )}
                {p.status === "Published" ? (
                  <>
                    <input
                      aria-label={t("Reason for retirement")}
                      value={reason}
                      onChange={(e) => R(e.target.value)}
                    />
                    <button
                      className="btn"
                      disabled={op.isPending}
                      onClick={() => op.mutate("retire")}
                    >
                      {t("Retire")}
                    </button>
                  </>
                ) : (
                  <button
                    className="btn danger"
                    disabled={op.isPending}
                    onClick={() =>
                      window.confirm(t("Delete this data product?")) &&
                      op.mutate("delete")
                    }
                  >
                    {t("Delete")}
                  </button>
                )}
              </div>
            )}
            {p.changeLog.length > 0 && (
              <>
                <h3>{t("Change log")}</h3>
                <PagedTable className="grid">
                  <thead>
                    <tr>
                      {trHeaders(["Version", "When", "By", "Note", "Outputs"])}
                    </tr>
                  </thead>
                  <tbody>
                    {p.changeLog.map((c, i) => (
                      <tr key={i}>
                        <td>{c.version}</td>
                        <td>{new Date(c.at).toLocaleString()}</td>
                        <td>{c.by}</td>
                        <td>{c.note}</td>
                        <td>{c.outputs.join(", ")}</td>
                      </tr>
                    ))}
                  </tbody>
                </PagedTable>
              </>
            )}
          </>
        )
      )}
    </section>
  );
}
