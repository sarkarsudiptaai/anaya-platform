// Server-only GST rate source for the POS till.
//
// The rate comes from the HSN master (Catalog 5002, hsn_masters.gst_rate),
// NOT from tax_slabs — the tax_slabs table has no link to SKUs. The link is
// SKU.hsnCode -> hsn_masters.gst_rate, matched exactly on the HSN code.
// Slice 6 (S-E2.4): a null or unknown rate is NULL — fail closed, never
// silent 0%. The server resolves GST from the HSN master in the pack;
// this client lookup only previews/blocks early. When the GST rates are frozen
// as master data (M01), the masters carry the real rates and this code does
// not change.
//
// The HSN list endpoint has no search param and no get-by-code, so the
// module lists one page (max pageSize 100) and matches client-side.
import 'server-only';

import type { Paged } from './api';
import { gatewayJson } from './gateway';

export type SkuTaxInput = {
  id: string;
  hsnCode: string | null;
};

/** HsnMasterResponse from Catalog 5002 (subset used here). */
export type HsnMaster = {
  id: string;
  hsnCode: string;
  description: string;
  gstRate: number | null;
  createdAt: string;
  updatedAt: string;
  version: number;
};

export interface ITaxRateSource {
  /** Null = unknown HSN/slab: the line must not bill at silent 0%. */
  getTaxRate(sku: SkuTaxInput): Promise<number | null>;
}

/** Pure matching logic: exact HSN code match, null/missing rate is null. */
export function findGstRate(
  hsnCode: string | null,
  masters: { hsnCode: string; gstRate: number | null }[],
): number | null {
  if (hsnCode === null) return null;
  const master = masters.find((m) => m.hsnCode === hsnCode);
  return master?.gstRate ?? null;
}

export class CatalogHsnTaxRateSource implements ITaxRateSource {
  async getTaxRate(sku: SkuTaxInput): Promise<number | null> {
    if (sku.hsnCode === null) return null;
    try {
      const result = await gatewayJson<Paged<HsnMaster>>(
        '/catalog/api/hsn?page=1&pageSize=100',
      );
      if (!result.ok || result.data === null) return null;
      return findGstRate(sku.hsnCode, result.data.items);
    } catch {
      return null;
    }
  }
}

export function getTaxRateSource(): ITaxRateSource {
  return new CatalogHsnTaxRateSource();
}
