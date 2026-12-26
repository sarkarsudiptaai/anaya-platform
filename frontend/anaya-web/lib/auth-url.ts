// Pure Keycloak URL builders — no server imports, so unit tests can import
// this module directly. The client secret never appears here (Identity
// holds it); these URLs only send the browser to Keycloak.
import { callbackUrl, config } from './config';

/** Keycloak authorize URL — the browser is sent here to sign in.
 * `state` is the OAuth CSRF token minted by /auth/login and checked
 * against the httpOnly state cookie in /auth/callback. */
export function buildKeycloakAuthorizeUrl(state?: string): string {
  return (
    `${config.keycloakAuthority}/protocol/openid-connect/auth` +
    `?client_id=${encodeURIComponent(config.keycloakClientId)}` +
    `&response_type=code&scope=openid%20email%20profile&prompt=login` +
    `&redirect_uri=${encodeURIComponent(callbackUrl)}` +
    (state ? `&state=${encodeURIComponent(state)}` : '')
  );
}

/** Keycloak logout URL — sent here after cookies are cleared. The
 * post-logout URI is {appUrl}/login, covered by the registered
 * Valid post logout redirect URI http://localhost:3000/* (KEYCLOAK_SETUP.md);
 * the bare appUrl (no path) is rejected by Keycloak. */
export function buildKeycloakLogoutUrl(): string {
  return (
    `${config.keycloakAuthority}/protocol/openid-connect/logout` +
    `?client_id=${encodeURIComponent(config.keycloakClientId)}` +
    `&post_logout_redirect_uri=${encodeURIComponent(`${config.appUrl}/login`)}`
  );
}
