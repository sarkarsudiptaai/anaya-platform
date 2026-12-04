// Server-only payment-gateway seam for the POS till.
//
// The cashier confirms the payment at the card/UPI terminal in the till UI;
// this gateway call is the verification step, made BEFORE the till calls the
// capture endpoint (PUT /pos/api/sale-payments/<payment-id>/status
// {"status":"CAPTURED"}, POS 5008). The manual adapter below always confirms
// — it records that a human confirmed at the terminal, it does not talk to
// any provider.
//
// When a real provider is frozen, its adapter implements IPaymentGateway and
// getPaymentGateway() returns it; the till code does not change.
import 'server-only';

export type GatewayCaptureRequest = {
  paymentId: string;
  saleId: string;
  method: 'UPI' | 'CARD';
  amount: number;
  reference: string | null;
};

export type GatewayCaptureResult = {
  confirmed: boolean;
  gatewayReference?: string;
  message?: string;
};

export interface IPaymentGateway {
  readonly name: string;
  confirmCapture(
    request: GatewayCaptureRequest,
  ): Promise<GatewayCaptureResult>;
}

/** Manual confirmation: the cashier confirmed the payment at the terminal. */
export class ManualConfirmGateway implements IPaymentGateway {
  readonly name = 'manual';

  async confirmCapture(
    request: GatewayCaptureRequest,
  ): Promise<GatewayCaptureResult> {
    void request;
    return {
      confirmed: true,
      message: 'Confirmed at the terminal by the cashier.',
    };
  }
}

export function getPaymentGateway(): IPaymentGateway {
  return new ManualConfirmGateway();
}
