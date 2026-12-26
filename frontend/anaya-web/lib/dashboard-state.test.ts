import { describe, expect, it } from 'vitest';
import { cardErrorSub, cardStateOf, rollupCardState } from './dashboard-state';
import { sectionError, sectionStateOf } from './section-state';

describe('dashboard per-card state', () => {
  it('demo only when unreachable; 403/5xx honest', () => {
    expect(cardStateOf({ live: true, kind: 'live' })).toBe('live');
    expect(cardStateOf({ live: false, kind: 'unreachable' })).toBe('demo');
    expect(cardStateOf({ live: false, kind: 'forbidden' })).toBe('forbidden');
    expect(cardStateOf({ live: false, kind: 'error' })).toBe('error');
    expect(cardStateOf({ live: false, kind: 'not-found' })).toBe('not-found');
  });
  it('rollup: hard error beats demo, demo beats live', () => {
    expect(rollupCardState(['live', 'demo'])).toBe('demo');
    expect(rollupCardState(['demo', 'forbidden'])).toBe('forbidden');
    expect(rollupCardState(['live', 'live'])).toBe('live');
  });
  it('error sub names the failure, never demo', () => {
    expect(cardErrorSub('forbidden')).toContain('403');
    expect(cardErrorSub('error', 500)).toContain('500');
    expect(cardErrorSub('demo')).toBeUndefined();
  });
});

describe('section state', () => {
  it('failed section is not an empty list', () => {
    expect(sectionError({ kind: 'live', status: 200 }, 'Cases')).toBeNull();
    expect(sectionError({ kind: 'forbidden', status: 403 }, 'Cases')).toContain('403');
    expect(sectionError({ kind: 'error', status: 500 }, 'Cases')).toContain('not an empty list');
    expect(sectionError({ kind: 'unreachable', status: 0 }, 'Cases')).toContain('unreachable');
    expect(sectionStateOf({ live: false, status: 403, kind: 'forbidden' }))
      .toEqual({ kind: 'forbidden', status: 403 });
  });
});
