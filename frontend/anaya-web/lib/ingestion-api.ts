// Server-only device sync client (Slice 5): enrolment, master-pack
// snapshot/delta/ack, ingestion batch, heartbeat, policy, status.
// Browser code reaches these through server actions; the device
// credential travels browser -> server action -> gateway header and is
// never logged. Tenant id comes from the session JWT server-side.
import 'server-only';

import { getAccessToken, gatewayFetch } from './gateway';
import { decodeSession } from './session';
import type { IngestDocument, IngestResult, OfflinePolicy } from './device-sync';
import type { MasterPackEntry } from './master-pack';

export type DeviceCallResult<T> =
  | { ok: true; data: T }
  | { ok: false; error: string; status: number };

async function tenantId(): Promise<string> {
  const session = decodeSession(await getAccessToken());
  return session?.tenantId ?? '';
}

async function deviceCall<T>(
  path: string,
  credential: string | null,
  init?: RequestInit,
): Promise<DeviceCallResult<T>> {
  const headers = new Headers(init?.headers);
  headers.set('X-Tenant-Id', await tenantId());
  if (credential) headers.set('X-Device-Credential', credential);
  let res: Response;
  try {
    res = await gatewayFetch(path, { ...init, headers });
  } catch {
    return { ok: false, status: 0, error: 'The server is unreachable.' };
  }
  if (!res.ok) {
    let detail = `Request failed (${res.status}).`;
    try {
      const body = (await res.json()) as { detail?: string; title?: string };
      detail = body.detail ?? body.title ?? detail;
    } catch {
      // Keep the status-based message.
    }
    return { ok: false, status: res.status, error: detail };
  }
  return { ok: true, data: (await res.json()) as T };
}

export type EnrolResponse = {
  device: {
    id: string;
    deviceCode: string;
    storeId: string;
    tillId: string | null;
    deviceType: string;
    effectivePriceListId: string | null;
  };
  deviceCredential: string;
};

export async function enrolDevice(input: {
  deviceCode: string;
  enrolmentCode: string;
  appVersion: string;
  platform: string;
}): Promise<DeviceCallResult<EnrolResponse>> {
  // Backend EnrolDeviceResponse: { device: DeviceResponse (code, not
  // deviceCode), deviceCredential, effectivePriceListId } — mapped to
  // the shape the enrolment UI consumes.
  const result = await deviceCall<{
    device: {
      id: string;
      code: string;
      storeId: string;
      tillId: string | null;
      deviceType: string;
    };
    deviceCredential: string;
    effectivePriceListId: string | null;
  }>('/pos/api/devices/enrol', null, {
    method: 'POST',
    body: JSON.stringify(input),
  });
  if (!result.ok) return result;
  return {
    ok: true,
    data: {
      device: {
        id: result.data.device.id,
        deviceCode: result.data.device.code,
        storeId: result.data.device.storeId,
        tillId: result.data.device.tillId,
        deviceType: result.data.device.deviceType,
        effectivePriceListId: result.data.effectivePriceListId,
      },
      deviceCredential: result.data.deviceCredential,
    },
  };
}

export type PackSnapshot = {
  deviceId: string;
  storeId: string;
  effectivePriceListId: string | null;
  /** Backend checkpointVersion — the version to store and ack. */
  packVersion: number;
  /** A block/recall is in the pack: apply before selling. */
  hasForcedChanges: boolean;
  entries: MasterPackEntry[];
};

/** GET /pos/api/devices/{id}/sync/snapshot (DevicesController sync leg;
 * the old pack/ prefix never existed on the backend). */
export async function fetchPackSnapshot(
  deviceId: string,
  credential: string,
): Promise<DeviceCallResult<PackSnapshot>> {
  const result = await deviceCall<{
    deviceId: string;
    storeId: string;
    effectivePriceListId: string | null;
    checkpointVersion: number;
    hasForcedChanges: boolean;
    entries: MasterPackEntry[];
  }>(`/pos/api/devices/${deviceId}/sync/snapshot`, credential);
  if (!result.ok) return result;
  return {
    ok: true,
    data: {
      deviceId: result.data.deviceId,
      storeId: result.data.storeId,
      effectivePriceListId: result.data.effectivePriceListId,
      packVersion: result.data.checkpointVersion,
      hasForcedChanges: result.data.hasForcedChanges,
      entries: result.data.entries,
    },
  };
}

export type PackDelta = {
  deviceId: string;
  fromVersion: number;
  /** Checkpoint actually applied (backend nextSinceVersion) — store/ack
   * this, never latestVersion while hasMore pages remain. */
  packVersion: number;
  latestVersion: number;
  hasMore: boolean;
  hasForcedChanges: boolean;
  entries: MasterPackEntry[];
};

type RawPackDelta = {
  deviceId: string;
  sinceVersion: number;
  latestVersion: number;
  nextSinceVersion: number;
  hasMore: boolean;
  hasForcedChanges: boolean;
  entries: MasterPackEntry[];
};

/** GET /pos/api/devices/{id}/sync/delta — pages through hasMore
 * (bounded) so callers apply one complete delta, oldest first. */
export async function fetchPackDelta(
  deviceId: string,
  credential: string,
  sinceVersion: number,
): Promise<DeviceCallResult<PackDelta>> {
  const entries: MasterPackEntry[] = [];
  let cursor = sinceVersion;
  let last: RawPackDelta | null = null;
  let hasForcedChanges = false;
  for (let page = 0; page < 20; page++) {
    const result = await deviceCall<RawPackDelta>(
      `/pos/api/devices/${deviceId}/sync/delta?sinceVersion=${cursor}`,
      credential,
    );
    if (!result.ok) return result;
    last = result.data;
    entries.push(...result.data.entries);
    hasForcedChanges = hasForcedChanges || result.data.hasForcedChanges;
    cursor = result.data.nextSinceVersion;
    if (!result.data.hasMore) break;
  }
  if (!last) {
    return { ok: false, status: 0, error: 'Master pack delta was empty.' };
  }
  return {
    ok: true,
    data: {
      deviceId: last.deviceId,
      fromVersion: sinceVersion,
      packVersion: last.nextSinceVersion,
      latestVersion: last.latestVersion,
      hasMore: last.hasMore,
      hasForcedChanges,
      entries,
    },
  };
}

/** POST /pos/api/devices/{id}/sync/ack — ack only after the durable
 * local write of that pack version resolved. */
export async function ackPack(
  deviceId: string,
  credential: string,
  packVersion: number,
): Promise<DeviceCallResult<{ ackedVersion: number }>> {
  const result = await deviceCall<{ ackedPackVersion: number }>(
    `/pos/api/devices/${deviceId}/sync/ack`,
    credential,
    {
      method: 'POST',
      body: JSON.stringify({ packVersion }),
    },
  );
  if (!result.ok) return result;
  return { ok: true, data: { ackedVersion: result.data.ackedPackVersion } };
}

export type IngestBatchResponse = {
  deviceId: string;
  results: IngestResult[];
};

export function ingestBatch(
  deviceId: string,
  credential: string,
  documents: IngestDocument[],
): Promise<DeviceCallResult<IngestBatchResponse>> {
  return deviceCall(`/pos/api/devices/${deviceId}/ingestion/batch`, credential, {
    method: 'POST',
    body: JSON.stringify({ documents }),
  });
}

export function fetchOfflinePolicy(
  deviceId: string,
  credential: string,
): Promise<DeviceCallResult<OfflinePolicy>> {
  return deviceCall(`/pos/api/devices/${deviceId}/ingestion/policy`, credential);
}

export type IngestionStatus = {
  deviceId: string;
  lastIngestedSequence: number;
  lastIngestedAt: string | null;
  acceptedCount: number;
  rejectedCount: number;
  openConflictCount: number;
  oldestPendingAt: string | null;
  pendingValue: number;
  rejected: {
    clientDocumentId: string;
    deviceSequence: number;
    documentType: string;
    invoiceNumber: string | null;
    reasonCode: string | null;
    reason: string | null;
    grandTotal: number;
    firstReceivedAt: string;
  }[];
};

export function fetchIngestionStatus(
  deviceId: string,
  credential: string,
): Promise<DeviceCallResult<IngestionStatus>> {
  return deviceCall(`/pos/api/devices/${deviceId}/ingestion/status`, credential);
}

export function heartbeat(
  deviceId: string,
  credential: string,
  input: {
    appVersion: string;
    platform: string;
    queueDepth: number;
    queueOldestAt: string | null;
    queueValue: number;
  },
): Promise<DeviceCallResult<unknown>> {
  return deviceCall(`/pos/api/devices/${deviceId}/heartbeat`, credential, {
    method: 'POST',
    body: JSON.stringify(input),
  });
}
