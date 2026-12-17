import { PagedTable } from "../PagedTable";
import { useState } from "react";
import { useMutation } from "@tanstack/react-query";
import {
  ErrorNotice,
  Heading,
  Loading,
  Status,
  ops,
  trHeaders,
  useScreen,
} from "./OperationUI";
import { t } from "../i18n";

type Entry = {
  at: string;
  displayAt: string;
  actor: string;
  action: string;
  target: string;
  details: string;
  success: boolean;
  correlationId: string;
};
type AuditPage = { zone: string; total: number; items: Entry[] };
export function AuditScreen() {
  const [filters, setFilters] = useState({
    text: "",
    from: "",
    to: "",
    failuresOnly: false,
  });
  const [skip, move] = useState(0),
    [message, report] = useState("");
  const search = new URLSearchParams({
    text: filters.text,
    failuresOnly: String(filters.failuresOnly),
  });
  if (filters.from) search.set("from", filters.from);
  if (filters.to) search.set("to", filters.to);
  const path = "audit?" + search;
  const q = useScreen<AuditPage>(path + "&skip=" + skip);
  const download = useMutation({
    mutationFn: () => ops<AuditPage>(path + "&export=true"),
    onSuccess: (d) => {
      const quote = (v: string) =>
        '"' +
        (/^[=+@\-\t\r]/.test(v) ? "'" : "") +
        v.replaceAll('"', '""') +
        '"';
      const lines = d.items.map((e) =>
        [
          e.at,
          e.actor,
          e.action,
          e.target,
          e.details,
          String(e.success),
          e.correlationId,
        ]
          .map(quote)
          .join(","),
      );
      const url = URL.createObjectURL(
        new Blob(
          [
            ["at_utc,actor,action,target,details,success,ref", ...lines].join(
              "\r\n",
            ),
          ],
          { type: "text/csv;charset=utf-8" },
        ),
      );
      const link = document.createElement("a");
      link.href = url;
      link.download =
        "audit-" + new Date().toISOString().replace(/[:.]/g, "-") + ".csv";
      link.click();
      setTimeout(() => URL.revokeObjectURL(url), 0);
      report(t("Exported") + " " + d.items.length + " / " + d.total);
    },
  });
  const update = (value: Partial<typeof filters>) => {
    setFilters({ ...filters, ...value });
    move(0);
    report("");
  };
  return (
    <>
      <Heading
        title="Audit trail"
        subtitle="Every sign-in, change, test and setting update. Entries cannot be edited; retention is set in Runtime Settings."
      >
        <button
          className="btn"
          disabled={!q.data?.total || download.isPending}
          onClick={() => download.mutate()}
        >
          {t("Export CSV")}
        </button>
      </Heading>
      <ErrorNotice error={q.error ?? download.error} />
      {message && <p role="status">{message}</p>}
      <section className="panel">
        <div className="toolbar">
          <input
            type="search"
            aria-label={t("User, action, target, detail or reference")}
            placeholder={t("User, action, target, detail or reference")}
            value={filters.text}
            onChange={(e) => update({ text: e.target.value })}
          />
          <label>
            {t("From")}
            <input
              type="date"
              value={filters.from}
              onChange={(e) => update({ from: e.target.value })}
            />
          </label>
          <label>
            {t("To")}
            <input
              type="date"
              value={filters.to}
              onChange={(e) => update({ to: e.target.value })}
            />
          </label>
          <label className="check">
            <input
              type="checkbox"
              checked={filters.failuresOnly}
              onChange={(e) => update({ failuresOnly: e.target.checked })}
            />
            {t("Failures only")}
          </label>
          <span className="muted small push">
            {q.data?.total ?? 0} {t("entries")} · {q.data?.zone}
          </span>
        </div>
        {q.isLoading && <Loading />}
        {q.data && (
          <>
            <div style={{ overflowX: "auto" }}>
              <PagedTable className="data">
                <thead>
                  <tr>
                    {trHeaders([
                      "When",
                      "Who",
                      "Action",
                      "Target",
                      "Detail",
                      "Result",
                      "Ref",
                    ])}
                  </tr>
                </thead>
                <tbody>
                  {q.data.items.map((e, i) => (
                    <tr key={i}>
                      <td>{e.displayAt}</td>
                      <td>{e.actor}</td>
                      <td>
                        <code>{e.action}</code>
                      </td>
                      <td>{e.target}</td>
                      <td>{e.details}</td>
                      <td>
                        <Status value={e.success ? "OK" : "Failed"} />
                      </td>
                      <td className="mono small">{e.correlationId}</td>
                    </tr>
                  ))}
                </tbody>
              </PagedTable>
            </div>
            <div className="actions">
              <button
                className="btn"
                disabled={!skip}
                onClick={() => move(Math.max(0, skip - 100))}
              >
                {t("Newer")}
              </button>
              <span>
                {q.data.total === 0 ? 0 : skip + 1}–
                {Math.min(skip + 100, q.data.total)} / {q.data.total}
              </span>
              <button
                className="btn"
                disabled={skip + 100 >= q.data.total}
                onClick={() => move(skip + 100)}
              >
                {t("Older")}
              </button>
            </div>
          </>
        )}
      </section>
    </>
  );
}
