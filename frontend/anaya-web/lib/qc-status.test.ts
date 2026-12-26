import { describe, expect, it } from 'vitest';
import { isQcDecided, isQcPassed } from './qc-status';

describe('GRN line QC status (backend PENDING/PASS/FAIL)', () => {
  it('PENDING is not decided — Pass/Fail must show', () => {
    expect(isQcDecided('PENDING')).toBe(false);
  });
  it('PASS and FAIL are decided', () => {
    expect(isQcDecided('PASS')).toBe(true);
    expect(isQcDecided('FAIL')).toBe(true);
    expect(isQcPassed('PASS')).toBe(true);
    expect(isQcPassed('FAIL')).toBe(false);
  });
});
