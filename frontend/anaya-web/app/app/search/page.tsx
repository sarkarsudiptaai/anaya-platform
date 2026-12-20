// Slice 14 global search (S-E11.20): Ctrl-K target. Searches the module
// registry (permission-gated) and routes entity-looking queries to the
// owning screen. No invented results.
'use client';
import Link from 'next/link';
import { Suspense, useMemo, useState } from 'react';
import { useSearchParams } from 'next/navigation';
import { entityRoute, recordRecent, searchModules } from '@/lib/search-shared';

function SearchContent() {
  const params = useSearchParams();
  const [query, setQuery] = useState(params.get('q') ?? '');
  // Permissions are enforced by services; the registry search here shows
  // screens (nav already gates) — deep links still 403 honestly.
  const results = useMemo(() => searchModules(query, [], false), [query]);
  const entity = entityRoute(query);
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
          No screen matches “{query}”. Try “stock”, “bill”, or “webhook”.
        </p>
      )}
    </div>
  );
}

export default function Page() {
  return (
    <Suspense fallback={<p className="text-sm text-slate-400">Loading…</p>}>
      <SearchContent />
    </Suspense>
  );
}
