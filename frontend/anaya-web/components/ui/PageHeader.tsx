export type PageHeaderProps = {
  /** Small-caps line above the title, e.g. "Today · Main Road Store". */
  eyebrow?: string;
  /** Greeting / page title, e.g. "Good evening, Anaya Admin". */
  title: string;
  /** One plain sentence saying what needs attention and the next job. */
  subtitle?: string;
};

/**
 * Greeting header for a page: eyebrow, large title, plain subtitle.
 * Server Component.
 */
export default function PageHeader({ eyebrow, title, subtitle }: PageHeaderProps) {
  return (
    <header className="mb-2">
      {eyebrow ? (
        <p className="m-0 text-xs uppercase tracking-[2px] text-muted">
          {eyebrow}
        </p>
      ) : null}
      <h1 className="my-1 text-[28px] font-bold leading-tight text-ink-strong">
        {title}
      </h1>
      {subtitle ? (
        <p className="m-0 mb-2 text-[15px] text-muted">{subtitle}</p>
      ) : null}
    </header>
  );
}
