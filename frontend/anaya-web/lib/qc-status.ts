// Backend GRN line QC values are PENDING / PASS / FAIL (GoodsReceiptLine
// constants) — NOT QC_PENDING/QC_PASS, which is the GRN status spelling.
// Checking the wrong spelling made every line look decided, hiding the
// Pass/Fail buttons while Post failed server-side (live bug 2026-12-26).
export function isQcDecided(qcStatus: string): boolean {
  return qcStatus === 'PASS' || qcStatus === 'FAIL' || qcStatus === 'QC_PASS' || qcStatus === 'QC_FAIL';
}
export function isQcPassed(qcStatus: string): boolean {
  return qcStatus === 'PASS' || qcStatus === 'QC_PASS';
}
