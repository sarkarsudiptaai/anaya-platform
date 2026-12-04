// Categories master — list, create, edit, guarded delete. A category's
// code is set at creation and never changes (the API has no code on the
// update); the parent can change. Client component — see BrandManager.
'use client';

import { useState } from 'react';

import {
  deleteCategoryAction,
  saveCategoryAction,
  type CatalogMode,
} from './actions';
import type { Category } from '@/lib/catalog-api';
import { DeleteConfirm, Field, FormError, SelectField } from './shared';
import EmptyState from '@/components/ui/EmptyState';

export default function CategoryManager({
  mode,
  categories,
}: {
  mode: CatalogMode;
  categories: Category[];
}) {
  const [editing, setEditing] = useState<Category | 'new' | null>(null);
  const [deleteTarget, setDeleteTarget] = useState<Category | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const [formKey, setFormKey] = useState(0);

  const nameOf = (id: string | null): string =>
    categories.find((c) => c.id === id)?.name ?? '—';

  async function submit(form: FormData): Promise<void> {
    setError(null);
    setBusy(true);
    const result = await saveCategoryAction(mode, form);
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
    const result = await deleteCategoryAction(mode, deleteTarget.id);
    setBusy(false);
    setDeleteTarget(null);
    if (!result.ok) {
      setError(result.error ?? 'The delete did not go through — try again.');
    }
  }

  const parentOptions = (selfId: string | null): { value: string; label: string }[] => [
    { value: '', label: 'No parent — top level' },
    ...categories
      .filter((c) => c.id !== selfId)
      .map((c) => ({ value: c.id, label: c.name })),
  ];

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
          Add a category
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
          className="mb-4 grid grid-cols-1 gap-3 rounded-lg border border-panel-border bg-panel px-4 py-3 sm:grid-cols-3 sm:items-end"
        >
          {editing !== 'new' ? (
            <input type="hidden" name="id" value={editing.id} />
          ) : null}
          {editing === 'new' ? (
            <Field
              label="Code"
              name="code"
              placeholder="e.g. GROCERY"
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
            placeholder="e.g. Grocery"
            required
          />
          <SelectField
            label="Parent category"
            name="parentId"
            defaultValue={editing === 'new' ? '' : (editing.parentId ?? '')}
            options={parentOptions(editing === 'new' ? null : editing.id)}
          />
          <div className="flex gap-2 sm:col-span-3">
            <button
              type="submit"
              disabled={busy}
              className="rounded-md bg-accent px-4 py-2 text-sm font-bold text-on-accent disabled:opacity-50"
            >
              {editing === 'new' ? 'Add category' : 'Save changes'}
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

      {categories.length === 0 ? (
        <EmptyState
          title="No categories yet"
          description="A product needs a category, so add one before the first product."
        />
      ) : (
        <div className="overflow-x-auto rounded-lg border border-panel-border bg-panel">
          <table className="w-full text-sm">
            <thead>
              <tr className="border-b border-panel-border text-left text-muted">
                <th className="px-4 py-2 font-semibold">Code</th>
                <th className="px-4 py-2 font-semibold">Name</th>
                <th className="px-4 py-2 font-semibold">Parent</th>
                <th className="px-4 py-2 font-semibold">Actions</th>
              </tr>
            </thead>
            <tbody>
              {categories.map((category) => (
                <tr key={category.id} className="border-b border-panel-border last:border-0">
                  <td className="px-4 py-2 font-semibold text-ink-strong">{category.code}</td>
                  <td className="px-4 py-2 text-ink-strong">{category.name}</td>
                  <td className="px-4 py-2 text-muted">{nameOf(category.parentId)}</td>
                  <td className="px-4 py-2">
                    <div className="flex gap-2">
                      <button
                        type="button"
                        disabled={busy}
                        onClick={() => {
                          setError(null);
                          setEditing(category);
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
                          setDeleteTarget(category);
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
          label={`the category “${deleteTarget.name}”`}
          onConfirm={confirmDelete}
          onCancel={() => setDeleteTarget(null)}
        />
      ) : null}
    </div>
  );
}
