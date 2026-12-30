import { describe, expect, it } from 'vitest';
import {
  EMPTY_DPDP_PROFILE, isOverdue, parseJsonArray, readinessChecklist,
  readinessScore, rightsDueAt, type RightsRequest,
} from './dpdp-shared';

describe('dpdp-shared', () => {
  it('due date is receipt + 30 days', () => {
    expect(rightsDueAt('2026-12-30T10:00:00Z')).toBe('2027-01-29');
    expect(rightsDueAt('nonsense')).toBe('');
  });
  it('overdue only for open requests past due', () => {
    const base: RightsRequest = {
      id: '1', type: 'ERASURE', principalRef: '98xxxxxx10', channel: 'email',
      receivedAt: '2026-11-01', dueAt: '2026-12-01', status: 'IN_PROGRESS', outcome: '',
    };
    expect(isOverdue(base, '2026-12-30')).toBe(true);
    expect(isOverdue({ ...base, status: 'COMPLETED' }, '2026-12-30')).toBe(false);
  });
  it('empty profile scores zero, complete profile scores 100', () => {
    expect(readinessScore(readinessChecklist(EMPTY_DPDP_PROFILE, []))).toBe(0);
    const full = {
      ...EMPTY_DPDP_PROFILE, fiduciaryName: 'Anaya Living Pvt Ltd',
      grievanceContact: 'privacy@example.in', noticeVersion: 'v1',
      noticeText: 'x'.repeat(90), purposes: 'Billing\nLoyalty',
      childrenPolicy: 'We do not knowingly collect under-18 data.',
      retentionCustomerMonths: 36, retentionAuditMonths: 96,
    };
    const procs = [{ id: 'p', name: 'SMS Co', purpose: 'OTP', dataCategories: 'phone', contractRef: 'DPA-1', subProcessors: '', status: 'ACTIVE' }];
    expect(readinessScore(readinessChecklist(full, procs))).toBe(100);
  });
  it('parseJsonArray tolerates junk', () => {
    expect(parseJsonArray('not json')).toEqual([]);
    expect(parseJsonArray('[1,2]')).toEqual([1, 2]);
  });
});
