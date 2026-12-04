// App-wide configuration. No secrets live here — the Keycloak client secret
// stays server-side in the Identity service; the browser never sees it.
export const config = {
  // The Anaya Gateway (YARP, port 5000) — the single entry point for all
  // 17 services. Server-side only; the browser never calls it directly.
  gatewayUrl: process.env.GATEWAY_URL ?? 'http://localhost:5000',
  // Keycloak (realm `anaya`, client `anaya-web`) — see KEYCLOAK_SETUP.md.
  keycloakAuthority:
    process.env.NEXT_PUBLIC_KEYCLOAK_AUTHORITY ??
    'http://localhost:8080/realms/anaya',
  keycloakClientId:
    process.env.NEXT_PUBLIC_KEYCLOAK_CLIENT_ID ?? 'anaya-web',
  // Public URL of this app — must match a Keycloak Valid Redirect URI.
  appUrl: process.env.NEXT_PUBLIC_APP_URL ?? 'http://localhost:3000',
};

export const CALLBACK_PATH = '/auth/callback';
export const callbackUrl = `${config.appUrl}${CALLBACK_PATH}`;
