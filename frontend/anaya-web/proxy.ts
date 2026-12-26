// Route protection for /app/* — Next.js 16 `proxy.ts` convention
// (middleware.ts is deprecated and renamed to Proxy; see the installed
// docs in node_modules/next/dist/docs/app/getting-started/proxy.md).
//
// Optimistic check + refresh: a live access cookie passes straight
// through. When the access cookie is gone/expired but a refresh cookie
// exists, the pair is rotated here (Proxy can set response cookies;
// RSC render cannot) instead of bouncing a still-signed-in user to
// /login every time the 15-minute access token lapses. Only a refresh
// Identity actually refuses (401/400) sends the user to /login with
// cookies cleared; an unreachable Identity passes through so pages can
// show their honest unreachable state and the refresh cookie survives
// for the next attempt. This does NOT validate the token — each
// service still enforces its own permissions.
import { NextResponse } from 'next/server';
import type { NextRequest } from 'next/server';

// Must match lib/gateway.ts. Kept as literals here on purpose: Proxy
// should not import shared app modules.
const ACCESS_TOKEN_COOKIE = 'anaya_access_token';
const REFRESH_TOKEN_COOKIE = 'anaya_refresh_token';
const REFRESH_TOKEN_MAX_AGE_SECONDS = 7 * 24 * 60 * 60;
const GATEWAY_URL = process.env.GATEWAY_URL ?? 'http://localhost:5000';

function cookieOptions(maxAge: number) {
  return {
    path: '/',
    httpOnly: true,
    sameSite: 'lax' as const,
    secure: process.env.NODE_ENV === 'production',
    maxAge,
  };
}

/** exp claim (seconds) without verifying — display/refresh timing only. */
function accessTokenExpired(token: string): boolean {
  const parts = token.split('.');
  if (parts.length !== 3) return true;
  try {
    const payload = JSON.parse(
      Buffer.from(
        parts[1].replace(/-/g, '+').replace(/_/g, '/'),
        'base64',
      ).toString('utf8'),
    ) as { exp?: unknown };
    return typeof payload.exp !== 'number' || payload.exp * 1000 <= Date.now();
  } catch {
    return true;
  }
}

type RefreshOutcome =
  | { kind: 'ok'; accessToken: string; refreshToken: string; expiresInSeconds: number }
  | { kind: 'refused' }
  | { kind: 'unreachable' };

/**
 * Single-flight rotation keyed by the refresh token being rotated:
 * Identity treats reuse of an already-rotated token as theft and
 * revokes all of the user's tokens, so parallel /app requests carrying
 * the same refresh cookie must share one rotation in this process.
 */
const refreshInFlight = new Map<string, Promise<RefreshOutcome>>();

async function rotate(refreshToken: string): Promise<RefreshOutcome> {
  try {
    const res = await fetch(`${GATEWAY_URL}/identity/api/auth/refresh`, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ refreshToken }),
      cache: 'no-store',
    });
    if (res.status === 400 || res.status === 401) return { kind: 'refused' };
    if (!res.ok) return { kind: 'unreachable' };
    const tokens = (await res.json()) as {
      accessToken?: string;
      refreshToken?: string;
      expiresInSeconds?: number;
    };
    if (!tokens.accessToken || !tokens.refreshToken) {
      return { kind: 'unreachable' };
    }
    return {
      kind: 'ok',
      accessToken: tokens.accessToken,
      refreshToken: tokens.refreshToken,
      expiresInSeconds:
        typeof tokens.expiresInSeconds === 'number' && tokens.expiresInSeconds > 0
          ? tokens.expiresInSeconds
          : 15 * 60,
    };
  } catch {
    return { kind: 'unreachable' };
  }
}

function refreshOnce(refreshToken: string): Promise<RefreshOutcome> {
  let pending = refreshInFlight.get(refreshToken);
  if (!pending) {
    pending = rotate(refreshToken).finally(() => {
      refreshInFlight.delete(refreshToken);
    });
    refreshInFlight.set(refreshToken, pending);
  }
  return pending;
}

/** Cookie header for the downstream render with the rotated pair swapped in. */
function withRotatedCookies(
  request: NextRequest,
  accessToken: string,
  refreshToken: string,
): string {
  const kept = (request.headers.get('cookie') ?? '')
    .split(';')
    .map((part) => part.trim())
    .filter(
      (part) =>
        part &&
        !part.startsWith(`${ACCESS_TOKEN_COOKIE}=`) &&
        !part.startsWith(`${REFRESH_TOKEN_COOKIE}=`),
    );
  kept.push(`${ACCESS_TOKEN_COOKIE}=${accessToken}`);
  kept.push(`${REFRESH_TOKEN_COOKIE}=${refreshToken}`);
  return kept.join('; ');
}

export async function proxy(request: NextRequest): Promise<NextResponse> {
  const accessToken = request.cookies.get(ACCESS_TOKEN_COOKIE)?.value;
  if (accessToken && !accessTokenExpired(accessToken)) {
    return NextResponse.next();
  }

  const refreshToken = request.cookies.get(REFRESH_TOKEN_COOKIE)?.value;
  if (!refreshToken) {
    return NextResponse.redirect(new URL('/login', request.url));
  }

  const outcome = await refreshOnce(refreshToken);
  if (outcome.kind === 'unreachable') {
    // Identity/Gateway down: do not bounce to /login or clear cookies —
    // the refresh cookie may still be valid. Pages render their honest
    // unreachable state.
    return NextResponse.next();
  }
  if (outcome.kind === 'refused') {
    const response = NextResponse.redirect(new URL('/login', request.url));
    for (const name of [ACCESS_TOKEN_COOKIE, REFRESH_TOKEN_COOKIE]) {
      response.cookies.set(name, '', cookieOptions(0));
    }
    return response;
  }

  const headers = new Headers(request.headers);
  headers.set(
    'cookie',
    withRotatedCookies(request, outcome.accessToken, outcome.refreshToken),
  );
  const response = NextResponse.next({ request: { headers } });
  response.cookies.set(
    ACCESS_TOKEN_COOKIE,
    outcome.accessToken,
    cookieOptions(outcome.expiresInSeconds),
  );
  response.cookies.set(
    REFRESH_TOKEN_COOKIE,
    outcome.refreshToken,
    cookieOptions(REFRESH_TOKEN_MAX_AGE_SECONDS),
  );
  return response;
}

export const config = {
  matcher: '/app/:path*',
};
