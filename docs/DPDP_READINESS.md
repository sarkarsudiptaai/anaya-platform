# Anaya DPDP readiness — audit & product support (2026-12-30)

Scope: India Digital Personal Data Protection Act 2023 basics, product
tooling only. **Not legal advice, not a compliance certification.**
The tenant business is the Data Fiduciary; Anaya is its tool (and, in
SaaS deployment, a Data Processor under contract). Rules under the Act
continue to be notified — re-check timelines/forms before relying on
any default here.

## Audit: what already existed

| Area | State before 2026-12-30 |
|---|---|
| Consent capture | Marketing consent boolean + source + timestamp, withdraw on Customers screen, honoured by campaigns. No purpose/notice linkage. |
| Access / portability | Customer privacy export (JSON) permission-gated (`customer.privacy.manage`). |
| Correction | Customer edit (name/phone/email), merge for duplicates. |
| Erasure | Privacy erase: PII anonymised, phone tombstoned, ledger kept de-identified, approver + reason. |
| Tenant isolation | Tenant-scoped queries/settings, permission catalog (97), role-based access, maker-checker. |
| Audit | Hash-chained audit events, platform config audit, POS audit log, consent audit rows. |
| Security safeguards | OAuth/OIDC (Keycloak), no passwords stored, JWT, device enrolment codes, signed webhooks, OTP hash-only (storefront). |
| PII minimisation | Phone-first identity, masked phone in quick-create, bank account last-4 only, storefront DTO allow-list (no cost/HSN). |

## Gaps found and fixed in this pass (Privacy & DPDP centre)

Screen: **Administration → Privacy & DPDP readiness** (`/app/admin/privacy`),
stored in audited tenant settings (category `DPDP`,
`platform.config.read/manage`):

1. **Privacy profile & notice** — fiduciary name, grievance contact,
   DPO contact, notice version/languages/text, itemised purposes.
2. **Retention config** — customer/employee/audit months, CCTV days.
3. **Rights & grievance register** — access/correction/erasure/
   consent-withdrawal/grievance/nomination, received/due dates
   (30-day default target), status workflow, OVERDUE flag.
4. **Breach register** — detection, categories, affected count,
   Board + principal notification stamps.
5. **Processor register** — name/purpose/categories/contract ref/
   sub-processors; missing contract flagged in readiness score.
6. **Readiness checklist/score** — derived honestly from the above.
7. Consent checkbox on Customers now states purpose scope
   (offers only; withdraw anytime). Assistant + search entries added.

## Remaining backlog (honest, with reasons)

- **Consent granularity**: purposes are itemised in the profile, but
  per-purpose consent flags per customer (beyond marketing) need a
  Customer-service schema change + storefront capture — next slice.
- **Storefront notice/consent UI**: OTP login exists; notice display +
  consent capture at signup not yet wired (clients repo).
- **Retention automation**: periods are configured; scheduled
  erase/anonymise jobs + legal-hold flags not built (tax/GST records
  must outlive customer PII — needs per-category policy sign-off).
- **Children's data**: position recorded in profile; age/guardian
  verification flow not built (retail default: do not collect).
- **Employee (staff) rights**: users managed in Team & roles; no
  staff export/erasure workflow yet.
- **Breach notification dispatch**: register + stamps exist; sending
  notices needs vendor freeze (SMS/email adapters NOT_CONFIGURED).
- **Register concurrency**: settings JSON read-modify-write,
  last-write-wins; dedicated privacy service if volume grows.
- **Processor contracts / DPA templates, SDF assessment, DPIA**:
  business/legal artefacts, not product code — Babi + counsel.
- **Cross-border / data localisation**: deployment decision
  (India-region hosting recommended for the pitch).

## Readiness verdict

**Partial → strong tooling.** Core rights (consent, export, correction,
erasure) were already real; notice/purpose, retention, grievance,
breach and processor governance are now in-product. Do not claim
"DPDP compliant" in sales — claim "DPDP-ready tooling + migration
checklist", with the tenant owning notice/decisions.
