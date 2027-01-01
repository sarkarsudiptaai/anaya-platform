'use server';

import { revalidatePath } from 'next/cache';

import {
  saveClientVersions, saveStorefrontConfig, testStorefrontConnection,
  type ConnectionTest,
} from '@/lib/clients-api';
import type { ClientVersions, StorefrontClientConfig } from '@/lib/clients-shared';

export type ClientsResult = { ok: boolean; error?: string };

export async function saveStorefrontAction(
  c: StorefrontClientConfig,
): Promise<ClientsResult> {
  if (c.enabled && !c.storeId)
    return { ok: false, error: 'Pick a store before enabling the storefront.' };
  const r = await saveStorefrontConfig({
    enabled: c.enabled,
    storeId: c.storeId,
    storeName: c.storeName.trim(),
  });
  if (r.ok) revalidatePath('/app/admin/clients');
  return { ok: r.ok, error: r.error };
}

export async function saveVersionsAction(
  v: ClientVersions,
): Promise<ClientsResult> {
  const okVersion = (s: string) => s.trim() === '' || /^\d+(\.\d+){0,3}$/.test(s.trim());
  if (!okVersion(v.wpfMinVersion) || !okVersion(v.androidMinVersion))
    return { ok: false, error: 'Versions look like 0.5.0 — numbers and dots only.' };
  const r = await saveClientVersions({
    wpfMinVersion: v.wpfMinVersion.trim(),
    androidMinVersion: v.androidMinVersion.trim(),
  });
  if (r.ok) revalidatePath('/app/admin/clients');
  return { ok: r.ok, error: r.error };
}

export async function testConnectionAction(
  storeId: string,
): Promise<ConnectionTest> {
  return testStorefrontConnection(storeId);
}
