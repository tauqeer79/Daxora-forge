import { PagedTable } from "../PagedTable";
import { PipelineLoadPolicy } from "../modules/PipelineLoadPolicy";
import { PipelineContractPanel } from "../modules/PipelineContractPanel";
import { RuntimeOptions } from "./RuntimeOptions";
import { MappingDetails } from "./MappingDetails";
import { t } from "../i18n";
import { Diagnostics } from "./Diagnostics";
import { PipelinePolicies } from "./PipelinePolicies";
import { Workflow } from "lucide-react";
import { FromTo } from "./FromTo";
import { useCopilotPage } from "../CopilotContext";
import { StepGroupsTool } from "./StepGroupsTool";
import { OtherSourceEditor } from "./OtherSourceEditor";
import { StepFields } from "./StepFields";
import { VersionTools } from "./VersionTools";
import { useEffect, useMemo, useRef, useState } from "react";
import { useQuery, useQueryClient } from "@tanstack/react-query";
import { api } from "../api";
import { Canvas } from "./Canvas";
import {
  locate,
  downstream,
  reconnect,
  outputId,
  pipelineGraph,
  type Step,
  type Design,
  type Document,
} from "./pipelineGraph";

type Preview = {
  stats?: { step: string; input: number; output: number; rejected: number }[];
  columns: string[];
  rows: unknown[][];
  sourceRowsRead: number;
  rejected: number;
  masked: string[];
};
type TrimSample = Pick<Preview, "columns" | "rows" | "masked"> & {
  before: unknown[][];
  sourceRows: number;
  beforeRejected: number;
  afterRejected: number;
};
function TrimComparison({ sample }: { sample: TrimSample }) {
  const paired = sample.beforeRejected === 0 && sample.afterRejected === 0 &&
    sample.rows.length === sample.sourceRows && sample.before.length === sample.sourceRows;
  const changed = paired ? sample.rows.filter((row, i) =>
    row.some((cell, j) => cell !== sample.before[i][j])).length : null;
  return <>
    <p>{sample.sourceRows} {t("source rows read")} · {t("Mapping only, before pipeline steps")}</p>
    {changed !== null && <p>{changed} {t("rows with visible changes")}</p>}
    {sample.masked.length > 0 && <p>{t("Masked columns")}: {sample.masked.join(", ")}</p>}
    {([["Before trim", sample.before, sample.beforeRejected], ["After trim", sample.rows, sample.afterRejected]] as const)
      .map(([label, rows, rejected]) => <div className="designer-table" key={label}>
        <PagedTable className="data">
          <caption>{t(label)} · {rejected} {t("rejected")}</caption>
          <thead><tr>{sample.columns.map(c => <th key={c}>{c}</th>)}</tr></thead>
          <tbody>{rows.map((row, i) => <tr key={i}>{row.map((cell, j) =>
            <td key={j} style={{whiteSpace:"pre-wrap"}}>{cell == null ? "NULL" : JSON.stringify(cell)}</td>
          )}</tr>)}</tbody>
        </PagedTable>
      </div>)}
  </>;
}
type History = {
  versions: {
    version: number;
    sha256: string;
    createdAt: string;
    createdBy: string;
    sizeBytes: number;
  }[];
  runs: {
    id: string;
    version: number;
    status: string;
    queuedAt: string;
    rowsWritten: number;
  }[];
};
function StepOptions({
  step,
  onApply,
  editable,
}: {
  step: Step;
  onApply: (s: Step) => void;
  editable: boolean;
}) {
  const [raw, write] = useState("");
  const [problem, error] = useState("");
  useEffect(() => {
    write(JSON.stringify(step, null, 2));
    error("");
  }, [step]);
  return (
    <details>
      <summary>{t("All transformation settings")}</summary>
      <textarea
        className="designer-code"
        aria-label={t("Transformation settings JSON")}
        value={raw}
        readOnly={!editable}
        onChange={(e) => write(e.target.value)}
      />
      {editable && (
        <button
          onClick={() => {
            try {
              const value = JSON.parse(raw);
              if (
                !value ||
                typeof value !== "object" ||
                Array.isArray(value) ||
                value.id !== step.id ||
                value.kind !== step.kind
              )
                throw Error("The step identifier and type must match.");
              onApply(value);
              error("");
            } catch (e) {
              error(String(e));
            }
          }}
        >
          {t("Apply settings")}{" "}
        </button>
      )}
      {problem && <p role="alert">{problem}</p>}
    </details>
  );
}
export function PipelineDesigner({ id }: { id: string }) {
  const path = "/designer/pipelines/" + id;
  const query = useQuery({
    queryKey: ["designer-pipeline", id],
    queryFn: () => api<Document>(path),
    refetchOnWindowFocus: false,
  });
  if (query.error) return <p role="alert">{query.error.message}</p>;
  if (!query.data) return <p role="status">{t("Loading pipeline…")}</p>;
  return <Editor key={id} doc={query.data} path={path} />;
}
export function Editor({
  doc,
  path,
  creating = false,
}: {
  doc: Document;
  path: string;
  creating?: boolean;
}) {
  const cache=useQueryClient();
  const [design, set] = useState(doc.design),
    [base, baseline] = useState(doc.design);
  const [undo, past] = useState<Design[]>([]),
    [redo, future] = useState<Design[]>([]);
  const [selected, select] = useState(() => {
      const step = new URLSearchParams(location.search).get("step");
      return step && locate(doc.design, step) ? step : "source";
    }),
    [kind, choose] = useState(doc.kinds[0]?.value ?? 0);
  const [busy, working] = useState(false),
    [message, notify] = useState(""),
    [problem, fail] = useState("");
  const [toolSearch,setToolSearch]=useState("");
  const [preview, showPreview] = useState<Preview>(),
    [history, showHistory] = useState<History>();
  const [trimSample, setTrimSample] = useState<TrimSample>();
  useEffect(() => { setTrimSample(undefined); }, [selected, design, path]);
  const [values, params] = useState<Record<string, string>>({});
  const dirty = base !== design,
    editable = doc.canEdit && !busy;
  const graph = useMemo(
    () => pipelineGraph(design, doc.kinds),
    [design, doc.kinds],
  );
  const impact = useMemo(() => downstream(graph, selected), [graph, selected]);
  const stepInfo = locate(design, selected),
    step = stepInfo?.steps[stepInfo.index];
  const lane =
    stepInfo?.lane ??
    design.branches.find(
      (b) => selected === "lane:" + b.id || selected === outputId(b.id),
    );
  const target = lane?.target ?? design.target;
  const [instruction, instruct] = useState("");
  const [draft, propose] = useState<{
    steps: Step[];
    explanation: string;
    problems: string[];
    position: number;
    origin: Design;
  }>();
  async function draftSteps(text: string) {
    if (!editable || creating || lane)
      throw new Error(
        "Select the saved pipeline main line to request a step draft.",
      );
    if (!text.trim()) throw new Error("Describe the requested transformation.");
    const position = stepInfo ? stepInfo.index + 1 : design.steps.length;
    const result = await api<{
      steps: Step[];
      explanation: string;
      problems: string[];
    }>(path + "/draft-steps", "POST", {
      design,
      index: position,
      instruction: text,
    });
    propose({ ...result, position, origin: design });
    return result.steps.length
      ? "Step draft is ready for review in the pipeline designer."
      : result.explanation;
  }
  useCopilotPage(
    {
      route: location.pathname,
      pipelineId: creating ? null : design.id,
      pipelineName: design.name,
      columns: design.columns.filter((c) => c.include).map((c) => c.targetName),
      canEditPipeline: editable && !creating && !lane,
      datasetConnection: design.source.connectionId,
      datasetPath: design.source.objectPath,
    },
    { action: draftSteps },
  );
  function edit(update: (d: Design) => void) {
    const copy = structuredClone(design);
    update(copy);
    past([...undo.slice(-29), design]);
    future([]);
    set(copy);
    showPreview(undefined);
    notify("");
    fail("");
  }
  async function action(run: () => Promise<void>) {
    working(true);
    fail("");
    notify("");
    try {
      await run();
    } catch (e) {
      fail(e instanceof Error ? e.message : String(e));
    } finally {
      working(false);
    }
  }
  function updateStep(update: (s: Step) => void) {
    edit((d) => {
      const found = locate(d, selected);
      if (found) update(found.steps[found.index]);
    });
  }
  function move(delta: number) {
    edit((d) => {
      const found = locate(d, selected);
      if (found) {
        const to = found.index + delta;
        if (to >= 0 && to < found.steps.length)
          found.steps.splice(to, 0, ...found.steps.splice(found.index, 1));
      }
    });
  }
  function add(kindToAdd = kind, anchor = selected) {
    const chosen = doc.kinds.find((k) => k.value === kindToAdd);
    if (!editable || !chosen) return;
    const newId = crypto.randomUUID();
    edit((d) => {
      const insertion = locate(d, anchor);
      const line =
        insertion?.lane ??
        d.branches.find(
          (b) => anchor === "lane:" + b.id || anchor === outputId(b.id),
        );
      const steps = line?.steps ?? d.steps;
      const index = insertion
        ? insertion.index + 1
        : anchor === "source" || anchor.startsWith("lane:")
          ? 0
          : steps.length;
      steps.splice(index, 0, {
        ...structuredClone(doc.defaults ?? {}),
        id: newId,
        kind: kindToAdd,
        name: chosen.name,
        ...(chosen.name === "Limit" ? { limit: 1000 } : {}),
        enabled: true,
      });
    });
    select(newId);
  }
  const selectNode = (value: string) => {
    select(value);
    showPreview(undefined);
  };
  const previewKey = useRef({design, selected});
  useEffect(() => { previewKey.current = {design, selected}; showPreview(undefined); }, [design, selected]);
  const savedOnly = creating || dirty || busy;
  const save = () =>
    action(async () => {
      if (creating) {
        const created = await api<{ id: string }>(
          "/designer/pipelines",
          "POST",
          design,
        );
        location.assign("/pipelines/" + created.id);
        return;
      }
      const result = await api<{
        design: Design;
        version: number;
        newVersion: boolean;
      }>(path, "PUT", { revision: base.updatedAt, design });
      set(result.design);
      baseline(result.design);
      void cache.invalidateQueries({queryKey:["designer-pipeline",result.design.id]});
      past([]);
      future([]);
      notify("Saved version " + result.version);
      showHistory(undefined);
    });
  return (
    <div className="designer-page">
      <div className="page-head">
        <div className="ph-title">
          <span className="ph-ico">
            <Workflow size={22} />
          </span>
          <div>
            <h1>{design.name}</h1>
            <p className="muted">
              {t("Pipeline designer · Version")} {design.currentVersion}
              {dirty ? " · Unsaved changes" : ""}
            </p>
          </div>
        </div>
        <div className="page-actions">
          <button
            disabled={!editable || !undo.length}
            onClick={() => {
              set(undo[undo.length - 1]);
              past(undo.slice(0, -1));
              future([...redo, design]);
            }}
          >
            {t("Undo")}{" "}
          </button>
          <button
            disabled={!editable || !redo.length}
            onClick={() => {
              set(redo[redo.length - 1]);
              future(redo.slice(0, -1));
              past([...undo, design]);
            }}
          >
            {t("Redo")}{" "}
          </button>
          <button
            disabled={busy}
            onClick={() =>
              action(async () => {
                const r = await api<{ errors: string[] }>(
                  (creating ? "/designer/pipelines/draft" : path) + "/validate",
                  "POST",
                  design,
                );
                if (r.errors.length) throw Error(r.errors.join(" "));
                notify("Pipeline definition passed compiler validation.");
              })
            }
          >
            {t("Validate")}{" "}
          </button>
          {doc.canEdit && (
            <button
              className="btn primary"
              disabled={(!creating && !dirty) || busy}
              onClick={save}
            >
              {t("Save pipeline")}{" "}
            </button>
          )}
        </div>
      </div>
      {problem && <p role="alert">{problem}</p>}
      {message && <p role="status">{message}</p>}
      <FromTo
        key={
          design.source.connectionId +
          design.source.objectPath +
          (design.source.query ?? "")
        }
        design={design}
        edit={edit}
        doc={doc}
        editable={editable}
      />
      <div className={doc.canEdit?"pipeline-studio":"pipeline-studio readonly"}>
      {doc.canEdit && (
        <div className="pipeline-tools">
          <label>
            {t("Find a transformation")}
            <input type="search" value={toolSearch} onChange={e=>setToolSearch(e.target.value)} />
          </label>
          <div className="pipeline-tool-list">
            {doc.kinds.filter(k=>k.name.toLocaleLowerCase().includes(toolSearch.trim().toLocaleLowerCase())).map(k=>
              <button key={k.value} disabled={!editable} draggable={editable}
                onDragStart={e=>e.dataTransfer.setData("application/x-daxora-step",String(k.value))}
                onClick={()=>{choose(k.value);add(k.value);}}>
                {k.name}
              </button>)}
          </div>
          <label>
            {t("Transformation toolbox")}{" "}
            <select
              value={kind}
              onChange={(e) => choose(Number(e.target.value))}
            >
              {doc.kinds.map((k) => (
                <option key={k.value} value={k.value}>
                  {k.name}
                </option>
              ))}
            </select>
          </label>
          <button
            disabled={!editable}
            draggable={editable}
            onDragStart={(e) => {
              e.dataTransfer.setData("application/x-daxora-step", String(kind));
              e.dataTransfer.effectAllowed = "copy";
            }}
            onClick={() => add()}
          >
            {t("Add transformation")}{" "}
          </button>
          <button
            disabled={!editable}
            onClick={() => {
              const id = crypto.randomUUID();
              edit((d) => {
                const from = d.branches.find((b) => b.id === lane?.id);
                const parentSteps = from?.steps ?? d.steps;
                const afterStep =
                  step?.id ??
                  (selected.startsWith("out:")
                    ? parentSteps.at(-1)?.id
                    : undefined);
                const target = structuredClone(from?.target ?? d.target);
                target.table = "";
                d.branches.push({
                  id,
                  name: "Branch " + (d.branches.length + 1),
                  fromBranch: from?.id ?? null,
                  afterStep: afterStep ?? null,
                  steps: [],
                  enabled: false,
                  target,
                });
              });
              select("lane:" + id);
            }}
          >
            {t("Add branch here")}{" "}
          </button>{" "}
        </div>
      )}
      <Canvas
        storageKey={
          creating ? undefined : "daxora.designer.layout.pipeline." + design.id
        }
        {...graph}
        selected={selected}
        onSelect={selectNode}
        onDropStep={
          editable ? (type, node) => add(type, node ?? selected) : undefined
        }
        onConnect={
          editable
            ? (c) => {
                if (!c.source || !c.target) return;
                try {
                  edit(d => reconnect(d,doc.kinds,c.source!,c.target!));
                  select(c.target);
                } catch (error) {
                  fail(error instanceof Error ? error.message : String(error));
                }
              }
            : undefined
        }
      />
      <section className="panel pipeline-inspector">
        <h2>
          {graph.cards.find((c) => c.id === selected)?.title ?? "Configuration"}
        </h2>
        {impact.length > 0 && <details>
          <summary>{t("Downstream dependencies")} · {impact.length}</summary>
          <p>{t("Draft connections, including disabled paths. Preview to inspect sample counts.")}</p>
          <ul>{impact.map(c => <li key={c.id}><button type="button" onClick={() => selectNode(c.id)}>
            {c.kind} · {c.title} {c.detail === "Disabled" ? t("Disabled") : ""}
          </button></li>)}</ul>
        </details>}
        {lane && selected === "lane:" + lane.id && (
          <div className="designer-fields">
            <label>
              {t("Branch name")}{" "}
              <input
                disabled={!editable}
                value={lane.name}
                onChange={(e) =>
                  edit((d) => {
                    d.branches.find((b) => b.id === lane.id)!.name =
                      e.target.value;
                  })
                }
              />
            </label>
            <label>
              {t("Enable branch")}{" "}
              <input
                type="checkbox"
                disabled={!editable}
                checked={lane.enabled}
                onChange={(e) =>
                  edit((d) => {
                    d.branches.find((b) => b.id === lane.id)!.enabled =
                      e.target.checked;
                  })
                }
              />
            </label>
            <button onClick={() => select(outputId(lane.id))}>
              {t("Configure branch destination")}{" "}
            </button>
            {editable && (
              <button
                onClick={() => {
                  const used =
                    design.branches.some((b) => b.fromBranch === lane.id) ||
                    [
                      design.steps,
                      ...design.branches
                        .filter((b) => b.id !== lane.id)
                        .map((b) => b.steps),
                    ].some((steps) =>
                      steps.some((s) => s.other?.branchId === lane.id),
                    );
                  if (used) {
                    fail("Remove the dependent branch or lookup first.");
                    return;
                  }
                  edit((d) => {
                    d.branches = d.branches.filter((b) => b.id !== lane.id);
                  });
                  select("source");
                }}
              >
                {t("Remove branch")}{" "}
              </button>
            )}
          </div>
        )}{" "}
        {selected === "source" && (
          <>
            <div className="designer-fields">
              <label>
                {t("Load mode")}{" "}
                <select
                  value={design.loadMode}
                  disabled={!editable}
                  onChange={(e) =>
                    edit((d) => {
                      d.loadMode = Number(e.target.value);
                      if (doc.loadModes[d.loadMode] !== "Incremental") d.lookbackMinutes = 0;
                    })
                  }
                >
                  {doc.loadModes.map((n, i) => (
                    <option key={n} value={i}>
                      {n}
                    </option>
                  ))}
                </select>
              </label>
              <label>
                {t("Watermark column")}{" "}
                <input
                  value={design.watermarkColumn ?? ""}
                  disabled={!editable}
                  onChange={(e) =>
                    edit((d) => {
                      d.watermarkColumn = e.target.value || null;
                    })
                  }
                />
              </label>
              {doc.loadModes[design.loadMode] === "Incremental" && (
                <label title={t("Replay recent timestamp changes by key. Requires Upsert and agent execution. Zero disables replay.")}>
                  {t("Lookback (minutes)")}
                  <input type="number" min={0} max={525600} disabled={!editable}
                    value={design.lookbackMinutes ?? 0}
                    onChange={(e) => edit((d) => { d.lookbackMinutes = Number(e.target.value); })} />
                </label>
              )}
            </div>
            <MappingDetails
              design={design}
              doc={doc}
              edit={edit}
              editable={editable}
            />
            <div className="designer-table">
              <PagedTable className="data">
                <thead>
                  <tr>
                    <th>{t("Source")}</th>
                    <th>{t("Physical type")}</th>
                    <th>{t("Destination")}</th>
                    <th>{t("Include")}</th>
                    <th>{t("Key")}</th>
                  </tr>
                </thead>
                <tbody>
                  {design.columns.map((c, i) => (
                    <tr key={i}>
                      <td>{c.sourceName}</td>
                      <td>{c.sourceType}</td>
                      <td>
                        <input
                          aria-label={"Destination name for " + c.sourceName}
                          value={c.targetName}
                          disabled={!editable}
                          onChange={(e) =>
                            edit((d) => {
                              d.columns[i].targetName = e.target.value;
                            })
                          }
                        />
                      </td>
                      {(["include", "isKey"] as const).map((k) => (
                        <td key={k}>
                          <input
                            type="checkbox"
                            aria-label={k + " " + c.sourceName}
                            checked={c[k]}
                            disabled={!editable}
                            onChange={(e) =>
                              edit((d) => {
                                d.columns[i][k] = e.target.checked;
                              })
                            }
                          />
                        </td>
                      ))}
                    </tr>
                  ))}
                </tbody>
              </PagedTable>
            </div>
          </>
        )}
        {step && (
          <>
            <div className="designer-fields">
              <label>
                {t("Step name")}{" "}
                <input
                  value={step.name}
                  disabled={!editable}
                  onChange={(e) =>
                    updateStep((s) => {
                      s.name = e.target.value;
                    })
                  }
                />
              </label>
              <label>
                {t("Enabled")}{" "}
                <input
                  type="checkbox"
                  checked={step.enabled}
                  disabled={!editable}
                  onChange={(e) =>
                    updateStep((s) => {
                      s.enabled = e.target.checked;
                    })
                  }
                />
              </label>
            </div>
            <StepFields
              step={step}
              kind={doc.kinds.find((k) => k.value === step.kind)?.name ?? ""}
              options={doc.options ?? {}}
              available={design.columns
                .filter((c) => c.include)
                .map((c) => c.targetName)}
              editable={editable}
              change={updateStep}
            />
            {["Lookup", "Union"].includes(
              doc.kinds.find((k) => k.value === step.kind)?.name ?? "",
            ) && (
              <OtherSourceEditor
                key={step.id}
                step={step}
                lanes={design.branches}
                laneId={lane?.id}
                change={updateStep}
                editable={editable}
              />
            )}
            <StepOptions
              step={step}
              editable={editable}
              onApply={(s) =>
                edit((d) => {
                  const loc = locate(d, selected)!;
                  loc.steps[loc.index] = s;
                })
              }
            />
            {editable && (
              <div className="toolbar">
                <button
                  disabled={stepInfo?.index === 0}
                  onClick={() => move(-1)}
                >
                  {t("Move earlier")}{" "}
                </button>
                <button
                  disabled={
                    stepInfo?.index === (stepInfo?.steps.length ?? 0) - 1
                  }
                  onClick={() => move(1)}
                >
                  {t("Move later")}{" "}
                </button>
                <button
                  onClick={() => {
                    if (design.branches.some((b) => b.afterStep === selected)) {
                      fail(
                        "Move or remove the dependent branch before deleting this step.",
                      );
                      return;
                    }
                    edit((d) => {
                      const loc = locate(d, selected)!;
                      loc.steps.splice(loc.index, 1);
                    });
                    select("source");
                  }}
                >
                  {t("Remove transformation")}{" "}
                </button>
              </div>
            )}
          </>
        )}
        {selected.startsWith("out:") && (
          <div className="designer-fields">
            {(["schema", "table"] as const).map((field) => (
              <label key={field}>
                {t("Destination")} {field}
                <input
                  value={target[field]}
                  disabled={!editable}
                  onChange={(e) =>
                    edit((d) => {
                      const t =
                        d.branches.find((b) => b.id === lane?.id)?.target ??
                        d.target;
                      t[field] = e.target.value;
                    })
                  }
                />
              </label>
            ))}
            <label>
              {t("Write mode")}{" "}
              <select
                disabled={!editable}
                value={target.writeMode}
                onChange={(e) =>
                  edit((d) => {
                    (
                      d.branches.find((b) => b.id === lane?.id)?.target ??
                      d.target
                    ).writeMode = Number(e.target.value);
                  })
                }
              >
                {doc.writeModes.map((n, i) => (
                  <option key={n} value={i}>
                    {n}
                  </option>
                ))}
              </select>
            </label>
          </div>
        )}
      </section>
      </div>
      <details className="panel pipeline-preview">
        <summary>{t("Data preview")}</summary>
        {dirty || creating
          ? <p role="status">{t("Draft sample only. No destination writes.")}</p>
          : <p>{t("Saved sample only. Check the run for final rejections and quarantine.")}</p>}
        <button
          disabled={creating || busy || (dirty && !doc.canEdit)}
          onClick={() =>
            action(async () => {
              const qs = new URLSearchParams();
              if (lane) qs.set("branch", lane.id);
              if (stepInfo) qs.set("steps", String(stepInfo.index + 1));
              if (selected === "source" || selected.startsWith("lane:"))
                qs.set("steps", "0");
              const key = previewKey.current;
              showPreview(undefined);
              const result = dirty
                ? await api<Preview>(path + "/draft-preview?" + qs, "POST", { revision: base.updatedAt, design })
                : await api<Preview>(path + "/preview?" + qs, "POST");
              if (key === previewKey.current) showPreview(result);
            })
          }
        >
          {dirty ? t("Preview draft") : t("Preview saved output")}{" "}
        </button>
        {selected === "source" && doc.canEdit && design.columns.some(c => c.trim) && <>
          <button disabled={savedOnly} onClick={() => action(async () => {
            showPreview(undefined);
            setTrimSample(undefined);
            setTrimSample(await api<TrimSample>(path + "/compare-trim", "POST"));
          })}>{t("Compare saved trimming")}</button>
          {trimSample && !preview && <TrimComparison sample={trimSample} />}
        </>}
        {!creating && preview && (
          <>
            {selected === "source" && <p>{t("After column mapping")}</p>}
            <p>
              {preview.rows.length} {t("preview rows ·")} {preview.rejected}{" "}
              {t("rejection messages ·")} {preview.sourceRowsRead}{" "}
              {t("source rows read")}{" "}
            </p>
            {!!preview.stats?.length && <details>
              <summary>{t("Step counts in this sample")}</summary>
              <PagedTable className="data">
                <thead><tr>{["Step","Input","Output","Rejected"].map(h => <th key={h}>{t(h)}</th>)}</tr></thead>
                <tbody>{preview.stats.map((s,i)=><tr key={i}>
                  <td>{s.step}</td><td>{s.input}</td><td>{s.output}</td><td>{s.rejected}</td>
                </tr>)}</tbody>
              </PagedTable>
            </details>}
            <div className="designer-table">
              <PagedTable className="data">
                <thead>
                  <tr>
                    {preview.columns.map((c) => (
                      <th key={c}>{c}</th>
                    ))}
                  </tr>
                </thead>
                <tbody>
                  {preview.rows.map((r, i) => (
                    <tr key={i}>
                      {r.map((v, j) => (
                        <td key={j}>{v == null ? "NULL" : String(v)}</td>
                      ))}
                    </tr>
                  ))}
                </tbody>
              </PagedTable>
            </div>
          </>
        )}
      </details>
      {!creating && doc.canEdit && (
        <section className="panel">
          <h2>{t("Build with AI")}</h2>
          <label>
            {t("Describe a transformation")}{" "}
            <textarea
              aria-label={t("Describe a transformation")}
              value={instruction}
              onChange={(e) => instruct(e.target.value)}
            />
          </label>
          <button
            disabled={!editable || !!lane || !instruction.trim()}
            onClick={() =>
              action(async () => {
                notify(await draftSteps(instruction));
              })
            }
          >
            {t("Draft steps for review")}{" "}
          </button>
          {draft && (
            <div role="status">
              <p>{draft.explanation}</p>
              <ul>
                {draft.steps.map((s, i) => (
                  <li key={i}>
                    {s.name} · {doc.kinds.find((k) => k.value === s.kind)?.name}
                  </li>
                ))}
              </ul>
              {!!draft.problems.length && (
                <ul>
                  {draft.problems.map((s, i) => (
                    <li key={i}>{s}</li>
                  ))}
                </ul>
              )}
              <button
                disabled={
                  !editable ||
                  draft.origin !== design ||
                  !draft.steps.length ||
                  !!draft.problems.length
                }
                onClick={() => {
                  edit((d) => {
                    d.steps.splice(draft.position, 0, ...draft.steps);
                  });
                  propose(undefined);
                }}
              >
                {t("Apply reviewed steps")}{" "}
              </button>
              <button onClick={() => propose(undefined)}>
                {t("Discard suggestion")}{" "}
              </button>
              {draft.origin !== design && (
                <p>
                  {t(
                    "The pipeline changed. Request a new draft against the current design.",
                  )}{" "}
                </p>
              )}
            </div>
          )}
        </section>
      )}
      {editable && !creating && (
        <StepGroupsTool
          key={lane?.id ?? "main"}
          pipelineId={design.id}
          revision={base.updatedAt}
          branchId={lane?.id}
          steps={lane?.steps ?? design.steps}
          dirty={dirty}
          append={(copies) =>
            edit((d) => {
              (
                d.branches.find((b) => b.id === lane?.id)?.steps ?? d.steps
              ).push(...copies);
            })
          }
        />
      )}

      {!creating && (
        <RuntimeOptions {...{ design, doc, edit, editable, path, dirty }} />
      )}
      <PipelineLoadPolicy {...{ design, edit, editable }} />
      {!creating && <PipelineContractPanel pipelineId={design.id} design={design} />}
      <PipelinePolicies
        design={design}
        edit={edit}
        editable={editable}
        doc={doc}
      />
      {!creating && <Diagnostics path={path} disabled={savedOnly} steps={design.steps} revision={base.updatedAt} canDebug={editable && !busy && !lane && design.steps.length > 0} />}
      <section className="panel">
        <h2>{t("Deployment and execution")}</h2>
        {design.inputs.map((input) => (
          <label key={input.name}>
            {input.label || input.name}
            <input
              value={values[input.name] ?? input.default ?? ""}
              onChange={(e) =>
                params({ ...values, [input.name]: e.target.value })
              }
            />
          </label>
        ))}
        <div className="toolbar">
          <button
            disabled={savedOnly || !doc.canDeploy || design.deployedVersion === design.currentVersion}
            onClick={() =>
              action(async () => {
                const result = await api<{
                  deployed: boolean;
                  pending: boolean;
                }>(path + "/deploy", "POST", {
                  version: design.currentVersion,
                });
                if (result.deployed) {
                  const updated = { ...design, deployedVersion: design.currentVersion };
                  set(updated);
                  baseline(updated);
      void cache.invalidateQueries({queryKey:["designer-pipeline",updated.id]});
                }
                notify(
                  result.deployed
                    ? "Version deployed."
                    : "Deployment submitted for approval.",
                );
              })
            }
          >
            {design.deployedVersion === design.currentVersion ? t("Current version deployed") : t("Request deployment")}{" "}
          </button>
          <button
            disabled={savedOnly || !doc.canRun}
            onClick={() =>
              action(async () => {
                const r = await api<{ id: string; warning: string }>(
                  path + "/execute",
                  "POST",
                  values,
                );
                notify("Run " + r.id + " queued. " + (r.warning ?? ""));
                showHistory(await api<History>(path + "/history"));
              })
            }
          >
            {t("Run deployed version")}{" "}
          </button>
          <button
            disabled={busy}
            onClick={() =>
              action(async () =>
                showHistory(await api<History>(path + "/history")),
              )
            }
          >
            {t("Version and run history")}{" "}
          </button>
        </div>
        {history && (
          <>
            <h3>{t("Versions")}</h3>
            <ul>
              {history.versions.map((v) => (
                <li key={v.version}>
                  {t("v")}
                  {v.version} · {v.createdBy} ·{" "}
                  {new Date(v.createdAt).toLocaleString()} · {v.sizeBytes}{" "}
                  {t("bytes")}{" "}
                  <a
                    href={
                      "/api/warehouse/v1" +
                      path +
                      "/versions/" +
                      v.version +
                      "/package"
                    }
                  >
                    {t("Download package")}
                  </a>
                </li>
              ))}
            </ul>
            <VersionTools
              path={path}
              versions={history.versions.map((v) => v.version)}
              revision={base.updatedAt}
              editable={editable && !dirty}
            />
            <h3>{t("Runs")}</h3>
            <ul>
              {history.runs.map((r) => (
                <li key={r.id}>
                  {t("v")}
                  {r.version} · {r.status} · {r.rowsWritten} {t("rows ·")}{" "}
                  <a href={`/runs/${r.id}`}>{new Date(r.queuedAt).toLocaleString()}</a>
                </li>
              ))}
            </ul>
          </>
        )}
      </section>
    </div>
  );
}
