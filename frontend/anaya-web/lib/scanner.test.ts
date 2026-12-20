import { describe, expect, it } from 'vitest';

import { DuplicateGuard, WedgeDetector, parseScan } from './scanner';

describe('scanner parsing (S-E6.1)', () => {
  it('parses parenthesised GS1 with lot and expiry', () => {
    const scan = parseScan('(01)08901111111111(10)LOT42(17)270131');
    expect(scan.kind).toBe('GS1');
    expect(scan.lookupCode).toBe('8901111111111');
    expect(scan.batchLot).toBe('LOT42');
    expect(scan.expiryDate).toBe('2027-01-31');
  });

  it('parses raw GS1 with net weight and FNC1 lot', () => {
    const scan = parseScan('01089011111111113103001250\u001d10LOT7');
    expect(scan.kind).toBe('GS1');
    expect(scan.quantity).toBe(1.25);
    expect(scan.batchLot).toBe('LOT7');
  });

  it('parses embedded weight and price', () => {
    const weighed = parseScan('2100101012500');
    expect(weighed.kind).toBe('EMBEDDED_WEIGHT');
    expect(weighed.lookupCode).toBe('101');
    expect(weighed.quantity).toBe(1.25);
    const priced = parseScan('2200101499000');
    expect(priced.kind).toBe('EMBEDDED_PRICE');
    expect(priced.embeddedPrice).toBe(499);
  });

  it('plain barcode passes through', () => {
    const scan = parseScan('8901234567890');
    expect(scan.kind).toBe('PLAIN');
    expect(scan.lookupCode).toBe('8901234567890');
  });
});

describe('wedge detector', () => {
  it('emits on rapid burst + Enter, ignores slow typing', () => {
    const seen: string[] = [];
    const wedge = new WedgeDetector((c) => seen.push(c));
    let t = 1000;
    for (const ch of '8901234567890') wedge.feed(ch, (t += 10));
    expect(wedge.feed('Enter', t + 10)).toBe(true);
    expect(seen).toEqual(['8901234567890']);

    const slow: string[] = [];
    const wedge2 = new WedgeDetector((c) => slow.push(c));
    let t2 = 1000;
    for (const ch of '8901234567890') wedge2.feed(ch, (t2 += 300));
    wedge2.feed('Enter', t2 + 300);
    expect(slow).toEqual([]);
  });
});

describe('duplicate guard', () => {
  it('blocks double-read inside the window only', () => {
    const guard = new DuplicateGuard(1000);
    expect(guard.accept('A', 0)).toBe(true);
    expect(guard.accept('A', 500)).toBe(false);
    expect(guard.accept('B', 600)).toBe(true);
    expect(guard.accept('A', 2000)).toBe(true);
  });
});
