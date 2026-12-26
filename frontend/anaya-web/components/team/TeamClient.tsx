// Team & roles — users, role assignment, roles, permission catalogue.
// Each Identity leg (users/roles/permissions) has its own permission,
// so a forbidden/unreachable leg shows its own honest state while the
// others keep working. No demo people, ever.
'use client';

import { useMemo, useState } from 'react';
import { useRouter } from 'next/navigation';

import type {
  IdentityPermission,
  IdentityRole,
  IdentityUser,
} from '@/lib/identity-api';
import type { GatewayKind } from '@/lib/session';
import {
  assignRoleAction,
  createRoleAction,
  createUserAction,
  deactivateUserAction,
  reactivateUserAction,
  loadRolePermissionsAction,
  removeRoleAction,
  setRolePermissionsAction,
  updateUserAction,
  type TeamActionResult,
} from './actions';

export type SectionState = { live: boolean; kind: GatewayKind; status: number };

const inputClass =
  'min-h-[44px] w-full rounded-lg border border-panel-border bg-panel px-3 py-2 text-sm text-ink focus-visible:ring-2 focus-visible:ring-teal-400';
const buttonClass =
  'min-h-[44px] rounded-lg bg-accent px-4 py-2 text-sm font-bold text-on-accent disabled:opacity-50';
const smallButtonClass =
  'rounded-md border border-panel-border px-2 py-1 text-xs font-semibold text-ink-strong disabled:opacity-50';

function sectionNote(
  label: string,
  permission: string,
  state: SectionState,
): string | null {
  if (state.live) return null;
  if (state.kind === 'unreachable') {
    return `${label} could not be loaded — the server is unreachable. Nothing is shown rather than demo data.`;
  }
  if (state.kind === 'forbidden') {
    return `${label} need the ${permission} permission, which your role does not have.`;
  }
  if (state.kind === 'unauthenticated') {
    return `${label} could not be loaded — your sign-in has expired. Log in again.`;
  }
  return `${label} could not be loaded (status ${state.status}).`;
}

export default function TeamClient({
  users,
  usersState,
  roles,
  rolesState,
  permissions,
  permissionsState,
  canManageUsers,
  canManageRoles,
  search,
  currentUserId,
}: {
  users: IdentityUser[];
  usersState: SectionState;
  roles: IdentityRole[];
  rolesState: SectionState;
  permissions: IdentityPermission[];
  permissionsState: SectionState;
  canManageUsers: boolean;
  canManageRoles: boolean;
  search: string;
  currentUserId: string;
}) {
  const router = useRouter();
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [note, setNote] = useState<string | null>(null);
  const [query, setQuery] = useState(search);
  const [editing, setEditing] = useState<IdentityUser | null>(null);
  const [confirmDeactivate, setConfirmDeactivate] =
    useState<IdentityUser | null>(null);
  const [assignChoice, setAssignChoice] = useState<Record<string, string>>({});
  const [newUserRoles, setNewUserRoles] = useState<string[]>([]);
  const [permQuery, setPermQuery] = useState('');
  const [roleForPerms, setRoleForPerms] = useState('');
  const [rolePermIds, setRolePermIds] = useState<string[] | null>(null);

  const roleByCode = useMemo(
    () => new Map(roles.map((r) => [r.code, r])),
    [roles],
  );
  const visiblePermissions = useMemo(() => {
    const q = permQuery.trim().toLowerCase();
    if (!q) return permissions;
    return permissions.filter(
      (p) =>
        p.code.toLowerCase().includes(q) ||
        p.name.toLowerCase().includes(q) ||
        (p.module ?? '').toLowerCase().includes(q),
    );
  }, [permissions, permQuery]);

  async function run(action: () => Promise<TeamActionResult>): Promise<boolean> {
    setBusy(true);
    setError(null);
    setNote(null);
    try {
      const result = await action();
      if (!result.ok) {
        setError(result.error ?? 'That did not go through — try again.');
        return false;
      }
      if (result.note) setNote(result.note);
      router.refresh();
      return true;
    } catch {
      setError('That did not go through — try again.');
      return false;
    } finally {
      setBusy(false);
    }
  }

  const usersNote = sectionNote('Users', 'identity.users.manage', usersState);
  const rolesNote = sectionNote('Roles', 'identity.roles.manage', rolesState);
  const permsNote = sectionNote(
    'Permissions',
    'identity.permissions.manage',
    permissionsState,
  );

  return (
    <div className="space-y-8">
      {error ? (
        <p role="alert" className="rounded-lg border border-red-900 bg-red-950/60 px-4 py-3 text-sm text-red-200">
          {error}
        </p>
      ) : null}
      {note ? (
        <p role="status" className="rounded-lg border border-emerald-900 bg-emerald-950/60 px-4 py-3 text-sm text-emerald-200">
          {note}
        </p>
      ) : null}

      <section aria-labelledby="team-users">
        <h2 id="team-users" className="text-lg font-semibold text-ink-strong">
          People
        </h2>
        <p className="mt-1 text-sm text-muted">
          Anaya stores no passwords. Add a person with the email they will
          sign in with at Keycloak — their account links on first sign-in,
          and their role decides what they see.
        </p>
        {usersNote ? (
          <p role="alert" className="mt-3 rounded-lg border border-amber-500 bg-amber-500/10 px-4 py-3 text-sm text-amber-200">
            {usersNote}
          </p>
        ) : (
          <>
            <form
              className="mt-3 flex flex-wrap gap-2"
              onSubmit={(e) => {
                e.preventDefault();
                router.push(
                  query.trim()
                    ? `/app/admin/team?search=${encodeURIComponent(query.trim())}`
                    : '/app/admin/team',
                );
              }}
            >
              <label className="min-w-[220px] flex-1 text-sm">
                <span className="sr-only">Search people by name or email</span>
                <input
                  type="search"
                  value={query}
                  onChange={(e) => setQuery(e.target.value)}
                  placeholder="Search by name or email…"
                  className={inputClass}
                />
              </label>
              <button type="submit" className={buttonClass}>Search</button>
            </form>

            {canManageUsers ? (
              <form
                className="mt-4 grid grid-cols-1 gap-3 rounded-lg border border-panel-border bg-panel px-4 py-3 sm:grid-cols-2"
                action={async (form) => {
                  const ok = await run(() =>
                    createUserAction({
                      email: String(form.get('email') ?? ''),
                      fullName: String(form.get('fullName') ?? ''),
                      phone: String(form.get('phone') ?? ''),
                      roleIds: newUserRoles,
                    }),
                  );
                  if (ok) setNewUserRoles([]);
                }}
              >
                <label className="text-sm">
                  Email (their Keycloak sign-in email)
                  <input name="email" type="email" required className={inputClass} placeholder="person@example.com" />
                </label>
                <label className="text-sm">
                  Full name
                  <input name="fullName" className={inputClass} placeholder="e.g. Meera Joshi" />
                </label>
                <label className="text-sm">
                  Phone (optional)
                  <input name="phone" type="tel" className={inputClass} placeholder="98XXXXXXXX" />
                </label>
                <fieldset className="text-sm">
                  <legend>Roles</legend>
                  {rolesState.live && roles.length > 0 ? (
                    <div className="mt-1 flex flex-wrap gap-3">
                      {roles.map((role) => (
                        <label key={role.id} className="flex items-center gap-1.5">
                          <input
                            type="checkbox"
                            checked={newUserRoles.includes(role.id)}
                            onChange={(e) =>
                              setNewUserRoles((prev) =>
                                e.target.checked
                                  ? [...prev, role.id]
                                  : prev.filter((id) => id !== role.id),
                              )
                            }
                            className="h-4 w-4"
                          />
                          {role.name}
                        </label>
                      ))}
                    </div>
                  ) : (
                    <p className="mt-1 text-muted">
                      Roles could not be loaded — add the person now and
                      assign a role once roles are visible.
                    </p>
                  )}
                </fieldset>
                <div className="sm:col-span-2">
                  <button type="submit" disabled={busy} className={buttonClass}>
                    Add person
                  </button>
                </div>
              </form>
            ) : null}

            {editing ? (
              <form
                className="mt-4 grid grid-cols-1 gap-3 rounded-lg border border-panel-border bg-panel px-4 py-3 sm:grid-cols-2"
                action={async (form) => {
                  const ok = await run(() =>
                    updateUserAction({
                      id: editing.id,
                      fullName: String(form.get('fullName') ?? ''),
                      phone: String(form.get('phone') ?? ''),
                    }),
                  );
                  if (ok) setEditing(null);
                }}
              >
                <p className="text-sm sm:col-span-2">
                  Editing <strong>{editing.email}</strong> — email never changes.
                </p>
                <label className="text-sm">
                  Full name
                  <input name="fullName" defaultValue={editing.fullName ?? ''} className={inputClass} />
                </label>
                <label className="text-sm">
                  Phone
                  <input name="phone" type="tel" defaultValue={editing.phone ?? ''} className={inputClass} />
                </label>
                <div className="flex gap-2 sm:col-span-2">
                  <button type="submit" disabled={busy} className={buttonClass}>Save</button>
                  <button type="button" onClick={() => setEditing(null)} className={smallButtonClass}>
                    Cancel
                  </button>
                </div>
              </form>
            ) : null}

            <div className="mt-4 overflow-x-auto rounded-lg border border-panel-border bg-panel">
              <table className="w-full text-left text-sm">
                <thead>
                  <tr className="border-b border-panel-border text-muted">
                    <th className="px-4 py-2 font-semibold">Person</th>
                    <th className="px-4 py-2 font-semibold">Status</th>
                    <th className="px-4 py-2 font-semibold">Roles</th>
                    {canManageUsers ? (
                      <th className="px-4 py-2 font-semibold">Actions</th>
                    ) : null}
                  </tr>
                </thead>
                <tbody>
                  {users.map((user) => (
                    <tr key={user.id} className="border-b border-panel-border last:border-0">
                      <td className="px-4 py-2">
                        <div className="font-semibold text-ink-strong">
                          {user.fullName || user.email}
                          {user.id === currentUserId ? ' (you)' : ''}
                        </div>
                        <div className="text-xs text-muted">
                          {user.email}
                          {user.phone ? ` · ${user.phone}` : ''}
                        </div>
                      </td>
                      <td className="px-4 py-2">{user.status}</td>
                      <td className="px-4 py-2">
                        <div className="flex flex-wrap items-center gap-1.5">
                          {user.roles.length === 0 ? (
                            <span className="text-muted">No role yet</span>
                          ) : (
                            user.roles.map((code) => {
                              const role = roleByCode.get(code);
                              return (
                                <span
                                  key={code}
                                  className="inline-flex items-center gap-1 rounded-full border border-panel-border px-2 py-0.5 text-xs"
                                >
                                  {role?.name ?? code}
                                  {canManageUsers && role ? (
                                    <button
                                      type="button"
                                      disabled={busy}
                                      aria-label={`Remove ${role.name} from ${user.email}`}
                                      onClick={() =>
                                        run(() => removeRoleAction(user.id, role.id))
                                      }
                                      className="font-bold text-muted hover:text-ink-strong"
                                    >
                                      ×
                                    </button>
                                  ) : null}
                                </span>
                              );
                            })
                          )}
                        </div>
                        {canManageUsers && rolesState.live ? (
                          <div className="mt-2 flex flex-wrap gap-2">
                            <label className="text-xs">
                              <span className="sr-only">Role to assign to {user.email}</span>
                              <select
                                value={assignChoice[user.id] ?? ''}
                                onChange={(e) =>
                                  setAssignChoice((prev) => ({
                                    ...prev,
                                    [user.id]: e.target.value,
                                  }))
                                }
                                className="min-h-[36px] rounded-md border border-panel-border bg-panel px-2 py-1 text-sm text-ink"
                              >
                                <option value="">Assign role…</option>
                                {roles
                                  .filter((r) => !user.roles.includes(r.code))
                                  .map((r) => (
                                    <option key={r.id} value={r.id}>{r.name}</option>
                                  ))}
                              </select>
                            </label>
                            <button
                              type="button"
                              disabled={busy || !assignChoice[user.id]}
                              onClick={() =>
                                run(() =>
                                  assignRoleAction(user.id, assignChoice[user.id] ?? ''),
                                )
                              }
                              className={smallButtonClass}
                            >
                              Assign
                            </button>
                          </div>
                        ) : null}
                      </td>
                      {canManageUsers ? (
                        <td className="px-4 py-2">
                          <div className="flex flex-wrap gap-2">
                            <button
                              type="button"
                              disabled={busy}
                              onClick={() => setEditing(user)}
                              className={smallButtonClass}
                            >
                              Edit
                            </button>
                            {user.status === 'ACTIVE' && user.id !== currentUserId ? (
                              confirmDeactivate?.id === user.id ? (
                                <>
                                  <button
                                    type="button"
                                    disabled={busy}
                                    onClick={async () => {
                                      const ok = await run(() =>
                                        deactivateUserAction(user.id),
                                      );
                                      if (ok) setConfirmDeactivate(null);
                                    }}
                                    className={smallButtonClass}
                                  >
                                    Confirm deactivate
                                  </button>
                                  <button
                                    type="button"
                                    onClick={() => setConfirmDeactivate(null)}
                                    className={smallButtonClass}
                                  >
                                    Keep
                                  </button>
                                </>
                              ) : (
                                <button
                                  type="button"
                                  disabled={busy}
                                  onClick={() => setConfirmDeactivate(user)}
                                  className={smallButtonClass}
                                >
                                  Deactivate
                                </button>
                              )
                            ) : null}
                            {user.status !== 'ACTIVE' ? (
                              <button
                                type="button"
                                disabled={busy}
                                onClick={() => run(() => reactivateUserAction(user.id))}
                                className={smallButtonClass}
                              >
                                Reactivate
                              </button>
                            ) : null}
                          </div>
                        </td>
                      ) : null}
                    </tr>
                  ))}
                </tbody>
              </table>
              {users.length === 0 ? (
                <p className="px-4 py-4 text-sm text-muted">
                  {search
                    ? `No person matches “${search}”.`
                    : 'No people yet — add the first person above.'}
                </p>
              ) : null}
            </div>
          </>
        )}
      </section>

      <section aria-labelledby="team-roles">
        <h2 id="team-roles" className="text-lg font-semibold text-ink-strong">
          Roles
        </h2>
        {rolesNote ? (
          <p role="alert" className="mt-3 rounded-lg border border-amber-500 bg-amber-500/10 px-4 py-3 text-sm text-amber-200">
            {rolesNote}
          </p>
        ) : (
          <>
            <ul className="mt-3 grid gap-2 sm:grid-cols-2">
              {roles.map((role) => (
                <li key={role.id} className="rounded-lg border border-panel-border bg-panel p-3">
                  <span className="font-medium text-ink-strong">{role.name}</span>
                  <span className="ml-2 text-xs text-muted">{role.code}</span>
                  {role.description ? (
                    <span className="block text-sm text-muted">{role.description}</span>
                  ) : null}
                </li>
              ))}
            </ul>
            {roles.length === 0 ? (
              <p className="mt-3 text-sm text-muted">No roles yet.</p>
            ) : null}
            {canManageRoles ? (
              <form
                className="mt-4 grid grid-cols-1 gap-3 rounded-lg border border-panel-border bg-panel px-4 py-3 sm:grid-cols-2"
                action={async (form) => {
                  await run(() =>
                    createRoleAction({
                      code: String(form.get('code') ?? ''),
                      name: String(form.get('name') ?? ''),
                      description: String(form.get('description') ?? ''),
                    }),
                  );
                }}
              >
                <label className="text-sm">
                  Role code
                  <input name="code" required className={inputClass} placeholder="e.g. SHIFT_LEAD" />
                </label>
                <label className="text-sm">
                  Role name
                  <input name="name" required className={inputClass} placeholder="e.g. Shift lead" />
                </label>
                <label className="text-sm sm:col-span-2">
                  Description (optional)
                  <input name="description" className={inputClass} />
                </label>
                <div className="sm:col-span-2">
                  <button type="submit" disabled={busy} className={buttonClass}>
                    Create role
                  </button>
                  <span className="ml-3 text-sm text-muted">
                    A new role starts with no permissions.
                  </span>
                </div>
              </form>
            ) : null}

            {canManageRoles && permissionsState.live ? (
              <div className="mt-4 rounded-lg border border-panel-border bg-panel px-4 py-3">
                <h3 className="font-semibold text-ink-strong">Role permissions</h3>
                <div className="mt-2 flex flex-wrap gap-2">
                  <label className="min-w-[220px] flex-1 text-sm">
                    <span className="sr-only">Role whose permissions to edit</span>
                    <select
                      value={roleForPerms}
                      onChange={(e) => {
                        setRoleForPerms(e.target.value);
                        setRolePermIds(null);
                      }}
                      className={inputClass}
                    >
                      <option value="">Choose a role…</option>
                      {roles.map((r) => (
                        <option key={r.id} value={r.id}>{r.name} ({r.code})</option>
                      ))}
                    </select>
                  </label>
                  <button
                    type="button"
                    disabled={busy || !roleForPerms}
                    className={buttonClass}
                    onClick={async () => {
                      setBusy(true);
                      setError(null);
                      const result = await loadRolePermissionsAction(roleForPerms);
                      setBusy(false);
                      if (!result.ok) {
                        setError(result.error ?? 'Could not load role permissions.');
                      } else {
                        setRolePermIds(result.permissionIds ?? []);
                      }
                    }}
                  >
                    Load
                  </button>
                </div>
                {rolePermIds !== null ? (
                  <>
                    <div className="mt-3 grid max-h-80 grid-cols-1 gap-1 overflow-y-auto sm:grid-cols-2">
                      {permissions.map((perm) => (
                        <label key={perm.id} className="flex items-start gap-2 text-sm">
                          <input
                            type="checkbox"
                            checked={rolePermIds.includes(perm.id)}
                            onChange={(e) =>
                              setRolePermIds((prev) =>
                                prev === null
                                  ? prev
                                  : e.target.checked
                                    ? [...prev, perm.id]
                                    : prev.filter((id) => id !== perm.id),
                              )
                            }
                            className="mt-1 h-4 w-4"
                          />
                          <span>
                            {perm.name}
                            <span className="block text-xs text-muted">{perm.code}</span>
                          </span>
                        </label>
                      ))}
                    </div>
                    <button
                      type="button"
                      disabled={busy}
                      className={`${buttonClass} mt-3`}
                      onClick={() =>
                        run(() =>
                          setRolePermissionsAction(roleForPerms, rolePermIds),
                        )
                      }
                    >
                      Save role permissions ({rolePermIds.length} selected)
                    </button>
                  </>
                ) : null}
              </div>
            ) : null}
          </>
        )}
      </section>

      <section aria-labelledby="team-permissions">
        <h2 id="team-permissions" className="text-lg font-semibold text-ink-strong">
          Permissions
        </h2>
        <p className="mt-1 text-sm text-muted">
          The fixed catalogue every role is built from. Permissions are
          seeded by the platform and cannot be created here.
        </p>
        {permsNote ? (
          <p role="alert" className="mt-3 rounded-lg border border-amber-500 bg-amber-500/10 px-4 py-3 text-sm text-amber-200">
            {permsNote}
          </p>
        ) : (
          <>
            <label className="mt-3 block text-sm">
              <span className="sr-only">Filter permissions</span>
              <input
                type="search"
                value={permQuery}
                onChange={(e) => setPermQuery(e.target.value)}
                placeholder="Filter permissions…"
                className={inputClass}
              />
            </label>
            <ul className="mt-3 grid gap-2 sm:grid-cols-2">
              {visiblePermissions.map((perm) => (
                <li key={perm.id} className="rounded-lg border border-panel-border bg-panel p-3">
                  <span className="font-medium text-ink-strong">{perm.name}</span>
                  <span className="block text-xs text-muted">
                    {perm.code}
                    {perm.module ? ` · ${perm.module}` : ''}
                  </span>
                </li>
              ))}
            </ul>
            {visiblePermissions.length === 0 ? (
              <p className="mt-3 text-sm text-muted">
                No permission matches “{permQuery}”.
              </p>
            ) : null}
          </>
        )}
      </section>
    </div>
  );
}
