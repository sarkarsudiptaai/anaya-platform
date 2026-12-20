// Slice 12 simple traditional finance + GST shared types/helpers.
// Babi: "keep it simple finance module, traditional we are not building
// accounting here" + accounting import/export integration point.
export type BooksSummary = {
  from: string; to: string; sales: number; purchases: number; expenses: number;
  cogs: number; cashBalance: number; bankBalance: number; gstOutput: number;
  gstInput: number; payablesOutstanding: number; receivablesOutstanding: number;
  giftCardLiability: number; loyaltyLiability: number; openPostingFailures: number;
  unmatchedStatementLines: number; settlementQueueOpen: number;
};
export type DayBookEntry = {
  id: string; entryNumber: string; entryDate: string; sourceType: string;
  sourceId: string; status: string; narration: string | null;
  lines: { accountCode: string; accountName: string; debit: number; credit: number }[];
};
export type Period = { id: string; period: string; status: string; closedAt: string | null };
export type Expense = { id: string; category: string; amount: number; method: string; expenseDate: string; note: string | null; reference: string | null };
export type GiftCard = { id: string; code: string; issuedAmount: number; balance: number; status: string; expiresOn: string | null };
export type Ageing = { kind: string; asOf: string; buckets: Record<string, number>;
  rows: { id: string; kind: string; partyId: string | null; amount: number; paid: number; outstanding: number; dueDate: string; bucket: string; status: string }[] };
export type PaymentProposal = { id: string; payableId: string; grossAmount: number; tdsAmount: number; netAmount: number; method: string; status: string };
export type StatementLine = { id: string; statementDate: string; amount: number; reference: string | null; narration: string | null; status: string; matchNote: string | null };
export type PostingFailure = { id: string; sourceType: string; sourceId: string; reason: string; status: string; retryCount: number; createdAt: string };
export type AccountMapping = { id: string; anayaCode: string; externalCode: string; externalName: string | null };
export type ImportLog = { id: string; importType: string; idempotencyKey: string; rowsReceived: number; rowsAccepted: number; rowsRejected: number; createdAt: string };

export type GstRegistration = { id: string; gstin: string; stateCode: string; legalName: string; scheme: string; status: string; effectiveFrom: string; isPrimary: boolean };
export type GstSummary = { period: string; taxableOutward: number; cgstOut: number; sgstOut: number; igstOut: number; cessOut: number; creditNoteTaxable: number; creditNoteTax: number; outputTax: number; itcClaimed: number; itcReversed: number; netItc: number; netPayable: number; itcCarriedForward: number; ledgerEntries: number; openMismatchCases: number };
export type HsnRow = { hsnCode: string; taxRate: number; qty: number; taxableValue: number; cgst: number; sgst: number; igst: number; cess: number };
export type Filing = { id: string; returnType: string; period: string; status: string; filedAt: string | null; arn: string | null; generatedAt: string | null; registrationGstin: string | null; validationErrors: string[] };
export type ItcClaim = { id: string; supplierInvoiceId: string; itcAmount: number; status: string; supplierGstin: string | null; invoiceNumber: string | null; invoiceDate: string | null; eligibility: string; reversalReason: string | null; period: string; reversalDueOn: string | null };
export type MismatchCase = { id: string; itcClaimId: string | null; supplierGstin: string; invoiceNumber: string; differenceAmount: number; reason: string; status: string };
export type EDocument = { id: string; documentId: string; status: string; providerStatus: string; retryCount: number; cancelDeadline: string | null; providerError: string | null; reference: string | null };

export const EXPORT_DATASETS = ['day-book','sales-register','purchase-register','receipts','payments','expenses','receivables','payables','gst-summary'] as const;
export const IMPORT_TYPES = ['opening-balances','account-mappings','payment-confirmations','receipt-confirmations'] as const;
export const AGEING_BUCKETS = ['CURRENT','1-30','31-60','61-90','90+'] as const;

export function inr(value: number | null | undefined): string {
  if (value === null || value === undefined || Number.isNaN(value)) return '—';
  return `₹${value.toLocaleString('en-IN', { minimumFractionDigits: 2, maximumFractionDigits: 2 })}`;
}
export function currentPeriod(now = new Date()): string {
  return `${now.getFullYear()}-${String(now.getMonth() + 1).padStart(2, '0')}`;
}
export function entryTotals(entry: DayBookEntry): { debit: number; credit: number; balanced: boolean } {
  const debit = entry.lines.reduce((s, l) => s + l.debit, 0);
  const credit = entry.lines.reduce((s, l) => s + l.credit, 0);
  return { debit, credit, balanced: Math.abs(debit - credit) < 0.005 };
}
export function parseJsonRows(text: string): { rows: Record<string, string>[]; error?: string } {
  try {
    const parsed = JSON.parse(text) as unknown;
    if (!Array.isArray(parsed)) return { rows: [], error: 'Expected a JSON array of row objects.' };
    const rows = parsed.map((r) => {
      const out: Record<string, string> = {};
      if (r && typeof r === 'object') for (const [k, v] of Object.entries(r as Record<string, unknown>)) out[k] = String(v ?? '');
      return out;
    });
    return { rows };
  } catch { return { rows: [], error: 'Invalid JSON.' }; }
}
