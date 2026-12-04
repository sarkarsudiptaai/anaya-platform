// Your business details — setup walkthrough step. Your legal name, GSTIN
// and PAN from signup are already with your shop; the address fields here
// are not saved anywhere yet — there is no business-details endpoint in
// the backend yet, so this step records nothing. The button simply
// continues to set-up-shop.
import Link from 'next/link';

const inputClass =
  'w-full rounded-lg border border-[#2a3a5c] bg-[#0b1220] px-3 py-2 text-white placeholder:text-slate-500 focus:border-blue-500 focus:outline-none';
const labelClass = 'mb-1 block text-sm font-medium text-slate-300';

export default function BusinessDetailsPage() {
  return (
    <>
      <h1 className="text-2xl font-semibold text-white">Your business details</h1>
      <p className="mt-2 text-slate-400">
        These details appear on your bills and tax papers. Get them right once, and
        you won&apos;t have to type them again.
      </p>

      <p className="mt-6 rounded-lg border border-amber-900 bg-amber-950/60 px-4 py-3 text-sm text-amber-200">
        Setup walkthrough — nothing on this step is saved yet. Your legal name,
        GSTIN and PAN from signup are already with your shop; the address fields
        land with the business-details screen.
      </p>

      <div className="mt-6 space-y-4">
        <div>
          <label htmlFor="legalName" className={labelClass}>
            Legal business name
          </label>
          <input
            id="legalName"
            name="legalName"
            defaultValue="Anaya Living Pvt Ltd"
            className={inputClass}
          />
        </div>
        <div>
          <label htmlFor="gstin" className={labelClass}>
            GSTIN
          </label>
          <input id="gstin" name="gstin" placeholder="GSTIN" className={inputClass} />
        </div>
        <div>
          <label htmlFor="address" className={labelClass}>
            Shop address
          </label>
          <input
            id="address"
            name="address"
            placeholder="Street address"
            className={inputClass}
          />
        </div>
        <div className="grid grid-cols-2 gap-4">
          <div>
            <label htmlFor="city" className={labelClass}>
              City
            </label>
            <input id="city" name="city" placeholder="City" className={inputClass} />
          </div>
          <div>
            <label htmlFor="state" className={labelClass}>
              State
            </label>
            <input id="state" name="state" placeholder="State" className={inputClass} />
          </div>
        </div>
        <div>
          <label htmlFor="pan" className={labelClass}>
            PAN
          </label>
          <input id="pan" name="pan" placeholder="PAN" className={inputClass} />
        </div>
      </div>

      <Link
        href="/set-up-shop"
        className="mt-8 block rounded-lg bg-blue-600 px-4 py-3 text-center font-medium text-white hover:bg-blue-500"
      >
        Continue
      </Link>
    </>
  );
}
