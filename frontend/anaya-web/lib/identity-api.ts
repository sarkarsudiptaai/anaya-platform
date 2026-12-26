// Server-only typed client for Identity team administration (Identity
// 5001 via Gateway): users, roles, permissions. Shapes copied from
// Anaya.Identity.Application IdentityDtos + the Users/Roles/Permissions
// controllers. Permissions differ per leg and are enforced by Identity:
// users need identity.users.manage, roles identity.roles.manage,
// the permission catalogue identity.permissions.manage — each result
// carries its own kind so one forbidden leg never masks the others.
import 'server-only';

import { gatewayFetch, gatewayJson } from './gateway';
import type { ApiResult, Paged } from './api';

export type IdentityUser = {
  id: string;
  email: string;
  fullName: string | null;
  phone: string | null;
  status: string;
  /** Role codes (not ids) as Identity returns them. */
  roles: string[];
  permissions: string[];
  createdAt: string;
  updatedAt: string;
  version: number;
};

export type IdentityRole = {
  id: string;
  code: string;
  name: string;
  description: string | null;
  createdAt: string;
  updatedAt: string;
  version: number;
};

export type IdentityPermission = {
  id: string;
  code: string;
  name: string;
  module: string | null;
  createdAt: string;
  updatedAt: string;
  version: number;
};

export type IdentityMutation<T> = {
  ok: boolean;
  status: number;
  data: T | null;
  error?: string;
};

async function get<T>(path: string): Promise<ApiResult<T>> {
  try {
    const result = await gatewayJson<T>(path);
    if (!result.ok || result.data === null) {
      return { live: false, status: result.status, kind: result.kind, data: null };
    }
    return { live: true, status: result.status, kind: 'live', data: result.data };
  } catch {
    return { live: false, status: 0, kind: 'unreachable', data: null };
  }
}

async function mutate<T>(
  path: string,
  init: RequestInit,
): Promise<IdentityMutation<T>> {
  let res: Response;
  try {
    res = await gatewayFetch(path, init);
  } catch {
    return {
      ok: false,
      status: 0,
      data: null,
      error: 'Could not reach the Anaya services. Check the Gateway is running.',
    };
  }
  if (!res.ok) {
    let detail: string | undefined;
    try {
      const body = (await res.json()) as { detail?: unknown; title?: unknown };
      if (typeof body.detail === 'string') detail = body.detail;
      else if (typeof body.title === 'string') detail = body.title;
    } catch {
      // Status-based message below.
    }
    const fallback =
      res.status === 400
        ? 'Identity refused those fields — check them and try again.'
        : res.status === 401
          ? 'Your sign-in has expired — log in again.'
          : res.status === 403
            ? 'You do not have permission for this step.'
            : res.status === 404
              ? 'Not found — it may have been changed elsewhere.'
              : res.status === 409
                ? 'That already exists — check the email or code.'
                : `The services answered ${res.status}.`;
    return { ok: false, status: res.status, data: null, error: detail ?? fallback };
  }
  if (res.status === 204) return { ok: true, status: 204, data: null };
  return { ok: true, status: res.status, data: (await res.json()) as T };
}

const post = <T>(path: string, body?: unknown) =>
  mutate<T>(path, {
    method: 'POST',
    body: body === undefined ? undefined : JSON.stringify(body),
  });
const put = <T>(path: string, body: unknown) =>
  mutate<T>(path, { method: 'PUT', body: JSON.stringify(body) });

// ---- Users (identity.users.manage) ----

/** GET /identity/api/users?search= — first 100 matches. */
export function listUsers(
  search?: string,
): Promise<ApiResult<Paged<IdentityUser>>> {
  const query = new URLSearchParams({ page: '1', pageSize: '100' });
  if (search) query.set('search', search);
  return get<Paged<IdentityUser>>(`/identity/api/users?${query.toString()}`);
}

/** POST /identity/api/users — no credential is stored; the person signs
 * in via Keycloak with the same email and links on first login. */
export function createUser(input: {
  email: string;
  fullName: string | null;
  phone: string | null;
  roleIds: string[];
}): Promise<IdentityMutation<IdentityUser>> {
  return post<IdentityUser>('/identity/api/users', input);
}

/** PUT /identity/api/users/{id} — name/phone only; email never changes. */
export function updateUser(
  id: string,
  input: { fullName: string | null; phone: string | null },
): Promise<IdentityMutation<IdentityUser>> {
  return put<IdentityUser>(`/identity/api/users/${id}`, input);
}

/** POST /identity/api/users/{id}/deactivate — deactivation replaces deletion. */
export function deactivateUser(
  id: string,
): Promise<IdentityMutation<null>> {
  return post<null>(`/identity/api/users/${id}/deactivate`);
}

/** POST /identity/api/users/{id}/roles/{roleId} */
export function assignRole(
  userId: string,
  roleId: string,
): Promise<IdentityMutation<null>> {
  return post<null>(`/identity/api/users/${userId}/roles/${roleId}`);
}

/** DELETE /identity/api/users/{id}/roles/{roleId} */
export function removeRole(
  userId: string,
  roleId: string,
): Promise<IdentityMutation<null>> {
  return mutate<null>(`/identity/api/users/${userId}/roles/${roleId}`, {
    method: 'DELETE',
  });
}

// ---- Roles (identity.roles.manage) ----

/** GET /identity/api/roles — first 100. */
export function listRoles(): Promise<ApiResult<Paged<IdentityRole>>> {
  return get<Paged<IdentityRole>>('/identity/api/roles?page=1&pageSize=100');
}

/** POST /identity/api/roles — a new role starts with no permissions. */
export function createRole(input: {
  code: string;
  name: string;
  description: string | null;
}): Promise<IdentityMutation<IdentityRole>> {
  return post<IdentityRole>('/identity/api/roles', input);
}

/** GET /identity/api/roles/{id}/permissions */
export function getRolePermissions(
  roleId: string,
): Promise<ApiResult<IdentityPermission[]>> {
  return get<IdentityPermission[]>(`/identity/api/roles/${roleId}/permissions`);
}

/** PUT /identity/api/roles/{id}/permissions — replaces the whole list. */
export function setRolePermissions(
  roleId: string,
  permissionIds: string[],
): Promise<IdentityMutation<null>> {
  return put<null>(`/identity/api/roles/${roleId}/permissions`, {
    permissionIds,
  });
}

// ---- Permissions (identity.permissions.manage, read-only catalogue) ----

/** GET /identity/api/permissions — every page (catalogue is ~100 rows;
 * bounded at 5 pages so a runaway list cannot hang the render). */
export async function listPermissions(): Promise<
  ApiResult<IdentityPermission[]>
> {
  const all: IdentityPermission[] = [];
  for (let page = 1; page <= 5; page++) {
    const result = await get<Paged<IdentityPermission>>(
      `/identity/api/permissions?page=${page}&pageSize=100`,
    );
    if (!result.live || result.data === null) return { ...result, data: null };
    all.push(...result.data.items);
    if (all.length >= result.data.total || result.data.items.length < 100) {
      break;
    }
  }
  return { live: true, status: 200, kind: 'live', data: all };
}

// ---- Slice B: user reactivate + organisation masters ----
// Stores/registers/regions need identity.stores.manage, organisations
// identity.tenants.manage, approval limits identity.approval-limits.manage
// (enforced by Identity; each result carries its own kind).
export type Organisation = { id: string; legalName: string | null; gstin: string | null; pan: string | null; status: string; version: number };
export type Region = { id: string; organisationId: string; code: string; name: string; version: number };
export type Store = { id: string; regionId: string | null; code: string; name: string; storeType: string; status: string; version: number };
export type Register = { id: string; storeId: string; code: string; name: string; openingCash: number; status: string; version: number };
export type ApprovalLimit = { id: string; roleId: string; documentType: string; maxAmount: number | null; requiresChecker: boolean; version: number };

export const reactivateUser = (id: string) => post<null>(`/identity/api/users/${id}/reactivate`);
export const listOrganisations = (page = 1, pageSize = 100) =>
  get<Paged<Organisation>>(`/identity/api/organisations?page=${page}&pageSize=${pageSize}`);
export const createOrganisation = (b: { legalName: string | null; gstin: string | null; pan: string | null }) =>
  post<Organisation>('/identity/api/organisations', b);
export const updateOrganisation = (id: string, b: { legalName: string | null; gstin: string | null; pan: string | null }) =>
  put<Organisation>(`/identity/api/organisations/${id}`, b);
export const listRegions = (page = 1, pageSize = 100) =>
  get<Paged<Region>>(`/identity/api/regions?page=${page}&pageSize=${pageSize}`);
export const createRegion = (b: { organisationId: string; code: string; name: string }) =>
  post<Region>('/identity/api/regions', b);
export const updateRegion = (id: string, name: string) => put<Region>(`/identity/api/regions/${id}`, { name });
export const listStores = (page = 1, pageSize = 100) =>
  get<Paged<Store>>(`/identity/api/stores?page=${page}&pageSize=${pageSize}`);
export const createStore = (b: { regionId: string | null; code: string; name: string; storeType: string }) =>
  post<Store>('/identity/api/stores', b);
export const updateStore = (id: string, b: { name: string; regionId: string | null; storeType: string }) =>
  put<Store>(`/identity/api/stores/${id}`, b);
export const listRegisters = (page = 1, pageSize = 100) =>
  get<Paged<Register>>(`/identity/api/registers?page=${page}&pageSize=${pageSize}`);
export const createRegister = (b: { storeId: string; code: string; name: string; openingCash: number }) =>
  post<Register>('/identity/api/registers', b);
export const updateRegister = (id: string, b: { name: string; openingCash: number }) =>
  put<Register>(`/identity/api/registers/${id}`, b);
export const listApprovalLimits = (page = 1, pageSize = 100) =>
  get<Paged<ApprovalLimit>>(`/identity/api/approval-limits?page=${page}&pageSize=${pageSize}`);
export const createApprovalLimit = (b: { roleId: string; documentType: string; maxAmount: number | null; requiresChecker: boolean }) =>
  post<ApprovalLimit>('/identity/api/approval-limits', b);
export const updateApprovalLimit = (id: string, b: { maxAmount: number | null; requiresChecker: boolean }) =>
  put<ApprovalLimit>(`/identity/api/approval-limits/${id}`, b);
