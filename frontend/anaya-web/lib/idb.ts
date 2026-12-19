// Durable browser storage for the offline till (Slice 5, S-E4.1).
//
// IndexedDB, not localStorage: writes are transaction-confirmed (the
// promise resolves only on tx.oncomplete), quota/denied failures REJECT
// with OfflineStorageError so the till can alarm instead of silently
// losing a paid sale, and capacity is far beyond localStorage's ~5MB.
//
// Encrypted-at-rest decision (recorded, S-E4.1): the queue/pack/device
// credential rely on the browser profile + OS account + device lock;
// app-level encryption with a key stored beside the data would not add
// real protection and would risk unrecoverable queues. The device
// credential is a revocable bearer secret (hash at rest server-side);
// revoke on loss. Revisit if a managed-device/keystore story lands.
//
// Client-safe: no server imports. The IDBFactory is injectable for tests.

export class OfflineStorageError extends Error {
  readonly causeName: string;
  constructor(message: string, causeName = 'UnknownError') {
    super(message);
    this.name = 'OfflineStorageError';
    this.causeName = causeName;
  }
}

export interface KvStore {
  get<T>(key: string): Promise<T | null>;
  put<T>(key: string, value: T): Promise<void>;
  delete(key: string): Promise<void>;
  all<T>(): Promise<T[]>;
  clear(): Promise<void>;
}

/** In-memory store for tests and non-browser rendering. */
export class MemoryKvStore implements KvStore {
  private readonly map = new Map<string, unknown>();
  async get<T>(key: string): Promise<T | null> {
    return (this.map.get(key) as T | undefined) ?? null;
  }
  async put<T>(key: string, value: T): Promise<void> {
    this.map.set(key, structuredClone(value));
  }
  async delete(key: string): Promise<void> {
    this.map.delete(key);
  }
  async all<T>(): Promise<T[]> {
    return [...this.map.values()].map((v) => structuredClone(v) as T);
  }
  async clear(): Promise<void> {
    this.map.clear();
  }
}

export const IDB_NAME = 'anaya-pos';
export const IDB_VERSION = 1;
export const IDB_STORES = ['queue', 'pack', 'meta', 'device'] as const;
export type IdbStoreName = (typeof IDB_STORES)[number];

function requestToPromise<T>(request: IDBRequest<T>): Promise<T> {
  return new Promise((resolve, reject) => {
    request.onsuccess = () => resolve(request.result);
    request.onerror = () =>
      reject(
        new OfflineStorageError(
          `IndexedDB request failed: ${request.error?.message ?? 'unknown'}`,
          request.error?.name ?? 'UnknownError',
        ),
      );
  });
}

/** One object store in the anaya-pos database, write-confirmed. */
export class IndexedDbKvStore implements KvStore {
  private dbPromise: Promise<IDBDatabase> | null = null;

  constructor(
    private readonly storeName: IdbStoreName,
    private readonly factory: IDBFactory | undefined =
      typeof indexedDB !== 'undefined' ? indexedDB : undefined,
  ) {}

  private open(): Promise<IDBDatabase> {
    if (!this.factory) {
      return Promise.reject(
        new OfflineStorageError(
          'IndexedDB is not available in this browser — offline sales cannot be stored safely.',
          'NotSupportedError',
        ),
      );
    }
    if (!this.dbPromise) {
      const factory = this.factory;
      this.dbPromise = new Promise((resolve, reject) => {
        const request = factory.open(IDB_NAME, IDB_VERSION);
        request.onupgradeneeded = () => {
          const db = request.result;
          for (const store of IDB_STORES) {
            if (!db.objectStoreNames.contains(store)) {
              db.createObjectStore(store);
            }
          }
        };
        request.onsuccess = () => resolve(request.result);
        request.onerror = () =>
          reject(
            new OfflineStorageError(
              `Could not open offline storage: ${request.error?.message ?? 'unknown'}`,
              request.error?.name ?? 'UnknownError',
            ),
          );
        request.onblocked = () =>
          reject(
            new OfflineStorageError(
              'Offline storage is blocked by another tab — close other Anaya tabs and retry.',
              'BlockedError',
            ),
          );
      });
      // A failed open must not poison later attempts.
      this.dbPromise.catch(() => {
        this.dbPromise = null;
      });
    }
    return this.dbPromise;
  }

  private async transact<T>(
    mode: IDBTransactionMode,
    work: (store: IDBObjectStore) => IDBRequest<T> | null,
  ): Promise<T> {
    const db = await this.open();
    return new Promise<T>((resolve, reject) => {
      const tx = db.transaction(this.storeName, mode);
      const store = tx.objectStore(this.storeName);
      let request: IDBRequest<T> | null = null;
      try {
        request = work(store);
      } catch (error) {
        reject(
          new OfflineStorageError(
            `Offline storage write failed: ${error instanceof Error ? error.message : 'unknown'}`,
            error instanceof DOMException ? error.name : 'UnknownError',
          ),
        );
        return;
      }
      // Write-confirmed: resolve only when the transaction commits.
      tx.oncomplete = () => resolve(request?.result as T);
      tx.onerror = () =>
        reject(
          new OfflineStorageError(
            tx.error?.name === 'QuotaExceededError'
              ? 'Device storage is full — the sale was NOT saved. Free space or sync the queue before selling offline.'
              : `Offline storage failed: ${tx.error?.message ?? 'unknown'}`,
            tx.error?.name ?? 'UnknownError',
          ),
        );
      tx.onabort = () =>
        reject(
          new OfflineStorageError(
            'Offline storage transaction was aborted — nothing was saved.',
            tx.error?.name ?? 'AbortError',
          ),
        );
    });
  }

  async get<T>(key: string): Promise<T | null> {
    const value = await this.transact('readonly', (store) =>
      store.get(key) as IDBRequest<T | undefined>,
    );
    return value ?? null;
  }

  async put<T>(key: string, value: T): Promise<void> {
    await this.transact('readwrite', (store) => store.put(value, key));
  }

  async delete(key: string): Promise<void> {
    await this.transact('readwrite', (store) => store.delete(key));
  }

  async all<T>(): Promise<T[]> {
    return this.transact('readonly', (store) =>
      store.getAll() as IDBRequest<T[]>,
    );
  }

  async clear(): Promise<void> {
    await this.transact('readwrite', (store) => store.clear());
  }
}

export { requestToPromise };

/** Shared store instances for the till (one DB, four stores). */
export const queueStore: KvStore = new IndexedDbKvStore('queue');
export const packStore: KvStore = new IndexedDbKvStore('pack');
export const metaStore: KvStore = new IndexedDbKvStore('meta');
export const deviceStore: KvStore = new IndexedDbKvStore('device');

/** Ask the browser to keep our storage (best effort, never throws). */
export async function requestPersistentStorage(): Promise<boolean> {
  try {
    if (typeof navigator !== 'undefined' && navigator.storage?.persist) {
      return await navigator.storage.persist();
    }
  } catch {
    // Persistence is a hint; the queue still works without it.
  }
  return false;
}

export async function storageEstimate(): Promise<{
  usage: number;
  quota: number;
} | null> {
  try {
    if (typeof navigator !== 'undefined' && navigator.storage?.estimate) {
      const estimate = await navigator.storage.estimate();
      return { usage: estimate.usage ?? 0, quota: estimate.quota ?? 0 };
    }
  } catch {
    return null;
  }
  return null;
}
