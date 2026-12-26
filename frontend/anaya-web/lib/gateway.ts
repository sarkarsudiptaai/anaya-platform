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
export const OAUTH_STATE_COOKIE = 'anaya_oauth_state';

/** Refresh tokens live 7 days (Identity Jwt:RefreshTokenDays default). */
export const REFRESH_TOKEN_MAX_AGE_SECONDS = 7 * 24 * 60 * 60;

/** Cookie flags for auth cookies: httpOnly, path /, lax, secure in prod
 * (localhost dev is plain http; a Secure cookie there would be dropped
 * by non-localhost http origins, so secure follows NODE_ENV). */
export function authCookieOptions(maxAgeSeconds: number): {
  path: string;
  httpOnly: boolean;
  sameSite: 'lax';
  secure: boolean;
  maxAge: number;
} {
  return {
    path: '/',
    httpOnly: true,
    sameSite: 'lax',
    secure: process.env.NODE_ENV === 'production',
    maxAge: maxAgeSeconds,
  };
}

export async function getAccessToken(): Promise<string | undefined> {
  const jar = await cookies();
  return jar.get(ACCESS_TOKEN_COOKIE)?.value;
}

export async function getRefreshToken(): Promise<string | undefined> {
  const jar = await cookies();
  return jar.get(REFRESH_TOKEN_COOKIE)?.value;
}

async function fetchWithToken(
  path: string,
  init: RequestInit | undefined,
  token: string | undefined,
): Promise<Response> {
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

export type RefreshedTokens = {
  accessToken: string;
  refreshToken: string;
  expiresInSeconds: number;
  userId?: string;
  tenantId?: string;
  roles?: string[];
  permissions?: string[];
};

/**
 * Single-flight refresh: Identity rotates the refresh token on every use
 * and treats presenting an already-rotated token as reuse (revoking all
 * of the user's tokens). Parallel requests carrying the same refresh
 * cookie must therefore share ONE rotation in this process, keyed by the
 * token being rotated. Entries are dropped as soon as they settle.
 */
const refreshInFlight = new Map<string, Promise<RefreshedTokens | null>>();

async function rotateRefreshToken(
  refreshToken: string,
): Promise<RefreshedTokens | null> {
  try {
    const res = await fetch(`${config.gatewayUrl}/identity/api/auth/refresh`, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ refreshToken }),
      cache: 'no-store',
    });
    if (!res.ok) return null;
    const tokens = (await res.json()) as Partial<RefreshedTokens>;
    if (!tokens.accessToken || !tokens.refreshToken) return null;
    const pair: RefreshedTokens = {
      accessToken: tokens.accessToken,
      refreshToken: tokens.refreshToken,
      // Identity default access lifetime is 15 minutes.
      expiresInSeconds:
        typeof tokens.expiresInSeconds === 'number' && tokens.expiresInSeconds > 0
          ? tokens.expiresInSeconds
          : 15 * 60,
      userId: tokens.userId,
      tenantId: tokens.tenantId,
      roles: tokens.roles,
      permissions: tokens.permissions,
    };
    try {
      const jar = await cookies();
      jar.set(
        ACCESS_TOKEN_COOKIE,
        pair.accessToken,
        authCookieOptions(pair.expiresInSeconds),
      );
      jar.set(
        REFRESH_TOKEN_COOKIE,
        pair.refreshToken,
        authCookieOptions(REFRESH_TOKEN_MAX_AGE_SECONDS),
      );
    } catch {
      // RSC render cannot set cookies; the in-request retry still works,
      // and proxy.ts refresh (which can set response cookies) is the
      // primary path when the access cookie has expired.
    }
    return pair;
  } catch {
    return null;
  }
}

/** Rotate the refresh-cookie token pair (single-flight). Null when there
 * is no refresh cookie or Identity refuses it. */
export async function refreshSession(): Promise<RefreshedTokens | null> {
  const refreshToken = await getRefreshToken();
  if (!refreshToken) return null;
  let pending = refreshInFlight.get(refreshToken);
  if (!pending) {
    pending = rotateRefreshToken(refreshToken).finally(() => {
      refreshInFlight.delete(refreshToken);
    });
    refreshInFlight.set(refreshToken, pending);
  }
  return pending;
}

/**
 * One refresh attempt on 401 (S-E5.13): an expired access token rotates
 * via the refresh cookie and the call retries once; only a refused
 * refresh surfaces as unauthenticated (re-login), never as demo data.
 */
async function tryRefresh(): Promise<string | null> {
  const pair = await refreshSession();
  return pair?.accessToken ?? null;
}

export async function gatewayFetch(
  path: string,
  init?: RequestInit,
): Promise<Response> {
  const token = await getAccessToken();
  const res = await fetchWithToken(path, init, token);
  if (res.status !== 401 || path.startsWith('/identity/api/auth/')) {
    return res;
  }
  const refreshed = await tryRefresh();
  if (!refreshed) return res;
  return fetchWithToken(path, init, refreshed);
}

export type GatewayResult<T> = {
  ok: boolean;
  status: number;
  /** live / unreachable / unauthenticated / forbidden / not-found / error.
   * Demo is explicit opt-in only (S-E5.13); unreachable is offline, not demo. */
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
  if (res.status === 204) return { ok: true, status: 204, kind: 'live', data: null };
  const data = (await res.json()) as T;
  return { ok: true, status: res.status, kind: 'live', data };
}
