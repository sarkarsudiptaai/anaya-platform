// Minimal layout for the entry journey (login / signup / setup steps).
// Deliberately NO app shell here — no top bar, no left nav. Centred card
// on the same dark theme as the shell.
import Link from 'next/link';
import type { ReactNode } from 'react';

export default function AuthLayout({ children }: { children: ReactNode }) {
  return (
    <div className="flex min-h-screen flex-col bg-[#0b1220] text-slate-100">
      <header className="px-6 py-4">
        <Link href="/" className="flex items-center gap-2 text-lg font-semibold text-white">
          <span className="flex h-8 w-8 items-center justify-center rounded-lg bg-blue-600 text-base font-bold">
            A
          </span>
          Anaya Living
        </Link>
      </header>
      <main className="flex flex-1 items-start justify-center px-4 py-8">
        <div className="w-full max-w-md rounded-xl border border-[#1e2a45] bg-[#111a2e] p-6 sm:p-8">
          {children}
        </div>
      </main>
      <footer className="py-6 text-center text-sm text-slate-500">
        Anaya Living — run your shop in one place.
      </footer>
    </div>
  );
}
