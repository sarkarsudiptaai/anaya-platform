"use client";

import Link from "next/link";
import { usePathname } from "next/navigation";
import { useState } from "react";


type NavItem = {
  label: string;
  href: string;
  badge?: number;
  /** Screens not built yet link to '#' and are marked "Soon". */
  placeholder?: boolean;
  /** Permission required to see this item (S-E11.1). Legacy pos.write
   * implies pos.sell/pos.day.open only, mirroring the backend. */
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

const NAV_GROUPS: NavGroup[] = [
  {
    heading: null,
    items: [
      { label: "Home", href: "/app/dashboard/owner" },
      {
        label: "Approvals",
        href: "/app/admin",
        permission: "platform.approval.act",
      },
      { label: "All sections", href: "#", placeholder: true },
    ],
  },
  {
    heading: "Till",
    items: [
      { label: "Sell at POS", href: "/app/pos/sell", permission: "pos.sell" },
      { label: "Handle a return", href: "/app/pos/return", permission: "returns.read" },
      { label: "Close the day", href: "/app/pos/close-day", permission: "pos.day.close" },
    ],
  },
  {
    heading: "Customers",
    items: [
      { label: "Customers & loyalty", href: "/app/customers", permission: "customer.read" },
    ],
  },
  {
    heading: "Orders & delivery",
    items: [
      { label: "Orders, POD & settlement", href: "/app/orders", permission: "orders.read" },
    ],
  },
  {
    heading: "Stock",
    items: [
      { label: "Receive stock", href: "/app/stock/receive", permission: "procurement.read" },
      { label: "Check stock", href: "/app/stock/check", permission: "inventory.read" },
      { label: "Stock depth", href: "/app/stock/depth", permission: "inventory.read" },
      { label: "Handheld scanning", href: "/app/handheld", permission: "pos.handheld.read" },
    ],
  },
  {
    heading: "Money",
    items: [
      { label: "Finance books", href: "/app/finance", permission: "finance.read" },
      { label: "GST & ITC", href: "/app/gst", permission: "gst.read" },
    ],
  },
  {
    heading: "Data & Insight",
    items: [
      { label: "Catalog", href: "/app/catalog", permission: "catalog.read" },
      { label: "Planning & forecast", href: "/app/planning", permission: "planning.read" },
      { label: "Exceptions & approvals", href: "/app/exceptions", permission: "exceptions.read" },
      { label: "Business reports", href: "/app/reporting", permission: "reporting.read" },
      { label: "Production", href: "/app/production", permission: "production.read" },
      { label: "Documents", href: "#", placeholder: true },
    ],
  },
  {
    heading: "Platform",
    items: [
      { label: "Administration & config", href: "/app/admin", permission: "platform.config.read" },
      { label: "How it connects", href: "#", placeholder: true },
    ],
  },
  {
    heading: "Administration & Operations",
    items: [
      { label: "Shops & companies", href: "#", placeholder: true },
      { label: "Team & roles", href: "#", placeholder: true },
      { label: "Tills & devices", href: "/app/devices", permission: "pos.device.read" },
      { label: "Settings & templates", href: "/app/admin", permission: "platform.config.read" },
    ],
  },
];

function NavLink({ item, active }: { item: NavItem; active: boolean }) {
  const className = `flex items-center justify-between gap-1.5 rounded-r-md border-l-[3px] px-2.5 py-[7px] text-sm no-underline ${
    active
      ? "border-accent bg-panel-border text-ink-strong"
      : "border-transparent text-nav-ink hover:bg-panel-border hover:text-ink-strong"
  }`;
  const inner = (
    <>
      <span className="flex items-center gap-1.5">
        {item.label}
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
    <Link href={item.href} className={className} aria-current={active ? "page" : undefined}>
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
  const [open, setOpen] = useState(false);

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
        Menu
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
                  {group.heading}
                </h4>
              ) : null}
              {items.map((item) => (
                <NavLink key={item.label} item={item} active={isActive(item)} />
              ))}
            </div>
          );
        })}
        <div className="mx-2 mt-5 border-t border-panel-border pt-3 text-[13px] text-muted">
          <span
            className="mr-1.5 inline-block h-2 w-2 rounded-full bg-success"
            aria-hidden="true"
          />
          All systems normal
        </div>
      </nav>
    </div>
  );
}
