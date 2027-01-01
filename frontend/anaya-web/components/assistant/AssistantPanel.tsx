// In-module assistant (deterministic v1, C#-agent-ready): contextual
// step guidelines for the current screen + query answering over the
// curated knowledge pack + permission-scoped live summary. Guides only —
// never writes stock/price/payment/finance; the user acts on the owning
// screen, with human approval where the module requires it.
'use client';
import Link from 'next/link';
import { usePathname } from 'next/navigation';
import { useState } from 'react';
import {
  answerQuery, conciseSteps, contextForPath, type KnowledgeEntry,
} from '@/lib/assistant-knowledge';
import { getAssistantSummaryAction } from './actions';

type Turn = { q: string; entry: KnowledgeEntry | null; text: string };

const SUGGESTIONS = [
  'How do I receive stock?', 'How do I sell at POS?', 'Initial setup steps',
];

export default function AssistantPanel({
  permissions = [], signedIn = false,
}: {
  permissions?: string[]; signedIn?: boolean;
}) {
  const pathname = usePathname();
  const context = contextForPath(pathname);
  const [open, setOpen] = useState(false);
  const [query, setQuery] = useState('');
  const [turns, setTurns] = useState<Turn[]>([]);
  const [summary, setSummary] = useState<string[] | null>(null);

  async function openPanel() {
    setOpen(true);
    if (summary === null && signedIn) {
      try {
        const r = await getAssistantSummaryAction();
        setSummary(r.lines);
      } catch { setSummary([]); }
    }
  }

  function ask(q: string) {
    const text = q.trim();
    if (!text) return;
    const a = answerQuery(text, permissions, signedIn);
    setTurns([{ q: text, entry: a.entry, text: a.text }]);
    setQuery('');
  }

  if (!open) {
    return (
      <button type="button" onClick={() => void openPanel()}
        className="fixed bottom-4 right-4 z-40 rounded-full bg-blue-600 px-3 py-2 text-xs font-semibold text-white shadow-lg hover:bg-blue-500">
        {pathname.startsWith('/app/onboarding') ? 'Help' : 'Ask Anaya'}
      </button>
    );
  }

  return (
    <section aria-label="Anaya assistant"
      className="fixed bottom-4 right-4 z-40 flex max-h-[85vh] w-[min(24rem,calc(100vw-2rem))] flex-col rounded-2xl border border-panel-border bg-panel shadow-2xl">
      <header className="flex items-center justify-between border-b border-panel-border px-4 py-3">
        <div>
          <h2 className="text-sm font-semibold text-ink-strong">Anaya assistant</h2>
          <p className="text-xs text-muted">Short steps only. I never change your data.</p>
        </div>
        <button type="button" onClick={() => setOpen(false)} aria-label="Close assistant"
          className="rounded-lg border border-panel-border px-2 py-1 text-sm text-ink">✕</button>
      </header>
      <div className="min-h-0 flex-1 overflow-y-auto px-4 py-3 text-sm">
        {summary && summary.length > 0 ? (
          <div className="mb-3 rounded-lg border border-panel-border bg-shell p-3">
            <p className="mb-1 text-xs font-semibold uppercase tracking-wide text-muted">Your shop now (live)</p>
            <ul className="space-y-1 text-ink">
              {summary.slice(0, 3).map((l) => <li key={l}>{l}</li>)}
            </ul>
          </div>
        ) : null}
        {context && turns.length === 0 ? (
          <div className="mb-3">
            <p className="font-medium text-ink-strong">On this screen: {context.question}</p>
            <ol className="mt-2 list-decimal space-y-1 pl-5 text-ink">
              {conciseSteps(context.steps).map((s) => <li key={s}>{s}</li>)}
            </ol>
            {context.caution ? <p className="mt-2 text-amber-300">{context.caution}</p> : null}
          </div>
        ) : null}
        {turns.map((turn, i) => (
          <div key={i} className="mb-3 border-t border-panel-border pt-3">
            <p className="font-medium text-ink-strong">You: {turn.q}</p>
            {turn.entry ? (
              <>
                <ol className="mt-2 list-decimal space-y-1 pl-5 text-ink">
                  {conciseSteps(turn.entry.steps).map((s) => <li key={s}>{s}</li>)}
                </ol>
                {turn.entry.caution ? <p className="mt-2 text-amber-300">{turn.entry.caution}</p> : null}
                <Link href={turn.entry.href}
                  className="mt-2 inline-block rounded-lg border border-teal-500/60 px-3 py-1.5 text-teal-300 no-underline">
                  Open {turn.entry.module}
                </Link>
              </>
            ) : <p className="mt-2 text-ink">{turn.text}</p>}
          </div>
        ))}
        <div className="flex flex-wrap gap-2">
          {SUGGESTIONS.map((s) => (
            <button key={s} type="button" onClick={() => ask(s)}
              className="rounded-full border border-panel-border px-3 py-1 text-xs text-ink hover:bg-shell">
              {s}
            </button>
          ))}
        </div>
      </div>
      <form className="flex gap-2 border-t border-panel-border p-3"
        onSubmit={(e) => { e.preventDefault(); ask(query); }}>
        <label htmlFor="assistant-query" className="sr-only">Ask the assistant</label>
        <input id="assistant-query" value={query} onChange={(e) => setQuery(e.target.value)}
          placeholder="Ask: how do I receive stock?"
          className="min-w-0 flex-1 rounded-lg border border-panel-border bg-shell px-3 py-2 text-ink placeholder:text-muted focus:outline-none" />
        <button type="submit"
          className="rounded-lg bg-blue-600 px-4 py-2 font-medium text-white hover:bg-blue-500">
          Ask
        </button>
      </form>
    </section>
  );
}
