import { useState } from "react";
import { useQuery, useMutation } from "@tanstack/react-query";
import { api } from "./api";
type Role = { value: number; name: string };
type User = {
  id: string;
  userName: string;
  displayName: string;
  email: string;
  role: number;
  isDisabled: boolean;
  isLockedOut: boolean;
  canSeeSensitive: boolean;
  lastLoginAt: string | null;
};
type Mapping = { group: string; role: number };
type Identity = {
  roleMappings: Mapping[];
  groupsClaim: string;
  requireMappedGroup: boolean;
  hasToken: boolean;
  scimTokenCreatedAt: string | null;
  scimTokenCreatedBy: string;
  scimLastUsedAt: string | null;
  path: string;
  oidc: boolean;
  saml: boolean;
  windows: boolean;
};
const root = "/admin/users";
export function AdminUsers() {
  const q = useQuery({
    queryKey: ["admin-users"],
    queryFn: () =>
      api<{ users: User[]; roles: Role[]; identity: Identity }>(root),
  });
  const [edit, setEdit] = useState<User | "new" | null>(null),
    [reset, setReset] = useState<User | null>(null),
    [term, search] = useState(""),
    [role, filterRole] = useState(""),
    [status, filterStatus] = useState("");
  const [mappings, map] = useState<Mapping[] | null>(null),
    [claim, setClaim] = useState<string | null>(null),
    [strict, setStrict] = useState<boolean | null>(null),
    [token, showToken] = useState<string | null>(null);
  const save = useMutation({
    mutationFn: async ({ path, body }: { path: string; body?: unknown }) => {
      if (path === "/scim/create") {
        const result = await api<{ token: string }>(root + path, "POST");
        showToken(result.token);
      } else await api(root + path, "POST", body);
    },
    onSuccess: async (_, v) => {
      setEdit(null);
      setReset(null);
      if (v.path === "/scim/revoke") showToken(null);
      await q.refetch();
    },
  });
  const action = (path: string, body?: unknown) => save.mutate({ path, body });
  const data = q.data;
  if (!data)
    return (
      <>
        <h1>Users</h1>
        <p role={q.error ? "alert" : "status"}>
          {q.error?.message ?? "Loading users…"}
        </p>
      </>
    );
  const id = data.identity;
  const rows = mappings ?? id.roleMappings;
  const roleOptions = data.roles.map((r) => (
    <option key={r.value} value={r.value}>
      {r.name}
    </option>
  ));
  const visible = data.users.filter(
    (u) =>
      (u.userName + " " + u.displayName + " " + u.email)
        .toLowerCase()
        .includes(term.toLowerCase()) &&
      (!role || String(u.role) === role) &&
      (!status ||
        (status === "disabled"
          ? u.isDisabled
          : status === "locked"
            ? u.isLockedOut && !u.isDisabled
            : !u.isDisabled && !u.isLockedOut)),
  );
  return (
    <>
      <div className="page-head">
        <div>
          <h1>Users</h1>
          <p className="muted">Manage accounts, roles and access.</p>
        </div>
        <button className="btn primary" onClick={() => setEdit("new")}>
          + Add user
        </button>
      </div>
      {save.error && (
        <div role="alert" className="notice bad">
          {save.error.message}
        </div>
      )}
      <div className="kpis">
        {[
          ["Active accounts", data.users.filter((u) => !u.isDisabled).length],
          [
            "Administrators",
            data.users.filter((u) => u.role === 0 && !u.isDisabled).length,
          ],
          [
            "Locked out",
            data.users.filter((u) => u.isLockedOut && !u.isDisabled).length,
          ],
          ["Disabled", data.users.filter((u) => u.isDisabled).length],
        ].map(([label, value]) => (
          <div className="kpi" key={label}>
            <span>{label}</span>
            <b>{value}</b>
          </div>
        ))}
      </div>
      {edit && (
        <form
          key={edit === "new" ? "new" : edit.id}
          className="panel"
          onSubmit={(e) => {
            e.preventDefault();
            const f = new FormData(e.currentTarget);
            action(edit === "new" ? "" : "/" + edit.id + "/edit", {
              ...Object.fromEntries(f),
              role: Number(f.get("role")),
            });
          }}
        >
          <h2>{edit === "new" ? "New user" : "Edit user"}</h2>
          <div className="form-grid">
            {edit === "new" && (
              <label>
                Username
                <input required name="userName" autoComplete="off" />
              </label>
            )}
            <label>
              Display name
              <input
                name="displayName"
                required
                defaultValue={edit === "new" ? "" : edit.displayName}
              />
            </label>
            <label>
              Email
              <input
                type="email"
                name="email"
                defaultValue={edit === "new" ? "" : edit.email}
              />
            </label>
            <label>
              Role
              <select
                name="role"
                defaultValue={
                  edit === "new"
                    ? data.roles[data.roles.length - 1].value
                    : edit.role
                }
              >
                {roleOptions}
              </select>
            </label>
            {edit === "new" && (
              <label>
                Initial password
                <input
                  type="password"
                  required
                  name="password"
                  autoComplete="new-password"
                />
              </label>
            )}
          </div>
          <button className="btn primary" disabled={save.isPending}>
            {edit === "new" ? "Create user" : "Save"}
          </button>
          <button type="button" onClick={() => setEdit(null)}>
            Cancel
          </button>
        </form>
      )}
      {reset && (
        <form
          className="panel"
          onSubmit={(e) => {
            e.preventDefault();
            action("/" + reset.id + "/password", {
              value: new FormData(e.currentTarget).get("password"),
            });
          }}
        >
          <label>
            New password for {reset.userName}
            <input
              required
              type="password"
              name="password"
              autoComplete="new-password"
            />
          </label>
          <button disabled={save.isPending}>Set password</button>
          <button type="button" onClick={() => setReset(null)}>
            Cancel
          </button>
        </form>
      )}
      <section className="panel">
        <div className="toolbar">
          <input
            type="search"
            aria-label="Search users"
            value={term}
            placeholder="Search users"
            onChange={(e) => search(e.target.value)}
          />
          <select
            aria-label="Filter role"
            value={role}
            onChange={(e) => filterRole(e.target.value)}
          >
            <option value="">All roles</option>
            {roleOptions}
          </select>
          <select
            aria-label="Filter status"
            value={status}
            onChange={(e) => filterStatus(e.target.value)}
          >
            <option value="">All statuses</option>
            {["active", "locked", "disabled"].map((v) => (
              <option key={v}>{v}</option>
            ))}
          </select>
        </div>
        <div className="scroll">
          <table className="data">
            <thead>
              <tr>
                {[
                  "Username",
                  "Display name",
                  "Role",
                  "Status",
                  "Last sign-in",
                  "Sensitive data",
                  "Actions",
                ].map((h) => (
                  <th key={h}>{h}</th>
                ))}
              </tr>
            </thead>
            <tbody>
              {visible.map((u) => (
                <tr key={u.id}>
                  <td>{u.userName}</td>
                  <td>
                    {u.displayName}
                    <div className="small muted">{u.email}</div>
                  </td>
                  <td>{data.roles.find((r) => r.value === u.role)?.name}</td>
                  <td>
                    {u.isDisabled
                      ? "Disabled"
                      : u.isLockedOut
                        ? "Locked"
                        : "Active"}
                  </td>
                  <td>
                    {u.lastLoginAt
                      ? new Date(u.lastLoginAt).toLocaleString()
                      : "—"}
                  </td>
                  <td>
                    <input
                      aria-label={"Sensitive access for " + u.userName}
                      type="checkbox"
                      checked={u.canSeeSensitive}
                      disabled={save.isPending}
                      onChange={(e) =>
                        action("/" + u.id + "/sensitive", {
                          value: e.target.checked,
                        })
                      }
                    />
                  </td>
                  <td>
                    <button onClick={() => setEdit(u)}>Edit</button>
                    <button onClick={() => setReset(u)}>Reset password</button>
                    {u.isLockedOut && !u.isDisabled && (
                      <button onClick={() => action("/" + u.id + "/unlock")}>
                        Unlock
                      </button>
                    )}
                    <button
                      disabled={save.isPending}
                      onClick={() =>
                        action("/" + u.id + "/disabled", {
                          value: !u.isDisabled,
                        })
                      }
                    >
                      {u.isDisabled ? "Enable" : "Disable"}
                    </button>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      </section>
      <section className="panel">
        <h2>Single sign-on</h2>
        <p>
          OIDC {id.oidc ? "enabled" : "off"} · SAML{" "}
          {id.saml ? "enabled" : "off"} · Windows{" "}
          {id.windows ? "enabled" : "off"}
        </p>
        <h3>Group mappings</h3>
        {rows.map((m, i) => (
          <div className="toolbar" key={i}>
            <input
              aria-label="Group"
              value={m.group}
              onChange={(e) =>
                map(
                  rows.map((r, j) =>
                    i === j ? { ...r, group: e.target.value } : r,
                  ),
                )
              }
            />
            <select
              aria-label="Mapped role"
              value={m.role}
              onChange={(e) =>
                map(
                  rows.map((r, j) =>
                    i === j ? { ...r, role: Number(e.target.value) } : r,
                  ),
                )
              }
            >
              {roleOptions}
            </select>
            <button onClick={() => map(rows.filter((_, j) => j !== i))}>
              Remove
            </button>
          </div>
        ))}
        <button
          onClick={() =>
            map([
              ...rows,
              { group: "", role: data.roles[data.roles.length - 1].value },
            ])
          }
        >
          + Add mapping
        </button>
        <label>
          Groups claim
          <input
            value={claim ?? id.groupsClaim}
            onChange={(e) => setClaim(e.target.value)}
          />
        </label>
        <label>
          <input
            type="checkbox"
            checked={strict ?? id.requireMappedGroup}
            onChange={(e) => setStrict(e.target.checked)}
          />
          Only people in a mapped group may sign in
        </label>
        <button
          disabled={save.isPending}
          onClick={() =>
            action("/mappings", {
              mappings: rows,
              groupsClaim: claim ?? id.groupsClaim,
              requireMappedGroup: strict ?? id.requireMappedGroup,
            })
          }
        >
          Save mappings
        </button>
        <h3>Automatic provisioning (SCIM 2.0)</h3>
        <code>{location.origin + id.path}</code>
        {id.hasToken && (
          <p>
            Created {id.scimTokenCreatedAt} by {id.scimTokenCreatedBy}. Last
            used {id.scimLastUsedAt ?? "not yet"}.
          </p>
        )}
        {token && (
          <p className="callout-warn">
            Copy the token now; it is shown once. <code>{token}</code>
          </p>
        )}
        <div className="toolbar">
          <button
            disabled={save.isPending}
            onClick={() => action("/scim/create")}
          >
            {id.hasToken ? "Replace SCIM token" : "Create SCIM token"}
          </button>
          <button
            disabled={save.isPending || !id.hasToken}
            onClick={() => action("/scim/revoke")}
          >
            Revoke token
          </button>
        </div>
      </section>
    </>
  );
}
