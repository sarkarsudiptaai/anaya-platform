// Slice B onboarding server actions: business details + checklist
// persist server-side in platform settings (see lib/platform-api).
// Write needs platform.config.manage; honest errors, no demo masking.
'use server';
import { revalidatePath } from 'next/cache';
import { getSessionUser } from '@/lib/auth';
import { hasPermission } from '@/lib/session';
import {
  saveBusinessDetails, saveChecklist, type BusinessDetails,
} from '@/lib/platform-api';

export type OnboardingResult = { ok: boolean; error?: string; note?: string };

async function requireManage(): Promise<string | null> {
  const s = await getSessionUser();
  if (!s) return 'Sign in first — business details are saved against your shop on the server.';
  return hasPermission(s, 'platform.config.manage')
    ? null
    : 'You do not have permission to save setup (platform.config.manage).';
}

export async function saveBusinessDetailsAction(
  input: BusinessDetails,
): Promise<OnboardingResult> {
  const denied = await requireManage();
  if (denied) return { ok: false, error: denied };
  if (!input.legalName.trim()) return { ok: false, error: 'Give the legal business name.' };
  const gstin = input.gstin.trim().toUpperCase();
  if (gstin && !/^[0-9]{2}[A-Z]{5}[0-9]{4}[A-Z][0-9A-Z]Z[0-9A-Z]$/.test(gstin))
    return { ok: false, error: 'That GSTIN does not look right — check it and try again.' };
  const pan = input.pan.trim().toUpperCase();
  if (pan && !/^[A-Z]{5}[0-9]{4}[A-Z]$/.test(pan))
    return { ok: false, error: 'That PAN does not look right — check it and try again.' };
  const r = await saveBusinessDetails({
    legalName: input.legalName.trim(), gstin, pan,
    address: input.address.trim(), city: input.city.trim(), state: input.state.trim(),
  });
  if (!r.ok) return { ok: false, error: r.error ?? 'Business details were not saved.' };
  revalidatePath('/app/onboarding');
  revalidatePath('/business-details');
  return { ok: true, note: 'Business details saved on the server.' };
}

export async function saveChecklistAction(done: string[]): Promise<OnboardingResult> {
  const denied = await requireManage();
  if (denied) return { ok: false, error: denied };
  const r = await saveChecklist(done);
  if (!r.ok) return { ok: false, error: r.error ?? 'Checklist was not saved.' };
  revalidatePath('/app/onboarding');
  return { ok: true, note: 'Checklist saved on the server.' };
}
