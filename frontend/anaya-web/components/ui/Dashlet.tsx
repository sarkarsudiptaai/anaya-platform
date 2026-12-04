import Link from "next/link";

import StatusPill, { type PillTone } from "./StatusPill";

export type DashletProps = {
  title: string;
  pill?: { label: string; tone: PillTone };
  children: React.ReactNode;
  action?: { label: string; href: string };
};

/**
 * Dashlet — a titled card on a dashboard, with an optional status pill
 * and an optional "see more" link at the bottom. Server Component.
 */
export default function Dashlet({ title, pill, children, action }: DashletProps) {
  return (
    <section className="rounded-[10px] border border-panel-border bg-panel px-4 py-3.5">
      <div className="mb-1.5 flex items-center justify-between gap-2">
        <h2 className="text-base font-semibold text-ink-strong">{title}</h2>
        {pill ? <StatusPill tone={pill.tone}>{pill.label}</StatusPill> : null}
      </div>
      <div>{children}</div>
      {action ? (
        <p className="mt-2">
          <Link href={action.href}>{action.label}</Link>
        </p>
      ) : null}
    </section>
  );
}
