#!/usr/bin/env python3
"""Verify the CLEAN user journey: links resolve, zero banned terms,
zero external references, click path works, every page parses.

Run: python3 build/check.py   (from the anaya-user-journey-clean folder)
Exit 0 only if every check passes.
"""
import os
import re
import sys
from html.parser import HTMLParser

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))

# Substring, case-insensitive. Content was written to avoid these entirely,
# including inside other words (e.g. "screen", "description", "capital").
BANNED = ["scr", "gate g1", "ginesys", "atp", "idempotency", "outbox", "inbox",
          "ledger", "spec", "breakpoint", "responsive", "figma", "mcp", "api",
          "postgresql", "rabbitmq", "redis", "modular monolith", "microservice",
          "sync", "reconciliation", "wape", "bias", "kpi", "hsn",
          "transaction", "posting", "state machine", "system of record",
          "validation", "integration"]
# "BI" as a standalone word only — a substring check would hit "bill".
BI_WORD = re.compile(r"\bbi\b", re.I)
FORBIDDEN = [r"https?://", r"//cdn", r"fonts\.googleapis", r"fonts\.gstatic",
             r"<script", r"<link\b", r"url\(", r"src\s*=", r"@import"]
HREF = re.compile(r'href="([^"]+)"')
# GSTIN allowed ONLY as a form field label on these two pages.
GSTIN_OK = {"entry/signup.html", "entry/business-details.html"}

class ParseCheck(HTMLParser):
    def __init__(self):
        super().__init__(convert_charrefs=True)
        self.stack, self.errors = [], []
        self.void = {"meta", "br", "hr", "input", "col"}
    def handle_starttag(self, tag, attrs):
        if tag not in self.void:
            self.stack.append(tag)
    def handle_endtag(self, tag):
        if tag in self.void:
            return
        if self.stack and self.stack[-1] == tag:
            self.stack.pop()
        elif tag in self.stack:
            while self.stack and self.stack[-1] != tag:
                self.errors.append("unclosed <%s> before </%s>" % (self.stack[-1], tag))
                self.stack.pop()
            self.stack.pop()
        else:
            self.errors.append("stray </%s>" % tag)

def main():
    failures = []
    pages = []
    for dirpath, _, files in os.walk(ROOT):
        if "build" in dirpath:
            continue
        for f in files:
            if f.endswith(".html"):
                pages.append(os.path.join(dirpath, f))
    pages.sort()
    print("pages found: %d" % len(pages))
    if len(pages) != 62:
        failures.append("expected 62 HTML pages, found %d" % len(pages))

    total_links = 0
    for path in pages:
        rel = os.path.relpath(path, ROOT)
        text = open(path, encoding="utf-8").read()
        low = text.lower()
        for term in BANNED:
            if term in low:
                failures.append("%s: banned term %r" % (rel, term))
        if BI_WORD.search(text):
            failures.append("%s: banned term 'BI' as a standalone word" % rel)
        if "gstin" in low and rel not in GSTIN_OK:
            failures.append("%s: GSTIN outside the two allowed form pages" % rel)
        for pat in FORBIDDEN:
            if re.findall(pat, text, flags=re.I):
                failures.append("%s: forbidden pattern %r" % (rel, pat))
        p = ParseCheck()
        try:
            p.feed(text)
        except Exception as e:
            failures.append("%s: parse error %s" % (rel, e))
        if p.errors:
            failures.append("%s: %s" % (rel, "; ".join(p.errors[:3])))
        if p.stack:
            failures.append("%s: unclosed tags at EOF: %s" % (rel, p.stack))
        for m in HREF.finditer(text):
            href = m.group(1)
            total_links += 1
            if href.startswith("#") or href == "":
                continue
            target = href.split("#")[0]
            full = os.path.normpath(os.path.join(os.path.dirname(path), target))
            if not os.path.isfile(full):
                failures.append("%s: broken link %s" % (rel, href))
    print("links checked: %d" % total_links)

    # Click path: Landing -> Signup -> Login -> Cashier dashboard -> Sell -> Close the day
    def follow(start, chain):
        cur = os.path.join(ROOT, start)
        for step in chain:
            text = open(cur, encoding="utf-8").read()
            hrefs = [h for h in HREF.findall(text)]
            nxt = None
            for h in hrefs:
                tgt = os.path.normpath(os.path.join(os.path.dirname(cur), h.split("#")[0]))
                if tgt.endswith(step):
                    nxt = tgt
                    break
            if not nxt:
                failures.append("click path broken: %s has no link to %s" % (os.path.relpath(cur, ROOT), step))
                return
            cur = nxt
        print("click path OK: index -> signup -> verify -> business details -> shop -> invite -> login -> cashier dashboard -> sell -> close the day")

    follow("index.html", ["entry/signup.html", "entry/verify.html",
                          "entry/business-details.html", "entry/set-up-shop.html",
                          "entry/invite-team.html", "entry/login.html",
                          "entry/dashboard-cashier.html", "day/sell.html",
                          "day/close-day.html"])

    # (a) Landing -> Signup -> Login -> Owner dashboard -> Setting up your
    # business -> Your shops -> How your business fits together -> Till 1
    def follow_named(start, chain, label):
        cur = os.path.join(ROOT, start)
        for step in chain:
            text = open(cur, encoding="utf-8").read()
            hrefs = [h for h in HREF.findall(text)]
            nxt = None
            for h in hrefs:
                tgt = os.path.normpath(os.path.join(os.path.dirname(cur), h.split("#")[0]))
                if tgt.endswith(step):
                    nxt = tgt
                    break
            if not nxt:
                failures.append("click path %s broken: %s has no link to %s" % (label, os.path.relpath(cur, ROOT), step))
                return
            cur = nxt
        print("click path %s OK" % label)

    follow_named("index.html", ["entry/signup.html", "entry/login.html",
                                "entry/dashboard-owner.html", "admin/company.html",
                                "admin/shops.html", "map/fits-together.html",
                                "tills/index.html"], "(a) owner -> admin -> shops -> map -> tills")
    # (b) Cashier dashboard -> Selling at the till -> Closing a till at night
    follow_named("entry/dashboard-cashier.html", ["tills/sell-at-till.html",
                                                  "tills/close-till.html"],
                 "(b) cashier -> sell at till -> close till")
    # (c) Owner dashboard -> How your business is doing -> Sales reports -> Plan next week
    follow_named("entry/dashboard-owner.html", ["business/index.html",
                                                "business/sales-reports.html",
                                                "business/reports-list.html",
                                                "business/what-needs-you.html",
                                                "cycle/plan-next-week.html"],
                 "(c) owner -> business is doing -> sales reports -> plan next week")

    # Every page must carry the next-step box and a breadcrumb.
    for path in pages:
        text = open(path, encoding="utf-8").read()
        if "What do I do next?" not in text:
            failures.append("%s: missing next-step box" % os.path.relpath(path, ROOT))
        if 'class="crumb"' not in text:
            failures.append("%s: missing breadcrumb" % os.path.relpath(path, ROOT))

    if failures:
        print("FAILURES (%d):" % len(failures))
        for f in failures:
            print(" - " + f)
        sys.exit(1)
    print("ALL CHECKS PASSED")

if __name__ == "__main__":
    main()
