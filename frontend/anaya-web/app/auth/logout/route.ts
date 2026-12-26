// Sign out — POST /auth/logout (a form post from the shell, never a
// GET link another site could trigger). Revokes the refresh token at
// Identity first (POST /identity/api/auth/logout), then clears the
// platform token cookies AND ends the Keycloak SSO session (redirect
// to Keycloak logout with a post_logout_redirect_uri under the
// registered http://localhost:3000/* pattern, landing on /login).
// Without the Keycloak leg the next sign-in silently auto-logs-in via
// SSO and no form is ever shown. Revocation is best-effort: local
// sign-out still completes when Identity is unreachable.
import { NextResponse } from 'next/server';

import { authCookieOptions, revokeRefreshToken } from '@/lib/auth';
import { buildKeycloakLogoutUrl } from '@/lib/auth-url';
import {
  ACCESS_TOKEN_COOKIE,
  OAUTH_STATE_COOKIE,
  REFRESH_TOKEN_COOKIE,
} from '@/lib/gateway';

export async function POST(): Promise<NextResponse> {
  await revokeRefreshToken();
  const response = NextResponse.redirect(buildKeycloakLogoutUrl(), 303);
  for (const name of [
    ACCESS_TOKEN_COOKIE,
    REFRESH_TOKEN_COOKIE,
    OAUTH_STATE_COOKIE,
  ]) {
    response.cookies.set(name, '', { ...authCookieOptions(0), maxAge: 0 });
  }
  return response;
}
