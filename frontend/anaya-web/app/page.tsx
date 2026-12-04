// Public landing — Anaya Living. Wording follows the clean user journey
// (anaya-user-journey-clean/index.html); every figure is established demo
// data, nothing invented.
import Link from 'next/link';

const DAY_STEPS = [
  { title: 'Open the day', text: 'Count the cash, open the till.' },
  { title: 'Sell', text: 'Serve customers at the till.' },
  { title: 'Handle a return', text: 'Take goods back, give money back or swap.' },
  { title: 'Receive stock', text: 'Check what the supplier brought.' },
  { title: 'Check stock', text: 'See what is low before you run out.' },
  { title: 'Close the day', text: "Count the cash, see the day's sales." },
];

export default function LandingPage() {
  return (
    <div className="min-h-screen bg-[#0b1220] text-slate-100">
      <header className="mx-auto flex max-w-5xl items-center justify-between px-6 py-5">
        <Link href="/" className="flex items-center gap-2 text-lg font-semibold text-white">
          <span className="flex h-8 w-8 items-center justify-center rounded-lg bg-blue-600 text-base font-bold">
            A
          </span>
          Anaya Living
        </Link>
        <nav className="flex items-center gap-3">
          <Link href="/login" className="rounded-lg px-3 py-2 text-sm text-slate-300 hover:text-white">
            Log in
          </Link>
          <Link
            href="/signup"
            className="rounded-lg bg-blue-600 px-4 py-2 text-sm font-medium text-white hover:bg-blue-500"
          >
            Start free trial
          </Link>
        </nav>
      </header>

      <main className="mx-auto max-w-5xl px-6 pb-16">
        <section className="py-10 sm:py-14">
          <h1 className="max-w-2xl text-4xl font-bold leading-tight text-white sm:text-5xl">
            Anaya Living — run your shop in one place
          </h1>
          <p className="mt-4 max-w-2xl text-lg text-slate-300">
            Sell, keep stock right, pay suppliers, and see how the shop is doing.
          </p>
          <p className="mt-4 max-w-2xl text-slate-400">
            Anaya Living is the shop system for a neighbourhood store. One place to sell,
            keep stock right, pay suppliers, and see how the shop is doing — from the till
            to the month-end money.
          </p>
          <div className="mt-8 flex flex-wrap gap-4">
            <Link
              href="/signup"
              className="rounded-lg bg-blue-600 px-5 py-3 font-medium text-white hover:bg-blue-500"
            >
              Start free trial
            </Link>
            <Link
              href="/login"
              className="rounded-lg border border-[#2a3a5c] px-5 py-3 font-medium text-slate-200 hover:border-blue-500"
            >
              Log in
            </Link>
          </div>
          <p className="mt-4 text-sm text-slate-400">
            New to Anaya? Start a free trial and set up your shop in about an hour. Already
            have an account? Log in and pick up where you left off.
          </p>
        </section>

        <section className="border-t border-[#1e2a45] py-10">
          <h2 className="text-2xl font-semibold text-white">Your day, in order</h2>
          <ol className="mt-6 grid gap-4 sm:grid-cols-2 lg:grid-cols-3">
            {DAY_STEPS.map((step, i) => (
              <li key={step.title} className="rounded-xl border border-[#1e2a45] bg-[#111a2e] p-4">
                <p className="text-sm font-medium text-blue-400">Step {i + 1}</p>
                <p className="mt-1 font-semibold text-white">{step.title}</p>
                <p className="mt-1 text-sm text-slate-400">{step.text}</p>
              </li>
            ))}
          </ol>
        </section>

        <section className="border-t border-[#1e2a45] py-10">
          <h2 className="text-2xl font-semibold text-white">Everything is linked</h2>
          <p className="mt-3 max-w-2xl text-slate-300">
            A sale takes stock down. A delivery brings it back up. Money in and money out
            are shown in the same place.
          </p>
          <p className="mt-3 max-w-2xl text-slate-400">
            Set up your business — your company, your shops, your tills, your team, your
            goods and prices, your tax details, your suppliers, and how you take payment.
            Head office sets things once, each shop gets what it needs, and sales come
            back up so you can see every shop in one place.
          </p>
        </section>

        <section className="border-t border-[#1e2a45] py-10">
          <h2 className="text-2xl font-semibold text-white">See it as a shop owner would</h2>
          <p className="mt-3 max-w-2xl text-slate-300">
            Meera Joshi is a regular customer at the Main Road store. Colgate is ₹99,
            Toor Dal is ₹165, Amul Milk is ₹66. A typical bill is ₹330. Stock is shown
            in plain numbers: 28 in stock, 18 available to sell.
          </p>
          <p className="mt-4 text-sm text-slate-500">
            Demo figures from the Main Road store.
          </p>
        </section>
      </main>

      <footer className="border-t border-[#1e2a45] py-6 text-center text-sm text-slate-500">
        Anaya Living — run your shop in one place.
      </footer>
    </div>
  );
}
