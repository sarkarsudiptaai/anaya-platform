// Per-card live/demo discrimination for role dashboards.
// Demo figures may stand in ONLY when that card's own source is
// unreachable. A 403, 401, 404 or other 5xx on one source must not flip
// the whole dashboard to demo, and must never dress demo as truth:
// that card shows an honest error instead. Client-safe.
import type { GatewayKind } from './session';

export type CardState = 'live' | 'demo' | 'forbidden' | 'unauthenticated' | 'not-found' | 'error';

export function cardStateOf(result: {
  live: boolean; kind: GatewayKind;
}): CardState {
  if (result.live || result.kind === 'live') return 'live';
  if (result.kind === 'unreachable') return 'demo';
  return result.kind;
}

/** Sub-line for a card whose source failed honestly (never demo). */
export function cardErrorSub(state: CardState, status?: number): string | undefined {
  switch (state) {
    case 'forbidden': return 'no permission to view this figure (403)';
    case 'unauthenticated': return 'sign in again to see this figure (401)';
    case 'not-found': return 'not recorded yet (404)';
    case 'error': return `service error${status ? ` (${status})` : ''} — figure hidden, not demo`;
    default: return undefined;
  }
}

/**
 * Rollup for cards/sections with NO live source of their own (profit,
 * deliveries, weekly top sellers): demo only when some source is
 * unreachable AND none failed honestly; live when everything is live;
 * otherwise the honest failure state wins over demo.
 */
export function rollupCardState(states: CardState[]): CardState {
  const hard = states.find((s) => s !== 'live' && s !== 'demo');
  if (hard) return hard;
  if (states.includes('demo')) return 'demo';
  return 'live';
}

export function anyDemo(states: CardState[]): boolean {
  return states.includes('demo');
}

export function anyHardError(states: CardState[]): boolean {
  return states.some((s) => s !== 'live' && s !== 'demo');
}
