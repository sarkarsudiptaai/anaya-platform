import { describe, expect, it } from 'vitest';
import {
  answerQuery, conciseSteps, contextForPath, KNOWLEDGE, SETUP_STEPS,
} from './assistant-knowledge';

describe('guided setup steps', () => {
  it('covers setup to first sale in order with examples and links', () => {
    expect(SETUP_STEPS.map((s) => s.id)).toEqual([
      'business', 'store', 'uom', 'category', 'product', 'supplier',
      'po', 'grn', 'price', 'openday', 'firstsale',
    ]);
    for (const s of SETUP_STEPS) {
      expect(s.example.length).toBeGreaterThan(3);
      expect(s.href.startsWith('/app/')).toBe(true);
      expect(s.fields.length).toBeGreaterThan(0);
    }
  });
});

describe('assistant answering', () => {
  it('answers receive, sell, return, close with steps', () => {
    expect(answerQuery('how do I receive stock and QC?').entry?.id).toBe('receive');
    expect(answerQuery('sell bill at till').entry?.id).toBe('sell');
    expect(answerQuery('customer return refund').entry?.id).toBe('return');
    expect(answerQuery('close day cash variance').entry?.id).toBe('close');
  });
  it('is permission-scoped', () => {
    const a = answerQuery('finance payable ageing', ['pos.sell'], true);
    expect(a.entry?.id).not.toBe('finance');
  });
  it('unknown query guides without inventing', () => {
    const a = answerQuery('quantum blockchain synergy');
    expect(a.entry).toBeNull();
    expect(a.text).toContain('never change');
  });
  it('context follows the screen', () => {
    expect(contextForPath('/app/stock/receive')?.id).toBe('receive');
    expect(contextForPath('/app/pos/sell')?.id).toBe('sell');
    expect(contextForPath('/app/catalog/prices')?.id).toBe('price');
  });
  it('every entry has steps and a real route', () => {
    for (const e of KNOWLEDGE) {
      expect(e.steps.length).toBeGreaterThan(1);
      expect(e.href.startsWith('/app/')).toBe(true);
    }
  });
});

describe('concise assistant display', () => {
  it('caps at 3 steps and removes repeats', () => {
    expect(conciseSteps(['a', 'b', 'a', 'c', 'd'])).toEqual(['a', 'b', 'c']);
    for (const e of KNOWLEDGE) expect(conciseSteps(e.steps).length).toBeLessThanOrEqual(3);
  });
});
