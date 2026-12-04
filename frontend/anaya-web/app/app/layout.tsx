import AppShell from "@/components/shell/AppShell";

/**
 * Layout for the authenticated app area (the literal `app` URL segment).
 * Wraps every page under it in the AppShell.
 */
export default function AppLayout({ children }: { children: React.ReactNode }) {
  return <AppShell>{children}</AppShell>;
}
