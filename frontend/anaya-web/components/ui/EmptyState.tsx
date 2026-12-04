import Link from "next/link";

export type EmptyStateProps = {
  title: string;
  description?: string;
  action?: { label: string; href: string };
};

/**
 * Empty state — a centred dashed card for "nothing here yet".
 * Server Component.
 */
export default function EmptyState({ title, description, action }: EmptyStateProps) {
  return (
    <div className="rounded-[10px] border border-dashed border-panel-border bg-panel px-4 py-10 text-center">
      <p className="m-0 text-base font-semibold text-ink-strong">{title}</p>
      {description ? (
        <p className="mx-auto mt-1 max-w-md text-sm text-muted">{description}</p>
      ) : null}
      {action ? (
        <p className="mt-4">
          <Link
            href={action.href}
            className="inline-block rounded-md border border-accent px-4 py-2 font-bold text-accent-soft no-underline"
          >
            {action.label}
          </Link>
        </p>
      ) : null}
    </div>
  );
}
