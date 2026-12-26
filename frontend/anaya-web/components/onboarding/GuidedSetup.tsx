// Guided setup wizard: one step at a time, like a person guiding you —
// what to do, why, exact fields with example values, deep link to the
// screen, done-check from live data, next step. Progress persists in the
// server onboarding checklist, so refresh/other device resumes in place.
'use client';
import Link from 'next/link';
import { useState } from 'react';
import { SETUP_STEPS } from '@/lib/assistant-knowledge';
import { saveChecklistAction } from './actions';

export type StepCheck = { live: boolean; done: boolean; detail: string };

export default function GuidedSetup({
  initialChecklist, checks, signedIn,
}: {
  initialChecklist: string[];
  checks: Record<string, StepCheck>;
  signedIn: boolean;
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
        <h2 className="text-lg font-semibold text-ink-strong">Guided setup — step by step</h2>
        <p className="text-sm text-muted" role="status">
          {doneCount} of {SETUP_STEPS.length} done · progress saved, resume any time
        </p>
      </div>
      <div className="mt-3 h-2 overflow-hidden rounded-full bg-shell" aria-hidden="true">
        <div className="h-full bg-teal-500 transition-all"
          style={{ width: `${Math.round((doneCount / SETUP_STEPS.length) * 100)}%` }} />
      </div>
      <ol className="mt-4 flex flex-wrap gap-2">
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
      <div className="mt-4 rounded-lg border border-panel-border bg-shell p-4">
        <p className="text-xs font-semibold uppercase tracking-wide text-muted">
          Step {index + 1} of {SETUP_STEPS.length}
        </p>
        <h3 className="mt-1 text-xl font-semibold text-ink-strong">{step.title}</h3>
        <p className="mt-2 text-sm text-ink"><span className="font-medium">Why:</span> {step.why}</p>
        <p className="mt-3 text-sm font-medium text-ink-strong">What to fill</p>
        <ul className="mt-1 list-disc space-y-1 pl-5 text-sm text-ink">
          {step.fields.map((f) => <li key={f}>{f}</li>)}
        </ul>
        <p className="mt-3 rounded-lg border border-panel-border p-3 text-sm text-ink">
          Example: {step.example}
        </p>
        <p className="mt-3 text-sm text-muted">Done when: {step.doneWhen}</p>
        {check ? (
          <p role="status" className={`mt-2 text-sm ${check.live && check.done ? 'text-emerald-300' : 'text-amber-300'}`}>
            {check.live ? check.detail : 'Live check unavailable (sign in / service unreachable) — mark done yourself when finished.'}
          </p>
        ) : null}
        {error ? <p role="alert" className="mt-2 text-sm text-red-300">{error}</p> : null}
        <div className="mt-4 flex flex-wrap gap-2">
          <Link href={step.href}
            className="rounded-lg bg-blue-600 px-4 py-2 font-medium text-white no-underline hover:bg-blue-500">
            Open this screen
          </Link>
          <button type="button" onClick={() => void markDone()}
            className="rounded-lg border border-teal-500/60 px-4 py-2 font-medium text-teal-300">
            Done — next step
          </button>
          <button type="button" disabled={index === 0} onClick={() => setIndex(index - 1)}
            className="rounded-lg border border-panel-border px-4 py-2 text-ink disabled:opacity-40">
            Back
          </button>
          {!signedIn ? <p className="w-full text-xs text-muted">Sign in to save progress on the server.</p> : null}
        </div>
      </div>
    </section>
  );
}
