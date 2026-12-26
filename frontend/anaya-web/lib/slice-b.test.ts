// Slice B pure-helper tests: i18n parity, list pagination/search,
// recents permission filter.
import { describe, expect, it } from 'vitest';
import { STRING_KEYS, hasTranslation, t, translateLabel } from './i18n';
import { clampPage, filterBySearch, pageCount, pageHref, paginate, parsePage } from './list-utils';
import { MODULE_REGISTRY, visibleRecents } from './search-shared';

describe('slice-b i18n', () => {
  it('every key has English and Hindi', () => {
    expect(STRING_KEYS.length).toBeGreaterThan(90);
    for (const key of STRING_KEYS) {
      expect(hasTranslation('en', key), `en ${key}`).toBe(true);
      expect(hasTranslation('hi', key), `hi ${key}`).toBe(true);
      expect(t('hi', key).length).toBeGreaterThan(0);
    }
  });
  it('translates registry labels and groups, passes unknown through', () => {
    expect(translateLabel('hi', 'Catalog')).toBe(t('hi', 'catalog'));
    expect(translateLabel('hi', 'Catalog')).not.toBe('Catalog');
    expect(translateLabel('en', 'Catalog')).toBe('Catalog');
    expect(translateLabel('hi', 'No Such Screen')).toBe('No Such Screen');
    for (const entry of MODULE_REGISTRY) {
      expect(translateLabel('hi', entry.label), entry.label).not.toBe(entry.label);
      expect(translateLabel('hi', entry.group), entry.group).not.toBe(entry.group);
    }
  });
});

describe('slice-b list utils', () => {
  it('parsePage / pageCount / clampPage', () => {
    expect(parsePage(undefined)).toBe(1);
    expect(parsePage('3')).toBe(3);
    expect(parsePage('0')).toBe(1);
    expect(parsePage('-2')).toBe(1);
    expect(parsePage('x')).toBe(1);
    expect(parsePage(['2', '5'])).toBe(2);
    expect(pageCount(0, 20)).toBe(1);
    expect(pageCount(101, 20)).toBe(6);
    expect(clampPage(99, 101, 20)).toBe(6);
    expect(clampPage(0, 101, 20)).toBe(1);
  });
  it('filterBySearch + paginate beyond 100', () => {
    const rows = Array.from({ length: 250 }, (_, i) => ({
      code: `SKU-${i}`, name: i % 10 === 0 ? 'Rice' : 'Dal',
    }));
    expect(filterBySearch(rows, 'rice', (r) => [r.code, r.name])).toHaveLength(25);
    expect(filterBySearch(rows, '', (r) => [r.code])).toHaveLength(250);
    expect(filterBySearch(rows, 'sku-249', (r) => [r.code])).toHaveLength(1);
    const page = paginate(rows, 13, 20);
    expect(page).toMatchObject({ page: 13, total: 250, pages: 13 });
    expect(page.items).toHaveLength(10);
    expect(paginate(rows, 99, 20).page).toBe(13);
  });
  it('pageHref preserves params, omits page 1', () => {
    expect(pageHref('/app/customers', { search: '98' }, 1)).toBe('/app/customers?search=98');
    expect(pageHref('/app/customers', { search: '98' }, 3)).toBe('/app/customers?search=98&page=3');
    expect(pageHref('/app/audit', { q: undefined }, 2, 'posPage')).toBe('/app/audit?posPage=2');
    expect(pageHref('/app/orders', {}, 1)).toBe('/app/orders');
  });
});

describe('slice-b recents permission filter', () => {
  const recents = ['/app/admin/team', '/app/pos/sell', '/app/catalog', '/nope'];
  it('signed-in user only sees permitted recents', () => {
    const cashier = visibleRecents(recents, ['pos.sell'], true);
    expect(cashier.map((e) => e.href)).toEqual(['/app/pos/sell']);
    const owner = visibleRecents(recents,
      ['identity.users.manage', 'pos.sell', 'catalog.read'], true);
    expect(owner.map((e) => e.href)).toEqual(
      ['/app/admin/team', '/app/pos/sell', '/app/catalog']);
  });
  it('pos.write implies pos.sell recent; demo sees full map', () => {
    expect(visibleRecents(recents, ['pos.write'], true).map((e) => e.href))
      .toEqual(['/app/pos/sell']);
    expect(visibleRecents(recents, [], false)).toHaveLength(3);
  });
});
