// Client-safe invoice-number helper.
//
// Pure function, no server-only imports, so both the server client
// (lib/pos-api.ts) and the client till (components/pos/Till.tsx) can use it.
// Invoice numbers are client-supplied and must be unique (a duplicate is a
// 409). Timestamp + 3 random digits keeps collisions away in practice;
// createSale retries once with a fresh number on a 409.
export function newInvoiceNumber(
  now: Date = new Date(),
  randomDigits?: string,
): string {
  const pad = (n: number, len = 2) => String(n).padStart(len, '0');
  const stamp =
    `${now.getFullYear()}${pad(now.getMonth() + 1)}${pad(now.getDate())}` +
    `-${pad(now.getHours())}${pad(now.getMinutes())}${pad(now.getSeconds())}`;
  const suffix =
    randomDigits ?? String(Math.floor(Math.random() * 900) + 100);
  return `INV-${stamp}-${suffix}`;
}
