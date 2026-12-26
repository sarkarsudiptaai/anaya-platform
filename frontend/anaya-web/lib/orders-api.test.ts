import { describe, expect, it, vi } from 'vitest';

vi.mock('next/headers', () => ({
  cookies: vi.fn(async () => ({ get: () => undefined })),
}));
vi.mock('server-only', () => ({}));
import { codOutstanding, type CodCollection } from './orders-api';

const row = (status: string, due: number, collected: number): CodCollection => ({
  id: 'x', deliveryId: 'd', orderId: 'o', amountDue: due,
  amountCollected: collected, status, method: null, reference: null,
  collectedAt: null,
});

describe('codOutstanding', () => {
  it('sums DUE and SHORT balances only', () => {
    expect(codOutstanding([
      row('DUE', 182, 0), row('SHORT', 200, 150),
      row('COLLECTED', 99, 99), row('SETTLED', 66, 66),
    ])).toBe(232);
  });
  it('is zero when nothing is outstanding', () => {
    expect(codOutstanding([])).toBe(0);
  });
});
