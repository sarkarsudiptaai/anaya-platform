// Server-only store/till directory.
//
// There is no shops/tills master service yet, so config/stores.json is the
// source of truth until one lands. The config is read from disk (node:fs)
// so it never ships to the browser. The path can be overridden with the
// ANAYA_STORE_CONFIG_PATH env var. A missing or unparseable file never
// throws — the module falls back to the built-in default below, which
// carries the same ids as config/stores.json.
import 'server-only';

import { readFileSync } from 'node:fs';
import path from 'node:path';

export type Store = {
  id: string;
  code: string;
  name: string;
};

export type Till = {
  id: string;
  storeId: string;
  code: string;
  label: string;
};

/** Built-in fallback — ids match config/stores.json. */
export const DEFAULT_STORE: Store = {
  id: '146055e9-70a3-4b7e-8cfb-456dc86687f5',
  code: 'MAIN-ROAD',
  name: 'Main Road',
};

/** Built-in fallback — ids match config/stores.json. */
export const DEFAULT_TILL: Till = {
  id: 'a3e177e8-5f42-4b2b-9281-4cf49f8e447c',
  storeId: DEFAULT_STORE.id,
  code: 'TILL-1',
  label: 'Till 1',
};

type StoreWithTills = Store & { tills: Till[] };

function defaultStores(): StoreWithTills[] {
  return [
    {
      ...DEFAULT_STORE,
      tills: [
        { ...DEFAULT_TILL },
        {
          id: 'c6751bc6-dd30-46a0-83d8-4f69ae4375f8',
          storeId: DEFAULT_STORE.id,
          code: 'TILL-2',
          label: 'Till 2',
        },
      ],
    },
  ];
}

function isRecord(value: unknown): value is Record<string, unknown> {
  return typeof value === 'object' && value !== null;
}

/** Parse and validate the config file; returns null when it is unusable. */
function parseStoreConfig(raw: string): StoreWithTills[] | null {
  let parsed: unknown;
  try {
    parsed = JSON.parse(raw) as unknown;
  } catch {
    return null;
  }
  if (!isRecord(parsed) || !Array.isArray(parsed.stores)) return null;
  const stores: StoreWithTills[] = [];
  for (const store of parsed.stores) {
    if (
      !isRecord(store) ||
      typeof store.id !== 'string' ||
      typeof store.code !== 'string' ||
      typeof store.name !== 'string' ||
      !Array.isArray(store.tills)
    ) {
      return null;
    }
    const tills: Till[] = [];
    for (const till of store.tills) {
      if (
        !isRecord(till) ||
        typeof till.id !== 'string' ||
        typeof till.code !== 'string' ||
        typeof till.label !== 'string'
      ) {
        return null;
      }
      tills.push({
        id: till.id,
        storeId: store.id,
        code: till.code,
        label: till.label,
      });
    }
    stores.push({ id: store.id, code: store.code, name: store.name, tills });
  }
  return stores.length > 0 ? stores : null;
}

export interface IStoreDirectory {
  getStores(): Promise<Store[]>;
  getTills(storeId: string): Promise<Till[]>;
  getDefaultStore(): Promise<Store>;
  getDefaultTill(storeId: string): Promise<Till>;
}

export class ConfigStoreDirectory implements IStoreDirectory {
  private readonly stores: StoreWithTills[];

  /**
   * @param configPath Optional explicit path to the config file (used by
   * tests). Otherwise ANAYA_STORE_CONFIG_PATH, else <app root>/config/stores.json.
   */
  constructor(configPath?: string) {
    const resolvedPath =
      configPath ??
      process.env.ANAYA_STORE_CONFIG_PATH ??
      path.join(process.cwd(), 'config', 'stores.json');
    let loaded: StoreWithTills[] | null = null;
    try {
      // The path is one config file under the app root (or an explicit env
      // override); Turbopack cannot prove that statically, so tracing is
      // opted out for this single read.
      loaded = parseStoreConfig(
        readFileSync(/* turbopackIgnore: true */ resolvedPath, 'utf8'),
      );
    } catch {
      loaded = null;
    }
    this.stores = loaded ?? defaultStores();
  }

  async getStores(): Promise<Store[]> {
    return this.stores.map(({ id, code, name }) => ({ id, code, name }));
  }

  async getTills(storeId: string): Promise<Till[]> {
    const store = this.stores.find((s) => s.id === storeId);
    return (store?.tills ?? []).map((till) => ({ ...till }));
  }

  async getDefaultStore(): Promise<Store> {
    const first = this.stores[0];
    return { id: first.id, code: first.code, name: first.name };
  }

  async getDefaultTill(storeId: string): Promise<Till> {
    const store = this.stores.find((s) => s.id === storeId);
    const first = store?.tills[0];
    return first ? { ...first } : { ...DEFAULT_TILL };
  }
}

export function getStoreDirectory(): IStoreDirectory {
  return new ConfigStoreDirectory();
}
