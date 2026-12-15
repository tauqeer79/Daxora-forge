import { t as uiText } from "./i18n";
import type { ReactNode } from "react";
import { useMutation, useQuery } from "@tanstack/react-query";
import { Bell, ChartColumn } from "lucide-react";
import { api } from "./api";

function Header({
  title,
  subtitle,
  children,
}: {
  title: string;
  subtitle: string;
  children: ReactNode;
}) {
  return (
    <div className="page-head">
      <div className="ph-title">
        <div>
          <h1>{title}</h1>
          <p className="muted">{subtitle}</p>
        </div>
      </div>
      <div className="page-actions">{children}</div>
    </div>
  );
}
function Empty({
  title,
  text,
  icon,
}: {
  title: string;
  text: string;
  icon: ReactNode;
}) {
  return (
    <div className="empty-state">
      <div className="empty-ico">{icon}</div>
      <h3>{title}</h3>
      <p className="muted">{text}</p>
    </div>
  );
}
type InboxItem = {
  id: string;
  from: string;
  kind: string;
  text: string;
  createdAt: string;
  readAt: string | null;
  link: string;
};
export function Inbox() {
  const inbox = useQuery({
    queryKey: ["inbox"],
    queryFn: () => api<InboxItem[]>("/inbox"),
  });
  const read = useMutation({
    mutationFn: (item?: InboxItem) =>
      api(
        "/inbox/read" + (item ? "?id=" + encodeURIComponent(item.id) : ""),
        "POST",
      ),
    onSuccess: async (_, item) => {
      if (item?.link) {
        const url = new URL(item.link, location.origin);
        if (url.origin === location.origin) {
          if (!url.hash) url.hash = "discussion";
          location.assign(url);
          return;
        }
      }
      await inbox.refetch();
    },
  });
  const error = inbox.error ?? read.error;
  return (
    <>
      <Header
        title={uiText("Inbox")}
        subtitle="Where colleagues mentioned you (@your-user-name) or replied to a discussion you took part in."
      >
        <button
          className="btn"
          disabled={read.isPending || !inbox.data?.some((i) => !i.readAt)}
          onClick={() => read.mutate(undefined)}
        >
          {uiText("Mark all as read")}
        </button>
      </Header>
      {error && <p role="alert">{error.message}</p>}
      <section className="panel">
        {inbox.isLoading && <p role="status">{uiText("Loading…")}</p>}
        {inbox.data?.length === 0 && (
          <Empty
            icon={<Bell size={34} />}
            title={uiText("Nothing here yet")}
            text="Mention someone with @their-user-name in a discussion on a pipeline, aggregate, prompt or knowledge bank, and it shows up in their inbox."
          />
        )}
        <ul className="inbox-list">
          {inbox.data?.map((i) => (
            <li key={i.id} className={i.readAt ? "" : "unread"}>
              <span className="chip">
                {i.kind === "mention" ? "mention" : "reply"}
              </span>
              <div>
                <b>{i.from}</b> {i.text}
                <div className="muted small">
                  {new Date(i.createdAt).toLocaleString()}
                </div>
              </div>
              <button
                className="btn small"
                disabled={read.isPending}
                onClick={() => read.mutate(i)}
              >
                {uiText("Open")}
              </button>
            </li>
          ))}
        </ul>
      </section>
    </>
  );
}
type Dashboard = {
  id: string;
  name: string;
  description: string;
  createdBy: string;
  widths: number[];
};
export function Dashboards() {
  const list = useQuery({
    queryKey: ["dashboards"],
    queryFn: () => api<{ canEdit: boolean; items: Dashboard[] }>("/dashboards"),
  });
  const create = useMutation({
    mutationFn: () => api<{ id: string }>("/dashboards", "POST"),
    onSuccess: (d) => location.assign("/dashboards/" + d.id + "?edit=1"),
  });
  const error = list.error ?? create.error;
  return (
    <>
      <Header
        title={uiText("Dashboards")}
        subtitle="Charts and KPIs side by side, with filters that apply to every tile. They read the latest data each time they open."
      >
        <a className="btn" href="/charts">
          {uiText("Charts")}
        </a>
        {list.data?.canEdit && (
          <button
            className="btn primary"
            disabled={create.isPending}
            onClick={() => create.mutate()}
          >
            {uiText("+ New dashboard")}
          </button>
        )}
      </Header>
      {error && <p role="alert">{error.message}</p>}
      {list.isLoading && <p role="status">{uiText("Loading…")}</p>}
      {list.data?.items.length === 0 && (
        <Empty
          icon={<ChartColumn size={34} />}
          title={uiText("No dashboards yet")}
          text="Create one, then add charts to it (or use 'Add to dashboard' on a chart)."
        />
      )}
      <div className="chart-cards">
        {list.data?.items.map((d) => (
          <a key={d.id} className="chart-card" href={"/dashboards/" + d.id}>
            <div className="cc-head">
              <b>{d.name}</b>
              <span className="chip">{d.widths.length} {uiText("tile(s)")}</span>
            </div>
            <div className="small muted">
              {d.description || "by " + d.createdBy}
            </div>
            <div className="dash-mini">
              {d.widths.slice(0, 8).map((width, i) => (
                <i key={i} style={{ gridColumn: "span " + width }} />
              ))}
            </div>
          </a>
        ))}
      </div>
    </>
  );
}
