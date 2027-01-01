import { describe, expect, it } from 'vitest';

import {
  isBelowMinVersion, parseClientVersions, parseStorefrontConfig,
} from './clients-shared';

describe('clients-shared', () => {
  it('parses storefront config, defaults safe', () => {
    expect(parseStorefrontConfig(undefined))
      .toEqual({ enabled: false, storeId: '', storeName: '' });
    expect(parseStorefrontConfig('{"enabled":true,"storeId":"s1","storeName":"Shop"}'))
      .toEqual({ enabled: true, storeId: 's1', storeName: 'Shop' });
    expect(parseStorefrontConfig('not json').enabled).toBe(false);
  });
  it('parses versions', () => {
    expect(parseClientVersions('{"wpfMinVersion":"0.5.0"}'))
      .toEqual({ wpfMinVersion: '0.5.0', androidMinVersion: '' });
  });
  it('compares versions numerically', () => {
    expect(isBelowMinVersion('0.4.9', '0.5.0')).toBe(true);
    expect(isBelowMinVersion('0.5.0', '0.5.0')).toBe(false);
    expect(isBelowMinVersion('0.10.0', '0.9.0')).toBe(false);
    expect(isBelowMinVersion(null, '0.5.0')).toBe(false);
    expect(isBelowMinVersion('0.1.0', '')).toBe(false);
  });
});
