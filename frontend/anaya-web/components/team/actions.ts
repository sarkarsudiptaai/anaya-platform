// Server actions for Team & roles. Authorization is checked here (the
// session's permissions) and again by Identity on every call — the UI
// gating is never the only guard. Plain-language errors only.
'use server';

import { revalidatePath } from 'next/cache';

import { getSessionUser } from '@/lib/auth';
import {
  assignRole,
  createRole,
  createUser,
  deactivateUser,
  getRolePermissions,
  reactivateUser,
  removeRole,
  setRolePermissions,
  updateUser,
  type IdentityMutation,
} from '@/lib/identity-api';
import { hasPermission } from '@/lib/session';

const TEAM_PATH = '/app/admin/team';

export type TeamActionResult = {
  ok: boolean;
  error?: string;
  note?: string;
  /** Permission ids currently on a role (role-permissions editor). */
  permissionIds?: string[];
};

async function require(permission: string): Promise<string | null> {
  const session = await getSessionUser();
  if (!session) return 'Your sign-in has expired — log in again.';
  if (!hasPermission(session, permission)) {
    return `You do not have permission for this step (${permission}).`;
  }
  return null;
}

function done<T>(
  result: IdentityMutation<T>,
  note?: string,
): TeamActionResult {
  if (result.ok) revalidatePath(TEAM_PATH);
  return { ok: result.ok, error: result.error, note };
}

export async function createUserAction(input: {
  email: string;
  fullName: string;
  phone: string;
  roleIds: string[];
}): Promise<TeamActionResult> {
  const denied = await require('identity.users.manage');
  if (denied) return { ok: false, error: denied };
  const email = input.email.trim();
  if (!email) return { ok: false, error: 'Give the person’s email.' };
  const result = await createUser({
    email,
    fullName: input.fullName.trim() || null,
    phone: input.phone.trim() || null,
    roleIds: input.roleIds,
  });
  return done(
    result,
    result.ok
      ? `${email} added. They sign in with Keycloak using this same email — no password is stored in Anaya.`
      : undefined,
  );
}

export async function updateUserAction(input: {
  id: string;
  fullName: string;
  phone: string;
}): Promise<TeamActionResult> {
  const denied = await require('identity.users.manage');
  if (denied) return { ok: false, error: denied };
  return done(
    await updateUser(input.id, {
      fullName: input.fullName.trim() || null,
      phone: input.phone.trim() || null,
    }),
    'Saved.',
  );
}

export async function deactivateUserAction(
  id: string,
): Promise<TeamActionResult> {
  const denied = await require('identity.users.manage');
  if (denied) return { ok: false, error: denied };
  const session = await getSessionUser();
  if (session?.userId === id) {
    return { ok: false, error: 'You cannot deactivate your own account.' };
  }
  return done(await deactivateUser(id), 'User deactivated.');
}

export async function reactivateUserAction(
  id: string,
): Promise<TeamActionResult> {
  const denied = await require('identity.users.manage');
  if (denied) return { ok: false, error: denied };
  return done(await reactivateUser(id), 'User reactivated.');
}

export async function assignRoleAction(
  userId: string,
  roleId: string,
): Promise<TeamActionResult> {
  const denied = await require('identity.users.manage');
  if (denied) return { ok: false, error: denied };
  if (!roleId) return { ok: false, error: 'Choose a role first.' };
  return done(await assignRole(userId, roleId), 'Role assigned.');
}

export async function removeRoleAction(
  userId: string,
  roleId: string,
): Promise<TeamActionResult> {
  const denied = await require('identity.users.manage');
  if (denied) return { ok: false, error: denied };
  return done(await removeRole(userId, roleId), 'Role removed.');
}

export async function createRoleAction(input: {
  code: string;
  name: string;
  description: string;
}): Promise<TeamActionResult> {
  const denied = await require('identity.roles.manage');
  if (denied) return { ok: false, error: denied };
  const code = input.code.trim().toUpperCase().replace(/\s+/g, '_');
  if (!code || !input.name.trim()) {
    return { ok: false, error: 'Give the role a code and a name.' };
  }
  return done(
    await createRole({
      code,
      name: input.name.trim(),
      description: input.description.trim() || null,
    }),
    `Role ${code} created with no permissions yet — set them below.`,
  );
}

export async function loadRolePermissionsAction(
  roleId: string,
): Promise<TeamActionResult> {
  const denied = await require('identity.roles.manage');
  if (denied) return { ok: false, error: denied };
  const result = await getRolePermissions(roleId);
  if (!result.live || result.data === null) {
    return {
      ok: false,
      error:
        result.kind === 'unreachable'
          ? 'Could not reach the Anaya services.'
          : `Role permissions could not be loaded (status ${result.status}).`,
    };
  }
  return { ok: true, permissionIds: result.data.map((p) => p.id) };
}

export async function setRolePermissionsAction(
  roleId: string,
  permissionIds: string[],
): Promise<TeamActionResult> {
  const denied = await require('identity.roles.manage');
  if (denied) return { ok: false, error: denied };
  return done(
    await setRolePermissions(roleId, permissionIds),
    'Role permissions saved. People with this role pick them up at next sign-in.',
  );
}
