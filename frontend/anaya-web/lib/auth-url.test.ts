// Keycloak authorize-URL shape test.
//
// Imports the pure builder from lib/auth-url.ts (no server imports, so it
// runs in vitest). The URL shape is pinned:
// {authority}/protocol/openid-connect/auth with client_id, redirect_uri,
// response_type=code and scope=openid email profile — the email scope is
// what puts the email claim in the ID token, and Identity requires that
// claim (KEYCLOAK_SETUP.md Step 7).
import { describe, expect, it } from 'vitest';

import { buildKeycloakAuthorizeUrl, buildKeycloakLogoutUrl } from './auth-url';

describe('Keycloak authorize URL', () => {
  it('points at the anaya realm authorize endpoint', () => {
    const parsed = new URL(buildKeycloakAuthorizeUrl());
    expect(parsed.origin).toBe('http://localhost:8080');
    expect(parsed.pathname).toBe(
      '/realms/anaya/protocol/openid-connect/auth',
    );
  });

  it('carries the anaya-web client, callback, code flow and openid scope', () => {
    const parsed = new URL(buildKeycloakAuthorizeUrl());
    expect(parsed.searchParams.get('client_id')).toBe('anaya-web');
    expect(parsed.searchParams.get('redirect_uri')).toBe(
      'http://localhost:3000/auth/callback',
    );
    expect(parsed.searchParams.get('response_type')).toBe('code');
    expect(parsed.searchParams.get('scope')).toBe('openid email profile');
  });
});

describe('Keycloak logout URL', () => {
  it('ends SSO and returns to /login under the registered /* pattern', () => {
    const parsed = new URL(buildKeycloakLogoutUrl());
    expect(parsed.pathname).toBe('/realms/anaya/protocol/openid-connect/logout');
    expect(parsed.searchParams.get('client_id')).toBe('anaya-web');
    expect(parsed.searchParams.get('post_logout_redirect_uri')).toBe(
      'http://localhost:3000/login',
    );
  });
  it('authorize forces the sign-in form (no silent SSO auto-login)', () => {
    expect(new URL(buildKeycloakAuthorizeUrl()).searchParams.get('prompt')).toBe('login');
  });
  it('authorize carries the OAuth state when /auth/login mints one', () => {
    const url = new URL(buildKeycloakAuthorizeUrl('state-123'));
    expect(url.searchParams.get('state')).toBe('state-123');
    expect(new URL(buildKeycloakAuthorizeUrl()).searchParams.get('state')).toBeNull();
  });
});
