// Server-only client-setup storage: audited platform settings
// (category CLIENTS, platform.config.read/manage), same pattern as
// DPDP/onboarding. No secrets are stored or shown here.
import 'server-only';

import { config } from './config';
import { listSettings, upsertSetting } from './platform-api';
import {
  EMPTY_CLIENT_VERSIONS, EMPTY_STOREFRONT_CONFIG,
  parseClientVersions, parseStorefrontConfig,
  type ClientVersions, type StorefrontClientConfig,
} from './clients-shared';

export type ClientsState = {
  live: boolean; kind: string;
  storefront: StorefrontClientConfig;
  versions: ClientVersions;
};

const save = (key: string, value: unknown, description: string) =>
  upsertSetting({
    key, category: 'CLIENTS', valueType: 'JSON',
    value: JSON.stringify(value), storeId: null, isFeatureFlag: false,
    description,
  });

export async function getClientsState(): Promise<ClientsState> {
  const result = await listSettings('CLIENTS');
  if (!result.live || !result.data)
    return {
      live: false, kind: result.kind,
      storefront: EMPTY_STOREFRONT_CONFIG, versions: EMPTY_CLIENT_VERSIONS,
    };
  const byKey = new Map(result.data.items.map((s) => [s.key, s.value]));
  return {
    live: true, kind: 'live',
    storefront: parseStorefrontConfig(byKey.get('clients.storefront')),
    versions: parseClientVersions(byKey.get('clients.versions')),
  };
}

export const saveStorefrontConfig = (c: StorefrontClientConfig) =>
  save('clients.storefront', c, 'Storefront client setup: enabled, store, display name');
export const saveClientVersions = (v: ClientVersions) =>
  save('clients.versions', v, 'Client minimum versions: WPF POS, Android handheld');

export type ConnectionTest = {
  ok: boolean; message: string;
};

/** Prove the public path the storefront will use: anonymous config
 * discovery via Gateway, then a public catalog read for that tenant. */
export async function testStorefrontConnection(
  expectedStoreId: string,
): Promise<ConnectionTest> {
  try {
    const res = await fetch(`${config.gatewayUrl}/identity/api/storefront/config`, {
      cache: 'no-store', signal: AbortSignal.timeout(8000),
    });
    if (res.status === 404)
      return { ok: false, message: 'Not live yet — save with Enabled on, then test again.' };
    if (!res.ok)
      return { ok: false, message: `Gateway answered ${res.status} for storefront config.` };
    const cfg = (await res.json()) as { tenantId?: string; storeId?: string; storeName?: string };
    if (!cfg.tenantId || !cfg.storeId)
      return { ok: false, message: 'Config endpoint returned no tenant/store.' };
    if (expectedStoreId && cfg.storeId !== expectedStoreId)
      return { ok: false, message: 'Live config points at a different store than selected — save again.' };
    const cat = await fetch(
      `${config.gatewayUrl}/catalog/api/storefront/categories?tenantId=${encodeURIComponent(cfg.tenantId)}`,
      { cache: 'no-store', signal: AbortSignal.timeout(8000) });
    if (!cat.ok)
      return { ok: false, message: `Config live for “${cfg.storeName ?? 'store'}”, but catalog read answered ${cat.status}.` };
    const rows = (await cat.json()) as unknown[];
    return {
      ok: true,
      message: `Connected — “${cfg.storeName ?? 'store'}” live, ${Array.isArray(rows) ? rows.length : 0} categories visible to the storefront.`,
    };
  } catch {
    return { ok: false, message: 'Could not reach the Gateway — check backend APIs are running.' };
  }
}
