import { useState } from "react";
import { t } from "../i18n";
export function useCatalogPage<T>(
  all: T[],
  matches: (row: T, search: string) => boolean,
) {
  const [search, term] = useState(""),
    [page, go] = useState(1),
    [size, resize] = useState(25);
  const filtered = all.filter((r) => matches(r, search.trim().toLowerCase())),
    pages = Math.max(1, Math.ceil(filtered.length / size)),
    current = Math.min(page, pages);
  return {
    items: filtered.slice((current - 1) * size, current * size),
    search,
    filter: (s: string) => {
      term(s);
      go(1);
    },
    total: filtered.length,
    controls: (
      <div className="toolbar">
        <button disabled={current === 1} onClick={() => go(1)}>
          {t("First page")}
        </button>
        <button disabled={current === 1} onClick={() => go(current - 1)}>
          {t("Previous page")}
        </button>
        <span>
          {current} / {pages}
        </span>
        <button disabled={current === pages} onClick={() => go(current + 1)}>
          {t("Next page")}
        </button>
        <button disabled={current === pages} onClick={() => go(pages)}>
          {t("Last page")}
        </button>
        <label>
          {t("Rows per page")}
          <select
            aria-label={t("Rows per page")}
            value={size}
            onChange={(e) => {
              resize(Number(e.target.value));
              go(1);
            }}
          >
            {[25, 50, 100, 200].map((n) => (
              <option key={n}>{n}</option>
            ))}
          </select>
        </label>
      </div>
    ),
  };
}
