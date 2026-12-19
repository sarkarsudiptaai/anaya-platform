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

export function enrolDevice(input: {
  deviceCode: string;
  enrolmentCode: string;
  appVersion: string;
  platform: string;
}): Promise<DeviceCallResult<EnrolResponse>> {
  return deviceCall('/pos/api/devices/enrol', null, {
    method: 'POST',
    body: JSON.stringify(input),
  });
}

export type PackSnapshot = {
  deviceId: string;
  storeId: string;
  effectivePriceListId: string | null;
  packVersion: number;
  ackedVersion: number;
  entries: MasterPackEntry[];
};

export function fetchPackSnapshot(
  deviceId: string,
  credential: string,
): Promise<DeviceCallResult<PackSnapshot>> {
  return deviceCall(`/pos/api/devices/${deviceId}/pack/snapshot`, credential);
}

export type PackDelta = {
  deviceId: string;
  fromVersion: number;
  packVersion: number;
  entries: MasterPackEntry[];
};

export function fetchPackDelta(
  deviceId: string,
  credential: string,
  sinceVersion: number,
): Promise<DeviceCallResult<PackDelta>> {
  return deviceCall(
    `/pos/api/devices/${deviceId}/pack/delta?sinceVersion=${sinceVersion}`,
    credential,
  );
}

export function ackPack(
  deviceId: string,
  credential: string,
  packVersion: number,
): Promise<DeviceCallResult<{ ackedVersion: number }>> {
  return deviceCall(`/pos/api/devices/${deviceId}/pack/ack`, credential, {
    method: 'POST',
    body: JSON.stringify({ packVersion }),
  });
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
