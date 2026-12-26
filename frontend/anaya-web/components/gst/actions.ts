// Server actions for GST books (Slice 12). Token stays server-side.
'use server';
import { revalidatePath } from 'next/cache';
import {
  cancelEInvoice, createRegistration, exportFiling, fileReturn,
  generateFiling, import2b, matchItc, requestEInvoice, requestEWayBill,
  resolveCase, retryEInvoice, reverseItc, setEligibility,
} from '@/lib/finance-api';
import { parseJsonRows } from '@/lib/finance-shared';

export type GstActionResult = {
  ok: boolean; error?: string; note?: string;
  download?: { name: string; text: string };
};
function done(r: { ok: boolean; error?: string }, note?: string): GstActionResult {
  if (r.ok) revalidatePath('/app/gst');
  return { ok: r.ok, error: r.error, note };
}
export async function registrationAction(input: { gstin: string; legalName: string; scheme: string; effectiveFrom: string; isPrimary: boolean }) {
  return done(await createRegistration(input), 'Registration saved');
}
export async function generateAction(returnType: string, period: string,
  registrationGstin?: string) {
  const r = await generateFiling(returnType, period,
    registrationGstin?.trim() || null);
  return done(r, r.data ? `${returnType} generated for ${period}; ${r.data.validationErrors.length} validation note(s)` : undefined);
}
export async function exportFilingAction(id: string, returnType: string,
  period: string): Promise<GstActionResult> {
  const r = await exportFiling(id);
  if (!r.ok || r.data === null) {
    return { ok: false, error: r.error ?? 'Filing export failed.' };
  }
  const text = typeof r.data === 'string' ? r.data : JSON.stringify(r.data, null, 2);
  return {
    ok: true, note: `Export ready: ${returnType}-${period}.json`,
    download: { name: `${returnType}-${period}.json`, text },
  };
}
export async function fileAction(id: string, arn: string) {
  return done(await fileReturn(id, arn.trim() || null),
    arn.trim() ? 'Return marked filed (ARN recorded)' : 'Return marked filed');
}
export async function import2bAction(period: string, json: string) {
  const { rows, error } = parseJsonRows(json);
  if (error) return { ok: false, error };
  const mapped = rows.map((r) => ({ supplierGstin: r.supplierGstin, invoiceNumber: r.invoiceNumber,
    invoiceDate: r.invoiceDate, taxableValue: Number(r.taxableValue || 0), cgst: Number(r.cgst || 0),
    sgst: Number(r.sgst || 0), igst: Number(r.igst || 0), cess: Number(r.cess || 0),
    importKey: r.importKey || null }));
  const r = await import2b(period, mapped);
  return done(r, r.data ? `2B imported ${r.data.imported}, duplicates ${r.data.duplicates}, rejected ${r.data.rejected}` : undefined);
}
export async function matchItcAction(period: string) {
  const r = await matchItc(period);
  return done(r, r.data ? `Matched ${r.data.matched}, mismatch cases ${r.data.mismatchCases}, unmatched claims ${r.data.unmatchedClaims}` : undefined);
}
export async function reverseItcAction(id: string, reason: string) {
  return done(await reverseItc(id, reason), 'ITC reversed');
}
export async function eligibilityAction(id: string, eligibility: string) {
  return done(await setEligibility(id, eligibility, eligibility === 'ELIGIBLE' ? null : 'Marked from GST workbench'), 'Eligibility updated');
}
export async function resolveCaseAction(id: string, accept: boolean) {
  return done(await resolveCase(id, accept), accept ? 'Case accepted' : 'Case resolved');
}
export async function eInvoiceRequestAction(documentId: string, documentType: string) {
  return done(await requestEInvoice({ documentId, documentType, payloadJson: null }),
    'Queued — provider NOT_CONFIGURED until vendor freeze');
}
export async function eInvoiceRetryAction(id: string) {
  return done(await retryEInvoice(id), 'Retry queued (NOT_CONFIGURED)');
}
export async function eInvoiceCancelAction(id: string) {
  return done(await cancelEInvoice(id), 'E-invoice cancelled');
}
export async function eWayRequestAction(documentId: string, documentType: string) {
  return done(await requestEWayBill({ documentId, documentType, payloadJson: null }),
    'Queued — provider NOT_CONFIGURED until vendor freeze');
}
