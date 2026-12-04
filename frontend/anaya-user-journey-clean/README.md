# Anaya Living — Your Journey (clean version)

One version for the shop owner. No developer words, no how-it-was-built notes.
Just the journey: sign up, set up your shop, sell, keep stock right, handle
money, and plan next week.

## How to open it

1. Unzip `anaya-user-journey-clean.zip`.
2. Double-click `index.html` inside the folder.
3. Click through: Landing → Sign up → Log in → your page → your day.

No server is needed and no internet is needed. Every page is plain HTML
with its own built-in look, so any page works even on its own.

## What is inside

- `index.html` — the start: what Anaya Living is, and two ways in.
- `entry/` — sign up, check your email, business details, set up your shop,
  invite your team, log in, getting started, and the four pages for
  Owner, Store manager, Cashier, and Stock keeper.
- `day/` — open the day, sell, handle a return, receive stock, check stock,
  close the day.
- `cycle/` — order stock, goods received, make goods, move stock, sell
  online, sell to wholesale buyers, collect payments, pay suppliers,
  money and profit, tax summary, reports, plan next week, customers.
- `admin/` — setting up your business, in order: your company, your
  shops, your tills, your team and what each person can do, your goods
  and prices, your tax details, your suppliers, your payment ways.
- `tills/` — your tills: set one up, open it in the morning, sell,
  take payments, handle a return, close it at night, and what happens
  when the internet goes down.
- `map/` — how head office, shops and tills fit together, a day in the
  life of one shop and one till, how sales and stock go up to head
  office, and two shops seen side by side.
- `business/` — how your business is doing: today's picture, sales,
  stock, money, tax, customers and loyalty, suppliers, all reports in
  one list (every report answering a plain question), and what needs you.
- `guide/` — your first week, one small job a day.

62 pages in all. Every page has a plain "you are here" line at the top,
a "What do I do next?" box, and Previous / Next links at the bottom —
no page is a dead end.

## How it was made

The pages are made by `build/generate.py` and checked by
`build/check.py`. The check makes sure every link works, every page
has its next step, and no developer words slipped in. Run it with:

    python3 build/check.py

All checks must pass before the folder is zipped.
