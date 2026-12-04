// Brands master — list, create, edit, guarded delete. Client component:
// the search box lives on the page (a GET form); this owns the table, the
// add/edit form and the delete confirm. Mutations go through the Server
// Actions, so the token never reaches the browser.
'use client';

import { useState } from 'react';

import type { Brand } from '@/lib/api';
import { deleteBrandAction, saveBrandAction, type CatalogMode } from './actions';
import { DeleteConfirm, Field, FormError } from './shared';
import EmptyState from '@/components/ui/EmptyState';

export default function BrandManager({
  mode,
  brands,
}: {
  mode: CatalogMode;
  brands: Brand[];
}) {
  const [editing, setEditing] = useState<Brand | 'new' | null>(null);
  const [deleteTarget, setDeleteTarget] = useState<Brand | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const [formKey, setFormKey] = useState(0);

  async function submit(form: FormData): Promise<void> {
    setError(null);
    setBusy(true);
    const result = await saveBrandAction(mode, form);
    setBusy(false);
    if (!result.ok) {
      setError(result.error ?? 'The save did not go through — try again.');
      return;
    }
    setEditing(null);
    setFormKey((k) => k + 1);
  }

  async function confirmDelete(): Promise<void> {
    if (!deleteTarget) return;
    setError(null);
    setBusy(true);
    const result = await deleteBrandAction(mode, deleteTarget.id);
    setBusy(false);
    setDeleteTarget(null);
    if (!result.ok) {
      setError(result.error ?? 'The delete did not go through — try again.');
    }
  }

  return (
    <div>
      <div className="mb-3 flex flex-wrap items-center gap-2">
        <button
          type="button"
          disabled={busy}
          onClick={() => {
            setError(null);
            setEditing('new');
          }}
          className="rounded-md bg-accent px-4 py-2 text-sm font-bold text-on-accent disabled:opacity-50"
        >
          Add a brand
        </button>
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
          className="mb-4 grid grid-cols-1 gap-3 rounded-lg border border-panel-border bg-panel px-4 py-3 sm:grid-cols-[1fr_auto] sm:items-end"
        >
          {editing !== 'new' ? (
            <input type="hidden" name="id" value={editing.id} />
          ) : null}
          <Field
            label="Brand name"
            name="name"
            defaultValue={editing === 'new' ? '' : editing.name}
            placeholder="e.g. Amul"
            required
          />
          <div className="flex gap-2">
            <button
              type="submit"
              disabled={busy}
              className="rounded-md bg-accent px-4 py-2 text-sm font-bold text-on-accent disabled:opacity-50"
            >
              {editing === 'new' ? 'Add brand' : 'Save changes'}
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

      {brands.length === 0 ? (
        <EmptyState
          title="No brands yet"
          description="Add the first brand — a product needs one only when it has a brand."
        />
      ) : (
        <div className="overflow-x-auto rounded-lg border border-panel-border bg-panel">
          <table className="w-full text-sm">
            <thead>
              <tr className="border-b border-panel-border text-left text-muted">
                <th className="px-4 py-2 font-semibold">Name</th>
                <th className="px-4 py-2 font-semibold">Actions</th>
              </tr>
            </thead>
            <tbody>
              {brands.map((brand) => (
                <tr key={brand.id} className="border-b border-panel-border last:border-0">
                  <td className="px-4 py-2 font-semibold text-ink-strong">{brand.name}</td>
                  <td className="px-4 py-2">
                    <div className="flex gap-2">
                      <button
                        type="button"
                        disabled={busy}
                        onClick={() => {
                          setError(null);
                          setEditing(brand);
                        }}
                        className="rounded-md border border-panel-border px-2 py-1 text-xs font-semibold text-ink-strong disabled:opacity-50"
                      >
                        Edit
                      </button>
                      <button
                        type="button"
                        disabled={busy}
                        onClick={() => {
                          setError(null);
                          setDeleteTarget(brand);
                        }}
                        className="rounded-md border border-panel-border px-2 py-1 text-xs text-slate-300 hover:border-danger hover:text-danger-soft disabled:opacity-50"
                      >
                        Delete
                      </button>
                    </div>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}

      {deleteTarget ? (
        <DeleteConfirm
          label={`the brand “${deleteTarget.name}”`}
          onConfirm={confirmDelete}
          onCancel={() => setDeleteTarget(null)}
        />
      ) : null}
    </div>
  );
}
