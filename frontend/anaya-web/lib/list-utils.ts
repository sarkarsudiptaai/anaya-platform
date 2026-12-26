// Slice B: shared list pagination/search helpers (pure, unit-tested).
export function parsePage(raw: string | string[] | undefined, fallback = 1): number {
  const v = Array.isArray(raw) ? raw[0] : raw;
  const n = Number(v);
  return Number.isInteger(n) && n > 0 ? n : fallback;
}
export function pageCount(total: number, pageSize: number): number {
  return Math.max(1, Math.ceil(Math.max(0, total) / Math.max(1, pageSize)));
}
export function clampPage(page: number, total: number, pageSize: number): number {
  return Math.min(Math.max(1, page), pageCount(total, pageSize));
}
export function filterBySearch<T>(rows: T[], query: string, fields: (row: T) => (string | null | undefined)[]): T[] {
  const q = query.trim().toLowerCase();
  if (!q) return rows;
  return rows.filter((r) => fields(r).some((f) => (f ?? '').toLowerCase().includes(q)));
}
export function paginate<T>(rows: T[], page: number, pageSize: number): { items: T[]; page: number; total: number; pages: number } {
  const p = clampPage(page, rows.length, pageSize);
  return { items: rows.slice((p - 1) * pageSize, p * pageSize), page: p, total: rows.length, pages: pageCount(rows.length, pageSize) };
}
/** Query string for a pager link, preserving other params. */
export function pageHref(base: string, params: Record<string, string | undefined>, page: number, pageParam = 'page'): string {
  const q = new URLSearchParams();
  for (const [k, v] of Object.entries(params)) if (v) q.set(k, v);
  if (page > 1) q.set(pageParam, String(page)); else q.delete(pageParam);
  const s = q.toString();
  return s ? `${base}?${s}` : base;
}
