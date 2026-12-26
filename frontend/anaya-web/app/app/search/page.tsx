// Slice 14 global search (S-E11.20): Ctrl-K target. Server page so the
// registry search is filtered by the signed-in session's permissions
// (same gating as the nav) instead of showing every screen to everyone.
import { Suspense } from 'react';
import { io } from 'next/cache';

import SearchClient from '@/components/search/SearchClient';
import { getSessionUser } from '@/lib/auth';

export default function SearchPage({
  searchParams,
}: {
  searchParams: Promise<{ q?: string }>;
}) {
  return (
    <Suspense fallback={<p className="text-sm text-slate-400">Loading…</p>}>
      <SearchContent searchParams={searchParams} />
    </Suspense>
  );
}

async function SearchContent({
  searchParams,
}: {
  searchParams: Promise<{ q?: string }>;
}) {
  await io();
  const { q = '' } = await searchParams;
  const session = await getSessionUser();
  return (
    <SearchClient
      initialQuery={q}
      permissions={session?.permissions ?? []}
      signedIn={session !== null}
    />
  );
}
