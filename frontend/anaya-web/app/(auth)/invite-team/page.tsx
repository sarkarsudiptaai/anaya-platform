// Invite your team — setup walkthrough step. There is no invite endpoint
// in the backend yet (creating users needs a signed-in admin with the
// identity.users.manage permission), so no invite is sent from this step.
// Invite people later from Team & roles, or skip this and go to log in.
import Link from 'next/link';

const ROLES = [
  { role: 'Owner', work: 'Whole shop: sales, money, staff', landsOn: 'Owner page' },
  { role: 'Store manager', work: "Today's shop: sales, stock, staff", landsOn: 'Manager page' },
  { role: 'Cashier', work: 'The till: sell, returns, close the day', landsOn: 'Cashier page' },
  { role: 'Stock keeper', work: 'Stock: receive, check, move', landsOn: 'Stock keeper page' },
];

export default function InviteTeamPage() {
  return (
    <>
      <h1 className="text-2xl font-semibold text-white">Invite your team</h1>
      <p className="mt-2 text-slate-400">
        Give each person the work they should see — nothing more. Each person logs
        in and lands on their own work.
      </p>

      <table className="mt-6 w-full text-left text-sm">
        <thead>
          <tr className="border-b border-[#1e2a45] text-slate-400">
            <th className="py-2 pr-2 font-medium">Person</th>
            <th className="py-2 pr-2 font-medium">Their work</th>
            <th className="py-2 font-medium">Lands on</th>
          </tr>
        </thead>
        <tbody>
          {ROLES.map((row) => (
            <tr key={row.role} className="border-b border-[#1e2a45]">
              <td className="py-2 pr-2 font-medium text-white">{row.role}</td>
              <td className="py-2 pr-2 text-slate-300">{row.work}</td>
              <td className="py-2 text-slate-300">{row.landsOn}</td>
            </tr>
          ))}
        </tbody>
      </table>

      <p className="mt-6 rounded-lg border border-amber-900 bg-amber-950/60 px-4 py-3 text-sm text-amber-200">
        Invites are not sent from this step yet — there is no invite endpoint in
        the backend. Invite people from Team &amp; roles once that screen lands.
      </p>
      <p className="mt-2 text-sm text-slate-400">
        You can skip this and invite people later.
      </p>

      <Link
        href="/login"
        className="mt-8 block rounded-lg bg-blue-600 px-4 py-3 text-center font-medium text-white hover:bg-blue-500"
      >
        Continue to log in
      </Link>
    </>
  );
}
