import { PagedTable } from "../PagedTable";
import { useState } from "react";
import { api } from "../api";
import { t } from "../i18n";
import { useAction } from "./CatalogShared";

type Comparison = {
  sourceRows: number;
  beforeRows: number;
  afterRows: number;
  beforeRejected: number;
  afterRejected: number;
  sameColumns: boolean;
  columnChanges: string[];
  onlyBefore: number;
  onlyAfter: number;
  identical: boolean;
};

export function VersionTools({
  path,
  versions,
  revision,
  editable,
}: {
  path: string;
  versions: number[];
  revision: string;
  editable: boolean;
}) {
  const ordered = [...versions].sort((a, b) => b - a);
  const [before, left] = useState(ordered[1] ?? ordered[0]);
  const [after, right] = useState(ordered[0]);
  const [result, compare] = useState<Comparison>();
  const [confirm, ask] = useState(false);
  const a = useAction();
  function pick(label: string, value: number, change: (n: number) => void) {
    return (
      <label>
        {t(label)}
        <select
          aria-label={t(label)}
          value={value}
          onChange={(e) => {
            change(Number(e.target.value));
            compare(undefined);
            ask(false);
          }}
        >
          {ordered.map((v) => (
            <option key={v} value={v}>
              {t("v")}
              {v}
            </option>
          ))}
        </select>
      </label>
    );
  }
  if (!versions.length) return null;
  return (
    <section>
      <h3>{t("Compare saved versions")}</h3>
      <div className="toolbar">
        {pick("Earlier version", before, left)}
        {pick("Later version", after, right)}
        <button
          disabled={a.busy || before === after}
          onClick={() =>
            a.run(async () =>
              compare(
                await api<Comparison>(
                  path +
                    "/comparison?" +
                    new URLSearchParams({
                      before: String(before),
                      after: String(after),
                    }),
                ),
              ),
            )
          }
        >
          {t("Compare outputs")}
        </button>
        {editable && (
          <button
            disabled={a.busy || before === ordered[0]}
            onClick={() => ask(true)}
          >
            {t("Restore earlier version")}
          </button>
        )}
      </div>
      {confirm && (
        <div role="group">
          <p>
            {t(
              "Restoring this design saves a new version. Development deployment follows the project policy.",
            )}
          </p>
          <button
            disabled={a.busy}
            onClick={() =>
              a.run(async () => {
                await api(path + "/versions/" + before + "/restore", "POST", {
                  expected: revision,
                });
                location.reload();
              })
            }
          >
            {t("Confirm restore")}
          </button>
          <button onClick={() => ask(false)}>{t("Cancel")}</button>
        </div>
      )}
      {a.error && <p role="alert">{String(a.error)}</p>}
      {result && (
        <div role="status">
          <p>
            {t("Source rows compared")} · {result.sourceRows}
          </p>
          <PagedTable className="data">
            <thead>
              <tr>
                <th>{t("Measure")}</th>
                <th>
                  {t("v")}
                  {before}
                </th>
                <th>
                  {t("v")}
                  {after}
                </th>
              </tr>
            </thead>
            <tbody>
              {[
                [t("Output rows"), result.beforeRows, result.afterRows],
                [
                  t("Rejected rows"),
                  result.beforeRejected,
                  result.afterRejected,
                ],
                [
                  t("Rows unique to version"),
                  result.onlyBefore,
                  result.onlyAfter,
                ],
              ].map(([name, l, r]) => (
                <tr key={name}>
                  <th>{name}</th>
                  <td>{l}</td>
                  <td>{r}</td>
                </tr>
              ))}
            </tbody>
          </PagedTable>
          <p>
            {t(
              result.identical
                ? "The sampled outputs are identical."
                : "The sampled outputs differ.",
            )}
          </p>
          {!!result.columnChanges.length && (
            <ul>
              {result.columnChanges.map((s) => (
                <li key={s}>{s}</li>
              ))}
            </ul>
          )}
        </div>
      )}
    </section>
  );
}
