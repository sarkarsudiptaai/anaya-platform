import { Suspense } from "react";

import AppShell from "@/components/shell/AppShell";

/**
 * Layout for the authenticated app area (the literal `app` URL segment).
 * Wraps every page under it in the AppShell. The shell reads the session
 * cookie (request-time), so it streams behind Suspense (Next 16).
 */
export default function AppLayout({ children }: { children: React.ReactNode }) {
  return (
    <Suspense fallback={<p className="px-6 py-6 text-sm text-slate-400">Loading…</p>}>
      <AppShell>{children}</AppShell>
    </Suspense>
  );
}
