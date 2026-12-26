// Slice B shared pager (server-rendered links, resumable via URL).
import Link from 'next/link';
import { pageCount, pageHref } from '@/lib/list-utils';

export default function ListPager({
  base, params = {}, page, total, pageSize, pageParam = 'page', label = 'List',
}: {
  base: string; params?: Record<string, string | undefined>;
  page: number; total: number; pageSize: number; pageParam?: string; label?: string;
}) {
  const pages = pageCount(total, pageSize);
  if (total <= pageSize) {
    return <p className="mt-2 text-xs text-muted">{label}: {total} row{total === 1 ? '' : 's'}</p>;
  }
  const cls = 'rounded-md border border-panel-border px-3 py-1.5 text-sm text-ink-strong no-underline';
  return (
    <nav aria-label={`${label} pages`} className="mt-3 flex flex-wrap items-center gap-2 text-sm">
      {page > 1
        ? <Link className={cls} href={pageHref(base, params, page - 1, pageParam)}>← Previous</Link>
        : <span className={`${cls} opacity-40`}>← Previous</span>}
      <span className="text-muted">Page {page} of {pages} · {total} rows</span>
      {page < pages
        ? <Link className={cls} href={pageHref(base, params, page + 1, pageParam)}>Next →</Link>
        : <span className={`${cls} opacity-40`}>Next →</span>}
    </nav>
  );
}
