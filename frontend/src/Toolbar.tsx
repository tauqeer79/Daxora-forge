import { openCopilot } from "./CopilotContext";
import { useEffect, useRef, useState } from "react";
import { useQuery } from "@tanstack/react-query";
import { Bell, Inbox, Search } from "lucide-react";
import { useTranslation } from "react-i18next";
import { api } from "./api";

type Hit = { label: string; href: string; hint: string; kind: string };
type Navigation = { label: string; links: { label: string; href: string }[] }[];

export function ToolbarSearch({ navigation }: { navigation: Navigation }) {
  const { t } = useTranslation();
  const [open, setOpen] = useState(false);
  const [term, setTerm] = useState("");
  const [selected, setSelected] = useState(0);
  const dialog = useRef<HTMLDialogElement>(null);
  const results = useQuery({
    queryKey: ["application-search"],
    queryFn: () => api<Hit[]>("/application/search"),
    enabled: open,
    staleTime: 60000,
  });
  useEffect(() => {
    const shortcut = (e: KeyboardEvent) => {
      if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === "k") {
        e.preventDefault();
        setOpen((v) => !v);
      }
    };
    document.addEventListener("keydown", shortcut);
    return () => document.removeEventListener("keydown", shortcut);
  }, []);
  useEffect(() => {
    if (open) {
      setTerm("");
      setSelected(0);
      dialog.current?.showModal();
    } else dialog.current?.close();
  }, [open]);
  const pages = navigation.flatMap((group) =>
    group.links.map((link) => ({
      ...link,
      kind: t("Page"),
      hint: group.label,
    })),
  );
  const words = term.toLocaleLowerCase().trim().split(/\s+/).filter(Boolean);
  const hits = [...pages, ...(results.data ?? [])]
    .filter((hit) =>
      words.every((word) =>
        [hit.label, hit.hint, hit.kind].some((text) =>
          text?.toLocaleLowerCase().includes(word),
        ),
      ),
    )
    .slice(0, 12);
  return (
    <>
      <button
        className="btn small ghost pal-btn"
        aria-label={t("Search")}
        onClick={() => setOpen(true)}
      >
        <Search size={15} />
        <span className="pal-hint">
          {t("Search")} <kbd>Ctrl K</kbd>
        </span>
      </button>
      <dialog
        className="pal command-dialog"
        ref={dialog}
        onClose={() => setOpen(false)}
        aria-label={t("Search")}
        onClick={(e) => {
          if (e.target === dialog.current) setOpen(false);
        }}
      >
        <div className="pal-in">
          <Search size={16} />
          <input
            autoFocus
            aria-label={t("Search")}
            placeholder={t("Type a page, pipeline, dataset, tool or action…")}
            value={term}
            onChange={(e) => {
              setTerm(e.target.value);
              setSelected(0);
            }}
            onKeyDown={(e) => {
              if (!hits.length) return;
              if (e.key === "ArrowDown" || e.key === "ArrowUp") {
                e.preventDefault();
                setSelected(
                  (i) =>
                    (i + (e.key === "ArrowDown" ? 1 : -1) + hits.length) %
                    hits.length,
                );
              }
              if (e.key === "Enter" && hits[selected])
                location.assign(hits[selected].href);
            }}
          />
          <button
            className="btn small"
            onClick={() => setOpen(false)}
            aria-label={t("Close")}
          >
            Esc
          </button>
        </div>
        {results.isError && (
          <p role="alert">{t("Unable to load pipelines and datasets.")}</p>
        )}
        <button
          className="btn small"
          onClick={() => {
            setOpen(false);
            openCopilot(term, Boolean(term.trim()));
          }}
        >
          {t("Ask the copilot")}
        </button>
        <ul className="pal-list">
          {hits.map((h, i) => (
            <li
              key={h.href + "-" + i}
              className={i === selected ? "on" : ""}
              onMouseEnter={() => setSelected(i)}
            >
              <a className="pal-label" href={h.href}>
                {h.label}
                <small>{h.hint}</small>
              </a>
              <span className="pal-kind">{h.kind}</span>
            </li>
          ))}
        </ul>
        {!hits.length && (
          <p role="status">
            {results.isFetching ? t("Loading…") : t("No results")}
          </p>
        )}
      </dialog>
    </>
  );
}

export function ToolbarBadges() {
  const { t } = useTranslation();
  const badges = useQuery({
    queryKey: ["toolbar-badges"],
    queryFn: () =>
      api<{ problems: number; waiting: number; unread: number }>(
        "/application/badges",
      ),
    refetchInterval: 60000,
  });
  const b = badges.data;
  const count = (n: number) =>
    n > 0 ? <span className="badge">{n > 99 ? "99+" : n}</span> : null;
  return (
    <>
      <a
        className={
          "top-alert " + (b?.problems ? "bad" : b?.waiting ? "warn" : "")
        }
        href="/attention"
        aria-label={t("Needs attention")}
      >
        <Bell size={16} />
        <span className="tl">{t("Needs attention")}</span>
        {b && count(b.problems + b.waiting)}
      </a>
      <a
        className={"top-alert " + (b?.unread ? "bad" : "")}
        href="/inbox"
        aria-label={t("Inbox")}
      >
        <Inbox size={16} />
        <span className="tl">{t("Inbox")}</span>
        {b && count(b.unread)}
      </a>
    </>
  );
}
