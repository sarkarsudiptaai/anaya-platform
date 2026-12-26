// Slice C operations registry + pure helpers.
import { describe, expect, it } from 'vitest';
import {
  OPS_SECTIONS, binTree, buildBody, canUse, cellText, columnsOf, fillPath,
  findSection, giftCardTenderError, missingRequired, percentCouponDiscount,
  rowsOf,
} from './operations-shared';

describe('slice-c registry', () => {
  it('every area has sections with permission + gateway path', () => {
    for (const [area, sections] of Object.entries(OPS_SECTIONS)) {
      expect(sections.length, area).toBeGreaterThan(0);
      for (const s of sections) {
        expect(s.permission, `${area}/${s.id}`).toMatch(/\./);
        expect(s.listPath.startsWith('/'), `${area}/${s.id}`).toBe(true);
        for (const a of s.actions ?? []) {
          expect(a.permission, `${area}/${s.id}/${a.id}`).toMatch(/\./);
          expect(a.path.startsWith('/')).toBe(true);
        }
      }
    }
  });
  it('covers the Slice C deliverables', () => {
    expect(findSection('procurement', 'supplier-invoices')).not.toBeNull();
    expect(findSection('inventory', 'serials')).not.toBeNull();
    expect(findSection('warehouse', 'bins')).not.toBeNull();
    expect(findSection('pos', 'held-sales')).not.toBeNull();
    expect(findSection('pos', 'gift-cards')).not.toBeNull();
    expect(findSection('pos', 'xz-reports')).not.toBeNull();
    expect(findSection('orders', 'fulfilments')).not.toBeNull();
    expect(findSection('customer', 'campaigns')?.hint).toContain('PERCENT');
    expect(findSection('gst', 'einvoice')?.note).toContain('NOT_CONFIGURED');
    expect(findSection('reporting', 'schedules')).not.toBeNull();
  });
  it('permission gating', () => {
    expect(canUse(['inventory.read'], 'inventory.read')).toBe(true);
    expect(canUse(['inventory.read'], 'inventory.write')).toBe(false);
    expect(canUse(['pos.write'], 'pos.sell')).toBe(true);
  });
});

describe('slice-c helpers', () => {
  it('fillPath requires every placeholder', () => {
    expect(fillPath('/x/{id}/y', { id: 'a b' })).toBe('/x/a%20b/y');
    expect(fillPath('/x/{id}', {})).toBeNull();
  });
  it('buildBody coerces and omits empties', () => {
    const body = buildBody(
      [{ name: 'qty', label: 'Qty', type: 'number' },
       { name: 'note', label: 'Note' },
       { name: 'eligible', label: 'E' },
       { name: 'codCollectionIds', label: 'Ids' }],
      { qty: '2.5', note: ' ', eligible: 'true', codCollectionIds: 'a, b' });
    expect(body).toEqual({ qty: 2.5, eligible: true, codCollectionIds: ['a', 'b'] });
  });
  it('missingRequired names labels', () => {
    expect(missingRequired([{ name: 'a', label: 'Alpha', required: true }], {}))
      .toEqual(['Alpha']);
  });
  it('rowsOf / columnsOf / cellText', () => {
    expect(rowsOf({ items: [{ id: 'x' }] })).toHaveLength(1);
    expect(rowsOf([{ id: 'x' }])).toHaveLength(1);
    expect(rowsOf({ status: 'OPEN' })).toHaveLength(1);
    expect(columnsOf([{ id: '12345678-1234-1234-1234-123456789abc', code: 'A', amount: 5 }])[0])
      .toBe('code');
    expect(cellText('12345678-1234-1234-1234-123456789abc')).toBe('12345678…');
    expect(cellText(null)).toBe('—');
  });
  it('percent coupon with cap and min bill', () => {
    expect(percentCouponDiscount(1000, 10)).toBe(100);
    expect(percentCouponDiscount(1000, 10, 60)).toBe(60);
    expect(percentCouponDiscount(100, 10, null, 500)).toBe(0);
  });
  it('gift card tender guard', () => {
    expect(giftCardTenderError(500, 'ACTIVE', 200)).toBeNull();
    expect(giftCardTenderError(100, 'ACTIVE', 200)).toContain('exceeds');
    expect(giftCardTenderError(500, 'EXPIRED', 10)).toContain('EXPIRED');
    expect(giftCardTenderError(null, null, 0)).toContain('amount');
  });
  it('bin tree depth, cycle-safe', () => {
    const tree = binTree([
      { id: '1', code: 'Z1', kind: 'ZONE', parentLocationId: null },
      { id: '2', code: 'A1', kind: 'AISLE', parentLocationId: '1' },
      { id: '3', code: 'B1', kind: 'BIN', parentLocationId: '2' },
      { id: '4', code: 'LOOP', kind: 'BIN', parentLocationId: '4' },
    ]);
    expect(tree.find((n) => n.code === 'B1')?.depth).toBe(2);
    expect(tree.find((n) => n.code === 'LOOP')?.depth).toBeLessThanOrEqual(12);
  });
});
