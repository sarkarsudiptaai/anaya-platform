// Procurement — Slice C (route /app/procurement): supplier invoices +
// 3-way match, supplier returns, PO/GRN history, suppliers. Live-first
// through the Gateway; permission-gated sections, no demo figures.
import { Suspense } from 'react';
import { io } from 'next/cache';
import PageHeader from '@/components/ui/PageHeader';
import OperationsPanel from '@/components/operations/OperationsPanel';
import { getSessionUser } from '@/lib/auth';

export default function ProcurementPage() {
  return (
    <Suspense fallback={<p className="text-sm text-slate-400">Loading procurement…</p>}>
      <ProcurementContent />
    </Suspense>
  );
}

async function ProcurementContent() {
  await io();
  const session = await getSessionUser();
  return (
    <div>
      <PageHeader
        title="Procurement & suppliers"
        subtitle="Supplier invoices with 3-way match, supplier returns, and PO/GRN history."
      />
      <OperationsPanel area="procurement" permissions={session?.permissions ?? []} />
    </div>
  );
}
