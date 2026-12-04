// Server-only GST rate source for the POS till.
//
// The rate comes from the HSN master (Catalog 5002, hsn_masters.gst_rate),
// NOT from tax_slabs — the tax_slabs table has no link to SKUs. The link is
// SKU.hsnCode -> hsn_masters.gst_rate, matched exactly on the HSN code.
// A null or unknown rate is 0, never invented. When the GST rates are frozen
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
  getTaxRate(sku: SkuTaxInput): Promise<number>;
}

/** Pure matching logic: exact HSN code match, null/missing rate is 0. */
export function findGstRate(
  hsnCode: string | null,
  masters: { hsnCode: string; gstRate: number | null }[],
): number {
  if (hsnCode === null) return 0;
  const master = masters.find((m) => m.hsnCode === hsnCode);
  return master?.gstRate ?? 0;
}

export class CatalogHsnTaxRateSource implements ITaxRateSource {
  async getTaxRate(sku: SkuTaxInput): Promise<number> {
    if (sku.hsnCode === null) return 0;
    try {
      const result = await gatewayJson<Paged<HsnMaster>>(
        '/catalog/api/hsn?page=1&pageSize=100',
      );
      if (!result.ok || result.data === null) return 0;
      return findGstRate(sku.hsnCode, result.data.items);
    } catch {
      return 0;
    }
  }
}

export function getTaxRateSource(): ITaxRateSource {
  return new CatalogHsnTaxRateSource();
}
