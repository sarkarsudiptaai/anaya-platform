import { describe, expect, it } from 'vitest';
import { DELIVERY_STATUSES, deliveryTone, isReplayable, parseMapping } from './integration-shared';
import { formatMoney, formatQty, t } from './i18n';
import { entityRoute, searchModules } from './search-shared';
import { LookupCache } from './lookup-cache';

describe('slice14 integration shared', () => {
  it('replayable only for DLQ/failed', () => {
    expect(isReplayable('DEAD_LETTER')).toBe(true);
    expect(isReplayable('FAILED')).toBe(true);
    expect(isReplayable('DELIVERED')).toBe(false);
    expect(deliveryTone('RETRYING')).toBe('amber');
  });
  it('parses mapping lines', () => {
    expect(parseMapping('Item Code=code\nMRP = mrp\njunk'))
      .toEqual({ 'Item Code': 'code', MRP: 'mrp' });
    expect(parseMapping('')).toBeNull();
  });
});

describe('slice14 i18n + search', () => {
  it('hindi strings + indian formatting', () => {
    expect(t('hi', 'sell')).toContain('POS');
    expect(formatMoney(123456.5)).toContain('1,23,456.50');
    expect(formatQty(1234.5)).toBe('1,234.5');
  });
  it('registry search is permission-gated', () => {
    const cashier = searchModules('integration', ['pos.sell'], true);
    expect(cashier).toHaveLength(0);
    const owner = searchModules('webhook', ['integration.read'], true);
    expect(owner[0]?.href).toBe('/app/integration');
  });
  it('entity routing: phone and barcode', () => {
    // Customers honours ?search= (not ?phone=); stock/check honours ?q=.
    expect(entityRoute('9876543210')?.href).toBe('/app/customers?search=9876543210');
    expect(entityRoute('+91 98765 43210')?.href).toBe('/app/customers?search=9876543210');
    expect(entityRoute('8901234567890')?.href).toBe('/app/stock/check?q=8901234567890');
    expect(entityRoute('hello')).toBeNull();
  });
  it('entity routing: document prefixes go to owning screens, never search', () => {
    expect(entityRoute('INV-1001')?.href).toContain('/app/pos/return');
    expect(entityRoute('RET-9')?.href).toContain('/app/pos/return');
    expect(entityRoute('PO-42')?.href).toContain('/app/stock/receive');
    expect(entityRoute('ORD-7')?.href).toContain('/app/orders');
    for (const q of ['INV-1', 'BILL-1', 'RET-1', 'PO-1', 'ORD-1']) {
      expect(entityRoute(q)?.href).not.toContain('/app/search');
    }
  });
  it('team & roles is in the registry, gated on identity.users.manage', () => {
    expect(
      searchModules('team', ['pos.sell'], true)
        .some((e) => e.href === '/app/admin/team'),
    ).toBe(false);
    const admin = searchModules('team', ['identity.users.manage'], true);
    expect(admin.some((e) => e.href === '/app/admin/team')).toBe(true);
  });
});

describe('slice14 lookup cache', () => {
  it('dedupes inflight and caches within TTL', async () => {
    const cache = new LookupCache<number>(60_000);
    let loads = 0;
    const load = async () => { loads++; return 42; };
    const [a, b] = await Promise.all([cache.get('k', load), cache.get('k', load)]);
    expect(a).toBe(42); expect(b).toBe(42); expect(loads).toBe(1);
    await cache.get('k', load);
    expect(loads).toBe(1);
    cache.invalidate('k');
    await cache.get('k', load);
    expect(loads).toBe(2);
  });
});


describe('delivery status filter set', () => {
  it('includes RETRYING and DEAD_LETTER', () => {
    expect(DELIVERY_STATUSES).toContain('RETRYING');
    expect(DELIVERY_STATUSES).toContain('DEAD_LETTER');
  });
});
