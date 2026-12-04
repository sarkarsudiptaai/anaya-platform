// Established demo figures — the ONLY numbers any fallback UI may show.
// Every figure here was established in the Anaya journeys / D8 catalog.
// Nothing in this file is invented. When the backend is up, live data
// replaces these; when it is down, the UI labels them "Demo data".
export const DEMO = {
  tenant: { name: 'Anaya Living', code: 'ANAYA' },
  store: { name: 'Main Road', code: 'MAIN-ROAD' },
  user: { name: 'Anaya Admin', role: 'OWNER' },
  salesToday: { amount: 18450, bills: 62, avgBill: 297.58 },
  tillCash: 23450,
  openingCash: 5000,
  profitThisWeek: 41200,
  moneyOut: { amount: 18900, note: 'One supplier bill due this week' },
  weeklyTopSellers: [
    { sku: 'Colgate', qty: 42 },
    { sku: 'Toor Dal', qty: 31 },
    { sku: 'Amul Milk', qty: 55 },
  ],
  lowStock: [
    { sku: 'Toor Dal', qty: 6 },
    { sku: 'Amul Milk', qty: 41 },
  ],
  // ATP worked example: 28 − 5 − 3 − 2 = 18
  atpColgate: { physical: 28, reserved: 5, allocated: 3, quarantined: 2, available: 18 },
  customer: { name: 'Meera Joshi', points: 1240 },
  purchaseOrder: { number: 'PO-2001', supplier: 'Anaya Wholesale', amount: 1780 },
  invoice: { number: 'INV-1001' },
  orders: { numbers: ['ORD-5001', 'ORD-5003'] },
  b2b: { blocked: 'B2B-7001', approved: 'B2B-7002' },
  workOrder: { number: 'WO-3001' },
  // K47 worked example: forecast 120, actual 96
  forecastAccuracy: { wape: 25, bias: 25 },
  approvalsPending: { total: 5, owner: 3 },
} as const;

export type DemoData = typeof DEMO;
