// Slice B onboarding: business-details form + checklist, both persisted
// server-side (platform settings) with a device-local draft so a refresh
// or a failed save never loses typing. Server state wins on load.
'use client';
import Link from 'next/link';
import { useState } from 'react';
import { useRouter } from 'next/navigation';
import { useFormDraft } from '@/lib/draft';
import type { BusinessDetails } from '@/lib/platform-api';
import { saveBusinessDetailsAction, saveChecklistAction } from './actions';

const input = 'w-full rounded-lg border border-[#2a3a5c] bg-[#0b1220] px-3 py-2 text-white placeholder:text-slate-500 focus:border-blue-500 focus:outline-none';
const label = 'mb-1 block text-sm font-medium text-slate-300';

export const ONBOARDING_STEPS = [
  { id: 'tenant', label: 'Create your shop (tenant)', href: '/signup', note: 'Real Identity tenant on trial.' },
  { id: 'signin', label: 'Sign in (email verified by identity provider)', href: '/login', note: 'Keycloak verifies the admin email; no demo code.' },
  { id: 'business', label: 'Business details (legal name, GSTIN, PAN, address)', href: '/app/onboarding', note: 'Saved on the server below — used on bills and tax papers.' },
  { id: 'config', label: 'Business config: flags, numbering, templates', href: '/app/admin', note: 'Industry template seeds defaults.' },
  { id: 'structure', label: 'Organisation, regions, stores, registers', href: '/app/admin', note: 'Shop structure masters in Administration.' },
  { id: 'catalog', label: 'Add goods (catalog or import)', href: '/app/catalog', note: 'Or bulk-import SKUs in Integration.' },
  { id: 'import', label: 'Import masters (dry-run first)', href: '/app/integration', note: 'SKU / price / customer / opening stock.' },
  { id: 'device', label: 'Enrol tills & handhelds', href: '/app/devices', note: 'Device bound to store/till before selling.' },
  { id: 'team', label: 'Add team & assign roles', href: '/app/admin/team', note: 'Team & roles: people, role assignment, permissions.' },
  { id: 'sell', label: 'Open the day & make the first sale', href: '/app/pos/sell', note: 'Server price/tax authority from the first bill.' },
] as const;

const EMPTY: BusinessDetails = { legalName: '', gstin: '', pan: '', address: '', city: '', state: '' };

export function BusinessDetailsForm({
  initial, serverLive, signedIn, continueHref,
}: {
  initial: BusinessDetails | null; serverLive: boolean; signedIn: boolean;
  continueHref?: string;
}) {
  const router = useRouter();
  const [form, setForm, clearDraft, restored] = useFormDraft<BusinessDetails>(
    'onboarding-business', initial ?? EMPTY);
  const [error, setError] = useState<string | null>(null);
  const [note, setNote] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const set = (k: keyof BusinessDetails) => (e: { target: { value: string } }) =>
    setForm({ ...form, [k]: e.target.value });

  async function save() {
    setBusy(true); setError(null); setNote(null);
    try {
      const r = await saveBusinessDetailsAction(form);
      if (!r.ok) { setError(r.error ?? 'Not saved.'); return; }
      setNote(r.note ?? 'Saved on the server.');
      clearDraft();
      router.refresh();
      if (continueHref) router.push(continueHref);
    } catch { setError('Could not reach the Anaya services — your draft is kept on this device.'); }
    finally { setBusy(false); }
  }

  return (
    <div>
      {!serverLive ? (
        <p role="alert" className="mb-4 rounded-lg border border-amber-900 bg-amber-950/60 px-4 py-3 text-sm text-amber-200">
          {signedIn
            ? 'Saved business details could not be loaded from the server (unreachable or no permission) — showing your device draft, not server truth.'
            : 'Sign in to load and save business details on the server. Until then this form keeps a draft on this device only.'}
        </p>
      ) : null}
      {restored ? <p className="mb-3 text-sm text-slate-400">Draft restored from this device — save to store it on the server.</p> : null}
      {error ? <p role="alert" className="mb-3 rounded-lg border border-red-900 bg-red-950/60 px-4 py-3 text-sm text-red-200">{error}</p> : null}
      {note ? <p role="status" className="mb-3 rounded-lg border border-emerald-900 bg-emerald-950/60 px-4 py-3 text-sm text-emerald-200">{note}</p> : null}
      <div className="space-y-4">
        <div><label htmlFor="legalName" className={label}>Legal business name</label>
          <input id="legalName" className={input} value={form.legalName} onChange={set('legalName')} placeholder="e.g. Anaya Living Pvt Ltd" /></div>
        <div><label htmlFor="gstin" className={label}>GSTIN</label>
          <input id="gstin" className={input} value={form.gstin} onChange={set('gstin')} placeholder="GSTIN" /></div>
        <div><label htmlFor="address" className={label}>Shop address</label>
          <input id="address" className={input} value={form.address} onChange={set('address')} placeholder="Street address" /></div>
        <div className="grid grid-cols-2 gap-4">
          <div><label htmlFor="city" className={label}>City</label>
            <input id="city" className={input} value={form.city} onChange={set('city')} placeholder="City" /></div>
          <div><label htmlFor="state" className={label}>State</label>
            <input id="state" className={input} value={form.state} onChange={set('state')} placeholder="State" /></div>
        </div>
        <div><label htmlFor="pan" className={label}>PAN</label>
          <input id="pan" className={input} value={form.pan} onChange={set('pan')} placeholder="PAN" /></div>
      </div>
      <button type="button" disabled={busy} onClick={save}
        className="mt-6 block w-full rounded-lg bg-blue-600 px-4 py-3 text-center font-medium text-white hover:bg-blue-500 disabled:opacity-50">
        {busy ? 'Saving…' : signedIn ? 'Save on server' : 'Save draft & continue'}
      </button>
      {continueHref && signedIn ? (
        <Link href={continueHref} className="mt-3 block text-center text-sm text-teal-300 underline">
          Continue without saving
        </Link>
      ) : null}
    </div>
  );
}

export default function OnboardingClient({
  initialBusiness, initialChecklist, serverLive, signedIn,
}: {
  initialBusiness: BusinessDetails | null; initialChecklist: string[];
  serverLive: boolean; signedIn: boolean;
}) {
  const [done, setDone] = useState<string[]>(initialChecklist);
  const [error, setError] = useState<string | null>(null);
  const [note, setNote] = useState<string | null>(null);

  async function toggle(id: string) {
    const next = done.includes(id) ? done.filter((x) => x !== id) : [...done, id];
    setDone(next); setError(null);
    // Device draft first (survives refresh even if the save fails),
    // then server state — the server copy is what other devices see.
    try { window.localStorage.setItem('anaya-onboarding', JSON.stringify(next)); } catch { /* draft only */ }
    const r = await saveChecklistAction(next);
    if (!r.ok) setError(`${r.error ?? 'Checklist not saved on server.'} Progress is kept on this device.`);
    else setNote(r.note ?? 'Checklist saved on the server.');
  }

  return (
    <div>
      <p className="mt-2 text-sm text-muted" role="status">
        {done.length} of {ONBOARDING_STEPS.length} steps done —{' '}
        {serverLive ? 'progress is saved on the server, resume on any device.'
          : 'server progress could not be loaded; showing device progress.'}
      </p>
      {error ? <p role="alert" className="mt-3 rounded-lg border border-amber-900 bg-amber-950/60 px-4 py-3 text-sm text-amber-200">{error}</p> : null}
      {note ? <p role="status" className="mt-3 text-sm text-emerald-300">{note}</p> : null}
      <ol className="mt-4 space-y-2">
        {ONBOARDING_STEPS.map((step) => (
          <li key={step.id} className="flex flex-wrap items-center gap-3 rounded-lg border border-panel-border bg-panel p-3">
            <input type="checkbox" checked={done.includes(step.id)}
              onChange={() => void toggle(step.id)}
              aria-label={`Mark done: ${step.label}`} className="h-5 w-5" />
            <span className="min-w-0 flex-1">
              <span className={done.includes(step.id) ? 'text-muted line-through' : 'font-medium text-ink-strong'}>{step.label}</span>
              <span className="block text-xs text-muted">{step.note}</span>
            </span>
            <Link href={step.href} className="rounded-lg border border-teal-500/60 px-3 py-2 text-sm text-teal-300 no-underline">Open</Link>
          </li>
        ))}
      </ol>
      <section className="mt-8 rounded-xl border border-panel-border bg-panel p-4" aria-label="Business details">
        <h2 className="mb-3 text-lg font-semibold text-ink-strong">Business details</h2>
        <BusinessDetailsForm initial={initialBusiness} serverLive={serverLive} signedIn={signedIn} />
      </section>
    </div>
  );
}
