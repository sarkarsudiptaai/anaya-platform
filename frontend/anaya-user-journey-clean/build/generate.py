#!/usr/bin/env python3
"""Generate the CLEAN pure-user-journey HTML version.

Plain business words only. No developer terms anywhere in the HTML.
Run: python3 build/generate.py   (from the anaya-user-journey-clean folder)
"""
import os

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))

CSS = """*{box-sizing:border-box}
body{margin:0;font-family:system-ui,-apple-system,"Segoe UI",Roboto,Arial,sans-serif;color:#e2e8f0;background:#0b1220;line-height:1.6}
a{color:#2dd4bf}
.topbar{background:#0b1220;border-bottom:1px solid #1e293b;padding:10px 16px;display:flex;align-items:center;gap:16px;position:sticky;top:0;z-index:10;flex-wrap:wrap}
.brand{display:flex;align-items:center;gap:10px;text-decoration:none;color:#f8fafc}
.brandmark{display:inline-flex;align-items:center;justify-content:center;width:34px;height:34px;background:#14b8a6;color:#0b1220;font-weight:800;font-size:19px;border-radius:8px}
.brandname{display:block;font-size:18px;font-weight:700;line-height:1.1}
.brandsub{display:block;font-size:10px;letter-spacing:2px;color:#94a3b8}
.searchbox{flex:1;min-width:200px;max-width:480px;background:#111a2e;border:1px solid #1e293b;border-radius:8px;padding:8px 12px;color:#94a3b8;font-size:14px;display:flex;justify-content:space-between;align-items:center;gap:8px}
.kbd{border:1px solid #334155;border-radius:4px;padding:1px 6px;font-size:11px;color:#94a3b8;white-space:nowrap}
.switchers{display:flex;align-items:center;gap:10px;margin-left:auto;flex-wrap:wrap}
.switcher{display:block;text-decoration:none;background:#111a2e;border:1px solid #1e293b;border-radius:8px;padding:5px 12px;color:#e2e8f0}
.sw-label{display:block;font-size:10px;letter-spacing:1.5px;color:#94a3b8}
.sw-value{display:block;font-size:14px;font-weight:600;line-height:1.2}
.bell{position:relative;display:inline-flex;align-items:center;justify-content:center;width:36px;height:36px;border:1px solid #1e293b;border-radius:50%;background:#111a2e}
.badge{position:absolute;top:-6px;right:-6px;background:#ef4444;color:#fff;font-size:11px;font-weight:700;min-width:18px;height:18px;border-radius:999px;display:flex;align-items:center;justify-content:center;padding:0 4px}
.avatar{width:36px;height:36px;border-radius:50%;background:#14b8a6;color:#0b1220;font-weight:700;display:inline-flex;align-items:center;justify-content:center;font-size:13px}
.layout{display:flex;align-items:flex-start}
.sidenav{width:240px;flex:0 0 240px;background:#0f172a;padding:12px 12px 20px;position:sticky;top:57px;max-height:calc(100vh - 57px);overflow:auto}
.sidenav h4{font-size:11px;text-transform:uppercase;letter-spacing:1.5px;color:#64748b;margin:18px 8px 6px}
.sidenav a.navlink{display:flex;justify-content:space-between;align-items:center;gap:6px;padding:7px 10px;font-size:14px;text-decoration:none;color:#cbd5e1;border-left:3px solid transparent;border-radius:0 6px 6px 0}
.sidenav a.navlink:hover{background:#1e293b;color:#f8fafc}
.sidenav a.navlink.active{background:#1e293b;color:#f8fafc;border-left-color:#14b8a6}
.navbadge{background:#1e293b;border:1px solid #334155;color:#e2e8f0;border-radius:999px;font-size:11px;font-weight:700;min-width:20px;text-align:center;padding:1px 6px}
.sidenav a.navlink.active .navbadge{background:#14b8a6;color:#0b1220;border-color:#14b8a6}
.navfoot{margin:20px 8px 0;font-size:13px;color:#94a3b8;border-top:1px solid #1e293b;padding-top:12px}
.dot{display:inline-block;width:8px;height:8px;border-radius:50%;background:#22c55e;margin-right:6px}
main{flex:1;min-width:0;max-width:1180px;padding:16px 24px 40px}
.eyebrow{font-size:12px;letter-spacing:2px;text-transform:uppercase;color:#94a3b8;margin:4px 0 0}
h1{font-size:28px;margin:4px 0 4px;color:#f8fafc}
.greetsub{color:#94a3b8;font-size:15px;margin:0 0 8px}
h2{font-size:19px;margin:24px 0 8px;border-bottom:2px solid #14b8a6;padding-bottom:4px;color:#f8fafc}
h3{font-size:16px;margin:16px 0 6px;color:#f8fafc}
.crumb{font-size:13px;color:#94a3b8}
.crumb a{color:#94a3b8}
.statgrid{display:grid;grid-template-columns:repeat(4,1fr);gap:12px;margin:16px 0}
.stat{background:#111a2e;border:1px solid #1e293b;border-radius:10px;padding:14px 16px}
.stat-label{font-size:13px;color:#94a3b8}
.stat-value{font-size:28px;font-weight:700;color:#f8fafc;line-height:1.2;margin:2px 0}
.stat-trend{font-size:13px;color:#94a3b8}
.stat-trend.up{color:#22c55e}
.stat-trend.down{color:#ef4444}
.spark{width:100%;height:36px;margin-top:6px}
.dashgrid{display:grid;grid-template-columns:1fr 1fr;gap:12px;margin:12px 0}
.dashlet{background:#111a2e;border:1px solid #1e293b;border-radius:10px;padding:14px 16px}
.dashlet h2{border-bottom:none;margin:0 0 6px;padding-bottom:0}
.dashrow{display:flex;justify-content:space-between;align-items:flex-start;gap:10px;padding:10px 0;border-bottom:1px solid #1e293b}
.dashrow:last-child{border-bottom:none}
.modtag{display:inline-block;background:#1e293b;border:1px solid #334155;color:#cbd5e1;border-radius:4px;padding:1px 8px;font-size:12px;margin-right:6px}
.muted{color:#94a3b8;font-size:13px}
.pill{display:inline-block;border-radius:999px;padding:2px 10px;font-size:12px;font-weight:600;white-space:nowrap}
.pill-green{background:rgba(34,197,94,.15);color:#4ade80;border:1px solid rgba(34,197,94,.4)}
.pill-amber{background:rgba(245,158,11,.15);color:#fbbf24;border:1px solid rgba(245,158,11,.4)}
.pill-red{background:rgba(239,68,68,.15);color:#f87171;border:1px solid rgba(239,68,68,.4)}
.card{background:#111a2e;border:1px solid #1e293b;border-radius:10px;padding:14px 16px;margin:12px 0}
.kv{border-collapse:collapse;width:100%;background:#111a2e}
.kv th,.kv td{border:1px solid #1e293b;padding:8px 10px;text-align:left;font-size:14px;vertical-align:top}
.kv th{background:#0f172a;width:200px;color:#e2e8f0}
.tablewrap{overflow-x:auto;background:#111a2e;border:1px solid #1e293b;border-radius:10px}
table.data{border-collapse:collapse;width:100%;min-width:520px}
table.data th,table.data td{border:1px solid #1e293b;padding:8px 10px;text-align:left;font-size:14px;vertical-align:top}
table.data th{background:#0f172a}
.btn{display:inline-block;background:#14b8a6;color:#0b1220 !important;padding:10px 18px;border-radius:6px;text-decoration:none;font-weight:700;margin:6px 6px 6px 0}
.btn.secondary{background:transparent;color:#2dd4bf !important;border:1px solid #14b8a6}
.tag{display:inline-block;background:#111a2e;border:1px solid #14b8a6;color:#2dd4bf;border-radius:999px;padding:2px 10px;font-size:12px;margin:2px 4px 2px 0}
.note{background:#111a2e;border:1px solid #f59e0b;border-left:4px solid #f59e0b;border-radius:8px;padding:12px 14px;margin:12px 0;font-size:14px}
.nextbox{background:#111a2e;border:2px solid #14b8a6;border-radius:10px;padding:14px 16px;margin:20px 0}
.nextbox h2{border-bottom:none;margin:0 0 6px}
.prevnext{margin-top:24px;font-size:14px;color:#94a3b8}
.foot{margin-top:28px;font-size:13px;color:#64748b;border-top:1px solid #1e293b;padding-top:10px}
label{display:block;font-weight:600;margin:12px 0 2px}
input,select{width:100%;max-width:420px;padding:9px 10px;border:1px solid #334155;border-radius:6px;font-size:15px;background:#0f172a;color:#e2e8f0}
.done{color:#2dd4bf;font-weight:700}
@media (max-width:768px){.layout{flex-direction:column}.sidenav{width:100%;flex:none;position:static;max-height:none;border-bottom:1px solid #1e293b}.statgrid{grid-template-columns:1fr}.dashgrid{grid-template-columns:1fr}.topbar{gap:10px}.searchbox{max-width:none;flex:1 1 100%;order:3}}
"""

def spark(points, color):
    return ('<svg class="spark" viewBox="0 0 100 36" aria-hidden="true">'
            '<polyline points="%s" fill="none" stroke="%s" stroke-width="2"/></svg>'
            % (points, color))

SPARK_UP = spark("0,30 20,26 40,28 60,18 80,12 100,6", "#22c55e")
SPARK_UP_TEAL = spark("0,30 20,26 40,28 60,18 80,12 100,6", "#14b8a6")
SPARK_DOWN = spark("0,6 20,10 40,14 60,20 80,26 100,30", "#ef4444")
SPARK_FLAT = spark("0,18 20,18 40,17 60,19 80,18 100,18", "#14b8a6")
SPARK_FLAT_AMBER = spark("0,18 20,17 40,19 60,18 80,17 100,18", "#f59e0b")
SPARK_FLAT_MUTED = spark("0,18 20,18 40,18 60,18 80,18 100,18", "#64748b")

BELL_SVG = ('<svg viewBox="0 0 24 24" width="18" height="18" fill="none" stroke="#e2e8f0" '
            'stroke-width="2" stroke-linecap="round" stroke-linejoin="round">'
            '<path d="M18 8a6 6 0 0 0-12 0c0 7-3 9-3 9h18s-3-2-3-9"/>'
            '<path d="M13.7 21a2 2 0 0 1-3.4 0"/></svg>')

# Grouped left nav: (section heading or None, [(label, target, badge or None)])
NAV_GROUPS = [
    (None, [("Home", "index.html", None),
            ("Approvals", "business/what-needs-you.html", "5"),
            ("All sections", "index.html", None)]),
    ("Data & Insight", [("Master data", "admin/products-prices.html", None),
                        ("Business reports", "business/index.html", None),
                        ("Documents", "business/reports-list.html", None)]),
    ("Platform", [("Administration", "admin/company.html", None),
                  ("How it connects", "map/fits-together.html", None)]),
    ("Administration & Operations", [("Shops & companies", "admin/shops.html", None),
                                     ("Team & roles", "admin/team-roles.html", None),
                                     ("Tills", "tills/index.html", None),
                                     ("Settings", "entry/set-up-shop.html", None)]),
]

# Pages with no nav link of their own highlight their section's page.
NAV_PARENT = {
    "entry/dashboard-owner.html": "index.html",
    "entry/dashboard-manager.html": "index.html",
    "entry/dashboard-cashier.html": "index.html",
    "entry/dashboard-stockkeeper.html": "index.html",
    "entry/getting-started.html": "index.html",
    "guide/first-week.html": "index.html",
    "business/today.html": "business/index.html",
    "business/sales-reports.html": "business/index.html",
    "business/stock-reports.html": "business/index.html",
    "business/money-reports.html": "business/index.html",
    "business/tax-reports.html": "business/index.html",
    "business/customers-loyalty.html": "business/index.html",
    "business/supplier-reports.html": "business/index.html",
    "tills/set-up-till.html": "tills/index.html",
    "tills/open-till.html": "tills/index.html",
    "tills/sell-at-till.html": "tills/index.html",
    "tills/payments.html": "tills/index.html",
    "tills/return-at-till.html": "tills/index.html",
    "tills/close-till.html": "tills/index.html",
    "tills/no-internet.html": "tills/index.html",
    "map/one-shop.html": "map/fits-together.html",
    "map/sales-go-up.html": "map/fits-together.html",
    "map/two-shops.html": "map/fits-together.html",
    "admin/tax-details.html": "admin/company.html",
    "admin/suppliers.html": "admin/company.html",
    "admin/payment-ways.html": "admin/company.html",
}

# (role name, initials, bell count or None, role dashboard)
ROLE_DASH = {"Owner": "entry/dashboard-owner.html",
             "Store Manager": "entry/dashboard-manager.html",
             "Cashier": "entry/dashboard-cashier.html",
             "Stock Keeper": "entry/dashboard-stockkeeper.html"}
ROLE_FOR = {
    "entry/dashboard-owner.html": ("Owner", "OW", 3),
    "entry/dashboard-manager.html": ("Store Manager", "SM", 2),
    "entry/dashboard-cashier.html": ("Cashier", "CA", 0),
    "entry/dashboard-stockkeeper.html": ("Stock Keeper", "SK", 0),
}

def role_for(path):
    if path in ROLE_FOR:
        return ROLE_FOR[path]
    if path.startswith("admin/"):
        return ("Owner", "OW", 3)
    if path.startswith(("business/", "cycle/", "map/", "guide/")):
        return ("Owner", "OW", 3)
    if path.startswith(("day/", "tills/")):
        return ("Cashier", "CA", 0)
    return ("Owner", "OW", None)

def active_target(path):
    targets = [item[1] for _, items in NAV_GROUPS for item in items]
    if path in targets:
        return path
    return NAV_PARENT.get(path)

def nav_html(path):
    active = active_target(path)
    used = False
    out = []
    for heading, items in NAV_GROUPS:
        if heading:
            out.append("<h4>%s</h4>" % heading)
        for label, target, badge in items:
            is_active = (target == active and not used)
            if is_active:
                used = True
            cls = "navlink active" if is_active else "navlink"
            badge_html = '<span class="navbadge">%s</span>' % badge if badge else ""
            out.append('<a class="%s" href="%s">%s%s</a>'
                       % (cls, relhref(path, target), label, badge_html))
    return "".join(out)

# (path, title, breadcrumb, body_html, next_path, next_label, greeting subtitle or None)
PAGES = []

def page(path, title, crumb, body, nxt, nxt_label, sub=None):
    PAGES.append((path, title, crumb, body, nxt, nxt_label, sub))

# ---------------- Landing ----------------
page("index.html", "Anaya Living — run your shop in one place",
     "Home",
     """<p>Anaya Living is the shop system for a neighbourhood store. One place to sell, keep stock right, pay suppliers, and see how the shop is doing — from the till to the month-end money.</p>
<div class="card"><h2>Two ways in</h2>
<p><a class="btn" href="entry/signup.html">Start free trial</a> <a class="btn secondary" href="entry/login.html">Log in</a></p>
<p>New to Anaya? Start a free trial and set up your shop in about an hour. Already have an account? Log in and pick up where you left off.</p></div>
<div class="card"><h2>Your day, in order</h2>
<ol>
<li><a href="day/open-day.html">Open the day</a> — count the cash, open the till.</li>
<li><a href="day/sell.html">Sell</a> — serve customers at the till.</li>
<li><a href="day/return.html">Handle a return</a> — take goods back, give money back or swap.</li>
<li><a href="day/receive-stock.html">Receive stock</a> — check what the supplier brought.</li>
<li><a href="day/check-stock.html">Check stock</a> — see what is low before you run out.</li>
<li><a href="day/close-day.html">Close the day</a> — count the cash, see the day's sales.</li>
</ol></div>
<div class="card"><h2>Set up and connect</h2>
<p><a href="admin/company.html">Setting up your business</a> — your company, your shops, your tills, your team, your goods and prices, your tax details, your suppliers, and how you take payment. Then see <a href="map/fits-together.html">how head office, shops and tills fit together</a> — head office sets things once, each shop gets what it needs, and sales come back up so you can see every shop in one place.</p></div>
<div class="card"><h2>Your tills</h2>
<p><a href="tills/index.html">Your tills</a> — set a till up, open it in the morning, sell, take cash, card and UPI, handle a return, close it at night — and what happens <a href="tills/no-internet.html">when the internet goes down</a> (you keep selling).</p></div>
<div class="card"><h2>How your business is doing</h2>
<p><a href="business/index.html">How your business is doing</a> — today's picture, sales, stock, money, tax, customers and loyalty, suppliers — and <a href="business/reports-list.html">all the reports in one list</a>, each one answering a plain question.</p></div>
<div class="card"><h2>Beyond the day</h2>
<p><a href="cycle/order-stock.html">Order stock</a> · <a href="cycle/sell-online.html">Sell online</a> · <a href="cycle/sell-wholesale.html">Sell to wholesale buyers</a> · <a href="cycle/money-profit.html">Money and profit</a> · <a href="cycle/plan-next-week.html">Plan next week</a></p>
<p>Everything is linked. A sale takes stock down. A delivery brings it back up. Money in and money out are shown in the same place.</p></div>
<div class="card"><h2>See it as a shop owner would</h2>
<p>Meera Joshi is a regular customer at the Main Road store. Colgate is ₹99, Toor Dal is ₹165, Amul Milk is ₹66. A typical bill is ₹330. Stock is shown in plain numbers: 28 in stock, 18 available to sell.</p></div>""",
     "entry/signup.html", "Start free trial",
     sub="Sell, keep stock right, pay suppliers, and see how the shop is doing.")

# ---------------- Entry ----------------
page("entry/signup.html", "Create your account",
     "Home › Start free trial",
     """<p>Tell us about your shop. This takes about two minutes.</p>
<form action="verify.html" method="get">
<label for="biz">Shop or business name</label>
<input id="biz" name="biz" value="Anaya Living">
<label for="name">Your name</label>
<input id="name" name="name" placeholder="e.g. Babi">
<label for="email">Email</label>
<input id="email" name="email" type="email" placeholder="you@yourshop.in">
<label for="phone">Phone</label>
<input id="phone" name="phone" placeholder="10-digit mobile number">
<label for="gstin">GSTIN</label>
<input id="gstin" name="gstin" placeholder="Your GST number, if you have one">
<label for="pass">Choose a password</label>
<input id="pass" name="pass" type="password" placeholder="At least 8 characters">
<p><a class="btn" href="verify.html">Create my account</a></p>
</form>
<p>By continuing you agree to the trial terms. No card is needed for the trial.</p>
<p>Already have an account? <a href="login.html">Log in</a>.</p>""",
     "entry/verify.html", "Check your email")

page("entry/verify.html", "Check your email",
     "Home › Start free trial › Check your email",
     """<p>We sent a 6-digit code to your email. Type it here to prove the email is yours.</p>
<form action="business-details.html" method="get">
<label for="code">6-digit code</label>
<input id="code" name="code" placeholder="• • • • • •">
<p><a class="btn" href="business-details.html">Confirm my email</a></p>
</form>
<p>Didn't get it? <a href="verify.html">Send the code again</a>. Check your spam folder too.</p>""",
     "entry/business-details.html", "Add your business details")

page("entry/business-details.html", "Your business details",
     "Home › Start free trial › Business details",
     """<p>These details appear on your bills and tax papers. Get them right once, and you won't have to type them again.</p>
<form action="set-up-shop.html" method="get">
<label for="legal">Legal business name</label>
<input id="legal" name="legal" value="Anaya Living">
<label for="gstin2">GSTIN</label>
<input id="gstin2" name="gstin2" placeholder="Your GST number">
<label for="addr">Shop address</label>
<input id="addr" name="addr" value="Main Road">
<label for="city">City</label>
<input id="city" name="city" value="Kolkata">
<label for="state">State</label>
<input id="state" name="state" value="West Bengal">
<label for="pan">PAN</label>
<input id="pan" name="pan" placeholder="Your PAN">
<p><a class="btn" href="set-up-shop.html">Save and continue</a></p>
</form>""",
     "entry/set-up-shop.html", "Set up your shop")

page("entry/set-up-shop.html", "Set up your shop",
     "Home › Start free trial › Set up your shop",
     """<p>Your shop has one place and one till to start with. You can add more later.</p>
<table class="kv">
<tr><th>Shop</th><td>Anaya Living — Main Road store</td></tr>
<tr><th>Till</th><td>Till 1 — Cash, Card and UPI accepted</td></tr>
<tr><th>Opening cash</th><td>₹5,000 in the till at the start of the day</td></tr>
<tr><th>Prices</th><td>Set at head office, same in every shop</td></tr>
<tr><th>Buying</th><td>Ordered from head office, same for every shop</td></tr>
</table>
<p>Want each shop to set its own prices or buy on its own? You can change that later, in Settings.</p>
<p>There is more to set up than one shop and one till. <a href="../admin/company.html">Setting up your business</a> walks through it in order: your company, your shops, your tills, your team, your goods and prices, your tax details, your suppliers, and how you take payment.</p>
<p><a class="btn" href="invite-team.html">Save my shop</a></p>""",
     "entry/invite-team.html", "Invite your team")

page("entry/invite-team.html", "Invite your team",
     "Home › Start free trial › Invite your team",
     """<p>Give each person the work they should see — nothing more. Each person logs in and lands on their own work.</p>
<table class="data"><tr><th>Person</th><th>Their work</th><th>Lands on</th></tr>
<tr><td>Owner</td><td>Whole shop: sales, money, staff</td><td><a href="dashboard-owner.html">Owner page</a></td></tr>
<tr><td>Store manager</td><td>Today's shop: sales, stock, staff</td><td><a href="dashboard-manager.html">Manager page</a></td></tr>
<tr><td>Cashier</td><td>The till: sell, returns, close the day</td><td><a href="dashboard-cashier.html">Cashier page</a></td></tr>
<tr><td>Stock keeper</td><td>Stock: receive, check, move</td><td><a href="dashboard-stockkeeper.html">Stock keeper page</a></td></tr>
</table>
<form action="login.html" method="get">
<label for="inv">Invite by email</label>
<input id="inv" name="inv" type="email" placeholder="teammate@yourshop.in">
<p><a class="btn" href="login.html">Send invite and finish</a></p>
</form>
<p>You can skip this and invite people later.</p>""",
     "entry/login.html", "Log in")

page("entry/login.html", "Log in",
     "Home › Log in",
     """<p>Welcome back. Log in to see your work.</p>
<form action="getting-started.html" method="get">
<label for="lemail">Email</label>
<input id="lemail" name="lemail" type="email" placeholder="you@yourshop.in">
<label for="lpass">Password</label>
<input id="lpass" name="lpass" type="password" placeholder="Your password">
<p><a class="btn" href="getting-started.html">Log in</a></p>
</form>
<p><a href="login.html">Forgot your password?</a> We will email you a link to set a new one.</p>
<div class="card"><h2>Try it as each person</h2>
<p>This is a demo, so pick a person to see their page:</p>
<p><a class="btn secondary" href="dashboard-owner.html">Owner</a> <a class="btn secondary" href="dashboard-manager.html">Store manager</a> <a class="btn secondary" href="dashboard-cashier.html">Cashier</a> <a class="btn secondary" href="dashboard-stockkeeper.html">Stock keeper</a></p></div>""",
     "entry/getting-started.html", "See your getting started list")

page("entry/getting-started.html", "Getting started — your first hour",
     "Home › Getting started",
     """<p>Seven small jobs. Tick them off and your shop is ready to trade.</p>
<ol>
<li><span class="done">✓</span> <a href="business-details.html">Business details</a> — done.</li>
<li><span class="done">✓</span> <a href="set-up-shop.html">Shop and till</a> — done.</li>
<li><a href="../cycle/order-stock.html">Add your goods</a> — your price list is already in: Colgate ₹99, Toor Dal ₹165, Amul Milk ₹66.</li>
<li><a href="invite-team.html">Invite your team</a> — or do it later.</li>
<li><a href="../day/open-day.html">Open the day</a> — count the ₹5,000 opening cash.</li>
<li><a href="../day/sell.html">Make your first sale</a> — try a ₹330 bill for Meera Joshi.</li>
<li><a href="../day/close-day.html">Close the day</a> — count the cash and see the day's sales.</li>
</ol>
<p>Stuck? Start with <a href="dashboard-cashier.html">the cashier page</a> — it shows only today's work.</p>""",
     "entry/dashboard-owner.html", "Go to your page")

page("entry/dashboard-owner.html", "Your shop today — Owner",
     "Home › Your page",
     f"""<div class="statgrid">
<div class="stat"><div class="stat-label">Sales today</div><div class="stat-value">₹18,450</div><div class="stat-trend up">↑ up on last week · 62 bills</div>{SPARK_UP}</div>
<div class="stat"><div class="stat-label">Money in the till</div><div class="stat-value">₹23,450</div><div class="stat-trend">cash ₹5,000 at open, plus today's cash sales</div>{SPARK_UP_TEAL}</div>
<div class="stat"><div class="stat-label">Profit this week</div><div class="stat-value">₹41,200</div><div class="stat-trend up">↑ after the cost of goods</div>{SPARK_UP}</div>
<div class="stat"><div class="stat-label">Needs you</div><div class="stat-value">2</div><div class="stat-trend down">1 return to approve · 1 bill to pay</div>{SPARK_FLAT_AMBER}</div>
</div>
<div class="dashgrid">
<div class="dashlet"><h2>My approvals</h2>
<div class="dashrow"><div><div><span class="modtag">Return</span><b>Meera Joshi's Toor Dal, ₹165</b></div><div class="muted">Check the goods, then give the money back</div></div><span class="pill pill-red">needs you</span></div>
<div class="dashrow"><div><div><span class="modtag">Bill</span><b>Supplier bill, ₹18,900</b></div><div class="muted">Due this week — check what arrived first</div></div><span class="pill pill-red">needs you</span></div>
<p><a href="../business/what-needs-you.html">See what needs you</a></p></div>
<div class="dashlet"><h2>Your work</h2>
<ul>
<li><a href="../admin/company.html">Setting up your business</a> — company, shops, tills, team, goods, tax, suppliers, payments.</li>
<li><a href="../map/fits-together.html">How head office, shops and tills fit together</a> — and how sales come back up to you.</li>
<li><a href="../business/index.html">How your business is doing</a> — today's picture and all the reports.</li>
<li><a href="../cycle/reports.html">See reports</a> — sales, profit, stock, and what is selling best.</li>
<li><a href="../cycle/money-profit.html">Money and profit</a> — what came in, what went out, what is left.</li>
<li><a href="../cycle/pay-suppliers.html">Pay suppliers</a> — one bill is due this week.</li>
<li><a href="../cycle/plan-next-week.html">Plan next week</a> — what sold, what to order again.</li>
</ul></div>
</div>""",
     "../cycle/money-profit.html", "Check this week's money",
     sub="Sales are up — one supplier bill is due this week.")

page("entry/dashboard-manager.html", "Your shop today — Store manager",
     "Home › Your page",
     f"""<div class="statgrid">
<div class="stat"><div class="stat-label">Till</div><div class="stat-value">Closed</div><div class="stat-trend">open it to start selling</div>{SPARK_FLAT_MUTED}</div>
<div class="stat"><div class="stat-label">Toor Dal left</div><div class="stat-value">6</div><div class="stat-trend down">↓ low — order more</div>{SPARK_DOWN}</div>
<div class="stat"><div class="stat-label">Colgate in stock</div><div class="stat-value">28</div><div class="stat-trend">18 available to sell</div>{SPARK_FLAT}</div>
<div class="stat"><div class="stat-label">Deliveries today</div><div class="stat-value">1</div><div class="stat-trend">from Anaya Wholesale</div>{SPARK_FLAT}</div>
</div>
<div class="dashgrid">
<div class="dashlet"><h2>Your work</h2>
<ul>
<li><a href="../day/open-day.html">Open the day</a></li>
<li><a href="../tills/index.html">Your tills</a> — open, sell, close, and what to do if the internet goes down.</li>
<li><a href="../day/check-stock.html">Check stock</a> — what is low, what to order.</li>
<li><a href="../business/stock-reports.html">Stock reports</a> — what ran out, what is getting old.</li>
<li><a href="../day/receive-stock.html">Receive stock</a> — check the delivery when it arrives.</li>
<li><a href="../day/close-day.html">Close the day</a> — count the cash, see the day's sales.</li>
</ul></div>
<div class="dashlet"><h2>What needs you</h2>
<div class="dashrow"><div><div><span class="modtag">Stock</span><b>Toor Dal is low</b></div><div class="muted">6 left at Main Road — order 20 from Anaya Wholesale</div></div><span class="pill pill-red">needs you</span></div>
<div class="dashrow"><div><div><span class="modtag">Till</span><b>1 price changed at a till</b></div><div class="muted">A cashier changed a price — the manager has checked it</div></div><span class="pill pill-green">approved</span></div>
<p><a href="../business/what-needs-you.html">See what needs you</a></p></div>
</div>
<p>Staff today: cashier on Till 1, stock keeper in the back room.</p>""",
     "../day/open-day.html", "Open the day",
     sub="Open the day, count the cash, and check what is low.")

page("entry/dashboard-cashier.html", "Your day — Cashier",
     "Home › Your page",
     f"""<div class="statgrid">
<div class="stat"><div class="stat-label">Opening cash</div><div class="stat-value">₹5,000</div><div class="stat-trend">Till 1</div>{SPARK_FLAT}</div>
<div class="stat"><div class="stat-label">Usual bill</div><div class="stat-value">₹330</div><div class="stat-trend">Meera Joshi, a regular</div>{SPARK_FLAT}</div>
<div class="stat"><div class="stat-label">Colgate in stock</div><div class="stat-value">28</div><div class="stat-trend">18 available to sell</div>{SPARK_FLAT}</div>
<div class="stat"><div class="stat-label">Bills today</div><div class="stat-value">62</div><div class="stat-trend">₹18,450 in sales</div>{SPARK_UP_TEAL}</div>
</div>
<div class="dashgrid">
<div class="dashlet"><h2>Your day, in order</h2>
<ol>
<li><a href="../day/open-day.html">Open the day</a></li>
<li><a href="../day/sell.html">Sell</a> — Meera Joshi is a regular; her usual bill is ₹330.</li>
<li><a href="../day/return.html">Handle a return</a> — if a customer brings goods back.</li>
<li><a href="../day/close-day.html">Close the day</a> — count the cash.</li>
</ol></div>
<div class="dashlet"><h2>At the till</h2>
<p>Colgate ₹99 · Toor Dal ₹165 · Amul Milk ₹66. Cash, Card and UPI are all accepted. If the price looks wrong, ask the manager — don't change it at the till. See <a href="../tills/index.html">your tills</a> for opening, closing, returns and what to do when the internet goes down.</p>
<p><a class="btn secondary" href="../tills/sell-at-till.html">Sell at the till</a> <a class="btn secondary" href="../tills/close-till.html">Close the till at night</a></p></div>
</div>""",
     "../day/open-day.html", "Open the day",
     sub="Count the ₹5,000, open Till 1, and start selling.")

page("entry/dashboard-stockkeeper.html", "Your day — Stock keeper",
     "Home › Your page",
     f"""<div class="statgrid">
<div class="stat"><div class="stat-label">Colgate in stock</div><div class="stat-value">28</div><div class="stat-trend">18 available to sell</div>{SPARK_FLAT}</div>
<div class="stat"><div class="stat-label">Toor Dal left</div><div class="stat-value">6</div><div class="stat-trend down">↓ low</div>{SPARK_DOWN}</div>
<div class="stat"><div class="stat-label">Amul Milk in stock</div><div class="stat-value">41</div><div class="stat-trend up">↑ plenty</div>{SPARK_UP_TEAL}</div>
<div class="stat"><div class="stat-label">Delivery today</div><div class="stat-value">1</div><div class="stat-trend">from Anaya Wholesale</div>{SPARK_FLAT}</div>
</div>
<div class="dashgrid">
<div class="dashlet"><h2>Your day, in order</h2>
<ol>
<li><a href="../day/receive-stock.html">Receive stock</a> — count what arrived, note anything short or broken.</li>
<li><a href="../day/check-stock.html">Check stock</a> — Colgate: 28 in stock, 18 available to sell. Toor Dal is low.</li>
<li><a href="../cycle/move-stock.html">Move stock</a> — send stock where it is needed.</li>
<li><a href="../cycle/order-stock.html">Order stock</a> — tell the manager what is running low.</li>
</ol></div>
<div class="dashlet"><h2>Remember</h2>
<p>Goods that come back from customers stay aside until you have looked at them. Only good goods go back on the shelf.</p>
<p><a href="../business/stock-reports.html">Stock reports</a> show what ran out, what is getting old, and what was lost or damaged.</p></div>
</div>""",
     "../day/receive-stock.html", "Receive stock",
     sub="A delivery from Anaya Wholesale is expected today.")

# ---------------- Day ----------------
page("day/open-day.html", "Open the day",
     "Home › Today › Open the day",
     """<p>Before the first customer, open the till and count the cash.</p>
<table class="kv">
<tr><th>Opening cash</th><td>₹5,000 — count it and confirm it is all there.</td></tr>
<tr><th>Till</th><td>Till 1 — Cash, Card and UPI ready.</td></tr>
<tr><th>Prices today</th><td>Colgate ₹99 · Toor Dal ₹165 · Amul Milk ₹66.</td></tr>
<tr><th>Stock to watch</th><td>Toor Dal is low: 6 left. Colgate: 28 in stock, 18 available to sell.</td></tr>
</table>
<p>Count the cash, open the till, and you are ready to sell.</p>""",
     "sell.html", "Start selling")

page("day/sell.html", "Sell at the till",
     "Home › Today › Sell",
     """<p>Scan or pick the goods, take the payment, hand over the bill.</p>
<table class="data"><tr><th>Goods</th><th>Price</th><th>How many</th><th>Total</th></tr>
<tr><td>Colgate</td><td>₹99</td><td>1</td><td>₹99</td></tr>
<tr><td>Toor Dal</td><td>₹165</td><td>1</td><td>₹165</td></tr>
<tr><td>Amul Milk</td><td>₹66</td><td>1</td><td>₹66</td></tr>
<tr><td><b>Bill total</b></td><td></td><td></td><td><b>₹330</b></td></tr></table>
<p><b>Customer:</b> Meera Joshi — a regular. She earns points on this bill.</p>
<p><b>How did she pay?</b> Cash, Card or UPI. After the sale, Colgate goes from 28 in stock to 27, and from 18 available to sell to 17.</p>
<p><a class="btn" href="close-day.html">Take the payment and finish the bill</a></p>""",
     "close-day.html", "Close the day")

page("day/return.html", "Handle a return",
     "Home › Today › Return",
     """<p>A customer brings goods back. Be kind, be quick, and keep the goods aside until they are checked.</p>
<ol>
<li>Find the first bill — ask for the bill number or the customer's name.</li>
<li>Look at the goods. Good goods go back on the shelf. Broken or used goods don't.</li>
<li>Give the money back the same way they paid, or swap for other goods.</li>
<li>Goods that came back stay aside until the stock keeper has looked at them.</li>
</ol>
<p><b>Example:</b> Meera Joshi brings back Toor Dal, ₹165. Money back on UPI, the same way she paid. Stock goes back up only after the goods are checked and found good.</p>""",
     "check-stock.html", "Check the stock after the return")

page("day/receive-stock.html", "Receive stock",
     "Home › Today › Receive stock",
     """<p>The supplier's van is here. Count everything before you sign.</p>
<table class="data"><tr><th>Goods</th><th>Ordered</th><th>Arrived</th><th>Notes</th></tr>
<tr><td>Colgate</td><td>20</td><td>20</td><td>All good</td></tr>
<tr><td>Toor Dal</td><td>10</td><td>9</td><td>1 short — noted for the supplier</td></tr>
<tr><td>Amul Milk</td><td>12</td><td>12</td><td>All good</td></tr></table>
<p>Count first, sign after. Short or broken goods are written down and told to the supplier — they are not paid for until that is settled.</p>""",
     "check-stock.html", "Check the stock now")

page("day/check-stock.html", "Check stock",
     "Home › Today › Check stock",
     """<p>See what you have, what is low, and what is free to sell.</p>
<table class="data"><tr><th>Goods</th><th>In stock</th><th>Available to sell</th><th>Say</th></tr>
<tr><td>Colgate</td><td>28</td><td>18</td><td>Fine for today</td></tr>
<tr><td>Toor Dal</td><td>6</td><td>6</td><td>Low — order more</td></tr>
<tr><td>Amul Milk</td><td>41</td><td>41</td><td>Plenty</td></tr></table>
<p>"Available to sell" is what is left after setting aside goods already promised to other customers and goods kept aside for checking. If it reaches zero, the till will not sell it — that stops you promising goods you don't have.</p>
<p><a class="btn" href="../cycle/order-stock.html">Order more Toor Dal</a></p>""",
     "../cycle/order-stock.html", "Order stock")

page("day/close-day.html", "Close the day",
     "Home › Today › Close the day",
     """<p>Count the cash, check it against the day's bills, and close the till.</p>
<table class="kv">
<tr><th>Bills today</th><td>62 bills</td></tr>
<tr><th>Sales today</th><td>₹18,450</td></tr>
<tr><th>Cash in the till</th><td>₹5,000 at open + cash sales − cash given back</td></tr>
<tr><th>Card and UPI</th><td>Shown separately, so the bank money can be matched later</td></tr>
</table>
<p>If the cash count and the bills don't agree, write down the difference and tell the manager. Don't change a bill to make it agree.</p>""",
     "../cycle/reports.html", "See today's reports")

# ---------------- Cycle ----------------
page("cycle/order-stock.html", "Order stock",
     "Home › Orders › Order stock",
     """<p>When goods run low, order more from your supplier. Order before you run out — not after.</p>
<table class="data"><tr><th>Goods</th><th>In stock</th><th>Order</th><th>From</th></tr>
<tr><td>Toor Dal</td><td>6</td><td>20</td><td>Anaya Wholesale</td></tr>
<tr><td>Colgate</td><td>28</td><td>20</td><td>Anaya Wholesale</td></tr>
<tr><td>Amul Milk</td><td>41</td><td>—</td><td>Plenty for now</td></tr></table>
<p>Send the order to the supplier. When the goods arrive, count them before you sign — see <a href="goods-received.html">Goods received</a>.</p>""",
     "goods-received.html", "See goods received")

page("cycle/goods-received.html", "Goods received",
     "Home › Orders › Goods received",
     """<p>The order has arrived. Count it, check it, and put it away.</p>
<p><b>From Anaya Wholesale, today:</b> Colgate 20 — all good. Toor Dal 9 of 10 — 1 short, noted for the supplier.</p>
<p>Short or broken goods are written down and told to the supplier. They are not paid for until that is settled. Good goods go on the shelf, and the stock count goes up.</p>""",
     "pay-suppliers.html", "Pay the supplier")

page("cycle/make-goods.html", "Make goods",
     "Home › Stock › Make goods",
     """<p>Some goods you make in your own back room, from raw goods you buy in.</p>
<ol>
<li>Take the raw goods out of stock — the count goes down.</li>
<li>Make the goods, and check the quality before they go on sale.</li>
<li>Finished goods go into stock, ready to sell.</li>
<li>Anything wasted or spoiled is written down, so the cost is honest.</li>
</ol>
<p><b>Example:</b> scented candles made in the back room. The raw goods for 5 candles are taken out, 5 candles come back in after the quality check.</p>""",
     "../day/check-stock.html", "Check the stock now")

page("cycle/move-stock.html", "Move stock between shops",
     "Home › Stock › Move stock",
     """<p>One shop is short, another has plenty. Move the goods instead of buying more.</p>
<p><b>Example:</b> Main Road is short of Toor Dal, the Lake Town shop has 30. Send 10 over. The Main Road count goes up, the Lake Town count goes down — and the move is written down so nothing goes missing on the way.</p>
<p>Goods on the way are not promised to customers until they arrive.</p>""",
     "../day/check-stock.html", "Check the stock now")

page("cycle/sell-online.html", "Sell online",
     "Home › Sell › Sell online",
     """<p>Customers order on your website or a marketplace, and you send the goods to them.</p>
<ol>
<li>An online order comes in. The goods are set aside so the shop till can't sell them twice.</li>
<li>Pack the order and hand it to the courier.</li>
<li>Take the payment online. If the payment fails, the goods go back on sale.</li>
<li>When the customer gets the goods, the order is done.</li>
</ol>
<p>Online orders and shop sales both draw from the same stock — that's why "available to sell" matters.</p>""",
     "collect-payments.html", "Collect payments")

page("cycle/sell-wholesale.html", "Sell to wholesale buyers",
     "Home › Sell › Sell to wholesale buyers",
     """<p>Other shops and businesses buy from you in bulk, at wholesale prices.</p>
<ol>
<li>Agree the price and the amount with the buyer.</li>
<li>Before you promise the goods, check they can pay — if their credit is full, hold the order and talk to the owner.</li>
<li>Send the goods with a bill. They usually pay later, not at once.</li>
<li>Keep an eye on what they owe you, and chase it before it gets old.</li>
</ol>
<p>Wholesale bills are bigger, so a missed payment hurts more. Never send goods on credit without the owner's say-so.</p>""",
     "collect-payments.html", "Collect payments")

page("cycle/collect-payments.html", "Collect payments",
     "Home › Money › Collect payments",
     """<p>Money comes in at the till, online, and from wholesale buyers who pay later.</p>
<table class="kv">
<tr><th>At the till</th><td>Cash, Card and UPI — in hand at once.</td></tr>
<tr><th>Online</th><td>Paid when the order is placed, or when it is delivered.</td></tr>
<tr><th>Wholesale</th><td>Paid later. Watch what each buyer owes and how old it is.</td></tr>
</table>
<p>If a payment fails or comes in twice, it goes to the manager to sort out — it never just disappears.</p>""",
     "money-profit.html", "See money and profit")

page("cycle/pay-suppliers.html", "Pay suppliers",
     "Home › Money › Pay suppliers",
     """<p>Pay for what you received — and only for what you received.</p>
<ol>
<li>Match three things: what you ordered, what arrived, and what the supplier's bill says.</li>
<li>If the bill asks for more than arrived — like the 1 short Toor Dal — don't pay that part until the supplier agrees.</li>
<li>Pay what's right, and keep the proof with the bill.</li>
</ol>
<p>One person raises the payment, another approves it. That's how mistakes and misuse are caught.</p>""",
     "money-profit.html", "See money and profit")

page("cycle/money-profit.html", "Money and profit",
     "Home › Money › Money and profit",
     """<p>What came in, what went out, and what is left — for the shop and for each shop.</p>
<table class="kv">
<tr><th>Sales this week</th><td>₹1,24,300</td></tr>
<tr><th>Cost of the goods sold</th><td>₹83,100</td></tr>
<tr><th>Profit this week</th><td>₹41,200</td></tr>
<tr><th>Cash in hand</th><td>₹23,450</td></tr>
<tr><th>Owed to suppliers</th><td>₹18,900 — one bill due this week</td></tr>
<tr><th>Owed by wholesale buyers</th><td>₹12,400</td></tr>
</table>
<p>Profit is sales minus the cost of the goods and the running costs. The till cash, the bank, and the books should all agree at the end of the week.</p>""",
     "tax-summary.html", "See the tax summary")

page("cycle/tax-summary.html", "Tax summary",
     "Home › Money › Tax summary",
     """<p>Tax collected on sales, tax paid on purchases, and what you owe the government.</p>
<table class="kv">
<tr><th>Tax collected on sales</th><td>₹14,820</td></tr>
<tr><th>Tax paid on purchases</th><td>₹9,640</td></tr>
<tr><th>Tax to pay</th><td>₹5,180</td></tr>
</table>
<p>Your bills carry the tax break-up. At the end of the month, file what you owe and keep the filed papers — once filed, the month's numbers are frozen and can't be changed.</p>""",
     "reports.html", "See reports")

page("cycle/reports.html", "Reports",
     "Home › Reports",
     """<p>Every report answers one plain question.</p>
<ul>
<li><a href="money-profit.html">How much money did we make?</a> — sales, costs, profit.</li>
<li><a href="../day/check-stock.html">What stock do we have?</a> — what is low, what is stuck.</li>
<li><a href="plan-next-week.html">What sold best?</a> — the week's best and worst sellers.</li>
<li><a href="collect-payments.html">Who owes us money?</a> — wholesale buyers, and how old each amount is.</li>
<li><a href="pay-suppliers.html">Who do we owe?</a> — supplier bills and due dates.</li>
<li><a href="tax-summary.html">What tax do we owe?</a> — collected, paid, and to pay.</li>
</ul>
<p>All reports use the same numbers as the till and the stock counts — if a report and the till disagree, the till and the bills are the truth, and the difference is written down.</p>
<p>Want every report in one list? <a href="../business/reports-list.html">All reports, in one list</a> — 24 reports, each one answering a plain question.</p>""",
     "plan-next-week.html", "Plan next week")

page("cycle/plan-next-week.html", "Plan next week",
     "Home › Plan next week",
     """<p>Look back at the week, then decide what to order and what to change.</p>
<ol>
<li><b>What sold?</b> Colgate sold 42 this week, Toor Dal 31, Amul Milk 55.</li>
<li><b>What did we guess wrong?</b> We thought Toor Dal would sell 20 — it sold 31. Order more next time.</li>
<li><b>What is low?</b> Toor Dal: 6 left. Order 20 from Anaya Wholesale.</li>
<li><b>Anything odd?</b> One refund was much bigger than usual — the manager has looked at it.</li>
<li><b>What changes?</b> Put Toor Dal on the weekly order, not the fortnightly one.</li>
</ol>
<p>Write the plan down. Next week, check whether the plan was right — that's how the guessing gets better.</p>""",
     "order-stock.html", "Order the stock for next week")

page("cycle/customers.html", "Customers",
     "Home › Customers",
     """<p>Know your regulars, and look after them.</p>
<table class="data"><tr><th>Customer</th><th>Visits</th><th>Points</th><th>Notes</th></tr>
<tr><td>Meera Joshi</td><td>Every week</td><td>1,240</td><td>Usual bill ₹330 — Colgate, Toor Dal, Amul Milk</td></tr>
<tr><td>Regular 2</td><td>Twice a month</td><td>860</td><td>Pays by UPI</td></tr>
<tr><td>Regular 3</td><td>Once a month</td><td>410</td><td>Buys in bulk for a small shop</td></tr></table>
<p>Points are earned on every bill and spent like money on a later visit. If a customer's points look wrong, the manager sorts it out — points are never changed at the till.</p>""",
     "../day/sell.html", "Serve a customer")

# ---------------- Admin setup ----------------
page("admin/company.html", "Setting up your business — Your company",
     "Home › Setting up › Your company",
     """<p>Setting up takes about an hour, in this order. Each step opens the next one — you can't set up a till before you have a shop, and you can't set prices before you have goods.</p>
<table class="kv">
<tr><th>Company</th><td>Anaya Living</td></tr>
<tr><th>Legal name</th><td>Anaya Living — as on your tax papers</td></tr>
<tr><th>Address</th><td>Main Road, Kolkata</td></tr>
<tr><th>Tax number</th><td>Saved when you signed up — see <a href="../entry/business-details.html">your business details</a></td></tr>
</table>
<p>Get the company right first. Every shop, till and bill uses this name and address.</p>""",
     "admin/shops.html", "Set up your shops")

page("admin/shops.html", "Setting up your business — Your shops",
     "Home › Setting up › Your shops",
     """<p>One company can have many shops. Each shop has its own name, address, hours and till — but the goods and prices come from head office, so every shop sells the same things at the same price.</p>
<table class="data"><tr><th>Shop</th><th>Where</th><th>Hours</th><th>Tills</th></tr>
<tr><td>Main Road</td><td>Main Road, Kolkata</td><td>9 in the morning to 9 at night</td><td>Till 1</td></tr>
<tr><td>Lake Town</td><td>Lake Town, Kolkata</td><td>9 in the morning to 9 at night</td><td>Till 1</td></tr></table>
<p>To add a shop, give its name, address and hours. Its till is set up next. See <a href="../map/fits-together.html">how head office, shops and tills fit together</a>.</p>""",
     "admin/tills-setup.html", "Set up your tills")

page("admin/tills-setup.html", "Setting up your business — Your tills",
     "Home › Setting up › Your tills",
     """<p>A till is where a customer pays. Each shop has at least one till; a busy shop has two or three.</p>
<table class="data"><tr><th>Till</th><th>Shop</th><th>Takes</th><th>Opening cash</th></tr>
<tr><td>Till 1</td><td>Main Road</td><td>Cash, Card, UPI</td><td>₹5,000</td></tr>
<tr><td>Till 1</td><td>Lake Town</td><td>Cash, Card, UPI</td><td>₹5,000</td></tr></table>
<p>Give each till a name, say which shop it belongs to, and say what payment ways it takes. Opening cash is counted every morning — see <a href="../tills/open-till.html">opening a till in the morning</a>.</p>""",
     "admin/team-roles.html", "Set up your team")

page("admin/team-roles.html", "Setting up your business — Your team and what each person can do",
     "Home › Setting up › Your team",
     """<p>Each person sees only their own work. The owner sees everything; the cashier sees only the till.</p>
<table class="data"><tr><th>Person</th><th>Can do</th><th>Cannot do</th></tr>
<tr><td>Owner</td><td>Everything: sales, money, staff, prices</td><td>—</td></tr>
<tr><td>Store manager</td><td>Open and close the day, check stock, order goods</td><td>Change head office prices</td></tr>
<tr><td>Cashier</td><td>Sell, take payments, handle returns at the till</td><td>Change prices, see other shops' money</td></tr>
<tr><td>Stock keeper</td><td>Receive stock, check stock, move stock</td><td>Take money at the till</td></tr></table>
<p>Invite people by email — see <a href="../entry/invite-team.html">invite your team</a>. If a person leaves, take away their login the same day.</p>""",
     "admin/products-prices.html", "Add your goods and prices")

page("admin/products-prices.html", "Setting up your business — Your products and prices",
     "Home › Setting up › Your goods and prices",
     """<p>Your goods list is the heart of the shop. Prices are set at head office once, and every shop and till uses the same price.</p>
<table class="data"><tr><th>Goods</th><th>Price</th><th>Cost</th><th>In stock</th></tr>
<tr><td>Colgate</td><td>₹99</td><td>₹72</td><td>28</td></tr>
<tr><td>Toor Dal</td><td>₹165</td><td>₹128</td><td>6</td></tr>
<tr><td>Amul Milk</td><td>₹66</td><td>₹52</td><td>41</td></tr></table>
<p>Only the owner or the manager can change a price, and every change is written down with who made it and when. A cashier can never change a price at the till — if a price looks wrong, they ask the manager.</p>
<p>Want a price off for a week? That is an offer — see <a href="../business/reports-list.html">offers that worked</a> in the reports list.</p>""",
     "admin/tax-details.html", "Add your tax details")

page("admin/tax-details.html", "Setting up your business — Your tax details",
     "Home › Setting up › Your tax details",
     """<p>Tax is worked out from your bills, so you don't type it in by hand. What you need is set up once, here.</p>
<table class="kv">
<tr><th>Tax number</th><td>Saved when you signed up — see <a href="../entry/business-details.html">your business details</a></td></tr>
<tr><th>Tax on sales</th><td>Shown on every bill, kept aside — it is not your money, it belongs to the government</td></tr>
<tr><th>Tax on purchases</th><td>Shown on supplier bills — some of it you can claim back</td></tr>
<tr><th>Filing</th><td>Once a month. After you file, that month's numbers are frozen and can't be changed</td></tr>
</table>
<p>See <a href="../cycle/tax-summary.html">your tax summary</a> for what you collected, what you paid, and what you owe.</p>""",
     "admin/suppliers.html", "Add your suppliers")

page("admin/suppliers.html", "Setting up your business — Your suppliers",
     "Home › Setting up › Your suppliers",
     """<p>Suppliers bring you the goods. Keep their names, what they supply, and how long they take — so you know who to call when you run low.</p>
<table class="data"><tr><th>Supplier</th><th>Supplies</th><th>Takes</th><th>Pay</th></tr>
<tr><td>Anaya Wholesale</td><td>Colgate, Toor Dal, Amul Milk</td><td>2 days</td><td>Within 7 days of delivery</td></tr>
<tr><td>Supplier 2</td><td>Household goods</td><td>3 days</td><td>Within 7 days of delivery</td></tr>
<tr><td>Supplier 3</td><td>Fresh goods</td><td>1 day</td><td>On delivery</td></tr></table>
<p>When goods arrive short or broken, it is written down and told to the supplier — see <a href="../day/receive-stock.html">receive stock</a>.</p>""",
     "admin/payment-ways.html", "Choose how you take payment")

page("admin/payment-ways.html", "Setting up your business — Your payment ways",
     "Home › Setting up › Your payment ways",
     """<p>Say how customers can pay at your tills, online, and to wholesale buyers.</p>
<table class="data"><tr><th>Way to pay</th><th>Where</th><th>Money reaches you</th></tr>
<tr><td>Cash</td><td>At the till</td><td>In hand at once</td></tr>
<tr><td>Card</td><td>At the till, online</td><td>In the bank in 1–2 days</td></tr>
<tr><td>UPI</td><td>At the till, online</td><td>In the bank the same day</td></tr>
<tr><td>Pay later</td><td>Wholesale buyers only</td><td>Within the days you agreed</td></tr></table>
<p>Each till can take different ways — a small till might take cash and UPI only. If a payment fails or comes in twice, it goes to the manager to sort out. See <a href="../tills/payments.html">taking payments</a>.</p>""",
     "../tills/index.html", "See your tills")

# ---------------- Your tills ----------------
page("tills/index.html", "Your tills",
     "Home › Your tills",
     """<p>A till is where a customer pays — the point of sale at the front of the shop. This is where the day happens.</p>
<table class="data"><tr><th>Till</th><th>Shop</th><th>Takes</th><th>Now</th></tr>
<tr><td>Till 1</td><td>Main Road</td><td>Cash, Card, UPI</td><td>Closed — open it to start selling</td></tr></table>
<div class="card"><h2>A till's day, in order</h2>
<ol>
<li><a href="set-up-till.html">Setting up a till</a> — name it, pick its shop, choose payment ways.</li>
<li><a href="open-till.html">Opening a till in the morning</a> — count the cash, open up.</li>
<li><a href="sell-at-till.html">Selling at the till</a> — serve customers, one bill at a time.</li>
<li><a href="payments.html">Taking payments</a> — cash, card, UPI.</li>
<li><a href="return-at-till.html">Handling a return at the till</a> — take goods back, give money back.</li>
<li><a href="close-till.html">Closing a till at night</a> — count the cash, check it against the bills.</li>
<li><a href="no-internet.html">When the internet goes down</a> — you keep selling.</li>
</ol></div>
<p>Everything a till does — every bill, every return, every payment — goes up to its shop and then to head office, so the owner can see it all in one place. See <a href="../map/fits-together.html">how head office, shops and tills fit together</a>.</p>""",
     "tills/set-up-till.html", "Set up a till")

page("tills/set-up-till.html", "Setting up a till",
     "Home › Your tills › Set up a till",
     """<p>Before a till can sell, give it a name, a shop, and the ways it takes payment.</p>
<table class="kv">
<tr><th>Name</th><td>Till 1</td></tr>
<tr><th>Shop</th><td>Main Road</td></tr>
<tr><th>Takes</th><td>Cash, Card, UPI</td></tr>
<tr><th>Opening cash</th><td>₹5,000 — counted every morning</td></tr>
<tr><th>Who can use it</th><td>Cashiers on duty, and the manager</td></tr>
</table>
<p>Prices on the till come from head office — the till never sets its own prices. If a price looks wrong at the till, the cashier asks the manager.</p>""",
     "tills/open-till.html", "Open the till in the morning")

page("tills/open-till.html", "Opening a till in the morning",
     "Home › Your tills › Open a till",
     """<p>Before the first customer, open the till and count the cash.</p>
<ol>
<li>Count the opening cash — ₹5,000 — and confirm it is all there.</li>
<li>Open the till. Check the prices for today: Colgate ₹99, Toor Dal ₹165, Amul Milk ₹66.</li>
<li>Check what is low: Toor Dal has 6 left. Colgate: 28 in stock, 18 available to sell.</li>
</ol>
<p>If the cash count is short, write it down and tell the manager before you sell anything.</p>""",
     "tills/sell-at-till.html", "Start selling at the till")

page("tills/sell-at-till.html", "Selling at the till",
     "Home › Your tills › Sell at the till",
     """<p>Pick the goods, take the payment, hand over the bill. One customer at a time.</p>
<table class="data"><tr><th>Goods</th><th>Price</th><th>How many</th><th>Total</th></tr>
<tr><td>Colgate</td><td>₹99</td><td>1</td><td>₹99</td></tr>
<tr><td>Toor Dal</td><td>₹165</td><td>1</td><td>₹165</td></tr>
<tr><td>Amul Milk</td><td>₹66</td><td>1</td><td>₹66</td></tr>
<tr><td><b>Bill total</b></td><td></td><td></td><td><b>₹330</b></td></tr></table>
<p><b>Customer:</b> Meera Joshi — a regular. She earns points on this bill.</p>
<p>After the sale, Colgate goes from 28 in stock to 27, and from 18 available to sell to 17. The sale goes up to the shop and to head office, so the owner sees it the same day.</p>
<p>Done selling for the day? <a href="close-till.html">Close the till at night</a>.</p>
<p><a class="btn" href="payments.html">Take the payment</a></p>""",
     "tills/payments.html", "Take the payment")

page("tills/payments.html", "Taking payments at the till",
     "Home › Your tills › Take payments",
     """<p>Three ways to pay, and each one is handled a little differently.</p>
<table class="data"><tr><th>Way to pay</th><th>What you do</th><th>Money reaches you</th></tr>
<tr><td>Cash</td><td>Take the notes, give change, put it in the till</td><td>In hand at once</td></tr>
<tr><td>Card</td><td>Tap or swipe, wait for the machine to say yes</td><td>In the bank in 1–2 days</td></tr>
<tr><td>UPI</td><td>Show the code, wait for the phone to say paid</td><td>In the bank the same day</td></tr></table>
<p>If a card or UPI payment fails, don't hand over the goods — try again or take another way to pay. If money comes in twice by mistake, it goes to the manager to sort out; it never just disappears.</p>""",
     "tills/return-at-till.html", "Handle a return at the till")

page("tills/return-at-till.html", "Handling a return at the till",
     "Home › Your tills › Return at the till",
     """<p>A customer brings goods back. Be kind, be quick, and keep the goods aside until they are checked.</p>
<ol>
<li>Find the first bill — ask for the bill number or the customer's name.</li>
<li>Look at the goods. Good goods go back on the shelf. Broken or used goods don't.</li>
<li>Give the money back the same way they paid, or swap for other goods.</li>
<li>Goods that came back stay aside until the stock keeper has looked at them.</li>
</ol>
<p><b>Example:</b> Meera Joshi brings back Toor Dal, ₹165. Money back on UPI, the same way she paid. Stock goes back up only after the goods are checked and found good.</p>""",
     "tills/close-till.html", "Close the till at night")

page("tills/close-till.html", "Closing a till at night",
     "Home › Your tills › Close a till",
     """<p>Count the cash, check it against the day's bills, and close the till.</p>
<table class="kv">
<tr><th>Bills today</th><td>62 bills</td></tr>
<tr><th>Sales today</th><td>₹18,450</td></tr>
<tr><th>Cash in the till</th><td>₹5,000 at open + cash sales − cash given back</td></tr>
<tr><th>Card and UPI</th><td>Shown apart, so the bank money can be matched later</td></tr>
</table>
<p>If the cash count and the bills don't agree, write down the difference and tell the manager. Don't change a bill to make it agree. The day's sales go up to the shop and to head office when the till closes.</p>""",
     "tills/no-internet.html", "What happens when the internet goes down")

page("tills/no-internet.html", "When the internet goes down",
     "Home › Your tills › Internet down",
     """<p>The internet goes down. The till keeps selling — the shop does not stop.</p>
<ol>
<li><b>Keep selling.</b> The till works on its own. Prices stay as head office set them.</li>
<li><b>Every bill is saved on the till.</b> Nothing is lost, even if the power blips.</li>
<li><b>When the internet is back, the bills go up</b> — to the shop, then to head office — on their own. No one has to type them in again.</li>
<li><b>If a bill went up twice by mistake, it is counted once.</b> The till marks every bill, so a copy is never counted twice.</li>
</ol>
<p>Two rules while you are offline: if goods are down to zero available to sell, the till will not sell them — that stops you promising goods you don't have. And a price changed at head office while you are offline reaches the till only when you are back online — a bill already given keeps the price it was given at.</p>
<p>See <a href="../map/sales-go-up.html">how sales and stock go up to head office</a>.</p>""",
     "../map/fits-together.html", "See how it all fits together")

# ---------------- How it connects ----------------
page("map/fits-together.html", "How your business fits together",
     "Home › How it connects",
     """<p>Three layers, and everything flows both ways. Head office decides once. Shops and tills do the work. Sales and stock come back up.</p>
<table class="data"><tr><th>Layer</th><th>What it does</th></tr>
<tr><td>Head office</td><td>Sets the goods, the prices, the offers and the rules — once, for every shop</td></tr>
<tr><td>Shop</td><td>Sells, keeps stock, looks after customers, counts cash at night</td></tr>
<tr><td>Till</td><td>Where a customer pays — one till per counter</td></tr></table>
<p><b>Down:</b> head office sets a price — every shop and every till gets it. <b>Up:</b> every bill at every till goes up to its shop, then to head office — so the owner sees every shop in one place.</p>
<p>Each till is where a customer pays — see <a href="../tills/index.html">your tills</a>.</p>
<p>See it with real numbers: <a href="one-shop.html">one shop, one till — a day in the life</a>.</p>""",
     "map/one-shop.html", "See one shop, one till")

page("map/one-shop.html", "One shop, one till — a day in the life",
     "Home › How it connects › One shop, one till",
     """<p>Anaya Living, Main Road shop, Till 1. One day, from morning to night.</p>
<ol>
<li><b>Morning — head office.</b> The price of Colgate is set at ₹99. The Main Road shop and Till 1 get the price.</li>
<li><b>Morning — the shop.</b> The manager opens the day, counts ₹5,000 opening cash, opens Till 1. Colgate: 28 in stock, 18 available to sell.</li>
<li><b>Day — the till.</b> Meera Joshi buys Colgate, Toor Dal and Amul Milk — a ₹330 bill, paid on UPI. Colgate goes to 27 in stock, 17 available to sell.</li>
<li><b>Day — more sales.</b> 62 bills by night, ₹18,450 in sales. Every bill goes up to the shop as it happens.</li>
<li><b>Night — the shop.</b> The cashier closes the till, counts the cash, checks it against the bills.</li>
<li><b>Night — head office.</b> Head office sees the whole day for Main Road: sales, best sellers, stock left, money in — without anyone typing it in.</li>
</ol>
<p>If the internet had gone down at noon, the till would have kept selling, and the bills would have gone up when it came back. See <a href="sales-go-up.html">how sales and stock go up to head office</a>.</p>""",
     "map/sales-go-up.html", "See how sales go up")

page("map/sales-go-up.html", "How sales and stock go up to head office",
     "Home › How it connects › Sales go up",
     """<p>Every bill, return and delivery at a till travels up, in this order.</p>
<ol>
<li><b>Till.</b> The bill is made and saved at the till.</li>
<li><b>Shop.</b> The shop's numbers go up: stock down by what was sold, money up by what was paid.</li>
<li><b>Head office.</b> Head office sees it: sales for the shop, stock left, money in — and the same for every other shop, in one place.</li>
<li><b>Reports.</b> The numbers land in the reports — sales, stock, money and tax — so the owner reads them, not types them.</li>
</ol>
<p>Money is checked in its own way: the till cash is counted at night, card and UPI money is matched against the bank, and any difference is written down for the manager. If the internet is down, the bills wait safely on the till and go up when it is back.</p>""",
     "map/two-shops.html", "See two shops, one view")

page("map/two-shops.html", "Two shops, one view",
     "Home › How it connects › Two shops",
     """<p>Head office sees both shops side by side — same goods, same prices, different days.</p>
<table class="data"><tr><th></th><th>Main Road</th><th>Lake Town</th></tr>
<tr><td>Bills today</td><td>62</td><td>48</td></tr>
<tr><td>Sales today</td><td>₹18,450</td><td>₹13,900</td></tr>
<tr><td>Best seller</td><td>Amul Milk</td><td>Colgate</td></tr>
<tr><td>Low stock</td><td>Toor Dal: 6 left</td><td>Toor Dal: 30 left</td></tr>
<tr><td>Money in the till</td><td>₹23,450</td><td>₹19,800</td></tr></table>
<p>Main Road is short of Toor Dal and Lake Town has plenty — so head office moves 10 over instead of buying more. See <a href="../cycle/move-stock.html">move stock between shops</a>. And the owner can compare the shops in <a href="../business/sales-reports.html">sales reports</a>.</p>""",
     "../business/index.html", "See how your business is doing")

# ---------------- How business is doing ----------------
page("business/index.html", "How your business is doing",
     "Home › How business is doing",
     f"""<div class="statgrid">
<div class="stat"><div class="stat-label">Sales today</div><div class="stat-value">₹18,450</div><div class="stat-trend">62 bills · Main Road</div>{SPARK_UP_TEAL}</div>
<div class="stat"><div class="stat-label">Best seller</div><div class="stat-value">Amul Milk</div><div class="stat-trend">55 sold this week</div>{SPARK_UP}</div>
<div class="stat"><div class="stat-label">Low stock</div><div class="stat-value">Toor Dal</div><div class="stat-trend down">↓ 6 left — order more</div>{SPARK_DOWN}</div>
<div class="stat"><div class="stat-label">Money in the till</div><div class="stat-value">₹23,450</div><div class="stat-trend">1 bill of ₹18,900 due</div>{SPARK_FLAT}</div>
</div>
<div class="dashgrid">
<div class="dashlet"><h2>Look closer</h2>
<ul>
<li><a href="today.html">Today's picture</a> — sales, best sellers, low stock, money in vs money out.</li>
<li><a href="sales-reports.html">Sales reports</a> — what sold, where, and how much money it made.</li>
<li><a href="stock-reports.html">Stock reports</a> — what is running low, what is not moving, what was lost.</li>
<li><a href="money-reports.html">Money reports</a> — profit, cash, what customers owe you, what you owe suppliers.</li>
<li><a href="tax-reports.html">Tax reports</a> — what tax you collected and what you can claim back.</li>
<li><a href="customers-loyalty.html">Customers and loyalty</a> — who buys, who comes back, points owed.</li>
<li><a href="supplier-reports.html">Supplier reports</a> — who delivers on time, which bills to hold.</li>
<li><a href="reports-list.html">All reports, in one list</a> — every report, each answering a plain question.</li>
<li><a href="what-needs-you.html">What needs you</a> — returns to approve, bills to pay, things that look odd.</li>
</ul></div>
<div class="dashlet"><h2>What happened today</h2>
<div class="dashrow"><div><div><span class="modtag">Till</span><b>Meera Joshi's ₹330 bill</b></div><div class="muted">Paid on UPI</div></div><span class="pill pill-green">delivered</span></div>
<div class="dashrow"><div><div><span class="modtag">Stock</span><b>Colgate 20 arrived</b></div><div class="muted">All good</div></div><span class="pill pill-green">delivered</span></div>
<div class="dashrow"><div><div><span class="modtag">Stock</span><b>Toor Dal 1 short</b></div><div class="muted">Noted for the supplier</div></div><span class="pill pill-amber">pending</span></div>
<p><a href="what-needs-you.html">See what needs you</a></p></div>
</div>
<p>The owner sees all of this. The store manager sees the shop's reports. The stock keeper sees the stock reports. Each person sees only their own work.</p>""",
     "business/today.html", "See today's picture",
     sub="Today, this week, and what needs you — in one place.")

page("business/today.html", "Today's picture",
     "Home › How business is doing › Today",
     f"""<div class="statgrid">
<div class="stat"><div class="stat-label">Sales today</div><div class="stat-value">₹18,450</div><div class="stat-trend">62 bills</div>{SPARK_UP_TEAL}</div>
<div class="stat"><div class="stat-label">Best sellers</div><div class="stat-value">Amul Milk</div><div class="stat-trend">55 this week · Colgate 42 · Toor Dal 31</div>{SPARK_UP}</div>
<div class="stat"><div class="stat-label">Low stock</div><div class="stat-value">Toor Dal</div><div class="stat-trend down">↓ 6 left · Colgate 28 in stock, 18 to sell</div>{SPARK_DOWN}</div>
<div class="stat"><div class="stat-label">Money out</div><div class="stat-value">₹18,900</div><div class="stat-trend">1 supplier bill due this week</div>{SPARK_FLAT_AMBER}</div>
</div>
<div class="dashgrid">
<div class="dashlet"><h2>Money in</h2>
<p>Cash, card and UPI from today's bills.</p></div>
<div class="dashlet"><h2>Look closer</h2>
<p><a href="sales-reports.html">Sales reports</a> show what sold and where.</p>
<p><a href="stock-reports.html">Stock reports</a> show what is low and what is stuck.</p></div>
</div>""",
     "business/sales-reports.html", "See sales reports",
     sub="Sales, best sellers, low stock, money in and money out.")

page("business/sales-reports.html", "Sales reports",
     "Home › How business is doing › Sales reports",
     """<p>What sold, where it sold, and how much money it made.</p>
<ul>
<li><b>Daily sales</b> — How much did we sell today, and how does it compare with yesterday and last week?</li>
<li><b>Shop comparison</b> — Which shop sold best, shop for shop, on the same days?</li>
<li><b>What sold, by type and by item</b> — What earned the money, and what hardly sold at all?</li>
<li><b>Profit on what we sold</b> — After the cost of the goods and the price cuts given, what did we keep?</li>
<li><b>Average bill</b> — How much does one customer spend in one visit, and how many things do they take?</li>
</ul>
<p>All of these use the same sales numbers as the till. If a report and the till disagree, the till and the bills are the truth.</p>
<p>See <a href="reports-list.html">all the reports in one list</a>.</p>""",
     "business/stock-reports.html", "See stock reports")

page("business/stock-reports.html", "Stock reports",
     "Home › How business is doing › Stock reports",
     """<p>What you have, what is running low, what is not moving, and what was lost.</p>
<ul>
<li><b>Stock getting old</b> — Which stock has sat longest, and what should we clear with a price cut?</li>
<li><b>What ran out</b> — What were we out of, how often, and what sales did we miss?</li>
<li><b>Counting check</b> — Did the count on the shelf match what we thought we had? Where did it differ?</li>
<li><b>Ordering and moving stock</b> — Did the shops get what they asked for, on time and in full?</li>
<li><b>Stock lost or damaged</b> — What did we lose to theft, breakage or mistakes, and where?</li>
<li><b>How long stock lasts</b> — At today's selling speed, how many days until each item runs out?</li>
</ul>
<p>Stock reports are the stock keeper's home page — see <a href="../entry/dashboard-stockkeeper.html">the stock keeper page</a>.</p>""",
     "business/money-reports.html", "See money reports")

page("business/money-reports.html", "Money reports",
     "Home › How business is doing › Money reports",
     """<p>Profit, cash, what customers owe you, and what you owe suppliers.</p>
<ul>
<li><b>Day close</b> — Did the cash counted match the day's bills? What was carried to tomorrow?</li>
<li><b>Money matched</b> — Did the card and UPI money reach the bank? Every difference is written down with a reason.</li>
<li><b>Shop profit</b> — After all costs, which shop earns most?</li>
<li><b>Cash and price checks</b> — Where did cash not match, and where was a price changed at the till?</li>
<li><b>Things to sort out</b> — Everything still open — stock, money or tax — oldest first, with who owns it.</li>
</ul>
<p>See the numbers themselves in <a href="../cycle/money-profit.html">money and profit</a>.</p>""",
     "business/tax-reports.html", "See tax reports")

page("business/tax-reports.html", "Tax reports",
     "Home › How business is doing › Tax reports",
     """<p>What tax you collected on sales, what tax you paid on purchases, and what you owe.</p>
<table class="kv">
<tr><th>Tax collected on sales</th><td>₹14,820</td></tr>
<tr><th>Tax paid on purchases</th><td>₹9,640</td></tr>
<tr><th>Tax to pay</th><td>₹5,180</td></tr>
</table>
<p>Your bills carry the tax break-up. At the end of the month, file what you owe and keep the filed papers — once filed, the month's numbers are frozen and can't be changed. See <a href="../cycle/tax-summary.html">your tax summary</a>.</p>""",
     "business/customers-loyalty.html", "See customers and loyalty")

page("business/customers-loyalty.html", "Customers and loyalty reports",
     "Home › How business is doing › Customers and loyalty",
     """<p>Who buys, who comes back, and what points you still owe them.</p>
<ul>
<li><b>Customers coming back</b> — Who buys again, who stopped coming, and how many sales we can link to a known customer?</li>
<li><b>Loyalty points</b> — How many points did customers earn and spend, how many ran out, and what do we still owe them?</li>
<li><b>Offers that worked</b> — Did an offer bring people back, and did it make money?</li>
</ul>
<p>Meera Joshi is a regular: she visits every week, has 1,240 points, and her usual bill is ₹330. See <a href="../cycle/customers.html">your customers</a>.</p>""",
     "business/supplier-reports.html", "See supplier reports")

page("business/supplier-reports.html", "Supplier reports",
     "Home › How business is doing › Supplier reports",
     """<p>Who delivers on time and in full, who doesn't, and which bills to hold back.</p>
<ul>
<li><b>Suppliers</b> — Who delivers on time and in full, how long each one takes, and did we pay the price we agreed?</li>
<li><b>Supplier bills to hold</b> — Which bills don't match what arrived, so we don't pay them yet? Like the 1 short Toor Dal.</li>
<li><b>What we owe suppliers</b> — Every bill, its due date, and what is already overdue.</li>
</ul>
<p>Pay only for what arrived — see <a href="../cycle/pay-suppliers.html">pay suppliers</a>.</p>""",
     "business/reports-list.html", "See all reports in one list")

page("business/reports-list.html", "All reports, in one list",
     "Home › How business is doing › All reports",
     """<p>Every report, in plain words. Each one answers one question.</p>
<ol>
<li><b>Daily sales</b> — How much did we sell today, and how does it compare with yesterday?</li>
<li><b>Shop comparison</b> — Which shop sold best, shop for shop, on the same days?</li>
<li><b>What sold, by type and by item</b> — What earned the money, and what hardly sold?</li>
<li><b>Profit on what we sold</b> — After the cost of the goods, what did we keep?</li>
<li><b>Day close</b> — Did the cash counted match the day's bills?</li>
<li><b>Money matched</b> — Did the card and UPI money reach the bank?</li>
<li><b>Stock getting old</b> — Which stock has sat longest, and what should we clear?</li>
<li><b>What ran out</b> — What were we out of, and how often?</li>
<li><b>Counting check</b> — Did the count on the shelf match what we thought we had?</li>
<li><b>Ordering and moving stock</b> — Did the shops get what they asked for, on time and in full?</li>
<li><b>Suppliers</b> — Who delivers on time and in full, and who doesn't?</li>
<li><b>Supplier bills to hold</b> — Which bills don't match what arrived, so we don't pay them yet?</li>
<li><b>Offers that worked</b> — Did the offer bring in extra sales, or just cut the price?</li>
<li><b>Returns</b> — What came back, why, and what money do we still owe?</li>
<li><b>Loyalty points</b> — How many points did customers earn and spend, and what do we still owe them?</li>
<li><b>Customers coming back</b> — Who buys again, and who stopped coming?</li>
<li><b>Shop profit</b> — After all costs, which shop earns most?</li>
<li><b>Tax summary</b> — What tax did we collect, what did we pay, what do we owe?</li>
<li><b>Cash and price checks</b> — Where did cash not match, and where was a price changed at the till?</li>
<li><b>Things to sort out</b> — Everything still open, oldest first, with who owns it.</li>
<li><b>Guessing vs what happened</b> — How close were our guesses about what would sell?</li>
<li><b>Online orders</b> — Did online orders arrive complete and on time?</li>
<li><b>Prices the same everywhere</b> — Is every shop selling at the price head office set?</li>
<li><b>Stock lost or damaged</b> — What did we lose, and where?</li>
</ol>
<p>The owner sees all of these. The store manager sees the shop's reports. The stock keeper sees the stock reports.</p>""",
     "business/what-needs-you.html", "See what needs you")

page("business/what-needs-you.html", "What needs you",
     "Home › How business is doing › What needs you",
     f"""<div class="statgrid">
<div class="stat"><div class="stat-label">Needs you</div><div class="stat-value">5</div><div class="stat-trend">oldest first</div>{SPARK_FLAT_AMBER}</div>
<div class="stat"><div class="stat-label">Returns to approve</div><div class="stat-value">1</div><div class="stat-trend">Meera Joshi's Toor Dal, ₹165</div>{SPARK_FLAT}</div>
<div class="stat"><div class="stat-label">Bills to pay</div><div class="stat-value">1</div><div class="stat-trend">₹18,900 due this week</div>{SPARK_FLAT}</div>
<div class="stat"><div class="stat-label">Low stock</div><div class="stat-value">1</div><div class="stat-trend">Toor Dal, 6 left</div>{SPARK_DOWN}</div>
</div>
<div class="dashgrid">
<div class="dashlet"><h2>What needs you</h2>
<div class="dashrow"><div><div><span class="modtag">Return</span><b>1 return to approve</b></div><div class="muted">Meera Joshi's Toor Dal, ₹165 — check the goods, then give the money back · Owner</div></div><span class="pill pill-red">needs you</span></div>
<div class="dashrow"><div><div><span class="modtag">Bill</span><b>1 supplier bill to pay</b></div><div class="muted">₹18,900 due this week — check what arrived first · Owner</div></div><span class="pill pill-red">needs you</span></div>
<div class="dashrow"><div><div><span class="modtag">Stock</span><b>Toor Dal is low</b></div><div class="muted">6 left at Main Road — order 20 from Anaya Wholesale · Store manager</div></div><span class="pill pill-red">needs you</span></div>
<div class="dashrow"><div><div><span class="modtag">Refund</span><b>1 refund still waiting</b></div><div class="muted">Money sent back but not yet confirmed by the bank — chase it · Owner</div></div><span class="pill pill-red">needs you</span></div>
<div class="dashrow"><div><div><span class="modtag">Till</span><b>1 price changed at a till</b></div><div class="muted">A cashier changed a price — the manager has checked it · Store manager</div></div><span class="pill pill-green">approved</span></div>
</div>
<div class="dashlet"><h2>Who owns what</h2>
<div class="dashrow"><div><b>Owner</b><div class="muted">Return, supplier bill, refund waiting</div></div><span class="muted">3 things</span></div>
<div class="dashrow"><div><b>Store manager</b><div class="muted">Toor Dal low, price changed at a till</div></div><span class="muted">2 things</span></div>
</div>
</div>
<p>When a job is done, it leaves this list. Nothing here is allowed to sit quietly — if it is old, it goes to the top.</p>""",
     "../cycle/plan-next-week.html", "Plan next week",
     sub="Five things need a person — oldest first.")

# ---------------- First week guide ----------------
page("guide/first-week.html", "Your first week",
     "Home › Your first week",
     """<p>One small job a day. By Sunday, the shop runs itself.</p>
<ol>
<li><b>Monday — Set up.</b> <a href="../entry/business-details.html">Business details</a>, <a href="../admin/company.html">setting up your business</a> — company, shops, tills, team, goods and prices — then <a href="../map/fits-together.html">see how head office, shops and tills fit together</a>.</li>
<li><b>Tuesday — Stock.</b> <a href="../cycle/order-stock.html">Order stock</a>, then <a href="../day/receive-stock.html">receive it</a> and <a href="../day/check-stock.html">check it</a>.</li>
<li><b>Wednesday — Sell.</b> <a href="../tills/index.html">Your tills</a> — <a href="../day/open-day.html">open the day</a>, <a href="../day/sell.html">sell</a>, <a href="../day/close-day.html">close the day</a>.</li>
<li><b>Thursday — Money.</b> <a href="../cycle/collect-payments.html">Collect payments</a>, <a href="../cycle/pay-suppliers.html">pay suppliers</a>, <a href="../cycle/money-profit.html">check the money</a>.</li>
<li><b>Friday — Reports.</b> <a href="../business/index.html">How your business is doing</a> — today's picture, sales, stock and money — then <a href="../business/reports-list.html">all the reports in one list</a>.</li>
<li><b>Saturday — Plan.</b> <a href="../cycle/plan-next-week.html">Plan next week</a> — what sold, what to order again.</li>
<li><b>Sunday — Look back.</b> <a href="../business/today.html">Today's picture</a> once more, and write down one thing to do better next week.</li>
</ol>
<p>If anything feels wrong, ask the manager. The shop is forgiving while you learn — nothing is final until the day is closed.</p>""",
     "../day/open-day.html", "Start your first day")

# ---------------- Build ----------------
ORDER = [p[0] for p in PAGES]

def relhref(from_path, to_path):
    return os.path.relpath(to_path, os.path.dirname(from_path) or ".").replace(os.sep, "/")

def resolve_nxt(path, nxt):
    # nxt may be root-relative ("entry/verify.html") — convert it to a
    # link relative to this page — or already a correct relative link
    # ("sell.html", "../cycle/reports.html"), which is used as-is.
    if "/" in nxt and not nxt.startswith("../"):
        return relhref(path, nxt)
    return nxt

def render(path, title, crumb, body, nxt, nxt_label, sub=None):
    idx = ORDER.index(path)
    prev = ORDER[idx - 1] if idx > 0 else None
    nxt_href = resolve_nxt(path, nxt)
    nav = nav_html(path)
    crumbs = crumb.split(" › ")
    crumb_html = " › ".join(
        '<a href="%s">%s</a>' % (relhref(path, "index.html"), c) if c == "Home" else c
        for c in crumbs)
    prev_html = ('<a href="%s">← Previous: %s</a>' % (relhref(path, prev), dict((p[0], p[1]) for p in PAGES)[prev])) if prev else ""
    next_html = '<a href="%s">Next: %s →</a>' % (nxt_href, nxt_label)
    role, initials, bell = role_for(path)
    dash = ROLE_DASH[role]
    bell_html = BELL_SVG + ('<span class="badge">%d</span>' % bell if bell else "")
    sub_html = '<p class="greetsub">%s</p>' % sub if sub else ""
    return ("<!DOCTYPE html>\n<html lang=\"en\">\n<head>\n<meta charset=\"utf-8\">\n"
            "<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">\n"
            "<title>%s — Anaya Living</title>\n<style>\n%s\n</style>\n</head>\n<body>\n"
            "<div class=\"topbar\">"
            "<a class=\"brand\" href=\"%s\"><span class=\"brandmark\">A</span>"
            "<span><span class=\"brandname\">Anaya Living</span>"
            "<span class=\"brandsub\">PRODUCTION</span></span></a>"
            "<div class=\"searchbox\"><span>Search shops, goods, bills, reports…</span>"
            "<span class=\"kbd\">Ctrl K</span></div>"
            "<div class=\"switchers\">"
            "<a class=\"switcher\" href=\"%s\"><span class=\"sw-label\">TENANT</span>"
            "<span class=\"sw-value\">Anaya Living</span></a>"
            "<a class=\"switcher\" href=\"%s\"><span class=\"sw-label\">COMPANY</span>"
            "<span class=\"sw-value\">Main Road · INR</span></a>"
            "<a class=\"switcher\" href=\"%s\"><span class=\"sw-label\">ROLE</span>"
            "<span class=\"sw-value\">%s</span></a>"
            "<span class=\"bell\">%s</span><span class=\"avatar\">%s</span></div></div>\n"
            "<div class=\"layout\"><nav class=\"sidenav\">%s"
            "<div class=\"navfoot\"><span class=\"dot\"></span>All systems normal</div></nav>\n"
            "<main>\n<p class=\"crumb\">%s</p>\n<p class=\"eyebrow\">Today · Main Road Store</p>\n"
            "<h1>%s</h1>\n%s\n%s\n"
            "<div class=\"nextbox\"><h2>What do I do next?</h2>"
            "<p><a class=\"btn\" href=\"%s\">%s</a></p></div>\n"
            "<p class=\"prevnext\">%s%s%s</p>\n"
            "<p class=\"foot\">Demo example — Anaya Living</p>\n"
            "</main></div>\n</body>\n</html>\n" % (
                title, CSS,
                relhref(path, "index.html"),
                relhref(path, "index.html"),
                relhref(path, "admin/shops.html"),
                relhref(path, dash), role,
                bell_html, initials,
                nav, crumb_html, title, sub_html, body,
                nxt_href, nxt_label,
                prev_html, (" &nbsp;·&nbsp; " if prev_html else ""), next_html))

def main():
    for path, title, crumb, body, nxt, nxt_label, sub in PAGES:
        full = os.path.join(ROOT, path)
        os.makedirs(os.path.dirname(full), exist_ok=True)
        with open(full, "w", encoding="utf-8") as f:
            f.write(render(path, title, crumb, body, nxt, nxt_label, sub))
    print("pages written: %d" % len(PAGES))

if __name__ == "__main__":
    main()

