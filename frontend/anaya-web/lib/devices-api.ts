// Server-only typed client for device provisioning + fleet health
// (POS 5008 via Gateway, Slice 4 S-E3.1/S-E3.4). Shapes copied from
// Anaya.Pos.Application DeviceSyncDtos. Demo only on explicit opt-in
// (S-E5.13); unreachable is an honest offline/error state.
import 'server-only';

import { gatewayJson } from './gateway';

export type Device = {
  id: string;
  storeId: string;
  tillId: string | null;
  deviceType: 'TILL' | 'HANDHELD';
  code: string;
  name: string;
  status: 'PENDING' | 'ACTIVE' | 'REVOKED';
  priceListId: string | null;
  appVersion: string | null;
  platform: string | null;
  lastSeenAt: string | null;
  ackedPackVersion: number;
  ackedAt: string | null;
  queueDepth: number;
  oldestQueuedAt: string | null;
  queuedValue: number;
  printerStatus: string | null;
  lastIngestedSequence?: number;
  lastIngestedAt?: string | null;
};

export type DeviceHealth = {
  device: Device;
  isOnline: boolean;
  latestPackVersion: number;
  syncLagVersions: number;
  isStale: boolean;
  lastClosedDayAt: string | null;
  effectivePriceListId: string | null;
  // Slice 5: real ingestion state (server truth), distinct from the
  // device-reported queue figures above.
  ingestionRejectedCount?: number;
  openConflictCount?: number;
  ingestionOldestPendingAt?: string | null;
  ingestionPendingValue?: number;
};

/** GET /pos/api/devices/fleet — head-office fleet health. */
export async function getFleet(storeId?: string) {
  const query = storeId ? `?storeId=${encodeURIComponent(storeId)}` : '';
  return gatewayJson<DeviceHealth[]>(`/pos/api/devices/fleet${query}`);
}

/** Plain-language sync state for one device row. */
export function syncLabel(health: DeviceHealth): string {
  if (health.device.status !== 'ACTIVE') return health.device.status;
  if (health.syncLagVersions === 0)
    return `On price book v${health.device.ackedPackVersion}`;
  return health.isStale
    ? `Stale — v${health.device.ackedPackVersion} of v${health.latestPackVersion}`
    : `Syncing — v${health.device.ackedPackVersion} of v${health.latestPackVersion}`;
}

/** Age of the oldest queued document, e.g. "2d 3h". Null when queue empty. */
export function queueAgeLabel(
  oldestQueuedAt: string | null,
  now: Date = new Date(),
): string | null {
  if (!oldestQueuedAt) return null;
  const ms = now.getTime() - new Date(oldestQueuedAt).getTime();
  if (ms < 0) return 'just now';
  const hours = Math.floor(ms / 3_600_000);
  if (hours < 1) return `${Math.max(1, Math.floor(ms / 60_000))}m`;
  if (hours < 24) return `${hours}h`;
  return `${Math.floor(hours / 24)}d ${hours % 24}h`;
}
