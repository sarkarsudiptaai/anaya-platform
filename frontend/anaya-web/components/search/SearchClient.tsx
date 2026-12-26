// Global search client: registry results are permission-filtered with
// the signed-in session's permissions (passed from the server page) —
// search must not advertise screens the nav hides. Entity-looking
// queries route to their owning screen. No invented results.
'use client';

import Link from 'next/link';
import { useEffect, useMemo, useState } from 'react';

import { searchEntities, type EntitySearchItem } from '@/app/app/search/actions';

import { entityRoute, recordRecent, searchModules } from '@/lib/search-shared';

export default function SearchClient({
  initialQuery,
  permissions,
  signedIn,
}: {
  initialQuery: string;
  permissions: string[];
  signedIn: boolean;
}) {
  const [query, setQuery] = useState(initialQuery);
  const results = useMemo(
    () => searchModules(query, permissions, signedIn),
    [query, permissions, signedIn],
  );
  const entity = entityRoute(query);
  const [entities, setEntities] = useState<EntitySearchItem[]>([]);
  useEffect(() => {
    if (!signedIn || query.trim().length < 2) {
      setEntities([]);
      return;
    }
    let cancelled = false;
    const timer = setTimeout(() => {
      searchEntities(query)
        .then((items) => {
          if (!cancelled) setEntities(items);
        })
        .catch(() => {
          if (!cancelled) setEntities([]);
        });
    }, 300);
    return () => {
      cancelled = true;
      clearTimeout(timer);
    };
  }, [query, signedIn]);
  return (
    <div>
      <h1 className="text-2xl font-semibold text-ink-strong">Search</h1>
      <p className="mt-2 text-sm text-muted">
        Find a screen, or type a customer phone, barcode, or document
        number to jump to its home screen.
      </p>
      <label className="mt-4 block text-sm">
        Search Anaya
        <input
          autoFocus
          type="search"
          value={query}
          onChange={(e) => setQuery(e.target.value)}
          placeholder="e.g. stock, webhook, 9876543210, INV-…"
          className="mt-1 min-h-[44px] w-full rounded-lg border border-panel-border bg-panel px-3 py-2 text-ink focus-visible:ring-2 focus-visible:ring-teal-400"
        />
      </label>
      {entity && (
        <p className="mt-4">
          <Link href={entity.href} className="font-medium text-teal-300 underline">
            {entity.label} →
          </Link>
        </p>
      )}
      {entities.length > 0 && (
        <ul className="mt-4 grid gap-2 sm:grid-cols-2" aria-label="Matching records">
          {entities.map((item) => (
            <li key={item.type + item.id}>
              <Link
                href={item.href}
                className="block rounded-lg border border-panel-border bg-panel p-3 no-underline hover:border-teal-500/60 focus-visible:ring-2 focus-visible:ring-teal-400"
              >
                <span className="font-medium text-ink-strong">{item.label}</span>
                <span className="block text-xs text-muted">
                  {item.type}
                  {item.sublabel ? ` · ${item.sublabel}` : ''}
                </span>
              </Link>
            </li>
          ))}
        </ul>
      )}
      <ul className="mt-4 grid gap-2 sm:grid-cols-2" aria-label="Matching screens">
        {results.map((r) => (
          <li key={r.href + r.label}>
            <Link
              href={r.href}
              onClick={() => recordRecent(r.href)}
              className="block rounded-lg border border-panel-border bg-panel p-3 no-underline hover:border-teal-500/60 focus-visible:ring-2 focus-visible:ring-teal-400"
            >
              <span className="font-medium text-ink-strong">{r.label}</span>
              <span className="block text-xs text-muted">{r.group}</span>
            </Link>
          </li>
        ))}
      </ul>
      {results.length === 0 && (
        <p role="status" className="mt-4 text-sm text-muted">
          No screen you can open matches “{query}”. Try “stock”, “bill”, or
          “webhook”.
        </p>
      )}
    </div>
  );
}
