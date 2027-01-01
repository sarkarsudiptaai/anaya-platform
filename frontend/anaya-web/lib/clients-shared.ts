// Admin web-driven client setup (2027-01-01): pure shapes/parsers so
// they unit-test without the server. Config lives in audited platform
// settings (category CLIENTS); the storefront discovers tenant/store
// from the anonymous Identity endpoint — no hand-edited .env.local.

export type StorefrontClientConfig = {
  enabled: boolean;
  storeId: string;
  storeName: string;
};

export type ClientVersions = {
  wpfMinVersion: string;
  androidMinVersion: string;
};

export const EMPTY_STOREFRONT_CONFIG: StorefrontClientConfig = {
  enabled: false, storeId: '', storeName: '',
};
export const EMPTY_CLIENT_VERSIONS: ClientVersions = {
  wpfMinVersion: '', androidMinVersion: '',
};

function parseObject(raw: string | undefined): Record<string, unknown> {
  if (!raw) return {};
  try {
    const v = JSON.parse(raw) as unknown;
    return v && typeof v === 'object' ? (v as Record<string, unknown>) : {};
  } catch { return {}; }
}

export function parseStorefrontConfig(raw: string | undefined): StorefrontClientConfig {
  const o = parseObject(raw);
  return {
    enabled: o.enabled === true,
    storeId: typeof o.storeId === 'string' ? o.storeId : '',
    storeName: typeof o.storeName === 'string' ? o.storeName : '',
  };
}

export function parseClientVersions(raw: string | undefined): ClientVersions {
  const o = parseObject(raw);
  return {
    wpfMinVersion: typeof o.wpfMinVersion === 'string' ? o.wpfMinVersion : '',
    androidMinVersion: typeof o.androidMinVersion === 'string' ? o.androidMinVersion : '',
  };
}

/** Numeric dotted-version compare; null/blank current = unknown (not below). */
export function isBelowMinVersion(
  current: string | null | undefined, min: string,
): boolean {
  if (!current || !min.trim()) return false;
  const parts = (v: string) => v.trim().split('.').map((n) => parseInt(n, 10) || 0);
  const a = parts(current); const b = parts(min);
  for (let i = 0; i < Math.max(a.length, b.length); i++) {
    if ((a[i] ?? 0) < (b[i] ?? 0)) return true;
    if ((a[i] ?? 0) > (b[i] ?? 0)) return false;
  }
  return false;
}
