// Assistant live summary: read-only, permission-scoped tenant facts the
// assistant may quote (open POs, receipts waiting, stock, today's sales).
// Services enforce permissions; sections the user cannot read are omitted,
// never demo-filled. The assistant never writes through this action.
'use server';
import { getSessionUser } from '@/lib/auth';
import { hasPermission } from '@/lib/session';
import { getAllTodaySales, getStockBalances } from '@/lib/api';
import { getOpenPurchaseOrders, getPendingGoodsReceipts } from '@/lib/procurement-api';

export type AssistantSummary = {
  signedIn: boolean;
  lines: string[];
};

export async function getAssistantSummaryAction(): Promise<AssistantSummary> {
  const session = await getSessionUser();
  if (!session) return { signedIn: false, lines: [] };
  const lines: string[] = [];
  const jobs: Promise<void>[] = [];
  if (hasPermission(session, 'procurement.read')) {
    jobs.push((async () => {
      const [pos, grns] = await Promise.all([
        getOpenPurchaseOrders(), getPendingGoodsReceipts(),
      ]);
      if (pos.live && pos.data) lines.push(`Open purchase orders: ${pos.data.length}`);
      if (grns.live && grns.data && grns.data.length > 0)
        lines.push(`Receipts waiting for checking: ${grns.data.length} — resume in Receive stock`);
    })());
  }
  if (hasPermission(session, 'inventory.read')) {
    jobs.push((async () => {
      const r = await getStockBalances(undefined, undefined, 1, 100);
      if (r.live && r.data) {
        const units = r.data.items.reduce((s, b) => s + b.physicalQty, 0);
        const low = r.data.items.filter((b) => b.availableQty <= 5).length;
        lines.push(`Stock lines: ${r.data.items.length} · units on hand: ${units}${low ? ` · low (ATP ≤ 5): ${low}` : ''}`);
      }
    })());
  }
  if (hasPermission(session, 'pos.sell') || hasPermission(session, 'reporting.read')) {
    jobs.push((async () => {
      const r = await getAllTodaySales();
      if (r.live && r.data) {
        const today = new Date().toDateString();
        const done = r.data.filter((s) => s.status === 'COMPLETED'
          && new Date(s.createdAt).toDateString() === today);
        const total = done.reduce((s, x) => s + x.grandTotal, 0);
        lines.push(`Sales today: ${done.length} bills · ₹${total.toLocaleString('en-IN')}`);
      }
    })());
  }
  await Promise.allSettled(jobs);
  return { signedIn: true, lines };
}
