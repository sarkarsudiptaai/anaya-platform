// Server-only typed client for device provisioning + fleet health
// (POS 5008 via Gateway, Slice 4 S-E3.1/S-E3.4). Shapes copied from
// Anaya.Pos.Application DeviceSyncDtos. Demo only on explicit opt-in
// (S-E5.13); unreachable is an honest offline/error state.
import 'server-only';

import { gatewayFetch, gatewayJson } from './gateway';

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

// ---- Device admin (pos.device.manage; DevicesController) ----

export type DeviceMutation<T> = {
  ok: boolean;
  status: number;
  data: T | null;
  error?: string;
};

/** Create/reissue answer: the enrolment code is returned exactly once;
 * only its hash is stored server-side. Show it once, never persist it. */
export type CreateDeviceResult = {
  device: Device;
  enrolmentCode: string;
  enrolmentExpiresAt: string;
};

async function mutate<T>(
  path: string,
  init: RequestInit,
): Promise<DeviceMutation<T>> {
  let res: Response;
  try {
    res = await gatewayFetch(path, init);
  } catch {
    return {
      ok: false,
      status: 0,
      data: null,
      error: 'Could not reach the Anaya services. Check the Gateway is running.',
    };
  }
  if (!res.ok) {
    let detail: string | undefined;
    try {
      const body = (await res.json()) as { detail?: unknown; title?: unknown };
      if (typeof body.detail === 'string') detail = body.detail;
      else if (typeof body.title === 'string') detail = body.title;
    } catch {
      // Status-based message below.
    }
    const fallback =
      res.status === 400
        ? 'POS refused those fields — check them and try again.'
        : res.status === 401
          ? 'Your sign-in has expired — log in again.'
          : res.status === 403
            ? 'You do not have permission for this step (pos.device.manage).'
            : res.status === 404
              ? 'That device no longer exists.'
              : res.status === 409
                ? 'A device with that code already exists.'
                : `The services answered ${res.status}.`;
    return { ok: false, status: res.status, data: null, error: detail ?? fallback };
  }
  if (res.status === 204) return { ok: true, status: 204, data: null };
  return { ok: true, status: res.status, data: (await res.json()) as T };
}

/** POST /pos/api/devices — creates a PENDING device + one-time enrolment code. */
export function createDevice(input: {
  storeId: string;
  tillId: string | null;
  deviceType: string;
  code: string;
  name: string;
  priceListId: string | null;
}): Promise<DeviceMutation<CreateDeviceResult>> {
  return mutate<CreateDeviceResult>('/pos/api/devices', {
    method: 'POST',
    body: JSON.stringify(input),
  });
}

/** POST /pos/api/devices/{id}/revoke — the device credential stops working. */
export function revokeDevice(
  id: string,
  reason: string | null,
): Promise<DeviceMutation<Device>> {
  return mutate<Device>(`/pos/api/devices/${id}/revoke`, {
    method: 'POST',
    body: JSON.stringify({ reason }),
  });
}

/** POST /pos/api/devices/{id}/reissue-enrolment — fresh one-time code. */
export function reissueEnrolment(
  id: string,
): Promise<DeviceMutation<CreateDeviceResult>> {
  return mutate<CreateDeviceResult>(`/pos/api/devices/${id}/reissue-enrolment`, {
    method: 'POST',
  });
}

/** PUT /pos/api/devices/{id}/price-list — null clears the device override
 * (the store price list then applies). */
export function assignDevicePriceList(
  id: string,
  priceListId: string | null,
): Promise<DeviceMutation<Device>> {
  return mutate<Device>(`/pos/api/devices/${id}/price-list`, {
    method: 'PUT',
    body: JSON.stringify({ priceListId }),
  });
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
