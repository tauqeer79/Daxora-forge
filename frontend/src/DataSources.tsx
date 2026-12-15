import { useState, type FormEvent } from "react";
import { useQuery, useMutation, useQueryClient } from "@tanstack/react-query";
import { api } from "./api";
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
export function DataSources() {
  const cache = useQueryClient();
  const list = useQuery({
    queryKey: ["connection-manager"],
    queryFn: () => api<Data>(manager),
  });
  const [draft, set] = useState<Draft | null>(null),
    [secret, secretSet] = useState(""),
    [search, filter] = useState(""),
    [message, notify] = useState("");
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
    set(null);
    secretSet("");
  }
  function setting(key: string, value: string) {
    set((v) =>
      v ? { ...v, settings: { ...v.settings, [key]: value } } : null,
    );
  }
  function edit(row: Row) {
    action.mutate(async () => {
      secretSet("");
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
      const back = new URLSearchParams(location.search).get("returnUrl");
      if (back) {
        const dest = new URL(back, location.origin);
        if (dest.origin === location.origin) {
          dest.searchParams.set("source", saved.id);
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
    const r = await api<{ success: boolean; message: string }>(
      path,
      "POST",
      input,
    );
    notify((r.success ? "Test succeeded. " : "Test failed. ") + r.message);
  }
  const err = list.error ?? action.error;
  return (
    <>
      <div className="page-head">
        <div>
          <h1>Data Sources</h1>
          <p className="muted">Connections to databases, files and APIs.</p>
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
            + Add connection
          </button>
        )}
      </div>
      {err && (
        <div role="alert" className="notice bad">
          {err.message}
        </div>
      )}
      {message && (
        <div role="status" className="notice">
          {message}
        </div>
      )}
      {list.isLoading && <p role="status">Loading connections…</p>}
      {draft && d && (
        <form className="panel" onSubmit={save}>
          <div className="panel-head">
            <h2>{draft.id ? "Edit connection" : "Add connection"}</h2>
            <button type="button" onClick={close}>
              Cancel
            </button>
          </div>
          <div className="form-grid">
            <label>
              Connector
              <select
                disabled={!!draft.id}
                value={d.key}
                onChange={(e) => {
                  const x = list.data!.connectors.find(
                    (k) => k.key === e.target.value,
                  )!;
                  set(fresh(x));
                  secretSet("");
                }}
              >
                {list.data?.connectors.map((x) => (
                  <option key={x.key} value={x.key}>
                    {x.displayName}
                  </option>
                ))}
              </select>
            </label>
            <label>
              Name
              <input
                required
                value={draft.name}
                onChange={(e) => set({ ...draft, name: e.target.value })}
              />
            </label>
            <label>
              Description
              <input
                value={draft.description}
                onChange={(e) => set({ ...draft, description: e.target.value })}
              />
            </label>
            <label>
              Role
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
            {d.fields.filter(visible).map((f) => (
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
                    <option value="">Choose</option>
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
                    placeholder={f.placeholder ?? undefined}
                    autoComplete={f.kind === "Secret" ? "new-password" : "off"}
                    value={
                      f.kind === "Secret"
                        ? secret
                        : (draft.settings[f.key] ?? "")
                    }
                    onChange={(e) =>
                      f.kind === "Secret"
                        ? secretSet(e.target.value)
                        : setting(f.key, e.target.value)
                    }
                  />
                )}
                {f.help && <small>{f.help}</small>}
              </label>
            ))}
          </div>
          <div className="toolbar">
            <button
              type="button"
              disabled={action.isPending}
              onClick={() =>
                action.mutate(() =>
                  test(manager + "/test", {
                    ...draft,
                    newSecret: secret || null,
                  }),
                )
              }
            >
              Test draft
            </button>
            <button className="btn primary" disabled={action.isPending}>
              Save connection
            </button>
          </div>
        </form>
      )}
      <section className="panel">
        <div className="toolbar">
          <input
            aria-label="Search connections"
            type="search"
            placeholder="Search connections"
            value={search}
            onChange={(e) => filter(e.target.value)}
          />
        </div>
        <div className="scroll">
          <table className="data">
            <thead>
              <tr>
                <th>Name</th>
                <th>Connector</th>
                <th>Role</th>
                <th>Owner</th>
                <th>Status</th>
                <th>Actions</th>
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
                        Test
                      </button>
                      {c.canEdit && (
                        <button onClick={() => edit(c)}>Edit</button>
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
                          Clone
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
                    </td>
                  </tr>
                ))}
            </tbody>
          </table>
        </div>
      </section>
    </>
  );
}
