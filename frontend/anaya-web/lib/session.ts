// Claims-driven session foundation (Slice 3, S-E11.1).
//
// The platform JWT is minted by Identity and validated by every service.
// The shell only DECODES it (never verifies — services do that) to know
// who is signed in: sub, name, email, tenant_id, role[], perm[],
// store_id[] (UserStore assignments). No hardcoded Owner/demo identity
// when a real token exists.
export type SessionUser = {
  userId: string;
  name: string;
  email: string;
  tenantId: string;
  roles: string[];
  permissions: string[];
  storeIds: string[];
  expiresAt: number | null;
};

function asStringArray(value: unknown): string[] {
  if (Array.isArray(value)) return value.filter((v) => typeof v === 'string');
  if (typeof value === 'string' && value) return [value];
  return [];
}

export function decodeSession(token: string | undefined | null): SessionUser | null {
  if (!token) return null;
  const parts = token.split('.');
  if (parts.length !== 3) return null;
  try {
    const payload = JSON.parse(
      Buffer.from(parts[1].replace(/-/g, '+').replace(/_/g, '/'), 'base64').toString('utf8'),
    ) as Record<string, unknown>;
    const userId = typeof payload.sub === 'string' ? payload.sub : '';
    if (!userId) return null;
    const email = typeof payload.email === 'string' ? payload.email : '';
    const name =
      typeof payload.name === 'string' && payload.name.trim()
        ? payload.name
        : email || 'Signed in';
    return {
      userId,
      name,
      email,
      tenantId: typeof payload.tenant_id === 'string' ? payload.tenant_id : '',
      roles: asStringArray(payload.role),
      permissions: asStringArray(payload.perm),
      storeIds: asStringArray(payload.store_id),
      expiresAt: typeof payload.exp === 'number' ? payload.exp : null,
    };
  } catch {
    return null;
  }
}

export function isExpired(session: SessionUser, nowSeconds = Date.now() / 1000): boolean {
  return session.expiresAt !== null && session.expiresAt <= nowSeconds;
}

/** Permission check mirroring the backend: legacy pos.write implies only
 * the non-sensitive till actions, never void/close/resolve (S-E2.2). */
export function hasPermission(session: SessionUser | null, permission: string): boolean {
  if (!session) return false;
  if (session.permissions.includes(permission)) return true;
  if (
    session.permissions.includes('pos.write') &&
    ['pos.sell', 'pos.day.open', 'pos.sync.write'].includes(permission)
  ) return true;
  // Legacy customer.write implies only the till set, never merge/privacy/
  // credit-limit/campaign (mirrors backend PermissionCatalog).
  return (
    session.permissions.includes('customer.write') &&
    ['customer.quick-create', 'customer.consent.write',
     'customer.loyalty.redeem', 'customer.coupon.redeem',
     'customer.credit.transact'].includes(permission)
  );
}

export function roleLabel(session: SessionUser | null): string {
  const role = session?.roles[0];
  switch (role) {
    case 'OWNER':
      return 'Owner';
    case 'STORE_MANAGER':
      return 'Store Manager';
    case 'CASHIER':
      return 'Cashier';
    case 'STOCK_KEEPER':
      return 'Stock Keeper';
    default:
      return role ? role.replace(/_/g, ' ') : 'Signed in';
  }
}

/** Role landing (S-E11.1): cashier lands on the till, stock keeper on
 * stock, owner/manager on their dashboards. */
export function landingPath(session: SessionUser | null): string {
  if (!session) return '/login';
  if (session.roles.includes('OWNER')) return '/app/dashboard/owner';
  if (session.roles.includes('STORE_MANAGER')) return '/app/dashboard/manager';
  if (session.roles.includes('CASHIER') || hasPermission(session, 'pos.sell')) {
    return '/app/pos/sell';
  }
  if (session.roles.includes('STOCK_KEEPER')) return '/app/stock/check';
  return '/app/dashboard/owner';
}

// Live/demo discrimination (S-E11.1 / S-E5.13 semantics, foundation):
// demo figures may stand in ONLY when the backend is unreachable.
// 401 = sign in again, 403 = no permission, 404 = empty/not found,
// other 5xx = honest error — never demo dressed as truth.
export type GatewayKind =
  | 'live'
  | 'unreachable'
  | 'unauthenticated'
  | 'forbidden'
  | 'not-found'
  | 'error';

export function classifyStatus(status: number): GatewayKind {
  if (status >= 200 && status < 300) return 'live';
  if (status === 0 || status === 502 || status === 503 || status === 504) {
    return 'unreachable';
  }
  if (status === 401) return 'unauthenticated';
  if (status === 403) return 'forbidden';
  if (status === 404) return 'not-found';
  return 'error';
}

export function demoAllowed(status: number): boolean {
  return classifyStatus(status) === 'unreachable';
}
