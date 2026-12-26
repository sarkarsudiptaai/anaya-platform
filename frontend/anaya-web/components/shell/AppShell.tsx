import { DEMO } from "@/lib/demo-data";
import { getSessionUser } from "@/lib/auth";
import { hasPermission, roleLabel } from "@/lib/session";

import AssistantPanel from "@/components/assistant/AssistantPanel";
import LeftNav from "./LeftNav";
import TopBar from "./TopBar";

/**
 * App shell for every authenticated page (Slice 3, S-E11.1): the shell
 * knows the real user/role/permissions from JWT claims. Demo identity is
 * shown only when there is no session (demo entry), labelled as such.
 * Nav items are permission-gated; services still enforce every call.
 */
export default async function AppShell({ children }: { children: React.ReactNode }) {
  const session = await getSessionUser();
  const permissions = session?.permissions ?? [];
  return (
    <div className="flex min-h-screen flex-col bg-shell text-ink">
      <a href="#main-content"
        className="sr-only focus:not-sr-only focus:absolute focus:left-2 focus:top-2 focus:z-50 focus:rounded focus:bg-accent focus:px-3 focus:py-2 focus:text-shell">
        Skip to main content
      </a>
      <TopBar
        tenant={DEMO.tenant.name}
        company={
          session
            ? session.storeIds.length > 0
              ? `${session.storeIds.length} store${session.storeIds.length === 1 ? "" : "s"} assigned · INR`
              : hasPermission(session, "pos.store.unrestricted")
                ? "All stores · INR"
                : "No store assigned · INR"
            : `${DEMO.store.name} · INR (demo)`
        }
        roleLabel={session ? roleLabel(session) : "Demo"}
        userName={session ? session.name : DEMO.user.name}
        notificationCount={DEMO.approvalsPending.owner}
      />
      <div className="flex flex-1 flex-col items-start md:flex-row">
        <LeftNav permissions={permissions} signedIn={session !== null} />
        <main id="main-content" tabIndex={-1} className="w-full min-w-0 flex-1 px-4 py-4 md:max-w-[1180px] md:px-6 md:py-6">
          {children}
        </main>
      </div>
      <AssistantPanel permissions={permissions} signedIn={session !== null} />
    </div>
  );
}
