# Anaya UI design — Somnetics-style ERP shell

Adopted 2026-12-04 (Babi): the Somnetics ERP production dashboard he
shared is Anaya's design reference. The clean user journey is rebuilt in
that style first; the developer journey follows with the same shell.

## What is adopted, what is not

Adopted — the layout language only: dark theme, top bar with search and
tenant / company / role switchers, grouped left navigation, greeting
header, KPI cards with trend + inline sparkline, dashlets, status pills.
NOT adopted — Somnetics branding, Somnetics names, Somnetics figures.
Every label, number and name stays Anaya Living with the established demo
data (Main Road store, Meera Joshi, Colgate ₹99 / Toor Dal ₹165 / Amul
Milk ₹66, bill ₹330, opening cash ₹5,000, Colgate 28 in stock / 18
available). Do not invent new figures: where a KPI has no established
value, reuse an established demo figure or leave the card out.

## The shell (every page)

- **Top bar (dark navy `#0b1220`, full width, sticky):** left — the
  Anaya Living mark (teal square with "A") + "Anaya Living" + "PRODUCTION"
  beneath in small caps; centre — a search box ("Search shops, goods,
  bills, reports…", with a `Ctrl K` hint); right — three switcher pills
  labelled TENANT / COMPANY / ROLE: TENANT "Anaya Living", COMPANY
  "Main Road · INR", ROLE the current role of the page (Owner / Admin,
  Store Manager, Cashier, Stock Keeper); then a bell with a count and a
  round avatar with the role's initials. Switchers are plain links to the
  role dashboards / shop pages — they show the context, they do not need
  to open a menu (no JavaScript exists).
- **Left nav (dark `#0f172a`, 240px, sticky, full height):** sections
  with small-caps headers, links with a small leading mark:
  - Home, Approvals (with a count badge where the page states one), All
    sections
  - DATA & INSIGHT: Master data, Business reports, Documents
  - PLATFORM: Administration, How it connects
  - ADMINISTRATION & OPERATIONS: Shops & companies, Team & roles,
    Tills, Settings
  - The current page's link is highlighted (teal left border + lighter
    background). Footer of the nav: a green dot + "All systems normal".
- **Main area (dark `#0b1220` background, content in cards `#111a2e`
  with `#1e293b` borders, text `#e2e8f0`, muted `#94a3b8`):**
  - Greeting line: small caps date + shop ("TODAY · MAIN ROAD STORE")
    then a large greeting ("Good morning" / "Your day — Cashier") and one
    plain sentence saying what needs attention and the next job.
  - **KPI cards (4 across on desktop, wrap on smaller screens):** label,
    big value, trend vs last period in green/red with an arrow, and an
    inline SVG sparkline (polyline, teal/red/green stroke, no fill
    image, no external reference). Only established demo figures.
  - **Dashlets (2-column grid):** a titled card with rows — "My
    approvals" (item + who asked + age pill), "What needs you" (the next
    jobs as links), "Cross-module activity" (event rows with a module tag
    and a status pill: delivered / pending / approved).
  - Task pages keep their existing content (steps, tables, forms,
    buttons) inside the same shell: the table becomes a dark card table,
    the primary button teal, the "What do I do next?" box a teal-bordered
    card. Content order and wording do not change; only the chrome and
    the presentation of the same facts change.
- **Status pills:** small rounded pills — green "delivered"/"approved",
  amber "pending", red "needs you". Plain text, no emoji.
- **Responsive:** below 768px the left nav collapses to a horizontal
  strip above the content and the KPI cards stack; the same page adapts,
  no separate phone layout.

## Hard constraints (the journeys' rules — unchanged)

- Pure HTML + inline `<style>` per page only. No `<script>`, no `<link>`,
  no `src=`, no `url(`, no `@import`, no `http://` or `https://`, no CDN,
  no Google Fonts, no external references of any kind. Inline SVG is
  allowed (it is markup, not a reference).
- Plain business words only — the banned-term list in `build/check.py`
  still applies in full (no "KPI" as a word in visible text, no "API",
  "sync", "ledger", "transaction", etc.). The word "dashboard" is fine.
- All links stay relative and must resolve; the link graph must still
  verify 0 broken / 0 orphans / 0 dead ends. Page filenames, folders
  and the prev/next chain do not change.
- The generator (`build/generate.py`) is the single source: change the
  CSS + shell there and regenerate all 62 pages. Do not hand-edit pages.
- After regenerating, `build/check.py` must exit 0. If a check fails,
  fix the generator, not the check.

## Colours (from the reference screenshot)

- Page background `#0b1220`, panels `#111a2e`, panel border `#1e293b`,
  nav background `#0f172a`, text `#e2e8f0`, muted `#94a3b8`,
  accent teal `#14b8a6` (Anaya's existing teal, kept), teal dark `#0f766e`,
  green `#22c55e`, amber `#f59e0b`, red `#ef4444`, blue `#3b82f6`.
- Links in content: teal `#2dd4bf` on dark. Buttons: teal fill, dark
  text on the primary; bordered secondary.
