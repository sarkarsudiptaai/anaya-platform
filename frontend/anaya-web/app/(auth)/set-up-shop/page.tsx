// Set up your shop — setup walkthrough step. Your shop starts with the
// defaults below (from the clean user journey); nothing here is saved
// anywhere yet — there is no shop-setup endpoint in the backend yet.
// The button simply continues to invite-team.
import Link from 'next/link';

const SETUP = [
  { label: 'Shop', value: 'Anaya Living — Main Road store' },
  { label: 'Till', value: 'Till 1 — Cash, Card and UPI accepted' },
  { label: 'Opening cash', value: '₹5,000 in the till at the start of the day' },
  { label: 'Prices', value: 'Set at head office, same in every shop' },
  { label: 'Buying', value: 'Ordered from head office, same for every shop' },
];

export default function SetUpShopPage() {
  return (
    <>
      <h1 className="text-2xl font-semibold text-white">Set up your shop</h1>
      <p className="mt-2 text-slate-400">
        Your shop has one place and one till to start with. You can add more later.
      </p>

      <dl className="mt-6 space-y-3">
        {SETUP.map((row) => (
          <div
            key={row.label}
            className="rounded-lg border border-[#1e2a45] bg-[#0b1220] px-4 py-3"
          >
            <dt className="text-xs font-medium uppercase tracking-wide text-slate-500">
              {row.label}
            </dt>
            <dd className="mt-1 text-white">{row.value}</dd>
          </div>
        ))}
      </dl>

      <p className="mt-4 text-sm text-slate-400">
        Want each shop to set its own prices or buy on its own? You can change that
        later, in Settings.
      </p>
      <p className="mt-2 text-sm text-slate-400">
        Setting up your business walks through it in order: your company, your shops,
        your tills, your team, your goods and prices, your tax details, your
        suppliers, and how you take payment.
      </p>
      <p className="mt-4 rounded-lg border border-amber-900 bg-amber-950/60 px-4 py-3 text-sm text-amber-200">
        Setup walkthrough — your shop starts with these defaults. Changing them
        comes with the admin screens.
      </p>

      <Link
        href="/invite-team"
        className="mt-8 block rounded-lg bg-blue-600 px-4 py-3 text-center font-medium text-white hover:bg-blue-500"
      >
        Continue
      </Link>
    </>
  );
}
