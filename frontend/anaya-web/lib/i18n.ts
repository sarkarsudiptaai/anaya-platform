// Slice 14 (S-E11.32): i18n/locale framework — English + Hindi first
// (shop-floor screens), one Indian number/date formatter for the app.
// Locale persists per user in localStorage (UI preference only, never
// business data); tenant label overrides come from platform config
// (S-E9.13) and layer over these defaults where wired.
export type Locale = 'en' | 'hi';
export const LOCALES: Locale[] = ['en', 'hi'];

const STRINGS = {
  en: {
    search: 'Search shops, goods, bills, reports…',
    menu: 'Menu',
    sell: 'Sell at POS',
    return: 'Handle a return',
    receive: 'Receive stock',
    count: 'Count stock',
    pick: 'Pick & dispatch',
    integration: 'Integration & webhooks',
    onboarding: 'Set up your shop',
    theme: 'Theme',
    language: 'Language',
    skipToContent: 'Skip to main content',
    allSystemsNormal: 'Shell ready — service health on each screen',
  },
  hi: {
    search: 'दुकान, सामान, बिल, रिपोर्ट खोजें…',
    menu: 'मेनू',
    sell: 'POS पर बेचें',
    return: 'रिटर्न संभालें',
    receive: 'स्टॉक प्राप्त करें',
    count: 'स्टॉक गिनें',
    pick: 'चुनें और भेजें',
    integration: 'इंटीग्रेशन और वेबहुक',
    onboarding: 'अपनी दुकान सेट करें',
    theme: 'थीम',
    language: 'भाषा',
    skipToContent: 'मुख्य सामग्री पर जाएं',
    allSystemsNormal: 'शेल तैयार — सेवा स्थिति हर स्क्रीन पर',
  },
} as const;

export type StringKey = keyof (typeof STRINGS)['en'];

export function t(locale: Locale, key: StringKey): string {
  return STRINGS[locale][key] ?? STRINGS.en[key];
}

export function readLocale(): Locale {
  try {
    const stored = window.localStorage.getItem('anaya-locale');
    return stored === 'hi' ? 'hi' : 'en';
  } catch {
    return 'en';
  }
}

export function storeLocale(locale: Locale): void {
  try { window.localStorage.setItem('anaya-locale', locale); } catch { /* UI pref only */ }
  document.documentElement.lang = locale === 'hi' ? 'hi' : 'en';
}

/** One Indian formatter: ₹1,23,456.00 (en-IN grouping). */
const inr = new Intl.NumberFormat('en-IN', {
  style: 'currency', currency: 'INR',
  minimumFractionDigits: 2, maximumFractionDigits: 2,
});
const inrWhole = new Intl.NumberFormat('en-IN', {
  style: 'currency', currency: 'INR',
  minimumFractionDigits: 0, maximumFractionDigits: 0,
});
export function formatMoney(amount: number, whole = false): string {
  return (whole ? inrWhole : inr).format(amount);
}

export function formatDate(value: string | Date, locale: Locale = 'en'): string {
  const date = typeof value === 'string' ? new Date(value) : value;
  if (Number.isNaN(date.getTime())) return String(value);
  return new Intl.DateTimeFormat(locale === 'hi' ? 'hi-IN' : 'en-IN', {
    day: '2-digit', month: 'short', year: 'numeric',
  }).format(date);
}

export function formatQty(qty: number): string {
  return new Intl.NumberFormat('en-IN', {
    maximumFractionDigits: 3,
  }).format(qty);
}
