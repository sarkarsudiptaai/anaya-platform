'use client';

// DPDP readiness centre: privacy profile/notice, retention, rights &
// grievance register, breach register, processor register, readiness
// checklist. Tooling for the tenant as Data Fiduciary — not legal
// advice, not a certification. Customer-level export/erase/consent
// live on Customers; this screen governs policy + registers.
import { useState, useTransition } from 'react';

import {
  isOverdue, readinessChecklist, readinessScore, RIGHTS_STATUSES,
  RIGHTS_TYPES, type BreachRecord, type DpdpProfile,
  type ProcessorRecord, type RightsRequest, type RightsStatus,
  type RightsType,
} from '@/lib/dpdp-shared';
import {
  addBreachAction, addProcessorAction, addRightsAction,
  saveProfileAction, updateBreachAction, updateRightsAction,
  type DpdpResult,
} from './actions';

const input = 'min-h-[44px] rounded-lg border border-[#2a3a5c] bg-[#0b1220] px-3 py-2 text-white placeholder:text-slate-500';
const btn = 'min-h-[44px] rounded-lg bg-teal-600 px-4 py-2 font-medium text-white disabled:opacity-50';
const sec = 'mb-6 rounded-xl border border-panel-border bg-panel p-4';
const head = 'mb-2 text-base font-semibold text-ink-strong';

export default function PrivacyClient({ profile, rights, breaches, processors, canWrite, today }: {
  profile: DpdpProfile; rights: RightsRequest[]; breaches: BreachRecord[];
  processors: ProcessorRecord[]; canWrite: boolean; today: string;
}) {
  const [p, setP] = useState(profile);
  const [msg, setMsg] = useState<string | null>(null);
  const [err, setErr] = useState<string | null>(null);
  const [pending, start] = useTransition();
  const [rightsForm, setRightsForm] = useState<{ type: RightsType; principalRef: string; channel: string }>(
    { type: 'ACCESS', principalRef: '', channel: 'in-store' });
  const [breachForm, setBreachForm] = useState({ summary: '', dataCategories: '', principalsAffected: 0 });
  const [procForm, setProcForm] = useState({ name: '', purpose: '', dataCategories: '', contractRef: '', subProcessors: '' });

  const run = (fn: () => Promise<DpdpResult>, okMsg: string) => {
    setMsg(null); setErr(null);
    start(async () => {
      const r = await fn();
      if (r.ok) setMsg(okMsg); else setErr(r.error ?? 'Failed.');
    });
  };

  const items = readinessChecklist(p, processors);
  const field = (label: string, key: keyof DpdpProfile, ph = '') => (
    <label className="flex flex-col gap-1 text-sm">{label}
      <input aria-label={label} value={String(p[key])} placeholder={ph} className={input}
        disabled={!canWrite}
        onChange={(e) => setP({ ...p, [key]: e.target.value })} />
    </label>
  );
  const numField = (label: string, key: keyof DpdpProfile) => (
    <label className="flex flex-col gap-1 text-sm">{label}
      <input aria-label={label} type="number" min={0} value={Number(p[key])} className={input}
        disabled={!canWrite}
        onChange={(e) => setP({ ...p, [key]: Number(e.target.value) })} />
    </label>
  );

  return (
    <div>
      {msg ? <p className="mb-3 rounded-lg border border-teal-500/40 p-3 text-sm">{msg}</p> : null}
      {err ? <p className="mb-3 rounded-lg border border-red-500/40 p-3 text-sm">{err}</p> : null}
      {!canWrite ? <p className="mb-3 text-sm text-slate-400">Read-only — platform.config.manage is needed to change DPDP settings.</p> : null}

      <section className={sec}>
        <h2 className={head}>Readiness checklist — {readinessScore(items)}%</h2>
        <ul className="space-y-1 text-sm">
          {items.map((i) => (
            <li key={i.id}>{i.done ? '✅' : '⬜'} {i.label}
              <span className="text-slate-400"> — {i.hint}</span></li>
          ))}
        </ul>
        <p className="mt-2 text-xs text-slate-400">
          Product tooling only — not legal advice or a DPDP certification.
          Customer consent, privacy export and erasure are on Customers &amp; loyalty.
        </p>
      </section>

      <section className={sec}>
        <h2 className={head}>Privacy profile, notice &amp; retention</h2>
        <div className="grid gap-3 md:grid-cols-2">
          {field('Data Fiduciary (legal entity)', 'fiduciaryName', 'e.g. Anaya Living Pvt Ltd')}
          {field('Grievance contact (published)', 'grievanceContact', 'name · email · phone')}
          {field('DPO contact (if Significant Data Fiduciary)', 'dpoContact')}
          {field('Notice version', 'noticeVersion', 'v1 · 2026-12-30')}
          {field('Notice languages', 'noticeLanguages', 'English, Hindi')}
          {field("Children's data position", 'childrenPolicy', 'Under-18: guardian consent / not collected')}
          {numField('Customer retention (months)', 'retentionCustomerMonths')}
          {numField('Employee retention (months)', 'retentionEmployeeMonths')}
          {numField('Audit retention (months)', 'retentionAuditMonths')}
          {numField('CCTV retention (days)', 'retentionCctvDays')}
        </div>
        <label className="mt-3 flex flex-col gap-1 text-sm">Purposes (one per line, plain language)
          <textarea aria-label="Purposes" value={p.purposes} rows={4} className={input} disabled={!canWrite}
            placeholder={'Billing and tax invoices\nLoyalty points\nHome delivery\nMarketing offers (only with consent)'}
            onChange={(e) => setP({ ...p, purposes: e.target.value })} />
        </label>
        <label className="mt-3 flex flex-col gap-1 text-sm">Privacy notice text (shown to customers)
          <textarea aria-label="Privacy notice text" value={p.noticeText} rows={6} className={input} disabled={!canWrite}
            placeholder="What data we collect, why, how long we keep it, your rights, and how to reach our grievance contact…"
            onChange={(e) => setP({ ...p, noticeText: e.target.value })} />
        </label>
        {canWrite ? (
          <button type="button" className={`${btn} mt-3`} disabled={pending}
            onClick={() => run(() => saveProfileAction(p), 'Privacy profile saved.')}>
            Save profile
          </button>
        ) : null}
      </section>

      <section className={sec}>
        <h2 className={head}>Data-principal rights &amp; grievances</h2>
        {canWrite ? (
          <div className="mb-3 flex flex-wrap gap-2">
            <select aria-label="Request type" value={rightsForm.type} className={input}
              onChange={(e) => setRightsForm({ ...rightsForm, type: e.target.value as RightsType })}>
              {RIGHTS_TYPES.map((t) => <option key={t} value={t}>{t}</option>)}
            </select>
            <input aria-label="Principal reference" value={rightsForm.principalRef} className={input}
              placeholder="Phone / email reference"
              onChange={(e) => setRightsForm({ ...rightsForm, principalRef: e.target.value })} />
            <input aria-label="Channel" value={rightsForm.channel} className={input}
              placeholder="Channel (in-store/email/phone)"
              onChange={(e) => setRightsForm({ ...rightsForm, channel: e.target.value })} />
            <button type="button" className={btn} disabled={pending}
              onClick={() => run(() => addRightsAction(rightsForm), 'Request registered — due date set.')}>
              Register request
            </button>
          </div>
        ) : null}
        {rights.length === 0 ? <p className="text-sm text-slate-400">No requests registered.</p> : (
          <ul className="space-y-2 text-sm">
            {rights.map((r) => (
              <li key={r.id} className="flex flex-wrap items-center gap-2">
                <strong>{r.type}</strong> {r.principalRef} · received {r.receivedAt} · due {r.dueAt}
                {isOverdue(r, today) ? <span className="text-red-400">OVERDUE</span> : null}
                {canWrite ? (
                  <select aria-label={`Status ${r.id}`} value={r.status} className={input}
                    onChange={(e) => run(
                      () => updateRightsAction(r.id, e.target.value as RightsStatus, r.outcome),
                      'Request updated.')}>
                    {RIGHTS_STATUSES.map((s) => <option key={s} value={s}>{s}</option>)}
                  </select>
                ) : <span>{r.status}</span>}
                {r.outcome ? <span className="text-slate-400">{r.outcome}</span> : null}
              </li>
            ))}
          </ul>
        )}
      </section>

      <section className={sec}>
        <h2 className={head}>Breach register</h2>
        <p className="mb-2 text-sm text-slate-400">
          Record every personal-data breach, notify the Data Protection Board and
          affected principals without delay, and stamp both notifications here.
        </p>
        {canWrite ? (
          <div className="mb-3 flex flex-wrap gap-2">
            <input aria-label="Breach summary" value={breachForm.summary} className={input}
              placeholder="What happened"
              onChange={(e) => setBreachForm({ ...breachForm, summary: e.target.value })} />
            <input aria-label="Data categories" value={breachForm.dataCategories} className={input}
              placeholder="Data categories (phone, address…)"
              onChange={(e) => setBreachForm({ ...breachForm, dataCategories: e.target.value })} />
            <input aria-label="Principals affected" type="number" min={0}
              value={breachForm.principalsAffected} className={input}
              onChange={(e) => setBreachForm({ ...breachForm, principalsAffected: Number(e.target.value) })} />
            <button type="button" className={btn} disabled={pending}
              onClick={() => run(() => addBreachAction(breachForm), 'Breach recorded.')}>
              Record breach
            </button>
          </div>
        ) : null}
        {breaches.length === 0 ? <p className="text-sm text-slate-400">No breaches recorded.</p> : (
          <ul className="space-y-2 text-sm">
            {breaches.map((b) => (
              <li key={b.id} className="flex flex-wrap items-center gap-2">
                <strong>{b.detectedAt}</strong> {b.summary} · {b.principalsAffected} affected · {b.status}
                <span className="text-slate-400">
                  Board: {b.boardNotifiedAt || 'not yet'} · Principals: {b.principalsNotifiedAt || 'not yet'}
                </span>
                {canWrite && !b.boardNotifiedAt ? (
                  <button type="button" className={btn} disabled={pending}
                    onClick={() => run(() => updateBreachAction(b.id,
                      { boardNotifiedAt: new Date().toISOString().slice(0, 16) }), 'Board notification stamped.')}>
                    Stamp Board notified
                  </button>
                ) : null}
                {canWrite && !b.principalsNotifiedAt ? (
                  <button type="button" className={btn} disabled={pending}
                    onClick={() => run(() => updateBreachAction(b.id,
                      { principalsNotifiedAt: new Date().toISOString().slice(0, 16) }), 'Principal notification stamped.')}>
                    Stamp principals notified
                  </button>
                ) : null}
              </li>
            ))}
          </ul>
        )}
      </section>

      <section className={sec}>
        <h2 className={head}>Data processors</h2>
        {canWrite ? (
          <div className="mb-3 flex flex-wrap gap-2">
            {(['name', 'purpose', 'dataCategories', 'contractRef', 'subProcessors'] as const).map((k) => (
              <input key={k} aria-label={k} value={procForm[k]} className={input}
                placeholder={k === 'contractRef' ? 'Contract / DPA reference' : k}
                onChange={(e) => setProcForm({ ...procForm, [k]: e.target.value })} />
            ))}
            <button type="button" className={btn} disabled={pending}
              onClick={() => run(() => addProcessorAction(procForm), 'Processor registered.')}>
              Add processor
            </button>
          </div>
        ) : null}
        {processors.length === 0 ? <p className="text-sm text-slate-400">No processors registered (SMS, payment, cloud, courier…).</p> : (
          <ul className="space-y-1 text-sm">
            {processors.map((x) => (
              <li key={x.id}><strong>{x.name}</strong> · {x.purpose} · {x.dataCategories}
                {' '}· contract {x.contractRef || 'MISSING'}
                {x.subProcessors ? ` · sub: ${x.subProcessors}` : ''} · {x.status}</li>
            ))}
          </ul>
        )}
      </section>
    </div>
  );
}
