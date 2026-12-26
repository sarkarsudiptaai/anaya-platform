// Invite your team — setup walkthrough step. There is no invite-email
// endpoint in the backend: a signed-in admin adds each person in
// Team & roles (/app/admin/team, identity.users.manage) with the email
// they sign in with at Keycloak. This step explains the roles and
// links there; if you are not signed in yet, log in first.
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

      <p className="mt-6 rounded-lg border border-[#1e2a45] bg-[#0f1a30] px-4 py-3 text-sm text-slate-300">
        No invite email is sent. Add each person in Team &amp; roles with
        the email they will sign in with at Keycloak — Anaya stores no
        passwords, and their account links on first sign-in.
      </p>
      <p className="mt-2 text-sm text-slate-400">
        You can skip this and add people later.
      </p>

      <Link
        href="/app/admin/team"
        className="mt-8 block rounded-lg bg-blue-600 px-4 py-3 text-center font-medium text-white hover:bg-blue-500"
      >
        Open Team &amp; roles
      </Link>
      <Link
        href="/login"
        className="mt-3 block rounded-lg border border-[#1e2a45] px-4 py-3 text-center font-medium text-slate-200 hover:bg-[#0f1a30]"
      >
        Log in first
      </Link>
    </>
  );
}
