// Slice 14 (S-E11.28): loading skeleton for app routes.
export default function Loading() {
  return (
    <div aria-busy="true" aria-label="Loading" className="animate-pulse space-y-3">
      <div className="h-8 w-1/3 rounded bg-panel" />
      <div className="h-24 rounded bg-panel" />
      <div className="h-24 rounded bg-panel" />
    </div>
  );
}
