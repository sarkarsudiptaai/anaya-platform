'use server';
// Slice 14 integration admin server actions — token stays server-side.
import {
  createSystem, createWebhook, dispatchRun, replayDelivery,
  runExport, runImport,
} from '@/lib/integration-api';

export type IntegrationActionResult = { ok: boolean; error?: string; note?: string };

function wrap<T>(r: { ok: boolean; data: T | null; error?: string },
  note: (data: T) => string): IntegrationActionResult {
  return r.ok && r.data !== null
    ? { ok: true, note: note(r.data) }
    : { ok: false, error: r.error ?? 'Failed' };
}

export async function createSystemAction(code: string, name: string,
  systemType: string, baseUrl: string): Promise<IntegrationActionResult> {
  return wrap(await createSystem({
    code, name, systemType, baseUrl: baseUrl || null,
  }), (s) => `System ${s.code} registered (${s.systemType}, ${s.status}). ` +
    'Placeholder only — no vendor call is made.');
}

export async function createWebhookAction(externalSystemId: string,
  eventType: string, targetUrl: string): Promise<IntegrationActionResult> {
  return wrap(await createWebhook({ externalSystemId, eventType, targetUrl }),
    (w) => `Webhook subscribed: ${w.eventType} → ${w.targetUrl}. ` +
      'Deliveries are HMAC-signed when the dispatcher is enabled.');
}

export async function dispatchRunAction(): Promise<IntegrationActionResult> {
  return wrap(await dispatchRun(), (s) =>
    `Dispatch tick: attempted ${s.attempted ?? 0}, delivered ${s.delivered ?? 0}, ` +
    `retrying ${s.retrying ?? 0}, dead-lettered ${s.deadLettered ?? 0}, ` +
    `not-configured ${s.notConfigured ?? 0}.`);
}

export async function replayAction(id: string): Promise<IntegrationActionResult> {
  const r = await replayDelivery(id);
  return r.ok
    ? { ok: true, note: 'Delivery replayed from the failure queue — due now.' }
    : { ok: false, error: r.error ?? 'Replay failed' };
}

export async function importAction(entityType: string, format: string,
  content: string, mapping: Record<string, string> | null,
  commitPolicy: string, dryRun: boolean): Promise<IntegrationActionResult> {
  return wrap(await runImport({
    entityType, format, content, mapping, commitPolicy, dryRun, source: 'FILE',
  }), (r) => `${dryRun ? 'Dry-run' : 'Import'} ${r.entityType}: ${r.valid}/${r.total} valid, ` +
    `${r.committed} committed, ${r.invalid} rejected.` +
    (r.errors.length > 0
      ? ' First errors: ' + r.errors.slice(0, 3)
          .map((e) => `row ${e.row}: ${e.error}`).join('; ')
      : ''));
}

export async function exportAction(entityType: string, format: string,
  rowsJson: string, schedule: string): Promise<IntegrationActionResult> {
  let rows: unknown;
  try { rows = JSON.parse(rowsJson); } catch {
    return { ok: false, error: 'Rows must be a JSON array of objects.' };
  }
  return wrap(await runExport({
    entityType, format, rows, schedule: schedule || null,
  }), (r) => `Export ${String(r.entityType)} ${String(r.format)}: ` +
    `${String(r.rowCount)} rows, hash ${String(r.contentHash).slice(0, 12)}…`);
}
