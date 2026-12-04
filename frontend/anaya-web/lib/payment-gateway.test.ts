// Unit tests for the manual payment-gateway seam (lib/payment-gateway.ts).
// No network, no terminal — the manual adapter always confirms.
import { describe, expect, it, vi } from 'vitest';

vi.mock('server-only', () => ({}));

import {
  ManualConfirmGateway,
  getPaymentGateway,
  type GatewayCaptureRequest,
} from './payment-gateway';

function upiRequest(): GatewayCaptureRequest {
  return {
    paymentId: 'pay-1',
    saleId: 'sale-1',
    method: 'UPI',
    amount: 330,
    reference: 'upi-ref-1',
  };
}

describe('ManualConfirmGateway', () => {
  it('confirms a UPI capture', async () => {
    const gateway = new ManualConfirmGateway();
    expect(gateway.name).toBe('manual');
    const result = await gateway.confirmCapture(upiRequest());
    expect(result.confirmed).toBe(true);
    expect(result.message).toBe('Confirmed at the terminal by the cashier.');
  });

  it('confirms a CARD capture', async () => {
    const gateway = new ManualConfirmGateway();
    const result = await gateway.confirmCapture({
      paymentId: 'pay-2',
      saleId: 'sale-2',
      method: 'CARD',
      amount: 115,
      reference: null,
    });
    expect(result.confirmed).toBe(true);
  });
});

describe('getPaymentGateway', () => {
  it("returns the manual gateway (name 'manual')", () => {
    const gateway = getPaymentGateway();
    expect(gateway.name).toBe('manual');
    expect(gateway).toBeInstanceOf(ManualConfirmGateway);
  });
});
