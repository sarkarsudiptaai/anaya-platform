// Check stock — day step 5 (route /app/stock/check). Server component:
// the balances table is server-rendered and each row links to
// ?sku=<id>, which renders the ledger panel for that SKU below it.
//
// Wording follows anaya-user-journey-clean/day/check-stock.html:
// "Available to sell" is what is left after setting aside goods already
// promised to other customers and goods kept aside for checking. The
// table shows the ATP formula in full — physical, reserved, allocated,
// quarantined — because the till sells against ATP, never against
// physical alone. Goods on the way are never promised, and stock can
// never go below zero (Gate G1).
import Link from 'next/link';

import Dashlet from '@/components/ui/Dashlet';
import EmptyState from '@/components/ui/EmptyState';
import StatusPill from '@/components/ui/StatusPill';
import type { StockBalance } from '@/lib/api';
import type { AvailableToPromise, LedgerEntry } from '@/lib/inventory-api';

export type CheckStockRow = {
  balance: StockBalance;
  skuName: string;
  skuCode: string;
  /** Plain-words note for the row, e.g. "Low — order more". */
  say?: { label: string; tone: 'green' | 'amber' | 'red' };
};

export type SelectedSkuView = {
  skuId: string;
  skuName: string;
  atp: AvailableToPromise;
  ledger: LedgerEntry[];
};

export type CheckStockTableProps = {
  storeName: string;
  rows: CheckStockRow[];
  selected: SelectedSkuView | null;
  /** True in live mode: no reorder level exists yet, so only an empty ATP is flagged. */
  showNoReorderNote: boolean;
};

function fmtQty(qty: number): string {
  return Number.isInteger(qty) ? String(qty) : qty.toFixed(2);
}

function fmtSigned(qty: number): string {
  const text = fmtQty(Math.abs(qty));
  return qty > 0 ? `+${text}` : qty < 0 ? `−${text}` : text;
}

export default function CheckStockTable({
  storeName,
  rows,
  selected,
  showNoReorderNote,
}: CheckStockTableProps) {
  return (
    <div className="space-y-4">
      <Dashlet title={`Stock at ${storeName}`} pill={{ label: `${rows.length} goods`, tone: 'neutral' }}>
        {rows.length === 0 ? (
          <EmptyState
            title="No stock recorded"
            description="Nothing is on the shelves for this store yet. Receive a purchase order first, and the goods show here."
            action={{ label: 'Receive stock', href: '/app/stock/receive' }}
          />
        ) : (
          <div className="overflow-x-auto">
            <table className="w-full min-w-[640px] text-sm">
              <thead>
                <tr className="text-left text-slate-400">
                  <th className="py-2 pr-2 font-medium">Goods</th>
                  <th className="py-2 pr-2 font-medium">In stock</th>
                  <th className="py-2 pr-2 font-medium">Promised</th>
                  <th className="py-2 pr-2 font-medium">Set aside</th>
                  <th className="py-2 pr-2 font-medium">Checking</th>
                  <th className="py-2 pr-2 font-medium">Available to sell</th>
                  <th className="py-2 font-medium">Say</th>
                </tr>
              </thead>
              <tbody className="divide-y divide-slate-800">
                {rows.map((row) => {
                  const b = row.balance;
                  const isSelected = selected?.skuId === b.skuId;
                  return (
                    <tr
                      key={b.skuId}
                      className={isSelected ? 'bg-slate-800/50' : undefined}
                    >
                      <td className="py-2 pr-2">
                        <Link
                          href={`/app/stock/check?sku=${b.skuId}`}
                          className="font-medium text-white no-underline hover:underline"
                        >
                          {row.skuName}
                        </Link>
                        <span className="block text-xs text-slate-500">{row.skuCode}</span>
                      </td>
                      <td className="py-2 pr-2 font-semibold text-white">{fmtQty(b.physicalQty)}</td>
                      <td className="py-2 pr-2">{fmtQty(b.reservedQty)}</td>
                      <td className="py-2 pr-2">{fmtQty(b.allocatedQty)}</td>
                      <td className="py-2 pr-2">{fmtQty(b.quarantinedQty)}</td>
                      <td className="py-2 pr-2 font-semibold text-white">{fmtQty(b.availableQty)}</td>
                      <td className="py-2">
                        {row.say ? (
                          <StatusPill tone={row.say.tone}>{row.say.label}</StatusPill>
                        ) : (
                          <span className="text-slate-500">—</span>
                        )}
                      </td>
                    </tr>
                  );
                })}
              </tbody>
            </table>
          </div>
        )}
        <p className="mt-3 text-sm text-slate-400">
          Available to sell is what is left after setting aside goods already
          promised to customers, goods set aside for other shops, and goods
          kept aside for checking. Goods on the way are never promised. Stock
          can never go below zero.
        </p>
        {showNoReorderNote ? (
          <p className="mt-1 text-sm text-slate-400">
            There is no reorder level set in this version, so a row is flagged
            only when nothing is free to sell.
          </p>
        ) : null}
      </Dashlet>

      {selected !== null ? (
        <Dashlet
          title={selected.skuName}
          pill={{ label: `Available ${fmtQty(selected.atp.availableQty)}`, tone: 'green' }}
        >
          <p className="text-sm text-slate-400">
            {fmtQty(selected.atp.physicalQty)} in stock −{' '}
            {fmtQty(selected.atp.reservedQty)} promised −{' '}
            {fmtQty(selected.atp.allocatedQty)} set aside −{' '}
            {fmtQty(selected.atp.quarantinedQty)} checking ={' '}
            <span className="font-semibold text-white">
              {fmtQty(selected.atp.availableQty)} available to sell
            </span>
            .
          </p>
          {selected.ledger.length === 0 ? (
            <div className="mt-3">
              <EmptyState
                title="No movements recorded"
                description="This ledger has no rows for these goods yet. Every receipt, sale and adjustment writes one here."
              />
            </div>
          ) : (
            <table className="mt-3 w-full text-sm">
              <thead>
                <tr className="text-left text-slate-400">
                  <th className="py-2 pr-2 font-medium">When</th>
                  <th className="py-2 pr-2 font-medium">Movement</th>
                  <th className="py-2 pr-2 font-medium">Qty</th>
                  <th className="py-2 font-medium">Document</th>
                </tr>
              </thead>
              <tbody className="divide-y divide-slate-800">
                {selected.ledger.map((entry) => (
                  <tr key={entry.id}>
                    <td className="py-2 pr-2 text-slate-400">
                      {new Date(entry.createdAt).toLocaleString('en-IN', {
                        timeZone: 'Asia/Kolkata',
                        day: '2-digit',
                        month: 'short',
                        hour: '2-digit',
                        minute: '2-digit',
                      })}
                    </td>
                    <td className="py-2 pr-2">{entry.movementType}</td>
                    <td className="py-2 pr-2 font-medium text-white">
                      {fmtSigned(entry.qty)}
                    </td>
                    <td className="py-2">
                      {entry.documentType}
                      {entry.documentNumber ? ` ${entry.documentNumber}` : ''}
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          )}
          <p className="mt-3 text-sm text-slate-400">
            The ledger is append-only: rows are never edited or deleted, so
            the stock on the shelf and the ledger always tell the same story.
          </p>
        </Dashlet>
      ) : null}
    </div>
  );
}
