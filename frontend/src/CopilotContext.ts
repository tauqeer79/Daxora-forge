import { useEffect, useRef, useSyncExternalStore } from "react";

export type CopilotPageContext = {
  route: string;
  pipelineId?: string | null;
  pipelineName?: string | null;
  columns?: string[];
  canEditPipeline?: boolean;
  datasetConnection?: string | null;
  datasetPath?: string | null;
  itemName?: string | null;
};
export type CopilotPageHandlers = {
  action?: (instruction: string) => Promise<string>;
  question?: (command: string) => Promise<string | null>;
};
type Registration = {
  key: object;
  page: CopilotPageContext;
  handlers: CopilotPageHandlers;
};
let active: Registration | undefined;
let snapshot: CopilotPageContext | undefined;
const listeners = new Set<() => void>();
function publish(page?: CopilotPageContext) {
  snapshot = page;
  for (const listener of listeners) listener();
}
export function useCopilotPage(
  page: CopilotPageContext | null,
  handlers: CopilotPageHandlers = {},
) {
  const key = useRef({}).current;
  const fingerprint = JSON.stringify(page);
  const latest = useRef({ page, handlers });
  latest.current = { page, handlers };
  useEffect(() => {
    if (!latest.current.page) return;
    active = {
      key,
      page: latest.current.page,
      handlers: {
        action: async (text) => {
          const fn = latest.current.handlers.action;
          if (!fn) throw Error("That action is unavailable on this page.");
          return fn(text);
        },
        question: async (text) =>
          latest.current.handlers.question?.(text) ?? null,
      },
    };
    publish(active.page);
    return () => {
      if (active?.key === key) {
        active = undefined;
        publish(undefined);
      }
    };
  }, [key, fingerprint]);
}
export function useCurrentCopilotPage() {
  return useSyncExternalStore(
    (listener) => {
      listeners.add(listener);
      return () => listeners.delete(listener);
    },
    () => snapshot,
    () => undefined,
  );
}
export function copilotHandlers(page: CopilotPageContext) {
  if (
    active?.page.route !== page.route ||
    active.page.pipelineId !== page.pipelineId ||
    active.page.datasetPath !== page.datasetPath ||
    active.page.datasetConnection !== page.datasetConnection ||
    active.page.itemName !== page.itemName
  )
    return undefined;
  return active.handlers;
}
export function openCopilot(command = "", send = false) {
  window.dispatchEvent(
    new CustomEvent("daxora:copilot", { detail: { command, send } }),
  );
}
