// Keycloak callback — GET /auth/callback?code=...&state=...
// Verifies the OAuth state against the httpOnly cookie minted by
// /auth/login, exchanges the code with Identity (POST
// /identity/api/auth/login via the Gateway), sets the platform token
// pair as httpOnly cookies, and sends the user to their role's landing
// screen. Any failure renders a plain error page naming the step —
// never a stack trace, never a token.
import { timingSafeEqual } from 'node:crypto';

import { NextResponse } from 'next/server';
import type { NextRequest } from 'next/server';

import {
  REFRESH_TOKEN_MAX_AGE_SECONDS,
  authCookieOptions,
  exchangeCodeForTokens,
  landingPathForTokens,
} from '@/lib/auth';
import {
  ACCESS_TOKEN_COOKIE,
  OAUTH_STATE_COOKIE,
  REFRESH_TOKEN_COOKIE,
} from '@/lib/gateway';

function clearState(response: NextResponse): NextResponse {
  response.cookies.set(OAUTH_STATE_COOKIE, '', {
    ...authCookieOptions(0),
    maxAge: 0,
  });
  return response;
}

function errorPage(title: string, detail: string, status: number): NextResponse {
  const html = `<!doctype html><html lang="en"><head><meta charset="utf-8"><title>${title} — Anaya Living</title></head><body style="margin:0;background:#0b1220;color:#e2e8f0;font-family:Arial,Helvetica,sans-serif"><main style="max-width:32rem;margin:0 auto;padding:4rem 1.5rem"><h1 style="font-size:1.5rem;color:#fff">${title}</h1><p style="color:#94a3b8;line-height:1.6">${detail}</p><p><a href="/login" style="color:#60a5fa">Back to log in</a></p></main></body></html>`;
  return clearState(
    new NextResponse(html, {
      status,
      headers: { 'Content-Type': 'text/html; charset=utf-8' },
    }),
  );
}

function stateMatches(expected: string | undefined, actual: string | null): boolean {
  if (!expected || !actual) return false;
  const a = Buffer.from(expected);
  const b = Buffer.from(actual);
  return a.length === b.length && timingSafeEqual(a, b);
}

export async function GET(request: NextRequest): Promise<NextResponse> {
  const params = request.nextUrl.searchParams;

  if (params.get('error')) {
    return errorPage(
      'Sign-in was not completed',
      'Keycloak did not complete the sign-in. Try logging in again — if it keeps failing, check that your Keycloak user exists and its email matches your Anaya admin email.',
      400,
    );
  }

  // OAuth state check: the code is only honoured for the browser that
  // started sign-in at /auth/login. A missing/mismatched state means
  // the flow was not started here (or took over 10 minutes) — restart
  // from /login rather than exchanging a code we cannot tie to us.
  if (
    !stateMatches(
      request.cookies.get(OAUTH_STATE_COOKIE)?.value,
      params.get('state'),
    )
  ) {
    return errorPage(
      'Sign-in failed — session check',
      'This sign-in did not start in this browser, or it took too long. Start again from the log in page so a fresh sign-in can be checked.',
      400,
    );
  }

  const code = params.get('code');
  if (!code) {
    return errorPage(
      'Sign-in failed — no code from Keycloak',
      'Keycloak sent you back without a sign-in code. Try logging in again.',
      400,
    );
  }

  const result = await exchangeCodeForTokens(code);
  if (!result.ok) {
    if (result.reason === 'unreachable') {
      return errorPage(
        'Sign-in failed — Identity could not be reached',
        'The token exchange step could not reach the Anaya services. Make sure the Gateway and Identity are running, then try logging in again.',
        502,
      );
    }
    if (result.reason === 'rejected') {
      return errorPage(
        'Sign-in failed — code not accepted',
        'Identity did not accept the sign-in code. Codes are single-use and live about a minute — sign in again for a fresh one. If it keeps failing, check that your Keycloak user’s email matches your Anaya admin email.',
        401,
      );
    }
    return errorPage(
      'Sign-in failed — token exchange',
      'The token exchange step failed. Try logging in again.',
      502,
    );
  }

  const tokens = result.tokens;
  const response = NextResponse.redirect(
    new URL(landingPathForTokens(tokens), request.url),
  );
  response.cookies.set(
    ACCESS_TOKEN_COOKIE,
    tokens.accessToken,
    authCookieOptions(tokens.expiresInSeconds),
  );
  response.cookies.set(
    REFRESH_TOKEN_COOKIE,
    tokens.refreshToken,
    authCookieOptions(REFRESH_TOKEN_MAX_AGE_SECONDS),
  );
  return clearState(response);
}
