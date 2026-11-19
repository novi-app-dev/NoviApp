import { useState, type ReactNode } from "react";
import { useDebounced } from "../components/AddressInput";
import { useList } from "./useCrud";

import { t } from "../i18n";
export interface Row { title: ReactNode; sub?: ReactNode; badge?: ReactNode; dim?: boolean }

interface Props<T> {
  name: string;                                   // cache key
  url: (search: string, filter: boolean, pageSize: number) => string;
  filterLabel?: string;                           // e.g. "Show inactive"
  localSearch?: (item: T, text: string) => boolean; // for endpoints without a search parameter
  row: (item: T) => Row;
  getId: (item: T) => number;
  selectedId: number | null;
  onSelect: (id: number) => void;
  onNew?: () => void;
  newLabel?: string;
  searchPlaceholder?: string;
}

const PAGE = 50;

/** Searchable list on the left of every admin section. */
export function ListPane<T>(p: Props<T>) {
  const [search, setSearch] = useState("");
  const [filter, setFilter] = useState(false);
  const [pageSize, setPageSize] = useState(PAGE);
  const text = useDebounced(search.trim(), 250);
  const list = useList<T>([p.name], p.url(p.localSearch ? "" : text, filter, pageSize));
  const items = (list.data?.items ?? []).filter(i => !p.localSearch || !text || p.localSearch(i, text.toLowerCase()));
  const total = p.localSearch ? items.length : list.data?.total ?? 0;

  return (
    <div className="list-pane">
      <div className="list-tools">
        <input type="search" placeholder={p.searchPlaceholder ?? t("Search")} value={search} aria-label={t("Search")}
          onChange={e => { setSearch(e.target.value); setPageSize(PAGE); }} />
        {p.onNew && <button className="primary" onClick={p.onNew}>+ {p.newLabel ?? t("New")}</button>}
      </div>
      {p.filterLabel && (
        <label className="check list-filter"><input type="checkbox" checked={filter} onChange={e => setFilter(e.target.checked)} /> {p.filterLabel}</label>
      )}
      {list.isLoading && <p className="muted small pad">{t("Loading…")}</p>}
      {list.error && <p className="error small pad">{list.error.message}</p>}
      {list.data && items.length === 0 && <p className="muted small pad">{t("Nothing found.")}</p>}
      <ul className="rows">
        {items.map(item => {
          const r = p.row(item);
          const id = p.getId(item);
          return (
            <li key={id}>
              <button className={`list-row${id === p.selectedId ? " selected" : ""}${r.dim ? " dim" : ""}`} onClick={() => p.onSelect(id)}>
                <span className="row-title">{r.title}{r.badge}</span>
                {r.sub && <span className="row-sub">{r.sub}</span>}
              </button>
            </li>
          );
        })}
      </ul>
      {!p.localSearch && total > items.length && (
        <button className="more" onClick={() => setPageSize(s => Math.min(s + PAGE, 500))}>
          {t("Show more ({shown} of {total})", { shown: items.length, total })}
        </button>
      )}
    </div>
  );
}

export const Badge = ({ kind, children }: { kind: "warn" | "danger" | "ok" | "muted"; children: ReactNode }) =>
  <span className={`badge-s ${kind}`}>{children}</span>;
