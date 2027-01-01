// Guided setup: one short step, form/action first, no scroll hunt.
'use client';
import Link from 'next/link';
import { useState, type ReactNode } from 'react';
import { SETUP_STEPS } from '@/lib/assistant-knowledge';
import { saveChecklistAction } from './actions';

export type StepCheck = { live: boolean; done: boolean; detail: string };

export default function GuidedSetup({
  initialChecklist, checks, signedIn, businessForm,
}: {
  initialChecklist: string[];
  checks: Record<string, StepCheck>;
  signedIn: boolean;
  businessForm?: ReactNode;
}) {
  const isDone = (id: string) =>
    initialChecklist.includes(id) || Boolean(checks[id]?.live && checks[id]?.done);
  const firstOpen = SETUP_STEPS.findIndex((s) => !isDone(s.id));
  const [index, setIndex] = useState(firstOpen === -1 ? SETUP_STEPS.length - 1 : firstOpen);
  const [marked, setMarked] = useState<string[]>(initialChecklist);
  const [error, setError] = useState<string | null>(null);
  const step = SETUP_STEPS[index];
  const check = checks[step.id];
  const doneCount = SETUP_STEPS.filter((s) => marked.includes(s.id)
    || Boolean(checks[s.id]?.live && checks[s.id]?.done)).length;
  const isBusiness = step.id === 'business';

  async function markDone() {
    const next = Array.from(new Set([...marked, step.id]));
    setMarked(next); setError(null);
    try { window.localStorage.setItem('anaya-onboarding', JSON.stringify(next)); } catch { /* draft only */ }
    const r = await saveChecklistAction(next);
    if (!r.ok) setError(`${r.error ?? 'Progress not saved on server.'} Kept on this device.`);
    if (index < SETUP_STEPS.length - 1) setIndex(index + 1);
  }

  return (
    <section aria-label="Guided setup" className="rounded-xl border border-panel-border bg-panel p-4">
      <div className="flex flex-wrap items-center justify-between gap-2">
        <h2 className="text-lg font-semibold text-ink-strong">Step {index + 1} of {SETUP_STEPS.length}: {step.title}</h2>
        <p className="text-sm text-muted" role="status">{doneCount}/{SETUP_STEPS.length} done</p>
      </div>
      <div className="mt-3 h-2 overflow-hidden rounded-full bg-shell" aria-hidden="true">
        <div className="h-full bg-teal-500 transition-all"
          style={{ width: `${Math.round((doneCount / SETUP_STEPS.length) * 100)}%` }} />
      </div>
      <p className="mt-3 text-sm text-ink">{step.why}</p>
      <p className="mt-1 text-xs text-muted">Example: {step.example}</p>
      {check ? (
        <p role="status" className={`mt-2 text-sm ${check.live && check.done ? 'text-emerald-300' : 'text-amber-300'}`}>
          {check.live ? check.detail : 'Live check unavailable — mark done yourself when finished.'}
        </p>
      ) : null}
      {error ? <p role="alert" className="mt-2 text-sm text-red-300">{error}</p> : null}

      {isBusiness && businessForm ? (
        <div className="mt-4 rounded-lg border border-panel-border bg-shell p-4">{businessForm}</div>
      ) : (
        <Link href={step.href}
          className="mt-4 inline-block rounded-lg bg-blue-600 px-5 py-3 font-medium text-white no-underline hover:bg-blue-500">
          Open {step.title} screen
        </Link>
      )}

      <div className="mt-4 flex flex-wrap items-center gap-3">
        <button type="button" onClick={() => void markDone()}
          className="rounded-lg border border-teal-500/60 px-4 py-2 font-medium text-teal-300">
          Done — next step
        </button>
        <button type="button" disabled={index === 0} onClick={() => setIndex(index - 1)}
          className="text-sm text-muted underline disabled:opacity-40">Back</button>
        {!signedIn ? <span className="text-xs text-muted">Sign in to save progress.</span> : null}
      </div>

      <details className="mt-4">
        <summary className="cursor-pointer text-sm text-muted">All steps</summary>
        <ol className="mt-2 flex flex-wrap gap-2">
          {SETUP_STEPS.map((s, i) => {
            const done = marked.includes(s.id) || Boolean(checks[s.id]?.live && checks[s.id]?.done);
            return (
              <li key={s.id}>
                <button type="button" onClick={() => setIndex(i)}
                  aria-current={i === index ? 'step' : undefined}
                  className={`rounded-full border px-3 py-1 text-xs ${i === index
                    ? 'border-teal-400 text-teal-200' : 'border-panel-border text-ink'}`}>
                  {done ? '✓ ' : `${i + 1}. `}{s.title}
                </button>
              </li>
            );
          })}
        </ol>
      </details>
    </section>
  );
}
