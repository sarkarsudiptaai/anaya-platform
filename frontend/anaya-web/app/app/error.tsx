'use client';
// Slice 14 (S-E11.28): route error boundary — honest error, never demo.
export default function ErrorPage({ error, reset }: {
  error: Error & { digest?: string };
  reset: () => void;
}) {
  return (
    <div role="alert" className="rounded-xl border border-red-500/60 bg-red-500/10 p-4">
      <h1 className="text-lg font-semibold text-red-200">Something went wrong</h1>
      <p className="mt-2 text-sm text-red-100">
        The screen could not load. Your data is unchanged — retry, or go
        back and try again. Reference: {error.digest ?? 'local'}
      </p>
      <button type="button" onClick={reset}
        className="mt-3 min-h-[44px] rounded-lg border border-red-400 px-3 py-2 text-sm text-red-100 focus-visible:ring-2 focus-visible:ring-teal-400">
        Retry
      </button>
    </div>
  );
}
