// Getting started — your first hour. The checklist from the clean user
// journey; the first two jobs are done by the signup steps above. The
// rest are the shop's first day, done from the role dashboards.
import Link from 'next/link';

const JOBS: { text: string; done: boolean }[] = [
  { text: 'Business details — done.', done: true },
  { text: 'Shop and till — done.', done: true },
  {
    text: 'Add your goods — your price list is already in: Colgate ₹99, Toor Dal ₹165, Amul Milk ₹66.',
    done: false,
  },
  { text: 'Invite your team — or do it later.', done: false },
  { text: 'Open the day — count the ₹5,000 opening cash.', done: false },
  { text: 'Make your first sale — try a ₹330 bill for Meera Joshi.', done: false },
  { text: "Close the day — count the cash and see the day's sales.", done: false },
];

export default function GettingStartedPage() {
  return (
    <>
      <h1 className="text-2xl font-semibold text-white">Getting started — your first hour</h1>
      <p className="mt-2 text-slate-400">
        Seven small jobs. Tick them off and your shop is ready to trade.
      </p>

      <ul className="mt-6 space-y-3">
        {JOBS.map((job) => (
          <li
            key={job.text}
            className="flex items-start gap-3 rounded-lg border border-[#1e2a45] bg-[#0b1220] px-4 py-3"
          >
            <span
              aria-hidden="true"
              className={`mt-0.5 flex h-5 w-5 shrink-0 items-center justify-center rounded-full text-xs font-bold ${
                job.done ? 'bg-green-600 text-white' : 'border border-[#2a3a5c] text-slate-500'
              }`}
            >
              {job.done ? '✓' : ''}
            </span>
            <span className={job.done ? 'text-slate-400' : 'text-slate-200'}>{job.text}</span>
          </li>
        ))}
      </ul>

      <p className="mt-4 text-sm text-slate-400">
        Stuck? Start with the{' '}
        <Link href="/app/dashboard/cashier" className="font-medium text-blue-400 hover:text-blue-300">
          cashier page
        </Link>{' '}
        — it shows only today&apos;s work.
      </p>

      <Link
        href="/app/dashboard/owner"
        className="mt-8 block rounded-lg bg-blue-600 px-4 py-3 text-center font-medium text-white hover:bg-blue-500"
      >
        Go to your page
      </Link>
    </>
  );
}
