// Units of measure — list, create, edit, guarded delete. A base unit
// stands alone; a non-base unit converts to a base unit by a factor
// (e.g. a dozen is 12 pieces). The code is set at creation and never
// changes. Client component — see BrandManager.
'use client';

import { useState } from 'react';

import {
  deleteUomAction,
  saveUomAction,
  type CatalogMode,
} from './actions';
import type { Uom } from '@/lib/catalog-api';
import { DeleteConfirm, Field, FormError, SelectField } from './shared';
import EmptyState from '@/components/ui/EmptyState';

export default function UomManager({
  mode,
  uoms,
}: {
  mode: CatalogMode;
  uoms: Uom[];
}) {
  const [editing, setEditing] = useState<Uom | 'new' | null>(null);
  const [deleteTarget, setDeleteTarget] = useState<Uom | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const [formKey, setFormKey] = useState(0);
  const [isBase, setIsBase] = useState(true);

  const nameOf = (id: string | null): string =>
    uoms.find((u) => u.id === id)?.name ?? '—';

  function startEdit(uom: Uom | 'new'): void {
    setError(null);
    setIsBase(uom === 'new' ? true : uom.isBase);
    setEditing(uom);
  }

  async function submit(form: FormData): Promise<void> {
    setError(null);
    setBusy(true);
    const result = await saveUomAction(mode, form);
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
    const result = await deleteUomAction(mode, deleteTarget.id);
    setBusy(false);
    setDeleteTarget(null);
    if (!result.ok) {
      setError(result.error ?? 'The delete did not go through — try again.');
    }
  }

  const editingId = editing === null || editing === 'new' ? null : editing.id;
  const baseOptions: { value: string; label: string }[] = [
    { value: '', label: 'Choose a base unit' },
    ...uoms
      .filter((u) => u.isBase && u.id !== editingId)
      .map((u) => ({ value: u.id, label: `${u.name} (${u.code})` })),
  ];

  return (
    <div>
      <div className="mb-3 flex flex-wrap items-center gap-2">
        <button
          type="button"
          disabled={busy}
          onClick={() => startEdit('new')}
          className="rounded-md bg-accent px-4 py-2 text-sm font-bold text-on-accent disabled:opacity-50"
        >
          Add a unit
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
          className="mb-4 grid grid-cols-1 gap-3 rounded-lg border border-panel-border bg-panel px-4 py-3 sm:grid-cols-2 sm:items-end"
        >
          {editing !== 'new' ? (
            <input type="hidden" name="id" value={editing.id} />
          ) : null}
          {editing === 'new' ? (
            <Field
              label="Code"
              name="code"
              placeholder="e.g. PCS"
              required
              hint="Uppercase, no spaces. Never changes after creation."
            />
          ) : (
            <p className="m-0 text-sm">
              <span className="mb-1 block font-semibold text-ink-strong">Code</span>
              <span className="text-muted">{editing.code} — set at creation, cannot change.</span>
            </p>
          )}
          <Field
            label="Name"
            name="name"
            defaultValue={editing === 'new' ? '' : editing.name}
            placeholder="e.g. Piece"
            required
          />
          <label className="flex items-center gap-2 text-sm font-semibold text-ink-strong">
            <input
              type="checkbox"
              name="isBase"
              checked={isBase}
              onChange={(e) => setIsBase(e.target.checked)}
            />
            Base unit — stands alone, nothing converts to it
          </label>
          {isBase ? null : (
            <>
              <SelectField
                label="Converts to"
                name="baseUomId"
                defaultValue={editing === 'new' ? '' : (editing.baseUomId ?? '')}
                required
                options={baseOptions}
              />
              <Field
                label="Conversion factor"
                name="conversionFactor"
                type="number"
                defaultValue={
                  editing === 'new' || editing.conversionFactor === null
                    ? ''
                    : String(editing.conversionFactor)
                }
                placeholder="e.g. 12"
                required
                hint="How many base units one of these is."
              />
            </>
          )}
          <div className="flex gap-2 sm:col-span-2">
            <button
              type="submit"
              disabled={busy}
              className="rounded-md bg-accent px-4 py-2 text-sm font-bold text-on-accent disabled:opacity-50"
            >
              {editing === 'new' ? 'Add unit' : 'Save changes'}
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

      {uoms.length === 0 ? (
        <EmptyState
          title="No units yet"
          description="A product needs a unit, so add one before the first product."
        />
      ) : (
        <div className="overflow-x-auto rounded-lg border border-panel-border bg-panel">
          <table className="w-full text-sm">
            <thead>
              <tr className="border-b border-panel-border text-left text-muted">
                <th className="px-4 py-2 font-semibold">Code</th>
                <th className="px-4 py-2 font-semibold">Name</th>
                <th className="px-4 py-2 font-semibold">Base?</th>
                <th className="px-4 py-2 font-semibold">Converts to</th>
                <th className="px-4 py-2 font-semibold">Factor</th>
                <th className="px-4 py-2 font-semibold">Actions</th>
              </tr>
            </thead>
            <tbody>
              {uoms.map((uom) => (
                <tr key={uom.id} className="border-b border-panel-border last:border-0">
                  <td className="px-4 py-2 font-semibold text-ink-strong">{uom.code}</td>
                  <td className="px-4 py-2 text-ink-strong">{uom.name}</td>
                  <td className="px-4 py-2 text-muted">{uom.isBase ? 'Yes' : 'No'}</td>
                  <td className="px-4 py-2 text-muted">
                    {uom.isBase ? '—' : nameOf(uom.baseUomId)}
                  </td>
                  <td className="px-4 py-2 text-muted">
                    {uom.conversionFactor === null ? '—' : String(uom.conversionFactor)}
                  </td>
                  <td className="px-4 py-2">
                    <div className="flex gap-2">
                      <button
                        type="button"
                        disabled={busy}
                        onClick={() => startEdit(uom)}
                        className="rounded-md border border-panel-border px-2 py-1 text-xs font-semibold text-ink-strong disabled:opacity-50"
                      >
                        Edit
                      </button>
                      <button
                        type="button"
                        disabled={busy}
                        onClick={() => {
                          setError(null);
                          setDeleteTarget(uom);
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
          label={`the unit “${deleteTarget.name}”`}
          onConfirm={confirmDelete}
          onCancel={() => setDeleteTarget(null)}
        />
      ) : null}
    </div>
  );
}
