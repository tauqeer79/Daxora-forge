import { useEffect, useState } from "react";
import { useQuery } from "@tanstack/react-query";
import { Clock } from "lucide-react";
import type { Design } from "../designers/pipelineGraph";
import { t } from "../i18n";
import { ErrorNotice, ops } from "./OperationUI";

const freshnessOptions: [number, string][] = [
  [1, "Every hour"],
  [2, "Every 2 hours"],
  [4, "Every 4 hours"],
  [6, "Every 6 hours"],
  [12, "Every 12 hours"],
  [24, "Daily"],
  [26, "Daily (+2 h grace)"],
  [48, "Every 2 days"],
  [168, "Weekly"],
  [744, "Monthly"],
];
const reportDefaults = {
  enabled: false,
  recipients: "",
  title: "",
  format: 0,
  maxRows: 1000,
};

export function PipelineLoadPolicy({
  design,
  edit,
  editable,
}: {
  design: Design;
  edit: (change: (draft: Design) => void) => void;
  editable: boolean;
}) {
  const [open, toggle] = useState(() => location.hash === "#load-policy");
  useEffect(() => {
    const follow = () => {
      if (location.hash === "#load-policy") toggle(true);
    };
    window.addEventListener("hashchange", follow);
    return () => window.removeEventListener("hashchange", follow);
  }, []);
  const report = design.report ?? reportDefaults;
  const changeReport = (values: Partial<typeof reportDefaults>) =>
    edit((d) => {
      d.report = { ...reportDefaults, ...d.report, ...values };
    });
  const reconcile = design.target.reconcile ?? true;
  const selected = design.target.reconcileColumns ?? [];
  const columns = useQuery({
    queryKey: [
      "pipeline-policy-columns",
      design.id,
      design.columns,
      design.steps,
      design.branches,
    ],
    queryFn: () =>
      ops<{ columns: string[]; errors: string[] }>(
        "pipeline-policy/columns",
        "POST",
        design,
      ),
    enabled: open && reconcile,
    retry: false,
    staleTime: 60000,
  });
  const options = [...new Set([...(columns.data?.columns ?? []), ...selected])];
  return (
    <details
      className="panel fold"
      id="load-policy"
      open={open}
      onToggle={(e) => toggle(e.currentTarget.open)}
    >
      <summary>
        <h2>
          <Clock size={18} aria-hidden="true" /> {t("Load policy and alerts")}
        </h2>
      </summary>
      {open && (
        <>
          <fieldset className="form-grid" disabled={!editable}>
            <label>
              {t("Alert recipients for this pipeline")}
              <input
                value={design.alertRecipients ?? ""}
                onChange={(e) =>
                  edit((d) => {
                    d.alertRecipients = e.target.value;
                  })
                }
              />
            </label>
            <label>
              {t("Batch size (rows)")}
              <input
                type="number"
                min={100}
                max={1000000}
                placeholder={t("Default from Runtime Settings")}
                value={design.batchSize ?? ""}
                onChange={(e) =>
                  edit((d) => {
                    d.batchSize =
                      e.target.value === "" ? null : Number(e.target.value);
                  })
                }
              />
            </label>
            <label>
              {t("Runtime pool")}
              <input
                placeholder={t("any agent")}
                value={design.agentPool ?? ""}
                onChange={(e) =>
                  edit((d) => {
                    d.agentPool = e.target.value;
                  })
                }
              />
            </label>
            <label>
              {t("Freshness target")}
              <select
                aria-label={t("Freshness target")}
                value={design.freshnessHours ?? ""}
                onChange={(e) =>
                  edit((d) => {
                    d.freshnessHours =
                      e.target.value === "" ? null : Number(e.target.value);
                  })
                }
              >
                <option value="">{t("No target")}</option>
                {design.freshnessHours != null &&
                  !freshnessOptions.some(
                    ([h]) => h === design.freshnessHours,
                  ) && (
                    <option value={design.freshnessHours}>
                      {design.freshnessHours} {t("hours")}
                    </option>
                  )}
                {freshnessOptions.map(([value, label]) => (
                  <option key={value} value={value}>
                    {t(label)}
                  </option>
                ))}
              </select>
            </label>
          </fieldset>
          <fieldset className="recon-box report-box" disabled={!editable}>
            <label className="check">
              <input
                type="checkbox"
                checked={report.enabled}
                onChange={(e) => changeReport({ enabled: e.target.checked })}
              />
              {t("Email a report after each successful run")}
            </label>
            {report.enabled && (
              <div className="form-grid">
                <label>
                  {t("Report recipients")}
                  <input
                    value={report.recipients}
                    onChange={(e) =>
                      changeReport({ recipients: e.target.value })
                    }
                  />
                </label>
                <label>
                  {t("Report title")}
                  <input
                    value={report.title}
                    onChange={(e) => changeReport({ title: e.target.value })}
                  />
                </label>
                <label>
                  {t("Report format")}
                  <select
                    aria-label={t("Report format")}
                    value={report.format}
                    onChange={(e) =>
                      changeReport({ format: Number(e.target.value) })
                    }
                  >
                    <option value={0}>Excel</option>
                    <option value={1}>PDF</option>
                  </select>
                </label>
                <label>
                  {t("Maximum rows in report")}
                  <input
                    type="number"
                    min={1}
                    max={20000}
                    value={report.maxRows}
                    onChange={(e) =>
                      changeReport({ maxRows: Number(e.target.value) })
                    }
                  />
                </label>
              </div>
            )}
          </fieldset>
          <fieldset className="recon-box" disabled={!editable}>
            <label className="check">
              <input
                type="checkbox"
                checked={reconcile}
                onChange={(e) =>
                  edit((d) => {
                    d.target.reconcile = e.target.checked;
                  })
                }
              />
              {t("Reconcile every load")}
            </label>
            {reconcile && (
              <>
                <ErrorNotice error={columns.error} />
                {!!columns.data?.errors.length && (
                  <p className="small bad-text">
                    {columns.data.errors.join(" ")}
                  </p>
                )}
                {!!options.length && (
                  <fieldset>
                    <legend>{t("Also compare totals of")}</legend>
                    {options.map((name) => (
                      <label className="check" key={name}>
                        <input
                          type="checkbox"
                          checked={selected.includes(name)}
                          onChange={(e) =>
                            edit((d) => {
                              d.target.reconcileColumns = e.target.checked
                                ? [...selected, name]
                                : selected.filter((n) => n !== name);
                            })
                          }
                        />
                        {name}
                      </label>
                    ))}
                  </fieldset>
                )}
                <label className="check">
                  <input
                    type="checkbox"
                    checked={design.target.reconcileFailOnMismatch ?? false}
                    onChange={(e) =>
                      edit((d) => {
                        d.target.reconcileFailOnMismatch = e.target.checked;
                      })
                    }
                  />
                  {t("On a difference, roll the load back and fail the run")}
                </label>
              </>
            )}
          </fieldset>
        </>
      )}
    </details>
  );
}
