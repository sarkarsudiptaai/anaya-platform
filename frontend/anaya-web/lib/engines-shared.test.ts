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
