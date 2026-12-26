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

import { callbackUrl, config } from './config';
import {
  buildKeycloakAuthorizeUrl,
  buildKeycloakLogoutUrl,
} from './auth-url';
import {
  ACCESS_TOKEN_COOKIE,
  OAUTH_STATE_COOKIE,
  REFRESH_TOKEN_COOKIE,
  gatewayJson,
  getAccessToken,
  getRefreshToken,
  refreshSession,
} from './gateway';
import {
  decodeSession,
  isExpired,
  landingPath,
  type SessionUser,
} from './session';

export { OAUTH_STATE_COOKIE };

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

/** Refresh-token cookie lifetime + flags live in lib/gateway (shared with
 * the refresh path); re-exported here for the auth routes. */
export {
  REFRESH_TOKEN_MAX_AGE_SECONDS,
  authCookieOptions,
} from './gateway';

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
 * Rotate the token pair with the refresh cookie (single-flight in
 * lib/gateway — Identity treats reuse of a rotated token as theft).
 * Returns the new pair, or null when there is no refresh token or
 * Identity refuses it (revoked, expired, reused).
 */
export async function refreshAccessToken(): Promise<AuthTokens | null> {
  const pair = await refreshSession();
  if (!pair) return null;
  return {
    accessToken: pair.accessToken,
    refreshToken: pair.refreshToken,
    expiresInSeconds: pair.expiresInSeconds,
    userId: pair.userId ?? '',
    tenantId: pair.tenantId ?? '',
    roles: pair.roles ?? [],
    permissions: pair.permissions ?? [],
  };
}

/** Where this token pair lands after sign-in — by role (landingPath),
 * falling back to the roles Identity returned when claims don't decode. */
export function landingPathForTokens(tokens: AuthTokens): string {
  const session = decodeSession(tokens.accessToken);
  if (session) return landingPath(session);
  return landingPath({
    userId: tokens.userId,
    name: '',
    email: '',
    tenantId: tokens.tenantId,
    roles: tokens.roles,
    permissions: tokens.permissions,
    storeIds: [],
    expiresAt: null,
  });
}

async function postIdentityLogout(
  refreshToken: string,
  accessToken: string | undefined,
): Promise<number> {
  try {
    // Direct fetch with explicit tokens: after a rotation the cookie jar
    // may still hand back the expired access token in this request.
    const res = await fetch(`${config.gatewayUrl}/identity/api/auth/logout`, {
      method: 'POST',
      headers: {
        'Content-Type': 'application/json',
        ...(accessToken ? { Authorization: `Bearer ${accessToken}` } : {}),
      },
      body: JSON.stringify({ refreshToken }),
      cache: 'no-store',
    });
    return res.status;
  } catch {
    return 0;
  }
}

/**
 * Revoke the refresh token at Identity BEFORE the cookies are cleared
 * (POST /identity/api/auth/logout, authenticated). When the access
 * token has already expired the first call 401s, so rotate once and
 * revoke the new pair instead. Best-effort: sign-out must still clear
 * the local cookies and end the Keycloak session when Identity is
 * unreachable — a stuck sign-out is worse than a refresh token that
 * expires on its own.
 */
export async function revokeRefreshToken(): Promise<void> {
  const refreshToken = await getRefreshToken();
  if (!refreshToken) return;
  const status = await postIdentityLogout(
    refreshToken,
    await getAccessToken(),
  );
  if (status === 401) {
    const pair = await refreshSession();
    if (pair) await postIdentityLogout(pair.refreshToken, pair.accessToken);
  }
}

/** Sign out: revoke at Identity, clear both token cookies, leave Keycloak. */
export async function logout(): Promise<void> {
  'use server';
  await revokeRefreshToken();
  const jar = await cookies();
  jar.delete(ACCESS_TOKEN_COOKIE);
  jar.delete(REFRESH_TOKEN_COOKIE);
  jar.delete(OAUTH_STATE_COOKIE);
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
