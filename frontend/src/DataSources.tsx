import { PagedTable } from "./PagedTable";
import { t as uiText } from "./i18n";
import { useEffect, useRef, useState, type FormEvent } from "react";
import { useQuery, useMutation, useQueryClient } from "@tanstack/react-query";
import { api } from "./api";
import { CircleCheck, CircleAlert, RefreshCw } from "lucide-react";
import "./connection-result.css";
type Field = {
  key: string;
  label: string;
  kind: string;
  required: boolean;
  initial: string | null;
  placeholder: string | null;
  help: string | null;
  choices: string[] | null;
  visibleWhen: string | null;
};
type Descriptor = {
  key: string;
  displayName: string;
  roles: number;
  summary: string;
  fileExtensions: string[];
  fields: Field[];
};
type Row = {
  id: string;
  name: string;
  description: string;
  connectorKey: string;
  connectorName: string;
  role: number;
  ownerName: string;
  isDisabled: boolean;
  canEdit: boolean;
  lastTestSucceeded: boolean | null;
};
type Draft = {
  id?: string;
  name: string;
  description: string;
  connectorKey: string;
  role: number;
  settings: Record<string, string>;
  hasSecret?: boolean;
};
type Data = {
  canCreate: boolean;
  canWriteTest: boolean;
  connections: Row[];
  connectors: Descriptor[];
};
const manager = "/connection-manager";
function fresh(d: Descriptor): Draft {
  return {
    name: "",
    description: "",
    connectorKey: d.key,
    role: d.roles & 1 ? 1 : 2,
    settings: Object.fromEntries(
      d.fields
        .filter((f) => f.kind !== "Secret" && f.initial !== null)
        .map((f) => [f.key, f.initial!]),
    ),
  };
}
export function DataSources({
  slot,
  done,
}: { slot?: 1 | 2; done?: (id?: string) => void } = {}) {
  function create(d: Descriptor) {
    return { ...fresh(d), ...(slot ? { role: slot } : {}) };
  }
  const cache = useQueryClient();
  const list = useQuery({
    queryKey: ["connection-manager"],
    queryFn: () => api<Data>(manager),
  });
  const [draft, set] = useState<Draft | null>(null),
    [secret, secretSet] = useState(""),
    [search, filter] = useState(""),
    [message, notify] = useState("");
  const [result, showResult] = useState<{ok:boolean;message:string}>();
  const [catalog, setCatalog] = useState<string[]>([]);
  const [loading, setLoading] = useState(false);
  const [manual, setManual] = useState(false);
  const sequence = useRef(0);
  const requested = useRef(false);
  const sql = draft?.connectorKey === "sqlserver";
  const integrated = draft?.settings.auth === "Windows Integrated";
  const ready = !!(sql && draft?.settings.host?.trim() && (integrated ||
    (draft.settings.username?.trim() && (secret || draft.hasSecret))));
  function clearResult() {
    sequence.current++;
    showResult(undefined);
    notify("");
    setLoading(false);
  }
  function resetCatalog() {
    clearResult();
    setCatalog([]);
    setManual(false);
    requested.current=false;
  }
  async function loadDatabases(force=false) {
    if(!draft || !ready || loading || (requested.current && !force)) return;
    clearResult();
    requested.current=true;
    const current=sequence.current;
    setLoading(true);
    try {
      const names=await api<string[]>(manager+"/databases","POST",{...draft,newSecret:secret || null});
      if(current!==sequence.current) return;
      setCatalog(names);
      setManual(!names.length);
      if(!names.length) showResult({ok:false,message:uiText("No accessible user databases were returned. Check permissions or enter a database name.")});
      else if(!draft.settings.database && names.length===1)
        set(v=>v?{...v,settings:{...v.settings,database:names[0]}}:v);
    } catch(error) {
      if(current!==sequence.current) return;
      setCatalog([]);
      setManual(true);
      showResult({ok:false,message:(error as Error).message});
    } finally { if(current===sequence.current) setLoading(false); }
  }
  useEffect(()=>{
    if(ready && integrated) {
      const timer=setTimeout(()=>void loadDatabases(),650);
      return ()=>clearTimeout(timer);
    }
  },[ready,integrated,draft?.settings,draft?.id]);
  const [deleting, setDeleting] = useState<Row>();
  const [writeTest, setWriteTest] = useState<Row>();
  const [report, setReport] = useState<{
    steps: { name: string; ok: boolean; skipped: boolean; detail: string }[];
    tablesLeft: string[];
  }>();
  const [probe, setProbe] = useState<{
    format: string;
    records: number;
    recordsPath: string;
    suggested: Record<string, string>;
    notes: string[];
  }>();
  const [connectorFilter, searchConnectors] = useState("");
  const openDraft = useRef(
    !!slot || new URLSearchParams(location.search).get("new") === "1",
  );
  useEffect(() => {
    const first = list.data?.connectors.find((d) => !slot || d.roles & slot);
    if (openDraft.current && list.data?.canCreate && first) {
      openDraft.current = false;
      set(create(first));
    }
  }, [list.data, slot]);
  const matches =
    list.data?.connectors.filter(
      (x) =>
        (!slot || x.roles & slot) &&
        x.displayName
          .toLowerCase()
          .includes(connectorFilter.trim().toLowerCase()),
    ) ?? [];
  const d = list.data?.connectors.find((k) => k.key === draft?.connectorKey);
  const action = useMutation({
    mutationFn: (run: () => Promise<void>) => run(),
  });
  const reload = async () => {
    await Promise.all([
      cache.invalidateQueries({ queryKey: ["connection-manager"] }),
      cache.invalidateQueries({ queryKey: ["connections"] }),
    ]);
  };
  function close() {
    resetCatalog();
    searchConnectors("");
    setProbe(undefined);
    set(null);
    secretSet("");
  }
  function setting(key: string, value: string) {
    if(key==="database") clearResult();
    else resetCatalog();
    set((v) =>
      v ? { ...v, settings: { ...v.settings, [key]: value } } : null,
    );
  }
  function edit(row: Row) {
    resetCatalog();
    action.mutate(async () => {
      secretSet("");
      setProbe(undefined);
      set(await api<Draft>(manager + "/" + row.id));
    });
  }
  function save(event: FormEvent) {
    event.preventDefault();
    if (!draft) return;
    action.mutate(async () => {
      const saved = await api<{ id: string }>("/connections", "POST", {
        ...draft,
        newSecret: secret || null,
      });
      if (done) {
        await reload();
        done(saved.id);
        return;
      }
      const back = new URLSearchParams(location.search).get("returnUrl");
      if (back) {
        const dest = new URL(back, location.origin);
        if (dest.origin === location.origin) {
          const slot = new URLSearchParams(location.search).get("slot");
          dest.searchParams.set(
            slot === "target" ? "target" : "source",
            saved.id,
          );
          location.assign(dest);
          return;
        }
      }
      close();
      await reload();
      notify("Connection saved.");
    });
  }
  function visible(f: Field) {
    if (!f.visibleWhen) return true;
    const [key, value] = f.visibleWhen.split("=");
    return draft?.settings[key]?.toLowerCase() === value?.toLowerCase();
  }
  async function test(path: string, input?: unknown) {
    clearResult();
    const current=sequence.current;
    try {
    const r = await api<{ success: boolean; message: string }>(
      path,
      "POST",
      input,
    );
    if(current===sequence.current) showResult({ok:r.success,message:r.message});
    } catch(error) {
      if(current===sequence.current) showResult({ok:false,message:(error as Error).message});
    }
  }
  const err = list.error ?? action.error;
  const feedback=result && <div role={result.ok?"status":"alert"} className={"connection-result "+(result.ok?"connected":"failed")}>
    {result.ok?<CircleCheck aria-hidden/>:<CircleAlert aria-hidden/>}
    <div><strong>{uiText(result.ok?"Test succeeded.":"Connection failed")}</strong>
      <div dir="auto">{result.message}</div></div>
  </div>;
  return (
    <>
      {slot && !list.isLoading && !draft && (
        <p role="alert">
          {uiText("No compatible connection available")}{" "}
          <button onClick={() => done?.()}>{uiText("Cancel")}</button>
        </p>
      )}
      {!slot && (
        <div className="page-head">
          <div>
            <h1>{uiText("Data Sources")}</h1>
            <p className="muted">
              {uiText("Connections to databases, files and APIs.")}
            </p>
          </div>
          {list.data?.canCreate && (
            <button
              className="btn primary"
              onClick={() => {
                const first = list.data.connectors[0];
                if (first) {
                  close();
                  set(fresh(first));
                }
              }}
            >
              {uiText("+ Add connection")}
            </button>
          )}
        </div>
      )}
      {err && (
        <div role="alert" className="notice bad">
          {err.message}
        </div>
      )}
      {!draft && feedback}
      {message && (
        <div role="status" className="notice">
          {message}
        </div>
      )}
      {list.isLoading && <p role="status">{uiText("Loading connections…")}</p>}
      {draft && d && (
        <form className="panel" onSubmit={save}>
          <div className="panel-head">
            <h2>{draft.id ? "Edit connection" : "Add connection"}</h2>
            <button
              type="button"
              disabled={action.isPending}
              onClick={() => (done ? done() : close())}
            >
              {uiText("Cancel")}
            </button>
          </div>
          <div className="form-grid">
            {!draft.id && (
              <label>
                {uiText("Find connector")}
                <input
                  type="search"
                  className="connector-search"
                  placeholder={uiText("Search by database or file type")}
                  autoComplete="off"
                  value={connectorFilter}
                  onChange={(e) => searchConnectors(e.target.value)}
                />
                {!matches.length && (
                  <span role="status">{uiText("No connector matches")}</span>
                )}
              </label>
            )}
            <label>
              {uiText("Connector")}
              <select
                aria-label={uiText("Connector")}
                disabled={!!draft.id}
                value={matches.some((x) => x.key === d.key) ? d.key : ""}
                onChange={(e) => {
                  const x = list.data!.connectors.find(
                    (k) => k.key === e.target.value,
                  )!;
                  searchConnectors("");
                  resetCatalog();
                  set(create(x));
                  secretSet("");
                }}
              >
                {!matches.some((x) => x.key === d.key) && (
                  <option value="" disabled>
                    {uiText("Choose")}
                  </option>
                )}
                {matches.map((x) => (
                  <option key={x.key} value={x.key}>
                    {x.displayName}
                  </option>
                ))}
              </select>
            </label>
            <label>
              {uiText("Name")}
              <input
                required
                value={draft.name}
                onChange={(e) => set({ ...draft, name: e.target.value })}
              />
            </label>
            <label>
              {uiText("Description")}
              <input placeholder={uiText("Optional")}
                value={draft.description}
                onChange={(e) => set({ ...draft, description: e.target.value })}
              />
            </label>
            <label hidden={!!slot}>
              {uiText("Role")}
              <select
                value={draft.role}
                onChange={(e) =>
                  set({ ...draft, role: Number(e.target.value) })
                }
              >
                {[
                  [1, "Source"],
                  [2, "Destination"],
                  [3, "Both"],
                ]
                  .filter(([r]) => (d.roles & Number(r)) === r)
                  .map(([r, label]) => (
                    <option key={r} value={r}>
                      {label}
                    </option>
                  ))}
              </select>
            </label>
            {d.fields.filter(f=>visible(f) && !(sql && f.key==="database")).map((f) => (
              <label key={f.key}>
                {f.label}
                {f.kind === "Boolean" ? (
                  <input
                    type="checkbox"
                    checked={draft.settings[f.key]?.toLowerCase() === "true"}
                    onChange={(e) => setting(f.key, String(e.target.checked))}
                  />
                ) : f.kind === "Choice" ? (
                  <select
                    required={f.required}
                    value={draft.settings[f.key] ?? ""}
                    onChange={(e) => setting(f.key, e.target.value)}
                  >
                    <option value="">{uiText("Choose")}</option>
                    {f.choices?.map((x) => (
                      <option key={x}>{x}</option>
                    ))}
                  </select>
                ) : f.kind === "UploadedFile" ? (
                  <input
                    type="file"
                    accept={d.fileExtensions.join(",")}
                    onChange={(e) => {
                      const file = e.target.files?.[0];
                      if (file)
                        action.mutate(async () => {
                          const form = new FormData();
                          form.append("file", file);
                          const r = await api<{
                            token: string;
                            originalName: string;
                            size: number;
                          }>(
                            manager +
                              "/" +
                              encodeURIComponent(d.key) +
                              "/upload",
                            "POST",
                            form,
                          );
                          set((v) =>
                            v
                              ? {
                                  ...v,
                                  name: v.name || file.name,
                                  settings: {
                                    ...v.settings,
                                    [f.key]: r.token,
                                    originalName: r.originalName,
                                    fileSize: String(r.size),
                                    uploadedAt: new Date().toISOString(),
                                  },
                                }
                              : null,
                          );
                        });
                    }}
                  />
                ) : (
                  <input
                    type={
                      f.kind === "Secret"
                        ? "password"
                        : f.kind === "Number"
                          ? "number"
                          : f.kind === "Url"
                            ? "url"
                            : "text"
                    }
                    required={
                      f.required && !(f.kind === "Secret" && draft.hasSecret)
                    }
                    onBlur={()=>{if(sql && ready && !integrated && !draft.id) void loadDatabases()}}
                    placeholder={f.placeholder ?? undefined}
                    autoComplete={f.kind === "Secret" ? "new-password" : "off"}
                    value={
                      f.kind === "Secret"
                        ? secret
                        : (draft.settings[f.key] ?? "")
                    }
                    onChange={(e) =>
                      f.kind === "Secret"
                        ? (resetCatalog(),secretSet(e.target.value))
                        : setting(f.key, e.target.value)
                    }
                  />
                )}
                {f.help && <small>{f.help}</small>}
              </label>
            ))}
            {sql && <div className="database-picker">
              <label htmlFor="sql-catalog">{uiText("Database")}</label>
              <div>
                {manual ? <input id="sql-catalog" required value={draft.settings.database??""}
                  onChange={e=>setting("database",e.target.value)}/> :
                <select id="sql-catalog" required value={draft.settings.database??""}
                  onFocus={()=>void loadDatabases()}
                  onChange={e=>setting("database",e.target.value)}>
                  <option value="">{uiText(loading?"Loading databases…":ready?"Select a database":"Enter server and sign-in details")}</option>
                  {draft.settings.database && !catalog.includes(draft.settings.database) && <option>{draft.settings.database}</option>}
                  {catalog.map(name=><option key={name} value={name}>{name}</option>)}
                </select>}
                <button type="button" title={uiText("Refresh databases")} aria-label={uiText("Refresh databases")}
                  disabled={!ready || loading} onClick={()=>void loadDatabases(true)}><RefreshCw size={16}/></button>
              </div>
              <button type="button" className="manual-entry" onClick={()=>setManual(!manual)}>
                {uiText(manual?"Choose from list":"Enter database manually")}
              </button>
            </div>}
          </div>
          {feedback}
          <div className="toolbar">
            <button
              type="button"
              disabled={action.isPending || loading}
              onClick={() =>
                action.mutate(() =>
                  test(manager + "/test", {
                    ...draft,
                    newSecret: secret || null,
                  }),
                )
              }
            >
              {uiText(action.isPending ? "Working…" : "Test connection")}
            </button>
            {d.key.toLowerCase() === "rest" && (
              <button
                type="button"
                disabled={action.isPending}
                onClick={() =>
                  action.mutate(async () => {
                    setProbe(
                      await api(manager + "/probe", "POST", {
                        ...draft,
                        newSecret: secret || null,
                      }),
                    );
                  })
                }
              >
                {uiText("Detect settings")}
              </button>
            )}
            {probe && (
              <div>
                <p>
                  {probe.format} · {probe.records} {uiText("records")} ·{" "}
                  {probe.recordsPath}
                </p>
                <p>{probe.notes.join(" ")}</p>
                <button
                  type="button"
                  onClick={() => {
                    set({
                      ...draft,
                      settings: { ...draft.settings, ...probe.suggested },
                    });
                    setProbe(undefined);
                  }}
                >
                  {uiText("Apply suggested settings")}
                </button>
              </div>
            )}
            <button className="btn primary" disabled={action.isPending}>
              {uiText("Save connection")}
            </button>
          </div>
        </form>
      )}
      {!slot && (
        <>
          <section className="panel">
            <div className="toolbar">
              <input
                aria-label={uiText("Search connections")}
                type="search"
                placeholder={uiText("Search connections")}
                value={search}
                onChange={(e) => filter(e.target.value)}
              />
            </div>
            <div className="scroll">
              <PagedTable className="data">
                <thead>
                  <tr>
                    <th>{uiText("Name")}</th>
                    <th>{uiText("Connector")}</th>
                    <th>{uiText("Role")}</th>
                    <th>{uiText("Owner")}</th>
                    <th>{uiText("Status")}</th>
                    <th>{uiText("Actions")}</th>
                  </tr>
                </thead>
                <tbody>
                  {list.data?.connections
                    .filter((c) =>
                      (c.name + " " + c.connectorName)
                        .toLowerCase()
                        .includes(search.toLowerCase()),
                    )
                    .map((c) => (
                      <tr key={c.id}>
                        <td>{c.name}</td>
                        <td>{c.connectorName}</td>
                        <td>{["", "Source", "Destination", "Both"][c.role]}</td>
                        <td>{c.ownerName}</td>
                        <td>
                          {c.isDisabled
                            ? "Disabled"
                            : c.lastTestSucceeded == null
                              ? "Untested"
                              : c.lastTestSucceeded
                                ? "Passed"
                                : "Failed"}
                        </td>
                        <td>
                          <button
                            disabled={action.isPending}
                            onClick={() =>
                              action.mutate(async () => {
                                await test("/connections/" + c.id + "/test");
                                await reload();
                              })
                            }
                          >
                            {uiText("Test")}
                          </button>
                          {c.canEdit && (
                            <button onClick={() => edit(c)}>
                              {uiText("Edit")}
                            </button>
                          )}
                          {list.data?.canCreate && (
                            <button
                              disabled={action.isPending}
                              onClick={() =>
                                action.mutate(async () => {
                                  await api(
                                    manager + "/" + c.id + "/clone",
                                    "POST",
                                  );
                                  await reload();
                                })
                              }
                            >
                              {uiText("Clone")}
                            </button>
                          )}
                          {c.canEdit && (
                            <button
                              disabled={action.isPending}
                              onClick={() =>
                                action.mutate(async () => {
                                  await api(
                                    manager + "/" + c.id + "/activation",
                                    "POST",
                                    { disabled: !c.isDisabled },
                                  );
                                  await reload();
                                })
                              }
                            >
                              {c.isDisabled ? "Enable" : "Disable"}
                            </button>
                          )}
                          {c.canEdit && (
                            <button onClick={() => setDeleting(c)}>
                              {uiText("Delete")}
                            </button>
                          )}
                          {list.data?.canWriteTest &&
                            !c.isDisabled &&
                            (c.role & 2) !== 0 && (
                              <button
                                onClick={() => {
                                  setReport(undefined);
                                  setWriteTest(c);
                                }}
                              >
                                {uiText("Write test")}
                              </button>
                            )}
                        </td>
                      </tr>
                    ))}
                </tbody>
              </PagedTable>
            </div>
          </section>
          {deleting && (
            <section className="notice">
              <p>
                {uiText("Delete connection")} {deleting.name}?
              </p>
              <button
                disabled={action.isPending}
                onClick={() =>
                  action.mutate(async () => {
                    await api(manager + "/" + deleting.id, "DELETE");
                    setDeleting(undefined);
                    await reload();
                  })
                }
              >
                {uiText("Confirm delete")}
              </button>
              <button onClick={() => setDeleting(undefined)}>
                {uiText("Cancel")}
              </button>
            </section>
          )}
          {writeTest && (
            <section className="panel">
              <h2>
                {uiText("Write test")} · {writeTest.name}
              </h2>
              <p>
                {uiText(
                  "Exercise destination load modes using temporary df_selftest tables.",
                )}
              </p>
              <form
                onSubmit={(e) => {
                  e.preventDefault();
                  const data = new FormData(e.currentTarget);
                  action.mutate(async () =>
                    setReport(
                      await api(
                        manager + "/" + writeTest.id + "/write-test",
                        "POST",
                        {
                          rows: Number(data.get("rows")),
                          schema: data.get("schema"),
                        },
                      ),
                    ),
                  );
                }}
              >
                <label>
                  {uiText("Rows")}
                  <input
                    type="number"
                    required
                    min={1}
                    name="rows"
                    defaultValue={50000}
                  />
                </label>
                <label>
                  {uiText("Schema")}
                  <input name="schema" />
                </label>
                <button disabled={action.isPending}>
                  {uiText("Run write test")}
                </button>
                <button type="button" onClick={() => setWriteTest(undefined)}>
                  {uiText("Close")}
                </button>
              </form>
              {report && (
                <>
                  <PagedTable>
                    <tbody>
                      {report.steps.map((step, i) => (
                        <tr key={i}>
                          <th>{step.name}</th>
                          <td>
                            {step.skipped
                              ? uiText("Skipped")
                              : step.ok
                                ? uiText("Passed")
                                : uiText("Failed")}
                          </td>
                          <td>{step.detail}</td>
                        </tr>
                      ))}
                    </tbody>
                  </PagedTable>
                  <p>{report.tablesLeft.join(", ")}</p>
                </>
              )}
            </section>
          )}
        </>
      )}
    </>
  );
}
