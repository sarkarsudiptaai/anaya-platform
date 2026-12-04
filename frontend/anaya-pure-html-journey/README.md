# Anaya — Pure HTML Clickable Journey

The complete Anaya retail journey as **pure static HTML** — our own pages,
zero third-party dependency. No Figma, no CDN, no web fonts, no JavaScript
framework, no build tool, no server, no internet.

## How to open it

Double-click **`index.html`**. That is all. It opens from disk (`file://`)
in any browser. Or serve the folder with any static server, for example:

    python3 -m http.server 8000

then open `http://localhost:8000/` — but no server is required.

## What is inside — 207 pages

| Part | Pages | Contents |
|---|---|---|
| `index.html` | 1 | Journey home: Landing, the two doors (Start free trial / Log in), flow map F1–F12, module index, 182-screen count |
| `entry/` | 12 | E01 Landing, E02 Signup, E03 Verify, E04 KYC, E05 Create Tenant, E06 Invite Users & Roles, E07 Login, E08 Setup Checklist, E09a–E09d four role dashboards (Owner/Admin, Store Manager, Cashier, Stock Keeper) |
| `screens/` | 182 | `scr-001.html` … `scr-182.html` — one page per R6 screen, with module, type, role, purpose, source transaction, build-spec content, demo rows, responsive note, and onward links |
| `flows/` | 12 | `f1.html` … `f12.html` — one page per prototype flow, steps in order, each step a link to its page |

Every page carries its own inline `<style>` block (teal header, system font
stack only) and its own top bar, left nav by module, "Back to dashboard"
link and footer — a page works even if copied alone.

## Navigation

Plain relative `<a href>` links only. They follow the 333 connections in
the Figma prototype wiring spec (`figma-prototype-wiring-spec.md`):
List → Detail → Create → Approval chains, dashboard task links,
cross-module hops (GRN → Putaway → Ledger → 3-way Match; Sale → Bill →
Return → Inspection → Restock; ATP → Allocate → Pick → Dispatch;
Anomaly → Case → Approval → Executed document → Learn log).
295 of the 333 connections are page-to-page links and are all wired;
the other 38 are the 30 breakpoint-frame links (same screen, no new page)
and 8 stay-on-page actions (overlays, validation messages), which are
shown as panels on the page itself.

## Rules honoured

- **No JavaScript at all** in the output. Tabs, checklists and the
  forgot-password panel use plain HTML (`<details>`, checkboxes, links).
- **No external references.** No `http://` / `https://`, no CDN, no
  Google Fonts, no external images, no `<script src>`, no `<link>`.
  Fonts are `system-ui, -apple-system, "Segoe UI", Roboto, sans-serif`.
  The only image-like content is inline text/SVG-free layout (no images).
- **Demo data only.** Anaya Living, Main Road store, Meera Joshi,
  Colgate ₹99, Toor Dal ₹165, Amul Milk ₹66, PO-2001 ₹1,780,
  INV-1001 ₹330 (the v3 demo figure — a sandbox reuse at ₹115 is flagged
  on the pages as NOT live truth).
- **Gate G1:** weighted average valuation; negative stock disallowed.
- **Ginesys:** "Unknown — to verify" where implied; "Confirmed Ginesys"
  appears nowhere.
- **Responsive:** the same CSS adapts at 1024 / 768 / 390px;
  tables scroll horizontally on narrow screens. The 30 screens with a
  real handheld use are tagged "390 breakpoint frame"; the other 152 are
  tagged "Desktop-only".

## How it was generated (reproducible)

    python3 build/generate.py   # regenerates all 207 pages from sources
    python3 build/check.py      # verifies links, external refs, click path

Sources read by the generator (nothing hand-written page by page):

- R6 screen inventory — `~/workspace/your_files/retail-ecosystem-r6-screen-inventory/retail-ecosystem-r6-screen-inventory.xlsx`
  (182 screens SCR-001–SCR-182: module, name, type, role, purpose, source)
- Batch build specs 1–6 — `~/workspace/your_files/retail-ecosystem-figma-batch1/` … `batch6/`
  (per-screen content: tables, fields, notes)
- Prototype wiring spec — `~/workspace/your_files/retail-ecosystem-figma-prototype/figma-prototype-wiring-spec.md`
  (12 flows F1–F12, 333 connections)
- Entry journey — Landing → Signup → Verify → KYC → Tenant → Invite →
  Login → Setup checklist → 4 role dashboards → first task

## Verification (machine checks, run before handover)

`python3 build/check.py` — **ALL CHECKS PASSED**:

- 207 HTML pages found (1 + 12 + 182 + 12)
- 8,351 links checked — every `<a href>` resolves to an existing file
- Zero forbidden references in any HTML file
  (`http://`, `https://`, `//cdn`, Google Fonts, `<script>`, `<link>`, `url(`, `src=`)
- Zero JavaScript: no `<script>`, no event-handler attributes
- Every page parses cleanly (no unclosed or stray tags)
- Click path verified by following links: Landing → Signup → Login →
  Cashier Dashboard → SCR-082 Sell at POS (bill INV-1001, ₹330)
- All 182 screen pages carry their SCR ID and build-spec block;
  SCR-067 shows Colgate 28−5−3−2 = Available 18 (POS / B2B / OMS)

Note on the render check: no headless browser (Chromium/Playwright) is
available in this environment, so the `file://` render check was the
link-graph traversal plus full HTML parse validation above — not a
screenshot. Open `index.html` in a browser to see it.

## What this is not

This is the clickable journey, not the Figma file. Figma still holds
17 phone frames and is blocked by the Starter plan MCP rate limit
(see the Figma file at https://www.figma.com/design/88xjYgBwHO8ZfbGwb6iDoE
— mentioned here in the README only, never in the HTML).
Prototype clicks here are navigation between static pages: stock,
loyalty, GRN, ATP maths and sync do not run live — the working proof
of those lives in the Retail POS MVP (v4) and the web artifacts.
