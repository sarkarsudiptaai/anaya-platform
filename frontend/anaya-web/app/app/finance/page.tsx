// Finance books — Slice 12 (S-E11.3). Simple traditional finance, live
// through the Gateway; each section reports its own
// live/forbidden/unreachable state, no demo figures. Party names for
// payables/receivables resolve from Procurement suppliers / Orders B2B
// customers; if those reads are forbidden the id is labelled unresolved.
import { Suspense } from 'react';
import OperationsPanel from '@/components/operations/OperationsPanel';
import { io } from 'next/cache';
import PageHeader from '@/components/ui/PageHeader';
import FinanceClient from '@/components/finance/FinanceClient';
import type { ApiResult } from '@/lib/api';
import {
  getAgeing, getBooksSummary, getDayBook, getRegister, listExpenses,
  listGiftCards, listImportLogs, listMappings, listPayables, listPeriods,
  listPostingFailures, listProposals, listReceivables, listStatementLines,
} from '@/lib/finance-api';
import { getSessionUser } from '@/lib/auth';
import { listB2bCustomers } from '@/lib/orders-api';
import type { SectionError } from '@/lib/orders-shared';
import { getSuppliers } from '@/lib/procurement-api';

export default function FinancePage() {
  return (
    <Suspense fallback={<p className="text-sm text-slate-400">Loading finance books…</p>}>
      <FinanceContent />
    </Suspense>
  );
}

function sectionError<T>(result: ApiResult<T>): SectionError {
  return result.live ? null : { kind: result.kind, status: result.status };
}

async function FinanceContent() {
  await io();
  const session = await getSessionUser();
  const permissions = session?.permissions ?? [];
  const [summary, dayBook, sales, purchase, periods, expenses, giftCards,
    ageingAr, ageingAp, proposals, statementLines, failures, mappings,
    importLogs, payables, receivables, suppliers, b2bCustomers] =
    await Promise.all([
      getBooksSummary(), getDayBook(), getRegister('sales'), getRegister('purchase'),
      listPeriods(), listExpenses(), listGiftCards(), getAgeing('AR'), getAgeing('AP'),
      listProposals(), listStatementLines(), listPostingFailures(), listMappings(),
      listImportLogs(), listPayables(), listReceivables(), getSuppliers(),
      listB2bCustomers(),
    ]);
  const supplierNames: Record<string, string> = {};
  for (const s of suppliers.data ?? []) supplierNames[s.id] = `${s.name} (${s.code})`;
  const b2bNames: Record<string, string> = {};
  for (const c of b2bCustomers.data?.items ?? []) {
    b2bNames[c.id] = `${c.legalName} (${c.code})`;
  }
  return (
    <div>
      <PageHeader
        title="Finance — simple traditional books"
        subtitle="Day book, sales/purchase registers, receivables & payables, expenses, bank reconciliation, settlements, gift cards, and the accounting import/export point. Anaya keeps its own simple books — not accounting software."
      />
      {!summary.live && (
        <div role="status" className="mb-4 rounded-lg border border-amber-500 bg-amber-500/10 px-4 py-2 text-sm font-semibold text-amber-300">
          {summary.kind === 'forbidden'
            ? 'You do not have permission to view finance books (finance.read).'
            : 'Backend unreachable — no figures shown rather than demo values.'}
        </div>
      )}
      <FinanceClient data={{
        summary: summary.data, dayBook: dayBook.data ?? [],
        salesRegister: sales.data ?? [], purchaseRegister: purchase.data ?? [],
        periods: periods.data ?? [], expenses: expenses.data ?? [],
        giftCards: giftCards.data ?? [], ageingAr: ageingAr.data,
        ageingAp: ageingAp.data, proposals: proposals.data ?? [],
        statementLines: statementLines.data ?? [], failures: failures.data ?? [],
        mappings: mappings.data ?? [], importLogs: importLogs.data ?? [],
        payables: payables.data?.items ?? [],
        receivables: receivables.data?.items ?? [],
        supplierNames, b2bNames, permissions,
        errors: {
          dayBook: sectionError(dayBook), sales: sectionError(sales),
          purchase: sectionError(purchase), periods: sectionError(periods),
          expenses: sectionError(expenses), giftCards: sectionError(giftCards),
          ageingAr: sectionError(ageingAr), ageingAp: sectionError(ageingAp),
          proposals: sectionError(proposals),
          statementLines: sectionError(statementLines),
          failures: sectionError(failures), mappings: sectionError(mappings),
          importLogs: sectionError(importLogs),
          payables: sectionError(payables),
          receivables: sectionError(receivables),
          suppliers: sectionError(suppliers),
          b2bCustomers: sectionError(b2bCustomers),
        },
      }} />
      <OperationsPanel area="finance" permissions={permissions} />
    </div>
  );
}
