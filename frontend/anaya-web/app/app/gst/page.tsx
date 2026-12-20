// GST books — Slice 12 (S-E11.10). Live through the Gateway; honest
// unreachable/forbidden state, no demo figures.
import { Suspense } from 'react';
import { io } from 'next/cache';
import PageHeader from '@/components/ui/PageHeader';
import GstClient from '@/components/gst/GstClient';
import {
  getGstSummary, getHsnSummary, listEInvoices, listEWayBills, listFilings,
  listItcClaims, listMismatchCases, listRegistrations, listReversalDue,
} from '@/lib/finance-api';
import { currentPeriod } from '@/lib/finance-shared';
import { getSessionUser } from '@/lib/auth';

export default function GstPage({ searchParams }: { searchParams: Promise<{ period?: string }> }) {
  return (
    <Suspense fallback={<p className="text-sm text-slate-400">Loading GST books…</p>}>
      <GstContent searchParams={searchParams} />
    </Suspense>
  );
}

async function GstContent({ searchParams }: { searchParams: Promise<{ period?: string }> }) {
  await io();
  const period = (await searchParams).period ?? currentPeriod();
  const session = await getSessionUser();
  const permissions = session?.permissions ?? [];
  const [summary, hsn, registrations, filings, claims, reversalDue, cases, eInvoices, eWayBills] =
    await Promise.all([
      getGstSummary(period), getHsnSummary(period), listRegistrations(),
      listFilings(), listItcClaims(period), listReversalDue(),
      listMismatchCases(), listEInvoices(), listEWayBills(),
    ]);
  return (
    <div>
      <PageHeader
        title="GST — summary, ITC & returns"
        subtitle="Output tax and ITC from ledger snapshots, HSN summary, GSTR-1/3B generation, GSTR-2B matching, and e-invoice/e-way placeholder queues."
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
        eWayBills: eWayBills.data ?? [], permissions,
      }} />
    </div>
  );
}
