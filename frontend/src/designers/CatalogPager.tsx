import { Fragment, useState } from "react";
import { t } from "../i18n";

export function useCatalogPage<T>(
  all: T[],
  matches: (row: T, search: string) => boolean,
) {
  const [search, term] = useState(""),
    [page, go] = useState(1),
    [size, resize] = useState(25);
  const filtered = all.filter((row) =>
    matches(row, search.trim().toLowerCase()),
  );
  const pages = Math.max(1, Math.ceil(filtered.length / size)),
    current = Math.min(page, pages),
    start = (current - 1) * size;
  const numbers = [
    ...new Set([
      1,
      current - 2,
      current - 1,
      current,
      current + 1,
      current + 2,
      pages,
    ]),
  ]
    .filter((n) => n >= 1 && n <= pages)
    .sort((a, b) => a - b);
  const button = (label: string, glyph: string, destination: number) => (
    <button
      className="btn small ghost"
      aria-label={t(label)}
      disabled={destination === current}
      onClick={() => go(destination)}
    >
      {glyph}
    </button>
  );
  return {
    items: filtered.slice(start, start + size),
    search,
    filter: (value: string) => {
      term(value);
      go(1);
    },
    total: filtered.length,
    controls: filtered.length > 0 && (
      <nav className="pager" aria-label={t("Pages")}>
        <span className="muted small">
          {start + 1}–{Math.min(start + size, filtered.length)} {t("of")}{" "}
          {filtered.length}
        </span>
        {pages > 1 && (
          <>
            {button("First page", "«", 1)}
            {button("Previous page", "‹", Math.max(1, current - 1))}
            {numbers.map((n, i) => (
              <Fragment key={n}>
                {i > 0 && n - numbers[i - 1] > 1 && (
                  <span className="muted">…</span>
                )}
                <button
                  className={
                    "btn small " + (n === current ? "primary" : "ghost")
                  }
                  aria-current={n === current ? "page" : undefined}
                  onClick={() => go(n)}
                >
                  {n}
                </button>
              </Fragment>
            ))}
            {button("Next page", "›", Math.min(pages, current + 1))}
            {button("Last page", "»", pages)}
          </>
        )}
        <select
          aria-label={t("Rows per page")}
          value={size}
          onChange={(e) => {
            resize(Number(e.target.value));
            go(1);
          }}
        >
          {[25, 50, 100, 200].map((n) => (
            <option key={n} value={n}>
              {n} {t("per page")}
            </option>
          ))}
        </select>
      </nav>
    ),
  };
}
