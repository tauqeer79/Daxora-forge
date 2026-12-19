import { PagedTable } from "./PagedTable";
import { useState, lazy, Suspense, useRef, useEffect } from "react";
import { Link } from "react-router-dom";
import { WarehouseClock } from "./Automation";
import type { Page as SchedulePage } from "./modules/Schedules";
const ScheduleForm = lazy(() =>
  import("./modules/Schedules").then((x) => ({ default: x.ScheduleForm })),
);
const PipelineDesigner = lazy(() =>
  import("./designers/PipelineDesigner").then((x) => ({
    default: x.PipelineDesigner,
  })),
);
import { useMutation, useQuery } from "@tanstack/react-query";
import {
  CheckCircle2,
  Database,
  CalendarClock,
  Network,
  Layers,
  Download,
  Info,
} from "lucide-react";
import { api, type Connection, type Job } from "./api";
import { t } from "./i18n";
import {
  EntityPanel,
  type Contract,
  type Entity,
} from "./designers/WarehouseDesigner";

export function Hint({ text }: { text: string }) {
  return (
    <span className="guide-help" tabIndex={0} aria-label={t(text)} role="img">
      <Info size={15} />
      <span role="tooltip">{t(text)}</span>
    </span>
  );
}

export function Definition({
  data,
  entity,
  path,
  done,
  relation,
}: {
  data: Contract;
  entity: Entity;
  path: string;
  done: () => Promise<void>;
  relation?: Contract["model"]["relationships"][number];
}) {
  const [reason, setReason] = useState("");
  const save = useMutation({
    mutationFn: async (run: () => Promise<unknown>) => {
      await run();
      await done();
    },
  });
  if (!data.canEdit) return null;
  return (
    <>
      {save.error && <p role="alert">{save.error.message}</p>}
      {relation && (
        <section>
          <b>
            {relation.fromColumn} → {relation.toColumn}
          </b>
          <p>
            {t(data.statuses[relation.status])} · {relation.evidence?.summary}
          </p>
          <label>
            {t("Review justification")}
            <input value={reason} onChange={(e) => setReason(e.target.value)} />
          </label>
          <div className="ux-actions">
            {[true, false].map((accept) => (
              <button
                key={String(accept)}
                disabled={save.isPending}
                onClick={() =>
                  save.mutate(async () => {
                    const result = await api<{
                      accepted: boolean;
                      message: string;
                    }>(path + "/relationships/" + relation.id, "POST", {
                      revision: data.model.updatedAt,
                      accept,
                      reason,
                    });
                    if (result.accepted !== accept) throw Error(result.message);
                  })
                }
              >
                {t(accept ? "Accept relationship" : "Reject relationship")}
              </button>
            ))}
          </div>
        </section>
      )}
      <details>
        <summary>{t("Table name and role")}</summary>
        <EntityPanel
          entity={entity}
          data={data}
          busy={save.isPending}
          save={async (fields) => {
            save.mutate(() =>
              api(path + "/entities/" + entity.id, "PUT", {
                revision: data.model.updatedAt,
                ...fields,
              }),
            );
          }}
        />
      </details>
    </>
  );
}

type Manifest = {
  validatedAt: string;
  modelId: string;
  tables: {
    pipelineId: string;
    destinationSchema: string;
    destinationTable: string;
    semantics?: {role:string};
    rowsWritten: number;
    rowsRead: number;
    rowsRejected: number;
    quarantinedRows?: number;
    reconciled: boolean;
    loadMode: string;
    qualityScore: number | null;
    watermarkColumn?: string;
    startedAfter?: string;
    watermark?: string;
    deltaWrites?: number;
    inventoryRowsScanned?: number;
    controlMeasure?: string;
    periodControls?: {period:string;rows:number;nonNull:number;total:string|null}[];
    recentOnly?: boolean;
    historicalRepairRows?: number;
    stagingCopyRows?: number;
    outputColumns: {
      name: string;
      canonicalType: string;
      operations?: string[];
    }[];
  }[];
};
function Tools({ id, close }: { id: string; close: () => void }) {
  const box = useRef<HTMLDialogElement>(null);
  useEffect(() => {
    box.current?.showModal();
  }, []);
  return (
    <dialog
      className="ux-pipeline"
      aria-label={t("Edit pipeline")}
      ref={box}
      onCancel={close}
    >
      <div className="toolbar ux-tools-head">
        <button onClick={close}>{t("Close")}</button>
        <span>
          {t(
            "Save here, then review cleaning in the warehouse before publishing. Test only on a separate destination.",
          )}
        </span>
        <a href={"/pipelines/" + id} target="_blank" rel="noopener">
          {t("Full screen")} ↗
        </a>
      </div>
      <Suspense fallback={<p>{t("Loading…")}</p>}>
        <PipelineDesigner id={id} />
      </Suspense>
    </dialog>
  );
}
export function Ready({
  job,
  connection,
  forecast,
}: {
  forecast?:boolean;
  job: Job;
  connection?: Connection;
}) {
  const [editing, edit] = useState("");
  const [schedule, plan] = useState("");
  const [saved, notify] = useState(false);
  const path = "/publications/" + job.id;
  const manifest = useQuery({
    queryKey: ["published", job.id],
    queryFn: () => api<Manifest>(path),
  });
  const schedules = useQuery({
    queryKey: ["published-schedules", job.id],
    queryFn: () => api<SchedulePage>("/operations/schedules"),
    refetchOnWindowFocus: "always",
  });
  const m = manifest.data;
  if (!m)
    return <p role="status">{manifest.error?.message || t("Loading…")}</p>;
  const rows = m.tables,
    ids = new Set(rows.map((r) => r.pipelineId));
  const plans =
    schedules.data?.items.filter((s) => ids.has(s.pipelineId) && s.enabled) ??
    [];
  const quarantined = rows.reduce((n, r) => n + (r.quarantinedRows ?? 0), 0);
  const rejected = rows.reduce((n, r) => n + (r.rowsRejected || 0), 0);
  const reconciled = rows.filter((r) => r.reconciled).length;
  const schemas = [...new Set(rows.map((r) => r.destinationSchema))].join(", ");
  return (
    <section className="panel guide-ready">
      <WarehouseClock key={job.id} job={job} />
      {forecast && <div className="ux-actions">
        <strong>{t("Forecast from published data")}</strong>
        {connection?.canRead ? rows.filter(r=>r.reconciled && (!r.semantics || ["Fact","Aggregate"].includes(r.semantics.role))).map(r=>
          <a key={r.pipelineId} className="btn" href={"/predictions?"+new URLSearchParams({
            connectionId:connection.id,path:job.targetSchema+"."+r.destinationTable
          })}>{r.destinationTable}</a>): <span>{t("A read-enabled warehouse connection is required.")}</span>}
      </div>}
      {rows.some(r=>r.recentOnly) && <p role="status" className="history-notice">
        <strong>{t("Recent changes only.")}</strong>{" "}
        {t("Older corrections and deletions are pending a complete check.")}
        {job.historyDue && <> {t("Next check on or after")} {new Date(job.historyDue).toLocaleString()}</>}
      </p>}
      {rows.some(r=>r.deltaWrites!=null) && <details className="history-receipts">
        <summary>{t("Refresh details")} · {t("Historical rows repaired")} {rows.reduce((total,r)=>total+(r.historicalRepairRows??0),0).toLocaleString()}</summary>
        {rows.filter(r=>r.deltaWrites!=null).map(r=><section key={r.destinationTable}>
          <strong>{r.destinationTable}</strong>
          <dl>
            {[
              [t("Pipeline rows read"),r.rowsRead],
              [t("Inventory rows scanned"),r.inventoryRowsScanned],
              [t("Rows written by upsert"),r.deltaWrites],
              [t("Historical rows repaired"),r.historicalRepairRows],
              [t("Rows copied to staging"),r.stagingCopyRows],
              [t("Published rows"),r.rowsWritten],
            ].map(([label,n])=>typeof n==="number" && <div key={String(label)}><dt>{label}</dt><dd>{n.toLocaleString()}</dd></div>)}
          </dl>
          {!!r.periodControls?.length && <details>
            <summary>{t("Verified monthly totals")} · {r.controlMeasure} · {r.periodControls.length}</summary>
            <div className="table-wrap"><PagedTable><thead><tr>
              <th>{t("Month")}</th><th>{t("Rows")}</th><th>{t("Non-null values")}</th><th>{t("Total")}</th>
            </tr></thead><tbody>{r.periodControls.map(p=><tr key={p.period}>
              <th scope="row">{p.period}</th><td>{p.rows.toLocaleString()}</td><td>{p.nonNull.toLocaleString()}</td><td>{p.total??"—"}</td>
            </tr>)}</tbody></PagedTable></div>
          </details>}
          <small>{t("Watermark")} {r.startedAfter} → {r.watermark}</small>
        </section>)}
        <small>{t("Inventory counts include planning and validation scans. Overlap can replay rows already loaded.")}</small>
      </details>}
      <h2>
        <CheckCircle2 size={21} /> {t("Ready to use")}
      </h2>
      <p>
        <Database size={16} /> {connection?.name || t("Destination")} ·{" "}
        {connection?.catalog || t("See connection settings")} / {schemas}
      </p>
      <div className="ux-metrics">
        {[
          [rows.length, "Published tables"],
          [rows.reduce((n, r) => n + r.rowsWritten, 0), "Rows written"],
          [reconciled + " / " + rows.length, "Tables reconciled"],
          [rejected, "Rows rejected"],
        ].map(([v, k]) => (
          <div key={k}>
            <strong>{v}</strong>
            {t(String(k))}
          </div>
        ))}
      </div>
      {(rejected > 0 || reconciled !== rows.length) && (
        <p role="alert">
          {reconciled === rows.length && quarantined === rejected && rejected > 0
            ? t("All rejected rows were quarantined. Review them before use.")
            : t("Review rejected rows or incomplete reconciliation before use.")}
        </p>
      )}
      <p>
        {t("Last successful publication")} ·{" "}
        {new Date(m.validatedAt).toLocaleString()} · {t("Refresh")} ·{" "}
        {[...new Set(rows.map((r) => r.loadMode))].join(", ")}
      </p>
      <p>
        <CalendarClock size={15} /> {t("Next pipeline refresh")} ·{" "}
        {schedules.isError
          ? t("Unavailable")
          : !schedules.data
            ? t("Loading…")
            : !plans.length
              ? t("No visible schedule")
              : plans.map((s) => s.problem || s.next).join(", ") +
                " " +
                schedules.data.zone}
      </p>
      <div className="ux-actions">
        <a
          className="btn primary"
          href="#warehouse-output"
          onClick={(e) => {
            e.preventDefault();
            const panel =
              document.querySelector<HTMLDetailsElement>("#warehouse-output");
            if (panel) {
              panel.open = true;
              panel.scrollIntoView({ block: "nearest" });
            }
          }}
        >
          <Layers size={16} /> {t("Explore tables")}
        </a>
        <a href={"/models/" + m.modelId}>
          <Network size={15} /> {t("Customize design")}
        </a>
        <a href="/schedules" target="_blank" rel="noopener">
          {t("Configure schedules")} ↗
        </a>
        <Hint text="A pipeline schedule does not publish a complete warehouse version." />
        <a href={"/api/warehouse/v1" + path}>
          <Download size={15} /> {t("Open validated manifest")}
        </a>
      </div>
      {editing && <Tools id={editing} close={() => edit("")} />}
      {saved && <p role="status">{t("Schedule saved.")}</p>}
      {schedule && schedules.data?.canManage && (
        <aside className="ux-schedule">
          <p role="alert">
            {t(
              "This schedules the deployed pipeline only. It does not publish a new warehouse version.",
            )}
          </p>
          <Suspense fallback={<p>{t("Loading…")}</p>}>
            <ScheduleForm
              key={schedule}
              page={{
                ...schedules.data,
                pipelines: schedules.data.pipelines.filter(
                  (p) => p.id === schedule,
                ),
              }}
              entry={{
                id: null,
                pipelineId: schedule,
                cron: "0 2 * * *",
                timeZone: schedules.data.zone,
                enabled: false,
                note: "",
              }}
              close={() => plan("")}
              saved={() => {
                plan("");
                notify(true);
                void schedules.refetch();
              }}
            />
          </Suspense>
        </aside>
      )}
      <details id="warehouse-output">
        <summary>{t("Tables and pipelines")}</summary>
        {rows.map((r) => (
          <details key={r.pipelineId+":"+r.destinationTable}>
            <summary>
              {r.destinationTable} · {r.rowsWritten} {t("Published rows")} ·{" "}
              {t(r.reconciled ? "Reconciled" : "Check required")}
            </summary>
            <div className="ux-actions">
              <button onClick={() => edit(r.pipelineId)}>
                {t("Edit pipeline")}
              </button>
              <Link to={"/job/"+m.modelId} state={{importPipeline:r.pipelineId,importTable:r.destinationTable}}>
                {t("Review saved cleaning")}
              </Link>
              {schedules.data?.canManage &&
                schedules.data.pipelines.some(
                  (p) => p.id === r.pipelineId && p.deployedVersion,
                ) && (
                  <button
                    disabled={!!schedule}
                    onClick={() => {
                      plan(r.pipelineId);
                      notify(false);
                      requestAnimationFrame(() =>
                        document
                          .querySelector(".ux-schedule")
                          ?.scrollIntoView({ block: "nearest" }),
                      );
                    }}
                  >
                    {t("New schedule")}
                  </button>
                )}
            </div>
            <p>
              {r.loadMode} {r.watermarkColumn} · {t("Rows rejected")}{" "}
              {r.rowsRejected}{" "}
              {r.qualityScore != null
                ? " · " + t("Quality score") + " " + r.qualityScore
                : ""}
            </p>
            {r.outputColumns.map((c) => (
              <div key={c.name}>
                {c.name} · {c.canonicalType} · {c.operations?.join(" / ")}
              </div>
            ))}
          </details>
        ))}
      </details>
      <details>
        <summary>{t("Connect NxtBI")}</summary>
        <p>
          {connection?.connectorKey} · {connection?.catalog || connection?.name}{" "}
          / {schemas}
        </p>
        <p>
          {t(
            "Use the destination server and a read-only account. Select the published schema, not a staging schema.",
          )}
        </p>
        <a href="/data-sources">{t("Connections")}</a>
      </details>
    </section>
  );
}
