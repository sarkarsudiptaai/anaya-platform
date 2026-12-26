// GST books — Slice 12 (S-E11.10). Live through the Gateway; each section
// reports its own live/forbidden/unreachable state, no demo figures.
import { Suspense } from 'react';
import OperationsPanel from '@/components/operations/OperationsPanel';
import { io } from 'next/cache';
import PageHeader from '@/components/ui/PageHeader';
import GstClient from '@/components/gst/GstClient';
import type { ApiResult } from '@/lib/api';
import {
  getGstSummary, getHsnSummary, getInvoiceRegister, listEInvoices,
  listEWayBills, listFilings, listItcClaims, listMismatchCases,
  listRegistrations, listReversalDue,
} from '@/lib/finance-api';
import { currentPeriod } from '@/lib/finance-shared';
import { getSessionUser } from '@/lib/auth';
import type { SectionError } from '@/lib/orders-shared';

export default function GstPage({ searchParams }: { searchParams: Promise<{ period?: string }> }) {
  return (
    <Suspense fallback={<p className="text-sm text-slate-400">Loading GST books…</p>}>
      <GstContent searchParams={searchParams} />
    </Suspense>
  );
}

function sectionError<T>(result: ApiResult<T>): SectionError {
  return result.live ? null : { kind: result.kind, status: result.status };
}

async function GstContent({ searchParams }: { searchParams: Promise<{ period?: string }> }) {
  await io();
  const period = (await searchParams).period ?? currentPeriod();
  const session = await getSessionUser();
  const permissions = session?.permissions ?? [];
  const [summary, hsn, registrations, filings, claims, reversalDue, cases,
    eInvoices, eWayBills, invoiceRegister] =
    await Promise.all([
      getGstSummary(period), getHsnSummary(period), listRegistrations(),
      listFilings(), listItcClaims(period), listReversalDue(),
      listMismatchCases(), listEInvoices(), listEWayBills(),
      getInvoiceRegister(period),
    ]);
  return (
    <div>
      <PageHeader
        title="GST — summary, ITC & returns"
        subtitle="Output tax and ITC from ledger snapshots, HSN summary, invoice register, GSTR-1/3B generation and export, GSTR-2B matching, and e-invoice/e-way placeholder queues."
      />
      {!summary.live && (
        <div role="status" className="mb-4 rounded-lg border border-amber-500 bg-amber-500/10 px-4 py-2 text-sm font-semibold text-amber-300">
          {summary.kind === 'forbidden'
            ? 'You do not have permission to view GST books (gst.read).'
            : 'Backend unreachable — no figures shown rather than demo values.'}
        </div>
      )}
      <GstClient data={{
        period, summary: summary.data, hsn: hsn.data ?? [],
        registrations: registrations.data ?? [], filings: filings.data ?? [],
        claims: claims.data ?? [], reversalDue: reversalDue.data ?? [],
        cases: cases.data ?? [], eInvoices: eInvoices.data ?? [],
        eWayBills: eWayBills.data ?? [],
        invoiceRegister: invoiceRegister.data ?? [], permissions,
        errors: {
          hsn: sectionError(hsn), registrations: sectionError(registrations),
          filings: sectionError(filings), claims: sectionError(claims),
          reversalDue: sectionError(reversalDue), cases: sectionError(cases),
          eInvoices: sectionError(eInvoices), eWayBills: sectionError(eWayBills),
          invoiceRegister: sectionError(invoiceRegister),
        },
      }} />
      <OperationsPanel area="gst" permissions={permissions} />
    </div>
  );
}
