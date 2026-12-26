// Per-section load state (Critical/High frontend gaps): a failed section
// must say WHY it is empty (unreachable / 403 / 5xx / 404) instead of
// masking the failure as "none yet". Client-safe (no server imports).
import type { GatewayKind } from './session';

export type SectionState = {
  kind: GatewayKind;
  status: number;
};

export const LIVE_SECTION: SectionState = { kind: 'live', status: 200 };

/** Extract the section state from an ApiResult-shaped value. */
export function sectionStateOf(result: {
  live: boolean; status: number; kind: GatewayKind;
}): SectionState {
  return { kind: result.live ? 'live' : result.kind, status: result.status };
}

/**
 * Honest per-section error text, or null when the section loaded live.
 * `what` names the section, e.g. "Replenishment suggestions".
 */
export function sectionError(state: SectionState | undefined, what: string): string | null {
  if (!state || state.kind === 'live') return null;
  switch (state.kind) {
    case 'unreachable':
      return `${what} unavailable — backend unreachable. This is not an empty list.`;
    case 'forbidden':
      return `${what} unavailable — you do not have permission to view this (403).`;
    case 'unauthenticated':
      return `${what} unavailable — sign in again (401).`;
    case 'not-found':
      return `${what} not found (404) — nothing recorded yet, or the route is missing.`;
    default:
      return `${what} failed to load — the service answered ${state.status || 'an error'}. This is not an empty list.`;
  }
}

export function sectionLive(state: SectionState | undefined): boolean {
  return !state || state.kind === 'live';
}
