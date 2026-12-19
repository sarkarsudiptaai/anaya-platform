// Server-only gateway client. The platform JWT lives in an httpOnly cookie
// and is attached here — the browser never touches the token or the gateway.
// Every call goes through the Gateway (port 5000) with the service prefix,
// e.g. gatewayFetch('/catalog/api/brands'). See GATEWAY_ROUTES.md.
import 'server-only';

import { cookies } from 'next/headers';

import { config } from './config';
import { classifyStatus, type GatewayKind } from './session';

export const ACCESS_TOKEN_COOKIE = 'anaya_access_token';
export const REFRESH_TOKEN_COOKIE = 'anaya_refresh_token';

export async function getAccessToken(): Promise<string | undefined> {
  const jar = await cookies();
  return jar.get(ACCESS_TOKEN_COOKIE)?.value;
}

export async function getRefreshToken(): Promise<string | undefined> {
  const jar = await cookies();
  return jar.get(REFRESH_TOKEN_COOKIE)?.value;
}

export async function gatewayFetch(
  path: string,
  init?: RequestInit,
): Promise<Response> {
  const token = await getAccessToken();
  const headers = new Headers(init?.headers);
  if (token) headers.set('Authorization', `Bearer ${token}`);
  if (init?.body && !headers.has('Content-Type')) {
    headers.set('Content-Type', 'application/json');
  }
  return fetch(`${config.gatewayUrl}${path}`, {
    ...init,
    headers,
    cache: 'no-store',
  });
}

export type GatewayResult<T> = {
  ok: boolean;
  status: number;
  /** live / unreachable / unauthenticated / forbidden / not-found / error.
   * Demo fallback is allowed only for unreachable (S-E11.1). */
  kind: GatewayKind;
  data: T | null;
};

/** Fetch JSON through the gateway. Non-2xx returns { ok: false, data: null } — never throws. */
export async function gatewayJson<T>(
  path: string,
  init?: RequestInit,
): Promise<GatewayResult<T>> {
  let res: Response;
  try {
    res = await gatewayFetch(path, init);
  } catch {
    return { ok: false, status: 0, kind: 'unreachable', data: null };
  }
  if (!res.ok) return { ok: false, status: res.status, kind: classifyStatus(res.status), data: null };
  const data = (await res.json()) as T;
  return { ok: true, status: res.status, kind: 'live', data };
}
