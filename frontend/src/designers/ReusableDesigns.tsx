import { PagedTable } from "../PagedTable";
import { useCatalogPage } from "./CatalogPager";
import { useState } from "react";
import { useQuery } from "@tanstack/react-query";
import { api } from "../api";
import { t } from "../i18n";
import {
  SourcePicker,
  Title,
  QueryState,
  useAction,
  type Picked,
  when,
} from "./CatalogShared";
type Input = {
  name: string;
  label: string;
  required: boolean;
  default: string | null;
  choices: string[];
  type: string;
  help: string | null;
};
type RunPipeline = {
  id: string;
  name: string;
  isDisabled: boolean;
  canRun: boolean;
  inputs: Input[];
  description: string;
  status: string | null;
  runId: string | null;
  lastQueuedAt: string | null;
};
export function RunForms() {
  const q = useQuery({
      queryKey: ["pipeline-catalog"],
      queryFn: () =>
        api<{ items: RunPipeline[] }>("/designer/catalog/pipelines"),
    }),
    a = useAction();
  const [id, set] = useState(
      new URLSearchParams(location.search).get("pipeline") ?? "",
    ),
    [values, params] = useState<Record<string, string>>({});
  const rows = (q.data?.items ?? []).filter(
      (x) => x.inputs.length && !x.isDisabled,
    ),
    row = rows.find((r) => r.id === id);
  const page = useCatalogPage(
    [...rows].sort((a, b) => a.name.localeCompare(b.name)),
    (r, v) => r.name.toLowerCase().includes(v),
  );
  return (
    <>
      <Title
        name="Run forms"
        text="Run a pipeline with the input values it declares."
      />
      <QueryState loading={q.isLoading} error={q.error ?? a.error} />
      <section className="panel">
        <label>
          {t("Pipeline")}
          <select
            value={id}
            onChange={(e) => {
              set(e.target.value);
              params({});
            }}
          >
            <option value="">{t("Choose a pipeline")}</option>
            {rows.map((r) => (
              <option key={r.id} value={r.id}>
                {r.name}
              </option>
            ))}
          </select>
        </label>
        {!rows.length && q.isSuccess && (
          <p>
            {t("No pipelines with run inputs.")}{" "}
            <a href="/pipelines">{t("Pipelines")}</a>
          </p>
        )}
        <label>
          {t("Search run forms")}
          <input
            type="search"
            value={page.search}
            onChange={(e) => page.filter(e.target.value)}
          />
        </label>
        {page.total > 0 ? (
          <div className="designer-table">
            <PagedTable className="data">
              <thead>
                <tr>
                  {["Pipeline", "Asks for", "Last run", ""].map((s) => (
                    <th key={s}>{t(s)}</th>
                  ))}
                </tr>
              </thead>
              <tbody>
                {page.items.map((r) => (
                  <tr key={r.id}>
                    <td>
                      <b>{r.name}</b>
                      <div>{r.description}</div>
                    </td>
                    <td>{r.inputs.map((i) => i.label || i.name).join(", ")}</td>
                    <td>
                      {r.runId ? (
                        <a href={"/runs/" + r.runId}>
                          {r.status}
                          {r.lastQueuedAt ? " · " + when(r.lastQueuedAt) : ""}
                        </a>
                      ) : (
                        "—"
                      )}
                    </td>
                    <td>
                      <button
                        onClick={() => {
                          set(r.id);
                          params({});
                        }}
                      >
                        {t("Open form")}
                      </button>
                    </td>
                  </tr>
                ))}
              </tbody>
            </PagedTable>
          </div>
        ) : (
          <p>{t("No matching run forms.")}</p>
        )}
        {page.controls}
      </section>
      {row && (
        <form
          className="panel"
          onSubmit={(e) => {
            e.preventDefault();
            if (!row.canRun) return;
            void a.run(async () => {
              const inputs = Object.fromEntries(
                row.inputs.map((i) => [
                  i.name,
                  values[i.name] ?? i.default ?? "",
                ]),
              );
              const r = await api<{ id: string; warning: string | null }>(
                "/designer/pipelines/" + row.id + "/execute",
                "POST",
                inputs,
              );
              location.assign(
                "/runs/" + r.id + (r.warning ? "?noagent=1" : ""),
              );
            });
          }}
        >
          <div className="panel-head">
            <h2>{row.name}</h2>
            <button type="button" onClick={() => set("")}>
              {t("Close")}
            </button>
          </div>
          {row.inputs.map((i) => (
            <label key={i.name}>
              {i.label || i.name}
              {i.choices?.length ? (
                <select
                  required={i.required}
                  value={values[i.name] ?? i.default ?? ""}
                  onChange={(e) =>
                    params({ ...values, [i.name]: e.target.value })
                  }
                >
                  <option value="" />
                  {i.choices.map((v) => (
                    <option key={v}>{v}</option>
                  ))}
                </select>
              ) : (
                <input
                  type={
                    i.type === "Date"
                      ? "date"
                      : i.type === "Number"
                        ? "number"
                        : "text"
                  }
                  step="any"
                  required={i.required}
                  value={values[i.name] ?? i.default ?? ""}
                  onChange={(e) =>
                    params({ ...values, [i.name]: e.target.value })
                  }
                />
              )}
              <small>{i.help}</small>
            </label>
          ))}
          {row.canRun ? (
            <button className="btn primary" disabled={a.busy}>
              {t("Run")}
            </button>
          ) : (
            <p>{t("Your role cannot run this pipeline.")}</p>
          )}
        </form>
      )}
    </>
  );
}

type Group = {
  updatedBy?: string;
  id: string;
  name: string;
  description: string;
  version: number;
  updatedAt: string;
  steps: { name: string; kind: string; detail: string }[];
};
type Usage = {
  pipelineId: string;
  pipelineName: string;
  usedVersion: number;
  outdated: boolean;
  canEdit: boolean;
};
export function StepGroups() {
  const q = useQuery({
      queryKey: ["step-groups"],
      queryFn: () =>
        api<{ canEdit: boolean; items: Group[] }>("/engineering/groups"),
    }),
    a = useAction();
  const [id, select] = useState(""),
    [name, title] = useState(""),
    [description, describe] = useState(""),
    [confirm, ask] = useState(false),
    [results, updates] = useState<
      {
        pipelineId: string;
        pipelineName: string;
        ok: boolean;
        message: string;
      }[]
    >([]);
  const group = q.data?.items.find((g) => g.id === id),
    usage = useQuery({
      queryKey: ["group-usage", id],
      enabled: !!id,
      queryFn: () => api<Usage[]>("/engineering/groups/" + id + "/usage"),
    });
  function open(g: Group) {
    select(g.id);
    title(g.name);
    describe(g.description);
    ask(false);
    updates([]);
  }
  const page = useCatalogPage(q.data?.items ?? [], (g, v) =>
    (g.name + " " + g.description).toLowerCase().includes(v),
  );
  return (
    <>
      <Title
        name="Step groups"
        text="Reuse versioned transformation steps across pipelines."
      />
      <QueryState
        loading={q.isLoading}
        error={q.error ?? usage.error ?? a.error}
      />
      {a.message && <p role="status">{a.message}</p>}
      <section className="panel">
        <label>
          {t("Search groups")}
          <input
            type="search"
            value={page.search}
            onChange={(e) => page.filter(e.target.value)}
          />
        </label>

        {q.data?.items.length === 0 ? (
          <p>
            {t("No step groups yet.")} <a href="/pipelines">{t("Pipelines")}</a>
          </p>
        ) : (
          <PagedTable className="data">
            <thead>
              <tr>
                {["Group", "Steps", "Version", "Updated"].map((x) => (
                  <th key={x}>{t(x)}</th>
                ))}
              </tr>
            </thead>
            <tbody>
              {page.items.map((g) => (
                <tr key={g.id}>
                  <td>
                    <button className="btn ghost" onClick={() => open(g)}>
                      {g.name}
                    </button>
                    {g.description && (
                      <div className="muted small">{g.description}</div>
                    )}
                  </td>
                  <td>{g.steps.map((s) => s.name || s.kind).join(" → ")}</td>
                  <td>v{g.version}</td>
                  <td>
                    {when(g.updatedAt)} · {g.updatedBy}
                  </td>
                </tr>
              ))}
            </tbody>
          </PagedTable>
        )}
        {page.controls}
      </section>
      {group && (
        <section className="panel">
          <div className="panel-head">
            <h2>
              {group.name} · v{group.version}
            </h2>
            <button onClick={() => select("")}>{t("Close")}</button>
          </div>
          <form
            onSubmit={(e) => {
              e.preventDefault();
              void a.run(async () => {
                await api("/engineering/groups/" + id, "PUT", {
                  name,
                  description,
                });
                await q.refetch();
                a.notify(t("Saved."));
              });
            }}
          >
            <label>
              {t("Group name")}
              <input
                required
                disabled={!q.data?.canEdit}
                value={name}
                onChange={(e) => title(e.target.value)}
              />
            </label>
            <label>
              {t("Description")}
              <textarea
                disabled={!q.data?.canEdit}
                value={description}
                onChange={(e) => describe(e.target.value)}
              />
            </label>
            {q.data?.canEdit && (
              <button disabled={a.busy}>{t("Save details")}</button>
            )}
          </form>
          <ol>
            {group.steps.map((s, i) => (
              <li key={i}>
                {s.name || s.kind} · {s.detail}
              </li>
            ))}
          </ol>
          <h3>{t("Pipeline usage")}</h3>
          <ul>
            {usage.data?.map((u) => (
              <li key={u.pipelineId}>
                <a href={"/pipelines/" + u.pipelineId}>{u.pipelineName}</a>{" "}
                {t("· v")} {u.usedVersion} ·{" "}
                {t(u.outdated ? "Update available" : "Current")}
              </li>
            ))}
          </ul>
          {q.data?.canEdit && (
            <div className="toolbar">
              <button
                disabled={
                  a.busy || !usage.data?.some((u) => u.outdated && u.canEdit)
                }
                onClick={() =>
                  a.run(async () => {
                    updates(
                      await api(
                        "/engineering/groups/" + id + "/update",
                        "POST",
                      ),
                    );
                    await usage.refetch();
                  })
                }
              >
                {t("Update pipelines")}
              </button>
              {confirm ? (
                <>
                  <button
                    disabled={a.busy}
                    onClick={() =>
                      a.run(async () => {
                        await api("/engineering/groups/" + id, "DELETE");
                        select("");
                        await q.refetch();
                      })
                    }
                  >
                    {t("Confirm delete")}
                  </button>
                  <button onClick={() => ask(false)}>{t("Keep")}</button>
                </>
              ) : (
                <button onClick={() => ask(true)}>{t("Delete group")}</button>
              )}
            </div>
          )}
          <ul>
            {results.map((r) => (
              <li key={r.pipelineId}>
                {r.pipelineName} · {r.message}
              </li>
            ))}
          </ul>
        </section>
      )}
    </>
  );
}
type Snippet = {
  id: string;
  projectId: string | null;
  name: string;
  description: string;
  language: number;
  code: string;
  updatedAt: string;
  updatedBy?: string;
};
export function CodeLibrary() {
  const q = useQuery({
      queryKey: ["code-library"],
      queryFn: () =>
        api<{
          items: Snippet[];
          languages: string[];
          canEdit: boolean;
          templates: {
            title: string;
            name: string;
            description: string;
            lang: number;
            code: string;
          }[];
        }>("/engineering/library"),
    }),
    a = useAction();
  const [draft, set] = useState<Snippet>(),
    [filter, lang] = useState(""),
    [search, find] = useState(""),
    [confirm, ask] = useState(false),
    [src, source] = useState(""),
    [picked, pick] = useState<Picked[]>([]);
  function open(s: Snippet) {
    set({ ...s });
    ask(false);
    source("");
    pick([]);
  }
  function create(language: number) {
    open({
      id: "",
      projectId: null,
      name: language === 0 ? "lib_" : "",
      description: "",
      language,
      code: "",
      updatedAt: new Date().toISOString(),
    });
  }
  const rows = (q.data?.items ?? []).filter(
    (s) =>
      (filter === "" || s.language === Number(filter)) &&
      (s.name + " " + s.description)
        .toLowerCase()
        .includes(search.toLowerCase()),
  );
  return (
    <>
      <Title
        name="Code library"
        text="Manage shared Python modules and SQL snippets."
      >
        {q.data?.canEdit &&
          q.data.languages.map((l, i) => (
            <button key={l} onClick={() => create(i)}>
              {t("New")} {l}
            </button>
          ))}
      </Title>
      <QueryState loading={q.isLoading} error={q.error ?? a.error} />
      {a.message && <p role="status">{a.message}</p>}
      <div className="lib-layout">
        <section className="panel">
          <div className="toolbar">
            <input
              aria-label={t("Search code library")}
              value={search}
              onChange={(e) => find(e.target.value)}
              type="search"
            />
            <select
              aria-label={t("Language")}
              value={filter}
              onChange={(e) => lang(e.target.value)}
            >
              <option value="">{t("All languages")}</option>
              {q.data?.languages.map((v, i) => (
                <option value={i} key={v}>
                  {v}
                </option>
              ))}
            </select>
          </div>
          {!rows.length && q.isSuccess ? (
            <p>{t("No matching snippets.")}</p>
          ) : (
            <div>
              {(q.data?.languages ?? []).map((lang, i) => {
                const items = rows.filter((s) => s.language === i);
                return (
                  items.length > 0 && (
                    <section key={lang}>
                      <h3>
                        {t(
                          lang === "Python" ? "Python modules" : "SQL snippets",
                        )}
                      </h3>
                      <ul className="proj-items">
                        {items.map((s) => (
                          <li key={s.id}>
                            <button
                              className="btn ghost"
                              onClick={() => open(s)}
                            >
                              {s.name}
                            </button>{" "}
                            <span className="small muted">
                              {t(s.projectId ? "Project" : "Shared")} ·{" "}
                              {s.updatedBy}
                            </span>
                          </li>
                        ))}
                      </ul>
                    </section>
                  )
                );
              })}
            </div>
          )}
        </section>
        {!draft && (
          <section className="panel">
            <h2>{t("Write it once, use it in every pipeline")}</h2>
            <p>
              {t(
                "SQL snippets run against the input rows of a pipeline step or notebook.",
              )}
            </p>
            <p>
              {t(
                "Python modules can be imported in a Python step or notebook cell.",
              )}
            </p>
          </section>
        )}
        {draft && (
          <section className="panel">
            <h2>{draft.id ? draft.name : t("New snippet")}</h2>
            {!draft.id && (
              <details>
                <summary>{t("Snippet templates")}</summary>
                <div className="toolbar">
                  {q.data?.templates?.map((template) => (
                    <button
                      key={template.name}
                      onClick={() =>
                        open({
                          ...draft,
                          name: template.name,
                          description: template.description,
                          language: template.lang,
                          code: template.code,
                        })
                      }
                    >
                      {t(template.title)}
                    </button>
                  ))}
                </div>
              </details>
            )}
            <form
              onSubmit={(e) => {
                e.preventDefault();
                void a.run(async () => {
                  const item = draft.id
                    ? draft
                    : { ...draft, id: crypto.randomUUID() };
                  await api(
                    "/engineering/library" + (draft.id ? "/" + draft.id : ""),
                    draft.id ? "PUT" : "POST",
                    item,
                  );
                  set(undefined);
                  await q.refetch();
                  a.notify(t("Snippet saved."));
                });
              }}
            >
              <fieldset disabled={!q.data?.canEdit || a.busy}>
                <label>
                  {t("Name")}
                  <input
                    required
                    value={draft.name}
                    onChange={(e) => set({ ...draft, name: e.target.value })}
                  />
                </label>
                <label>
                  {t("Description")}
                  <input
                    value={draft.description}
                    onChange={(e) =>
                      set({ ...draft, description: e.target.value })
                    }
                  />
                </label>
                <label>
                  {q.data?.languages[draft.language]}
                  <textarea
                    aria-label={t("Snippet code")}
                    className="designer-code"
                    required
                    value={draft.code}
                    onChange={(e) => set({ ...draft, code: e.target.value })}
                  />
                </label>
              </fieldset>
              {q.data?.canEdit && (
                <button className="btn primary" disabled={a.busy}>
                  {t("Save snippet")}
                </button>
              )}
              <button type="button" onClick={() => set(undefined)}>
                {t("Close")}
              </button>
            </form>
            {draft.id && (
              <p className="muted small">
                {t("Updated")} {when(draft.updatedAt)} · {draft.updatedBy}
              </p>
            )}
            {draft.id && (
              <>
                <h3>{t("Try in a notebook")}</h3>
                <SourcePicker
                  source={src}
                  setSource={(s) => {
                    source(s);
                    pick([]);
                  }}
                  selected={picked}
                  choose={pick}
                  single
                />
                <button
                  disabled={a.busy || !picked.length}
                  onClick={() =>
                    a.run(async () => {
                      const res = await api<{ id: string }>(
                        "/engineering/library/" + draft.id + "/notebook",
                        "POST",
                        { connectionId: src, objectPath: picked[0].path },
                      );
                      location.assign("/notebooks/" + res.id);
                    })
                  }
                >
                  {t("Open in a notebook")}
                </button>
                {q.data?.canEdit &&
                  (confirm ? (
                    <>
                      <button
                        disabled={a.busy}
                        onClick={() =>
                          a.run(async () => {
                            await api(
                              "/engineering/library/" + draft.id,
                              "DELETE",
                            );
                            set(undefined);
                            await q.refetch();
                            a.notify(t("Snippet deleted."));
                          })
                        }
                      >
                        {t("Confirm delete")}
                      </button>
                      <button onClick={() => ask(false)}>{t("Keep")}</button>
                    </>
                  ) : (
                    <button onClick={() => ask(true)}>
                      {t("Delete snippet")}
                    </button>
                  ))}
              </>
            )}
          </section>
        )}
      </div>
    </>
  );
}
