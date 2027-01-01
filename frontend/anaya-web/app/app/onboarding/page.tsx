// Guided setup wizard + checklist + business details. Wizard done-checks
// read live tenant data (units, categories, products, suppliers, POs,
// stock, prices, day session, sales); a failed check is shown as
// unavailable, never as done. Progress persists in the server checklist.
import { Suspense } from 'react';
import { io } from 'next/cache';
import GuidedSetup, { type StepCheck } from '@/components/onboarding/GuidedSetup';
import OnboardingClient, { BusinessDetailsForm } from '@/components/onboarding/OnboardingClient';
import { getSessionUser } from '@/lib/auth';
import { getOnboardingState } from '@/lib/platform-api';
import { listCategories, listUoms } from '@/lib/catalog-api';
import { getAllTodaySales, getSkus, getStockBalances } from '@/lib/api';
import {
  getDraftPurchaseOrders, getOpenPurchaseOrders, getSuppliers,
} from '@/lib/procurement-api';
import { listPriceLists } from '@/lib/pricing-api';
import { getOpenSession } from '@/lib/pos-api';

export default function Page() {
  return (
    <Suspense fallback={<p className="text-sm text-slate-400">Loading setup…</p>}>
      <Content />
    </Suspense>
  );
}

function check(live: boolean, done: boolean, yes: string, no: string): StepCheck {
  return { live, done, detail: done ? `✓ ${yes}` : no };
}

async function liveChecks(businessSaved: boolean): Promise<Record<string, StepCheck>> {
  const [uoms, cats, skus, suppliers, openPos, draftPos, stock, prices, session, sales] =
    await Promise.all([
      listUoms(1, 5), listCategories(1, 5), getSkus('', 1, 5), getSuppliers(),
      getOpenPurchaseOrders(), getDraftPurchaseOrders(),
      getStockBalances(undefined, undefined, 1, 100), listPriceLists(),
      getOpenSession(), getAllTodaySales(),
    ]);
  const units = stock.live && stock.data
    ? stock.data.items.reduce((s, b) => s + b.physicalQty, 0) : 0;
  const sold = sales.live && sales.data
    ? sales.data.filter((s) => s.status === 'COMPLETED').length : 0;
  return {
    business: check(true, businessSaved, 'Business details saved.', 'Not saved yet — fill the form here.'),
    uom: check(uoms.live, Boolean(uoms.data?.items.length), 'Unit exists.', 'No unit yet.'),
    category: check(cats.live, Boolean(cats.data?.items.length), 'Category exists.', 'No category yet.'),
    product: check(skus.live, Boolean(skus.data?.items.length), 'Product exists.', 'No product yet.'),
    supplier: check(suppliers.live, Boolean(suppliers.data?.length), 'Supplier exists.', 'No supplier yet.'),
    po: check(openPos.live || draftPos.live,
      Boolean((openPos.data?.length ?? 0) + (draftPos.data?.length ?? 0)),
      'Purchase order exists.', 'No purchase order yet.'),
    grn: check(stock.live, units > 0, `Stock on hand: ${units} units.`, 'No stock posted yet.'),
    price: check(prices.live,
      Boolean(prices.data?.some((p) => p.status === 'ACTIVE')),
      'Active price list exists.', 'No active price list yet.'),
    openday: check(session.live, Boolean(session.session), 'Day is OPEN.', 'Day not open.'),
    firstsale: check(sales.live, sold > 0, `${sold} completed bill(s).`, 'No completed sale yet.'),
  };
}

async function Content() {
  await io();
  const [session, state] = await Promise.all([getSessionUser(), getOnboardingState()]);
  const checks = session ? await liveChecks(Boolean(state.business?.legalName)) : {};
  return (
    <div>
      <h1 className="text-2xl font-semibold text-ink-strong">Set up your shop</h1>
      <p className="mt-1 text-sm text-muted">One step at a time. Fill, save, next.</p>
      <div className="mt-4">
        <GuidedSetup
          initialChecklist={state.checklist}
          checks={checks}
          signedIn={Boolean(session)}
          businessForm={(
            <BusinessDetailsForm
              initial={state.business}
              serverLive={state.live}
              signedIn={Boolean(session)}
            />
          )}
        />
      </div>
      <div className="mt-4">
        <OnboardingClient
          initialBusiness={state.business}
          initialChecklist={state.checklist}
          serverLive={state.live}
          signedIn={Boolean(session)}
        />
      </div>
    </div>
  );
}
