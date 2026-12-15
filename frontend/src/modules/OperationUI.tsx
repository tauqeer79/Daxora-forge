import type { ReactNode } from "react";
import { useMutation, useQuery, useQueryClient } from "@tanstack/react-query";
import { api } from "../api";
import { t } from "../i18n";

export const ops = <T,>(path: string, method = "GET", body?: unknown) =>
  api<T>("/operations/" + path, method, body);
export function useScreen<T>(
  path: string,
  poll?: (data: T | undefined) => number | false,
) {
  return useQuery({
    queryKey: ["operations", path],
    queryFn: () => ops<T>(path),
    refetchInterval: (query) => poll?.(query.state.data) ?? false,
    retry: false,
  });
}
export function useAction(onSuccess?: () => void) {
  const client = useQueryClient();
  return useMutation({
    mutationFn: ({
      path,
      method = "POST",
      body,
    }: {
      path: string;
      method?: string;
      body?: unknown;
    }) => ops(path, method, body),
    onSuccess: async () => {
      await client.invalidateQueries({ queryKey: ["operations"] });
      onSuccess?.();
    },
  });
}
export function Heading({
  title,
  subtitle,
  children,
}: {
  title: string;
  subtitle?: string;
  children?: ReactNode;
}) {
  return (
    <div className="page-head">
      <div className="ph-title">
        <div>
          <h1>{t(title)}</h1>
          {subtitle && <p className="muted">{t(subtitle)}</p>}
        </div>
      </div>
      <div className="page-actions">{children}</div>
    </div>
  );
}
export function ErrorNotice({ error }: { error: Error | null }) {
  return error ? (
    <div role="alert" className="notice error">
      {error.message}
    </div>
  ) : null;
}
export function Loading() {
  return (
    <div className="muted" role="status">
      {t("Loading…")}
    </div>
  );
}
export function Status({ value }: { value: string }) {
  const kind =
    (
      {
        Succeeded: "ok",
        Fresh: "ok",
        Sent: "ok",
        "Not sent": "bad",
        Stale: "bad",
        "Due soon": "warn",
        "Never loaded": "bad",
        Active: "ok",
        OK: "ok",
        Failed: "bad",
        Cancelled: "warn",
        Waiting: "warn",
        "Will skip": "warn",
        Running: "run",
        Queued: "run",
      } as Record<string, string>
    )[value] ?? "muted";
  return <span className={"pill " + kind}>{t(value)}</span>;
}
export function Stats({ items }: { items: [string, string | number][] }) {
  return (
    <div className="kpis">
      {items.map(([label, value]) => (
        <div className="kpi" key={label}>
          <span>{t(label)}</span>
          <b>{typeof value === "number" ? value.toLocaleString() : value}</b>
        </div>
      ))}
    </div>
  );
}
export const trHeaders = (headers: string[]) =>
  headers.map((s, i) => (
    <th key={i} scope="col">
      {t(s)}
    </th>
  ));
