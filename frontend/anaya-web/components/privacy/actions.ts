// Server actions for the DPDP readiness centre. Registers are
// read-modify-write over tenant settings (audited server-side);
// concurrent editors last-write-wins — noted in docs/DPDP_READINESS.md.
'use server';

import { revalidatePath } from 'next/cache';

import {
  getDpdpState, saveBreachRegister, saveDpdpProfile, saveProcessors,
  saveRightsRequests,
} from '@/lib/dpdp-api';
import {
  rightsDueAt, type BreachRecord, type DpdpProfile,
  type ProcessorRecord, type RightsRequest, type RightsStatus,
  type RightsType,
} from '@/lib/dpdp-shared';

export type DpdpResult = { ok: boolean; error?: string };

function done(r: { ok: boolean; error?: string }): DpdpResult {
  if (r.ok) revalidatePath('/app/admin/privacy');
  return { ok: r.ok, error: r.error };
}

export async function saveProfileAction(p: DpdpProfile): Promise<DpdpResult> {
  return done(await saveDpdpProfile(p));
}

export async function addRightsAction(input: {
  type: RightsType; principalRef: string; channel: string;
}): Promise<DpdpResult> {
  if (!input.principalRef.trim())
    return { ok: false, error: 'Principal reference (phone/email) is required.' };
  const state = await getDpdpState();
  if (!state.live) return { ok: false, error: 'Services unreachable — nothing saved.' };
  const now = new Date().toISOString();
  const entry: RightsRequest = {
    id: crypto.randomUUID(), type: input.type,
    principalRef: input.principalRef.trim(), channel: input.channel.trim() || 'in-store',
    receivedAt: now.slice(0, 10), dueAt: rightsDueAt(now),
    status: 'RECEIVED', outcome: '',
  };
  return done(await saveRightsRequests([entry, ...state.rights]));
}

export async function updateRightsAction(
  id: string, status: RightsStatus, outcome: string,
): Promise<DpdpResult> {
  const state = await getDpdpState();
  if (!state.live) return { ok: false, error: 'Services unreachable — nothing saved.' };
  const next = state.rights.map((r) =>
    r.id === id ? { ...r, status, outcome: outcome.trim() } : r);
  return done(await saveRightsRequests(next));
}

export async function addBreachAction(input: {
  summary: string; dataCategories: string; principalsAffected: number;
}): Promise<DpdpResult> {
  if (!input.summary.trim()) return { ok: false, error: 'Breach summary is required.' };
  const state = await getDpdpState();
  if (!state.live) return { ok: false, error: 'Services unreachable — nothing saved.' };
  const entry: BreachRecord = {
    id: crypto.randomUUID(), detectedAt: new Date().toISOString().slice(0, 16),
    summary: input.summary.trim(), dataCategories: input.dataCategories.trim(),
    principalsAffected: Math.max(0, input.principalsAffected || 0),
    boardNotifiedAt: '', principalsNotifiedAt: '', status: 'OPEN',
  };
  return done(await saveBreachRegister([entry, ...state.breaches]));
}

export async function updateBreachAction(
  id: string, patch: Partial<BreachRecord>,
): Promise<DpdpResult> {
  const state = await getDpdpState();
  if (!state.live) return { ok: false, error: 'Services unreachable — nothing saved.' };
  return done(await saveBreachRegister(
    state.breaches.map((b) => (b.id === id ? { ...b, ...patch, id: b.id } : b))));
}

export async function addProcessorAction(input: {
  name: string; purpose: string; dataCategories: string;
  contractRef: string; subProcessors: string;
}): Promise<DpdpResult> {
  if (!input.name.trim()) return { ok: false, error: 'Processor name is required.' };
  const state = await getDpdpState();
  if (!state.live) return { ok: false, error: 'Services unreachable — nothing saved.' };
  const entry: ProcessorRecord = {
    id: crypto.randomUUID(), name: input.name.trim(),
    purpose: input.purpose.trim(), dataCategories: input.dataCategories.trim(),
    contractRef: input.contractRef.trim(),
    subProcessors: input.subProcessors.trim(), status: 'ACTIVE',
  };
  return done(await saveProcessors([entry, ...state.processors]));
}
