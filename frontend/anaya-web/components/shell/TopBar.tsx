"use client";

import Link from "next/link";
import { useEffect, useRef, useState, useSyncExternalStore } from "react";
import SyncBadge from "./SyncBadge";
import { useRouter } from "next/navigation";
import { readLocale, storeLocale, subscribeLocale, t, type Locale } from "@/lib/i18n";

export type TopBarProps = {
  tenant: string;
  company: string;
  roleLabel: string;
  userName: string;
  notificationCount: number;
};

/** Initials from a display name, e.g. "Anaya Admin" -> "AA". */
function initials(name: string): string {
  const parts = name.trim().split(/\s+/).filter(Boolean);
  const first = parts[0]?.[0] ?? "";
  const second = parts[1]?.[0] ?? "";
  return `${first}${second}`.toUpperCase() || "A";
}

function BellIcon() {
  return (
    <svg
      viewBox="0 0 24 24"
      width="18"
      height="18"
      fill="none"
      stroke="currentColor"
      strokeWidth="2"
      strokeLinecap="round"
      strokeLinejoin="round"
      aria-hidden="true"
    >
      <path d="M18 8a6 6 0 0 0-12 0c0 7-3 9-3 9h18s-3-2-3-9" />
      <path d="M13.7 21a2 2 0 0 1-3.4 0" />
    </svg>
  );
}

function Switcher({
  label,
  value,
  href,
  placeholder,
}: {
  label: string;
  value: string;
  href: string;
  placeholder?: boolean;
}) {
  const inner = (
    <>
      <span className="block text-[10px] tracking-[1.5px] text-muted">
        {label}
      </span>
      <span className="block text-sm font-semibold leading-tight">
        {value}
      </span>
    </>
  );
  const className =
    "block rounded-lg border border-panel-border bg-panel px-3 py-1.5 text-ink no-underline";
  if (placeholder) {
    return (
      <a href={href} title="Not built yet" className={className}>
        {inner}
      </a>
    );
  }
  return (
    <Link href={href} className={className}>
      {inner}
    </Link>
  );
}

/**
 * Top bar: brand mark, search (Ctrl/Cmd+K focuses it), TENANT / COMPANY /
 * ROLE switcher pills, notification bell, avatar. Search routes to /app/search (module registry + entity routing).
 */
export default function TopBar({
  tenant,
  company,
  roleLabel,
  userName,
  notificationCount,
}: TopBarProps) {
  const [query, setQuery] = useState("");
  const locale = useSyncExternalStore(subscribeLocale, readLocale, () => "en" as Locale);
  const [theme, setTheme] = useState<"dark" | "light">(() => {
    if (typeof window === "undefined") return "dark";
    const stored = window.localStorage.getItem("anaya-theme");
    return stored === "light" ? "light" : "dark";
  });
  const searchRef = useRef<HTMLInputElement>(null);
  const router = useRouter();
  useEffect(() => {
    document.documentElement.dataset.theme = theme;
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);
  const toggleTheme = () => {
    const next = theme === "dark" ? "light" : "dark";
    setTheme(next);
    document.documentElement.dataset.theme = next;
    try { window.localStorage.setItem("anaya-theme", next); } catch { /* pref */ }
  };
  const toggleLocale = () => {
    const next: Locale = locale === "en" ? "hi" : "en";
    storeLocale(next);
    router.refresh();
  };

  useEffect(() => {
    function onKeyDown(event: KeyboardEvent) {
      if ((event.ctrlKey || event.metaKey) && event.key.toLowerCase() === "k") {
        event.preventDefault();
        searchRef.current?.focus();
      }
    }
    window.addEventListener("keydown", onKeyDown);
    return () => window.removeEventListener("keydown", onKeyDown);
  }, []);

  return (
    <header className="sticky top-0 z-20 flex flex-wrap items-center gap-3 border-b border-panel-border bg-shell px-4 py-2.5">
      <Link
        href="/app/dashboard/owner"
        className="flex items-center gap-2.5 text-ink-strong no-underline"
      >
        <span className="flex h-[34px] w-[34px] items-center justify-center rounded-lg bg-accent text-[19px] font-extrabold text-shell">
          A
        </span>
        <span>
          <span className="block text-lg font-bold leading-tight">
            Anaya Living
          </span>
          <span className="block text-[10px] tracking-[2px] text-muted">
            {process.env.NEXT_PUBLIC_ANAYA_ENV ?? "PRODUCTION"}
          </span>
        </span>
      </Link>

      <div className="order-3 flex min-w-[200px] flex-1 basis-full items-center justify-between gap-2 rounded-lg border border-panel-border bg-panel px-3 py-2 text-sm text-muted sm:order-none sm:max-w-[480px] sm:basis-auto">
        <input
          ref={searchRef}
          type="search"
          value={query}
          onChange={(event) => setQuery(event.target.value)}
          onKeyDown={(event) => {
            if (event.key === "Enter") {
              event.preventDefault();
              router.push(`/app/search?q=${encodeURIComponent(query)}`);
            }
          }}
          placeholder={t(locale, "search")}
          aria-label={t(locale, "search")}
          className="w-full min-w-0 bg-transparent text-sm text-ink outline-none placeholder:text-muted"
        />
        <kbd className="whitespace-nowrap rounded border border-panel-border px-1.5 py-px text-[11px] text-muted">
          Ctrl K
        </kbd>
      </div>

      <div className="ml-auto flex flex-wrap items-center gap-2.5">
        <SyncBadge />
        <Switcher label={t(locale, "tenant")} value={tenant} href="/app/dashboard/owner" />
        <Switcher
          label={t(locale, "company")}
          value={company}
          href="#"
          placeholder
        />
        <Switcher label={t(locale, "role")} value={roleLabel} href="/app/dashboard/owner" />
        <button type="button" onClick={toggleTheme}
          aria-label={`${t(locale, "theme")}: ${theme}`}
          className="flex h-9 items-center justify-center rounded-full border border-panel-border bg-panel px-2 text-xs text-ink focus-visible:ring-2 focus-visible:ring-teal-400">
          {theme === "dark" ? t(locale, "light") : t(locale, "dark")}
        </button>
        <button type="button" onClick={toggleLocale}
          aria-label={`${t(locale, "language")}: ${locale}`}
          className="flex h-9 items-center justify-center rounded-full border border-panel-border bg-panel px-2 text-xs text-ink focus-visible:ring-2 focus-visible:ring-teal-400">
          {locale === "en" ? "हिंदी" : "EN"}
        </button>
        <button
          type="button"
          aria-label={`${notificationCount} ${t(locale, "notifications")}`}
          className="relative flex h-9 w-9 items-center justify-center rounded-full border border-panel-border bg-panel text-ink"
        >
          <BellIcon />
          {notificationCount > 0 ? (
            <span className="absolute -right-1.5 -top-1.5 flex h-[18px] min-w-[18px] items-center justify-center rounded-full bg-danger px-1 text-[11px] font-bold text-white">
              {notificationCount}
            </span>
          ) : null}
        </button>
        <span
          className="flex h-9 w-9 items-center justify-center rounded-full bg-accent text-[13px] font-bold text-shell"
          title={userName}
        >
          {initials(userName)}
        </span>
        {/* POST, not a link: sign-out revokes the refresh token at
            Identity and must not be triggerable cross-site by a GET. */}
        <form method="post" action="/auth/logout">
          <button
            type="submit"
            className="flex h-9 items-center justify-center rounded-full border border-panel-border bg-panel px-3 text-xs font-semibold text-ink hover:text-ink-strong focus-visible:ring-2 focus-visible:ring-teal-400"
          >
            {t(locale, "signOut")}
          </button>
        </form>
      </div>
    </header>
  );
}
