import { describe, expect, it } from 'vitest';

import {
  classifyStatus,
  decodeSession,
  demoAllowed,
  hasPermission,
  landingPath,
  roleLabel,
} from './session';

function token(payload: Record<string, unknown>): string {
  const b64 = (o: unknown) =>
    Buffer.from(JSON.stringify(o)).toString('base64url');
  return `${b64({ alg: 'HS256' })}.${b64(payload)}.signature`;
}

const cashier = decodeSession(
  token({
    sub: 'user-1',
    name: 'Meera Joshi',
    email: 'meera@anaya.local',
    tenant_id: 'tenant-1',
    role: ['CASHIER'],
    perm: ['pos.read', 'pos.sell', 'pos.day.open'],
    store_id: ['store-1'],
    exp: 9999999999,
  }),
);

describe('decodeSession', () => {
  it('reads identity, roles, permissions and stores from claims', () => {
    expect(cashier?.userId).toBe('user-1');
    expect(cashier?.name).toBe('Meera Joshi');
    expect(cashier?.storeIds).toEqual(['store-1']);
    expect(roleLabel(cashier)).toBe('Cashier');
  });

  it('rejects garbage and subject-less tokens', () => {
    expect(decodeSession('not-a-token')).toBeNull();
    expect(decodeSession(token({ email: 'x@y.z' }))).toBeNull();
    expect(decodeSession(undefined)).toBeNull();
  });
});

describe('hasPermission', () => {
  it('cashier can sell and open but not void or close', () => {
    expect(hasPermission(cashier, 'pos.sell')).toBe(true);
    expect(hasPermission(cashier, 'pos.void')).toBe(false);
    expect(hasPermission(cashier, 'pos.day.close')).toBe(false);
  });

  it('legacy pos.write implies only non-sensitive actions', () => {
    const legacy = decodeSession(
      token({ sub: 'u', perm: ['pos.read', 'pos.write'] }),
    );
    expect(hasPermission(legacy, 'pos.sell')).toBe(true);
    expect(hasPermission(legacy, 'pos.void')).toBe(false);
    expect(hasPermission(legacy, 'pos.sync.resolve')).toBe(false);
  });
});

describe('landingPath', () => {
  it('cashier lands on the till, owner on the dashboard', () => {
    expect(landingPath(cashier)).toBe('/app/pos/sell');
    const owner = decodeSession(token({ sub: 'u', role: ['OWNER'] }));
    expect(landingPath(owner)).toBe('/app/dashboard/owner');
    expect(landingPath(null)).toBe('/login');
  });
});

describe('live/demo discrimination', () => {
  it('demo only when unreachable, never on 401/403/404/500', () => {
    expect(classifyStatus(200)).toBe('live');
    expect(classifyStatus(401)).toBe('unauthenticated');
    expect(classifyStatus(403)).toBe('forbidden');
    expect(classifyStatus(404)).toBe('not-found');
    expect(demoAllowed(0)).toBe(true);
    expect(demoAllowed(503)).toBe(true);
    expect(demoAllowed(401)).toBe(false);
    expect(demoAllowed(403)).toBe(false);
    expect(demoAllowed(500)).toBe(false);
  });
});
