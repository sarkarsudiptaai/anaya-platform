// Unit tests for the config-file store directory (lib/store-directory.ts).
// Reads the real config/stores.json for the happy path; a bad explicit path
// exercises the built-in fallback. No network involved.
import path from 'node:path';

import { describe, expect, it, vi } from 'vitest';

vi.mock('server-only', () => ({}));

import {
  ConfigStoreDirectory,
  DEFAULT_STORE,
  DEFAULT_TILL,
  getStoreDirectory,
} from './store-directory';

const CONFIG_PATH = path.join(process.cwd(), 'config', 'stores.json');

describe('ConfigStoreDirectory reading config/stores.json', () => {
  it('reads Main Road with Till 1 + Till 2', async () => {
    const directory = new ConfigStoreDirectory(CONFIG_PATH);
    const stores = await directory.getStores();
    expect(stores).toHaveLength(1);
    expect(stores[0]).toEqual({
      id: DEFAULT_STORE.id,
      code: 'MAIN-ROAD',
      name: 'Main Road',
    });
    const tills = await directory.getTills(DEFAULT_STORE.id);
    expect(tills).toHaveLength(2);
    expect(tills[0]).toEqual({
      id: DEFAULT_TILL.id,
      storeId: DEFAULT_STORE.id,
      code: 'TILL-1',
      label: 'Till 1',
    });
    expect(tills[1].code).toBe('TILL-2');
    expect(tills[1].label).toBe('Till 2');
  });

  it('getDefaultStore/getDefaultTill return Main Road / Till 1', async () => {
    const directory = new ConfigStoreDirectory(CONFIG_PATH);
    expect(await directory.getDefaultStore()).toEqual(DEFAULT_STORE);
    expect(await directory.getDefaultTill(DEFAULT_STORE.id)).toEqual(
      DEFAULT_TILL,
    );
  });
});

describe('ConfigStoreDirectory fallback', () => {
  it('falls back to the built-in default when the file is missing', async () => {
    const directory = new ConfigStoreDirectory(
      path.join(process.cwd(), 'config', 'does-not-exist.json'),
    );
    expect(await directory.getDefaultStore()).toEqual(DEFAULT_STORE);
    expect(await directory.getDefaultTill(DEFAULT_STORE.id)).toEqual(
      DEFAULT_TILL,
    );
    const tills = await directory.getTills(DEFAULT_STORE.id);
    expect(tills.map((t) => t.code)).toEqual(['TILL-1', 'TILL-2']);
  });

  it('getStoreDirectory() returns a directory serving the default store', async () => {
    const directory = getStoreDirectory();
    const store = await directory.getDefaultStore();
    expect(store.code).toBe('MAIN-ROAD');
  });
});
