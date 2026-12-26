// Server actions for device admin. pos.device.manage is checked here
// and again by POS on every call. The one-time enrolment code travels
// back to the admin's browser exactly once for display — it is never
// logged or stored by the frontend.
'use server';

import { revalidatePath } from 'next/cache';

import { getSessionUser } from '@/lib/auth';
import {
  assignDevicePriceList,
  createDevice,
  reissueEnrolment,
  revokeDevice,
  type CreateDeviceResult,
  type DeviceMutation,
} from '@/lib/devices-api';
import { hasPermission } from '@/lib/session';

export type DeviceActionResult = {
  ok: boolean;
  error?: string;
  note?: string;
  /** One-time enrolment code (create/reissue only) — show once. */
  enrolment?: {
    deviceCode: string;
    deviceName: string;
    code: string;
    expiresAt: string;
  };
};

async function requireManage(): Promise<string | null> {
  const session = await getSessionUser();
  if (!session) return 'Your sign-in has expired — log in again.';
  if (!hasPermission(session, 'pos.device.manage')) {
    return 'You do not have permission for this step (pos.device.manage).';
  }
  return null;
}

function done<T>(result: DeviceMutation<T>, note?: string): DeviceActionResult {
  if (result.ok) revalidatePath('/app/devices');
  return { ok: result.ok, error: result.error, note };
}

function withEnrolment(
  result: DeviceMutation<CreateDeviceResult>,
): DeviceActionResult {
  if (!result.ok || !result.data) return done(result);
  revalidatePath('/app/devices');
  return {
    ok: true,
    enrolment: {
      deviceCode: result.data.device.code,
      deviceName: result.data.device.name,
      code: result.data.enrolmentCode,
      expiresAt: result.data.enrolmentExpiresAt,
    },
  };
}

export async function createDeviceAction(input: {
  storeId: string;
  tillId: string;
  deviceType: string;
  code: string;
  name: string;
  priceListId: string;
}): Promise<DeviceActionResult> {
  const denied = await requireManage();
  if (denied) return { ok: false, error: denied };
  if (!input.storeId) return { ok: false, error: 'Choose a store.' };
  if (!input.code.trim() || !input.name.trim()) {
    return { ok: false, error: 'Give the device a code and a name.' };
  }
  if (input.deviceType !== 'TILL' && input.deviceType !== 'HANDHELD') {
    return { ok: false, error: 'Choose TILL or HANDHELD.' };
  }
  return withEnrolment(
    await createDevice({
      storeId: input.storeId,
      tillId: input.tillId || null,
      deviceType: input.deviceType,
      code: input.code.trim().toUpperCase(),
      name: input.name.trim(),
      priceListId: input.priceListId || null,
    }),
  );
}

export async function revokeDeviceAction(
  id: string,
  reason: string,
): Promise<DeviceActionResult> {
  const denied = await requireManage();
  if (denied) return { ok: false, error: denied };
  return done(
    await revokeDevice(id, reason.trim() || null),
    'Device revoked — its credential no longer works.',
  );
}

export async function reissueEnrolmentAction(
  id: string,
): Promise<DeviceActionResult> {
  const denied = await requireManage();
  if (denied) return { ok: false, error: denied };
  return withEnrolment(await reissueEnrolment(id));
}

export async function assignPriceListAction(
  id: string,
  priceListId: string,
): Promise<DeviceActionResult> {
  const denied = await requireManage();
  if (denied) return { ok: false, error: denied };
  return done(
    await assignDevicePriceList(id, priceListId || null),
    priceListId
      ? 'Price list assigned to the device.'
      : 'Device price-list override cleared — the store price list applies.',
  );
}
