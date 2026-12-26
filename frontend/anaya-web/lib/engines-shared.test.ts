import { describe, expect, it } from 'vitest';
import { futurePeriods, parseComponents } from './engines-shared';

describe('engines-shared (Slice 13)', () => {
  it('futurePeriods rolls over the year', () => {
    expect(futurePeriods('2026-11', 3)).toEqual(['2026-12', '2027-01', '2027-02']);
    expect(futurePeriods('bad', 2)).toEqual([]);
  });

  it('parseComponents parses name=value and reports bad lines', () => {
    expect(parseComponents('netSales=110\npriorNetSales=100').components)
      .toEqual({ netSales: 110, priorNetSales: 100 });
    expect(parseComponents('netSales').error).toBeTruthy();
    expect(parseComponents('netSales=abc').error).toBeTruthy();
  });
});

import {
  caseActions, isGuid, parseBomLines, suggestionActions, validateProposal,
  workOrderActions,
} from './engines-shared';

describe('lifecycle action gating', () => {
  it('suggestion / case / work-order verbs by status', () => {
    expect(suggestionActions('PENDING')).toEqual(['approve', 'reject']);
    expect(suggestionActions('APPROVED')).toEqual(['mark-ordered']);
    expect(suggestionActions('ORDERED')).toEqual([]);
    expect(caseActions('OPEN')).toContain('start-investigation');
    expect(caseActions('RESOLVED')).toEqual(['close']);
    expect(caseActions('CLOSED')).toEqual([]);
    expect(workOrderActions('DRAFT')).toEqual(['release', 'cancel']);
    expect(workOrderActions('QC_PENDING')).toEqual(['complete']);
    expect(workOrderActions('COMPLETED')).toEqual(['close']);
    expect(workOrderActions('CANCELLED')).toEqual([]);
  });
  it('proposal needs real differing before/after + explain', () => {
    expect(validateProposal('', '{"a":1}', 'why').error).toBeTruthy();
    expect(validateProposal('{"a":1}', '{"a":1}', 'why').error).toContain('identical');
    expect(validateProposal('nope', '{"a":1}', 'why').error).toContain('JSON');
    expect(validateProposal('{"a":1}', '{"a":2}', '').error).toContain('Explain');
    expect(validateProposal('{"a":1}', '{"a":2}', 'why').error).toBeUndefined();
  });
  it('bom lines parse + validate', () => {
    const id = '11111111-1111-1111-1111-111111111111';
    expect(isGuid(id)).toBe(true);
    expect(parseBomLines(`${id}, 2, 5`).lines)
      .toEqual([{ rawSkuId: id, uomId: null, qtyPerUnit: 2, scrapPct: 5 }]);
    expect(parseBomLines('not-a-guid, 2').error).toBeTruthy();
    expect(parseBomLines(`${id}, 0`).error).toBeTruthy();
    expect(parseBomLines('').lines).toEqual([]);
  });
});
