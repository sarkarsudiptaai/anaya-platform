import { describe, expect, it } from 'vitest';
import { deliveryTone, isReplayable, parseMapping } from './integration-shared';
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
    expect(entityRoute('9876543210')?.href).toContain('/app/customers');
    expect(entityRoute('8901234567890')?.href).toContain('/app/stock/check');
    expect(entityRoute('hello')).toBeNull();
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
