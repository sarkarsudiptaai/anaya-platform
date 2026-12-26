import { describe, expect, it } from 'vitest';
import {
  currentPeriod, entryTotals, filingExportable, filingFileable, inr,
  invoiceRegisterTotals, openPayables, parseJsonRows, partyLabel,
  type Ageing, type DayBookEntry, type Filing, type Payable,
} from './finance-shared';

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

describe('payables picker + party names', () => {
  const payables: Payable[] = [
    { id: 'p1', supplierId: 's1', invoiceId: 'i1', amount: 1000, dueDate: '2026-12-10', status: 'PARTIAL' },
    { id: 'p2', supplierId: 's2', invoiceId: 'i2', amount: 500, dueDate: '2026-12-01', status: 'PAID' },
    { id: 'p3', supplierId: 's3', invoiceId: 'i3', amount: 700, dueDate: '2026-12-05', status: 'OPEN' },
  ];
  const ageingAp: Ageing = { kind: 'AP', asOf: '2026-12-20', buckets: {},
    rows: [{ id: 'p1', kind: 'AP', partyId: 's1', amount: 1000, paid: 400,
      outstanding: 600, dueDate: '2026-12-10', bucket: 'CURRENT', status: 'PARTIAL' }] };
  it('offers only unpaid payables with outstanding, earliest due first', () => {
    const open = openPayables(payables, ageingAp);
    expect(open.map((x) => x.payable.id)).toEqual(['p3', 'p1']);
    expect(open[1].outstanding).toBe(600);
  });
  it('labels unresolved parties honestly', () => {
    expect(partyLabel('s1', { s1: 'Acme (SUP-1)' })).toBe('Acme (SUP-1)');
    expect(partyLabel('12345678-aaaa', {})).toContain('Unresolved party');
    expect(partyLabel(null, {})).toBe('—');
  });
});

describe('GST filing + invoice register helpers', () => {
  const filing = (status: string, generatedAt: string | null): Filing => ({
    id: 'f', returnType: 'GSTR1', period: '2026-12', status,
    filedAt: null, arn: null, generatedAt, registrationGstin: null,
    validationErrors: [],
  });
  it('files only generated, unfiled returns; exports only generated', () => {
    expect(filingFileable(filing('DRAFT', '2026-12-20T00:00:00Z'))).toBe(true);
    expect(filingFileable(filing('DRAFT', null))).toBe(false);
    expect(filingFileable(filing('FILED', '2026-12-20T00:00:00Z'))).toBe(false);
    expect(filingExportable(filing('FILED', '2026-12-20T00:00:00Z'))).toBe(true);
    expect(filingExportable(filing('DRAFT', null))).toBe(false);
  });
  it('totals the invoice register', () => {
    const totals = invoiceRegisterTotals([
      { id: '1', documentType: 'SALE', documentId: 'd1', documentNumber: 'INV-1',
        taxableValue: 1000, cgst: 90, sgst: 90, igst: 0, cess: 0,
        placeOfSupply: '19', counterpartyGstin: null, scheme: 'REGULAR', period: '2026-12' },
      { id: '2', documentType: 'SALE', documentId: 'd2', documentNumber: 'INV-2',
        taxableValue: 500, cgst: 0, sgst: 0, igst: 90, cess: 10,
        placeOfSupply: '27', counterpartyGstin: null, scheme: 'REGULAR', period: '2026-12' },
    ]);
    expect(totals).toEqual({ taxableValue: 1500, tax: 280 });
  });
});
