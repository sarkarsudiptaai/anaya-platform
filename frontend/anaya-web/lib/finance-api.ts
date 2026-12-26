// Server-only typed clients for Slice 12 Finance books + GST books through
// the Gateway (/finance, /gst prefixes). Honest unreachable/forbidden
// state; never demo figures.
import 'server-only';
import { gatewayFetch, gatewayJson } from './gateway';
import type { ApiResult, Paged } from './api';
import type { MutationResult } from './pos-api';
import type {
  AccountMapping, Ageing, BooksSummary, DayBookEntry, EDocument, Expense,
  Filing, GiftCard, GstRegistration, GstSummary, HsnRow, ImportLog,
  InvoiceRegisterRow, ItcClaim, MismatchCase, Payable, PaymentProposal,
  Period, PostingFailure, Receivable, StatementLine,
} from './finance-shared';

async function get<T>(path: string): Promise<ApiResult<T>> {
  try {
    const result = await gatewayJson<T>(path);
    if (!result.ok || result.data === null)
      return { live: false, status: result.status, kind: result.kind, data: null };
    return { live: true, status: result.status, kind: 'live', data: result.data };
  } catch {
    return { live: false, status: 0, kind: 'unreachable', data: null };
  }
}
async function mutate<T>(path: string, method: string, body?: unknown): Promise<MutationResult<T>> {
  let res: Response;
  try {
    res = await gatewayFetch(path, { method, body: body === undefined ? undefined : JSON.stringify(body) });
  } catch { return { ok: false, status: 0, data: null, error: 'Could not reach the Anaya services.' }; }
  if (!res.ok) {
    let detail: string | undefined;
    try { const b = (await res.json()) as { detail?: unknown; title?: unknown };
      if (typeof b.detail === 'string') detail = b.detail;
      else if (typeof b.title === 'string') detail = b.title; } catch { /* below */ }
    return { ok: false, status: res.status, data: null,
      error: detail ?? (res.status === 403 ? 'You do not have permission for this step.'
        : res.status === 404 ? 'Not found.' : `The services answered ${res.status}.`) };
  }
  if (res.status === 204) return { ok: true, status: 204, data: null };
  const text = await res.text();
  try { return { ok: true, status: res.status, data: JSON.parse(text) as T }; }
  catch { return { ok: true, status: res.status, data: text as unknown as T }; }
}
const post = <T>(p: string, b?: unknown) => mutate<T>(p, 'POST', b);
const put = <T>(p: string, b: unknown) => mutate<T>(p, 'PUT', b);
const F = '/finance/api/books';
const G = '/gst/api/gst-books';

export const getBooksSummary = () => get<BooksSummary>(`${F}/summary`);
export const getDayBook = () => get<DayBookEntry[]>(`${F}/day-book`);
export const getRegister = (kind: string) => get<DayBookEntry[]>(`${F}/registers/${kind}`);
export const listPeriods = () => get<Period[]>(`${F}/periods`);
export const setPeriod = (period: string, action: string) => post<Period>(`${F}/periods/${period}/${action}`);
export const listExpenses = () => get<Expense[]>(`${F}/expenses`);
export const createExpense = (b: unknown) => post<Expense>(`${F}/expenses`, b);
export const listGiftCards = () => get<GiftCard[]>(`${F}/gift-cards`);
export const issueGiftCard = (b: unknown) => post<GiftCard>(`${F}/gift-cards`, b);
export const redeemGiftCard = (code: string, b: unknown) => post<GiftCard>(`${F}/gift-cards/${encodeURIComponent(code)}/redeem`, b);
export const getAgeing = (kind: string) => get<Ageing>(`${F}/ageing?kind=${kind}`);
// Payables/receivables live outside /books (finance.read). Party ids only —
// names are resolved by the page from Procurement/Orders, never invented.
export const listPayables = () =>
  get<Paged<Payable>>('/finance/api/payables?page=1&pageSize=100');
export const listReceivables = () =>
  get<Paged<Receivable>>('/finance/api/receivables?page=1&pageSize=100');
export const listProposals = () => get<PaymentProposal[]>(`${F}/payment-proposals`);
export const createProposal = (b: unknown) => post<PaymentProposal>(`${F}/payment-proposals`, b);
export const decideProposal = (id: string, approve: boolean) => post<PaymentProposal>(`${F}/payment-proposals/${id}/decide`, { approve, note: null });
export const executeProposal = (id: string) => post<PaymentProposal>(`${F}/payment-proposals/${id}/execute`);
export const listStatementLines = () => get<StatementLine[]>(`${F}/statement-lines`);
export const importStatement = (b: unknown) => post<{ received: number; imported: number; duplicates: number }>(`${F}/statement-lines/import`, b);
export const autoMatchStatement = () => post<{ matched: number; stillUnmatched: number }>(`${F}/statement-lines/auto-match`);
export const listPostingFailures = () => get<PostingFailure[]>(`${F}/posting-failures`);
export const resolveFailure = (id: string, ignore: boolean) => post(`${F}/posting-failures/${id}/resolve`, { note: null, ignore });
export const listMappings = () => get<AccountMapping[]>(`${F}/account-mappings`);
export const upsertMapping = (b: unknown) => put<AccountMapping>(`${F}/account-mappings`, b);
export const exportDataset = (dataset: string, format: string) =>
  mutate<string>(`${F}/export/${dataset}?format=${format}`, 'GET');
export const importAccounting = (type: string, b: unknown) =>
  post<{ logId: string; replay: boolean; received: number; accepted: number; rejected: number; rows: { row: number; accepted: boolean; reason: string | null }[] }>(`${F}/import/${type}`, b);
export const listImportLogs = () => get<ImportLog[]>(`${F}/import-logs`);

export const listRegistrations = () => get<GstRegistration[]>(`${G}/registrations`);
export const createRegistration = (b: unknown) => post<GstRegistration>(`${G}/registrations`, b);
export const getGstSummary = (period: string) => get<GstSummary>(`${G}/summary?period=${period}`);
export const getHsnSummary = (period: string) => get<HsnRow[]>(`${G}/hsn-summary?period=${period}`);
export const listFilings = () => get<Filing[]>(`${G}/filings`);
export const generateFiling = (returnType: string, period: string,
  registrationGstin: string | null = null) =>
  post<Filing>(`${G}/filings/generate`, { returnType, period, registrationGstin });
export const exportFiling = (id: string) =>
  mutate<string>(`${G}/filings/${id}/export`, 'GET');
export const getInvoiceRegister = (period: string) =>
  get<InvoiceRegisterRow[]>(`${G}/invoice-register?period=${period}`);
export const fileReturn = (id: string, arn: string | null) => post<Filing>(`${G}/filings/${id}/file`, { arn });
export const import2b = (period: string, rows: unknown[]) => post<{ received: number; imported: number; duplicates: number; rejected: number; errors: string[] }>(`${G}/gstr2b/import`, { period, rows });
export const matchItc = (period: string) => post<{ matched: number; mismatchCases: number; unmatchedClaims: number; unmatched2bLines: number }>(`${G}/itc/match?period=${period}`);
export const listItcClaims = (period: string) => get<ItcClaim[]>(`${G}/itc/claims?period=${period}`);
export const listReversalDue = () => get<ItcClaim[]>(`${G}/itc/reversal-due`);
export const reverseItc = (id: string, reason: string) => post(`${G}/itc/claims/${id}/reverse`, { reason });
export const setEligibility = (id: string, eligibility: string, reason: string | null) =>
  post(`${G}/itc/claims/${id}/eligibility`, { eligibility, reason });
export const listMismatchCases = () => get<MismatchCase[]>(`${G}/itc/mismatch-cases`);
export const resolveCase = (id: string, accept: boolean) => post(`${G}/itc/mismatch-cases/${id}/resolve`, { note: null, accept });
export const listEInvoices = () => get<EDocument[]>(`${G}/e-invoices`);
export const requestEInvoice = (b: unknown) => post<EDocument>(`${G}/e-invoices/request`, b);
export const retryEInvoice = (id: string) => post<EDocument>(`${G}/e-invoices/${id}/retry`);
export const cancelEInvoice = (id: string) => post<EDocument>(`${G}/e-invoices/${id}/cancel`);
export const listEWayBills = () => get<EDocument[]>(`${G}/e-way-bills`);
export const requestEWayBill = (b: unknown) => post<EDocument>(`${G}/e-way-bills/request`, b);
