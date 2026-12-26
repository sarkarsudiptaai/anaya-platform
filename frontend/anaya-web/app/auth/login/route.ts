// Start sign-in — GET /auth/login. Mints the OAuth `state` CSRF token,
// stores it in a short-lived httpOnly cookie, and sends the browser to
// Keycloak. /auth/callback refuses the code unless the returned state
// matches this cookie, so a code injected by another site cannot sign
// this browser in. (A Server Component page cannot set cookies, which
// is why sign-in starts in this route handler, not on /login itself.)
import { NextResponse } from 'next/server';

import { authCookieOptions } from '@/lib/auth';
import { buildKeycloakAuthorizeUrl } from '@/lib/auth-url';
import { OAUTH_STATE_COOKIE } from '@/lib/gateway';

/** Long enough to type a password + OTP at Keycloak, no longer. */
const STATE_MAX_AGE_SECONDS = 10 * 60;

export function GET(): NextResponse {
  const state = `${crypto.randomUUID()}.${crypto.randomUUID()}`;
  const response = NextResponse.redirect(buildKeycloakAuthorizeUrl(state));
  response.cookies.set(
    OAUTH_STATE_COOKIE,
    state,
    authCookieOptions(STATE_MAX_AGE_SECONDS),
  );
  return response;
}
