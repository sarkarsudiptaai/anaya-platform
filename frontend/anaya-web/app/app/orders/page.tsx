// Orders & delivery — Slice 9 (route /app/orders, S-E11.8): order cycle,
// deliveries with POD state, COD collections, courier settlement, pickups.
// Live through the Gateway; each section reports its own
// live/forbidden/unreachable state — nothing is masked as "empty" and
// there are no demo figures.
import { Suspense } from 'react';
import { io } from 'next/cache';
import PageHeader from '@/components/ui/PageHeader';
import OrdersClient from '@/components/orders/OrdersClient';
import { getSkus } from '@/lib/api';
import { getSessionUser } from '@/lib/auth';
import { listCustomers } from '@/lib/customer-api';
import { maskPhone } from '@/lib/customer-shared';
import {
  getCodCollections, getDeliveries, getOrders, getPickups, getSettlements,
  listChannels,
} from '@/lib/orders-api';
import { codOutstanding, type SectionError } from '@/lib/orders-shared';
import { getStoreDirectory } from '@/lib/store-directory';
import type { ApiResult } from '@/lib/api';

type OrdersSearchParams = {
  orderStatus?: string; orderPage?: string;
  deliveryStatus?: string; deliveryPage?: string;
};

export default function OrdersPage({
  searchParams,
}: {
  searchParams: Promise<OrdersSearchParams>;
}) {
  return (
    <Suspense fallback={<p className="text-sm text-slate-400">Loading orders…</p>}>
      <OrdersContent searchParams={searchParams} />
    </Suspense>
  );
}

function sectionError<T>(result: ApiResult<T>): SectionError {
  return result.live ? null : { kind: result.kind, status: result.status };
}
function pageOf(raw: string | undefined): number {
  const n = Number(raw);
  return Number.isInteger(n) && n > 0 ? n : 1;
}

async function OrdersContent({
  searchParams,
}: {
  searchParams: Promise<OrdersSearchParams>;
}) {
  await io();
  const params = await searchParams;
  const orderStatus = params.orderStatus ?? '';
  const deliveryStatus = params.deliveryStatus ?? '';
  const orderPage = pageOf(params.orderPage);
  const deliveryPage = pageOf(params.deliveryPage);
  const session = await getSessionUser();
  const [orders, deliveries, cod, settlements, pickups, channels,
    customers, skus, stores] = await Promise.all([
    getOrders(orderPage, 20, orderStatus || undefined),
    getDeliveries(deliveryPage, 20, deliveryStatus || undefined),
    getCodCollections(undefined, 1, 100),
    getSettlements(), getPickups(), listChannels(),
    listCustomers(undefined, 1, 50), getSkus(undefined, 1, 100),
    getStoreDirectory().getStores(),
  ]);
  return (
    <div>
      <PageHeader
        title="Orders & delivery"
        subtitle="Order lifecycle, dispatch, proof of delivery, COD and courier settlement."
      />
      <OrdersClient data={{
        orders: orders.data?.items ?? [],
        ordersTotal: orders.data?.total ?? 0,
        orderPage, orderStatus, ordersError: sectionError(orders),
        deliveries: deliveries.data?.items ?? [],
        deliveriesTotal: deliveries.data?.total ?? 0,
        deliveryPage, deliveryStatus,
        deliveriesError: sectionError(deliveries),
        cod: cod.data?.items ?? [], codError: sectionError(cod),
        codOutstanding: cod.data ? codOutstanding(cod.data.items) : null,
        settlements: settlements.data?.items ?? [],
        settlementsError: sectionError(settlements),
        pickups: pickups.data?.items ?? [],
        pickupsError: sectionError(pickups),
        channels: channels.data?.items ?? [],
        channelsError: sectionError(channels),
        customers: (customers.data?.items ?? []).map((c) => ({
          id: c.id, label: `${c.fullName} · ${maskPhone(c.phone)}`,
        })),
        customersError: sectionError(customers),
        stores: stores.map((s) => ({ id: s.id, label: `${s.name} (${s.code})` })),
        skus: (skus.data?.items ?? []).map((s) => ({
          id: s.id, label: `${s.skuCode} · ${s.name}`,
        })),
        skusError: sectionError(skus),
        permissions: session?.permissions ?? [],
      }} />
    </div>
  );
}
