// Rupee formatting shared by the return screens.
const inr = new Intl.NumberFormat('en-IN', {
  style: 'currency',
  currency: 'INR',
  maximumFractionDigits: 0,
});

export function formatInr(n: number): string {
  return inr.format(n);
}
