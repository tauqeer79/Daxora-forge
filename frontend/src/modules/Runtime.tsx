import { PagedTable } from "../PagedTable";
import { useState } from "react";
import { t } from "../i18n";
import {
  ErrorNotice,
  Heading,
  Loading,
  Status,
  ops,
  trHeaders,
  useScreen,
} from "./OperationUI";
type Runtime = {
  defaultBatchSize: number;
  maxConcurrency: number;
  commandTimeoutSeconds: number;
  maxRetries: number;
  retryDelaySeconds: number;
  runHistoryRetentionDays: number;
  auditRetentionDays: number;
};
type Python = {
  enabled: boolean;
  administratorsOnly: boolean;
  executable: string;
  allowedModules: string[];
  timeoutSeconds: number;
  maxMemoryMb: number;
};
type Environment = {
  environmentName: string;
  timeZone: string;
  publicUrl: string;
  requireDeployApproval: boolean;
};
type Agent = {
  id: string;
  name: string;
  pool: string;
  createdBy: string;
  createdAt: string;
  version: string;
  host: string;
  os: string;
  isOnline: boolean;
  isRevoked: boolean;
  lastSeenAt?: string;
  canTrain: boolean;
  draining: boolean;
  slots?: number;
  activeRuns?: number;
  workingSetMiB?: number;
  cpuPercent?: number;
  tokenHint: string;
};
type View = {
  runtime: Runtime;
  python: Python;
  application: Environment;
  environments: string[];
  zones: string[];
  packageAvailable: boolean;
  packageReason: string;
  storageProvider: string;
  targets: { name: string; outputRoot: string }[];
  agents: Agent[];
  queue?: {
    queued: number;
    running: number;
    succeeded: number;
    failed: number;
    jobs: { id: string; pipelineName: string; agentName: string }[];
  };
  web: {
    id: string;
    machine: string;
    version: string;
    startedAt: string;
    lastSeen: string;
    runsScheduler: boolean;
    sharedFolderVisible: boolean;
  }[];
};
export function RuntimeScreen() {
  const q = useScreen<View>("runtime");
  return (
    <>
      <Heading
        title="Runtime Settings"
        subtitle="Runtime agents, execution defaults and the application environment."
      />
      <ErrorNotice error={q.error} />
      {q.isPending ? (
        <Loading />
      ) : (
        q.data && <RuntimeForm view={q.data} reload={() => q.refetch()} />
      )}
    </>
  );
}
function RuntimeForm({ view, reload }: { view: View; reload: () => void }) {
  const [r, R] = useState(view.runtime),
    [py, P] = useState(view.python),
    [mods, M] = useState(py.allowedModules.join(", ")),
    [env, E] = useState(view.application);
  const [busy, B] = useState(false),
    [error, fail] = useState<Error | null>(null),
    [notice, N] = useState("");
  const [adding, A] = useState(false),
    [name, setName] = useState(""),
    [pool, setPool] = useState(""),
    [target, T] = useState(view.targets[0].name),
    [output, O] = useState(view.targets[0].outputRoot),
    [url, U] = useState(view.application.publicUrl || window.location.origin),
    [issued, I] = useState<{ name: string; token: string }>();
  const [pools, changePools] = useState<Record<string, string>>({});
  async function act(fn: () => Promise<void>) {
    if (busy) return;
    B(true);
    fail(null);
    N("");
    try {
      await fn();
    } catch (e) {
      fail(e as Error);
    } finally {
      B(false);
    }
  }
  async function save(path: string, data: unknown, text: string) {
    await act(async () => {
      await ops(path, "PUT", data);
      reload();
      N(t(text));
    });
  }
  const payload = () => ({
    ...py,
    allowedModules: mods.split(/[\s,;]+/).filter(Boolean),
  });
  async function register(pack: boolean) {
    await act(async () => {
      I(undefined);
      const result = await ops<{
        name?: string;
        token?: string;
        download?: string;
      }>("runtime/agents", "POST", {
        name,
        pool,
        target: pack ? target : null,
        controlUrl: url,
        outputRoot: output,
      });
      if (result.token && result.name)
        I({ name: result.name, token: result.token });
      if (result.download) {
        const link = document.createElement("a");
        link.href = result.download;
        link.click();
      }
      A(false);
      setName("");
      setPool("");
      reload();
      N(t("Agent registered."));
    });
  }
  const runtimeGroups: { title: string; fields: [keyof Runtime, string][] }[] =
    [
      {
        title: "Execution defaults",
        fields: [
          ["defaultBatchSize", "Batch size (rows)"],
          ["maxConcurrency", "Max pipelines running at once (all agents)"],
          ["commandTimeoutSeconds", "Command timeout (seconds)"],
          ["maxRetries", "Retries per failed step"],
          ["retryDelaySeconds", "Retry delay (seconds)"],
        ],
      },
      {
        title: "Retention",
        fields: [
          ["runHistoryRetentionDays", "Run history retention (days)"],
          ["auditRetentionDays", "Audit retention (days)"],
        ],
      },
    ];
  return (
    <>
      <ErrorNotice error={error} />
      {notice && (
        <p role="status" className="notice">
          {notice}
        </p>
      )}
      <section className="panel">
        <div className="panel-head">
          <h2>{t("Runtime agents")}</h2>
          <div>
            <button className="btn" onClick={reload}>
              {t("Refresh")}
            </button>{" "}
            <button className="btn primary" onClick={() => A(true)}>
              + {t("Add agent")}
            </button>
          </div>
        </div>
        {view.queue && (
          <div aria-live="polite">
            <p>
              <strong>{t("Visible runs")}</strong> · {view.queue.queued}{" "}
              {t("queued")} · {view.queue.running} {t("running")} ·{" "}
              {view.queue.succeeded} {t("succeeded")} · {view.queue.failed}{" "}
              {t("failed")}
            </p>
            {view.queue.jobs.length > 0 && (
              <details>
                <summary>
                  {t("Running pipelines")} ({view.queue.jobs.length} /{" "}
                  {view.queue.running})
                </summary>
                {view.queue.jobs.map((job) => (
                  <p key={job.id}>
                    {job.pipelineName} · {job.agentName}
                  </p>
                ))}
              </details>
            )}
          </div>
        )}
        {adding && (
          <form
            className="form-grid"
            onSubmit={(e) => {
              e.preventDefault();
              void register(true);
            }}
          >
            <label>
              {t("Agent name")}
              <input
                required
                value={name}
                onChange={(e) => setName(e.target.value)}
              />
            </label>
            <label>
              {t("Pool")}
              <input value={pool} onChange={(e) => setPool(e.target.value)} />
            </label>
            <label>
              {t("Target")}
              <select
                value={target}
                onChange={(e) => {
                  T(e.target.value);
                  O(
                    view.targets.find((x) => x.name === e.target.value)!
                      .outputRoot,
                  );
                }}
              >
                {view.targets.map((x) => (
                  <option key={x.name}>{x.name}</option>
                ))}
              </select>
            </label>
            <label>
              {t("Control plane URL")}
              <input
                required
                type="url"
                value={url}
                onChange={(e) => U(e.target.value)}
              />
            </label>
            <label>
              {t("Output root")}
              <input value={output} onChange={(e) => O(e.target.value)} />
            </label>
            <div className="actions">
              <button
                className="btn primary"
                disabled={busy || !view.packageAvailable}
              >
                {t("Create agent and download installer")}
              </button>
              <button
                type="button"
                className="btn"
                disabled={busy || !name.trim()}
                onClick={() => void register(false)}
              >
                {t("Create agent, show token only")}
              </button>
              <button type="button" className="btn" onClick={() => A(false)}>
                {t("Cancel")}
              </button>
            </div>
            {!view.packageAvailable && <p>{view.packageReason}</p>}
          </form>
        )}
        {issued && (
          <div className="token-box">
            <strong>
              {t("Token for")} {issued.name}
            </strong>
            <pre>
              {JSON.stringify(
                {
                  Agent: {
                    ControlPlaneUrl: url,
                    Token: issued.token,
                    Name: issued.name,
                    OutputRoot: output || "output",
                  },
                },
                null,
                2,
              )}
            </pre>
            <button className="btn" onClick={() => I(undefined)}>
              {t("I have copied it")}
            </button>
          </div>
        )}
        <PagedTable className="data">
          <thead>
            <tr>
              {trHeaders([
                "Name",
                "Status",
                "Host",
                "Version",
                "Last seen",
                "Pool",
                "",
              ])}
            </tr>
          </thead>
          <tbody>
            {view.agents.map((a) => (
              <tr key={a.id}>
                <td>
                  {a.name}
                  <small>
                    {a.createdBy} · …{a.tokenHint}
                  </small>
                </td>
                <td>
                  <Status
                    value={
                      a.isRevoked
                        ? "Revoked"
                        : a.isOnline
                          ? "Online"
                          : "Offline"
                    }
                  />
                  {a.draining && !a.isRevoked && <small>{t("Draining")}</small>}
                  {a.canTrain && <small>{t("Machine learning")}</small>}
                </td>
                <td>
                  {a.host} {a.os}
                  {a.isOnline && a.slots != null && a.activeRuns != null && (
                    <small title={t("At last heartbeat")}>
                      {a.activeRuns} {t("running")} · {a.slots - a.activeRuns}{" "}
                      {t("free slots")}
                      {a.workingSetMiB != null && ` · ${a.workingSetMiB} MiB`}
                      {a.cpuPercent != null && ` · CPU ${a.cpuPercent}%`}
                    </small>
                  )}
                </td>
                <td>{a.version}</td>
                <td>
                  {a.lastSeenAt ? new Date(a.lastSeenAt).toLocaleString() : "—"}
                </td>
                <td>
                  {a.isRevoked ? (
                    a.pool
                  ) : (
                    <>
                      <input
                        aria-label={t("Pool") + " " + a.name}
                        value={pools[a.id] ?? a.pool}
                        onChange={(e) =>
                          changePools({ ...pools, [a.id]: e.target.value })
                        }
                      />
                      <button
                        className="btn small"
                        disabled={busy || (pools[a.id] ?? a.pool) === a.pool}
                        onClick={() =>
                          void save(
                            "runtime/agents/" + a.id + "/pool",
                            { pool: pools[a.id] },
                            "Pool updated.",
                          )
                        }
                      >
                        {t("Save pool")}
                      </button>
                    </>
                  )}
                </td>
                <td>
                  {!a.isRevoked && (
                    <button
                      className="btn small"
                      disabled={busy}
                      title={t("Pause new leases and let current jobs finish.")}
                      onClick={() =>
                        act(async () => {
                          await ops(
                            "runtime/agents/" + a.id + "/drain",
                            "PUT",
                            { paused: !a.draining },
                          );
                          reload();
                        })
                      }
                    >
                      {t(a.draining ? "Resume" : "Drain")}
                    </button>
                  )}
                  {!a.isRevoked && (
                    <button
                      className="btn danger small"
                      disabled={busy}
                      onClick={() =>
                        window.confirm(t("Revoke agent?") + " " + a.name) &&
                        act(async () => {
                          await ops("runtime/agents/" + a.id, "DELETE");
                          reload();
                          N(t("Agent revoked."));
                        })
                      }
                    >
                      {t("Revoke")}
                    </button>
                  )}
                </td>
              </tr>
            ))}
          </tbody>
        </PagedTable>
      </section>
      <section className="panel">
        <div className="panel-head">
          <h2>{t("Web servers")}</h2>
          <button className="btn small" onClick={reload}>
            {t("Refresh")}
          </button>
        </div>
        <PagedTable className="data">
          <thead>
            <tr>
              {trHeaders([
                "Machine",
                "Version",
                "Started",
                "Last seen",
                "Scheduler",
              ])}
            </tr>
          </thead>
          <tbody>
            {view.web.map((w) => (
              <tr key={w.id}>
                <td>{w.machine}</td>
                <td>{w.version}</td>
                <td>{new Date(w.startedAt).toLocaleString()}</td>
                <td>{new Date(w.lastSeen).toLocaleString()}</td>
                <td>{t(w.runsScheduler ? "Active" : "Standby")}</td>
              </tr>
            ))}
          </tbody>
        </PagedTable>
        <p>
          {t("Metadata")} · {view.storageProvider}
        </p>
      </section>
      <div className="two-col">
        <form
          className="panel"
          onSubmit={(e) => {
            e.preventDefault();
            void save("runtime", r, "Runtime settings saved.");
          }}
        >
          {runtimeGroups.map((group) => (
            <section key={group.title}>
              <h2>{t(group.title)}</h2>
              <div className="form-grid">
                {group.fields.map(([k, label]) => (
                  <label key={k}>
                    {t(label)}
                    <input
                      required
                      type="number"
                      value={r[k]}
                      onChange={(e) => R({ ...r, [k]: Number(e.target.value) })}
                    />
                  </label>
                ))}
              </div>
            </section>
          ))}
          <button className="btn primary" disabled={busy}>
            {t("Save runtime settings")}
          </button>
        </form>
        <form
          className="panel"
          onSubmit={(e) => {
            e.preventDefault();
            void save("runtime/python", payload(), "Python settings saved.");
          }}
        >
          <h2>{t("Python steps and notebooks")}</h2>
          <label className="check">
            <input
              type="checkbox"
              checked={py.enabled}
              onChange={(e) => P({ ...py, enabled: e.target.checked })}
            />
            {t("Enable Python steps")}
          </label>
          <label className="check">
            <input
              type="checkbox"
              checked={py.administratorsOnly}
              onChange={(e) =>
                P({ ...py, administratorsOnly: e.target.checked })
              }
            />
            {t("Administrators only")}
          </label>
          <label>
            {t("Python executable")}
            <input
              value={py.executable}
              onChange={(e) => P({ ...py, executable: e.target.value })}
            />
          </label>
          <label>
            {t("Allowed modules")}
            <textarea value={mods} onChange={(e) => M(e.target.value)} />
          </label>
          <label>
            {t("Timeout (seconds)")}
            <input
              type="number"
              value={py.timeoutSeconds}
              onChange={(e) =>
                P({ ...py, timeoutSeconds: Number(e.target.value) })
              }
            />
          </label>
          <label>
            {t("Memory limit (MB)")}
            <input
              type="number"
              value={py.maxMemoryMb}
              onChange={(e) =>
                P({ ...py, maxMemoryMb: Number(e.target.value) })
              }
            />
          </label>
          <button className="btn primary" disabled={busy}>
            {t("Save Python settings")}
          </button>{" "}
          <button
            type="button"
            className="btn"
            disabled={busy}
            onClick={() =>
              act(async () => {
                const test = await ops<{ success: boolean; message: string }>(
                  "runtime/python/test",
                  "POST",
                  payload(),
                );
                if (!test.success) throw Error(test.message);
                N(test.message);
              })
            }
          >
            {t("Test Python")}
          </button>
        </form>
      </div>
      <form
        className="panel"
        onSubmit={(e) => {
          e.preventDefault();
          void save("runtime/environment", env, "Environment saved.");
        }}
      >
        <h2>{t("Environment")}</h2>
        <div className="form-grid">
          <label>
            {t("Environment")}
            <select
              value={env.environmentName}
              onChange={(e) => E({ ...env, environmentName: e.target.value })}
            >
              {view.environments.map((n) => (
                <option key={n}>{n}</option>
              ))}
            </select>
          </label>
          <label>
            {t("Time zone")}
            <select
              value={env.timeZone}
              onChange={(e) => E({ ...env, timeZone: e.target.value })}
            >
              {[...new Set([env.timeZone, ...view.zones])].map((z) => (
                <option key={z}>{z}</option>
              ))}
            </select>
          </label>
          <label>
            {t("Public URL")}
            <input
              type="url"
              value={env.publicUrl}
              onChange={(e) => E({ ...env, publicUrl: e.target.value })}
            />
          </label>
          <label className="check">
            <input
              type="checkbox"
              checked={env.requireDeployApproval}
              onChange={(e) =>
                E({ ...env, requireDeployApproval: e.target.checked })
              }
            />
            {t("Require deployment approval")}
          </label>
        </div>
        <button className="btn primary" disabled={busy}>
          {t("Save environment")}
        </button>
      </form>
    </>
  );
}
