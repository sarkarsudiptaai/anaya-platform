// Unit tests for the HSN-based GST rate source (lib/tax-rates.ts).
// The gateway is mocked — no live Catalog call. `server-only` is mocked
// like the other lib tests, because the module is server-only.
import { describe, expect, it, vi } from 'vitest';

vi.mock('server-only', () => ({}));

vi.mock('./gateway', () => ({
  gatewayJson: vi.fn(),
}));

import { gatewayJson } from './gateway';
import {
  CatalogHsnTaxRateSource,
  findGstRate,
  getTaxRateSource,
} from './tax-rates';

const mockedGatewayJson = vi.mocked(gatewayJson);

const MASTERS = [
  { hsnCode: '3306', gstRate: 18 },
  { hsnCode: '3304', gstRate: null },
  { hsnCode: '0901', gstRate: 5 },
];

describe('findGstRate', () => {
  it('exact match returns the rate', () => {
    expect(findGstRate('3306', MASTERS)).toBe(18);
    expect(findGstRate('0901', MASTERS)).toBe(5);
  });

  it('null rate returns null (fail closed, never silent 0%)', () => {
    expect(findGstRate('3304', MASTERS)).toBeNull();
  });

  it('missing code returns null', () => {
    expect(findGstRate('9999', MASTERS)).toBeNull();
  });

  it('null hsnCode returns null', () => {
    expect(findGstRate(null, MASTERS)).toBeNull();
  });
});

describe('getTaxRateSource', () => {
  it('returns a CatalogHsnTaxRateSource', () => {
    expect(getTaxRateSource()).toBeInstanceOf(CatalogHsnTaxRateSource);
  });
});

describe('CatalogHsnTaxRateSource.getTaxRate', () => {
  it('returns the matched GST rate from the HSN list', async () => {
    mockedGatewayJson.mockResolvedValue({
      ok: true,
      status: 200,
      kind: 'live',
      data: {
        items: MASTERS.map((m, i) => ({
          id: `hsn-${i}`,
          hsnCode: m.hsnCode,
          description: `HSN ${m.hsnCode}`,
          gstRate: m.gstRate,
          createdAt: '2026-12-04T00:00:00Z',
          updatedAt: '2026-12-04T00:00:00Z',
          version: 1,
        })),
        page: 1,
        pageSize: 100,
        total: 3,
      },
    });
    const source = new CatalogHsnTaxRateSource();
    expect(await source.getTaxRate({ id: 'sku-1', hsnCode: '3306' })).toBe(
      18,
    );
    expect(mockedGatewayJson).toHaveBeenCalledWith(
      '/catalog/api/hsn?page=1&pageSize=100',
    );
  });

  it('returns null when the gateway fails — never throws', async () => {
    mockedGatewayJson.mockResolvedValue({ ok: false, status: 502, kind: 'unreachable', data: null });
    const source = new CatalogHsnTaxRateSource();
    expect(await source.getTaxRate({ id: 'sku-1', hsnCode: '3306' })).toBeNull();
  });

  it('returns null for a SKU with no HSN code without calling the gateway', async () => {
    mockedGatewayJson.mockClear();
    const source = new CatalogHsnTaxRateSource();
    expect(await source.getTaxRate({ id: 'sku-1', hsnCode: null })).toBeNull();
    expect(mockedGatewayJson).not.toHaveBeenCalled();
  });
});
