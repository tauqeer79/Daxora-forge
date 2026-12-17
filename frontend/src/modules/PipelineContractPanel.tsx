import { PagedTable } from "../PagedTable";
import { useState } from "react";
import { useMutation, useQueryClient } from "@tanstack/react-query";
import { t } from "../i18n";
import { ErrorNotice, Loading, ops, trHeaders, useScreen } from "./OperationUI";

type Column = {
  name: string;
  type: string;
  nullable: boolean;
  description: string;
};
type Difference = { column: string; change: string; breaking: boolean };
type Contract = {
  owner: string;
  description: string;
  consumers: string[];
  freshnessHours?: number;
  version: number;
  status: string;
  updatedAt: string;
  columns: Column[];
  changeLog: {
    version: number;
    at: string;
    by: string;
    note: string;
    changes: string[];
    breaking: boolean;
  }[];
};
type View = {
  contract?: Contract;
  differences: Difference[];
  designError?: string;
  canEdit: boolean;
  fresh?: boolean;
  lastSuccessAt?: string;
};
type Command = { action?: string; method?: string; body?: unknown };

export function PipelineContractPanel({
  pipelineId,
  design,
}: {
  pipelineId: string;
  design: unknown;
}) {
  const [open, toggle] = useState(() => window.location.hash === "#contract");
  return (
    <details
      className="panel fold"
      id="contract"
      open={open}
      onToggle={(e) => toggle(e.currentTarget.open)}
    >
      <summary>
        <h2>{t("Data contract")}</h2>
      </summary>
      {open && <ContractContent pipelineId={pipelineId} design={design} />}
    </details>
  );
}

function ContractContent({
  pipelineId,
  design,
}: {
  pipelineId: string;
  design: unknown;
}) {
  const path = "contracts/" + pipelineId;
  const query = useScreen<View>(path),
    client = useQueryClient();
  const [review, setReview] = useState<Difference[] | null>(null);
  const mutation = useMutation({
    mutationFn: ({ action = "", method = "POST", body }: Command) =>
      ops(path + action, method, body),
    onSuccess: async () => {
      setReview(null);
      await client.invalidateQueries({ queryKey: ["operations", path] });
    },
  });
  const compare = useMutation({
    mutationFn: () => ops<Difference[]>(path + "/compare", "POST", design),
    onSuccess: setReview,
  });
  if (query.isLoading) return <Loading />;
  const view = query.data,
    c = view?.contract;
  return (
    <>
      <ErrorNotice error={query.error ?? mutation.error ?? compare.error} />
      {!view ? null : !c ? (
        <>
          <p>{t("No contract yet.")}</p>
          {view.canEdit && (
            <button
              type="button"
              className="btn small"
              disabled={mutation.isPending}
              onClick={() => mutation.mutate({ action: "/draft" })}
            >
              {t("Draft a contract from the saved design")}
            </button>
          )}
        </>
      ) : (
        <ContractDetails
          key={c.updatedAt}
          contract={c}
          view={view}
          busy={mutation.isPending || compare.isPending}
          submit={(cmd) => mutation.mutate(cmd)}
          compare={() => compare.mutate()}
          review={review}
          design={design}
        />
      )}
    </>
  );
}

function Differences({ items }: { items: Difference[] }) {
  return (
    <ul>
      {items.map((d) => (
        <li
          key={d.column + d.change}
          className={d.breaking ? "bad-text" : undefined}
        >
          {d.change}
          {d.breaking ? " (" + t("Breaking") + ")" : ""}
        </li>
      ))}
    </ul>
  );
}

function ContractDetails({
  contract: c,
  view,
  busy,
  submit,
  compare,
  review,
  design,
}: {
  contract: Contract;
  view: View;
  busy: boolean;
  submit: (cmd: Command) => void;
  compare: () => void;
  review: Difference[] | null;
  design: unknown;
}) {
  const [owner, setOwner] = useState(c.owner),
    [description, setDescription] = useState(c.description);
  const [consumers, setConsumers] = useState(c.consumers.join("\n")),
    [fresh, setFresh] = useState(c.freshnessHours?.toString() ?? "");
  const [columns, setColumns] = useState(c.columns),
    [note, setNote] = useState(""),
    [retirement, setRetirement] = useState("");
  const edit = (index: number, update: Partial<Column>) =>
    setColumns((all) =>
      all.map((col, i) => (i === index ? { ...col, ...update } : col)),
    );
  const draft = c.status === "Draft",
    active = c.status === "Active";
  return (
    <>
      <p>
        <b>
          {t(c.status)} · {t("Version")} {c.version}
        </b>{" "}
        · {c.owner}
      </p>
      {c.freshnessHours != null && (
        <p>
          {t("Freshness target (hours)")} {c.freshnessHours} ·{" "}
          {t(view.fresh ? "Met" : "Not met")}{" "}
          {view.lastSuccessAt &&
            new Date(view.lastSuccessAt).toLocaleString(
              document.documentElement.lang,
            )}
        </p>
      )}
      {view.designError ? (
        <p className="bad-text">{view.designError}</p>
      ) : view.differences.length ? (
        <Differences items={view.differences} />
      ) : (
        <p className="ok-text">
          {t("The saved design produces exactly the promised columns.")}
        </p>
      )}
      <div className="table-wrap">
        <PagedTable className="grid small">
          <thead>
            <tr>
              {trHeaders(["Column", "Type", "Never empty", "Description"])}
            </tr>
          </thead>
          <tbody>
            {columns.map((col, i) => (
              <tr key={col.name}>
                <td>{col.name}</td>
                <td>{col.type}</td>
                <td>
                  {draft && view.canEdit ? (
                    <input
                      aria-label={t("Never empty") + " · " + col.name}
                      type="checkbox"
                      checked={!col.nullable}
                      onChange={(e) => edit(i, { nullable: !e.target.checked })}
                    />
                  ) : !col.nullable ? (
                    "✓"
                  ) : (
                    ""
                  )}
                </td>
                <td>
                  {view.canEdit ? (
                    <input
                      aria-label={t("Description") + " · " + col.name}
                      value={col.description}
                      onChange={(e) => edit(i, { description: e.target.value })}
                    />
                  ) : (
                    col.description
                  )}
                </td>
              </tr>
            ))}
          </tbody>
        </PagedTable>
      </div>
      {view.canEdit ? (
        <>
          <div className="form-grid">
            <label>
              {t("Owner")}
              <input value={owner} onChange={(e) => setOwner(e.target.value)} />
            </label>
            <label>
              {t("Consumers (one per line)")}
              <textarea
                value={consumers}
                onChange={(e) => setConsumers(e.target.value)}
              />
            </label>
            <label>
              {t("Description")}
              <textarea
                value={description}
                onChange={(e) => setDescription(e.target.value)}
              />
            </label>
            <label>
              {t("Freshness target (hours)")}
              <input
                min="0"
                step="any"
                type="number"
                value={fresh}
                onChange={(e) => setFresh(e.target.value)}
              />
            </label>
          </div>
          <div className="inline-form">
            <button
              type="button"
              className="btn small"
              disabled={busy}
              onClick={() =>
                submit({
                  method: "PUT",
                  body: {
                    owner,
                    description,
                    consumers: consumers.split("\n"),
                    freshnessHours: fresh === "" ? null : Number(fresh),
                    columns: columns.map(({ name, description, nullable }) => ({
                      name,
                      description,
                      nullable,
                    })),
                  },
                })
              }
            >
              {t("Save details")}
            </button>
            {draft && (
              <>
                <button
                  type="button"
                  className="btn small"
                  disabled={busy}
                  onClick={() => submit({ action: "/activate" })}
                >
                  {t("Activate (enforce on save)")}
                </button>
                <button
                  type="button"
                  className="btn small danger"
                  disabled={busy}
                  onClick={() => submit({ method: "DELETE" })}
                >
                  {t("Delete draft")}
                </button>
              </>
            )}
          </div>
          {c.status !== "Retired" && (
            <>
              <h3>{t("Change the contract")}</h3>
              <button
                type="button"
                className="btn small"
                disabled={busy}
                onClick={compare}
              >
                {t("Compare the design on screen")}
              </button>
              {review !== null &&
                (review.length === 0 ? (
                  <p>
                    {t("The design on screen keeps every promise exactly.")}
                  </p>
                ) : (
                  <>
                    <Differences items={review} />
                    <label>
                      {t("What changed and why")}
                      <input
                        value={note}
                        onChange={(e) => setNote(e.target.value)}
                      />
                    </label>
                    <button
                      type="button"
                      className="btn small"
                      disabled={busy || !note.trim()}
                      onClick={() =>
                        submit({ action: "/revise", body: { design, note } })
                      }
                    >
                      {t("Publish version")} {c.version + 1}
                    </button>
                  </>
                ))}
              {active && (
                <div className="inline-form">
                  <label>
                    {t("Why the contract is retired")}
                    <input
                      value={retirement}
                      onChange={(e) => setRetirement(e.target.value)}
                    />
                  </label>
                  <button
                    type="button"
                    className="btn small danger"
                    disabled={busy || !retirement.trim()}
                    onClick={() =>
                      submit({ action: "/retire", body: { note: retirement } })
                    }
                  >
                    {t("Retire")}
                  </button>
                </div>
              )}
            </>
          )}
        </>
      ) : (
        <>
          <p>{c.description}</p>
          <p>{c.consumers.join(", ")}</p>
        </>
      )}
      <h3>{t("Change log")}</h3>
      <div className="table-wrap">
        <PagedTable className="grid small">
          <thead>
            <tr>{trHeaders(["Version", "When", "By", "Note", "Changes"])}</tr>
          </thead>
          <tbody>
            {[...c.changeLog].reverse().map((ch, i) => (
              <tr key={i}>
                <td>{ch.version}</td>
                <td>
                  {new Date(ch.at).toLocaleString(
                    document.documentElement.lang,
                  )}
                </td>
                <td>{ch.by}</td>
                <td>{ch.note}</td>
                <td>
                  {ch.breaking && <b className="bad-text">{t("Breaking")} </b>}
                  {ch.changes.join(", ")}
                </td>
              </tr>
            ))}
          </tbody>
        </PagedTable>
      </div>
    </>
  );
}
