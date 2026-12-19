'use client';

// Registers the PWA service worker and surfaces install/update state
// (S-E4.1). Registration failure is shown, not swallowed: without the
// worker the shell cannot open offline.
import { useEffect, useState } from 'react';
import { requestPersistentStorage } from '@/lib/idb';

type InstallPromptEvent = Event & {
  prompt: () => Promise<void>;
  userChoice: Promise<{ outcome: string }>;
};

export default function ServiceWorkerRegister() {
  const [installPrompt, setInstallPrompt] =
    useState<InstallPromptEvent | null>(null);
  const [updateReady, setUpdateReady] = useState(false);
  const [swError, setSwError] = useState<string | null>(null);

  useEffect(() => {
    void requestPersistentStorage();
    if (!('serviceWorker' in navigator)) return;
    navigator.serviceWorker
      .register('/sw.js')
      .then((registration) => {
        registration.addEventListener('updatefound', () => {
          const worker = registration.installing;
          worker?.addEventListener('statechange', () => {
            if (worker.state === 'installed' && navigator.serviceWorker.controller) {
              setUpdateReady(true);
            }
          });
        });
      })
      .catch((error: unknown) => {
        setSwError(
          error instanceof Error ? error.message : 'Service worker failed.',
        );
      });
    const onPrompt = (event: Event) => {
      event.preventDefault();
      setInstallPrompt(event as InstallPromptEvent);
    };
    window.addEventListener('beforeinstallprompt', onPrompt);
    return () => window.removeEventListener('beforeinstallprompt', onPrompt);
  }, []);

  if (!installPrompt && !updateReady && !swError) return null;
  return (
    <div className="fixed bottom-4 right-4 z-50 flex flex-col gap-2">
      {swError ? (
        <p role="alert" className="rounded-lg border border-red-900 bg-red-950/90 px-4 py-2 text-sm text-red-200">
          Offline shell unavailable: {swError}
        </p>
      ) : null}
      {updateReady ? (
        <button
          type="button"
          className="rounded-lg bg-teal-500 px-4 py-2 text-sm font-semibold text-[#0b1220] hover:bg-teal-400"
          onClick={() => window.location.reload()}
        >
          New version ready — reload
        </button>
      ) : null}
      {installPrompt ? (
        <button
          type="button"
          className="rounded-lg bg-teal-500 px-4 py-2 text-sm font-semibold text-[#0b1220] hover:bg-teal-400"
          onClick={() => {
            void installPrompt.prompt();
            setInstallPrompt(null);
          }}
        >
          Install Anaya POS on this device
        </button>
      ) : null}
    </div>
  );
}
