'use server';
import { revalidatePath } from 'next/cache';
import { getSessionUser } from '@/lib/auth';
import { hasPermission } from '@/lib/session';
import { replayDelivery } from '@/lib/integration-api';

export async function replayDeliveryAction(
  id: string,
): Promise<{ ok: boolean; error?: string }> {
  const s = await getSessionUser();
  if (!s) return { ok: false, error: 'Your sign-in has expired — log in again.' };
  if (!hasPermission(s, 'integration.dispatch'))
    return { ok: false, error: 'You do not have permission to replay deliveries (integration.dispatch).' };
  const r = await replayDelivery(id);
  if (r.ok) revalidatePath('/app/audit');
  return { ok: r.ok, error: r.error };
}
