// Slice 14 (S-E11.19/S-E15.5) shared shapes for integration admin.
// All 7 external points are interface+config placeholders: no vendor is
// named or frozen, adapter calls answer NOT_CONFIGURED. E-commerce is a
// channel adapter (reversible default; build-vs-buy not frozen) — no
// storefront. Safe for client components (no server imports).
export type AdapterPoint = {
  point: string;
  systemType: string;
  operations: string[];
  requiredConfigKeys: string[];
};
export type ExternalSystem = {
  id: string; code: string; name: string; systemType: string;
  baseUrl: string | null; status: string;
};
export type Webhook = {
  id: string; externalSystemId: string; eventType: string;
  targetUrl: string; status: string;
};
export type WebhookDelivery = {
  id: string; webhookId: string; payload: string; status: string;
  attempts: number; lastError: string | null; deliveredAt: string | null;
};
export type HealthSummary = {
  externalSystems: number; activeWebhooks: number; pending: number;
  retrying: number; deadLetter: number; delivered: number;
  importJobs: number; exportJobs: number; dispatcherNote: string;
};
export type ImportRunResult = {
  jobId: string; entityType: string; total: number; valid: number;
  invalid: number; committed: number; dryRun: boolean;
  errors: { row: number; error: string }[];
};

export const SYSTEM_TYPES = [
  'PAYMENT', 'MARKETPLACE', 'LOGISTICS', 'EINVOICE', 'BANK', 'SSO',
  'IMPORT_EXPORT',
] as const;

export const IMPORT_ENTITY_TYPES = [
  'SKU', 'PRICE', 'CUSTOMER', 'SUPPLIER', 'OPENING_STOCK',
] as const;

/** Failure queue = deliveries an operator can replay. */
export function isReplayable(status: string): boolean {
  return status === 'DEAD_LETTER' || status === 'FAILED';
}

export function deliveryTone(status: string): 'green' | 'amber' | 'red' | 'slate' {
  switch (status) {
    case 'DELIVERED': return 'green';
    case 'PENDING': case 'RETRYING': return 'amber';
    case 'DEAD_LETTER': case 'FAILED': return 'red';
    default: return 'slate';
  }
}

/** Parse "source=target" mapping lines from the import form. */
export function parseMapping(text: string): Record<string, string> | null {
  const mapping: Record<string, string> = {};
  for (const line of text.split('\n')) {
    const [source, target] = line.split('=').map((s) => s?.trim());
    if (source && target) mapping[source] = target;
  }
  return Object.keys(mapping).length > 0 ? mapping : null;
}

export const DELIVERY_STATUSES = [
  'PENDING', 'RETRYING', 'DELIVERED', 'FAILED', 'DEAD_LETTER',
] as const;
