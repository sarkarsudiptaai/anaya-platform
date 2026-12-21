// Auth helpers for the Anaya web app — Keycloak (realm `anaya`, client
// `anaya-web`, confidential, standard flow, NO PKCE) via the Identity
// service through the Gateway. See KEYCLOAK_SETUP.md and
// IDENTITY_EXIT_CHECK.md in the service template.
//
// Anaya stores NO passwords anywhere. The browser is sent to Keycloak to
// sign in; Identity exchanges the code (it holds the client secret — the
// frontend never sees it) and mints the platform JWT pair, which lives in
// httpOnly cookies. Tokens are never logged or rendered.
import { cookies } from 'next/headers';
import { redirect } from 'next/navigation';
import { io } from 'next/cache';

import { callbackUrl } from './config';
import {
  buildKeycloakAuthorizeUrl,
  buildKeycloakLogoutUrl,
} from './auth-url';
import {
  ACCESS_TOKEN_COOKIE,
  REFRESH_TOKEN_COOKIE,
  gatewayJson,
  getAccessToken,
  getRefreshToken,
} from './gateway';
import { decodeSession, isExpired, type SessionUser } from './session';

/** Platform token pair, exactly as Identity returns it (AuthResponse). */
export type AuthTokens = {
  accessToken: string;
  refreshToken: string;
  expiresInSeconds: number;
  userId: string;
  tenantId: string;
  roles: string[];
  permissions: string[];
};

/** Refresh tokens live 7 days (Identity default). */
export const REFRESH_TOKEN_MAX_AGE_SECONDS = 7 * 24 * 60 * 60;

/** Cookie flags for the token pair: httpOnly, path /, lax, secure in prod. */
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

/** Keycloak authorize URL — the browser is sent here to sign in. */
export { buildKeycloakAuthorizeUrl };

/** Keycloak logout URL — the browser is sent here after cookies are cleared. */
export { buildKeycloakLogoutUrl };

export type TokenExchangeResult =
  | { ok: true; tokens: AuthTokens }
  | {
      ok: false;
      reason: 'unreachable' | 'rejected' | 'failed';
      status: number;
    };

/**
 * Exchange a Keycloak authorization code for the platform token pair.
 * `unreachable` = the Gateway/Identity could not be reached at all;
 * `rejected` = Identity refused the code (expired, reused, or the email
 * has no Anaya account); `failed` = anything else.
 */
export async function exchangeCodeForTokens(
  code: string,
): Promise<TokenExchangeResult> {
  const result = await gatewayJson<AuthTokens>('/identity/api/auth/login', {
    method: 'POST',
    body: JSON.stringify({ authorizationCode: code, redirectUri: callbackUrl }),
  });
  if (!result.ok) {
    if (result.status === 0) {
      return { ok: false, reason: 'unreachable', status: 0 };
    }
    if (result.status === 400 || result.status === 401) {
      return { ok: false, reason: 'rejected', status: result.status };
    }
    return { ok: false, reason: 'failed', status: result.status };
  }
  if (!result.data) {
    return { ok: false, reason: 'failed', status: result.status };
  }
  return { ok: true, tokens: result.data };
}

/**
 * Rotate the token pair with the refresh cookie. Returns the new pair, or
 * null when there is no refresh token or Identity refuses it (revoked,
 * expired, reused). The caller sets the new cookies.
 */
export async function refreshAccessToken(): Promise<AuthTokens | null> {
  const refreshToken = await getRefreshToken();
  if (!refreshToken) return null;
  const result = await gatewayJson<AuthTokens>('/identity/api/auth/refresh', {
    method: 'POST',
    body: JSON.stringify({ refreshToken }),
  });
  if (!result.ok || !result.data) return null;
  return result.data;
}

/** Sign out: clear both token cookies, then leave Keycloak too. */
export async function logout(): Promise<void> {
  'use server';
  const jar = await cookies();
  jar.delete(ACCESS_TOKEN_COOKIE);
  jar.delete(REFRESH_TOKEN_COOKIE);
  redirect(buildKeycloakLogoutUrl());
}


/**
 * The signed-in user from the access-token claims (S-E11.1), or null when
 * there is no usable/expired token. Display + gating only — every service
 * still validates the token and its permissions.
 */
export async function getSessionUser(): Promise<SessionUser | null> {
  // Expiry is a clock read (isExpired defaults to Date.now()). With
  // Cache Components + Partial Prefetching, cookies() can resolve during
  // runtime prerendering and the synchronous clock read after it still
  // trips "unstable value Date.now() while prerendering" (live finding
  // 2026-12-20, dashboard shell). await io() first so this always runs
  // at request time — same pattern as the dashboard pages.
  await io();
  const session = decodeSession(await getAccessToken());
  if (!session || isExpired(session)) return null;
  return session;
}
