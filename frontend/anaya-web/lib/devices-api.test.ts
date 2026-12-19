import { describe, expect, it, vi } from 'vitest';

vi.mock('next/headers', () => ({ cookies: vi.fn(async () => ({ get: () => undefined })) }));
vi.mock('server-only', () => ({}));

import { queueAgeLabel, syncLabel, type DeviceHealth } from './devices-api';

function health(overrides: Partial<DeviceHealth>): DeviceHealth {
  return {
    device: {
      id: 'd1', storeId: 's1', tillId: 't1', deviceType: 'TILL',
      code: 'TILL-01', name: 'Counter', status: 'ACTIVE', priceListId: null,
      appVersion: '1.0.0', platform: 'web', lastSeenAt: null,
      ackedPackVersion: 42, ackedAt: null, queueDepth: 0,
      oldestQueuedAt: null, queuedValue: 0, printerStatus: null,
    },
    isOnline: true, latestPackVersion: 42, syncLagVersions: 0,
    isStale: false, lastClosedDayAt: null, effectivePriceListId: null,
    ...overrides,
  };
}

describe('syncLabel', () => {
  it('shows acked price-book version when current', () => {
    expect(syncLabel(health({}))).toBe('On price book v42');
  });
  it('flags stale tills with both versions', () => {
    expect(syncLabel(health({ latestPackVersion: 45, syncLagVersions: 3, isStale: true })))
      .toBe('Stale — v42 of v45');
  });
  it('shows lifecycle status for non-active devices', () => {
    const row = health({});
    row.device.status = 'REVOKED';
    expect(syncLabel(row)).toBe('REVOKED');
  });
});

describe('queueAgeLabel', () => {
  const now = new Date('2026-12-19T12:00:00Z');
  it('is null for an empty queue', () => {
    expect(queueAgeLabel(null, now)).toBeNull();
  });
  it('formats days and hours for an aged queue', () => {
    expect(queueAgeLabel('2026-12-17T09:00:00Z', now)).toBe('2d 3h');
  });
  it('formats minutes for a fresh queue', () => {
    expect(queueAgeLabel('2026-12-19T11:45:00Z', now)).toBe('15m');
  });
});
