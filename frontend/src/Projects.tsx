import { t as uiText } from "./i18n";
import { useEffect, useState, type CSSProperties } from "react";
import { useQuery, useMutation } from "@tanstack/react-query";
import { Folder, Layers } from "lucide-react";
import { api } from "./api";

type Project = {
  id: string;
  name: string;
  color: string;
  description: string;
  role: string;
  pipelines: number;
  scenarios: number;
  connections: number;
  charts: number;
  dashboards: number;
  members: { displayName: string; userName: string; role: string }[];
};
export function Projects() {
  const list = useQuery({
    queryKey: ["projects"],
    queryFn: () =>
      api<{ items: Project[]; canCreate: boolean; shared: number }>(
        "/projects",
      ),
  });
  const [adding, toggle] = useState(false);
  const action = useMutation({ mutationFn: (f: () => Promise<void>) => f() });
  useEffect(() => {
    if (new URLSearchParams(location.search).get("leave") === "1")
      action.mutate(async () => {
        await api("/application/focus", "POST", { projectId: null });
        location.replace("/projects");
      });
  }, []);
  const error = action.error ?? list.error;
  return (
    <>
      <div className="page-head">
        <div className="ph-title">
          <Folder size={22} />
          <div>
            <h1>{uiText("Projects")}</h1>
            <p className="muted">
              {uiText("Build a warehouse or explore a sample project.")}
            </p>
          </div>
        </div>
        {list.data?.canCreate && (
          <div className="page-actions">
            <a className="btn primary" href="/workspace#/new">
              {uiText("Create data warehouse")}
            </a>
            <a className="btn" href="/projects/new">
              {uiText("+ New project")}
            </a>
            <button className="btn ghost" onClick={() => toggle(!adding)}>
              {uiText("Quick create")}
            </button>
            <button
              className="btn ghost"
              disabled={action.isPending}
              onClick={() =>
                action.mutate(async () => {
                  await api("/projects/sample", "POST");
                  location.assign("/flow");
                })
              }
            >
              {uiText("Create sample project")}
            </button>
          </div>
        )}
      </div>
      {error && (
        <p className="notice bad" role="alert">
          {error.message}
        </p>
      )}
      {adding && (
        <form
          className="panel"
          onSubmit={(e) => {
            e.preventDefault();
            const data = Object.fromEntries(new FormData(e.currentTarget));
            action.mutate(async () => {
              const result = await api<{ id: string }>(
                "/projects",
                "POST",
                data,
              );
              location.assign("/projects/" + result.id);
            });
          }}
        >
          <div className="inline-form wrap">
            <label>
              {uiText("Name")}
              <input
                name="name"
                required
                maxLength={80}
                placeholder={uiText("Sales DWH")}
              />
            </label>
            <label>
              {uiText("Description")}
              <input
                name="description"
                maxLength={500}
                placeholder={uiText("What this project is for")}
              />
            </label>
            <label>
              {uiText("Colour")}
              <input type="color" name="color" defaultValue="#0b6fd1" />
            </label>
            <button className="btn primary" disabled={action.isPending}>
              {uiText("Create")}
            </button>
            <button type="button" onClick={() => toggle(false)}>
              {uiText("Cancel")}
            </button>
          </div>
          <p className="small muted">
            {uiText(
              "You become its owner. New pipelines, connections, charts and dashboards you create while the project is chosen in the top bar go into it.",
            )}
          </p>
        </form>
      )}
      {list.isLoading && <p role="status">{uiText("Loading projects…")}</p>}
      {list.data?.items.length === 0 && !adding && (
        <div className="empty-state">
          <Folder />
          <h3>{uiText("No projects yet")}</h3>
          <p>{uiText("Create a project for each subject or team.")}</p>
        </div>
      )}
      <div className="proj-grid">
        {list.data?.items.map((p) => (
          <a
            key={p.id}
            className="proj-card"
            style={{ "--pc": p.color } as CSSProperties}
            href={"/projects/" + p.id}
          >
            <div className="pc-head">
              <span className="pc-icon">
                <Folder />
              </span>
              <span className="pc-title">
                <b>{p.name}</b>
                <small className="muted">{p.description}</small>
              </span>
              {p.role && <span className="chip">{p.role}</span>}
            </div>
            <div className="pc-counts">
              {(
                [
                  "pipelines",
                  "connections",
                  "scenarios",
                  "dashboards",
                  "charts",
                ] as const
              ).map((k) => (
                <span key={k} title={k}>
                  {k} <b>{p[k]}</b>
                </span>
              ))}
            </div>
            <div className="pc-foot">
              <span className="pc-people">
                {p.members.slice(0, 6).map((m) => (
                  <span
                    className="pc-avatar"
                    title={m.displayName + " · " + m.role}
                    key={m.userName}
                  >
                    {(m.displayName || m.userName).slice(0, 1)}
                  </span>
                ))}
                {p.members.length > 6 && <span>+{p.members.length - 6}</span>}
              </span>
              <span className="pc-open">{uiText("Open →")}</span>
            </div>
          </a>
        ))}
        {list.data && (list.data.shared > 0 || !list.data.items.length) && (
          <a className="proj-card shared" href="/flow">
            <div className="pc-head">
              <Layers />
              <span className="pc-title">
                <b>{uiText("Shared space")}</b>
                <small>{uiText("Items outside any project.")}</small>
              </span>
            </div>
            <div className="pc-counts">
              {list.data.shared} {uiText("items")}
            </div>
            <span className="pc-open">{uiText("Open →")}</span>
          </a>
        )}
      </div>
    </>
  );
}
