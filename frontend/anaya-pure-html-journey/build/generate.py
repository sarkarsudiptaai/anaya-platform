#!/usr/bin/env python3
"""Generate the Anaya pure-HTML clickable journey.

Reads the R6 screen inventory, the Batch 1-6 build specs and the
Figma prototype wiring spec, and emits 207 static HTML pages with
zero third-party dependency: no CDN, no web fonts, no JavaScript,
no external images, no build tool output. Every page carries its own
inline <style> block, so a page works even if copied alone, and
opens from disk (file://) with no server and no internet.

Run:  python3 build/generate.py
Output: the folder this script lives in (anaya-pure-html-journey/)
"""
import html
import os
import re
import sys
from collections import OrderedDict

import openpyxl

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
YOUR_FILES = os.path.join(os.path.expanduser("~"), "workspace", "your_files")
R6_XLSX = os.path.join(YOUR_FILES, "retail-ecosystem-r6-screen-inventory",
                       "retail-ecosystem-r6-screen-inventory.xlsx")
WIRING = os.path.join(YOUR_FILES, "retail-ecosystem-figma-prototype",
                      "figma-prototype-wiring-spec.md")
BATCH_DIRS = [os.path.join(YOUR_FILES, f"retail-ecosystem-figma-batch{i}",
                           f"figma-batch{i}-build-spec.md") for i in range(1, 7)]

# ---------------------------------------------------------------- constants
TEAL = "#0F766E"
CSS = """
*{box-sizing:border-box}
body{margin:0;font-family:system-ui,-apple-system,"Segoe UI",Roboto,Arial,sans-serif;color:#1f2937;background:#f8fafc;line-height:1.5}
a{color:#0f766e}
.topbar{background:#0f766e;color:#fff;padding:12px 16px}
.topbar .brand{font-size:20px;font-weight:700}
.topbar .meta{font-size:13px;opacity:.92}
.topbar a{color:#fff}
.layout{display:flex;align-items:flex-start}
.sidenav{width:220px;flex:0 0 220px;background:#fff;border-right:1px solid #e2e8f0;padding:12px;position:sticky;top:0;max-height:100vh;overflow:auto}
.sidenav h3{font-size:12px;text-transform:uppercase;color:#64748b;margin:14px 0 6px}
.sidenav a{display:block;padding:5px 6px;font-size:14px;text-decoration:none;border-radius:4px}
.sidenav a:hover{background:#f0fdfa}
main{flex:1;min-width:0;max-width:1100px;padding:16px 20px 40px}
h1{font-size:24px;margin:6px 0 4px}
h2{font-size:19px;margin:22px 0 8px;border-bottom:2px solid #0f766e;padding-bottom:4px}
h3{font-size:16px;margin:16px 0 6px}
.crumb{font-size:13px;color:#64748b}
.crumb a{color:#64748b}
.card{background:#fff;border:1px solid #e2e8f0;border-radius:8px;padding:14px 16px;margin:12px 0}
.kv{border-collapse:collapse;width:100%;background:#fff}
.kv th,.kv td{border:1px solid #e2e8f0;padding:8px 10px;text-align:left;font-size:14px;vertical-align:top}
.kv th{background:#f0fdfa;width:190px}
.tablewrap{overflow-x:auto;background:#fff;border:1px solid #e2e8f0;border-radius:8px}
table.data{border-collapse:collapse;width:100%;min-width:560px}
table.data th,table.data td{border:1px solid #e2e8f0;padding:8px 10px;text-align:left;font-size:14px;vertical-align:top}
table.data th{background:#f0fdfa}
.btn{display:inline-block;background:#0f766e;color:#fff !important;padding:10px 18px;border-radius:6px;text-decoration:none;font-weight:600;margin:6px 6px 6px 0}
.btn.secondary{background:#fff;color:#0f766e !important;border:1px solid #0f766e}
.tag{display:inline-block;background:#f0fdfa;border:1px solid #99f6e4;color:#0f766e;border-radius:999px;padding:2px 10px;font-size:12px;margin:2px 4px 2px 0}
.note{background:#fffbeb;border:1px solid #fde68a;border-radius:8px;padding:12px 14px;margin:12px 0;font-size:14px}
.warn{background:#fef2f2;border:1px solid #fecaca;border-radius:8px;padding:12px 14px;margin:12px 0;font-size:14px}
.steps{list-style:none;padding:0;counter-reset:step}
.steps li{counter-increment:step;background:#fff;border:1px solid #e2e8f0;border-radius:8px;padding:12px 14px;margin:8px 0}
.steps li::before{content:counter(step) ". ";font-weight:700;color:#0f766e}
.flowgrid{display:grid;grid-template-columns:repeat(auto-fill,minmax(240px,1fr));gap:12px}
.flowcard{background:#fff;border:1px solid #e2e8f0;border-radius:8px;padding:14px}
.flowcard h3{margin-top:0}
label{display:block;font-size:13px;font-weight:600;margin:10px 0 3px}
input,select,textarea{width:100%;padding:9px 10px;border:1px solid #cbd5e1;border-radius:6px;font-size:15px;font-family:inherit;background:#fff}
details{background:#fff;border:1px solid #e2e8f0;border-radius:8px;padding:10px 14px;margin:12px 0}
summary{cursor:pointer;font-weight:600;color:#0f766e}
footer{border-top:1px solid #e2e8f0;padding:14px 20px;font-size:13px;color:#64748b;background:#fff}
.pager{display:flex;justify-content:space-between;gap:12px;margin-top:24px}
.pager a{background:#fff;border:1px solid #e2e8f0;border-radius:6px;padding:10px 14px;text-decoration:none}
@media (max-width:1024px){.sidenav{width:64px;flex-basis:64px}.sidenav a span{display:none}.sidenav h3{font-size:10px}}
@media (max-width:768px){.layout{flex-direction:column}.sidenav{width:100%;flex-basis:auto;position:static;max-height:none;border-right:none;border-bottom:1px solid #e2e8f0}.sidenav a span{display:inline}.sidenav a{display:inline-block;margin:2px 4px 2px 0;border:1px solid #e2e8f0}main{padding:12px 14px 32px}h1{font-size:21px}}
@media (max-width:390px){.topbar .brand{font-size:17px}.btn{display:block;text-align:center;margin:8px 0}.kv th{width:120px}}
"""

FOOTER = ("Pure HTML — no third-party dependency. Demo data only. "
          "Gate G1: weighted average valuation; negative stock disallowed. "
          "Ginesys: Unknown — to verify. Nothing on this page leaves your computer.")

# 30 screens with a 390 breakpoint frame (wiring spec section 2.4)
BREAKPOINT_SCRS = {
    "009", "011", "028", "030",
    "041", "049", "050", "051", "055", "059", "060", "061",
    "065", "067", "069", "072", "081", "082", "083", "084", "085", "087", "088", "089",
    "100", "103", "105", "109", "113",
    "137",
}

# Left-nav shell: 16 module landing screens (wiring spec section 2.1, C-001..C-016)
NAV_MODULES = [
    ("Master Data", "001"), ("Planning", "021"), ("Procurement", "030"),
    ("Production", "042"), ("Warehouse", "055"), ("Inventory", "065"),
    ("Pricing", "074"), ("POS & Store Ops", "081"), ("Orders", "092"),
    ("Returns", "102"), ("Customers & Loyalty", "109"), ("Finance", "116"),
    ("GST & Reconciliation", "129"), ("Reporting & BI", "137"),
    ("Admin & Integrations", "163"), ("Exceptions & AI", "175"),
]

# Entry frames: id -> (file, title, role shown in top bar)
ENTRY = OrderedDict([
    ("E01", ("e01-landing.html", "Landing — Anaya Living", "Visitor")),
    ("E02", ("e02-signup.html", "Signup — Create your business account", "Visitor")),
    ("E03", ("e03-verify.html", "Verify email — One-time code", "Visitor")),
    ("E04", ("e04-kyc.html", "KYC & Business Profile", "Visitor")),
    ("E05", ("e05-tenant.html", "Create Tenant — Organisation", "Owner / Admin")),
    ("E06", ("e06-invite.html", "Invite Users & Assign Roles", "Owner / Admin")),
    ("E07", ("e07-login.html", "Log in — Anaya Living", "Returning user")),
    ("E08", ("e08-checklist.html", "First-Login Setup Checklist", "Owner / Admin")),
    ("E09a", ("e09a-owner-dashboard.html", "Owner / Admin Dashboard", "Owner / Admin")),
    ("E09b", ("e09b-manager-dashboard.html", "Store Manager Dashboard", "Store Manager")),
    ("E09c", ("e09c-cashier-dashboard.html", "Cashier Dashboard", "Cashier")),
    ("E09d", ("e09d-stockkeeper-dashboard.html", "Stock Keeper Dashboard", "Stock Keeper")),
])
DASHBOARD_FOR_ROLE = [("Cashier", "E09c"), ("Stock Keeper", "E09d"),
                      ("Store Manager", "E09b"), ("Store Mgr", "E09b"),
                      ("HQ Admin", "E09a"), ("Owner", "E09a")]

# ---------------------------------------------------------------- helpers
def esc(text):
    return html.escape("" if text is None else str(text), quote=True)

def strip_urls(text):
    return re.sub(r"https?://\S+", "", text).replace("www.figma.com", "")

def frame_file(frame):
    """Frame id ('SCR-067' or 'E09c') -> path relative to journey root."""
    if frame.startswith("SCR-"):
        return "screens/scr-%s.html" % frame[4:7]
    return "entry/" + ENTRY[frame][0]

def rel_link(from_path, target_root_path):
    """Relative href from the page at from_path (root-relative) to target."""
    return os.path.relpath(target_root_path, os.path.dirname(from_path)).replace(os.sep, "/")

def frame_link(from_path, frame, label=None):
    return '<a href="%s">%s</a>' % (esc(rel_link(from_path, frame_file(frame))),
                                     esc(label or frame))

def md_inline(text, from_path):
    """Minimal markdown -> HTML for spec text: bold, code, SCR links."""
    text = esc(strip_urls(text))
    text = re.sub(r"\*\*([^*]+)\*\*", r"<strong>\1</strong>", text)
    text = re.sub(r"`([^`]+)`", r"<code>\1</code>", text)
    def scr_link(m):
        num = m.group(1)
        href = rel_link(from_path, "screens/scr-%s.html" % num)
        return '<a href="%s">SCR-%s</a>' % (esc(href), num)
    text = re.sub(r"SCR-(\d{3})", scr_link, text)
    return text

def md_block(text, from_path):
    """Spec section body -> HTML paragraphs and lists."""
    out, buf = [], []
    def flush_list():
        if buf:
            out.append("<ul>%s</ul>" % "".join("<li>%s</li>" % md_inline(x, from_path) for x in buf))
            buf.clear()
    for raw in (text or "").splitlines():
        line = raw.strip()
        if not line:
            flush_list()
            continue
        if line.startswith("- "):
            buf.append(line[2:].strip())
        else:
            flush_list()
            out.append("<p>%s</p>" % md_inline(line, from_path))
    flush_list()
    return "\n".join(out)

# ---------------------------------------------------------------- sources
def load_screens():
    wb = openpyxl.load_workbook(R6_XLSX, data_only=True)
    ws = wb["Screen Inventory"]
    screens = OrderedDict()
    for row in ws.iter_rows(min_row=5, values_only=True):
        if not row or not row[0]:
            continue
        sid = str(row[0]).strip()
        if not re.match(r"SCR-\d{3}$", sid):
            continue
        screens[sid] = {
            "id": sid, "num": sid[4:7], "module": row[1], "submodule": row[2],
            "name": row[3], "type": row[4], "roles": row[5], "purpose": row[6],
            "source": row[7], "batch": row[8], "mvp": row[9],
            "ginesys": row[10], "basis": row[11],
        }
    assert len(screens) == 182, "expected 182 screens, got %d" % len(screens)
    return screens

def load_spec_text():
    """Batch spec per-SCR section bodies: SCR-xxx -> raw markdown text."""
    spec = {}
    heading = re.compile(r"^### (SCR-\d{3})\s+(.+?)\s*\(([^)]*)\)")
    for path in BATCH_DIRS:
        cur, buf = None, []
        for line in open(path, encoding="utf-8"):
            m = heading.match(line.rstrip("\n"))
            if m:
                if cur:
                    spec[cur] = "\n".join(buf).strip()
                cur, buf = m.group(1), []
                continue
            if line.startswith("## ") and cur:
                spec[cur] = "\n".join(buf).strip()
                cur, buf = None, []
                continue
            if cur is not None:
                buf.append(line.rstrip("\n"))
        if cur:
            spec[cur] = "\n".join(buf).strip()
    missing = [s for s in ("SCR-%03d" % i for i in range(1, 183)) if s not in spec]
    assert not missing, "batch specs missing: %s" % missing
    return spec

TOKEN = re.compile(r"(SCR-\d{3}|E0\d[a-d]?)")

def load_wiring():
    """Parse flows F1-F12 and the 333-row connection table."""
    text = open(WIRING, encoding="utf-8").read()
    flows = OrderedDict()
    flow_head = re.compile(r"^### (F\d+) — (.+)$", re.M)
    heads = list(flow_head.finditer(text))
    for i, h in enumerate(heads):
        end = heads[i + 1].start() if i + 1 < len(heads) else len(text)
        section = text[h.start():end]
        steps = []
        for line in section.splitlines():
            m = re.match(r"^\d+\.\s+(.*)$", line.strip())
            if m:
                toks = TOKEN.findall(m.group(1))
                if toks:
                    steps.append((m.group(1).strip(), toks))
        flows[h.group(1)] = {"title": h.group(2).strip(), "steps": steps}
    assert len(flows) == 12, "expected 12 flows, got %d" % len(flows)

    outgoing = {}
    for line in text.splitlines():
        if not line.startswith("| C-"):
            continue
        cols = [c.strip() for c in line.strip().strip("|").split("|")]
        if len(cols) < 7:
            continue
        frm = TOKEN.findall(cols[1])
        to = TOKEN.findall(cols[4])
        if not frm or not to or frm[0] == to[0]:
            continue
        outgoing.setdefault(frm[0], []).append((cols[2], to[0], cols[5]))
    for k in outgoing:
        seen, ded = set(), []
        for item in outgoing[k]:
            if item not in seen:
                seen.add(item)
                ded.append(item)
        outgoing[k] = ded
    total = sum(len(v) for v in outgoing.values())
    return flows, outgoing, total

# ---------------------------------------------------------------- rendering
def sidenav(from_path):
    parts = ['<h3>Journey</h3>',
             '<a href="%s"><span>🏠 </span>Home</a>' % esc(rel_link(from_path, "index.html")),
             '<a href="%s"><span>🚪 </span>Signup / Login</a>' % esc(rel_link(from_path, "entry/e01-landing.html")),
             '<a href="%s"><span>🗺️ </span>Flow map (F1–F12)</a>' % esc(rel_link(from_path, "index.html#flows"))]
    parts.append("<h3>Modules</h3>")
    for label, num in NAV_MODULES:
        parts.append('<a href="%s"><span>%s</span></a>' % (
            esc(rel_link(from_path, "screens/scr-%s.html" % num)), esc(label)))
    parts.append("<h3>Flows</h3>")
    for i in range(1, 13):
        parts.append('<a href="%s"><span>F%d</span></a>' % (
            esc(rel_link(from_path, "flows/f%d.html" % i)), i))
    return '<nav class="sidenav">%s</nav>' % "\n".join(parts)

def page(from_path, title, role, crumb, body, h1=None):
    return ("<!DOCTYPE html>\n<html lang=\"en\">\n<head>\n<meta charset=\"utf-8\">\n"
            "<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">\n"
            "<title>%s — Anaya Living</title>\n<style>%s</style>\n</head>\n<body>\n"
            "<header class=\"topbar\"><div class=\"brand\">Anaya Living — Retail Ecosystem</div>"
            "<div class=\"meta\">Tenant: Anaya Living &nbsp;·&nbsp; Store: Main Road &nbsp;·&nbsp; "
            "Role: %s &nbsp;·&nbsp; Pure HTML — no third-party dependency</div></header>\n"
            "<div class=\"layout\">\n%s\n<main>\n<p class=\"crumb\">%s</p>\n<h1>%s</h1>\n%s\n</main>\n</div>\n"
            "<footer>%s</footer>\n</body>\n</html>\n" % (
                esc(title), CSS, esc(role), sidenav(from_path), crumb,
                esc(h1 or title), body, FOOTER))

def dashboard_for(roles):
    for needle, frame in DASHBOARD_FOR_ROLE:
        if needle.lower() in (roles or "").lower():
            return frame
    return "E09a"

def demo_table(screen_type):
    """Type-appropriate demo block using only established Anaya demo data."""
    if screen_type in ("List", "Queue", "Report"):
        return ('<h2>Demo rows</h2><div class="tablewrap"><table class="data">'
                "<tr><th>Reference</th><th>Item / Party</th><th>Status</th><th>Value</th></tr>"
                "<tr><td>INV-1001</td><td>Meera Joshi — retail sale</td><td>Paid</td><td>₹330 (v3 demo figure)</td></tr>"
                "<tr><td>PO-2001</td><td>Anaya Wholesale — purchase order</td><td>Approved</td><td>₹1,780</td></tr>"
                "<tr><td>Colgate</td><td>SKU — price ₹99, stock 28</td><td>Active</td><td>Available 18</td></tr>"
                "<tr><td>Toor Dal</td><td>SKU — price ₹165</td><td>Active</td><td>—</td></tr>"
                "</table></div>"
                "<p>Demo data only. INV-1001 ₹330 is the v3 demo figure; "
                "a sandbox reuse at ₹115 is <strong>not</strong> live truth.</p>")
    if screen_type == "Create":
        return ('<h2>Demo form</h2><div class="card">'
                "<p>Fields are shown from the build spec below. "
                "Buttons are links in this pure-HTML demo — nothing is submitted to a server.</p>"
                '<a class="btn" href="#">Save Draft</a> '
                '<a class="btn secondary" href="#">Submit for Approval</a></div>')
    if screen_type == "Approval":
        return ('<h2>Demo approval</h2><div class="card">'
                "<p>Approver: as named in the spec below. Approval is a human action — "
                "AI never posts, and approval creates the follow-on document only.</p>"
                '<a class="btn" href="#">Approve</a> '
                '<a class="btn secondary" href="#">Reject</a></div>')
    if screen_type == "Config":
        return ('<h2>Demo configuration</h2><div class="card">'
                "<p><label><input type=\"checkbox\" checked> Enabled (demo)</label></p>"
                "<p>Values are as named in the spec below. "
                "Gate G1 applies everywhere: weighted average valuation, negative stock disallowed.</p></div>")
    return ('<h2>Demo detail</h2><div class="card">'
            "<p>Key fields and history are in the spec below. "
            "Demo data only — Anaya Living, Main Road store.</p></div>")

SPECIALS = {
    "SCR-023": ('<h2>WAPE and Bias — K47 (verified)</h2><div class="tablewrap"><table class="data">'
                "<tr><th>Measure</th><th>Formula</th></tr>"
                "<tr><td>WAPE</td><td>WAPE = Σ|actual − forecast| ÷ Σ actual × 100</td></tr>"
                "<tr><td>Bias %</td><td>Bias % = Σ(forecast − actual) ÷ Σ actual × 100</td></tr>"
                "</table></div><p>Do not use MAPE alone on near-zero sellers. "
                "Source: D8 K47, R4-L04 — identical formulas.</p>"),
    "SCR-067": ('<h2>ATP — one promise for every channel</h2>'
                "<p><strong>Available = Physical − Reserved − Allocated − Quarantine.</strong> "
                "In-transit stock is never promised. First confirmed reservation wins; "
                "POS may not break a reservation.</p>"
                '<div class="tablewrap"><table class="data">'
                "<tr><th>SKU</th><th>Physical</th><th>Reserved</th><th>Allocated</th><th>Quarantine</th><th>Available</th></tr>"
                "<tr><td>Colgate (₹99)</td><td>28</td><td>5</td><td>3</td><td>2</td><td><strong>18</strong></td></tr>"
                "</table></div>"
                "<p>Available for POS: <strong>18</strong> · B2B: <strong>18</strong> · OMS: <strong>18</strong> — the same 18 everywhere.</p>"),
    "SCR-019": ('<h2>HQ Central Setup Wizard — steps</h2><ol class="steps">'
                "<li>Company — legal entity, GSTIN, PAN</li>"
                "<li>Region — regions under the company</li>"
                "<li>Store — stores and registers under each region</li>"
                "<li>Policy — centralised vs decentralised pricing and purchasing, tax / GSTIN, users &amp; roles</li>"
                "</ol><p>Gate G1 is shown on the wizard: weighted average valuation, negative stock disallowed.</p>"),
    "SCR-082": ('<h2>Demo bill — INV-1001</h2><div class="tablewrap"><table class="data">'
                "<tr><th>Item</th><th>Qty</th><th>Price</th><th>Amount</th></tr>"
                "<tr><td>Colgate</td><td>1</td><td>₹99</td><td>₹99</td></tr>"
                "<tr><td>Toor Dal</td><td>1</td><td>₹165</td><td>₹165</td></tr>"
                "<tr><td>Amul Milk</td><td>1</td><td>₹66</td><td>₹66</td></tr>"
                "<tr><td colspan=\"3\"><strong>Total</strong></td><td><strong>₹330</strong></td></tr>"
                "</table></div><p>Customer: Meera Joshi (loyalty). ₹330 is the v3 demo figure; "
                "the sandbox ₹115 reuse is <strong>not</strong> live truth. "
                "After this sale: Colgate stock 28 → 27, ATP 18 → 17.</p>"),
    "SCR-041": ('<h2>Demo GRN — PO-2001, Anaya Wholesale</h2><div class="tablewrap"><table class="data">'
                "<tr><th>Item</th><th>Ordered</th><th>Received</th><th>QC</th></tr>"
                "<tr><td>Colgate</td><td>20</td><td>20</td><td>Pass</td></tr>"
                "</table></div><p>GRN posts stock to the store; short or damaged quantity is a variance, never a silent edit. "
                "Value posted to the financial ledger: ₹1,780.</p>"),
    "SCR-103": ('<h2>Demo return</h2><div class="card">'
                "<p>Original invoice: INV-1001 · Customer: Meera Joshi · Item: Toor Dal ₹165 · "
                "Reason code: CUSTOMER-RETURN (bill required). Returned goods sit in "
                "<strong>Quarantine</strong> until inspection — never Available.</p>"
                "<p>Fields: original invoice, reason code, disposition (Restock / Repair / Dispose / Supplier return).</p></div>"),
    "SCR-137": ('<h2>KPI Dashboard — D8, K01–K52</h2><div class="tablewrap"><table class="data">'
                "<tr><th>KPI</th><th>Demo value</th></tr>"
                "<tr><td>K01 Sales (tax-exclusive)</td><td>Demo figures only</td></tr>"
                "<tr><td>K47 Forecast accuracy (WAPE / Bias)</td><td>WAPE 9.1%, Bias +3.0% (6 demo forecast rows)</td></tr>"
                "<tr><td>K50 GST / tax position</td><td>Output / input / ITC by GSTIN</td></tr>"
                "</table></div><p>Rule: the KPI definition wins if a report total disagrees. "
                "All 52 KPIs K01–K52 are defined in D8; this page shows the dashboard, not the catalog.</p>"),
    "SCR-175": ('<h2>Demo anomaly cases</h2><div class="tablewrap"><table class="data">'
                "<tr><th>Case</th><th>Rule</th><th>Status</th></tr>"
                "<tr><td>EXC-001</td><td>A03 — refund fraud</td><td>Open → Investigating</td></tr>"
                "<tr><td>EXC-002</td><td>A04 — stock discrepancy / shrinkage</td><td>Open</td></tr>"
                "</table></div><p>Anomaly rules A01–A09. Every case is human-owned; "
                "AI recommends, a human approves, and approval creates the follow-on document only.</p>"),
    "SCR-081": ('<h2>Demo day open</h2><div class="card">'
                "<p>Store: Anaya Living, Main Road · Register 1 · Opening cash / float declared: ₹5,000 (demo default). "
                "A day cannot open twice; a shift opens under the open day.</p></div>"),
    "SCR-086": ('<h2>Demo day close</h2><div class="card">'
                "<p>Close checklist: bills reconciled, cash counted against expected, variances explained, "
                "sync queue empty (SCR-089). Close is blocked while a material item is unexplained.</p></div>"),
    "SCR-065": ('<h2>Demo stock ledger</h2><div class="tablewrap"><table class="data">'
                "<tr><th>SKU</th><th>Store stock</th><th>Valuation</th></tr>"
                "<tr><td>Colgate</td><td>28</td><td>Weighted average (Gate G1)</td></tr>"
                "<tr><td>Toor Dal</td><td>47</td><td>Weighted average (Gate G1)</td></tr>"
                "</table></div><p>The inventory ledger holds quantities only; money lives in the financial ledger. "
                "Stock balance is a projection of the append-only ledger — never edited in place.</p>"),
}

def outgoing_block(from_path, frame, outgoing):
    links = outgoing.get(frame, [])
    if not links:
        return ""
    items = []
    for hotspot, to, transition in links:
        items.append('<li>%s → %s <span class="tag">%s</span></li>' % (
            esc(hotspot), frame_link(from_path, to), esc(transition)))
    return "<h2>From here you can go to</h2><ul>%s</ul>" % "".join(items)

def flows_for_frame(frame, flows):
    found = []
    for fid, f in flows.items():
        for label, toks in f["steps"]:
            if frame in toks:
                found.append(fid)
                break
    return found

# ---------------------------------------------------------------- entry pages
def entry_body(fid, from_path):
    """Body HTML for entry frames E01..E09d (grounded in the entry journey)."""
    def L(frame, label, cls="btn"):
        return '<a class="%s" href="%s">%s</a>' % (cls, esc(rel_link(from_path, frame_file(frame))), esc(label))
    def S(scr, label):
        return '<a href="%s">%s</a>' % (esc(rel_link(from_path, "screens/scr-%s.html" % scr)), esc(label))
    if fid == "E01":
        return ('<p>Anaya is the retail platform for neighbourhood stores, wholesalers and '
                'omnichannel sellers — plan, source or make, receive, stock, allocate, sell, '
                'fulfil, settle, analyse, learn, replan. One system, one promise of stock.</p>'
                '<div class="card"><h2>Two doors</h2>'
                + L("E02", "Start free trial — Sign up") + L("E07", "Log in", "btn secondary")
                + '<p>New business? Start with signup: company, GSTIN, tenant, then invite your team. '
                'Already have an account? Log in and land on your role dashboard.</p></div>'
                '<h2>What happens next</h2><ol class="steps">'
                '<li>' + L("E02", "Signup", "btn secondary") + ' — business account, GSTIN, PAN, tenant</li>'
                '<li>Verify email, complete KYC, create your tenant</li>'
                '<li>Invite users and assign roles — Owner, Store Manager, Cashier, Stock Keeper</li>'
                '<li>' + L("E07", "Log in", "btn secondary") + ' — first-login setup checklist, then your dashboard</li>'
                '</ol>'
                '<p><a href="%s">See the full flow map — F1–F12</a> · '
                '<a href="%s">Browse all 182 screens</a></p>' % (
                    esc(rel_link(from_path, "index.html#flows")),
                    esc(rel_link(from_path, "screens/scr-001.html"))))
    if fid == "E02":
        return ('<p>Create your business account. Demo only — nothing is submitted to a server; '
                'the “Create account” link moves you to the next step of the journey.</p>'
                '<div class="card">'
                '<label>Legal name</label><input value="Anaya Living Pvt Ltd">'
                '<label>Trade name</label><input value="Anaya Living">'
                '<label>GSTIN</label><input value="" placeholder="GSTIN on file">'
                '<label>PAN</label><input value="" placeholder="PAN">'
                '<label>Work email</label><input value="" placeholder="you@anayaliving.example">'
                '<label>Password</label><input type="password" value="demo-password">'
                '<label>Tenant / subdomain</label><input value="anaya-living">'
                '<label>Plan</label><select><option>Free trial — 30 days</option>'
                '<option>Standard</option><option>Enterprise</option></select>'
                '<p>' + L("E03", "Create account") + '</p></div>'
                '<p>Already have an account? ' + L("E07", "Log in", "btn secondary") + '</p>')
    if fid == "E03":
        return ('<p>We sent a one-time code to your email. <strong>Demo only — no real email is sent.</strong> '
                'Any 6-digit code works in this demo; the step exists to show where verification sits.</p>'
                '<div class="card"><label>One-time code</label><input value="" placeholder="6-digit code">'
                '<p>' + L("E04", "Verify") + '</p>'
                '<p><a href="%s">Change email</a> · <a href="%s">Resend code</a> (stays on this page)</p></div>' % (
                    esc(rel_link(from_path, "entry/e02-signup.html")),
                    esc(rel_link(from_path, "entry/e03-verify.html"))))
    if fid == "E04":
        return ('<p>KYC &amp; business profile. Documents are checked against the GSTIN and PAN '
                'from signup; mismatches go to a human review queue — never an automatic rejection.</p>'
                '<div class="card">'
                '<label>Registered address</label><input value="Main Road">'
                '<label>Stores</label><input value="Anaya Living — Main Road (1 store)">'
                '<label>Registers</label><input value="Register 1, Register 2">'
                '<label>GSTIN document</label><input value="Uploaded (demo)">'
                '<label>PAN document</label><input value="Uploaded (demo)">'
                '<p>' + L("E05", "Continue — KYC submitted") + '</p></div>')
    if fid == "E05":
        return ('<p>Create your tenant — the organisation hierarchy that drives tax, pricing scope '
                'and reporting roll-up.</p>'
                '<div class="card"><h2>Hierarchy</h2>'
                '<p>Anaya Living Pvt Ltd → Region: City → Anaya Living — Main Road (Store) → Register 1, Register 2; '
                '→ Central Warehouse → Bin A1, Bin A2.</p>'
                '<label>Centralised or decentralised?</label><select>'
                '<option>Centralised pricing &amp; purchasing (HO decides)</option>'
                '<option>Decentralised — stores decide within HO limits</option></select>'
                '<p>Gate G1 shown on this screen: weighted average valuation, negative stock disallowed.</p>'
                '<p>' + L("E06", "Create tenant") + ' '
                + S("019", "Open HQ Setup Wizard (SCR-019)") + '</p></div>')
    if fid == "E06":
        return ('<p>Invite your team by email and assign each person a role. '
                'Each invitee lands on the dashboard for their role — and sees only their own tasks.</p>'
                '<div class="tablewrap"><table class="data">'
                "<tr><th>Invitee</th><th>Role</th><th>Lands on</th></tr>"
                "<tr><td>Owner (you)</td><td>Owner / Admin</td><td>" + L("E09a", "Owner Dashboard", "btn secondary") + "</td></tr>"
                "<tr><td>Store manager</td><td>Store Manager</td><td>" + L("E09b", "Manager Dashboard", "btn secondary") + "</td></tr>"
                "<tr><td>Cashier</td><td>Cashier</td><td>" + L("E09c", "Cashier Dashboard", "btn secondary") + "</td></tr>"
                "<tr><td>Stock keeper</td><td>Stock Keeper</td><td>" + L("E09d", "Stock Keeper Dashboard", "btn secondary") + "</td></tr>"
                "</table></div>"
                '<p>' + L("E07", "Continue to login") + ' '
                + S("006", "Manage roles &amp; permissions (SCR-006)") + '</p>')
    if fid == "E07":
        return ('<p>Log in to Anaya Living. Returning users land straight on their role dashboard; '
                'first-time users land on the setup checklist.</p>'
                '<div class="card"><label>Email</label><input value="" placeholder="you@anayaliving.example">'
                '<label>Password</label><input type="password" value="">'
                '<p>' + L("E08", "Log in — first login") + ' ' + L("E09b", "Log in — returning user", "btn secondary") + '</p>'
                '<p>Demo role picker — log in as: '
                + L("E09a", "Owner / Admin", "btn secondary") + ' '
                + L("E09b", "Store Manager", "btn secondary") + ' '
                + L("E09c", "Cashier", "btn secondary") + ' '
                + L("E09d", "Stock Keeper", "btn secondary") + '</p>'
                '<details><summary>Forgot password?</summary>'
                '<p>Enter your email and we send a reset link. Demo only — no real email is sent. '
                'This panel opens on this page; it is not a separate screen.</p></details>'
                '<p>Multi-store user? Pick a tenant after login — the tenant switcher lists your stores.</p>'
                '<p>Single sign-on is a configured option, not a connected one. '
                'Ginesys: Unknown — to verify.</p>'
                '<p><a href="%s">Back to home</a></p></div>' % esc(rel_link(from_path, "entry/e01-landing.html")))
    if fid == "E08":
        items = [("Business profile", "002", "Company Form"),
                 ("Catalog import", "013", "SKU Import"),
                 ("Suppliers", "031", "Supplier Form"),
                 ("Pricing & tax", "075", "Price Change Form"),
                 ("POS config", "169", "Devices & Peripherals Configuration"),
                 ("Opening stock — counted, not guessed", "065", "Stock Ledger List"),
                 ("Training & go-live", "019", "HQ Central Setup Wizard")]
        lis = "".join('<li><input type="checkbox"> %s — %s</li>' % (
            esc(name), S(num, "SCR-%s %s" % (num, scr))) for name, num, scr in items)
        return ('<p>First login. Work the checklist in order — each item links to the screen that does it. '
                'Ticking is local to this page; the order is what matters.</p>'
                '<ol class="steps">%s</ol>' % lis
                + '<h2>Go to my dashboard</h2><p>'
                + L("E09a", "Owner / Admin") + L("E09b", "Store Manager", "btn secondary")
                + L("E09c", "Cashier", "btn secondary") + L("E09d", "Stock Keeper", "btn secondary") + '</p>')
    dashboards = {
        "E09a": ("Owner / Admin", [
            ("Review chain performance", "138", "Executive / HQ Dashboard"),
            ("KPI Dashboard", "137", "KPI Dashboard — K01–K52"),
            ("Period close", "125", "Period Close Checklist"),
            ("GST position", "129", "GST Summary Dashboard"),
            ("Anomaly cases", "175", "Anomaly Case Queue"),
            ("Approve AI recommendations", "179", "AI Recommendation Approval")],
            "First task: review the chain, clear exceptions, approve AI recommendations. "
            "AI never posts — approval creates the follow-on document only."),
        "E09b": ("Store Manager", [
            ("Today's sales", "139", "R01 Daily Sales Report"),
            ("Replenishment proposals", "028", "Replenishment Proposal Queue"),
            ("Requisitions", "033", "Requisition List"),
            ("Check availability (ATP)", "067", "ATP Availability Dashboard"),
            ("Sync queue", "089", "Offline Sync Queue"),
            ("Close the day", "086", "Day Close & End-of-Day Reconciliation"),
            ("Day-end report", "143", "R05 Day-End & Shift Close Report")],
            "First task: close the day — bills reconciled, cash counted, sync queue empty."),
        "E09c": ("Cashier", [
            ("Open the day", "081", "Day Open & Shift Open"),
            ("Sell at POS", "082", "POS Billing"),
            ("Payment & split tender", "085", "Payment & Split Tender"),
            ("Bill register", "083", "Bill Register List"),
            ("Handle a return", "103", "Return Form"),
            ("Close the day", "086", "Day Close & End-of-Day Reconciliation")],
            "First task: sell INV-1001 — Colgate ₹99 + Toor Dal ₹165 + Amul Milk ₹66 = ₹330 "
            "(v3 demo figure) to Meera Joshi. One day, in order: open, sell, return, close."),
        "E09d": ("Stock Keeper", [
            ("Receive stock (GRN)", "041", "GRN Entry & QC Check"),
            ("Putaway tasks", "055", "Putaway Task Queue"),
            ("Stock ledger", "065", "Stock Ledger List"),
            ("Check availability (ATP)", "067", "ATP Availability Dashboard"),
            ("Allocate", "069", "Allocation Workbench"),
            ("Count & variance", "072", "Count Entry & Variance"),
            ("Receive a transfer", "063", "Transfer Detail & Receipt")],
            "First task: receive PO-2001 — Anaya Wholesale, Colgate 20 units, QC pass. "
            "GRN posts stock; variance is never a silent edit."),
    }
    if fid in dashboards:
        role, tasks, first = dashboards[fid]
        cards = "".join('<li><strong>%s</strong> — %s — %s</li>' % (
            esc(label), S(num, "SCR-%s" % num), esc(note))
            for label, num, note in tasks)
        return ('<p>Your dashboard shows only your tasks, your KPIs and your alerts. '
                'Nothing else is yours to see — that is the role rule.</p>'
                '<div class="note"><strong>Do your first task:</strong> %s</div>' % esc(first)
                + '<h2>Your tasks</h2><ul>%s</ul>' % cards
                + '<p><a href="%s">Flow F%s — your day, step by step</a></p>' % (
                    esc(rel_link(from_path, "flows/f%s.html" % {"E09a": 2, "E09b": 3, "E09c": 4, "E09d": 5}[fid])),
                    {"E09a": 2, "E09b": 3, "E09c": 4, "E09d": 5}[fid]))
    return "<p>Entry step.</p>"

# ---------------------------------------------------------------- build
def write(path, content):
    os.makedirs(os.path.dirname(path), exist_ok=True)
    with open(path, "w", encoding="utf-8") as f:
        f.write(content)

def build_screen_pages(screens, spec, flows, outgoing):
    ordered = list(screens.values())
    for i, s in enumerate(ordered):
        sid, num = s["id"], s["num"]
        path = "screens/scr-%s.html" % num
        dash = dashboard_for(s["roles"])
        mod_first = next(x for x in ordered if x["module"] == s["module"])
        crumb = ('<a href="%s">Home</a> &rsaquo; <a href="%s">%s</a> &rsaquo; %s' % (
            esc(rel_link(path, "index.html")),
            esc(rel_link(path, "screens/scr-%s.html" % mod_first["num"])),
            esc(s["module"]), esc(sid)))
        meta = ('<table class="kv">'
                "<tr><th>Screen</th><td>%s — %s</td></tr>"
                "<tr><th>Module</th><td>%s</td></tr>"
                "<tr><th>Trace</th><td>%s</td></tr>"
                "<tr><th>Type</th><td>%s</td></tr>"
                "<tr><th>Primary role(s)</th><td>%s</td></tr>"
                "<tr><th>Purpose</th><td>%s</td></tr>"
                "<tr><th>Source transaction</th><td>%s</td></tr>"
                "<tr><th>Figma batch</th><td>%s</td></tr>"
                "<tr><th>MVP v4 coverage</th><td>%s</td></tr>"
                "<tr><th>Ginesys</th><td>%s</td></tr>"
                "<tr><th>Basis</th><td>%s</td></tr></table>" % (
                    esc(sid), esc(s["name"]), esc(s["module"]), esc(s["submodule"]),
                    esc(s["type"]), esc(s["roles"]), esc(s["purpose"]), esc(s["source"]),
                    esc(s["batch"]), esc(s["mvp"]), esc(s["ginesys"]),
                    "General industry practice" if s["basis"] == "G" else "Proposed target architecture"))
        bp = ("<p><span class=\"tag\">390 breakpoint frame</span> This screen is used on a handheld "
              "in the flow — stacked cards at 390px.</p>" if num in BREAKPOINT_SCRS else
              "<p><span class=\"tag\">Desktop-only</span> Use at ≥1024px; at 390px show "
              "“Open on desktop” — no phone layout.</p>")
        body = meta + bp + demo_table(s["type"])
        if sid in SPECIALS:
            body += SPECIALS[sid]
        body += "<h2>Build spec</h2>" + md_block(spec.get(sid, ""), path)
        body += outgoing_block(path, sid, outgoing)
        fl = flows_for_frame(sid, flows)
        if fl:
            body += "<h2>In a flow</h2><p>" + " · ".join(
                '<a href="%s">%s — %s</a>' % (
                    esc(rel_link(path, "flows/%s.html" % f.lower())),
                    esc(f), esc(flows[f]["title"])) for f in fl) + "</p>"
        prev_link = next_link = ""
        if i > 0:
            prev_link = '<a href="%s">← %s %s</a>' % (
                esc(rel_link(path, "screens/scr-%s.html" % ordered[i - 1]["num"])),
                esc(ordered[i - 1]["id"]), esc(ordered[i - 1]["name"]))
        if i + 1 < len(ordered):
            next_link = '<a href="%s">%s %s →</a>' % (
                esc(rel_link(path, "screens/scr-%s.html" % ordered[i + 1]["num"])),
                esc(ordered[i + 1]["id"]), esc(ordered[i + 1]["name"]))
        body += ('<div class="pager"><span>%s</span><span>%s</span></div>'
                 '<p><a href="%s">Back to dashboard (%s)</a> · '
                 '<a href="%s">Home</a></p>' % (
                     prev_link, next_link,
                     esc(rel_link(path, frame_file(dash))), esc(ENTRY[dash][1].split(" — ")[0]),
                     esc(rel_link(path, "index.html"))))
        write(os.path.join(ROOT, path),
              page(path, "%s %s" % (sid, s["name"]), s["roles"] or "—", crumb, body))

def build_entry_pages(flows, outgoing):
    for fid, (fname, title, role) in ENTRY.items():
        path = "entry/" + fname
        crumb = ('<a href="%s">Home</a> &rsaquo; Entry journey &rsaquo; %s' % (
            esc(rel_link(path, "index.html")), esc(fid)))
        body = entry_body(fid, path) + outgoing_block(path, fid, outgoing)
        body += ('<p><a href="%s">Back to dashboard</a> · <a href="%s">Home</a> · '
                 '<a href="%s">Flow F1 — Entry</a></p>' % (
                     esc(rel_link(path, "entry/e09b-manager-dashboard.html")),
                     esc(rel_link(path, "index.html")),
                     esc(rel_link(path, "flows/f1.html"))))
        write(os.path.join(ROOT, path), page(path, title, role, crumb, body))

def build_flow_pages(flows):
    for fid, f in flows.items():
        path = "flows/%s.html" % fid.lower()
        items = []
        for label, toks in f["steps"]:
            links = " · ".join(frame_link(path, t) for t in toks)
            items.append("<li>%s — %s</li>" % (esc(re.sub(r"^(SCR-\d{3}|E0\d[a-d]?)\s*", "", label)), links))
        body = ('<p>%s</p>' % esc("Click each step in order — that is the demo.")
                + '<ol class="steps">%s</ol>' % "".join(items)
                + '<p><a href="%s">Back to dashboard</a> · <a href="%s">Home</a></p>' % (
                    esc(rel_link(path, "entry/e09b-manager-dashboard.html")),
                    esc(rel_link(path, "index.html"))))
        crumb = ('<a href="%s">Home</a> &rsaquo; Flows &rsaquo; %s' % (
            esc(rel_link(path, "index.html")), esc(fid)))
        write(os.path.join(ROOT, path),
              page(path, "%s — %s" % (fid, f["title"]), "All roles", crumb, body))

def build_index(screens, flows):
    modules = OrderedDict()
    for s in screens.values():
        modules.setdefault(s["module"], []).append(s)
    mod_cards = []
    for mod, ss in modules.items():
        first = ss[0]
        mod_cards.append('<div class="flowcard"><h3>%s</h3><p>%d screens · %s–%s</p>'
                         '<p><a href="%s">Open %s</a></p></div>' % (
                             esc(mod), len(ss), esc(ss[0]["id"]), esc(ss[-1]["id"]),
                             esc(rel_link("index.html", "screens/scr-%s.html" % first["num"])),
                             esc(first["name"])))
    flow_cards = []
    for fid, f in flows.items():
        flow_cards.append('<div class="flowcard"><h3>%s — %s</h3><p>%d steps</p>'
                          '<p><a href="%s">Walk the flow →</a></p></div>' % (
                              esc(fid), esc(f["title"]), len(f["steps"]),
                              esc(rel_link("index.html", "flows/%s.html" % fid.lower()))))
    body = ('<p>Anaya Living — the retail platform. This is the complete clickable journey, '
            'built as pure HTML: no third-party dependency, no server, no internet. '
            'Double-click this file and click through.</p>'
            '<div class="card"><h2>Two doors</h2>'
            '<a class="btn" href="entry/e02-signup.html">Start free trial — Sign up</a>'
            '<a class="btn secondary" href="entry/e07-login.html">Log in</a>'
            '<p>Signup → Verify → KYC → Tenant → Invite → Login → Setup checklist → your role dashboard.</p></div>'
            '<div class="card"><h2>The journey at a glance</h2>'
            '<p><span class="tag">12 entry pages</span><span class="tag">182 screens</span>'
            '<span class="tag">12 flows</span><span class="tag">207 pages</span>'
            '<span class="tag">0 external requests</span></p>'
            '<p>Gate G1: weighted average valuation; negative stock disallowed. '
            'ATP = Physical − Reserved − Allocated − Quarantine (Colgate 28−5−3−2 = Available 18). '
            'Ginesys: Unknown — to verify.</p></div>'
            '<h2 id="flows">Flow map — F1–F12</h2><div class="flowgrid">%s</div>'
            '<h2>Modules — 182 screens</h2><div class="flowgrid">%s</div>'
            '<h2>How to use it</h2><ol class="steps">'
            '<li>Start at the landing page and sign up, or log in.</li>'
            '<li>Land on your role dashboard — Owner, Store Manager, Cashier or Stock Keeper — and do your first task.</li>'
            '<li>Walk a flow (F1–F12) or browse any screen from the module list.</li>'
            '<li>Every screen links onward: List → Detail → Create → Approval, and across modules where the cycle hops.</li>'
            '</ol>' % ("".join(flow_cards), "".join(mod_cards)))
    write(os.path.join(ROOT, "index.html"),
          page("index.html", "Anaya Living — Complete Clickable Journey", "Visitor",
               "Home", body, h1="Anaya Living — Complete Clickable Journey"))

def main():
    screens = load_screens()
    spec = load_spec_text()
    flows, outgoing, n_conn = load_wiring()
    build_entry_pages(flows, outgoing)
    build_screen_pages(screens, spec, flows, outgoing)
    build_flow_pages(flows)
    build_index(screens, flows)
    print("screens=%d flows=%d connections=%d" % (len(screens), len(flows), n_conn))
    print("pages: index=1 entry=%d screens=%d flows=%d total=%d" % (
        len(ENTRY), len(screens), len(flows), 1 + len(ENTRY) + len(screens) + len(flows)))

if __name__ == "__main__":
    main()
