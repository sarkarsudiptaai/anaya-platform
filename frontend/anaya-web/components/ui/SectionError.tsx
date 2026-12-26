// Per-section honest error state: rendered INSTEAD of an empty list when
// that section's call failed, so 403/5xx/unreachable never look like
// "none yet". Server- and client-component safe.
import { sectionError, type SectionState } from '@/lib/section-state';

export default function SectionError({
  state, what,
}: {
  state: SectionState | undefined;
  what: string;
}) {
  const text = sectionError(state, what);
  if (!text) return null;
  return (
    <p role="alert" className="mb-3 rounded-lg border border-red-500/60 bg-red-500/10 px-3 py-2 text-sm text-red-300">
      {text}
    </p>
  );
}
