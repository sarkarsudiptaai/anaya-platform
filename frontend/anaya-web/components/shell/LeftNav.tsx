"use client";

import Link from "next/link";
import { usePathname } from "next/navigation";
import { useState, useSyncExternalStore } from "react";


// Slice 14 (S-E11.20): nav is generated from the module registry
// (lib/search-shared) — same source as global search, permission-gated.
import { MODULE_REGISTRY, readRecents, recordRecent, visibleRecents } from "@/lib/search-shared";
import { readLocale, subscribeLocale, t, translateLabel, type Locale } from "@/lib/i18n";

type NavItem = {
  label: string;
  href: string;
  badge?: number;
  placeholder?: boolean;
  permission?: string;
};

function canSee(permissions: string[], permission?: string): boolean {
  if (!permission) return true;
  if (permissions.includes(permission)) return true;
  return (
    permissions.includes("pos.write") &&
    ["pos.sell", "pos.day.open", "pos.sync.write"].includes(permission)
  );
}

type NavGroup = {
  heading: string | null;
  items: NavItem[];
};

const NAV_GROUPS: NavGroup[] = (() => {
  const groups: NavGroup[] = [];
  for (const entry of MODULE_REGISTRY) {
    let group = groups.find((g) => g.heading === entry.group);
    if (!group) {
      group = { heading: entry.group, items: [] };
      groups.push(group);
    }
    group.items.push({
      label: entry.label, href: entry.href, permission: entry.permission,
    });
  }
  return groups;
})();

function NavLink({ item, active, locale }: { item: NavItem; active: boolean; locale: Locale }) {
  const className = `flex items-center justify-between gap-1.5 rounded-r-md border-l-[3px] px-2.5 py-[7px] text-sm no-underline ${
    active
      ? "border-accent bg-panel-border text-ink-strong"
      : "border-transparent text-nav-ink hover:bg-panel-border hover:text-ink-strong"
  }`;
  const inner = (
    <>
      <span className="flex items-center gap-1.5">
        {translateLabel(locale, item.label)}
        {item.placeholder ? (
          <span className="text-[11px] font-normal text-faint">Soon</span>
        ) : null}
      </span>
      {item.badge !== undefined ? (
        <span
          className={`rounded-full border border-panel-border px-1.5 py-px text-[11px] font-bold ${
            active ? "bg-accent text-shell" : "bg-panel text-ink"
          }`}
        >
          {item.badge}
        </span>
      ) : null}
    </>
  );
  if (item.placeholder) {
    return (
      <a href={item.href} title="Not built yet" className={className}>
        {inner}
      </a>
    );
  }
  return (
    <Link href={item.href} className={className} aria-current={active ? "page" : undefined}
      onClick={() => recordRecent(item.href)}>
      {inner}
    </Link>
  );
}

/**
 * Grouped left nav. Desktop: sticky 240px sidebar. Tablet/phone: collapses
 * to a "Menu" button above the content (same page adapts — no separate
 * phone layout). Only Home points at a real route so far; every other link
 * is a '#' placeholder marked "Soon" until its screen is built.
 */
export default function LeftNav({
  permissions = [],
  signedIn = false,
}: {
  permissions?: string[];
  signedIn?: boolean;
}) {
  const pathname = usePathname();
  const locale = useSyncExternalStore(subscribeLocale, readLocale, () => "en" as Locale);
  const [open, setOpen] = useState(false);
  const [recents] = useState<string[]>(() =>
    typeof window === "undefined" ? [] : readRecents());

  function isActive(item: NavItem): boolean {
    if (item.placeholder) return false;
    if (pathname === item.href) return true;
    // Any dashboard page keeps Home highlighted.
    return item.href === "/app/dashboard" && pathname.startsWith("/app/dashboard/");
  }

  return (
    <div className="w-full shrink-0 md:w-60">
      <button
        type="button"
        onClick={() => setOpen((value) => !value)}
        aria-expanded={open}
        aria-controls="anaya-left-nav"
        className="flex w-full items-center justify-between border-b border-panel-border bg-nav px-4 py-3 text-sm font-semibold text-ink md:hidden"
      >
        {t(locale, "menu")}
        <span aria-hidden="true">{open ? "▴" : "▾"}</span>
      </button>
      <nav
        id="anaya-left-nav"
        aria-label="Main"
        className={`${
          open ? "block" : "hidden"
        } bg-nav px-3 pb-5 pt-3 md:sticky md:top-14 md:block md:max-h-[calc(100vh-3.5rem)] md:overflow-y-auto`}
      >
        {NAV_GROUPS.map((group) => {
          // Signed-in users see only what their permissions allow; the
          // demo entry (no session) sees the full map, labelled demo.
          const items = signedIn
            ? group.items.filter((item) => canSee(permissions, item.permission))
            : group.items;
          if (items.length === 0) return null;
          return (
            <div key={group.heading ?? "home"}>
              {group.heading ? (
                <h4 className="mx-2 mb-1.5 mt-[18px] text-[11px] uppercase tracking-[1.5px] text-faint first:mt-0">
                  {translateLabel(locale, group.heading)}
                </h4>
              ) : null}
              {items.map((item) => (
                <NavLink key={item.label} item={item} active={isActive(item)} locale={locale} />
              ))}
            </div>
          );
        })}
        {visibleRecents(recents, permissions, signedIn).length > 0 && (
          <div>
            <h4 className="mx-2 mb-1.5 mt-[18px] text-[11px] uppercase tracking-[1.5px] text-faint">
              {t(locale, "recent")}
            </h4>
            {visibleRecents(recents, permissions, signedIn).map((entry) => (
              <NavLink key={entry.href} item={{ label: entry.label, href: entry.href }}
                active={pathname === entry.href} locale={locale} />
            ))}
          </div>
        )}
        <div className="mx-2 mt-5 border-t border-panel-border pt-3 text-[13px] text-muted">
          <span
            className="mr-1.5 inline-block h-2 w-2 rounded-full bg-success"
            aria-hidden="true"
          />
          {t(locale, "allSystemsNormal")}
        </div>
      </nav>
    </div>
  );
}
