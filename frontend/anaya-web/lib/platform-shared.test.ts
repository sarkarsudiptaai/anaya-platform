import { describe, expect, it } from 'vitest';
import {
  flagOn, labelFor, nextNumberPreview, workflowStates,
  type EffectiveConfig, type NumberingSeries,
} from './platform-shared';

const config: EffectiveConfig = {
  storeId: null, settings: [],
  featureFlags: { 'features.loyalty': true, 'features.production': false },
  labels: { store: 'Shop' },
};

describe('platform-shared (Slice 11)', () => {
  it('evaluates feature flags with fallback', () => {
    expect(flagOn(config, 'features.loyalty')).toBe(true);
    expect(flagOn(config, 'features.production', true)).toBe(false);
    expect(flagOn(config, 'features.unknown', true)).toBe(true);
    expect(flagOn(null, 'features.loyalty')).toBe(false);
  });
  it('resolves terminology labels with fallback', () => {
    expect(labelFor(config, 'store', 'Store')).toBe('Shop');
    expect(labelFor(config, 'sku', 'SKU')).toBe('SKU');
    expect(labelFor(null, 'store', 'Store')).toBe('Store');
  });
  it('parses workflow states, invalid JSON is empty', () => {
    expect(workflowStates('{"states":["DRAFT","APPROVED"]}')).toEqual(['DRAFT', 'APPROVED']);
    expect(workflowStates('not json')).toEqual([]);
  });
  it('previews the next document number', () => {
    const series: NumberingSeries = {
      id: '1', documentType: 'POS_INVOICE', storeId: null, prefix: 'INV/{FY}/', suffix: '',
      padding: 6, resetPolicy: 'FISCAL_YEAR', periodKey: '2026-27', nextNumber: 42,
      offlineBlockSize: 50, isActive: true,
    };
    expect(nextNumberPreview(series)).toBe('INV/2026-27/000042');
  });
});
