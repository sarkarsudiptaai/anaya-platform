// Team & roles (route /app/admin/team) — Adoption Finding #1: the
// screen that was missing. Users, role assignment, roles and the
// permission catalogue, live from Identity through the Gateway.
// Nav/search entry is gated on identity.users.manage; each leg still
// shows its own honest forbidden/unreachable state (roles need
// identity.roles.manage, permissions identity.permissions.manage).
import { Suspense } from 'react';
import { io } from 'next/cache';

import PageHeader from '@/components/ui/PageHeader';
import TeamClient from '@/components/team/TeamClient';
import { getSessionUser } from '@/lib/auth';
import {
  listPermissions,
  listRoles,
  listUsers,
} from '@/lib/identity-api';
import { hasPermission } from '@/lib/session';

export default function TeamPage({
  searchParams,
}: {
  searchParams: Promise<{ search?: string }>;
}) {
  return (
    <Suspense fallback={<p className="text-sm text-slate-400">Loading team…</p>}>
      <TeamContent searchParams={searchParams} />
    </Suspense>
  );
}

async function TeamContent({
  searchParams,
}: {
  searchParams: Promise<{ search?: string }>;
}) {
  await io();
  const { search = '' } = await searchParams;
  const session = await getSessionUser();
  const [users, roles, permissions] = await Promise.all([
    listUsers(search || undefined),
    listRoles(),
    listPermissions(),
  ]);
  return (
    <div>
      <PageHeader
        eyebrow="Platform"
        title="Team & roles"
        subtitle="Who can sign in, what work each role sees, and the permissions behind every screen."
      />
      <TeamClient
        users={users.data?.items ?? []}
        usersState={{ live: users.live, kind: users.kind, status: users.status }}
        roles={roles.data?.items ?? []}
        rolesState={{ live: roles.live, kind: roles.kind, status: roles.status }}
        permissions={permissions.data ?? []}
        permissionsState={{
          live: permissions.live,
          kind: permissions.kind,
          status: permissions.status,
        }}
        canManageUsers={hasPermission(session, 'identity.users.manage')}
        canManageRoles={hasPermission(session, 'identity.roles.manage')}
        search={search}
        currentUserId={session?.userId ?? ''}
      />
    </div>
  );
}
