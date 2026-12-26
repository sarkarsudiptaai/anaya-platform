// Slice 14 onboarding (S-E11.18): resumable setup checklist. Tenant
// creation is real (Identity via /signup); email verification happens
// at Keycloak sign-in (SSO adapter placeholder — no any-code demo);
// checklist progress persists on this device and each step links to the
// real screen that completes it.
'use client';
import Link from 'next/link';
import { useState } from 'react';

const STEPS = [
  { id: 'tenant', label: 'Create your shop (tenant)', href: '/signup', note: 'Real Identity tenant on trial.' },
  { id: 'signin', label: 'Sign in (email verified by identity provider)', href: '/login', note: 'Keycloak verifies the admin email; no demo code.' },
  { id: 'config', label: 'Business config: flags, numbering, templates', href: '/app/admin', note: 'Industry template seeds defaults.' },
  { id: 'catalog', label: 'Add goods (catalog or import)', href: '/app/catalog', note: 'Or bulk-import SKUs in Integration.' },
  { id: 'import', label: 'Import masters (dry-run first)', href: '/app/integration', note: 'SKU / price / customer / opening stock.' },
  { id: 'device', label: 'Enrol tills & handhelds', href: '/app/devices', note: 'Device bound to store/till before selling.' },
  { id: 'team', label: 'Add team & assign roles', href: '/app/admin/team', note: 'Team & roles: people, role assignment, permissions. Roles gate every screen and action.' },
  { id: 'sell', label: 'Open the day & make the first sale', href: '/app/pos/sell', note: 'Server price/tax authority from the first bill.' },
] as const;

export default function Page() {
  const [done, setDone] = useState<string[]>(() => {
    if (typeof window === 'undefined') return [];
    try {
      const raw = window.localStorage.getItem('anaya-onboarding');
      return raw ? (JSON.parse(raw) as string[]) : [];
    } catch { return []; }
  });
  const toggle = (id: string) => {
    setDone((prev) => {
      const next = prev.includes(id)
        ? prev.filter((x) => x !== id)
        : [...prev, id];
      try { window.localStorage.setItem('anaya-onboarding', JSON.stringify(next)); }
      catch { /* device-local progress only */ }
      return next;
    });
  };
  return (
    <div>
      <h1 className="text-2xl font-semibold text-ink-strong">Set up your shop</h1>
      <p className="mt-2 text-sm text-muted" role="status">
        {done.length} of {STEPS.length} steps done — progress is saved on
        this device, resume any time.
      </p>
      <ol className="mt-4 space-y-2">
        {STEPS.map((step) => (
          <li key={step.id}
            className="flex flex-wrap items-center gap-3 rounded-lg border border-panel-border bg-panel p-3">
            <input
              type="checkbox"
              checked={done.includes(step.id)}
              onChange={() => toggle(step.id)}
              aria-label={`Mark done: ${step.label}`}
              className="h-5 w-5"
            />
            <span className="min-w-0 flex-1">
              <span className={done.includes(step.id)
                ? 'text-muted line-through' : 'font-medium text-ink-strong'}>
                {step.label}
              </span>
              <span className="block text-xs text-muted">{step.note}</span>
            </span>
            <Link href={step.href}
              className="rounded-lg border border-teal-500/60 px-3 py-2 text-sm text-teal-300 no-underline focus-visible:ring-2 focus-visible:ring-teal-400">
              Open
            </Link>
          </li>
        ))}
      </ol>
    </div>
  );
}
