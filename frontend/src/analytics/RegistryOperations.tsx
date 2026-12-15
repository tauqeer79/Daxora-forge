import { useState } from "react";
import { useMutation, useQuery } from "@tanstack/react-query";
import { api } from "../api";
import { t } from "../i18n";
import { DataTable, EnumField } from "./DataControls";
import { modelsUrl, type Model, type Job } from "./learningTypes";

type Usage = {
  pipelineId: string;
  pipeline: string;
  version: number;
  outputColumn: string;
  behind: boolean;
};
type Monitor = {
  status: string;
  summary: string;
  runs: {
    at: string;
    pipeline: string;
    rows: number;
    status: string;
    mean: number;
    psi: number;
    features: { column: string; status: string; psi: number }[];
  }[];
};
type Policy = {
  modelName: string;
  enabled: boolean;
  when: number;
  cron: string;
  timeZone: string;
  autoPromote: boolean;
  minGain: number;
};
type Service = {
  keys: {
    id: string;
    name: string;
    hint: string;
    revoked: boolean;
    requests: number;
    rows: number;
  }[];
  shadow: {
    rows: number;
    championVersion: number;
    challengerVersion: number;
    agreement: number;
    meanAbsoluteDifference: number;
  };
};
export function RegistryOperations({
  model,
  canEdit,
  canDeploy,
  modes,
}: {
  model: Model;
  canEdit: boolean;
  canDeploy: boolean;
  modes: string[];
}) {
  const [tab, change] = useState("Overview"),
    base = modelsUrl + "/" + model.id;
  return (
    <section>
      <div className="tabs">
        {["Overview", "Pipelines", "Monitoring", "Retraining", "Serving"].map(
          (n) => (
            <button
              key={n}
              className={tab === n ? "active" : ""}
              onClick={() => change(n)}
            >
              {t(n)}
            </button>
          ),
        )}
      </div>
      {tab === "Overview" && (
        <>
          <p>
            {model.trainedOn.objectPath} · {model.registeredBy} ·{" "}
            {new Date(model.registeredAt).toLocaleString()}
          </p>
          <DataTable
            columns={[
              "Target",
              "Regression R²",
              "MAE",
              "Accuracy",
              "Training rows",
              "Test rows",
            ]}
            rows={[
              [
                model.target,
                model.summary.r2,
                model.summary.mae,
                model.summary.accuracy,
                model.summary.trainRows,
                model.summary.testRows,
              ],
            ]}
          />
          {model.scoringExpression && (
            <details>
              <summary>{t("Scoring expression")}</summary>
              <pre>{model.scoringExpression}</pre>
            </details>
          )}
        </>
      )}
      {tab === "Pipelines" && (
        <Deployment
          base={base}
          modes={modes}
          canEdit={canEdit}
          target={model.target}
        />
      )}
      {tab === "Monitoring" && <Monitoring base={base} />}
      {tab === "Retraining" && <Retraining base={base} canEdit={canDeploy} />}
      {tab === "Serving" && (
        <Serving base={base} canEdit={canDeploy} model={model} />
      )}
    </section>
  );
}
function Deployment({
  base,
  modes,
  canEdit,
  target,
}: {
  base: string;
  modes: string[];
  canEdit: boolean;
  target: string;
}) {
  const [pipeline, select] = useState(""),
    [column, change] = useState("Predicted_" + target),
    [mode, setMode] = useState(0);
  const list = useQuery({
    queryKey: ["ml-pipes"],
    queryFn: () =>
      api<{ id: string; name: string }[]>(modelsUrl + "/pipelines"),
    enabled: canEdit,
  });
  const usage = useQuery({
    queryKey: ["ml-usage", base],
    queryFn: () => api<Usage[]>(base + "/usage"),
  });
  const action = useMutation({
    mutationFn: (path: string) =>
      api<{ id: string; version: number }>(
        base + path,
        "POST",
        path === "/use"
          ? { pipelineId: pipeline, outputColumn: column, mode }
          : {},
      ),
    onSuccess: () => usage.refetch(),
  });
  return (
    <>
      {canEdit && (
        <form
          className="inline-form"
          onSubmit={(e) => {
            e.preventDefault();
            action.mutate("/use");
          }}
        >
          <label>
            {t("Pipeline")}
            <select
              required
              value={pipeline}
              onChange={(e) => select(e.target.value)}
            >
              <option value="">{t("Choose")}</option>
              {list.data?.map((x) => (
                <option key={x.id} value={x.id}>
                  {x.name}
                </option>
              ))}
            </select>
          </label>
          <label>
            {t("Output column")}
            <input
              required
              value={column}
              onChange={(e) => change(e.target.value)}
            />
          </label>
          <EnumField
            label="Score mode"
            values={modes}
            value={mode}
            onChange={setMode}
          />
          <button className="btn primary" disabled={action.isPending}>
            {t("Add scoring step")}
          </button>
        </form>
      )}
      {usage.data?.map((x) => (
        <div key={x.pipelineId}>
          <a href={"/pipelines/" + x.pipelineId}>{x.pipeline}</a> ·{" "}
          {x.outputColumn} · v{x.version}{" "}
          {canEdit && x.behind && (
            <button onClick={() => action.mutate("/usage/" + x.pipelineId)}>
              {t("Upgrade scoring step")}
            </button>
          )}
        </div>
      ))}
      {!usage.isLoading && usage.data?.length === 0 && (
        <p>{t("No pipelines use this model.")}</p>
      )}
      {action.isSuccess && (
        <p role="status">
          {t("Saved version")} {action.data.version}
        </p>
      )}
      {(action.error || list.error || usage.error) && (
        <p role="alert">
          {(action.error || list.error || usage.error)?.message}
        </p>
      )}
    </>
  );
}
function Monitoring({ base }: { base: string }) {
  const q = useQuery({
    queryKey: ["ml-monitor", base],
    queryFn: () => api<Monitor>(base + "/monitor"),
  });
  return (
    <>
      {q.error && <p role="alert">{q.error.message}</p>}
      {q.data && (
        <>
          <h3>{q.data.status}</h3>
          <p>{q.data.summary}</p>
          {q.data.runs.map((v, i) => (
            <details key={i}>
              <summary>
                {v.pipeline} · {v.at} · {v.rows} · {v.status}
              </summary>
              <DataTable
                columns={["Column", "Status", "PSI"]}
                rows={v.features.map((f) => [f.column, f.status, f.psi])}
              />
            </details>
          ))}
        </>
      )}
    </>
  );
}
function Retraining({ base, canEdit }: { base: string; canEdit: boolean }) {
  const q = useQuery({
    queryKey: ["ml-policy", base],
    queryFn: () =>
      api<{ policy: Policy; modes: string[]; jobs: Job[] }>(
        base + "/retraining",
      ),
    refetchInterval: (q) =>
      q.state.data?.jobs.some((j) => ["Running", "Queued"].includes(j.status))
        ? 3000
        : false,
  });
  const [edited, edit] = useState<Policy>(),
    policy = edited || q.data?.policy;
  const apply = useMutation({
    mutationFn: (now: boolean) =>
      api(base + (now ? "/retrain" : "/retraining"), "POST", now ? {} : policy),
    onSuccess: () => {
      edit(undefined);
      return q.refetch();
    },
  });
  return (
    <>
      {q.error && <p role="alert">{q.error.message}</p>}
      {policy && (
        <>
          <fieldset disabled={!canEdit}>
            <label>
              <input
                type="checkbox"
                checked={policy.enabled}
                onChange={(e) => edit({ ...policy, enabled: e.target.checked })}
              />
              {t("Enable retraining")}
            </label>
            <EnumField
              label="Trigger"
              values={q.data?.modes ?? []}
              value={policy.when}
              onChange={(when) => edit({ ...policy, when })}
            />
            {policy.when !== 2 && (
              <>
                <label>
                  {t("Cron expression")}
                  <input
                    value={policy.cron}
                    onChange={(e) => edit({ ...policy, cron: e.target.value })}
                  />
                </label>
                <label>
                  {t("Time zone")}
                  <input
                    value={policy.timeZone}
                    onChange={(e) =>
                      edit({ ...policy, timeZone: e.target.value })
                    }
                  />
                </label>
              </>
            )}
            <label>
              <input
                type="checkbox"
                checked={policy.autoPromote}
                onChange={(e) =>
                  edit({ ...policy, autoPromote: e.target.checked })
                }
              />
              {t("Automatically promote improved versions")}
            </label>
            <label>
              {t("Minimum gain")}
              <input
                type="number"
                step="any"
                value={policy.minGain}
                onChange={(e) => edit({ ...policy, minGain: +e.target.value })}
              />
            </label>
            <button
              className="btn"
              disabled={!edited || apply.isPending}
              onClick={() => apply.mutate(false)}
            >
              {t("Save policy")}
            </button>
            <button
              className="btn"
              disabled={apply.isPending}
              onClick={() => apply.mutate(true)}
            >
              {t("Retrain now")}
            </button>
          </fieldset>
          <DataTable
            columns={["Job", "Status", "Outcome"]}
            rows={(q.data?.jobs || []).map((j) => [
              j.title,
              j.status,
              j.outcome,
            ])}
          />
        </>
      )}
      {apply.error && <p role="alert">{apply.error.message}</p>}
    </>
  );
}
function Serving({
  base,
  model,
  canEdit,
}: {
  base: string;
  model: Model;
  canEdit: boolean;
}) {
  const q = useQuery({
      queryKey: ["ml-serving", base],
      queryFn: () => api<Service>(base + "/serving"),
    }),
    [name, rename] = useState(""),
    [secret, reveal] = useState(""),
    [shadow, setShadow] = useState(model.shadow);
  const action = useMutation({
    mutationFn: async (arg: {
      op: "key" | "revoke" | "shadow";
      id?: string;
    }) => {
      if (arg.op === "key") {
        const k = await api<{ secret: string }>(base + "/keys", "POST", {
          label: name,
        });
        reveal(k.secret);
        rename("");
      } else if (arg.op === "revoke")
        await api(base + "/keys/" + arg.id, "DELETE");
      else {
        await api(base + "/shadow", "POST", { enabled: !shadow });
        setShadow(!shadow);
      }
    },
    onSuccess: () => q.refetch(),
  });
  return (
    <>
      {(q.error || action.error) && (
        <p role="alert">{(q.error || action.error)?.message}</p>
      )}
      {canEdit && (
        <form
          className="inline-form"
          onSubmit={(e) => {
            e.preventDefault();
            action.mutate({ op: "key" });
          }}
        >
          <label>
            {t("Key label")}
            <input
              required
              value={name}
              onChange={(e) => rename(e.target.value)}
            />
          </label>
          <button className="btn" disabled={action.isPending}>
            {t("Issue serving key")}
          </button>
        </form>
      )}
      {secret && (
        <div role="status">
          <p>{t("Copy this key before closing.")}</p>
          <input aria-label={t("New serving key")} value={secret} readOnly />
          <button onClick={() => reveal("")}>{t("Dismiss")}</button>
        </div>
      )}
      {q.data?.keys.map((k) => (
        <div key={k.id}>
          {k.name} · {k.hint} · {k.requests} {t("requests")} · {k.rows}{" "}
          {t("rows")}{" "}
          {k.revoked
            ? t("Revoked")
            : canEdit && (
                <button
                  onClick={() => {
                    if (confirm(t("Revoke serving key?")))
                      action.mutate({ op: "revoke", id: k.id });
                  }}
                >
                  {t("Revoke")}
                </button>
              )}
        </div>
      ))}
      {q.data?.shadow && (
        <DataTable
          columns={[
            "Served rows",
            "Champion version",
            "Challenger version",
            "Agreement",
            "Mean absolute difference",
          ]}
          rows={[
            [
              q.data.shadow.rows,
              q.data.shadow.championVersion,
              q.data.shadow.challengerVersion,
              q.data.shadow.agreement,
              q.data.shadow.meanAbsoluteDifference,
            ],
          ]}
        />
      )}
      {canEdit && (
        <button
          className="btn"
          disabled={action.isPending}
          onClick={() => action.mutate({ op: "shadow" })}
        >
          {t(shadow ? "Disable shadow scoring" : "Enable shadow scoring")}
        </button>
      )}
    </>
  );
}
