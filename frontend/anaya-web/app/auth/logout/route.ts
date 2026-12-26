// Sign out — GET /auth/logout. Clears the platform token cookies AND
// ends the Keycloak SSO session (redirect to Keycloak logout with a
// post_logout_redirect_uri under the registered http://localhost:3000/*
// pattern, landing on /login). Without the Keycloak leg the next
// sign-in silently auto-logs-in via SSO and no form is ever shown.
import { NextResponse } from 'next/server';

import { buildKeycloakLogoutUrl } from '@/lib/auth-url';
import { ACCESS_TOKEN_COOKIE, REFRESH_TOKEN_COOKIE } from '@/lib/gateway';

export async function GET(): Promise<NextResponse> {
  const response = NextResponse.redirect(buildKeycloakLogoutUrl());
  for (const name of [ACCESS_TOKEN_COOKIE, REFRESH_TOKEN_COOKIE]) {
    response.cookies.set(name, '', {
      httpOnly: true,
      sameSite: 'lax',
      path: '/',
      maxAge: 0,
    });
  }
  return response;
}
