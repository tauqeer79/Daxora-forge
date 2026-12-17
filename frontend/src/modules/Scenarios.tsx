import { PagedTable } from "../PagedTable";
import { Fragment, useState, type FormEvent } from "react";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { t } from "../i18n";
import {
  ErrorNotice,
  Heading,
  Loading,
  Status,
  ops,
  trHeaders,
  useAction,
  useScreen,
} from "./OperationUI";
import { PageControls } from "./QualityCost";

type Step = {
  pipelineId: string;
  pipelineName: string;
  condition: string;
  withPrevious: boolean;
  approvedVersion?: number | null;
};
type Execution = {
  id: string;
  status: string;
  trigger: string;
  started: string;
  ended: string;
  steps: {
    index: number;
    pipeline: string;
    runId: string | null;
    outcome: string;
    at: string;
  }[];
};
type Form = {
  id: string | null;
  name: string;
  description: string;
  steps: Step[];
  cron: string;
  timeZone: string;
  enabled: boolean;
  alert: string;
  alertRecipients: string;
};
type Scenario = Form & {
  id: string;
  projectId: string | null;
  descriptionOfCron: string;
  next: string;
  currentStep: number;
  lastStatus: string;
  current: Execution | null;
  history: Execution[];
};
type Page = {
  zone: string;
  zones: string[];
  canManage: boolean;
  canRun: boolean;
  scenarios: Scenario[];
  pipelines: { id: string; name: string; deployedVersion: number | null }[];
  projects: { id: string; name: string }[];
  conditions: string[];
  alerts: string[];
};
const conditionName: Record<string, string> = {
  AfterSuccess: "If the previous step succeeded",
  AfterCleanQuality: "If it succeeded and passed every quality rule",
  Always: "Always (even if it failed)",
};
const emptyStep = (): Step => ({
  pipelineId: "",
  pipelineName: "",
  condition: "AfterSuccess",
  withPrevious: false,
});
function Editor({
  page,
  item,
  close,
  saved,
}: {
  page: Page;
  item: Form;
  close: () => void;
  saved: () => void;
}) {
  const [f, update] = useState<Form>({
      ...item,
      steps: item.steps.map((x) => ({ ...x })),
    }),
    [preset, repeat] = useState(item.cron ? "custom" : "manual"),
    [time, at] = useState("02:00"),
    [minute, setMinute] = useState(0);
  const set = (patch: Partial<Form>) => update({ ...f, ...patch });
  const [h, m] = time.split(":").map(Number);
  const cron =
    {
      manual: "",
      daily: m + " " + h + " * * *",
      weekdays: m + " " + h + " * * 1-5",
      sunthu: m + " " + h + " * * 0-4",
      hourly: minute + " * * * *",
      custom: f.cron,
    }[preset] ?? "";
  const preview = useQuery({
    queryKey: ["scenario-cron", cron, f.timeZone],
    queryFn: () =>
      ops<{ times: string[]; description: string }>(
        "schedules/preview?" + new URLSearchParams({ cron, zone: f.timeZone }),
      ),
    enabled: !!cron,
    retry: false,
  });
  const save = useAction(saved);
  function edit(index: number, patch: Partial<Step>) {
    set({
      steps: f.steps.map((s, i) => (i === index ? { ...s, ...patch } : s)),
    });
  }
  function swap(i: number, j: number) {
    const list = [...f.steps];
    [list[j], list[i]] = [list[i], list[j]];
    set({ steps: list });
  }
  function submit(e: FormEvent) {
    e.preventDefault();
    save.mutate({
      path: "scenarios",
      body: {
        ...f,
        cron,
        steps: f.steps.map(({ pipelineId, condition, withPrevious }) => ({
          pipelineId,
          condition,
          withPrevious,
        })),
      },
    });
  }
  return (
    <form className="panel" onSubmit={submit}>
      <div className="panel-head">
        <h2>{t(f.id ? "Edit scenario" : "New scenario")}</h2>
        <button type="button" className="btn ghost" onClick={close}>
          {t("Cancel")}
        </button>
      </div>
      <ErrorNotice error={save.error} />
      <div className="form-grid">
        <label>
          {t("Name")}
          <input
            required
            maxLength={120}
            value={f.name}
            onChange={(e) => set({ name: e.target.value })}
          />
        </label>
        <label>
          {t("Description")}
          <input
            value={f.description}
            onChange={(e) => set({ description: e.target.value })}
          />
        </label>
      </div>
      <b className="small">{t("Steps (run top to bottom)")}</b>
      <ol className="scenario-steps">
        {f.steps.map((s, i) => (
          <li key={i}>
            {i > 0 && (
              <select
                aria-label={t("Run when")}
                className="cond"
                value={s.condition}
                onChange={(e) => edit(i, { condition: e.target.value })}
              >
                {page.conditions.map((c) => (
                  <option key={c} value={c}>
                    {t(conditionName[c] ?? c)}
                  </option>
                ))}
              </select>
            )}
            <div className="inline-form">
              <span className="step-no">{i + 1}</span>
              <select
                aria-label={t("Pipeline")}
                required
                value={s.pipelineId}
                onChange={(e) => edit(i, { pipelineId: e.target.value })}
              >
                <option value="">{t("Choose a pipeline")}</option>
                {page.pipelines.map((p) => (
                  <option value={p.id} key={p.id}>
                    {p.name}
                    {!p.deployedVersion ? " · " + t("not deployed") : ""}
                  </option>
                ))}
              </select>
              {i > 0 && (
                <label className="check">
                  <input
                    type="checkbox"
                    checked={s.withPrevious}
                    onChange={(e) =>
                      edit(i, { withPrevious: e.target.checked })
                    }
                  />
                  {t("Run with previous")}
                </label>
              )}
              <button
                type="button"
                className="btn small"
                disabled={i === 0}
                aria-label={t("Move up")}
                onClick={() => swap(i, i - 1)}
              >
                ↑
              </button>
              <button
                type="button"
                className="btn small"
                disabled={i === f.steps.length - 1}
                aria-label={t("Move down")}
                onClick={() => swap(i, i + 1)}
              >
                ↓
              </button>
              <button
                type="button"
                className="btn small ghost"
                onClick={() =>
                  set({ steps: f.steps.filter((_, n) => n !== i) })
                }
              >
                {t("Remove")}
              </button>
            </div>
          </li>
        ))}
      </ol>
      <button
        type="button"
        className="btn small"
        onClick={() => set({ steps: [...f.steps, emptyStep()] })}
      >
        + {t("Add step")}
      </button>
      <div className="form-grid">
        <label>
          {t("Repeat")}
          <select
            value={preset}
            onChange={(e) => {
              set({ cron: cron || "0 2 * * *" });
              repeat(e.target.value);
            }}
          >
            {Object.entries({
              manual: "On demand",
              daily: "Daily",
              weekdays: "Weekdays (Mon–Fri)",
              sunthu: "Sun–Thu",
              hourly: "Hourly",
              custom: "Custom (cron)",
            }).map(([k, v]) => (
              <option value={k} key={k}>
                {t(v)}
              </option>
            ))}
          </select>
        </label>
        {["daily", "weekdays", "sunthu"].includes(preset) && (
          <label>
            {t("At (HH:mm)")}
            <input
              type="time"
              required
              value={time}
              onChange={(e) => at(e.target.value)}
            />
          </label>
        )}
        {preset === "hourly" && (
          <label>
            {t("Minute past the hour")}
            <input
              type="number"
              min={0}
              max={59}
              required
              value={minute}
              onChange={(e) => setMinute(+e.target.value)}
            />
          </label>
        )}
        {preset !== "manual" && (
          <>
            <label>
              {t("Cron")}
              <input
                className="mono"
                disabled={preset !== "custom"}
                required
                value={cron}
                onChange={(e) => set({ cron: e.target.value })}
              />
            </label>
            <label>
              {t("Time zone")}
              <select
                value={f.timeZone}
                onChange={(e) => set({ timeZone: e.target.value })}
              >
                {Array.from(new Set([f.timeZone, ...page.zones])).map((z) => (
                  <option key={z}>{z}</option>
                ))}
              </select>
            </label>
          </>
        )}
        <label>
          {t("Email on completion")}
          <select
            value={f.alert}
            onChange={(e) => set({ alert: e.target.value })}
          >
            {page.alerts.map((a) => (
              <option key={a} value={a}>
                {t(a)}
              </option>
            ))}
          </select>
        </label>
        <label>
          {t("Email recipients")}
          <input
            value={f.alertRecipients}
            onChange={(e) => set({ alertRecipients: e.target.value })}
          />
        </label>
        <label className="check">
          <input
            type="checkbox"
            checked={f.enabled}
            onChange={(e) => set({ enabled: e.target.checked })}
          />
          {t("Enabled")}
        </label>
      </div>
      {cron && (
        <div className="preview-times">
          <ErrorNotice error={preview.error} />
          {preview.data?.times.map((v) => (
            <span className="chip" key={v}>
              {v}
            </span>
          ))}
        </div>
      )}
      <div className="actions">
        <button
          className="btn primary"
          disabled={
            save.isPending ||
            !f.name.trim() ||
            !f.steps.length ||
            f.steps.some((s) => !s.pipelineId) ||
            (!!cron && !preview.data?.times.length)
          }
        >
          {t("Save scenario")}
        </button>
      </div>
    </form>
  );
}
function AutomaticScenario({
  page,
  close,
  saved,
}: {
  page: Page;
  close: () => void;
  saved: (s: string) => void;
}) {
  const [name, setName] = useState("Warehouse load"),
    [chosen, choose] = useState(
      page.pipelines.filter((p) => p.deployedVersion).map((p) => p.id),
    ),
    [nightly, when] = useState(true),
    [time, at] = useState("02:00"),
    [replace, setReplace] = useState(true);
  const [h, m] = time.split(":").map(Number);
  const client = useQueryClient();
  const build = useMutation({
    mutationFn: () =>
      ops<{ name: string; steps: string[]; notes: string[] }>(
        "scenarios/build",
        "POST",
        {
          name,
          pipelines: chosen,
          cron: nightly ? m + " " + h + " * * *" : "",
          timeZone: page.zone,
          replace,
        },
      ),
    onSuccess: async (r) => {
      await client.invalidateQueries({ queryKey: ["operations"] });
      saved(
        r.name +
          ": " +
          r.steps.join(" → ") +
          (r.notes.length ? " · " + r.notes.join(" · ") : ""),
      );
    },
  });
  return (
    <form
      className="panel"
      onSubmit={(e) => {
        e.preventDefault();
        build.mutate();
      }}
    >
      <div className="panel-head">
        <h2>{t("Build from dependencies")}</h2>
        <button type="button" className="btn ghost" onClick={close}>
          {t("Cancel")}
        </button>
      </div>
      <ErrorNotice error={build.error} />
      <label>
        {t("Name")}
        <input
          required
          value={name}
          onChange={(e) => setName(e.target.value)}
        />
      </label>
      <fieldset>
        <legend>{t("Pipelines")}</legend>
        {page.pipelines.map((p) => (
          <label key={p.id} className="check">
            <input
              type="checkbox"
              checked={chosen.includes(p.id)}
              onChange={(e) =>
                choose(
                  e.target.checked
                    ? [...chosen, p.id]
                    : chosen.filter((id) => id !== p.id),
                )
              }
            />
            {p.name}
          </label>
        ))}
      </fieldset>
      <div className="form-grid">
        <label>
          {t("Schedule")}
          <select
            value={nightly ? "nightly" : "manual"}
            onChange={(e) => when(e.target.value === "nightly")}
          >
            <option value="nightly">{t("Nightly")}</option>
            <option value="manual">{t("On demand")}</option>
          </select>
        </label>
        {nightly && (
          <label>
            {t("At (HH:mm)")}
            <input
              required
              type="time"
              value={time}
              onChange={(e) => at(e.target.value)}
            />
          </label>
        )}
        <label className="check">
          <input
            type="checkbox"
            checked={replace}
            onChange={(e) => setReplace(e.target.checked)}
          />
          {t("Disable the selected pipelines’ individual schedules")}
        </label>
      </div>
      <button
        className="btn primary"
        disabled={!chosen.length || !name.trim() || build.isPending}
      >
        {t("Build scenario")}
      </button>
    </form>
  );
}
export function ScenariosScreen() {
  const q = useScreen<Page>("scenarios", (d) =>
    d?.scenarios.some((s) => s.lastStatus === "Running") ? 10000 : false,
  );
  const [form, setForm] = useState<Form | null>(null),
    [auto, setAuto] = useState(false),
    [message, report] = useState(""),
    [expand, expanded] = useState<string[]>([]),
    [confirm, confirmDelete] = useState(""),
    [search, find] = useState(""),
    [filter, show] = useState(""),
    [project, scope] = useState(""),
    [page, move] = useState(1),
    [size, resize] = useState(25);
  const act = useAction(() => confirmDelete(""));
  const d = q.data;
  const items = (d?.scenarios ?? [])
    .filter(
      (s) =>
        [s.name, s.description, ...s.steps.map((p) => p.pipelineName)].some(
          (v) =>
            v.toLocaleLowerCase().includes(search.trim().toLocaleLowerCase()),
        ) &&
        (!project || (s.projectId ?? "none") === project) &&
        (!filter ||
          {
            failed: s.lastStatus === "Failed",
            running: s.lastStatus === "Running",
            ok: s.lastStatus === "Succeeded",
            never: !s.history.length && !s.current,
            scheduled: !!s.cron && s.enabled,
            manual: !s.cron,
            disabled: !s.enabled,
          }[filter]),
    )
    .sort((a, b) => a.name.localeCompare(b.name));
  const pages = Math.max(1, Math.ceil(items.length / size)),
    current = Math.min(page, pages);
  function create() {
    if (d)
      setForm({
        id: null,
        name: "",
        description: "",
        steps: [emptyStep()],
        cron: "",
        timeZone: d.zone,
        enabled: true,
        alert: "OnFailure",
        alertRecipients: "",
      });
  }
  return (
    <>
      <Heading
        title="Scenarios"
        subtitle="Chain pipelines in dependency order and run them together on demand or on a schedule."
      >
        {d?.canManage && !form && !auto && (
          <>
            <button className="btn" onClick={() => setAuto(true)}>
              {t("Build from dependencies")}
            </button>
            <button className="btn primary" onClick={create}>
              + {t("New scenario")}
            </button>
          </>
        )}
      </Heading>
      <ErrorNotice error={q.error ?? act.error} />
      {message && <p role="status">{message}</p>}
      {q.isLoading && <Loading />}
      {d && auto && (
        <AutomaticScenario
          page={d}
          close={() => setAuto(false)}
          saved={(s) => {
            setAuto(false);
            report(s);
          }}
        />
      )}
      {d && form && (
        <Editor
          key={form.id ?? "new"}
          item={form}
          page={d}
          close={() => setForm(null)}
          saved={() => {
            setForm(null);
            report(t("Scenario saved."));
          }}
        />
      )}
      {d && !d.scenarios.length && !form && !auto && (
        <div className="empty-state">
          <h3>{t("No scenarios yet")}</h3>
          <p>
            {t(
              "Chain pipelines that depend on each other: load dimensions first, then facts, then refresh models.",
            )}
          </p>
        </div>
      )}
      {d && !!d.scenarios.length && (
        <section className="panel">
          <div className="toolbar">
            <input
              type="search"
              aria-label={t("Search scenarios or their pipelines")}
              placeholder={t("Search scenarios or their pipelines")}
              value={search}
              onChange={(e) => {
                find(e.target.value);
                move(1);
              }}
            />
            <select
              aria-label={t("Status")}
              value={filter}
              onChange={(e) => {
                show(e.target.value);
                move(1);
              }}
            >
              {Object.entries({
                "": "All",
                failed: "Last run failed",
                running: "Running",
                ok: "Last run succeeded",
                never: "Never run",
                scheduled: "Scheduled",
                manual: "On demand only",
                disabled: "Disabled",
              }).map(([k, v]) => (
                <option value={k} key={k}>
                  {t(v)}
                </option>
              ))}
            </select>
            {!!d.projects.length && (
              <select
                aria-label={t("Project")}
                value={project}
                onChange={(e) => {
                  scope(e.target.value);
                  move(1);
                }}
              >
                <option value="">{t("All projects")}</option>
                {d.projects.map((p) => (
                  <option key={p.id} value={p.id}>
                    {p.name}
                  </option>
                ))}
                <option value="none">{t("Shared (no project)")}</option>
              </select>
            )}
            <span>
              {items.length} / {d.scenarios.length}
            </span>
          </div>
          <div className="table-wrap">
            <PagedTable className="data">
              <thead>
                <tr>
                  {trHeaders([
                    "",
                    "Scenario",
                    "Project",
                    "Steps",
                    "Schedule",
                    "Next run",
                    "Last run",
                    "Actions",
                  ])}
                </tr>
              </thead>
              <tbody>
                {items.slice((current - 1) * size, current * size).map((s) => {
                  const running = s.lastStatus === "Running",
                    open = running || expand.includes(s.id);
                  return (
                    <Fragment key={s.id}>
                      <tr>
                        <td>
                          <button
                            className="btn small ghost"
                            aria-label={t("Show steps and recent runs")}
                            aria-expanded={open}
                            onClick={() =>
                              expanded(
                                open
                                  ? expand.filter((k) => k !== s.id)
                                  : [...expand, s.id],
                              )
                            }
                          >
                            {open ? "▾" : "▸"}
                          </button>
                        </td>
                        <td>
                          <b>{s.name}</b>
                          <div>{s.description}</div>
                        </td>
                        <td>
                          {d.projects.find((p) => p.id === s.projectId)?.name ??
                            t("Shared")}
                        </td>
                        <td>{s.steps.length}</td>
                        <td>
                          {t(s.descriptionOfCron)} {s.cron && s.timeZone}{" "}
                          {!s.enabled && t("disabled")}
                        </td>
                        <td>{s.enabled ? s.next : "—"}</td>
                        <td>
                          {s.lastStatus !== "Idle" && (
                            <Status value={s.lastStatus} />
                          )}
                        </td>
                        <td>
                          <button
                            className={
                              "btn small " + (running ? "" : "primary")
                            }
                            disabled={act.isPending || !d.canRun}
                            onClick={() =>
                              act.mutate({
                                path:
                                  "scenarios/" +
                                  s.id +
                                  (running ? "/stop" : "/run"),
                              })
                            }
                          >
                            {t(running ? "Stop" : "Run now")}
                          </button>{" "}
                          {d.canManage && (
                            <>
                              <button
                                className="btn small"
                                disabled={running}
                                onClick={() => {
                                  setAuto(false);
                                  setForm(s);
                                }}
                              >
                                {t("Edit")}
                              </button>{" "}
                              <button
                                className="btn small ghost"
                                disabled={running || act.isPending}
                                onClick={() =>
                                  confirm === s.id
                                    ? act.mutate({
                                        path: "scenarios/" + s.id,
                                        method: "DELETE",
                                      })
                                    : confirmDelete(s.id)
                                }
                              >
                                {t(
                                  confirm === s.id
                                    ? "Confirm delete"
                                    : "Delete",
                                )}
                              </button>
                            </>
                          )}
                        </td>
                      </tr>
                      {open && (
                        <tr className="sc-detail">
                          <td />
                          <td colSpan={7}>
                            <div className="scenario-flow">
                              {s.steps.map((st, i) => (
                                <Fragment key={i}>
                                  {i > 0 && (
                                    <span className="arrow">
                                      {st.withPrevious
                                        ? t("in parallel")
                                        : t(
                                            conditionName[st.condition] ??
                                              st.condition,
                                          )}{" "}
                                      →{" "}
                                    </span>
                                  )}
                                  <a
                                    className={
                                      "fnode " +
                                      (running && s.currentStep === i
                                        ? "active"
                                        : "")
                                    }
                                    href={"/pipelines/" + st.pipelineId}
                                  >
                                    {i + 1}. {st.pipelineName}
                                  </a>
                                </Fragment>
                              ))}
                            </div>
                            <p className="small muted">
                              {s.cron
                                ? s.descriptionOfCron
                                : t("Starts only on demand.")}{" "}
                              · {t("Email")}: {s.alert}
                            </p>
                            {[...(s.current ? [s.current] : []), ...s.history]
                              .slice(0, 5)
                              .map((e) => (
                                <details
                                  key={e.id}
                                  open={e.status === "Running"}
                                >
                                  <summary>
                                    {e.started} · {e.trigger} · {e.status}
                                  </summary>
                                  <p>
                                    {t("Ended")} {e.ended}
                                  </p>
                                  <ul>
                                    {e.steps.map((st, i) => (
                                      <li key={i}>
                                        {st.runId ? (
                                          <a href={"/runs/" + st.runId}>
                                            {st.pipeline}
                                          </a>
                                        ) : (
                                          st.pipeline
                                        )}{" "}
                                        · {st.outcome} · {st.at}
                                      </li>
                                    ))}
                                  </ul>
                                </details>
                              ))}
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
        </section>
      )}
    </>
  );
}
