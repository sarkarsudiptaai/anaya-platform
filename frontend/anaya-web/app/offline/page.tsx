// Offline fallback shell (S-E4.1): served by the service worker when a
// navigation cannot reach the server and no cached page exists. Queue
// and master pack live in IndexedDB on this device; nothing here posts
// money — sync happens through ingestion when the connection returns.
export default function OfflinePage() {
  return (
    <main className="mx-auto flex min-h-full max-w-xl flex-col justify-center px-6 py-16">
      <h1 className="text-2xl font-bold text-white">You are offline</h1>
      <p className="mt-3 text-sm leading-6 text-slate-300">
        Anaya POS keeps selling from the master pack stored on this device.
        Offline sales are queued durably on the device and sync to the
        server — with an acknowledgement for every document — when the
        connection returns. Nothing queued is lost by closing the app.
      </p>
      <p className="mt-3 text-sm leading-6 text-slate-300">
        If the till screen was open before the connection dropped, go back
        to it and continue. Otherwise reconnect once so the till can load,
        then it will open offline.
      </p>
      <a
        href="/app/pos/sell"
        className="mt-6 inline-block rounded-lg bg-teal-500 px-4 py-2 text-center font-semibold text-[#0b1220] hover:bg-teal-400"
      >
        Open the till
      </a>
    </main>
  );
}
