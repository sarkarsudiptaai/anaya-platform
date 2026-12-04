import { redirect } from 'next/navigation';

// The literal `app` segment carries the shell; the app home redirects to
// the Owner dashboard at /app/dashboard/owner.
export default function AppHomePage() {
  redirect('/app/dashboard/owner');
}
