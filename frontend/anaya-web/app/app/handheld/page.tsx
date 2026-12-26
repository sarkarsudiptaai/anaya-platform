// Handheld scanning hub (route /app/handheld, Slice 7 E6): task inbox,
// price check, scan-to-register with store deduction, blind count, scan
// receive, pick, dispatch, label queue — one responsive screen for an
// enrolled HANDHELD device. Server-rendered shell; scanning/actions are
// client + server actions, token never in the browser. Unreachable is
// stated plainly; offline capture still queues on the device.
import { Suspense } from 'react';
import { io } from 'next/cache';

import HandheldHub from '@/components/handheld/HandheldHub';
import PageHeader from '@/components/ui/PageHeader';
import { getAccessToken } from '@/lib/gateway';
import { listHandheldTasks, listLabelJobs } from '@/lib/handheld-api';
import { decodeSession } from '@/lib/session';
import { getStoreDirectory } from '@/lib/store-directory';

async function HandheldContent() {
  await io();
  const session = decodeSession(await getAccessToken());
  const directory = getStoreDirectory();
  const stores = await directory.getStores();
  const store =
    stores.find((s) => session?.storeIds.includes(s.id)) ?? stores[0];
  const storeId = store?.id ?? '';
  const [tasksResult, labelsResult] = storeId
    ? await Promise.all([listHandheldTasks(storeId), listLabelJobs(storeId)])
    : [null, null];
  const loadError =
    tasksResult && !tasksResult.ok
      ? tasksResult.kind === 'unreachable'
        ? 'Server unreachable — task inbox and label queue are unknown, not empty. Scanning can still queue offline documents on this device.'
        : `Handheld data could not be loaded (status ${tasksResult.status}). Check the pos.handheld.read permission (re-seed + re-login after Slice 7) and that POS is running.`
      : null;
  return (
    <>
      <PageHeader
        eyebrow={`Handheld · ${store?.name ?? 'Store'}`}
        title="Scan and work the floor"
        subtitle="Receive, count, pick, dispatch, price-check, register with store deduction, and print labels — wedge, Bluetooth HID, camera or typed codes, offline where contracted."
      />
      <HandheldHub
        storeId={storeId}
        operatorName={session?.name ?? 'Operator'}
        initialTasks={tasksResult?.data?.items ?? []}
        initialLabels={labelsResult?.data?.items ?? []}
        loadError={loadError}
        permissions={session?.permissions ?? []}
      />
    </>
  );
}

export default function HandheldPage() {
  return (
    <Suspense fallback={<p className="text-sm text-slate-400">Loading handheld…</p>}>
      <HandheldContent />
    </Suspense>
  );
}
