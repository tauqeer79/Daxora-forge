import { PagedTable } from "../PagedTable";
import { useState } from "react";
import { useMutation, useQueryClient } from "@tanstack/react-query";
import { api } from "../api";
import { t } from "../i18n";
import {
  ErrorNotice,
  Heading,
  Loading,
  Status,
  trHeaders,
  useAction,
  useScreen,
} from "./OperationUI";

type Connections = {
  items: {
    id: string;
    name: string;
    connectorName: string;
    isDisabled: boolean;
    lastTestSucceeded: boolean | null;
    ownerName: string;
    ownerId: string;
  }[];
  owners: { id: string; userName: string; role: string }[];
};
export function ConnectionOwnershipScreen() {
  const q = useScreen<Connections>("admin/connections"),
    action = useAction(),
    [targets, choose] = useState<Record<string, string>>({});
  return (
    <>
      <Heading
        title="Connections"
        subtitle="Ownership and status of every saved connection. Settings are edited in Data Sources."
      />
      <ErrorNotice error={q.error ?? action.error} />
      {q.isLoading && <Loading />}
      {q.data && (
        <section className="panel">
          <PagedTable className="data">
            <thead>
              <tr>
                {trHeaders([
                  "Connection",
                  "Type",
                  "Status",
                  "Owner",
                  "Transfer to",
                  "Actions",
                ])}
              </tr>
            </thead>
            <tbody>
              {q.data.items.map((c) => (
                <tr key={c.id} className={c.isDisabled ? "row-disabled" : ""}>
                  <td>
                    <b>{c.name}</b>
                  </td>
                  <td>{c.connectorName}</td>
                  <td>
                    <Status
                      value={
                        c.isDisabled
                          ? "Disabled"
                          : c.lastTestSucceeded === null
                            ? "Not tested"
                            : c.lastTestSucceeded
                              ? "OK"
                              : "Failed"
                      }
                    />
                  </td>
                  <td>{c.ownerName}</td>
                  <td>
                    <select
                      aria-label={t("Transfer to") + " " + c.name}
                      value={targets[c.id] ?? ""}
                      onChange={(e) =>
                        choose({ ...targets, [c.id]: e.target.value })
                      }
                    >
                      <option value="">{t("Choose a user")}</option>
                      {q.data.owners
                        .filter((o) => o.id !== c.ownerId)
                        .map((o) => (
                          <option key={o.id} value={o.id}>
                            {o.userName} ({o.role})
                          </option>
                        ))}
                    </select>
                  </td>
                  <td>
                    <button
                      className="btn small"
                      disabled={
                        action.isPending ||
                        !targets[c.id] ||
                        targets[c.id] === c.ownerId
                      }
                      onClick={() =>
                        action.mutate(
                          {
                            path: "admin/connections/" + c.id + "/owner",
                            body: { userId: targets[c.id] },
                          },
                          {
                            onSuccess: () => choose({ ...targets, [c.id]: "" }),
                          },
                        )
                      }
                    >
                      {t("Transfer")}
                    </button>{" "}
                    <a
                      className="btn small"
                      href={"/data-sources?edit=" + c.id}
                    >
                      {t("Edit")}
                    </a>{" "}
                    <button
                      className="btn small ghost"
                      disabled={action.isPending}
                      onClick={() =>
                        action.mutate({
                          path: "admin/connections/" + c.id + "/enabled",
                          body: { enabled: c.isDisabled },
                        })
                      }
                    >
                      {t(c.isDisabled ? "Enable" : "Disable")}
                    </button>
                  </td>
                </tr>
              ))}
            </tbody>
          </PagedTable>
          {!q.data.items.length && (
            <p className="muted">{t("No connections saved.")}</p>
          )}
          <p className="muted small">
            {t(
              "Connections imported from v2.1 are owned by (imported) until transferred. Eligible owners can manage connections.",
            )}
          </p>
        </section>
      )}
    </>
  );
}
type Plugins = {
  maxZipBytes: number;
  items: {
    id: string;
    pluginId: string;
    name: string;
    version: string;
    author: string;
    enabled: boolean;
    description: string;
    installedBy: string;
    installedAt: string;
    sha: string;
    modules: string[];
    steps: { name: string; description: string; parameters: string[] }[];
  }[];
};
export function PluginsScreen() {
  const q = useScreen<Plugins>("admin/plugins"),
    action = useAction(),
    client = useQueryClient();
  const [confirm, setConfirm] = useState(""),
    [note, message] = useState("");
  const upload = useMutation({
    mutationFn: async (file: File) => {
      if (file.size > (q.data?.maxZipBytes ?? 0))
        throw Error(t("A plugin is at most 5 MB."));
      const session = await api<{ headerName: string; requestToken: string }>(
        "/session",
      );
      const body = new FormData();
      body.append("file", file);
      const response = await fetch(
        "/api/warehouse/v1/operations/admin/plugins",
        {
          method: "POST",
          headers: {
            [session.headerName]: session.requestToken,
            Accept: "application/json",
          },
          credentials: "same-origin",
          body,
        },
      );
      if (
        response.redirected ||
        response.headers.get("content-type")?.includes("text/html")
      )
        throw Error(t("Sign in to Daxora ETL to continue."));
      if (!response.ok) throw Error((await response.text()).slice(0, 400));
      return response.json() as Promise<{
        name: string;
        version: string;
        steps: number;
        modules: number;
      }>;
    },
    onSuccess: async (r) => {
      message(
        t("Installed") +
          " " +
          r.name +
          " v" +
          r.version +
          " · " +
          r.steps +
          " " +
          t("steps") +
          " · " +
          r.modules +
          " " +
          t("modules"),
      );
      await client.invalidateQueries({
        queryKey: ["operations", "admin/plugins"],
      });
    },
    gcTime: 0,
  });
  return (
    <>
      <Heading
        title="Plugins"
        subtitle="Reusable step templates and Python modules packaged as a zip (plugin.json + python/lib_*.py). Templates insert ordinary steps that are checked like any other; modules run only inside guarded Python steps. No plugin code runs in the server."
      />
      <ErrorNotice error={q.error ?? action.error ?? upload.error} />
      {note && <p role="status">{note}</p>}
      {q.isLoading && <Loading />}
      {q.data && (
        <>
          <section className="panel">
            <h2>{t("Install or upgrade")}</h2>
            <input
              type="file"
              accept=".zip"
              aria-label={t("Plugin file (.zip)")}
              disabled={upload.isPending || action.isPending}
              onChange={(e) => {
                const f = e.target.files?.[0];
                if (f) upload.mutate(f);
                e.target.value = "";
              }}
            />
            <p className="small muted">
              {t("A plugin with the same id is upgraded in place. The sample")}{" "}
              <code>deploy/plugins/uae-data-kit.zip</code>{" "}
              {t("includes date, VAT and UAE phone templates.")}
            </p>
          </section>
          {q.data.items.map((p) => (
            <section className="panel" key={p.id}>
              <div className="panel-head">
                <h2>
                  {p.name}{" "}
                  <small>
                    {p.pluginId} · v{p.version} · {p.author}
                  </small>
                </h2>
                <div className="actions">
                  <Status value={p.enabled ? "Enabled" : "Disabled"} />
                  <button
                    className="btn small"
                    disabled={action.isPending}
                    onClick={() =>
                      action.mutate({
                        path: "admin/plugins/" + p.id + "/enabled",
                        body: { enabled: !p.enabled },
                      })
                    }
                  >
                    {t(p.enabled ? "Disable" : "Enable")}
                  </button>
                  <button
                    className={
                      "btn small " + (confirm === p.id ? "danger" : "ghost")
                    }
                    disabled={action.isPending}
                    onClick={() =>
                      confirm === p.id
                        ? action.mutate(
                            { path: "admin/plugins/" + p.id, method: "DELETE" },
                            {
                              onSuccess: () => {
                                setConfirm("");
                                message(
                                  t("Uninstalled") +
                                    " " +
                                    p.name +
                                    ". " +
                                    t(
                                      "Pipelines keep the steps they were saved with.",
                                    ),
                                );
                              },
                            },
                          )
                        : setConfirm(p.id)
                    }
                  >
                    {t(confirm === p.id ? "Confirm uninstall" : "Uninstall")}
                  </button>
                </div>
              </div>
              <p>{p.description}</p>
              <p className="small muted">
                {t("Installed by")} {p.installedBy} · {p.installedAt} · sha256{" "}
                <code>{p.sha}…</code>
              </p>
              {!!p.steps.length && (
                <PagedTable className="data compact">
                  <thead>
                    <tr>{trHeaders(["Step template", "Parameters"])}</tr>
                  </thead>
                  <tbody>
                    {p.steps.map((s, i) => (
                      <tr key={i}>
                        <td>
                          <b>{s.name}</b>
                          <div>{s.description}</div>
                        </td>
                        <td>{s.parameters.join(", ")}</td>
                      </tr>
                    ))}
                  </tbody>
                </PagedTable>
              )}
              {!!p.modules.length && (
                <p className="small">
                  {t("Python modules (shared library)")}:{" "}
                  {p.modules.map((m) => (
                    <code key={m}>{m} </code>
                  ))}
                </p>
              )}
            </section>
          ))}
        </>
      )}
    </>
  );
}
