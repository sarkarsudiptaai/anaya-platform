import { describe, expect, it, vi } from 'vitest';

vi.mock('server-only', () => ({}));
vi.mock('./gateway', () => ({
  gatewayFetch: vi.fn(),
}));

import { denominationTotal } from './pos-lifecycle-api';

describe('denominationTotal (blind count, S-E5.6)', () => {
  it('sums denomination counts', () => {
    expect(denominationTotal({ '500': 2, '100': 3, '50': 1 })).toBe(1350);
    expect(denominationTotal({})).toBe(0);
  });
});
