import { ListChecks, Workflow, ShieldCheck } from "lucide-react";
import { lazy, Suspense, useState } from "react";
const CleaningCanvas = lazy(() =>
  import("./designers/Canvas").then((m) => ({ default: m.Canvas })),
);
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { useNavigate, Link } from "react-router-dom";
import { api, useJobs, type Job, type GuidedClean, type Review } from "./api";
import { t } from "./i18n";

export function Preparation({
  review,
  importPipeline, importTable, sources,
  path,
  target,
  schema,
  done,
  labels,
  onDirty,
}: {
  review: Review;
  importPipeline?:string; importTable?:string; sources:{id:string;path:string}[];
  path: string;
  target: string;
  schema: string;
  done: () => Promise<void>;
  labels: Record<string, string>;
  onDirty: (dirty: boolean) => void;
}) {
  const choices = review.choices ?? [];
  const [selected, set] = useState(() =>
    choices.map((c) => c.approved || (c.safe && !c.declined)),
  );
  const [edited, markEdited] = useState(false);
  const [visual, showVisual] = useState(false);
  const tables = [
    ...new Set([
      ...choices.map((c) => c.entityId),
      ...Object.keys(review.editableText ?? {}).filter(
        (k) => review.editableText![k].length,
      ),
    ]),
  ];
  const [scope, setScope] = useState(tables[0]);
  const [cleaning, update] = useState(review.cleaning ?? {});
  const ops = cleaning[scope] ?? [];
  const manual = Object.values(cleaning).flat();
  const fields = review.editableText?.[scope] ?? [];
  const actions = ["Trim", "Upper", "Lower", "Title", "Replace"];
  type Snapshot = { selected: boolean[]; cleaning: typeof cleaning };
  type Sample = {
    columns: string[];
    rows: Record<string, unknown>[];
    rejected: number;
    masked: unknown;
  };
  const preview = useMutation({
    mutationFn: (key: string) =>
      api<{ before: Sample; after: Sample; comparison:{sourceRows:number;onlyBefore:number;onlyAfter:number;columnChanges:string[]} }>(
        path + "/preparation/" + key + "/preview",
        "POST",
        { revision: review.revision, target, schema, selected: [] },
      ),
  });
  const [focus, setFocus] = useState("");
  const [past, history] = useState<Snapshot[]>([]);
  const [future, redo] = useState<Snapshot[]>([]);
  function change(next: boolean[], direction = 0, nextOps = cleaning) {
    if (save.isPending) return;
    preview.reset();
    const snapshot = { selected, cleaning };
    update(nextOps);
    history(direction < 0 ? past.slice(0, -1) : [...past.slice(-49), snapshot]);
    redo(
      direction < 0
        ? [...future, snapshot]
        : direction > 0
          ? future.slice(0, -1)
          : [],
    );
    set(next);
    markEdited(true);
    onDirty(true);
  }
  const save = useMutation({
    mutationFn: async () => {
      await api(path + "/preparation", "PUT", {
        revision: review.revision,
        target,
        schema,
        cleaning,
        selected: choices.filter((_, i) => selected[i]),
      });
      await done();
      onDirty(false);
    },
  });
  const transfer=useMutation({
    mutationFn:async()=>{
      const {design,kinds}=await api<import("./designers/pipelineGraph").Document>("/designer/pipelines/"+importPipeline);
      const matches=sources.filter(x=>x.path===design.source.objectPath);
      const load=review.loads.find(l=>l.table===importTable&&l.source===design.source.objectPath);
      if(matches.length!==1||!load||design.target.table!==importTable||design.branches.length||
         design.steps.some(s=>kinds.find(k=>k.value===s.kind)?.name!=="Clean"))
        throw Error(t("Only single-table cleaning pipelines can be copied. Review other operations in the designer."));
      const key=matches[0].id;
      const incoming=design.steps.flatMap((s):GuidedClean[]=>{
        const letter=["","Upper","Lower","Title"][Number(s.case??0)];
        // StepEngine applies each column's trim, replacement and case conversion in this order.
        const operations=[s.trim?"Trim":"",s.find?"Replace":"",letter].filter(Boolean);
        if(!s.columns?.length||!operations.length||!Array.isArray(s.cleanOptions)||s.cleanOptions.length||letter===undefined)
          throw Error(t("Keep advanced cleaning options in the pipeline designer."));
        return s.columns.flatMap((name,i)=>{
          const column=load.columns.find(c=>c.target===name);
          if(!column||!review.editableText?.[key]?.includes(column.source))
            throw Error(t("Only descriptive text fields can be copied into review."));
          return operations.map((operation,j)=>({
            id:i===0&&j===0?s.id:crypto.randomUUID(),source:column.source,enabled:s.enabled,operation,
            ...(operation==="Replace"?{find:String(s.find),replacement:String(s.replaceWith??"")}:{})
          }));
        });
      });
      if(!incoming.length&&!cleaning[key]?.length)throw Error(t("No saved cleaning steps."));
      setScope(key);
      change(choices.map((c,i)=>c.entityId===key&&c.action==="Trim"&&incoming.some(x=>x.source===c.source&&x.operation==="Trim")?false:selected[i]),0,{...cleaning,[key]:incoming});
      showVisual(true);
    }
  });
  const graph=useQuery({
    queryKey:["review-pipeline",importPipeline],
    enabled:!!importPipeline,
    queryFn:()=>api<import("./designers/pipelineGraph").Document>("/designer/pipelines/"+importPipeline),
  });
  const candidate=graph.data?.design;
  const matches=sources.filter(x=>x.path===candidate?.source.objectPath);
  const bind=useMutation({
    mutationFn:async({id,detach}:{id:string;detach:boolean})=>{
      await api(path+"/graph/"+id,"PUT",{revision:review.revision,target,schema,
        pipelineId:detach?null:importPipeline,version:detach?0:candidate?.currentVersion});
      await done();
    },
  });
  const linked=Object.entries(review.graphBindings??{});
  const graphPanel=(importPipeline||linked.length>0)&&<div id="saved-graph" className="panel">
    {linked.map(([id,p])=><div key={id}>
      <strong>{labels[id]} · {t("Linked pipeline")} v{p.version}</strong>
      <p>{[...(review.branchOutputs?.[id]??[])].join(" · ")}</p>
      <button type="button" disabled={edited||bind.isPending} onClick={()=>bind.mutate({id,detach:true})}>{t("Detach from next publication")}</button>
    </div>)}
    {candidate&&matches.length!==1&&<p role="alert">{t("Select a pipeline with one matching source table.")}</p>}
    {candidate&&matches.length===1&&<details open={!linked.some(([,p])=>p.pipelineId===importPipeline && p.version===candidate.currentVersion)}>
      <summary>{t("Review saved graph")} · {importTable} · v{candidate.currentVersion}</summary>
      <p>{t("Review this version before publishing. Later designer saves require another approval.")}</p>
      {[{name:importTable,steps:candidate.steps},...candidate.branches.filter(b=>b.enabled).map(b=>({name:b.target.table,steps:b.steps}))].map((lane,i)=>
        <p key={i}><strong>{lane.name}</strong> · {lane.steps.filter(s=>s.enabled).map(s=>s.name).join(" → ")||t("Column mapping")}</p>)}
      <button type="button" disabled={edited||bind.isPending||save.isPending}
        onClick={()=>bind.mutate({id:matches[0].id,detach:false})}>{t("Link this version for review")}</button>
    </details>}
    {(bind.error||graph.error)&&<p role="alert">{(bind.error??graph.error)?.message}</p>}
  </div>;
  if (!tables.length) return graphPanel||null;
  const write = (next: GuidedClean[]) =>
    change(selected, 0, { ...cleaning, [scope]: next });
  const active = ops.find((o) => o.id === focus);
  function patch(op: GuidedClean, delta: Partial<GuidedClean>) {
    write(ops.map((o) => (o.id === op.id ? { ...o, ...delta } : o)));
  }
  function add(index: number, after?: string) {
    if (!fields.length || !actions[index]) return;
    const op = {
      id: crypto.randomUUID(),
      source: fields[0],
      operation: actions[index],
      enabled: true,
      find: "",
      replacement: "",
    };
    const next = [...ops],
      pos = ops.findIndex((x) => x.id === after);
    next.splice(
      pos >= 0 ? pos + 1 : after === "source" ? 0 : next.length,
      0,
      op,
    );
    write(next);
    setFocus(op.id);
  }
  function move(node: string, to: number) {
    const from = ops.findIndex((o) => o.id === node);
    if (from < 0 || to < 0 || to >= ops.length || to === from) return;
    const next = [...ops];
    next.splice(to, 0, ...next.splice(from, 1));
    write(next);
  }
  const scoped = choices.flatMap((c, i) => (c.entityId === scope ? [i] : []));
  const id = (i: number) =>
    JSON.stringify([scope, choices[i].source, choices[i].action]);
  const cards = [
    { id: "source", title: labels[scope], detail: t("Source"), kind: "source" },
    ...scoped
      .filter((i) => selected[i])
      .map((i) => ({
        id: id(i),
        title: choices[i].source,
        detail:
          t(choices[i].action) +
          " · " +
          choices[i].affected +
          " / " +
          choices[i].checked,
        kind: "step",
      })),
    ...ops
      .filter((o) => o.enabled)
      .map((o) => ({
        id: o.id,
        title: t(o.operation),
        detail: o.source,
        kind: "step",
      })),
    {
      id: "target",
      title: schema || t("Destination"),
      detail: t("Destination"),
      kind: "target",
    },
  ];
  const links = cards
    .slice(1)
    .map((card, i) => ({
      id: "to" + card.id,
      source: cards[i].id,
      target: card.id,
    }));
  return (
    <section className="prep">
      {graphPanel}
      {importPipeline&&<div>
        <button type="button" disabled={transfer.isPending||save.isPending||edited} onClick={()=>transfer.mutate()}>
          {t("Copy saved cleaning into review")} · {importTable}
        </button>
        <p>{t("Replaces the manual cleaning list for this table. Check the order and save before publishing. Other pipeline settings stay separate.")}</p>
        {transfer.error&&<p role="alert">{transfer.error.message}</p>}
      </div>}
      <b>
        <ListChecks size={17} aria-hidden="true" /> {t("Suggested improvements")} ·{" "}
        {selected.filter(Boolean).length +
          manual.filter((o) => o.enabled).length}{" "}
        / {choices.length + manual.length}
      </b>
      <div>
        <button
          type="button"
          disabled={save.isPending}
          onClick={() => change(choices.map((c, i) => c.safe || selected[i]))}
        >
          <ShieldCheck size={16} aria-hidden="true" /> {t("Select all safe")}
        </button>
        <button
          type="button"
          disabled={save.isPending}
          onClick={() =>
            change(
              choices.map(() => false),
              0,
              Object.fromEntries(
                Object.entries(cleaning).map(([k, v]) => [
                  k,
                  v.map((o) => ({ ...o, enabled: false })),
                ]),
              ),
            )
          }
        >
          {t("Clear optional")}
        </button>
      </div>
      <button
        type="button"
        aria-expanded={visual}
        onClick={() => showVisual(!visual)}
      >
        <Workflow size={16} aria-hidden="true" /> {t(visual ? "Return to checklist" : "Open in Visual Editor")}
      </button>
      <button
        type="button"
        disabled={!past.length || save.isPending}
        onClick={() => change(past.at(-1)!.selected, -1, past.at(-1)!.cleaning)}
      >
        {t("Undo")}
      </button>
      <button
        type="button"
        disabled={!future.length || save.isPending}
        onClick={() =>
          change(future.at(-1)!.selected, 1, future.at(-1)!.cleaning)
        }
      >
        {t("Redo")}
      </button>
      {visual && (
        <>
          <select
            aria-label={t("Table")}
            value={scope}
            onChange={(e) => {
              preview.reset();
              setScope(e.target.value);
              setFocus("");
            }}
          >
            {tables.map((k) => (
              <option key={k} value={k}>
                {labels[k]}
              </option>
            ))}
          </select>
          <div className="toolbar">
            {fields.length > 0 &&
              actions.map((name, i) => (
                <button
                  key={name}
                  type="button"
                  draggable
                  disabled={save.isPending}
                  onDragStart={(e) =>
                    e.dataTransfer.setData(
                      "application/x-daxora-step",
                      String(i),
                    )
                  }
                  onClick={() => add(i, focus)}
                >
                  + {t(name)}
                </button>
              ))}
          </div>
          <Suspense fallback={<p>{t("Loading")}</p>}>
            <CleaningCanvas
              key={scope + ":" + cards.length}
              cards={cards}
              links={links}
              selected={focus}
              onSelect={setFocus}
              onDropStep={add}
              onConnect={({ source, target }) => {
                const a = ops.findIndex((o) => o.id === source),
                  b = ops.findIndex((o) => o.id === target);
                if (source === "source") move(target, 0);
                else if (target === "target") move(source, ops.length - 1);
                else if (a >= 0 && b >= 0 && a !== b)
                  move(target, a + (b < a ? 0 : 1));
              }}
            />
          </Suspense>
        </>
      )}
      {Object.entries(cleaning).flatMap(([key, list]) =>
        visual && scope !== key
          ? []
          : list.map((o, i) => (
              <div className="toolbar" key={o.id}>
                <label>
                  <input
                    type="checkbox"
                    disabled={save.isPending}
                    checked={o.enabled}
                    onChange={() =>
                      change(selected, 0, {
                        ...cleaning,
                        [key]: list.map((x) =>
                          x.id === o.id ? { ...x, enabled: !x.enabled } : x,
                        ),
                      })
                    }
                  />
                  {labels[key]} · {o.source} · {t(o.operation)}
                </label>
                <button
                  type="button"
                  onClick={() => {
                    preview.reset();
                    setScope(key);
                    showVisual(true);
                    setFocus(o.id);
                  }}
                >
                  {t("Edit")}
                </button>
                {visual && (
                  <>
                    <button
                      type="button"
                      onClick={() => {
                        const copy = { ...o, id: crypto.randomUUID() };
                        write([
                          ...ops.slice(0, i + 1),
                          copy,
                          ...ops.slice(i + 1),
                        ]);
                        setFocus(copy.id);
                      }}
                    >
                      {t("Duplicate")}
                    </button>
                    <button
                      type="button"
                      disabled={!i}
                      onClick={() => move(o.id, i - 1)}
                    >
                      {t("Move up")}
                    </button>
                    <button
                      type="button"
                      disabled={i === list.length - 1}
                      onClick={() => move(o.id, i + 1)}
                    >
                      {t("Move down")}
                    </button>
                    <button
                      type="button"
                      onClick={() => write(ops.filter((x) => x.id !== o.id))}
                    >
                      {t("Remove")}
                    </button>
                  </>
                )}
              </div>
            )),
      )}
      {visual && active && (
        <fieldset disabled={save.isPending}>
          <legend>{t("Edit")}</legend>
          <select
            aria-label={t("Column")}
            value={active.source}
            onChange={(e) => patch(active, { source: e.target.value })}
          >
            {fields.map((n) => (
              <option key={n}>{n}</option>
            ))}
          </select>
          <select
            aria-label={t("Operation")}
            value={active.operation}
            onChange={(e) => patch(active, { operation: e.target.value })}
          >
            {actions.map((n) => (
              <option key={n} value={n}>
                {t(n)}
              </option>
            ))}
          </select>
          {active.operation === "Replace" && (
            <>
              <label>
                {t("Find")}
                <input
                  value={active.find ?? ""}
                  onChange={(e) => patch(active, { find: e.target.value })}
                />
              </label>
              <label>
                {t("Replace with")}
                <input
                  value={active.replacement ?? ""}
                  onChange={(e) =>
                    patch(active, { replacement: e.target.value })
                  }
                />
              </label>
            </>
          )}
        </fieldset>
      )}
      {visual && (
        <>
          <button
            type="button"
            disabled={edited || preview.isPending || save.isPending}
            onClick={() => preview.mutate(scope)}
          >
            {t("Preview saved changes")}
          </button>
          {edited && <p role="status">{t("Draft changes. Save to preview this version.")}</p>}
          {!edited && preview.error && <p role="alert">{preview.error.message}</p>}
          {preview.data && preview.variables === scope && !edited && (
            <div style={{ overflow: "auto" }}>
              <p>
                {t("One source sample")} · {preview.data.comparison.sourceRows} {t("rows")} · {preview.data.comparison.onlyBefore} {t("only before")} · {preview.data.comparison.onlyAfter} {t("only after")}
              </p>
              {preview.data.comparison.columnChanges.map(note=><p key={note}>{note}</p>)}
              {Object.entries({before:preview.data.before,after:preview.data.after}).map(([label, sample]) => (
                <table key={label}>
                  <caption>
                    {t(label)} · {sample.rejected} {t("rejected")}
                  </caption>
                  <thead>
                    <tr>
                      {sample.columns.map((c) => (
                        <th key={c}>{c}</th>
                      ))}
                    </tr>
                  </thead>
                  <tbody>
                    {sample.rows.map((r, i) => (
                      <tr key={i}>
                        {sample.columns.map((c, j) => (
                          <td style={{ whiteSpace: "pre" }} key={c}>
                            {String((Array.isArray(r) ? r[j] : r[c]) ?? "NULL")}
                          </td>
                        ))}
                      </tr>
                    ))}
                  </tbody>
                </table>
              ))}
            </div>
          )}
        </>
      )}
      {!!choices.length && !visual && <details className="review-evidence">
        <summary>{t("Why these changes?")} · {choices.filter(c=>!c.safe).length} {t("need review")}</summary>
        <ul>{choices.map(c=><li key={JSON.stringify([c.entityId,c.source,c.action])}>
          <strong>{labels[c.entityId]}.{c.source}</strong> · {c.affected.toLocaleString()} / {c.checked.toLocaleString()} {t("rows")}
          <p>{t(c.action==="Trim"
            ? "Outer spaces were found. Trimming helps equivalent labels group together. Keep spacing if it carries meaning."
            : c.action==="Date"
            ? "The checked values match ISO dates. Confirm the calendar meaning before enabling date filters."
            : "The checked values fit whole numbers. Keep text for codes and identifiers to preserve leading zeros.")}</p>
          <small>{t(c.safe ? "Eligible for safe selection" : "Requires individual approval")}</small>
        </li>)}</ul>
      </details>}
      {choices.map((c, i) =>
        visual && c.entityId !== scope ? null : (
          <label
            key={JSON.stringify([c.entityId,c.source,c.action])}
            style={
              visual && focus === id(i)
                ? { outline: "2px solid currentColor" }
                : undefined
            }
          >
            <input
              disabled={save.isPending}
              type="checkbox"
              checked={selected[i]}
              onChange={(e) =>
                change(selected.map((v, k) => (i === k ? e.target.checked : v)))
              }
            />
            <span>
              <b>
                {labels[c.entityId]}.{c.source}
              </b>{" "}
              ·{" "}
              {t(
                c.action === "Trim"
                  ? "Trim surrounding spaces"
                  : c.action === "Date"
                    ? "Standardize ISO date"
                    : "Convert to whole number",
              )}{" "}
              · {c.affected} / {c.checked} {t("rows")}
            </span>
            <small
              title={t(
                c.safe
                  ? "Padding measured on descriptive text. Keys are excluded."
                  : "All non-null values matched. Confirm that this is not an identifier.",
              )}
            >
              {t(
                selected[i] !== c.approved
                  ? c.safe && selected[i] ? "Safe · selected" : "Unsaved"
                  : c.approved
                    ? "Approved for next run"
                    : c.safe
                      ? "Safe"
                      : "Review required",
              )}
            </small>
          </label>
        ),
      )}
      <p>
        {t(
          "Apply the selected changes or leave fields unchecked to keep their values.",
        )}
      </p>
      <button
        disabled={
          save.isPending ||
          (!edited && !choices.some((c, i) => c.approved !== selected[i]))
        }
        onClick={() => save.mutate()}
      >
        {t("Apply selected improvements")}
      </button>
      {edited && <button type="button" disabled={save.isPending} onClick={()=>{
        update(review.cleaning??{});set(choices.map(c=>c.approved));history([]);redo([]);markEdited(false);onDirty(false);preview.reset();setFocus("");
      }}>{t("Discard changes")}</button>}
      {save.error && <p role="alert">{save.error.message}</p>}
    </section>
  );
}
const options = [
  ["Manual", ""],
  ["Every 15 minutes", "*/15 * * * *"],
  ["Hourly", "0 * * * *"],
  ["Daily", "0 2 * * *"],
  ["Weekly", "0 2 * * 1"],
  ["Monthly", "0 2 1 * *"],
  ["Custom", "custom"],
];
export function WarehouseClock({ job }: { job: Job }) {
  const base = "/publications/" + job.id;
  const cache = useQueryClient(),
    nav = useNavigate(),
    jobs = useJobs();
  const [mode, choose] = useState(
    options.find(([, v]) => v === (job.refreshCron || ""))?.[1] ?? "custom",
  );
  const [historyHours, setHistoryHours] = useState(job.historyHours ?? 0);
  const [custom, change] = useState(job.refreshCron ?? "");
  const cron = mode === "custom" ? custom.trim() : mode;
  const action = useMutation({
    mutationFn: async (run: boolean) => {
      const j = run
        ? await api<Job>(base + "/refresh", "POST")
        : await api<Job>(base + "/schedule", "PUT", { cron: cron || null, historyHours });
      await cache.invalidateQueries({ queryKey: ["jobs"] });
      if (run) nav("/job/" + j.id);
    },
  });
  const child = jobs.data?.find((x) => x.previousPublicationId === job.id);
  if (child && ["Succeeded", "Queued", "Running"].includes(child.status))
    return (
      <Link to={"/job/" + child.id}>
        {t("Open warehouse refresh")} · {t(child.status)}
      </Link>
    );
  return (
    <details>
      <summary>
        {t("Warehouse refresh")} ·{" "}
        {job.refreshDue
          ? new Date(job.refreshDue).toLocaleString()
          : t("Manual")}
      </summary>
      {child?.error && <p role="alert">{child.error}</p>}
      <div className="ux-actions">
        <label>
          {t("Frequency")}{" "}
          <select value={mode} onChange={(e) => choose(e.target.value)}>
            {options.map(([k, v]) => (
              <option key={k} value={v}>
                {t(k)}
              </option>
            ))}
          </select>
        </label>
        {mode === "custom" && (
          <label>
            {t("Cron in UTC")}{" "}
            <input value={custom} onChange={(e) => change(e.target.value)} />
          </label>
        )}
        <span>{mode === "custom" ? "" : mode ? cron + " UTC" : ""}</span>
        {mode && <details>
          <summary>{t("Historical verification")} · {historyHours ? historyHours+" "+t("hours") : t("Every refresh")}</summary>
          {job.historyDue && <p>{t("Next complete check on or after")} {new Date(job.historyDue).toLocaleString()}</p>}
          <label>{t("Check all PostgreSQL keys")}
            <select value={historyHours} onChange={e=>setHistoryHours(Number(e.target.value))}>
              <option value={0}>{t("Every refresh")}</option>
              <option value={1}>{t("Hourly")}</option>
              <option value={24}>{t("Daily")}</option>
              <option value={168}>{t("Weekly")}</option>
            </select>
          </label>
          {historyHours>0 && <p role="alert">{t("Between complete checks, only newer markers are read. Deletions, tied timestamps and older corrections can be delayed until the next complete check.")}</p>}
        </details>}
        <button
          disabled={action.isPending || (mode === "custom" && !cron)}
          onClick={() => action.mutate(false)}
        >
          {t("Save warehouse refresh")}
        </button>
        <button title={t("Run a complete check now without changing the saved schedule.")} disabled={action.isPending} onClick={() => action.mutate(true)}>
          {t("Refresh now")}
        </button>
      </div>
      {action.isPending && <p role="status">{t("Submitting request…")}</p>}
      {action.isSuccess && !action.variables && <p role="status">{t("Refresh settings saved")}</p>}
      {action.error && <p role="alert">{action.error.message}</p>}
    </details>
  );
}
