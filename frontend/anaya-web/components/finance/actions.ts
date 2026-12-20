// Server actions for Finance books (Slice 12). Token stays server-side.
'use server';
import { revalidatePath } from 'next/cache';
import {
  autoMatchStatement, createExpense, createProposal, decideProposal,
  executeProposal, exportDataset, importAccounting, importStatement,
  issueGiftCard, redeemGiftCard, resolveFailure, setPeriod, upsertMapping,
} from '@/lib/finance-api';
import { parseJsonRows } from '@/lib/finance-shared';

export type FinanceActionResult = { ok: boolean; error?: string; note?: string; download?: { name: string; text: string } };
function done(r: { ok: boolean; error?: string }, note?: string): FinanceActionResult {
  if (r.ok) revalidatePath('/app/finance');
  return { ok: r.ok, error: r.error, note };
}
export async function expenseAction(input: { category: string; amount: number; method: string; expenseDate: string; note: string }) {
  return done(await createExpense({ ...input, storeId: null, note: input.note || null, reference: null }), 'Expense recorded');
}
export async function giftCardIssueAction(input: { code: string; amount: number; method: string }) {
  return done(await issueGiftCard({ ...input, expiresOn: null, customerId: null }), 'Gift card issued');
}
export async function giftCardRedeemAction(code: string, amount: number) {
  return done(await redeemGiftCard(code, { amount, saleId: null, reference: null }), 'Gift card redeemed');
}
export async function periodAction(period: string, action: string) {
  return done(await setPeriod(period, action), `Period ${period} ${action}`);
}
export async function proposalCreateAction(input: { payableId: string; grossAmount: number; tdsAmount: number; method: string }) {
  return done(await createProposal(input), 'Payment proposed (needs checker approval)');
}
export async function proposalDecideAction(id: string, approve: boolean) {
  return done(await decideProposal(id, approve), approve ? 'Approved' : 'Rejected');
}
export async function proposalExecuteAction(id: string) {
  return done(await executeProposal(id), 'Payment executed');
}
export async function statementImportAction(json: string) {
  const { rows, error } = parseJsonRows(json);
  if (error) return { ok: false, error };
  const mapped = rows.map((r) => ({ statementDate: r.statementDate, amount: Number(r.amount),
    reference: r.reference || null, narration: r.narration || null, importKey: r.importKey || null }));
  const r = await importStatement({ bankAccountId: null, rows: mapped });
  return done(r, r.data ? `Imported ${r.data.imported}, duplicates ${r.data.duplicates}` : undefined);
}
export async function statementAutoMatchAction() {
  const r = await autoMatchStatement();
  return done(r, r.data ? `Matched ${r.data.matched}, still unmatched ${r.data.stillUnmatched}` : undefined);
}
export async function failureResolveAction(id: string, ignore: boolean) {
  return done(await resolveFailure(id, ignore), ignore ? 'Failure ignored' : 'Failure resolved');
}
export async function mappingAction(input: { anayaCode: string; externalCode: string; externalName: string }) {
  return done(await upsertMapping({ ...input, externalName: input.externalName || null }), 'Mapping saved');
}
export async function exportAction(dataset: string, format: string): Promise<FinanceActionResult> {
  const r = await exportDataset(dataset, format);
  if (!r.ok || r.data === null) return { ok: false, error: r.error ?? 'Export failed.' };
  const text = typeof r.data === 'string' ? r.data : JSON.stringify(r.data, null, 2);
  return { ok: true, note: `Export ready: ${dataset}.${format}`,
    download: { name: `${dataset}.${format === 'csv' ? 'csv' : 'json'}`, text } };
}
export async function importAction(type: string, idempotencyKey: string, json: string) {
  const { rows, error } = parseJsonRows(json);
  if (error) return { ok: false, error };
  const r = await importAccounting(type, { idempotencyKey, rows: rows.map((fields) => ({ fields })) });
  return done(r, r.data ? `${r.data.replay ? 'Replay (no re-post): ' : ''}accepted ${r.data.accepted}, rejected ${r.data.rejected}` : undefined);
}
