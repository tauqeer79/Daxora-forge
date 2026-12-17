import { PagedTable } from "../PagedTable";
import { FormEvent, useState } from "react";
import {
  ErrorNotice,
  Heading,
  Loading,
  Stats,
  Status,
  trHeaders,
  useAction,
  useScreen,
} from "./OperationUI";
import { t } from "../i18n";

type Backfill = {
  id: string;
  pipelineId: string;
  pipelineName: string;
  partitionColumn: string;
  version: number;
  createdBy: string;
  createdAt: string;
  from: string;
  to: string;
  maxParallel: number;
  grain: string;
  status: string;
  count: number;
  done: number;
  running: number;
  failed: number;
  rowsWritten: number;
};
type Page = {
  canRun: boolean;
  maximumParallel: number;
  grains: string[];
  pipelines: { id: string; name: string; partitionColumn: string }[];
  items: Backfill[];
};
type Detail = {
  item: Backfill;
  canRun: boolean;
  partitions: {
    label: string;
    attempts: number;
    run: null | {
      id: string;
      rowsWritten: number;
      currentStep: string;
      status: string;
      error: string;
    };
  }[];
};
function Progress({ item: b }: { item: Backfill }) {
  const label =
    b.done +
    " " +
    t("done") +
    ", " +
    b.running +
    " " +
    t("running") +
    ", " +
    b.failed +
    " " +
    t("failed") +
    ", " +
    (b.count - b.done - b.running - b.failed) +
    " " +
    t("waiting");
  return (
    <div className="bf-bar" role="img" aria-label={label} title={label}>
      {[
        ["ok", b.done],
        ["run", b.running],
        ["bad", b.failed],
      ].map(([kind, n]) => (
        <i
          key={kind}
          className={String(kind)}
          style={{ width: (Number(n) / Math.max(b.count, 1)) * 100 + "%" }}
        />
      ))}
    </div>
  );
}
function localDate(d: Date) {
  return [
    d.getFullYear(),
    String(d.getMonth() + 1).padStart(2, "0"),
    String(d.getDate()).padStart(2, "0"),
  ].join("-");
}
function NewBackfill({
  data,
  close,
  saved,
}: {
  data: Page;
  close: () => void;
  saved: () => void;
}) {
  const now = new Date(),
    tomorrow = new Date();
  tomorrow.setDate(now.getDate() + 1);
  const [fields, update] = useState({
    pipelineId: "",
    from: now.getFullYear() + "-01-01",
    to: localDate(tomorrow),
    grain: "Month",
    parallel: 2,
  });
  const change = useAction(saved);
  const selection = data.pipelines.find((p) => p.id === fields.pipelineId);
  function submit(e: FormEvent) {
    e.preventDefault();
    if (selection?.partitionColumn)
      change.mutate({ path: "backfills", body: fields });
  }
  return (
    <form className="panel" onSubmit={submit}>
      <div className="panel-head">
        <h2>{t("New backfill")}</h2>
        <button type="button" className="btn ghost" onClick={close}>
          {t("Cancel")}
        </button>
      </div>
      <ErrorNotice error={change.error} />
      <div className="form-grid">
        <label>
          {t("Pipeline")}
          <select
            required
            value={fields.pipelineId}
            onChange={(e) => update({ ...fields, pipelineId: e.target.value })}
          >
            <option value="">{t("Choose")}</option>
            {data.pipelines.map((p) => (
              <option key={p.id} value={p.id}>
                {p.name} — {p.partitionColumn || t("no partition column")}
              </option>
            ))}
          </select>
        </label>
        <label>
          {t("From (inclusive)")}
          <input
            required
            type="date"
            value={fields.from}
            onChange={(e) => update({ ...fields, from: e.target.value })}
          />
        </label>
        <label>
          {t("To (exclusive)")}
          <input
            required
            type="date"
            value={fields.to}
            min={fields.from}
            onChange={(e) => update({ ...fields, to: e.target.value })}
          />
        </label>
        <label>
          {t("Partition by")}
          <select
            value={fields.grain}
            onChange={(e) => update({ ...fields, grain: e.target.value })}
          >
            {data.grains.map((g) => (
              <option key={g} value={g}>
                {t(g)}
              </option>
            ))}
          </select>
        </label>
        <label>
          {t("At a time")}
          <input
            required
            type="number"
            min={1}
            max={data.maximumParallel}
            value={fields.parallel}
            onChange={(e) => update({ ...fields, parallel: +e.target.value })}
          />
        </label>
      </div>
      {selection && !selection.partitionColumn && (
        <p>
          {t("Choose a partition column under Load policy.")}{" "}
          <a href={"/pipelines/" + selection.id}>{t("Open pipeline")}</a>
        </p>
      )}
      <div className="actions">
        <button
          className="btn primary"
          disabled={
            change.isPending ||
            !selection?.partitionColumn ||
            fields.from >= fields.to
          }
        >
          {t("Start backfill")}
        </button>
      </div>
      <p className="muted small">
        {t(
          "Each partition is deleted and reloaded inside its own transaction, so the rest of the table is untouched.",
        )}
      </p>
    </form>
  );
}
export function BackfillsScreen() {
  const q = useScreen<Page>("backfills", (d) =>
    d?.items.some((b) => b.status === "Running") ? 5000 : false,
  );
  const [form, show] = useState(false),
    [message, setMessage] = useState("");
  return (
    <>
      <Heading
        title="Backfills"
        subtitle="Reload a past date range of a table, one partition (day, week, month or year) per run, several at a time."
      >
        {q.data?.canRun && !form && (
          <button className="btn primary" onClick={() => show(true)}>
            + {t("New backfill")}
          </button>
        )}
      </Heading>
      <ErrorNotice error={q.error} />
      {message && <p role="status">{message}</p>}
      {q.isLoading && <Loading />}
      {form && q.data && (
        <NewBackfill
          data={q.data}
          close={() => show(false)}
          saved={() => {
            show(false);
            setMessage(
              t("Backfill started. Its runs appear below and on Runs."),
            );
          }}
        />
      )}
      {q.data && !q.data.items.length && !form && (
        <div className="empty-state">
          <h3>{t("No backfills yet")}</h3>
          <p>
            {t(
              "Pick a pipeline and a date range to reload. The pipeline needs a partition column (a date column of its output), set under Load policy.",
            )}
          </p>
        </div>
      )}
      {!!q.data?.items.length && (
        <section className="panel" style={{ overflowX: "auto" }}>
          <PagedTable className="data">
            <thead>
              <tr>
                {trHeaders([
                  "Pipeline",
                  "Range",
                  "Partitions",
                  "Progress",
                  "Status",
                  "Rows written",
                  "Started",
                ])}
              </tr>
            </thead>
            <tbody>
              {q.data.items.map((b) => (
                <tr key={b.id}>
                  <td>
                    <a href={"/backfills/" + b.id}>{b.pipelineName}</a>
                    <div className="small muted">
                      {b.createdBy} · v{b.version}
                    </div>
                  </td>
                  <td>
                    {b.partitionColumn} {b.from} → {b.to}
                  </td>
                  <td>
                    {b.count} × {t(b.grain)}
                  </td>
                  <td style={{ minWidth: "10rem" }}>
                    <Progress item={b} />
                  </td>
                  <td>
                    <Status value={b.status} />
                  </td>
                  <td>{b.rowsWritten.toLocaleString()}</td>
                  <td>{b.createdAt}</td>
                </tr>
              ))}
            </tbody>
          </PagedTable>
        </section>
      )}
    </>
  );
}
export function BackfillScreen({ id }: { id: string }) {
  const q = useScreen<Detail>("backfills/" + id, (d) =>
    d?.item.status === "Running" ? 3000 : false,
  );
  const action = useAction();
  if (!q.data) return q.error ? <ErrorNotice error={q.error} /> : <Loading />;
  const b = q.data.item;
  return (
    <>
      <Heading
        title={t("Backfill") + ": " + b.pipelineName}
        subtitle={[
          b.partitionColumn + " " + b.from + " → " + b.to,
          b.count + " × " + t(b.grain),
          b.maxParallel + " " + t("at a time"),
          "v" + b.version,
          b.createdBy + " " + b.createdAt,
        ].join(" · ")}
      >
        <a className="btn" href={"/pipelines/" + b.pipelineId}>
          {t("Open pipeline")}
        </a>
        {q.data.canRun && b.status === "Running" && (
          <button
            className="btn ghost"
            disabled={action.isPending}
            onClick={() =>
              action.mutate({ path: "backfills/" + id + "/cancel" })
            }
          >
            {t("Cancel")}
          </button>
        )}
        {q.data.canRun && ["Failed", "Cancelled"].includes(b.status) && (
          <button
            className="btn primary"
            disabled={action.isPending}
            onClick={() =>
              action.mutate({ path: "backfills/" + id + "/retry" })
            }
          >
            {t("Retry failed partitions")}
          </button>
        )}
      </Heading>
      <ErrorNotice error={q.error ?? action.error} />
      <Stats
        items={[
          ["Status", t(b.status)],
          ["Partitions done", b.done + " / " + b.count],
          ["Running", b.running],
          ["Failed or cancelled", b.failed],
          ["Rows written", b.rowsWritten],
        ]}
      />
      <section className="panel">
        <Progress item={b} />
        <div className="bf-grid">
          {q.data.partitions.map((p) => (
            <a
              key={p.label}
              className={"bf-tile " + (p.run?.status.toLowerCase() ?? "none")}
              href={p.run ? "/runs/" + p.run.id : undefined}
              title={p.run ? p.run.status + " " + p.run.error : t("Not queued")}
            >
              <b>{p.label}</b>
              <span>
                {p.run?.currentStep && p.run.status === "Running"
                  ? p.run.currentStep
                  : (p.run?.status ?? "—")}
              </span>
              <small>
                {p.run?.rowsWritten ? p.run.rowsWritten + " " + t("rows") : ""}{" "}
                {p.attempts > 1 && p.attempts + " " + t("runs")}
              </small>
            </a>
          ))}
        </div>
        <p className="small muted">
          {t(
            "Each partition is its own run with its own transaction, log and retries. With write mode Replace a partition run deletes and reloads only its range. Backfills never move the incremental watermark.",
          )}
        </p>
      </section>
    </>
  );
}
