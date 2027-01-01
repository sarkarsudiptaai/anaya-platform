// Slice 14 + Slice B i18n: English + Hindi. Locale persists per user in
// localStorage (UI preference only); tenant label overrides layer over
// these defaults where wired. Every key exists in both locales — the
// parity test (lib/slice-b.test.ts) fails if a translation is missing.
export type Locale = 'en' | 'hi';
export const LOCALES: Locale[] = ['en', 'hi'];
export const LOCALE_EVENT = 'anaya-locale-change';

const STRINGS = {
  en: {
    search: "Search shops, goods, bills, reports…",
    menu: "Menu",
    sell: "Sell at POS",
    return: "Handle a return",
    receive: "Receive stock",
    procurement: "Procurement & suppliers",
    count: "Count stock",
    pick: "Pick & dispatch",
    integration: "Integration & webhooks",
    onboarding: "Set up your shop",
    theme: "Theme",
    language: "Language",
    skipToContent: "Skip to main content",
    allSystemsNormal: "Shell ready — service health on each screen",
    home: "Home",
    closeDay: "Close the day",
    customers: "Customers & loyalty",
    orders: "Orders, POD & settlement",
    checkStock: "Check stock",
    stockDepth: "Stock depth",
    warehouse: "Warehouse",
    handheld: "Handheld scanning",
    finance: "Finance books",
    gst: "GST & ITC",
    catalog: "Catalog",
    prices: "Prices",
    planning: "Planning & forecast",
    exceptions: "Exceptions & approvals",
    reports: "Business reports",
    production: "Production",
    admin: "Administration & config",
    team: "Team & roles",
    privacy: "Privacy & DPDP readiness",
    clients: "Clients setup",
    devices: "Tills & devices",
    audit: "Audit & history",
    recent: "Recent",
    signOut: "Sign out",
    save: "Save",
    cancel: "Cancel",
    create: "Create",
    edit: "Edit",
    delete: "Delete",
    searchAction: "Search",
    previous: "Previous",
    next: "Next",
    page: "Page",
    of: "of",
    loading: "Loading…",
    stores: "Stores",
    registers: "Registers (tills)",
    regions: "Regions",
    organisation: "Organisation",
    approvalLimits: "Approval limits",
    dataScopes: "Data scopes",
    platformAudit: "Platform audit",
    numberingGaps: "Numbering gaps",
    delegate: "Delegate",
    reactivate: "Reactivate",
    deactivate: "Deactivate",
    promotions: "Promotions",
    discountRules: "Discount rules",
    priceChanges: "Price-change approvals",
    archive: "Archive",
    effectivePrice: "Effective price",
    priceHistory: "Price history",
    barcodes: "Barcodes",
    variants: "Variants",
    taxSlabs: "Tax slabs",
    hsnMasters: "HSN masters",
    tasks: "Tasks",
    labels: "Labels",
    release: "Release",
    claim: "Claim",
    complete: "Complete",
    replay: "Replay",
    approve: "Approve",
    reject: "Reject",
    apply: "Apply",
    activate: "Activate",
    end: "End",
    draftRestored: "Draft restored from this device",
    businessDetails: "Your business details",
    checklist: "Setup checklist",
    savedOnServer: "Saved on the server",
    notSaved: "Not saved yet",
    code: "Code",
    name: "Name",
    status: "Status",
    actions: "Actions",
    add: "Add",
    refresh: "Refresh",
    close: "Close",
    open: "Open",
    till: "Till",
    stock: "Stock",
    money: "Money",
    platform: "Platform",
    dataInsight: "Data & Insight",
    ordersDelivery: "Orders & delivery",
    light: "Light", dark: "Dark", notifications: "notifications",
    tenant: "TENANT", company: "COMPANY", role: "ROLE",
  },
  hi: {
    search: "दुकान, सामान, बिल, रिपोर्ट खोजें…",
    menu: "मेनू",
    sell: "POS पर बेचें",
    return: "रिटर्न संभालें",
    receive: "स्टॉक प्राप्त करें",
    procurement: "खरीद और आपूर्तिकर्ता",
    count: "स्टॉक गिनें",
    pick: "चुनें और भेजें",
    integration: "इंटीग्रेशन और वेबहुक",
    onboarding: "अपनी दुकान सेट करें",
    theme: "थीम",
    language: "भाषा",
    skipToContent: "मुख्य सामग्री पर जाएं",
    allSystemsNormal: "शेल तैयार — सेवा स्थिति हर स्क्रीन पर",
    home: "होम",
    closeDay: "दिन बंद करें",
    customers: "ग्राहक और लॉयल्टी",
    orders: "ऑर्डर, POD और सेटलमेंट",
    checkStock: "स्टॉक जांचें",
    stockDepth: "स्टॉक विवरण",
    warehouse: "गोदाम",
    handheld: "हैंडहेल्ड स्कैनिंग",
    finance: "वित्त खाते",
    gst: "GST और ITC",
    catalog: "कैटलॉग",
    prices: "कीमतें",
    planning: "योजना और पूर्वानुमान",
    exceptions: "अपवाद और अनुमोदन",
    reports: "व्यापार रिपोर्ट",
    production: "उत्पादन",
    admin: "प्रशासन और कॉन्फ़िग",
    team: "टीम और भूमिकाएं",
    privacy: "गोपनीयता और DPDP तैयारी",
    clients: "क्लाइंट सेटअप",
    devices: "टिल और डिवाइस",
    audit: "ऑडिट और इतिहास",
    recent: "हाल के",
    signOut: "साइन आउट",
    save: "सहेजें",
    cancel: "रद्द करें",
    create: "बनाएं",
    edit: "बदलें",
    delete: "हटाएं",
    searchAction: "खोजें",
    previous: "पिछला",
    next: "अगला",
    page: "पृष्ठ",
    of: "में से",
    loading: "लोड हो रहा है…",
    stores: "दुकानें",
    registers: "रजिस्टर (टिल)",
    regions: "क्षेत्र",
    organisation: "संगठन",
    approvalLimits: "अनुमोदन सीमाएं",
    dataScopes: "डेटा स्कोप",
    platformAudit: "प्लेटफ़ॉर्म ऑडिट",
    numberingGaps: "नंबरिंग अंतराल",
    delegate: "सौंपें",
    reactivate: "फिर सक्रिय करें",
    deactivate: "निष्क्रिय करें",
    promotions: "प्रचार ऑफ़र",
    discountRules: "छूट नियम",
    priceChanges: "कीमत बदलाव अनुमोदन",
    archive: "संग्रहित करें",
    effectivePrice: "प्रभावी कीमत",
    priceHistory: "कीमत इतिहास",
    barcodes: "बारकोड",
    variants: "वेरिएंट",
    taxSlabs: "कर स्लैब",
    hsnMasters: "HSN मास्टर",
    tasks: "कार्य",
    labels: "लेबल",
    release: "छोड़ें",
    claim: "लें",
    complete: "पूरा करें",
    replay: "फिर भेजें",
    approve: "अनुमोदन करें",
    reject: "अस्वीकार करें",
    apply: "लागू करें",
    activate: "सक्रिय करें",
    end: "समाप्त करें",
    draftRestored: "इस डिवाइस से ड्राफ़्ट बहाल किया गया",
    businessDetails: "आपके व्यापार का विवरण",
    checklist: "सेटअप चेकलिस्ट",
    savedOnServer: "सर्वर पर सहेजा गया",
    notSaved: "अभी सहेजा नहीं गया",
    code: "कोड",
    name: "नाम",
    status: "स्थिति",
    actions: "कार्रवाई",
    add: "जोड़ें",
    refresh: "ताज़ा करें",
    close: "बंद करें",
    open: "खोलें",
    till: "टिल",
    stock: "स्टॉक",
    money: "पैसा",
    platform: "प्लेटफ़ॉर्म",
    dataInsight: "डेटा और जानकारी",
    ordersDelivery: "ऑर्डर और डिलीवरी",
    light: "हल्का", dark: "गहरा", notifications: "सूचनाएँ",
    tenant: "टेनेंट", company: "कंपनी", role: "भूमिका",
  },
} as const;

export type StringKey = keyof (typeof STRINGS)['en'];
export const STRING_KEYS = Object.keys(STRINGS.en) as StringKey[];
export function hasTranslation(locale: Locale, key: StringKey): boolean {
  return Boolean(STRINGS[locale][key]);
}
export function t(locale: Locale, key: StringKey): string {
  return STRINGS[locale][key] ?? STRINGS.en[key];
}

/** Registry/nav English label -> i18n key (labels stay English in the
 * registry so search keywords keep working in both locales). */
const LABEL_KEYS: Record<string, StringKey> = {
  "Home": "home",
  "Sell at POS": "sell",
  "Handle a return": "return",
  "Close the day": "closeDay",
  "Customers & loyalty": "customers",
  "Orders, POD & settlement": "orders",
  "Receive stock": "receive",
  "Procurement & suppliers": "procurement",
  "Check stock": "checkStock",
  "Stock depth": "stockDepth",
  "Warehouse": "warehouse",
  "Handheld scanning": "handheld",
  "Finance books": "finance",
  "GST & ITC": "gst",
  "Catalog": "catalog",
  "Prices": "prices",
  "Planning & forecast": "planning",
  "Exceptions & approvals": "exceptions",
  "Business reports": "reports",
  "Production": "production",
  "Administration & config": "admin",
  "Team & roles": "team",
  "Privacy & DPDP readiness": "privacy",
  "Clients setup": "clients",
  "Integration & webhooks": "integration",
  "Tills & devices": "devices",
  "Audit & history": "audit",
  "Set up your shop": "onboarding",
  "Till": "till",
  "Customers": "customers",
  "Orders & delivery": "ordersDelivery",
  "Stock": "stock",
  "Money": "money",
  "Data & Insight": "dataInsight",
  "Platform": "platform",
  "Recent": "recent",
};
export function translateLabel(locale: Locale, label: string): string {
  const key = LABEL_KEYS[label];
  return key ? t(locale, key) : label;
}

export function readLocale(): Locale {
  try {
    const stored = window.localStorage.getItem('anaya-locale');
    return stored === 'hi' ? 'hi' : 'en';
  } catch { return 'en'; }
}
export function storeLocale(locale: Locale): void {
  try { window.localStorage.setItem('anaya-locale', locale); } catch { /* UI pref only */ }
  document.documentElement.lang = locale === 'hi' ? 'hi' : 'en';
  window.dispatchEvent(new CustomEvent(LOCALE_EVENT, { detail: locale }));
}
export function subscribeLocale(onChange: () => void): () => void {
  window.addEventListener(LOCALE_EVENT, onChange);
  window.addEventListener('storage', onChange);
  return () => {
    window.removeEventListener(LOCALE_EVENT, onChange);
    window.removeEventListener('storage', onChange);
  };
}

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
  return new Intl.NumberFormat('en-IN', { maximumFractionDigits: 3 }).format(qty);
}
