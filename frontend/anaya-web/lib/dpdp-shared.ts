// DPDP readiness centre — pure shared logic (no server imports).
// India DPDP Act 2023 product support: notice/purpose, rights requests,
// retention config, breach + processor registers. This is product
// tooling, not legal advice and not a compliance certification; the
// tenant (Data Fiduciary) owns its notice, purposes and decisions.

export type DpdpProfile = {
  fiduciaryName: string;
  grievanceContact: string; // name/email/phone published to data principals
  dpoContact: string; // required only for Significant Data Fiduciaries
  noticeVersion: string;
  noticeLanguages: string; // comma list, e.g. "English, Hindi"
  noticeText: string;
  purposes: string; // one purpose per line, plain language
  childrenPolicy: string; // how under-18 data is handled / avoided
  retentionCustomerMonths: number;
  retentionEmployeeMonths: number;
  retentionAuditMonths: number;
  retentionCctvDays: number;
};

export const EMPTY_DPDP_PROFILE: DpdpProfile = {
  fiduciaryName: '', grievanceContact: '', dpoContact: '',
  noticeVersion: '', noticeLanguages: 'English', noticeText: '',
  purposes: '', childrenPolicy: '',
  retentionCustomerMonths: 0, retentionEmployeeMonths: 0,
  retentionAuditMonths: 0, retentionCctvDays: 0,
};

export const RIGHTS_TYPES = [
  'ACCESS', 'CORRECTION', 'ERASURE', 'CONSENT_WITHDRAWAL',
  'GRIEVANCE', 'NOMINATION',
] as const;
export type RightsType = (typeof RIGHTS_TYPES)[number];

export const RIGHTS_STATUSES = [
  'RECEIVED', 'VERIFYING', 'IN_PROGRESS', 'COMPLETED', 'REJECTED',
] as const;
export type RightsStatus = (typeof RIGHTS_STATUSES)[number];

export type RightsRequest = {
  id: string; type: RightsType; principalRef: string; // phone/email ref, minimised
  channel: string; receivedAt: string; dueAt: string;
  status: RightsStatus; outcome: string;
};

export type BreachRecord = {
  id: string; detectedAt: string; summary: string;
  dataCategories: string; principalsAffected: number;
  boardNotifiedAt: string; principalsNotifiedAt: string; status: string;
};

export type ProcessorRecord = {
  id: string; name: string; purpose: string; dataCategories: string;
  contractRef: string; subProcessors: string; status: string;
};

/** Default response target: 30 days from receipt (tenant-configurable
 *  in practice; DPDP rules prescribe timelines per case — the register
 *  makes the due date visible so nothing silently ages). */
export function rightsDueAt(receivedAtIso: string, days = 30): string {
  const d = new Date(receivedAtIso);
  if (Number.isNaN(d.getTime())) return '';
  d.setDate(d.getDate() + days);
  return d.toISOString().slice(0, 10);
}

export function isOverdue(r: RightsRequest, todayIso: string): boolean {
  return r.status !== 'COMPLETED' && r.status !== 'REJECTED'
    && r.dueAt !== '' && r.dueAt < todayIso;
}

export type ReadinessItem = { id: string; label: string; done: boolean; hint: string };

export function readinessChecklist(
  p: DpdpProfile, processors: ProcessorRecord[],
): ReadinessItem[] {
  const purposes = p.purposes.split('\n').filter((s) => s.trim()).length;
  return [
    { id: 'fiduciary', label: 'Data Fiduciary identified', done: !!p.fiduciaryName.trim(), hint: 'Legal entity name shown in the privacy notice.' },
    { id: 'notice', label: 'Privacy notice published (versioned)', done: !!p.noticeVersion.trim() && p.noticeText.trim().length >= 80, hint: 'Plain-language notice: data collected, purpose, rights, grievance contact.' },
    { id: 'purposes', label: 'Purposes itemised', done: purposes >= 2, hint: 'One purpose per line (billing, loyalty, delivery, marketing…).' },
    { id: 'grievance', label: 'Grievance contact published', done: !!p.grievanceContact.trim(), hint: 'Reachable name/email/phone for data-principal grievances.' },
    { id: 'retention', label: 'Retention periods set', done: p.retentionCustomerMonths > 0 && p.retentionAuditMonths > 0, hint: 'Customer + audit retention in months; erase/anonymise after.' },
    { id: 'children', label: "Children's data position recorded", done: !!p.childrenPolicy.trim(), hint: 'Under-18: verifiable guardian consent or do-not-collect position.' },
    { id: 'processors', label: 'Processor register maintained', done: processors.length > 0 && processors.every((x) => x.contractRef.trim()), hint: 'Every processor with purpose + contract reference.' },
  ];
}

export function readinessScore(items: ReadinessItem[]): number {
  if (items.length === 0) return 0;
  return Math.round((items.filter((i) => i.done).length / items.length) * 100);
}

export function parseJsonArray<T>(raw: string | undefined): T[] {
  try {
    const v = JSON.parse(raw ?? '[]') as unknown;
    return Array.isArray(v) ? (v as T[]) : [];
  } catch { return []; }
}
