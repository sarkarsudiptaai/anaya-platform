// Slice 11 platform config shared types/helpers (S-E11.16/S-E11.17).
export type Setting = {
  id: string; key: string; category: string; valueType: string; value: string;
  storeId: string | null; isFeatureFlag: boolean; description: string | null; version: number;
};
export type EffectiveConfig = {
  storeId: string | null; settings: Setting[];
  featureFlags: Record<string, boolean>; labels: Record<string, string>;
};
export type Template = { code: string; name: string; version: number; description: string; isApplied: boolean };
export type NumberingSeries = {
  id: string; documentType: string; storeId: string | null; prefix: string; suffix: string;
  padding: number; resetPolicy: string; periodKey: string | null; nextNumber: number;
  offlineBlockSize: number; isActive: boolean;
};
export type ApprovalChain = {
  id: string; documentType: string; minAmount: number; maxAmount: number | null;
  mode: string; slaHours: number; isActive: boolean;
  steps: { id: string; sequence: number; roleCode: string | null; permissionCode: string | null }[];
};
export type ApprovalRequest = {
  id: string; chainId: string | null; documentType: string; documentId: string;
  amount: number; requestedBy: string; status: string; mode: string; currentStep: number;
  totalSteps: number; dueAt: string; isOverdue: boolean; delegateToUserId: string | null; reason: string | null;
};
export type Workflow = { id: string; documentType: string; versionNo: number; status: string; definitionJson: string };
export type ReferenceCode = {
  id: string; listCode: string; code: string; label: string; sortOrder: number;
  isActive: boolean; isSystem: boolean;
};
export type Calendar = {
  id: string; fiscalYearStartMonth: number; currencyCode: string; roundingPlaces: number;
  roundingMode: string; timeZoneId: string; languageCode: string;
  periodLockDate: string | null; currentFiscalYear: string;
};
export type FiscalPeriod = { id: string; code: string; startsOn: string; endsOn: string; status: string };
export type AttributeDefinition = {
  id: string; entityType: string; code: string; label: string; dataType: string;
  isRequired: boolean; isSearchable: boolean; enumValues: string[]; sortOrder: number; isActive: boolean;
};
export type PricingRule = {
  id: string; code: string; name: string; ruleType: string; priority: number; stackable: boolean;
  exclusivityGroup: string | null; value: number; couponCode: string | null; status: string;
  skuId?: string | null; categoryId?: string | null; minQty?: number | null;
  thresholdAmount?: number | null; maxDiscountAmount?: number | null;
  buyQty?: number | null; getQty?: number | null;
  validFrom?: string | null; validTo?: string | null;
};
export type PriceQuote = {
  grossTotal: number; discountTotal: number; netTotal: number; explain: string;
  lines: { skuId: string; qty: number; unitPrice: number; gross: number; discount: number; net: number; appliedRuleCodes: string[] }[];
  trace: { ruleCode: string; ruleType: string; applied: boolean; discount: number; reason: string }[];
};
export type TaxPreview = {
  hsnCode: string; amount: number; taxableValue: number; taxAmount: number;
  cgstAmount: number; sgstAmount: number; igstAmount: number; cessAmount: number;
  total: number; explain: string;
};
export type StockPolicy = {
  id: string; skuId: string | null; batchTracked: boolean; serialTracked: boolean;
  pickPolicy: string; expiryAlertDays: number; expiryBlockSale: boolean;
  recallTraceEnabled: boolean; isTenantDefault: boolean;
};
export type TenantKpi = {
  id: string; code: string; name: string; formula: string; dimensions: string[];
  unit: string | null; exportSchedule: string | null; isActive: boolean; components: string[];
};

/** Feature-flag evaluation for UX gating (server enforces the same). */
export function flagOn(config: EffectiveConfig | null, key: string, fallback = false): boolean {
  if (!config) return fallback;
  return config.featureFlags[key] ?? fallback;
}

/** Terminology label with fallback to the built-in term. */
export function labelFor(config: EffectiveConfig | null, key: string, fallback: string): string {
  return config?.labels[key] ?? fallback;
}

/** Parse a workflow definition's states for display; invalid JSON -> []. */
export function workflowStates(definitionJson: string): string[] {
  try {
    const parsed = JSON.parse(definitionJson) as { states?: unknown };
    return Array.isArray(parsed.states) ? parsed.states.map(String) : [];
  } catch {
    return [];
  }
}

/** Next document number preview from a series (display only; server allocates). */
export function nextNumberPreview(series: NumberingSeries): string {
  const prefix = series.prefix.replace('{FY}', series.periodKey ?? 'FY');
  return `${prefix}${String(series.nextNumber).padStart(series.padding, '0')}${series.suffix}`;
}

// Slice B platform types.
export type DataScope = { id: string; userId: string; scopeType: string; scopeId: string };
export type PlatformAudit = {
  id: string; entityType: string; entityKey: string; action: string;
  actorId: string | null; beforeValue: string | null; afterValue: string | null; createdAt: string;
};
export type NumberingGap = {
  allocationId: string; documentType: string; periodKey: string;
  gapFrom: number; gapTo: number; deviceRef: string | null;
};
