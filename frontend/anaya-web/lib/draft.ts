'use client';
// Slice B: form-draft persistence for long forms. Drafts are device-local
// UI state only (localStorage) — never business truth; the server stays
// authority and a saved draft is cleared on successful submit.
import { useState, useSyncExternalStore } from 'react';

const PREFIX = 'anaya-draft:';
export function readDraft<T>(key: string): T | null {
  try {
    const raw = window.localStorage.getItem(PREFIX + key);
    return raw ? (JSON.parse(raw) as T) : null;
  } catch { return null; }
}
export function writeDraft<T>(key: string, value: T): void {
  try { window.localStorage.setItem(PREFIX + key, JSON.stringify(value)); } catch { /* quota: draft is best-effort */ }
}
export function clearDraft(key: string): void {
  try { window.localStorage.removeItem(PREFIX + key); } catch { /* ignore */ }
}

/** useState persisted to localStorage under `key`, restored after refresh.
 * `initial` is used until the stored draft loads (avoids hydration drift). */
export function useFormDraft<T>(key: string, initial: T): [T, (v: T | ((p: T) => T)) => void, () => void, boolean] {
  // Hydration-safe restore: server/first paint use `initial`; once
  // mounted, an untouched form shows the stored draft. First edit
  // switches to state and persists from then on.
  const mounted = useSyncExternalStore(
    () => () => {}, () => true, () => false);
  const [value, setValueState] = useState<T>(initial);
  const [touched, setTouched] = useState(false);
  const [cleared, setCleared] = useState(false);
  const draft = mounted && !touched && !cleared ? readDraft<T>(key) : null;
  const shown = draft ?? value;
  const setValue = (v: T | ((p: T) => T)) => {
    const next = typeof v === 'function'
      ? (v as (p: T) => T)(shown) : v;
    setTouched(true);
    setCleared(false);
    setValueState(next);
    writeDraft(key, next);
  };
  const clear = () => { clearDraft(key); setCleared(true); setTouched(false); };
  return [shown, setValue, clear, draft !== null];
}
