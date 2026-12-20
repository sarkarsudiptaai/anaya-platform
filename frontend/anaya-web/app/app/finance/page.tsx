// Finance books — Slice 12 (S-E11.3). Simple traditional finance, live
// through the Gateway; honest unreachable/forbidden state, no demo figures.
import { Suspense } from 'react';
import { io } from 'next/cache';
import PageHeader from '@/components/ui/PageHeader';
import FinanceClient from '@/components/finance/FinanceClient';
import {
  getAgeing, getBooksSummary, getDayBook, getRegister, listExpenses,
  listGiftCards, listImportLogs, listMappings, listPeriods,
  listPostingFailures, listProposals, listStatementLines,
} from '@/lib/finance-api';
import { getSessionUser } from '@/lib/auth';

export default function FinancePage() {
  return (
    <Suspense fallback={<p className="text-sm text-slate-400">Loading finance books…</p>}>
      <FinanceContent />
    </Suspense>
  );
}

async function FinanceContent() {
  await io();
  const session = await getSessionUser();
  const permissions = session?.permissions ?? [];
  const [summary, dayBook, sales, purchase, periods, expenses, giftCards,
    ageingAr, ageingAp, proposals, statementLines, failures, mappings, importLogs] =
    await Promise.all([
      getBooksSummary(), getDayBook(), getRegister('sales'), getRegister('purchase'),
      listPeriods(), listExpenses(), listGiftCards(), getAgeing('AR'), getAgeing('AP'),
      listProposals(), listStatementLines(), listPostingFailures(), listMappings(),
      listImportLogs(),
    ]);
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
        permissions,
      }} />
    </div>
  );
}
