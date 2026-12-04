// Shared bits for the Catalog master screens: the demo badge, form
// fields, the search form and the delete confirm. Server Components
// except DeleteConfirm, which needs local state.
'use client';

import { useState } from 'react';

export function DemoBadge() {
  return (
    <div
      role="status"
      className="mb-4 rounded-lg border border-amber-500 bg-amber-500/10 px-4 py-2 text-sm font-semibold text-amber-300"
    >
      Demo data — backend unreachable
    </div>
  );
}

export function Field({
  label,
  name,
  defaultValue,
  placeholder,
  required,
  type = 'text',
  hint,
}: {
  label: string;
  name: string;
  defaultValue?: string;
  placeholder?: string;
  required?: boolean;
  type?: string;
  hint?: string;
}) {
  return (
    <label className="block">
      <span className="mb-1 block text-sm font-semibold text-ink-strong">
        {label}
        {required ? ' *' : ''}
      </span>
      <input
        type={type}
        name={name}
        defaultValue={defaultValue ?? ''}
        placeholder={placeholder}
        required={required}
        className="w-full rounded-md border border-panel-border bg-panel px-3 py-2 text-sm text-ink-strong"
      />
      {hint ? (
        <span className="mt-1 block text-xs text-muted">{hint}</span>
      ) : null}
    </label>
  );
}

export function SelectField({
  label,
  name,
  defaultValue,
  required,
  options,
  hint,
}: {
  label: string;
  name: string;
  defaultValue?: string;
  required?: boolean;
  options: { value: string; label: string }[];
  hint?: string;
}) {
  return (
    <label className="block">
      <span className="mb-1 block text-sm font-semibold text-ink-strong">
        {label}
        {required ? ' *' : ''}
      </span>
      <select
        name={name}
        defaultValue={defaultValue ?? ''}
        required={required}
        className="w-full rounded-md border border-panel-border bg-panel px-3 py-2 text-sm text-ink-strong"
      >
        {options.map((o) => (
          <option key={o.value} value={o.value}>
            {o.label}
          </option>
        ))}
      </select>
      {hint ? (
        <span className="mt-1 block text-xs text-muted">{hint}</span>
      ) : null}
    </label>
  );
}

export function FormError({ message }: { message: string | null }) {
  if (!message) return null;
  return (
    <p role="alert" className="rounded-md border border-red-500/40 bg-red-500/10 px-3 py-2 text-sm font-semibold text-red-300">
      {message}
    </p>
  );
}

export function DeleteConfirm({
  label,
  onConfirm,
  onCancel,
}: {
  label: string;
  onConfirm: () => void;
  onCancel: () => void;
}) {
  return (
    <div
      role="alertdialog"
      aria-label={`Delete ${label}`}
      className="mt-2 rounded-lg border border-red-500/40 bg-red-500/10 px-4 py-3"
    >
      <p className="m-0 text-sm font-semibold text-red-200">
        Delete {label}? This cannot be undone.
      </p>
      <p className="m-0 mt-1 text-sm text-muted">
        If it is in use somewhere else, the services will refuse — nothing is
        deleted then.
      </p>
      <div className="mt-3 flex gap-2">
        <button
          type="button"
          onClick={onConfirm}
          className="rounded-md bg-red-600 px-3 py-1.5 text-sm font-bold text-white"
        >
          Delete
        </button>
        <button
          type="button"
          onClick={onCancel}
          className="rounded-md border border-panel-border px-3 py-1.5 text-sm font-semibold text-ink-strong"
        >
          Keep it
        </button>
      </div>
    </div>
  );
}

export function useDeleteTarget<T>() {
  const [target, setTarget] = useState<T | null>(null);
  return { target, setTarget };
}
