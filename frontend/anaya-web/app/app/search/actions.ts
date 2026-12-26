'use server';

// Slice A Ctrl-K entity search: calls each owning service's
// permission-gated /api/search through the gateway, only for services
// the signed-in session may read (backend re-checks the permission).
// Unreachable/forbidden services contribute nothing — never invented
// results. Parallel fetches happen inside this one server action.
import { getSessionUser } from '@/lib/auth';
import { gatewayJson } from '@/lib/gateway';

export interface EntitySearchItem {
  type: string;
  id: string;
  label: string;
  sublabel: string | null;
  href: string;
}

const SERVICES: { prefix: string; permission: string }[] = [
  { prefix: 'catalog', permission: 'catalog.read' },
  { prefix: 'customer', permission: 'customer.read' },
  { prefix: 'orders', permission: 'orders.read' },
  { prefix: 'procurement', permission: 'procurement.read' },
  { prefix: 'identity', permission: 'identity.users.manage' },
];

export async function searchEntities(
  query: string,
): Promise<EntitySearchItem[]> {
  const term = query.trim();
  if (term.length < 2) return [];
  const session = await getSessionUser();
  if (!session) return [];
  const allowed = SERVICES.filter((s) =>
    session.permissions.includes(s.permission),
  );
  const results = await Promise.all(
    allowed.map(async (s) => {
      const res = await gatewayJson<EntitySearchItem[]>(
        `/${s.prefix}/api/search?q=${encodeURIComponent(term)}&limit=8`,
      );
      return res.ok && Array.isArray(res.data) ? res.data : [];
    }),
  );
  return results.flat().slice(0, 24);
}
