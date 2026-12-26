// Slice B audit client bits: webhook delivery replay (the only replay
// the backend supports — audit rows are append-only and never replayed).
'use client';
import { useState } from 'react';
import { useRouter } from 'next/navigation';
import { replayDeliveryAction } from './actions';

export function ReplayButton({ deliveryId, status, canReplay }: {
  deliveryId: string; status: string; canReplay: boolean;
}) {
  const router = useRouter();
  const [busy, setBusy] = useState(false);
  const [msg, setMsg] = useState<string | null>(null);
  if (!['FAILED', 'DEAD_LETTER', 'RETRYING'].includes(status)) return null;
  if (!canReplay) return <span className="text-xs text-muted">Replay needs integration.dispatch</span>;
  return (
    <span className="inline-flex items-center gap-2">
      <button type="button" disabled={busy}
        className="rounded-md border border-teal-500/60 px-3 py-1.5 text-xs font-medium text-teal-300 disabled:opacity-40"
        onClick={async () => {
          setBusy(true); setMsg(null);
          const r = await replayDeliveryAction(deliveryId);
          setBusy(false);
          setMsg(r.ok ? 'Replay queued.' : r.error ?? 'Replay refused.');
          if (r.ok) router.refresh();
        }}>
        {busy ? 'Replaying…' : 'Replay delivery'}
      </button>
      {msg ? <span role="status" className="text-xs text-slate-300">{msg}</span> : null}
    </span>
  );
}
