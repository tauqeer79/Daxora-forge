import { useQuery } from "@tanstack/react-query";
import { api } from "./api";
import { t } from "./i18n";

type Row = {
  pipelineName: string;
  pipelineId: string;
  runId: string | null;
  status: string;
  currentStep: string | null;
  rowsRead: number | null;
  rowsWritten: number | null;
  rowsRejected: number | null;
  startedAt: string | null;
  endedAt: string | null;
  error: string | null;
};
export function WarehouseExecution({
  jobId,
  running,
}: {
  jobId: string;
  running: boolean;
}) {
  const query = useQuery({
    queryKey: ["warehouse-execution", jobId, running],
    queryFn: () => api<Row[]>("/jobs/" + jobId + "/execution"),
    refetchInterval: running ? 5000 : false,
  });
  if (query.error) return <p role="alert">{query.error.message}</p>;
  if (!query.data?.length) return null;
  return (
    <section className="panel">
      <h2>{t("Table execution")}</h2>
      <div className="table-wrap">
        <table>
          <thead>
            <tr>
              {[
                "Pipeline",
                "Status",
                "Current stage",
                "Rows read",
                "Rows written",
                "Rows rejected",
                "Duration",
              ].map((c) => (
                <th key={c}>{t(c)}</th>
              ))}
            </tr>
          </thead>
          <tbody>
            {query.data.map((r, i) => (
              <tr key={r.pipelineId + "-" + i}>
                <th scope="row">
                  <a href={"/pipelines/" + r.pipelineId}>{r.pipelineName}</a>
                </th>
                <td>
                  {r.runId ? (
                    <a href={"/runs/" + r.runId}>{t(r.status)}</a>
                  ) : (
                    t(r.status)
                  )}
                </td>
                <td>{r.error || r.currentStep || "—"}</td>
                <td>{r.rowsRead ?? "—"}</td>
                <td>{r.rowsWritten ?? "—"}</td>
                <td>{r.rowsRejected ?? "—"}</td>
                <td>
                  {r.startedAt && r.endedAt
                    ? (
                        (Date.parse(r.endedAt) - Date.parse(r.startedAt)) /
                        1000
                      ).toLocaleString() + " s"
                    : "—"}
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
    </section>
  );
}
