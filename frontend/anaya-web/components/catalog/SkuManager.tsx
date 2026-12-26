// Products (SKUs) — list, create, edit, deactivate, reactivate. There
// is no delete: the backend deactivates SKUs (history/returns keep
// working) and reactivates via lifecycle ACTIVE. Writes are gated on
// catalog.write (canWrite); read-only roles see the list only.
// A product needs an existing category and unit first (the services
// refuse a SKU without them), and its code never changes after creation.
// Prices do NOT live here — a SKU has no price; prices live in Pricing.
// Client component — see BrandManager.
'use client';

import { useState } from 'react';

import type { Brand, Sku } from '@/lib/api';
import type { Category, Uom } from '@/lib/catalog-api';
import {
  deactivateSkuAction,
  reactivateSkuAction,
  saveSkuAction,
  type CatalogMode,
} from './actions';
import { Field, FormError, SelectField } from './shared';
import EmptyState from '@/components/ui/EmptyState';
import StatusPill from '@/components/ui/StatusPill';

export default function SkuManager({
  mode,
  skus,
  categories,
  brands,
  uoms,
  canWrite = false,
}: {
  mode: CatalogMode;
  skus: Sku[];
  categories: Category[];
  brands: Brand[];
  uoms: Uom[];
  /** catalog.write (live) — demo mode is writable in the demo store. */
  canWrite?: boolean;
}) {
  const writable = mode === 'demo' || canWrite;
  const [editing, setEditing] = useState<Sku | 'new' | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const [formKey, setFormKey] = useState(0);

  const categoryName = (id: string): string =>
    categories.find((c) => c.id === id)?.name ?? '—';
  const brandName = (id: string | null): string =>
    id === null ? '—' : (brands.find((b) => b.id === id)?.name ?? '—');
  const uomName = (id: string): string =>
    uoms.find((u) => u.id === id)?.name ?? '—';

  async function submit(form: FormData): Promise<void> {
    setError(null);
    setBusy(true);
    const result = await saveSkuAction(mode, form);
    setBusy(false);
    if (!result.ok) {
      setError(result.error ?? 'The save did not go through — try again.');
      return;
    }
    setEditing(null);
    setFormKey((k) => k + 1);
  }

  async function deactivate(sku: Sku): Promise<void> {
    setError(null);
    setBusy(true);
    const result = await deactivateSkuAction(mode, sku.id);
    setBusy(false);
    if (!result.ok) {
      setError(result.error ?? 'The deactivation did not go through — try again.');
    }
  }

  async function reactivate(sku: Sku): Promise<void> {
    setError(null);
    setBusy(true);
    const result = await reactivateSkuAction(mode, sku.id);
    setBusy(false);
    if (!result.ok) {
      setError(result.error ?? 'The reactivation did not go through — try again.');
    }
  }

  const categoryOptions: { value: string; label: string }[] = [
    { value: '', label: 'Choose a category' },
    ...categories.map((c) => ({ value: c.id, label: c.name })),
  ];
  const brandOptions: { value: string; label: string }[] = [
    { value: '', label: 'No brand' },
    ...brands.map((b) => ({ value: b.id, label: b.name })),
  ];
  const uomOptions: { value: string; label: string }[] = [
    { value: '', label: 'Choose a unit' },
    ...uoms.map((u) => ({ value: u.id, label: `${u.name} (${u.code})` })),
  ];

  return (
    <div>
      <div className="mb-3 flex flex-wrap items-center gap-2">
        {writable ? (
          <button
            type="button"
            disabled={busy}
            onClick={() => {
              setError(null);
              setEditing('new');
            }}
            className="rounded-md bg-accent px-4 py-2 text-sm font-bold text-on-accent disabled:opacity-50"
          >
            Add a product
          </button>
        ) : (
          <span className="text-sm text-muted">
            Read-only — changing products needs the catalog.write permission.
          </span>
        )}
        {mode === 'demo' ? (
          <span className="text-sm text-muted">
            Demo — saves land in the demo store, not the services.
          </span>
        ) : null}
      </div>

      <FormError message={error} />

      {editing !== null ? (
        <form
          key={formKey}
          action={submit}
          className="mb-4 grid grid-cols-1 gap-3 rounded-lg border border-panel-border bg-panel px-4 py-3 sm:grid-cols-2 sm:items-end"
        >
          {editing !== 'new' ? (
            <input type="hidden" name="id" value={editing.id} />
          ) : null}
          {editing === 'new' ? (
            <Field
              label="Product code"
              name="skuCode"
              placeholder="e.g. COLGATE"
              required
              hint="Uppercase, no spaces. Never changes after creation."
            />
          ) : (
            <p className="m-0 text-sm">
              <span className="mb-1 block font-semibold text-ink-strong">Product code</span>
              <span className="text-muted">{editing.skuCode} — set at creation, cannot change.</span>
            </p>
          )}
          <Field
            label="Name"
            name="name"
            defaultValue={editing === 'new' ? '' : editing.name}
            placeholder="e.g. Colgate Toothpaste 100g"
            required
          />
          <SelectField
            label="Category"
            name="categoryId"
            defaultValue={editing === 'new' ? '' : editing.categoryId}
            required
            options={categoryOptions}
          />
          <SelectField
            label="Brand"
            name="brandId"
            defaultValue={editing === 'new' ? '' : (editing.brandId ?? '')}
            options={brandOptions}
          />
          <SelectField
            label="Unit"
            name="baseUomId"
            defaultValue={editing === 'new' ? '' : editing.baseUomId}
            required
            options={uomOptions}
          />
          <SelectField
            label="Bought or made"
            name="makeOrBuy"
            defaultValue={editing === 'new' ? 'BUY' : editing.makeOrBuy}
            required
            options={[
              { value: 'BUY', label: 'BUY — bought finished' },
              { value: 'MAKE', label: 'MAKE — made in house' },
            ]}
          />
          <Field
            label="HSN code"
            name="hsnCode"
            defaultValue={editing === 'new' ? '' : (editing.hsnCode ?? '')}
            placeholder="e.g. 3306"
            hint="Optional. The GST rate comes from the HSN master."
          />
          <Field
            label="PLU code"
            name="pluCode"
            defaultValue={editing === 'new' ? '' : (editing.pluCode ?? '')}
            placeholder="e.g. 4011"
            hint="Optional. Preserved on edit — clearing it removes the PLU."
          />
          <Field
            label="Barcode"
            name="barcode"
            defaultValue={editing === 'new' ? '' : (editing.barcode ?? '')}
            placeholder="Scan or type the barcode"
            hint="Optional. The till scans this at sale time."
          />
          <div className="flex gap-2 sm:col-span-2">
            <button
              type="submit"
              disabled={busy}
              className="rounded-md bg-accent px-4 py-2 text-sm font-bold text-on-accent disabled:opacity-50"
            >
              {editing === 'new' ? 'Add product' : 'Save changes'}
            </button>
            <button
              type="button"
              disabled={busy}
              onClick={() => setEditing(null)}
              className="rounded-md border border-panel-border px-4 py-2 text-sm font-semibold text-ink-strong"
            >
              Cancel
            </button>
          </div>
        </form>
      ) : null}

      {skus.length === 0 ? (
        <EmptyState
          title="No products yet"
          description="Add the first product — it needs a category and a unit, which are set up above."
        />
      ) : (
        <div className="overflow-x-auto rounded-lg border border-panel-border bg-panel">
          <table className="w-full text-sm">
            <thead>
              <tr className="border-b border-panel-border text-left text-muted">
                <th className="px-4 py-2 font-semibold">Code</th>
                <th className="px-4 py-2 font-semibold">Name</th>
                <th className="px-4 py-2 font-semibold">Category</th>
                <th className="px-4 py-2 font-semibold">Brand</th>
                <th className="px-4 py-2 font-semibold">Unit</th>
                <th className="px-4 py-2 font-semibold">Buy/Make</th>
                <th className="px-4 py-2 font-semibold">HSN</th>
                <th className="px-4 py-2 font-semibold">Barcode</th>
                <th className="px-4 py-2 font-semibold">PLU</th>
                <th className="px-4 py-2 font-semibold">Status</th>
                <th className="px-4 py-2 font-semibold">Actions</th>
              </tr>
            </thead>
            <tbody>
              {skus.map((sku) => (
                <tr key={sku.id} className="border-b border-panel-border last:border-0">
                  <td className="px-4 py-2 font-semibold text-ink-strong">{sku.skuCode}</td>
                  <td className="px-4 py-2 text-ink-strong">{sku.name}</td>
                  <td className="px-4 py-2 text-muted">{categoryName(sku.categoryId)}</td>
                  <td className="px-4 py-2 text-muted">{brandName(sku.brandId)}</td>
                  <td className="px-4 py-2 text-muted">{uomName(sku.baseUomId)}</td>
                  <td className="px-4 py-2 text-muted">{sku.makeOrBuy}</td>
                  <td className="px-4 py-2 text-muted">{sku.hsnCode ?? '—'}</td>
                  <td className="px-4 py-2 text-muted">{sku.barcode ?? '—'}</td>
                  <td className="px-4 py-2 text-muted">{sku.pluCode ?? '—'}</td>
                  <td className="px-4 py-2">
                    {sku.isActive ? (
                      <StatusPill tone="green">{sku.lifecycleStatus ?? 'Active'}</StatusPill>
                    ) : (
                      <StatusPill tone="neutral">{sku.lifecycleStatus ?? 'Inactive'}</StatusPill>
                    )}
                  </td>
                  <td className="px-4 py-2">
                    {writable ? (
                      <div className="flex flex-wrap gap-2">
                        <button
                          type="button"
                          disabled={busy}
                          onClick={() => {
                            setError(null);
                            setEditing(sku);
                          }}
                          className="rounded-md border border-panel-border px-2 py-1 text-xs font-semibold text-ink-strong disabled:opacity-50"
                        >
                          Edit
                        </button>
                        {sku.isActive ? (
                          <button
                            type="button"
                            disabled={busy}
                            onClick={() => deactivate(sku)}
                            className="rounded-md border border-panel-border px-2 py-1 text-xs font-semibold text-ink-strong disabled:opacity-50"
                          >
                            Deactivate
                          </button>
                        ) : (
                          <button
                            type="button"
                            disabled={busy}
                            onClick={() => reactivate(sku)}
                            className="rounded-md border border-panel-border px-2 py-1 text-xs font-semibold text-ink-strong disabled:opacity-50"
                          >
                            Reactivate
                          </button>
                        )}
                      </div>
                    ) : (
                      <span className="text-xs text-muted">—</span>
                    )}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
    </div>
  );
}
