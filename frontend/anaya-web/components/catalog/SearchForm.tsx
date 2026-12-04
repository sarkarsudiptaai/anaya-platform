// Plain GET search form for the master lists — no JavaScript needed, the
// page re-renders with ?q=... Server Component.
import Link from 'next/link';

export default function SearchForm({
  q,
  placeholder,
  clearHref,
}: {
  q: string;
  placeholder: string;
  clearHref: string;
}) {
  return (
    <form method="get" className="mb-3 flex flex-wrap items-center gap-2">
      <input
        type="search"
        name="q"
        defaultValue={q}
        placeholder={placeholder}
        aria-label="Search"
        className="w-full max-w-sm rounded-md border border-panel-border bg-panel px-3 py-2 text-sm text-ink-strong sm:w-80"
      />
      <button
        type="submit"
        className="rounded-md border border-panel-border px-4 py-2 text-sm font-semibold text-ink-strong"
      >
        Search
      </button>
      {q !== '' ? (
        <Link href={clearHref} className="text-sm font-semibold text-accent-soft">
          Clear
        </Link>
      ) : null}
    </form>
  );
}
