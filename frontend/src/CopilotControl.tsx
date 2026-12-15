import { useEffect, useLayoutEffect, useRef, useState } from "react";
import { createPortal } from "react-dom";
import { useQuery } from "@tanstack/react-query";
import { useLocation, useNavigate, useInRouterContext } from "react-router-dom";
import { Sparkles, X } from "lucide-react";
import { useTranslation } from "react-i18next";
import { api } from "./api";
import {
  copilotHandlers,
  useCurrentCopilotPage,
  type CopilotPageContext,
} from "./CopilotContext";
import "./copilot.css";

type CommandButton = {
  kind:
    | "Navigate"
    | "DraftPipeline"
    | "DraftStep"
    | "RunPipeline"
    | "RunScenario"
    | "PageAction";
  label: string;
  url?: string;
  text?: string;
  ticket?: string;
};
type Reply = { text: string; actions: CommandButton[]; fromAi?: boolean };
type Message = Reply & {
  key: number;
  mine?: boolean;
  page: CopilotPageContext;
  used?: number[];
};
type Suggestions = {
  suggestions: { label: string; command: string }[];
  where: string;
};
const maxCommand = 500;
let sequence = 0;

export function CopilotControl() {
  const hasRouter = useInRouterContext();
  return hasRouter ? (
    <RoutedCopilotControl />
  ) : (
    <CopilotDrawer
      route={window.location.pathname}
      navigate={(url) => window.location.assign(url)}
    />
  );
}
function RoutedCopilotControl() {
  const route = useLocation().pathname,
    navigate = useNavigate();
  return <CopilotDrawer route={route} navigate={navigate} />;
}
function CopilotDrawer({
  route,
  navigate,
}: {
  route: string;
  navigate: (url: string) => void;
}) {
  const { t } = useTranslation();
  const context = useCurrentCopilotPage(),
    page = context?.route === route ? context : { route };
  const [open, setOpen] = useState(false),
    [draft, D] = useState(""),
    [messages, M] = useState<Message[]>([]),
    [busy, B] = useState(false);
  const field = useRef<HTMLInputElement>(null),
    toggle = useRef<HTMLButtonElement>(null),
    history = useRef<HTMLDivElement>(null),
    locked = useRef(false);
  const pageRef = useRef(page);
  pageRef.current = page;
  const suggestions = useQuery({
    queryKey: ["copilot", "suggestions", page],
    queryFn: () =>
      api<Suggestions>("/operations/copilot/suggestions", "POST", page),
    enabled: open,
    retry: false,
    staleTime: 60000,
  });
  function add(reply: Reply, onPage: CopilotPageContext, mine = false) {
    M((list) =>
      [...list, { ...reply, key: ++sequence, page: onPage, mine }].slice(-40),
    );
  }
  async function ask(text: string) {
    const command = text.trim(),
      where = pageRef.current;
    if (!command || locked.current) return;
    locked.current = true;
    B(true);
    D("");
    add({ text: command, actions: [] }, where, true);
    try {
      const local = await copilotHandlers(where)?.question?.(command);
      let result: Reply;
      if (local) result = { text: local, actions: [] };
      else if (where.route === "/flow") {
        const flow = await api<{ text?: string }>(
          "/operations/copilot/flow",
          "POST",
          { question: command },
        );
        result = flow.text
          ? { text: flow.text, actions: [] }
          : await api<Reply>("/operations/copilot/ask", "POST", {
              page: where,
              command,
            });
      } else
        result = await api<Reply>("/operations/copilot/ask", "POST", {
          page: where,
          command,
        });
      add(result, where);
    } catch (e) {
      add({ text: (e as Error).message, actions: [] }, where);
    } finally {
      locked.current = false;
      B(false);
    }
  }
  const askRef = useRef(ask);
  askRef.current = ask;
  function close() {
    setOpen(false);
    requestAnimationFrame(() => toggle.current?.focus());
  }
  useEffect(() => {
    function launch(e: Event) {
      const data = (e as CustomEvent<{ command?: string; send?: boolean }>)
        .detail;
      setOpen(true);
      if (data?.command) {
        if (data.send) void askRef.current(data.command);
        else D(data.command);
      } else D("");
      requestAnimationFrame(() => field.current?.focus());
    }
    function keyboard(e: KeyboardEvent) {
      if (e.altKey && e.shiftKey && e.code === "KeyC") {
        e.preventDefault();
        setOpen((v) => !v);
      }
    }
    window.addEventListener("daxora:copilot", launch);
    window.addEventListener("keydown", keyboard);
    return () => {
      window.removeEventListener("daxora:copilot", launch);
      window.removeEventListener("keydown", keyboard);
    };
  }, []);
  useLayoutEffect(() => {
    document.documentElement.classList.toggle("copilot-open", open);
    if (open) field.current?.focus();
    return () => document.documentElement.classList.remove("copilot-open");
  }, [open]);
  useEffect(() => {
    if (open && history.current)
      history.current.scrollTop = history.current.scrollHeight;
  }, [open, messages, busy]);
  function localUrl(raw: string | undefined) {
    if (!raw || !raw.startsWith("/") || raw.startsWith("//"))
      throw Error(t("The requested application page is unavailable."));
    const url = new URL(raw, window.location.origin);
    if (url.origin !== window.location.origin)
      throw Error(t("The requested application page is unavailable."));
    return url.pathname + url.search + url.hash;
  }
  async function apply(m: Message, button: CommandButton, index: number) {
    if (locked.current || m.used?.includes(index)) return;
    locked.current = true;
    B(true);
    try {
      if (button.kind === "Navigate" || button.kind === "DraftPipeline") {
        navigate(localUrl(button.url));
        return;
      }
      if (button.kind === "PageAction" || button.kind === "DraftStep") {
        const handle = copilotHandlers(m.page)?.action;
        if (!handle || pageRef.current.route !== m.page.route)
          throw Error(t("Return to the original page to apply this action."));
        const text = await handle(button.text ?? "");
        add({ text, actions: [] }, m.page);
      } else {
        if (!button.ticket)
          throw Error(t("Ask again to obtain a new confirmation."));
        const result = await api<Reply>(
          "/operations/copilot/confirm/" + encodeURIComponent(button.ticket),
          "POST",
        );
        add(result, m.page);
      }
      M((list) =>
        list.map((x) =>
          x.key === m.key ? { ...x, used: [...(x.used ?? []), index] } : x,
        ),
      );
    } catch (e) {
      add({ text: (e as Error).message, actions: [] }, m.page);
    } finally {
      locked.current = false;
      B(false);
    }
  }
  return (
    <>
      <button
        type="button"
        ref={toggle}
        className="btn small copilot-btn"
        title={t("Copilot") + " (Alt+Shift+C)"}
        aria-label={t("Copilot")}
        aria-expanded={open}
        aria-controls="react-copilot"
        aria-keyshortcuts="Alt+Shift+C"
        onClick={() => (open ? close() : setOpen(true))}
      >
        <Sparkles size={15} />
        <span>{t("Copilot")}</span>
      </button>
      {open &&
        createPortal(
          <aside
            id="react-copilot"
            className="copilot"
            role="complementary"
            aria-label={t("Copilot conversation")}
            onKeyDown={(e) => {
              if (e.key === "Escape") {
                e.stopPropagation();
                close();
              }
            }}
          >
            <div className="cp-head">
              <Sparkles size={16} />
              <b>{t("Copilot")}</b>
              <span className="cp-where small muted" title={route}>
                {suggestions.data?.where ??
                  page.pipelineName ??
                  page.datasetPath ??
                  ""}
              </span>
              {messages.length > 0 && (
                <button
                  type="button"
                  className="btn small ghost"
                  disabled={busy}
                  onClick={() => M([])}
                >
                  {t("Clear")}
                </button>
              )}
              <button
                className="btn small ghost"
                aria-label={t("Close the copilot")}
                onClick={close}
              >
                <X size={14} />
              </button>
            </div>
            <div
              className="cp-body"
              ref={history}
              role="log"
              aria-live="polite"
              aria-relevant="additions"
            >
              {!messages.length && (
                <p className="small muted">
                  {t(
                    "Ask to open a page, draft a pipeline or start a run. Review the proposed action before applying it.",
                  )}
                </p>
              )}
              {messages.map((m) => (
                <div
                  key={m.key}
                  className={"cp-msg " + (m.mine ? "me" : "bot")}
                >
                  <p>
                    {m.text}{" "}
                    {m.fromAi && (
                      <small title={t("Understood by the connected LLM")}>
                        · AI
                      </small>
                    )}
                  </p>
                  {!!m.actions.length && (
                    <div className="cp-actions">
                      {m.actions.map((a, i) => (
                        <button
                          key={i}
                          type="button"
                          className={
                            "btn small " +
                            (a.kind === "Navigate" ? "ghost" : "primary")
                          }
                          disabled={busy || m.used?.includes(i)}
                          onClick={() => void apply(m, a, i)}
                        >
                          {a.label}
                        </button>
                      ))}
                    </div>
                  )}
                </div>
              ))}
              {busy && (
                <p role="status" className="small muted">
                  {t("Working…")}
                </p>
              )}
            </div>
            {suggestions.error && (
              <p role="alert" className="notice error">
                {suggestions.error.message}
              </p>
            )}
            <div className="cp-chips">
              {suggestions.data?.suggestions.map((s, i) => (
                <button
                  className="chip-btn"
                  key={i}
                  disabled={busy}
                  title={s.command}
                  onClick={() => void ask(s.command)}
                >
                  {s.label}
                </button>
              ))}
            </div>
            <form
              className="cp-input"
              onSubmit={(e) => {
                e.preventDefault();
                void ask(draft);
              }}
            >
              <input
                ref={field}
                maxLength={maxCommand}
                disabled={busy}
                value={draft}
                onChange={(e) => D(e.target.value)}
                aria-label={t("Command for the copilot")}
                placeholder={t("Ask Copilot…")}
              />
              <button
                className="btn primary small"
                disabled={busy || !draft.trim()}
              >
                {t("Send")}
              </button>
            </form>
          </aside>,
          document.body,
        )}
    </>
  );
}
