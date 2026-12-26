// Slice C operations panel: live-first, permission-gated sections for a
// module area. Forms keep a device-local draft (resumable after
// refresh); the server remains authority for every figure and state.
'use client';

import { useCallback, useEffect, useState, useTransition } from 'react';

import { useFormDraft } from '@/lib/draft';
import {
  OPS_SECTIONS, binTree, canUse, cellText, columnsOf, rowsOf,
  type OpsArea, type OpsField, type OpsSection,
} from '@/lib/operations-shared';
import { opsCreateAction, opsLoadAction, opsRowAction } from './actions';

const inputClass =
  'rounded-lg border border-[#2a3a5c] bg-[#0b1220] px-3 py-2 text-sm text-white placeholder:text-slate-500 focus:border-blue-500 focus:outline-none';
const btn =
  'rounded-lg border border-teal-500/60 px-3 py-1.5 text-sm font-medium text-teal-300 hover:bg-teal-500/10 disabled:opacity-40';
const sectionClass = 'mb-6 rounded-xl border border-panel-border bg-panel p-4';

function Fields({ fields, values, onChange }: {
  fields: OpsField[]; values: Record<string, string>;
  onChange: (name: string, value: string) => void;
}) {
  return (
    <div className="flex flex-wrap gap-2">
      {fields.map((field) => (
        <label key={field.name} className="flex flex-col gap-1 text-xs text-slate-400">
          {field.label}{field.required ? ' *' : ''}
          {field.type === 'select' ? (
            <select className={inputClass} value={values[field.name] ?? ''}
              onChange={(e) => onChange(field.name, e.target.value)}>
              <option value="">Select…</option>
              {(field.options ?? []).map((o) => <option key={o} value={o}>{o}</option>)}
            </select>
          ) : (
            <input className={inputClass}
              type={field.type === 'number' ? 'number' : field.type === 'date' ? 'date' : 'text'}
              value={values[field.name] ?? ''} placeholder={field.placeholder}
              onChange={(e) => onChange(field.name, e.target.value)} />
          )}
        </label>
      ))}
    </div>
  );
}

function Section({ area, section, permissions }: {
  area: OpsArea; section: OpsSection; permissions: string[];
}) {
  const [rows, setRows] = useState<Record<string, unknown>[] | null>(null);
  const [state, setState] = useState<string | null>(null);
  const [message, setMessage] = useState<string | null>(null);
  const [lookup, setLookup] = useState<Record<string, string>>({});
  const [openAction, setOpenAction] = useState<string | null>(null);
  const [actionValues, setActionValues] = useState<Record<string, string>>({});
  const [pending, startTransition] = useTransition();
  const [draft, setDraft, clearDraft, restored] =
    useFormDraft<Record<string, string>>(`ops:${area}:${section.id}`, {});

  const load = useCallback((lk: Record<string, string>) => {
    startTransition(async () => {
      const result = await opsLoadAction(area, section.id, lk);
      if (result.ok) {
        setRows(rowsOf(result.data));
        setState(null);
      } else {
        setRows(null);
        setState(result.kind === 'forbidden'
          ? `No permission (${section.permission}) — ask an owner/manager.`
          : result.kind === 'unreachable'
            ? 'Backend unreachable — no figures shown rather than demo numbers.'
            : result.error ?? 'Could not load.');
      }
    });
  }, [area, section.id, section.permission]);

  useEffect(() => {
    if (!section.lookupFields?.length) load({});
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [section.id]);

  if (!canUse(permissions, section.permission)) {
    return (
      <section className={sectionClass} aria-label={section.title}>
        <h2 className="mb-1 text-base font-semibold text-ink-strong">{section.title}</h2>
        <p role="status" className="text-sm text-slate-400">
          Needs {section.permission} — hidden actions stay enforced by the service too.
        </p>
      </section>
    );
  }

  const run = (fn: () => Promise<{ ok: boolean; error?: string; note?: string; data: unknown }>,
    after?: () => void) => {
    startTransition(async () => {
      const result = await fn();
      setMessage(result.ok ? (result.note ?? 'Done.') : (result.error ?? 'Failed.'));
      if (result.ok) { after?.(); load(lookup); }
      else if (result.data && typeof result.data === 'object') {
        // e.g. gift-card validate / segment members answer in place.
        setRows(rowsOf(result.data));
      }
    });
  };

  const columns = rows ? columnsOf(rows) : [];
  return (
    <section className={sectionClass} aria-label={section.title}>
      <h2 className="mb-1 text-base font-semibold text-ink-strong">{section.title}</h2>
      <p className="mb-3 text-sm text-slate-400">{section.hint}</p>
      {section.note && (
        <p className="mb-3 rounded-lg border border-amber-500 bg-amber-500/10 px-3 py-2 text-sm font-semibold text-amber-300">
          {section.note}
        </p>
      )}
      {message && <p role="status" className="mb-3 text-sm text-teal-300">{message}</p>}
      {section.lookupFields && (
        <div className="mb-3 flex flex-wrap items-end gap-2">
          <Fields fields={section.lookupFields} values={lookup}
            onChange={(n, v) => setLookup((p) => ({ ...p, [n]: v }))} />
          <button type="button" className={btn} disabled={pending}
            onClick={() => load(lookup)}>Load</button>
        </div>
      )}
      {state && <p role="status" className="mb-3 text-sm font-semibold text-amber-300">{state}</p>}
      {rows && rows.length === 0 && (
        <p className="mb-3 text-sm text-slate-400">Nothing here yet — live list is empty.</p>
      )}
      {section.id === 'bins' && rows && rows.length > 0 && (
        <ul className="mb-3 text-sm text-slate-300" aria-label="Bin tree">
          {binTree(rows).map((n) => (
            <li key={n.id} style={{ paddingLeft: `${n.depth * 1.25}rem` }}>
              <span className="text-teal-300">{n.kind}</span> {n.code}
            </li>
          ))}
        </ul>
      )}
      {rows && rows.length > 0 && (
        <div className="mb-3 overflow-x-auto">
          <table className="w-full text-left text-sm">
            <thead>
              <tr className="text-slate-400">
                {columns.map((c) => <th key={c} className="px-2 py-1 font-medium">{c}</th>)}
                {(section.actions?.length ?? 0) > 0 && <th className="px-2 py-1">Actions</th>}
              </tr>
            </thead>
            <tbody>
              {rows.slice(0, 50).map((row, i) => (
                <tr key={String(row.id ?? i)} className="border-t border-panel-border align-top">
                  {columns.map((c) => (
                    <td key={c} className="px-2 py-1 text-slate-200">{cellText(row[c])}</td>
                  ))}
                  {(section.actions?.length ?? 0) > 0 && (
                    <td className="px-2 py-1">
                      <div className="flex flex-wrap gap-1">
                        {(section.actions ?? [])
                          .filter((a) => canUse(permissions, a.permission))
                          .map((a) => (
                            <button key={a.id} type="button" className={btn} disabled={pending}
                              onClick={() => {
                                if (a.fields?.length) {
                                  setOpenAction(`${String(row.id ?? i)}:${a.id}`);
                                  setActionValues({});
                                } else if (!a.confirm || window.confirm(a.confirm)) {
                                  run(() => opsRowAction(area, section.id, a.id, row, {}));
                                }
                              }}>
                              {a.label}
                            </button>
                          ))}
                      </div>
                      {(section.actions ?? []).map((a) => (
                        openAction === `${String(row.id ?? i)}:${a.id}` && a.fields ? (
                          <div key={a.id} className="mt-2 flex flex-wrap items-end gap-2">
                            <Fields fields={a.fields} values={actionValues}
                              onChange={(n, v) => setActionValues((p) => ({ ...p, [n]: v }))} />
                            <button type="button" className={btn} disabled={pending}
                              onClick={() => {
                                if (a.confirm && !window.confirm(a.confirm)) return;
                                run(() => opsRowAction(area, section.id, a.id, row, actionValues),
                                  () => setOpenAction(null));
                              }}>
                              {a.label}
                            </button>
                          </div>
                        ) : null
                      ))}
                    </td>
                  )}
                </tr>
              ))}
            </tbody>
          </table>
          {rows.length > 50 && (
            <p className="mt-1 text-xs text-slate-500">Showing first 50 of {rows.length}.</p>
          )}
        </div>
      )}
      {section.create && canUse(permissions, section.create.permission) && (
        <div className="border-t border-panel-border pt-3">
          <h3 className="mb-2 text-sm font-semibold text-ink-strong">
            {section.create.label}
            {restored && <span className="ml-2 text-xs font-normal text-slate-400">(draft restored)</span>}
          </h3>
          <div className="flex flex-wrap items-end gap-2">
            <Fields fields={section.create.fields} values={draft}
              onChange={(n, v) => setDraft((p) => ({ ...p, [n]: v }))} />
            <button type="button" className={btn} disabled={pending}
              onClick={() => run(() => opsCreateAction(area, section.id, draft), clearDraft)}>
              {section.create.label}
            </button>
          </div>
        </div>
      )}
      <button type="button" className={`${btn} mt-3`} disabled={pending}
        onClick={() => load(lookup)}>Refresh</button>
    </section>
  );
}

export default function OperationsPanel({ area, permissions }: {
  area: OpsArea; permissions: string[];
}) {
  return (
    <div>
      {OPS_SECTIONS[area].map((section) => (
        <Section key={section.id} area={area} section={section}
          permissions={permissions} />
      ))}
    </div>
  );
}
