// Slice B server actions: stores/registers/regions/organisation/
// approval-limits, data scopes, approval delegate/cancel. Permission
// checked here and again by Identity on every call.
'use server';
import { revalidatePath } from 'next/cache';
import { getSessionUser } from '@/lib/auth';
import { hasPermission } from '@/lib/session';
import {
  createApprovalLimit, createOrganisation, createRegion, createRegister,
  createStore, updateApprovalLimit, updateOrganisation, updateRegion,
  updateRegister, updateStore,
} from '@/lib/identity-api';
import {
  cancelApproval, delegateApproval, grantDataScope, revokeDataScope,
} from '@/lib/platform-api';

export type MastersResult = { ok: boolean; error?: string; note?: string };
async function require(perm: string): Promise<string | null> {
  const s = await getSessionUser();
  if (!s) return 'Your sign-in has expired — log in again.';
  return hasPermission(s, perm) ? null : `You do not have permission for this step (${perm}).`;
}
function done(r: { ok: boolean; error?: string }, note: string): MastersResult {
  if (r.ok) revalidatePath('/app/admin');
  return { ok: r.ok, error: r.error, note: r.ok ? note : undefined };
}
const bad = (error: string): MastersResult => ({ ok: false, error });
const opt = (v: string) => v.trim() || null;

export async function saveOrganisationAction(input: { id: string; legalName: string; gstin: string; pan: string }): Promise<MastersResult> {
  const d = await require('identity.tenants.manage'); if (d) return bad(d);
  const body = { legalName: opt(input.legalName), gstin: opt(input.gstin)?.toUpperCase() ?? null, pan: opt(input.pan)?.toUpperCase() ?? null };
  return done(input.id ? await updateOrganisation(input.id, body) : await createOrganisation(body), 'Organisation saved.');
}
export async function saveRegionAction(input: { id: string; organisationId: string; code: string; name: string }): Promise<MastersResult> {
  const d = await require('identity.stores.manage'); if (d) return bad(d);
  if (!input.name.trim()) return bad('Give the region a name.');
  if (input.id) return done(await updateRegion(input.id, input.name.trim()), 'Region saved.');
  if (!input.organisationId || !input.code.trim()) return bad('Choose an organisation and give the region a code.');
  return done(await createRegion({ organisationId: input.organisationId, code: input.code.trim().toUpperCase(), name: input.name.trim() }), 'Region created.');
}
export async function saveStoreAction(input: { id: string; regionId: string; code: string; name: string; storeType: string }): Promise<MastersResult> {
  const d = await require('identity.stores.manage'); if (d) return bad(d);
  if (!input.name.trim() || !input.storeType.trim()) return bad('Store name and type are required.');
  const regionId = opt(input.regionId);
  if (input.id) return done(await updateStore(input.id, { name: input.name.trim(), regionId, storeType: input.storeType }), 'Store saved.');
  if (!input.code.trim()) return bad('Give the store a code.');
  return done(await createStore({ regionId, code: input.code.trim().toUpperCase(), name: input.name.trim(), storeType: input.storeType }), 'Store created.');
}
export async function saveRegisterAction(input: { id: string; storeId: string; code: string; name: string; openingCash: string }): Promise<MastersResult> {
  const d = await require('identity.stores.manage'); if (d) return bad(d);
  const openingCash = Number(input.openingCash || '0');
  if (!input.name.trim() || !Number.isFinite(openingCash) || openingCash < 0) return bad('Register name and opening cash (≥ 0) are required.');
  if (input.id) return done(await updateRegister(input.id, { name: input.name.trim(), openingCash }), 'Register saved.');
  if (!input.storeId || !input.code.trim()) return bad('Choose a store and give the register a code.');
  return done(await createRegister({ storeId: input.storeId, code: input.code.trim().toUpperCase(), name: input.name.trim(), openingCash }), 'Register created.');
}
export async function saveApprovalLimitAction(input: { id: string; roleId: string; documentType: string; maxAmount: string; requiresChecker: boolean }): Promise<MastersResult> {
  const d = await require('identity.approval-limits.manage'); if (d) return bad(d);
  const maxAmount = input.maxAmount.trim() === '' ? null : Number(input.maxAmount);
  if (maxAmount !== null && (!Number.isFinite(maxAmount) || maxAmount < 0)) return bad('Max amount must be ≥ 0 or empty (unlimited).');
  if (input.id) return done(await updateApprovalLimit(input.id, { maxAmount, requiresChecker: input.requiresChecker }), 'Approval limit saved.');
  if (!input.roleId || !input.documentType.trim()) return bad('Choose a role and document type.');
  return done(await createApprovalLimit({ roleId: input.roleId, documentType: input.documentType.trim().toUpperCase(), maxAmount, requiresChecker: input.requiresChecker }), 'Approval limit created.');
}
export async function grantScopeAction(input: { userId: string; scopeType: string; scopeId: string }): Promise<MastersResult> {
  const d = await require('platform.config.manage'); if (d) return bad(d);
  if (!input.userId || !input.scopeType.trim() || !input.scopeId.trim()) return bad('User, scope type and scope id are required.');
  return done(await grantDataScope({ userId: input.userId, scopeType: input.scopeType.trim().toUpperCase(), scopeId: input.scopeId.trim() }), 'Data scope granted.');
}
export async function revokeScopeAction(id: string): Promise<MastersResult> {
  const d = await require('platform.config.manage'); if (d) return bad(d);
  return done(await revokeDataScope(id), 'Data scope revoked.');
}
export async function delegateApprovalAction(id: string, toUserId: string): Promise<MastersResult> {
  const d = await require('platform.approval.act'); if (d) return bad(d);
  if (!toUserId) return bad('Choose who to delegate to.');
  return done(await delegateApproval(id, toUserId), 'Approval delegated.');
}
export async function cancelApprovalAction(id: string): Promise<MastersResult> {
  const d = await require('platform.config.read'); if (d) return bad(d);
  return done(await cancelApproval(id), 'Approval request cancelled.');
}
