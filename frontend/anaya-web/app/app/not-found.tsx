import Link from 'next/link';
// Slice 14 (S-E11.28): 404 inside the shell with a next action.
export default function NotFound() {
  return (
    <div className="rounded-xl border border-panel-border bg-panel p-4">
      <h1 className="text-lg font-semibold text-ink-strong">Screen not found</h1>
      <p className="mt-2 text-sm text-muted">
        This screen does not exist (or your role cannot open it).
      </p>
      <Link href="/app/search" className="mt-3 inline-block text-teal-300 underline">
        Search Anaya →
      </Link>
    </div>
  );
}
