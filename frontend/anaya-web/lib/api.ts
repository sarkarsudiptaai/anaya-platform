// Server-only typed client for the Anaya services, through the Gateway
// (port 5000). Every function returns { live, data } and NEVER throws on
// network failure: live=false means the call did not come back with usable
// data (gateway unreachable, downstream down, 401/404/502, ...). Pages
// render the DEMO figures with a badge whenever live=false.
//
// Response shapes are copied from the backend DTOs — see the exit checks:
// CATALOG_EXIT_CHECK.md (brands/SKUs), POS_EXIT_CHECK.md (day sessions,
// sales), INVENTORY_EXIT_CHECK.md (stock balances, ATP),
// REPORTING_EXIT_CHECK.md (KPI values, dashboards), CUSTOMER_EXIT_CHECK.md
// (loyalty). List endpoints return PagedResult<T> = { items, page,
// pageSize, total }. JSON is camelCase (ASP.NET Core default).
import 'server-only';

import { gatewayJson } from './gateway';

export type ApiResult<T> = {
  /** True only when the gateway answered 2xx with data. */
  live: boolean;
  /** HTTP status (0 = unreachable). Demo figures may stand in only when
   * kind is 'unreachable' — 401/403/404/5xx are honest states (S-E11.1). */
  status: number;
  kind: import('./session').GatewayKind;
  data: T | null;
};

export type Paged<T> = {
  items: T[];
  page: number;
  pageSize: number;
  total: number;
};

export type Brand = {
  id: string;
  name: string;
  createdAt: string;
  updatedAt: string;
  version: number;
};

export type Sku = {
  id: string;
  skuCode: string;
  name: string;
  categoryId: string;
  brandId: string | null;
  baseUomId: string;
  makeOrBuy: string;
  hsnCode: string | null;
  barcode: string | null;
  pluCode?: string | null;
  lifecycleStatus?: string;
  isActive: boolean;
  createdAt: string;
  updatedAt: string;
  version: number;
};

export type DaySession = {
  id: string;
  storeId: string;
  tillId: string;
  openedBy: string;
  businessDate: string;
  closedBy: string | null;
  closeOverrideReason: string | null;
  closeApprovedBy: string | null;
  reopenOfSessionId: string | null;
  reopenReason: string | null;
  reopenApprovedBy: string | null;
  openedAt: string;
  openingCash: number;
  status: string;
  closedAt: string | null;
  closingCash: number | null;
  expectedCash: number | null;
  variance: number | null;
  createdAt: string;
  updatedAt: string;
  version: number;
  zNumber?: number | null;
  varianceReason?: string | null;
};

export type Sale = {
  id: string;
  invoiceNumber: string;
  storeId: string;
  tillId: string;
  daySessionId: string | null;
  customerId: string | null;
  customerPhone?: string | null;
  customerAttachedAt?: string | null;
  status: string;
  subtotal: number;
  discountTotal: number;
  taxTotal: number;
  grandTotal: number;
  offlineCreated: boolean;
  syncedAt: string | null;
  idempotencyKey: string;
  cashierId?: string | null;
  shiftId?: string | null;
  isTraining?: boolean;
  recallCode?: string | null;
  invoiceSeries?: string | null;
  invoiceSerial?: number | null;
  drawerKick?: boolean;
  createdAt: string;
  updatedAt: string;
  version: number;
};

export type StockBalance = {
  id: string;
  skuId: string;
  storeId: string;
  physicalQty: number;
  reservedQty: number;
  allocatedQty: number;
  quarantinedQty: number;
  availableQty: number;
  updatedAt: string;
};

export type KpiValue = {
  id: string;
  kpiId: string;
  period: string;
  storeId: string | null;
  categoryId: string | null;
  skuId: string | null;
  cashierId: string | null;
  supplierId: string | null;
  channel: string | null;
  components: Record<string, number>;
  value: number | null;
  updateMode: string;
  lastEventId: string | null;
  updatedAt: string;
};

export type Dashboard = {
  id: string;
  name: string;
  ownerType: string;
  ownerId: string;
  isDefault: boolean;
  createdBy: string | null;
  createdAt: string;
  updatedAt: string;
  version: number;
};

async function get<T>(path: string): Promise<ApiResult<T>> {
  let result: Awaited<ReturnType<typeof gatewayJson<T>>>;
  try {
    result = await gatewayJson<T>(path);
  } catch {
    return { live: false, status: 0, kind: 'unreachable', data: null };
  }
  if (!result.ok || result.data === null) {
    return { live: false, status: result.status, kind: result.kind, data: null };
  }
  return { live: true, status: result.status, kind: 'live', data: result.data };
}

/** The store's day in Asia/Kolkata, YYYY-MM-DD — the K01 period key (D8: Store x Day). */
export function todayPeriod(now: Date = new Date()): string {
  return new Intl.DateTimeFormat('en-CA', {
    timeZone: 'Asia/Kolkata',
    year: 'numeric',
    month: '2-digit',
    day: '2-digit',
  }).format(now);
}

/** GET /catalog/api/brands — Catalog 5002 via the gateway. */
export function getBrands(
  page = 1,
  pageSize = 20,
): Promise<ApiResult<Paged<Brand>>> {
  return get<Paged<Brand>>(
    `/catalog/api/brands?page=${page}&pageSize=${pageSize}`,
  );
}

/** GET /catalog/api/skus — Catalog 5002. `search` matches the exit check's ?search=Colgate. */
export function getSkus(
  search?: string,
  page = 1,
  pageSize = 20,
): Promise<ApiResult<Paged<Sku>>> {
  const query = new URLSearchParams({
    page: String(page),
    pageSize: String(pageSize),
  });
  if (search) query.set('search', search);
  return get<Paged<Sku>>(`/catalog/api/skus?${query.toString()}`);
}

/** GET /pos/api/day-sessions — POS 5008. */
export function getPosDaySessions(
  page = 1,
  pageSize = 20,
): Promise<ApiResult<Paged<DaySession>>> {
  return get<Paged<DaySession>>(
    `/pos/api/day-sessions?page=${page}&pageSize=${pageSize}`,
  );
}

/**
 * GET /pos/api/sales — POS 5008, first page (most recent first per the
 * service's list order). Prefer getAllTodaySales below for day totals.
 */
export function getTodaySales(
  page = 1,
  pageSize = 20,
): Promise<ApiResult<Paged<Sale>>> {
  return get<Paged<Sale>>(`/pos/api/sales?page=${page}&pageSize=${pageSize}`);
}

/**
 * All sales across pages (pageSize 100, at most 10 pages — 1,000 sales a
 * day is far above the demo volume; the cap keeps a runaway list from
 * hanging the render). Pages filter to today's COMPLETED sales themselves;
 * the API carries no date filter. Returns { live, data: Sale[] }.
 */
export async function getAllTodaySales(): Promise<ApiResult<Sale[]>> {
  const all: Sale[] = [];
  for (let page = 1; page <= 10; page++) {
    const result = await getTodaySales(page, 100);
    if (!result.live || result.data === null) {
      // Preserve real kind/status: 403/5xx must not mask as 'unreachable'
      // (which would wrongly allow demo figures on dashboards).
      return { live: false, status: result.status, kind: result.kind, data: null };
    }
    all.push(...result.data.items);
    if (result.data.items.length < 100) break;
  }
  return { live: true, status: 200, kind: 'live', data: all };
}

/** GET /inventory/api/stock-balances — Inventory 5006. */
export function getStockBalances(
  storeId?: string,
  skuId?: string,
  page = 1,
  pageSize = 20,
): Promise<ApiResult<Paged<StockBalance>>> {
  const query = new URLSearchParams({
    page: String(page),
    pageSize: String(pageSize),
  });
  if (storeId) query.set('storeId', storeId);
  if (skuId) query.set('skuId', skuId);
  return get<Paged<StockBalance>>(
    `/inventory/api/stock-balances?${query.toString()}`,
  );
}

/**
 * GET /reporting/api/kpi-values/{kpiId}/{period} — Reporting 5016.
 * A 404 (no value recorded for that day yet) is live=false, kind
 * 'not-found': an honest empty, NEVER a demo fallback. Demo figures may
 * stand in only when kind is 'unreachable'.
 */
export function getKpiValue(
  kpiId: string,
  period: string,
): Promise<ApiResult<KpiValue>> {
  return get<KpiValue>(
    `/reporting/api/kpi-values/${encodeURIComponent(kpiId)}/${encodeURIComponent(period)}`,
  );
}

/** GET /reporting/api/dashboards — Reporting 5016. */
export function getDashboards(
  page = 1,
  pageSize = 20,
): Promise<ApiResult<Paged<Dashboard>>> {
  return get<Paged<Dashboard>>(
    `/reporting/api/dashboards?page=${page}&pageSize=${pageSize}`,
  );
}
