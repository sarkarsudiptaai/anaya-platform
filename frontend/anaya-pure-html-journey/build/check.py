#!/usr/bin/env python3
"""Verify the pure-HTML journey: links resolve, zero external references,
click path works, every page parses and carries its content.

Run:  python3 build/check.py
Exit 0 only if every check passes.
"""
import os
import re
import sys
from html.parser import HTMLParser

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
FORBIDDEN = [r"https?://", r"//cdn", r"fonts\.googleapis", r"fonts\.gstatic",
             r"<script", r"<link\b", r"url\(", r"src\s*=", r"@import"]
HREF = re.compile(r'href="([^"]+)"')
SRC = re.compile(r'src="([^"]+)"')

class ParseCheck(HTMLParser):
    def __init__(self):
        super().__init__(convert_charrefs=True)
        self.stack, self.errors = [], []
        self.void = {"meta", "link", "br", "hr", "img", "input", "col"}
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
    failures, warnings = [], []
    pages = []
    for dirpath, _, files in os.walk(ROOT):
        for f in files:
            if f.endswith(".html"):
                pages.append(os.path.join(dirpath, f))
    pages.sort()
    print("pages found: %d" % len(pages))
    if len(pages) != 207:
        failures.append("expected 207 HTML pages, found %d" % len(pages))

    total_links = 0
    for path in pages:
        text = open(path, encoding="utf-8").read()
        for pat in FORBIDDEN:
            hits = re.findall(pat, text, flags=re.I)
            if hits:
                failures.append("%s: forbidden pattern %r (%d hits)" % (
                    os.path.relpath(path, ROOT), pat, len(hits)))
        for m in SRC.finditer(text):
            failures.append("%s: src attribute present: %s" % (os.path.relpath(path, ROOT), m.group(1)))
        p = ParseCheck()
        try:
            p.feed(text)
        except Exception as e:
            failures.append("%s: parse error %s" % (os.path.relpath(path, ROOT), e))
        if p.errors:
            failures.append("%s: %s" % (os.path.relpath(path, ROOT), "; ".join(p.errors[:3])))
        if p.stack:
            failures.append("%s: unclosed tags at EOF: %s" % (os.path.relpath(path, ROOT), p.stack))
        for m in HREF.finditer(text):
            href = m.group(1)
            total_links += 1
            if href.startswith("#") or href == "":
                continue
            target = href.split("#")[0]
            full = os.path.normpath(os.path.join(os.path.dirname(path), target))
            if not os.path.isfile(full):
                failures.append("%s: broken link %s" % (os.path.relpath(path, ROOT), href))
    print("links checked: %d" % total_links)

    # click path: Landing -> Signup -> Login -> Cashier Dashboard -> SCR-082
    # (resolve each href relative to its own page, as a browser would)
    path = [("index.html", "entry/e02-signup.html"),
            ("entry/e02-signup.html", "entry/e07-login.html"),
            ("entry/e07-login.html", "entry/e09c-cashier-dashboard.html"),
            ("entry/e09c-cashier-dashboard.html", "screens/scr-082.html")]
    for src, dst in path:
        text = open(os.path.join(ROOT, src), encoding="utf-8").read()
        resolved = {os.path.normpath(os.path.join(os.path.dirname(src), h.split("#")[0]))
                    for h in HREF.findall(text) if not h.startswith("#")}
        if dst not in resolved:
            failures.append("click path: %s does not link to %s" % (src, dst))
        else:
            print("click path OK: %s -> %s" % (src, dst))
    scr082 = open(os.path.join(ROOT, "screens/scr-082.html"), encoding="utf-8").read()
    for marker in ("SCR-082", "POS Billing", "INV-1001", "₹330"):
        if marker not in scr082:
            failures.append("scr-082 missing marker %r" % marker)
    scr067 = open(os.path.join(ROOT, "screens/scr-067.html"), encoding="utf-8").read()
    for marker in ("Available 18", "28", "Quarantine"):
        if marker not in scr067:
            failures.append("scr-067 missing marker %r" % marker)

    # every screen page carries its SCR id and its spec text
    empty = 0
    for i in range(1, 183):
        p = os.path.join(ROOT, "screens", "scr-%03d.html" % i)
        t = open(p, encoding="utf-8").read()
        if ("SCR-%03d" % i) not in t or "Build spec" not in t:
            empty += 1
    if empty:
        failures.append("%d screen pages missing SCR id or spec block" % empty)
    print("screen pages with SCR id + spec block: %d/182" % (182 - empty))

    if failures:
        print("\nFAILURES (%d):" % len(failures))
        for f in failures[:40]:
            print(" - " + f)
        sys.exit(1)
    print("\nALL CHECKS PASSED")

if __name__ == "__main__":
    main()
