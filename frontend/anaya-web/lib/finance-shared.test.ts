import { describe, expect, it } from 'vitest';
import { currentPeriod, entryTotals, inr, parseJsonRows, type DayBookEntry } from './finance-shared';

describe('finance-shared (Slice 12)', () => {
  it('formats rupees Indian style', () => {
    expect(inr(123456.5)).toContain('1,23,456.50');
    expect(inr(null)).toBe('—');
  });
  it('computes current period yyyy-MM', () => {
    expect(currentPeriod(new Date(2026, 11, 20))).toBe('2026-12');
  });
  it('checks day-book balance', () => {
    const e: DayBookEntry = { id: '1', entryNumber: 'JE-1', entryDate: '2026-12-20',
      sourceType: 'POS_SALE', sourceId: '2', status: 'POSTED', narration: null,
      lines: [{ accountCode: 'CASH', accountName: 'Cash', debit: 1180, credit: 0 },
              { accountCode: 'SALES', accountName: 'Sales', debit: 0, credit: 1000 },
              { accountCode: 'GST_OUTPUT', accountName: 'GST', debit: 0, credit: 180 }] };
    expect(entryTotals(e).balanced).toBe(true);
  });
  it('parses import rows, rejects non-array', () => {
    expect(parseJsonRows('[{"accountCode":"CASH","debit":500}]').rows)
      .toEqual([{ accountCode: 'CASH', debit: '500' }]);
    expect(parseJsonRows('{}').error).toBeTruthy();
    expect(parseJsonRows('nope').error).toBeTruthy();
  });
});
