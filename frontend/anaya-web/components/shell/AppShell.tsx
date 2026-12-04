import { DEMO } from "@/lib/demo-data";

import LeftNav from "./LeftNav";
import TopBar from "./TopBar";

/**
 * App shell for every authenticated page: sticky top bar, grouped left nav,
 * and the page content. Server Component — interactivity lives in TopBar
 * (search) and LeftNav (mobile menu, active link) only.
 *
 * Context values come from lib/demo-data.ts until the session/tenant API
 * lands — they are the established demo figures, nothing invented.
 */
export default function AppShell({ children }: { children: React.ReactNode }) {
  return (
    <div className="flex min-h-screen flex-col bg-shell text-ink">
      <TopBar
        tenant={DEMO.tenant.name}
        company={`${DEMO.store.name} · INR`}
        roleLabel="Owner"
        userName={DEMO.user.name}
        notificationCount={DEMO.approvalsPending.owner}
      />
      <div className="flex flex-1 flex-col items-start md:flex-row">
        <LeftNav />
        <main className="w-full min-w-0 flex-1 px-4 py-4 md:max-w-[1180px] md:px-6 md:py-6">
          {children}
        </main>
      </div>
    </div>
  );
}
