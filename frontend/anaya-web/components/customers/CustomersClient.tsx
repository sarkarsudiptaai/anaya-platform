// Customer & loyalty screens (Slice 10 Part B, S-E11.5): search by
// phone/name, profile with points/udhaar/consent, permission-gated
// merge/erase/export, campaigns/coupons basic. Server actions only;
// honest unreachable state comes from the page.
'use client';

import { useState, useTransition } from 'react';
import { useRouter } from 'next/navigation';

import type { Campaign, Coupon, Segment } from '@/lib/customer-api';
import {
  campaignActionsFor, customerActivatable, customerDeactivatable,
  customerEditable, maskPhone, pointsValueRupees, type Customer,
  type CustomerAddress, type LoyaltyTransaction, type TillSummary,
} from '@/lib/customer-shared';
import { sectionErrorMessage, type SectionError } from '@/lib/orders-shared';
import {
  activateCustomerAction, addAddressAction, adjustPointsAction,
  campaignActionAction, consentAction, createCampaignAction,
  createSegmentAction, creditLimitAction, customerSummaryAction,
  deactivateCustomerAction, deleteAddressAction, enrollLoyaltyAction,
  eraseAction, exportAction, mergeAction, quickCreateAction, repayAction,
  setDefaultAddressAction, updateCustomerAction,
} from './actions';

const inputClass =
  'rounded-lg border border-[#2a3a5c] bg-[#0b1220] px-3 py-2 text-white placeholder:text-slate-500 focus:border-blue-500 focus:outline-none';
const btn =
  'rounded-lg border border-teal-500/60 px-3 py-2 text-sm font-medium text-teal-300 hover:bg-teal-500/10 disabled:opacity-40';

export default function CustomersClient({
  customers, customersError, segments, segmentsError, campaigns,
  campaignsError, coupons, couponsError, permissions, search,
}: {
  customers: Customer[];
  customersError: SectionError;
  segments: Segment[];
  segmentsError: SectionError;
  campaigns: Campaign[];
  campaignsError: SectionError;
  coupons: Coupon[];
  couponsError: SectionError;
  permissions: string[];
  search: string;
}) {
  const router = useRouter();
  const [query, setQuery] = useState(search);
  const [summary, setSummary] = useState<TillSummary | null>(null);
  const [addresses, setAddresses] = useState<CustomerAddress[]>([]);
  const [addressesError, setAddressesError] = useState<string | undefined>();
  const [history, setHistory] = useState<LoyaltyTransaction[]>([]);
  const [historyError, setHistoryError] = useState<string | undefined>();
  const [edit, setEdit] = useState({ fullName: '', phone: '', email: '' });
  const [addressForm, setAddressForm] = useState(
    { addressType: 'HOME', address: '', isDefault: false });
  const [adjust, setAdjust] = useState({ points: '', reason: '' });
  const [error, setError] = useState<string | null>(null);
  const [note, setNote] = useState<string | null>(null);
  const [exportJson, setExportJson] = useState<string | null>(null);
  const [phone, setPhone] = useState('');
  const [name, setName] = useState('');
  const [consent, setConsent] = useState(false);
  const [limit, setLimit] = useState('');
  const [repay, setRepay] = useState('');
  const [survivorId, setSurvivorId] = useState('');
  const [approverId, setApproverId] = useState('');
  const [reason, setReason] = useState('');
  const [segmentName, setSegmentName] = useState('');
  const [campaignName, setCampaignName] = useState('');
  const [campaignSegment, setCampaignSegment] = useState('');
  const [campaignValue, setCampaignValue] = useState('');
  const [, startTransition] = useTransition();
  const can = (p: string) => permissions.includes(p);

  function applyProfile(result: Awaited<ReturnType<typeof customerSummaryAction>>) {
    if (!result.ok || !result.summary) {
      setError(result.error ?? 'Could not read profile.');
      return false;
    }
    setSummary(result.summary);
    setAddresses(result.addresses ?? []);
    setAddressesError(result.addressesError);
    setHistory(result.history ?? []);
    setHistoryError(result.historyError);
    setEdit({
      fullName: result.summary.customer.fullName,
      phone: result.summary.customer.phone ?? '',
      email: result.summary.customer.email ?? '',
    });
    return true;
  }

  function run(work: () => Promise<{ ok: boolean; error?: string }>, okNote: string) {
    setError(null); setNote(null);
    startTransition(async () => {
      const result = await work();
      if (!result.ok) setError(result.error ?? 'Something went wrong.');
      else {
        setNote(okNote); router.refresh();
        // Keep an open profile honest after a mutation instead of
        // showing pre-mutation points/status/addresses.
        if (summary) applyProfile(await customerSummaryAction(summary.customer.id));
      }
    });
  }

  function openProfile(customerId: string) {
    setError(null);
    startTransition(async () => {
      applyProfile(await customerSummaryAction(customerId));
    });
  }

  const profile = summary?.customer;
  return (
    <div className="space-y-6">
      {error ? <p role="alert" className="rounded-lg border border-red-500 bg-red-500/10 px-4 py-2 text-sm text-red-200">{error}</p> : null}
      {note ? <p role="status" className="rounded-lg border border-teal-500 bg-teal-500/10 px-4 py-2 text-sm text-teal-200">{note}</p> : null}

      <section>
        <form className="flex flex-wrap gap-2" onSubmit={(e) => {
          e.preventDefault();
          router.push(`/app/customers?search=${encodeURIComponent(query)}`);
        }}>
          <input aria-label="Search by phone, name or code" value={query}
            onChange={(e) => setQuery(e.target.value)}
            placeholder="Search by mobile, name or code" className={`${inputClass} min-w-64 flex-1`} />
          <button type="submit" className={btn}>Search</button>
        </form>
        {customersError ? (
          <p role="status" className="mt-3 text-sm text-amber-300">
            {sectionErrorMessage(customersError, 'customers', 'customer.read')}
          </p>
        ) : customers.length === 0 ? (
          <p className="mt-3 text-sm text-slate-400">No customers found.</p>
        ) : (
          <div className="mt-3 overflow-x-auto">
            <table className="w-full text-left text-sm">
              <thead><tr><th>Name</th><th>Mobile</th><th>Status</th><th>Consent</th><th>Last purchase</th><th /></tr></thead>
              <tbody>
                {customers.map((c) => (
                  <tr key={c.id} className="border-t border-slate-800">
                    <td className="py-2">{c.fullName} <span className="text-slate-500">{c.code}</span></td>
                    <td>{maskPhone(c.phone)}</td>
                    <td>{c.status}{c.mergedIntoCustomerId ? ' (merged)' : ''}</td>
                    <td>{c.marketingConsent ? 'Yes' : 'No'}</td>
                    <td>{c.lastPurchaseAt ? new Date(c.lastPurchaseAt).toLocaleDateString('en-IN') : '—'}</td>
                    <td><button type="button" className={btn} onClick={() => openProfile(c.id)}>Profile</button></td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        )}
      </section>

      {can('customer.quick-create') ? (
        <section className="rounded-lg border border-[#1e293b] p-4">
          <h2 className="mb-2 font-semibold">Quick-create customer</h2>
          <div className="flex flex-wrap items-center gap-2">
            <input aria-label="Mobile" value={phone} onChange={(e) => setPhone(e.target.value)}
              placeholder="10-digit mobile" className={inputClass} />
            <input aria-label="Name" value={name} onChange={(e) => setName(e.target.value)}
              placeholder="Name (optional)" className={inputClass} />
            <label className="flex items-center gap-2 text-sm">
              <input type="checkbox" checked={consent} onChange={(e) => setConsent(e.target.checked)} />
              Marketing consent (offers only — billing/loyalty need no marketing consent; withdraw anytime here)
            </label>
            <button type="button" className={btn}
              onClick={() => run(() => quickCreateAction({ phone, fullName: name, marketingConsent: consent }), 'Customer created.')}>
              Create
            </button>
          </div>
        </section>
      ) : null}

      {profile && summary ? (
        <section className="rounded-lg border border-teal-500/40 p-4">
          <h2 className="font-semibold">{profile.fullName} · {maskPhone(profile.phone)} · {profile.status}</h2>
          <p className="mt-1 text-sm text-slate-300">
            Points <strong>{summary.loyaltyAccount?.pointsBalance ?? 0}</strong>
            {summary.loyaltyAccount
              ? <> ({summary.loyaltyAccount.tier ?? 'no tier'}, worth ₹{pointsValueRupees(summary.loyaltyAccount.pointsBalance, summary.pointValueRupees).toLocaleString('en-IN')}, lifetime {summary.loyaltyAccount.lifetimeEarned})</>
              : ' (not enrolled)'}
            {' · '}
            {summary.creditAccount
              ? <>Udhaar due ₹{summary.creditAccount.balanceDue.toLocaleString('en-IN')} of ₹{summary.creditAccount.creditLimit.toLocaleString('en-IN')} limit</>
              : 'No udhaar account'}
            {' · '}Consent: {profile.marketingConsent ? 'yes' : 'no'}
          </p>
          <div className="mt-3 flex flex-wrap gap-2">
            {can('customer.consent.write') ? (
              <button type="button" className={btn}
                onClick={() => run(() => consentAction(profile.id, !profile.marketingConsent), 'Consent updated.')}>
                {profile.marketingConsent ? 'Withdraw consent' : 'Record consent'}
              </button>
            ) : null}
            {can('customer.privacy.manage') ? (
              <button type="button" className={btn} onClick={() => {
                startTransition(async () => {
                  const r = await exportAction(profile.id);
                  if (r.ok && r.exportJson) setExportJson(r.exportJson);
                  else setError(r.error ?? 'Export failed.');
                });
              }}>Privacy export</button>
            ) : null}
          </div>
          {can('customer.write') && customerEditable(profile.status) ? (
            <div className="mt-3 rounded-lg border border-[#1e293b] p-3">
              <h3 className="text-sm font-semibold">Edit customer</h3>
              <div className="mt-2 flex flex-wrap gap-2">
                <input aria-label="Edit name" value={edit.fullName}
                  onChange={(e) => setEdit({ ...edit, fullName: e.target.value })}
                  placeholder="Full name" className={inputClass} />
                <input aria-label="Edit mobile" value={edit.phone}
                  onChange={(e) => setEdit({ ...edit, phone: e.target.value })}
                  placeholder="10-digit mobile (identity key)" className={inputClass} />
                <input aria-label="Edit email" value={edit.email}
                  onChange={(e) => setEdit({ ...edit, email: e.target.value })}
                  placeholder="Email (optional)" className={inputClass} />
                <button type="button" className={btn}
                  onClick={() => run(() => updateCustomerAction(profile.id, {
                    ...edit, identityKeyType: profile.identityKeyType,
                  }), 'Customer updated.')}>Save changes</button>
                {customerActivatable(profile.status) ? (
                  <button type="button" className={btn}
                    onClick={() => run(() => activateCustomerAction(profile.id),
                      'Customer activated.')}>Activate</button>
                ) : null}
                {customerDeactivatable(profile.status) ? (
                  <button type="button" className={btn}
                    onClick={() => run(() => deactivateCustomerAction(profile.id),
                      'Customer deactivated.')}>Deactivate</button>
                ) : null}
              </div>
            </div>
          ) : null}
          <div className="mt-3 rounded-lg border border-[#1e293b] p-3">
            <h3 className="text-sm font-semibold">Addresses</h3>
            {addressesError ? (
              <p role="status" className="mt-1 text-sm text-amber-300">{addressesError}</p>
            ) : addresses.length === 0 ? (
              <p className="mt-1 text-sm text-slate-400">No addresses on record.</p>
            ) : (
              <ul className="mt-1 space-y-1 text-sm">
                {addresses.map((a) => (
                  <li key={a.id} className="flex flex-wrap items-center gap-2">
                    <span>{a.addressType} · {a.address}{a.isDefault ? ' · default' : ''}</span>
                    {can('customer.write') && !a.isDefault ? (
                      <button type="button" className={btn}
                        onClick={() => run(() => setDefaultAddressAction(a.id),
                          'Default address set.')}>Set default</button>
                    ) : null}
                    {can('customer.write') ? (
                      <button type="button" className={btn}
                        onClick={() => run(() => deleteAddressAction(a.id),
                          'Address deleted.')}>Delete</button>
                    ) : null}
                  </li>
                ))}
              </ul>
            )}
            {can('customer.write') && customerEditable(profile.status) ? (
              <div className="mt-2 flex flex-wrap items-center gap-2">
                <select aria-label="Address type" value={addressForm.addressType}
                  onChange={(e) => setAddressForm(
                    { ...addressForm, addressType: e.target.value })}
                  className={inputClass}>
                  {['HOME', 'WORK', 'OTHER'].map((t) => (
                    <option key={t} value={t}>{t}</option>
                  ))}
                </select>
                <input aria-label="Address" value={addressForm.address}
                  onChange={(e) => setAddressForm(
                    { ...addressForm, address: e.target.value })}
                  placeholder="Address" className={`${inputClass} min-w-72 flex-1`} />
                <label className="flex items-center gap-2 text-sm">
                  <input type="checkbox" checked={addressForm.isDefault}
                    onChange={(e) => setAddressForm(
                      { ...addressForm, isDefault: e.target.checked })} />
                  Default
                </label>
                <button type="button" className={btn}
                  onClick={() => run(() => addAddressAction(profile.id, addressForm),
                    'Address added.')}>Add address</button>
              </div>
            ) : null}
          </div>
          <div className="mt-3 rounded-lg border border-[#1e293b] p-3">
            <h3 className="text-sm font-semibold">Loyalty</h3>
            {!summary.loyaltyAccount ? (
              can('customer.write') && profile.status === 'ACTIVE' ? (
                <button type="button" className={`${btn} mt-2`}
                  onClick={() => run(() => enrollLoyaltyAction(profile.id),
                    'Enrolled in loyalty.')}>Enrol in loyalty</button>
              ) : (
                <p className="mt-1 text-sm text-slate-400">
                  Not enrolled{profile.status !== 'ACTIVE'
                    ? ' — only an ACTIVE customer can enrol' : ''}.
                </p>
              )
            ) : (
              <>
                {can('customer.loyalty.adjust') && profile.status === 'ACTIVE' ? (
                  <div className="mt-2 flex flex-wrap gap-2">
                    <input aria-label="Adjust points" type="number" step="1"
                      value={adjust.points}
                      onChange={(e) => setAdjust({ ...adjust, points: e.target.value })}
                      placeholder="Points (+/-)" className={inputClass} />
                    <input aria-label="Adjust reason" value={adjust.reason}
                      onChange={(e) => setAdjust({ ...adjust, reason: e.target.value })}
                      placeholder="Reason (required)" className={inputClass} />
                    <button type="button" className={btn}
                      onClick={() => run(() => adjustPointsAction(
                        summary.loyaltyAccount!.id, Number(adjust.points),
                        adjust.reason), 'Points adjusted.')}>Adjust points</button>
                  </div>
                ) : null}
                {historyError ? (
                  <p role="status" className="mt-2 text-sm text-amber-300">{historyError}</p>
                ) : history.length === 0 ? (
                  <p className="mt-2 text-sm text-slate-400">No loyalty transactions yet.</p>
                ) : (
                  <ul className="mt-2 space-y-1 text-sm">
                    {history.map((t) => (
                      <li key={t.id}>
                        {new Date(t.createdAt).toLocaleDateString('en-IN')} · {t.txnType}
                        {' · '}{t.pointsDelta > 0 ? '+' : ''}{t.pointsDelta} pts
                        {t.balanceAfter !== null ? ` · balance ${t.balanceAfter}` : ''}
                        {t.reason ? ` · ${t.reason}` : ''}
                      </li>
                    ))}
                  </ul>
                )}
              </>
            )}
          </div>
          {can('customer.credit.manage') || can('customer.credit.transact') ? (
            <div className="mt-3 flex flex-wrap gap-2">
              {can('customer.credit.manage') ? (
                <>
                  <input aria-label="Udhaar limit" type="number" value={limit}
                    onChange={(e) => setLimit(e.target.value)} placeholder="Udhaar limit ₹" className={inputClass} />
                  <button type="button" className={btn}
                    onClick={() => run(() => creditLimitAction(profile.id, Number(limit)), 'Limit saved.')}>
                    Set limit
                  </button>
                </>
              ) : null}
              {can('customer.credit.transact') ? (
                <>
                  <input aria-label="Repay amount" type="number" value={repay}
                    onChange={(e) => setRepay(e.target.value)} placeholder="Repay ₹" className={inputClass} />
                  <button type="button" className={btn}
                    onClick={() => run(() => repayAction(profile.id, Number(repay)), 'Repayment recorded.')}>
                    Record repayment
                  </button>
                </>
              ) : null}
            </div>
          ) : null}
          {can('customer.merge') || can('customer.privacy.manage') ? (
            <div className="mt-4 rounded-lg border border-amber-500/40 p-3">
              <h3 className="text-sm font-semibold text-amber-200">
                Merge / erase — maker-checker: approver must differ from you, reason required.
              </h3>
              <div className="mt-2 flex flex-wrap gap-2">
                <input aria-label="Survivor customer id" value={survivorId}
                  onChange={(e) => setSurvivorId(e.target.value)}
                  placeholder="Survivor customer id (merge)" className={`${inputClass} min-w-72`} />
                <input aria-label="Approver user id" value={approverId}
                  onChange={(e) => setApproverId(e.target.value)}
                  placeholder="Approver user id" className={`${inputClass} min-w-72`} />
                <input aria-label="Reason" value={reason}
                  onChange={(e) => setReason(e.target.value)}
                  placeholder="Reason" className={inputClass} />
                {can('customer.merge') ? (
                  <button type="button" className={btn}
                    onClick={() => run(() => mergeAction(profile.id, survivorId, approverId, reason), 'Merged into survivor.')}>
                    Merge into survivor
                  </button>
                ) : null}
                {can('customer.privacy.manage') ? (
                  <button type="button" className={btn}
                    onClick={() => run(() => eraseAction(profile.id, approverId, reason), 'Customer erased (PII anonymised).')}>
                    Erase (privacy)
                  </button>
                ) : null}
              </div>
            </div>
          ) : null}
          {exportJson ? (
            <pre className="mt-3 max-h-80 overflow-auto rounded-lg bg-black/40 p-3 text-xs">{exportJson}</pre>
          ) : null}
        </section>
      ) : null}

      <section>
        <h2 className="mb-2 font-semibold">Segments, campaigns & coupons</h2>
        <p className="mb-2 text-sm text-slate-400">
          Notifications are a placeholder intent only — nothing is sent.
          One coupon per bill at the till; stacking arrives with the
          Slice 11 pricing engine.
        </p>
        <div className="grid gap-4 lg:grid-cols-3">
          <div>
            <h3 className="text-sm font-semibold">Segments</h3>
            {segmentsError ? (
              <p role="status" className="mt-1 text-sm text-amber-300">
                {sectionErrorMessage(segmentsError, 'segments', 'customer.campaign.manage')}
              </p>
            ) : (
            <ul className="mt-1 space-y-1 text-sm">
              {segments.map((s) => <li key={s.id}>{s.name}{s.minPoints ? ` · ≥${s.minPoints} pts` : ''}</li>)}
              {segments.length === 0 ? <li className="text-slate-400">None yet.</li> : null}
            </ul>)}
            {can('customer.campaign.manage') ? (
              <div className="mt-2 flex gap-2">
                <input aria-label="Segment name" value={segmentName}
                  onChange={(e) => setSegmentName(e.target.value)} placeholder="Segment name" className={inputClass} />
                <button type="button" className={btn}
                  onClick={() => run(() => createSegmentAction(segmentName), 'Segment created.')}>Add</button>
              </div>
            ) : null}
          </div>
          <div>
            <h3 className="text-sm font-semibold">Campaigns</h3>
            {campaignsError ? (
              <p role="status" className="mt-1 text-sm text-amber-300">
                {sectionErrorMessage(campaignsError, 'campaigns', 'customer.campaign.manage')}
              </p>
            ) : (
            <ul className="mt-1 space-y-2 text-sm">
              {campaigns.map((c) => (
                <li key={c.id}>
                  {c.name} · {c.status} · ₹{c.couponValue} off
                  {can('customer.campaign.manage') ? (
                    <span className="ml-2 inline-flex gap-1">
                      {campaignActionsFor(c.status).includes('activate') ? (
                        <button type="button" className={btn} onClick={() => run(() => campaignActionAction(c.id, 'activate'), 'Campaign active.')}>Activate</button>
                      ) : null}
                      {campaignActionsFor(c.status).includes('issue-coupons') ? (
                        <button type="button" className={btn} onClick={() => run(() => campaignActionAction(c.id, 'issue-coupons'), 'Coupons issued to consented members.')}>Issue</button>
                      ) : null}
                      {campaignActionsFor(c.status).includes('end') ? (
                        <button type="button" className={btn} onClick={() => run(() => campaignActionAction(c.id, 'end'), 'Campaign ended.')}>End</button>
                      ) : null}
                    </span>
                  ) : null}
                </li>
              ))}
              {campaigns.length === 0 ? <li className="text-slate-400">None yet.</li> : null}
            </ul>)}
            {can('customer.campaign.manage') ? (
              <div className="mt-2 space-y-2">
                <input aria-label="Campaign name" value={campaignName}
                  onChange={(e) => setCampaignName(e.target.value)} placeholder="Campaign name" className={inputClass} />
                <select aria-label="Campaign segment" value={campaignSegment}
                  onChange={(e) => setCampaignSegment(e.target.value)} className={inputClass}>
                  <option value="">Pick segment</option>
                  {segments.map((s) => <option key={s.id} value={s.id}>{s.name}</option>)}
                </select>
                <input aria-label="Coupon value" type="number" value={campaignValue}
                  onChange={(e) => setCampaignValue(e.target.value)} placeholder="Coupon ₹ off" className={inputClass} />
                <button type="button" className={btn}
                  onClick={() => run(() => createCampaignAction({
                    name: campaignName, segmentId: campaignSegment,
                    couponValue: Number(campaignValue), minBillAmount: 0,
                  }), 'Campaign created.')}>Create campaign</button>
              </div>
            ) : null}
          </div>
          <div>
            <h3 className="text-sm font-semibold">Coupons</h3>
            {couponsError ? (
              <p role="status" className="mt-1 text-sm text-amber-300">
                {sectionErrorMessage(couponsError, 'coupons', 'customer.read')}
              </p>
            ) : (
            <ul className="mt-1 space-y-1 text-sm">
              {coupons.map((c) => (
                <li key={c.id}>{c.code} · {c.status} · ₹{c.value}</li>
              ))}
              {coupons.length === 0 ? <li className="text-slate-400">None issued yet.</li> : null}
            </ul>)}
          </div>
        </div>
      </section>
    </div>
  );
}
