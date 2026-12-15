import { t as uiText } from "./i18n";
import { useRef, useState } from "react";
import { useMutation, useQuery } from "@tanstack/react-query";
import { api, useConnections } from "./api";

type ObjectRef = { connectionId: string; objectPath: string };
type Option = {
  style: number;
  title: string;
  recommended: boolean;
  why: string;
  tables: string[];
};
type Plan = {
  description: string;
  overview: string[];
  steps: { title: string; why: string; link: string }[];
  profiles: {
    objectPath: string;
    rowsScanned: number;
    duplicateRows: number;
    isComplete: boolean;
  }[];
  shape: {
    modelId: string;
    roles: string[];
    relationships: string[];
    options: Option[];
    recommended: Option;
  };
};
type Result = {
  id: string;
  built: {
    object: string;
    outcome: string;
    pipelineId: string | null;
    ok: boolean;
  }[];
  notes: string[];
  scenarioName: string | null;
};
export function SourceObjects({
  id,
  name,
  selected,
  change,
}: {
  id: string;
  name: string;
  selected: ObjectRef[];
  change: (rows: ObjectRef[]) => void;
}) {
  const q = useQuery({
    queryKey: ["objects", id],
    queryFn: () =>
      api<{ objects: { path: string }[]; note: string; truncated: boolean }>(
        "/connections/" + id + "/objects",
      ),
  });
  const [search, filter] = useState("");
  const visible =
    q.data?.objects.filter((x) =>
      x.path.toLowerCase().includes(search.toLowerCase()),
    ) ?? [];
  const other = selected.filter((x) => x.connectionId !== id);
  const chosen = selected.filter((x) => x.connectionId === id);
  const add = (paths: string[]) =>
    change([
      ...other,
      ...Array.from(
        new Set([...chosen.map((x) => x.objectPath), ...paths]),
      ).map((objectPath) => ({ connectionId: id, objectPath })),
    ]);
  return (
    <section className="panel">
      <h3>{name}</h3>
      <input
        aria-label={"Search " + name}
        type="search"
        value={search}
        onChange={(e) => filter(e.target.value)}
      />
      <button type="button" onClick={() => add(visible.map((x) => x.path))}>
        {uiText("Select displayed tables")}
      </button>
      <button type="button" onClick={() => change(other)}>
        {uiText("Clear selection")}
      </button>
      {q.isLoading && <p role="status">{uiText("Loading tables…")}</p>}
      {q.error && <p role="alert">{q.error.message}</p>}
      {q.data?.note && <p>{q.data.note}</p>}
      <div className="objects">
        {visible.map((o) => (
          <label key={o.path}>
            <input
              type="checkbox"
              checked={chosen.some((x) => x.objectPath === o.path)}
              onChange={(e) =>
                e.target.checked
                  ? add([o.path])
                  : change(
                      selected.filter(
                        (x) => x.connectionId !== id || x.objectPath !== o.path,
                      ),
                    )
              }
            />
            {o.path}
          </label>
        ))}
      </div>
    </section>
  );
}
export function ProjectNew() {
  const q = useConnections();
  const params = new URLSearchParams(location.search);
  const [sources, select] = useState<string[]>(() =>
      params.has("source") ? [params.get("source")!] : [],
    ),
    [objects, pick] = useState<ObjectRef[]>([]);
  const [name, setName] = useState(params.get("name") ?? ""),
    [description, describe] = useState(""),
    [color, paint] = useState("#0b6fd1"),
    [move, moveSet] = useState(false);
  const [target, dst] = useState(""),
    [schema, namespace] = useState("dw"),
    [schedule, rate] = useState(1),
    [time, at] = useState("02:00");
  const [plan, review] = useState<Plan | null>(null),
    [style, choose] = useState(0);
  const selectionRevision = useRef(0);
  const analyze = useMutation({
    mutationFn: async () => {
      const revision = selectionRevision.current;
      const result = await api<Plan>("/projects/analyze", "POST", objects);
      return { revision, result };
    },
    onSuccess: ({ revision, result: p }) => {
      if (selectionRevision.current !== revision) return;
      review(p);
      choose(p.shape.recommended.style);
      if (!description) describe(p.description);
      if (!name) setName(objects[0]?.objectPath.split(".").pop() ?? "");
    },
  });
  const start = useMutation({
    mutationFn: () =>
      api<Result>("/projects/start", "POST", {
        name,
        description,
        color,
        objects,
        moveConnections: move,
        modelId: plan?.shape.modelId ?? null,
        shape: style,
        targetConnectionId: target || null,
        schema,
        schedule,
        nightlyTime: time,
      }),
  });
  function change(rows: ObjectRef[]) {
    selectionRevision.current++;
    review(null);
    pick(rows);
  }
  const error = q.error ?? analyze.error ?? start.error;
  if (start.data)
    return (
      <>
        <h1>{uiText("Project created")}</h1>
        <section className="panel">
          {start.data.built.map((b) => (
            <p key={b.object}>
              {b.pipelineId ? (
                <a href={"/pipelines/" + b.pipelineId}>{b.object}</a>
              ) : (
                b.object
              )}{" "}
              · {b.outcome}
            </p>
          ))}
          {start.data.notes.map((n) => (
            <p key={n}>{n}</p>
          ))}
          <a className="btn primary" href={"/projects/" + start.data.id}>
            {uiText("Open the project")}
          </a>
        </section>
      </>
    );
  return (
    <>
      <div className="page-head">
        <h1>{uiText("New project")}</h1>
        <a className="btn" href="/projects">
          {uiText("Projects")}
        </a>
      </div>
      {error && (
        <p className="notice bad" role="alert">
          {error.message}
        </p>
      )}
      <section className="panel">
        <h2>{uiText("Project details")}</h2>
        <div className="form-grid">
          <label>
            {uiText("Name")}
            <input
              maxLength={80}
              value={name}
              onChange={(e) => setName(e.target.value)}
            />
          </label>
          <label>
            {uiText("Description")}
            <input
              maxLength={500}
              value={description}
              onChange={(e) => describe(e.target.value)}
            />
          </label>
          <label>
            {uiText("Colour")}
            <input
              type="color"
              value={color}
              onChange={(e) => paint(e.target.value)}
            />
          </label>
        </div>
      </section>
      <section className="panel">
        <h2>{uiText("Source connections")}</h2>
        <a href="/data-sources?returnUrl=%2Fprojects%2Fnew">
          {uiText("Add a source connection")}
        </a>
        {q.data
          ?.filter((c) => c.canRead)
          .map((c) => (
            <label key={c.id}>
              <input
                type="checkbox"
                checked={sources.includes(c.id)}
                onChange={(e) => {
                  select(
                    e.target.checked
                      ? [...sources, c.id]
                      : sources.filter((x) => x !== c.id),
                  );
                  change(objects.filter((x) => x.connectionId !== c.id));
                }}
              />
              {c.name}
            </label>
          ))}
      </section>
      {sources.map((id) => (
        <SourceObjects
          key={id}
          id={id}
          name={q.data?.find((c) => c.id === id)?.name ?? "Source"}
          selected={objects}
          change={change}
        />
      ))}
      <button
        className="btn"
        disabled={!objects.length || analyze.isPending}
        onClick={() => analyze.mutate()}
      >
        {analyze.isPending ? "Analyzing…" : "Analyze selected tables"}
      </button>
      {plan && (
        <section className="panel">
          <h2>{uiText("Recommended design")}</h2>
          {plan.overview.map((x) => (
            <p key={x}>{x}</p>
          ))}
          {plan.shape.options.map((o) => (
            <label key={o.style}>
              <input
                type="radio"
                checked={style === o.style}
                onChange={() => choose(o.style)}
              />
              <b>{o.title}</b> {o.why}
            </label>
          ))}
          <details>
            <summary>{uiText("Tables and relationships")}</summary>
            {[...plan.shape.roles, ...plan.shape.relationships].map((x, i) => (
              <p key={i}>{x}</p>
            ))}
          </details>
          <details>
            <summary>{uiText("Data profiling")}</summary>
            {plan.profiles.map((p) => (
              <p key={p.objectPath}>
                {p.objectPath} · {p.rowsScanned} {uiText("rows scanned ·")}{" "}
                {p.duplicateRows} {uiText("duplicate rows")}
              </p>
            ))}
          </details>
          {plan.steps.map((s) => (
            <p key={s.title}>
              <a href={s.link}>{s.title}</a> · {s.why}
            </p>
          ))}
        </section>
      )}
      <section className="panel">
        <h2>{uiText("Warehouse and refresh")}</h2>
        <div className="form-grid">
          <label>
            {uiText("Destination")}
            <select value={target} onChange={(e) => dst(e.target.value)}>
              <option value="">{uiText("Not now")}</option>
              {q.data
                ?.filter((c) => c.canWrite)
                .map((c) => (
                  <option key={c.id} value={c.id}>
                    {c.name}
                  </option>
                ))}
            </select>
          </label>
          <label>
            {uiText("Schema")}
            <input value={schema} onChange={(e) => namespace(e.target.value)} />
          </label>
          <label>
            {uiText("Refresh")}
            <select
              value={schedule}
              onChange={(e) => rate(Number(e.target.value))}
            >
              <option value={1}>{uiText("Nightly")}</option>
              <option value={2}>{uiText("Hourly")}</option>
              <option value={0}>{uiText("Only when I run it")}</option>
            </select>
          </label>
          {schedule === 1 && (
            <label>
              {uiText("At")}
              <input
                type="time"
                value={time}
                onChange={(e) => at(e.target.value)}
              />
            </label>
          )}
        </div>
        <label>
          <input
            type="checkbox"
            checked={move}
            onChange={(e) => moveSet(e.target.checked)}
          />
          {uiText("Move selected connections into this project")}
        </label>
        <button
          className="btn primary"
          disabled={
            !name.trim() ||
            start.isPending ||
            analyze.isPending ||
            (!!target && !plan)
          }
          onClick={() => start.mutate()}
        >
          {uiText("Create project")}
        </button>
      </section>
    </>
  );
}
