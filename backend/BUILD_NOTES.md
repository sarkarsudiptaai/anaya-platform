# Build notes — Anaya service template (Catalog)

Verified 2026-11-17 on .NET SDK 8.0.428 (installed to `~/workspace/tools/dotnet`,
not on the machine PATH — Babi's machine will have its own SDK).

## What was verified here

- `dotnet restore Anaya.sln` — OK (one transient NU1301 first attempt: api.nuget.org
  unreachable for ~30 min during a VM restart; a retry restored all 4 package
  projects in 23 s. If restore fails on your machine, check the network first
  and retry before changing anything.)
- `dotnet build Anaya.sln -c Release` — **0 warnings, 0 errors, all 7 projects**.
- `dotnet test` — unit tests (Result + Domain, 11 tests) run without a database.
  Database tests (SkuService + API, 9 tests) skip unless `CATALOG_TEST_CONNECTION`
  is set. They were NOT run here — no PostgreSQL in this environment.
  On your machine: createdb anaya_catalog, run `sql/02_catalog.sql`, set
  `CATALOG_TEST_CONNECTION`, then `dotnet test`.
- **Unit-test logic executed here another way:** `dotnet test` itself cannot run
  in this environment — the vstest testhost connects back to the runner over a
  localhost TCP socket, and this VM redirects .NET localhost TCP to the egress
  proxy (proven: a plain .NET TcpClient to 127.0.0.1 got the proxy's refusal
  while a Python socket to the same port worked). So the 11 unit assertions
  were executed through a small console runner instead (`/tmp/verify`, not
  part of the template): **ALL 11 CHECKS PASSED**. `dotnet test` on your machine
  is unaffected — this is an environment limit here, not a code problem.
- **API smoke-tested live here:** the Catalog API started on port 5002.
  GET /health → 200 {"status":"ok"}; GET /health/ready → 503 (correct — no
  Postgres here); Swagger JSON serves; GET /api/categories → 500 ProblemDetails
  (correct — it tried Postgres and failed cleanly instead of crashing).
  The OutboxRelayWorker polled outbox_events and retried RabbitMQ without
  crashing the API, as designed.

## Fixes applied during verification (already in the code)

1. **Wrong relative paths** — the four Catalog `.csproj` files referenced
   `..\..\..\..\Shared\...` (one level too many). Fixed to `..\..\..\Shared\...`.
2. **Missing package** — `OutboxRelayWorker` (BackgroundService) needs
   `Microsoft.Extensions.Hosting 8.0.1`, added to Infrastructure.
3. **Missing package** — `AddDbContextCheck` needs
   `Microsoft.Extensions.Diagnostics.HealthChecks.EntityFrameworkCore 8.0.10`,
   added to the Api project.
4. **DbContext generic helper** — `ConfigureAuditable<T>` used `e.Id` but
   `IAuditable` has no `Id`. Fixed with string-based key config
   (`HasKey("Id")`, `Property<Guid>("Id")`) and an overload that takes the
   table check constraint.
5. **Obsolete API** — `HasCheckConstraint` on the entity builder is obsolete
   in EF Core 8; constraints now go through
   `ToTable(name, schema, tb => tb.HasCheckConstraint(...))`.
6. **Test signature mismatches** — the tests were written against assumed
   signatures; fixed to the real ones: `Sku.Create` / `SkuUomConversion.Create`
   take no tenant id (the DbContext stamps it), `SkuService.ListAsync` takes
   `(PaginationParams, Guid? categoryId, string? search, CancellationToken)`,
   service ctors take `(ICatalogDbContext, ITenantProvider, IOutboxWriter,
   IDistributedCache?)`, `OutboxWriter` takes `(CatalogDbContext, ITenantProvider)`.
7. **Nullability warnings** — 10 × CS8602 in tests; fixed with `!` after `.Value`
   where success was already asserted.
8. **Missing DI registration (found by the live smoke test, not the compiler)** —
   services depend on `ICatalogDbContext` but Program.cs only registered the
   concrete `CatalogDbContext`. Added
   `AddScoped<ICatalogDbContext>(sp => sp.GetRequiredService<CatalogDbContext>())`.
   The API then started and served /health correctly.

## Not verified here

- The API has not been started against a live `anaya_catalog` database
  (no PostgreSQL here). First run on your machine: start Postgres, run
  `sql/02_catalog.sql`, then `dotnet run --project
  src/Services/Catalog/Anaya.Catalog.Api` and open http://localhost:5002/health
  and http://localhost:5002/swagger.
- RabbitMQ publishing has not been exercised end-to-end (no broker here).
  Manual check in `tests/Anaya.Catalog.Tests/README.md`: create a SKU, watch the
  outbox row flip to PUBLISHED.
- `docker compose up` has not been run here (no Docker in this environment).

## Fix 2026-11-20 — global.json SDK resolution (reported by Babi, VS 2026)

- Symptom: `Unable to resolve the .NET SDK version as specified in the global.json` on a machine with Visual Studio 2026.
- Cause: global.json pinned `"version": "8.0.400"` with `"rollForward": "latestFeature"`, which only allows 8.0.4xx. VS 2026 ships the .NET 10 SDK; with no 8.0.4xx SDK installed, resolution fails.
- Fix: `"rollForward": "latestMajor"` — 8.0.400 is now the minimum, and any newer SDK (9, 10) may build the net8.0 projects. Verified: template still builds 0 warnings 0 errors with SDK 8.0.428.
- Alternative if the pinned toolchain is wanted: install the .NET 8 SDK (8.0.4xx or later) instead of changing global.json.

## Identity service (2026-11-21) — reference implementation of blueprint v2

- Built by three parallel agents from `SERVICE_BLUEPRINT.md`: Domain +
  Application (64 files, 0 warnings/errors), Infrastructure + Api +
  Shared.Security (36 files created, 5 modified, 0 warnings/errors),
  Tests (8 files, 45 tests, 0 warnings/errors). Full solution does NOT
  build — see the Pricing note below; the 13 Identity/Catalog/Shared
  projects build clean individually (verified 2026-11-21: Identity Api,
  Identity Tests, Catalog Api, Catalog Tests all 0 warnings, 0 errors).
- **Tests now: 52 total (49 unit + 3 DB-gated)** — reworked to OAuth (see
  below); one extra validator test was added during verification
  (`OAuthLogin_RelativeRedirectUri_FailsOnRedirectUri`).
- **Auth is OAuth, not passwords (Babi's decision, 2026-11-21).** The
  original build stored password hashes; Babi redirected to interface-based
  OAuth the same day and the password slice was removed entirely:
  `UserCredential`, `IPasswordService`/`PasswordService`,
  `LoginCommand{Email,Password}`, `AdminPassword` — all deleted. Auth is
  `IExternalAuthProvider` (`ExchangeCodeAsync` / `ValidateIdTokenAsync` →
  `ExternalIdentity`), generic OIDC implementation (plain HttpClient +
  `System.IdentityModel.Tokens.Jwt`, no extra package), `user_identities`
  table links provider subject → user (JIT linking by email, no
  auto-provisioning). Identity still mints its own platform JWT (perm
  claims) + refresh tokens. `sql/01b_identity_auth.sql` was rewritten
  accordingly (11 statements, parses clean) and also fixes
  `permissions.code` to UNIQUE per tenant. Blueprint §7/§12 updated.
- **Blueprint corrections found while building:** permission catalog is 38
  codes, not 36 (16 modules × 2 + 6 identity); STORE_MANAGER = 34.
  `Microsoft.AspNetCore.Identity` 8.0.10 does not exist on NuGet (that
  package stops at 2.x) — the OAuth build needs no Identity package at
  all. `FluentValidation.DependencyInjectionExtensions` 11.11.0 is required
  for `AddValidatorsFromAssembly` (not in the original package list).
- **Validator fix during verification (2026-11-21, found by Rio's own smoke
  test):** `Uri.TryCreate("/callback", UriKind.Absolute, out _)` returns
  TRUE in .NET, so the old "absolute URI" rule let a relative redirect URI
  through (login returned 500 from the unconfigured provider instead of
  400). The rule now requires an absolute http(s) URI, with a regression
  test. Verified live: relative redirect URI → 400, absolute → 500
  (OAuth unconfigured, by design), /health 200, /health/ready 503 without
  DB, Swagger 200, anonymous GET /api/tenants 401.
- **Catalog v1 bug to fix in the v2 alignment:** `SkuService` writes the
  outbox row with `sku.Id` BEFORE `SaveChanges`, and the Sku factory does
  not assign an Id (DB-generated) — so Catalog's `CatalogSkuCreated` rows
  carry `Guid.Empty` as the aggregate id. Identity factories assign
  `Guid.NewGuid()` so ids are real before the single SaveChanges.
- **Smoke-test gotcha:** running the compiled DLL directly sets the content
  root to the current folder, so appsettings are not found and the service
  fails fast on the missing signing key. Run from the Api project folder
  (or `dotnet run --project ...`).

## Pricing in this folder — correction (2026-11-21 ~09:16 IST)

- A Pricing service (Domain/Application/Infrastructure/Api/Tests, 5
  projects) appeared in the template during 2026-11-21 02:43–02:59 UTC,
  while the Identity agents were running. It was not built by any of them
  and is not in the agreed order (blueprint §11: Catalog alignment first,
  then Pricing).
- **Correction to the earlier note here:** it does NOT have 26 compile
  errors and does NOT follow a different pattern. Re-checked after the
  files finished landing: `dotnet build Anaya.sln` fails with exactly 1
  error (CS0234 — `using Anaya.Pricing.Application.Services;` in
  `GetEffectivePriceHandler.cs`, a namespace that does not exist), and a
  grep finds zero references to `ICurrentUser`, `IPermissionChecker`,
  `IQueryHandler` or `ICommandHandler` (one comment in Dtos.cs mentions
  ICurrentUser). Pricing IS built to the blueprint-v2 pattern: MediatR
  `IRequestHandler`, FluentValidation, repository interfaces, a
  `CatalogSkuCreated` consumer, Shared.Security checks; `sql/03_pricing.sql`
  exists.
- Six small edits repair it, verified in a scratch copy (real tree
  untouched): (1) delete the bad using in GetEffectivePriceHandler.cs;
  (2) call the real `EffectivePriceCalculator.Calculate(price, discounts)`
  with (PromotionCode, DiscountAmount) tuples via
  `s.DiscountOn(sellingPrice)` instead of the non-existent
  `CalculateDiscount`; (3) `PriceChangeRequest.Create` takes 6 args —
  pass (skuId, null oldPrice, newPrice, reason, requestedBy,
  marginCheckPassed); (4) `Repositories.cs` line 120 — `InboxEvent` has no
  such constructor/EventType; use an object initializer (EventId, TenantId,
  ReceivedAt/ProcessedAt = UtcNow, Status = "PROCESSED"), drop the
  "CatalogSkuCreated" string; (5) `Api/Program.cs` — add
  `using Anaya.Pricing.Api;`; (6) `Tests/HandlerTests.cs` — add
  `using Anaya.Pricing.Domain;`. After the edits the scratch copy builds
  0 errors (remaining warnings are NU1900 offline-NuGet noise, not code).
- NOT verified: Pricing tests could not run here (same VM `dotnet test`
  limit as Catalog/Identity). No Pricing exit check written yet.
- Decision pending with Babi: apply the 6 edits, remove Pricing from the
  solution until its turn, or leave it untouched. Until then the Identity
  exit check tells him to build the Identity projects directly.

## Catalog alignment to blueprint v2 — built 2026-12-04

Identity exit check went green on Babi's machine (2026-12-04), which unblocked
this build per blueprint §11. Babi also decided: keep guarded hard deletes
for Brand/Category/UoM (in-use → 409).

- Domain: `Id = Guid.NewGuid()` in all 9 private ctors — the outbox fix.
  Sku/Category/Uom creates now carry the real aggregate id, not Guid.Empty.
- Application: 7 v1 services deleted (Services/ folder gone — verified on
  disk; an agent report claiming they still exist was stale). Replaced by
  17 commands + 14 queries (one file each: command + handler + validator),
  `Cqrs/Mediator.cs` + ValidationBehavior copied from Identity,
  `IRepository<T>` + 9 aggregate interfaces, `IUnitOfWork`,
  `AddCatalogApplication()`. DTOs reused as-is. Sku 5-min read-through cache
  stays in the Sku query handlers. No new outbox events; dead IOutboxWriter
  injection dropped from Brand/TaxSlab/Hsn/Variant.
- Infrastructure: `EfRepository<T>` + 9 thin aggregate repositories,
  `AddCatalogInfrastructure()` (DbContext, ICatalogDbContext + IUnitOfWork
  scoped-from-concrete, repositories, outbox writer). One-line change to
  `CatalogDbContext` (now also implements `IUnitOfWork`, mirroring
  IdentityDbContext).
- Api: `Endpoints.cs` deleted; 7 controllers, all 31 v1 routes with identical
  paths, `catalog.read` (list/get) / `catalog.write` split, ApiControllerBase
  copied from Identity, HttpContextTenantProvider replaces FixedTenantProvider,
  JwtBearer + AddPermissionAuthorization + fallback authenticated-user policy,
  [AllowAnonymous] only on /health and /health/ready. Deletes return 204
  (v1 returned 200). `appsettings.json` gains Jwt block (signing key empty,
  fail fast); no OAuth:* in Catalog. Api csproj adds Shared.Security ref +
  JwtBearer 8.0.10.
- Tests: 176 total — 164 unit + 12 DB-gated. HandlerTests (67), ValidatorTests
  (56), DomainTests (30, incl. Id-fix proof), CatalogApiTests (17: 5 unit +
  12 gated), ResultTests (6). Api tests mint test JWTs with the test signing
  key; no auth bypasses. `SkuServiceTests.cs` deleted (trashed).
- Verified by Rio (not just the builders): all 7 projects build Release
  0 warnings 0 errors (Catalog ×5 + Identity Api/Tests); live smoke test
  /health 200, /health/ready 503 without DB, Swagger 200, anonymous
  GET /api/categories and /api/skus → 401, 15 API paths in Swagger.
  File checks: Services/ gone, 17 command + 14 query files, 7 controllers,
  Endpoints.cs gone, 164 [Fact]/[Theory] counted by grep.
- NOT verified: `dotnet test` cannot run here (VM vstest limit) — tests
  compile, pass/fail unproven until Babi runs them. Authenticated calls,
  outbox publish and DB-backed behavior need the v2 exit check on his machine.
- `CATALOG_EXIT_CHECK.md` rewritten to v2 (2026-12-04): 164 unit + 12 DB
  tests, token acquisition from Identity/Keycloak, 204 deletes, outbox
  aggregate_id must equal the SKU id. Template zip refreshed.
- Next: Pricing (5003) — still blocked on Babi's call (apply 6 edits /
  remove from solution / leave untouched).

## Pricing repair — 2026-12-04 (Babi: continue module-wise to the end)

Babi's "continue module wise" (2026-12-04) was taken as the go-ahead for
option 1 on the open Pricing decision: repair in place. The 6 edits were
applied to the real tree, each re-verified against the actual files first:

1. GetEffectivePriceHandler.cs — deleted the bad `using
   Anaya.Pricing.Application.Services;` (namespace does not exist; the
   calculator lives in `Anaya.Pricing.Application`).
2. Same file — `CalculateDiscount(price, links)` does not exist. Rewritten to
   the real `Calculate(price, (PromotionCode, DiscountAmount) tuples)`, built
   from `PromotionSku.DiscountOn(sellingPrice)` with the code from the matched
   active promotion; response now uses `discount.DiscountAmount` /
   `discount.FinalPrice` (was the non-existent `discount.Amount` /
   `discount.AppliedPromotionSku`).
3. PriceChangeHandlers.cs — `PriceChangeRequest.Create` takes 6 args; the
   call passed 4. Now passes (skuId, null oldPrice, newPrice, reason,
   requestedBy, command.MarginCheckPassed).
4. Infrastructure/Repositories.cs — `new InboxEvent(eventId,
   "CatalogSkuCreated", tenantId, "PROCESSED")` has no such constructor.
   Replaced with an object initializer (EventId, TenantId, ReceivedAt /
   ProcessedAt = UtcNow, Status = "PROCESSED"); the event-type string is gone
   (the inbox stores the event id, not its type).
5. Api/Program.cs — added `using Anaya.Pricing.Api;`
   (HttpContextTenantProvider lives there).
6. Tests/HandlerTests.cs — added `using Anaya.Pricing.Domain;`
   (PriceChangeRequest status constants used unqualified).
7. Extra fix found during verification (not in the original 6):
   PriceChangeRequestsController.Request hid ControllerBase.Request (CS0108).
   Renamed to `RequestPriceChange` — route unchanged (attribute routing),
   no callers reference the method name.

- Verified by Rio: all 5 Pricing projects build 0 code warnings 0 errors
  (remaining warnings are NU1900 offline-NuGet noise only); the whole
  solution (18 projects) builds 0 errors; live smoke test /health 200,
  /health/ready 503 without DB, Swagger 200, anonymous 401, 21 API paths
  (PascalCase: /api/PriceLists, /api/Prices/set, /api/PriceChangeRequests…).
  Note: with the fallback auth policy, even an unmatched path returns 401,
  so a 401 proves auth is on, not that the route exists — routes were
  confirmed from the Swagger path list, not the probe.
- Tests: 23 total — 20 unit (DomainTests 13 + HandlerTests 7) + 3 DB-gated
  (PricingDbTests, PRICING_TEST_CONNECTION; RequiresPostgresAttribute extends
  FactAttribute, so the 3 methods are real tests). DB tests cover SetPrice →
  PricingPriceChanged outbox row, GetEffectivePrice through real repos, and
  CatalogSkuCreated recorded exactly once in the inbox.
- Gaps (honest): no Api (HTTP) tests and no validator tests in the Pricing
  test project, unlike Catalog v2 — the exit check's live Swagger steps are
  the Api proof until backfilled.
- `PRICING_EXIT_CHECK.md` written (2026-12-04): 9 tables, 20+3 tests, token
  from Identity/Keycloak, price-list → activate → set price → effective price
  flow, consumer leg (new Catalog SKU → inbox PROCESSED once), approval flow
  optional. Compose has no pricing-api service yet — Path B (host run) until
  one is added. Template zip refreshed.
- Zip fix 2026-12-04 (after that refresh): `PRICING_EXIT_CHECK.md` told Babi
  `sql/03_pricing.sql` was bundled in the zip, but the zip held only
  01/01b/02 — a fresh extraction would have failed at `psql -f
  sql/03_pricing.sql`. Fixed at source: `03_pricing.sql` copied verbatim
  from the framework folder (md5 532c23d304a39dcbe8783c9bcb28e85e, 9 tables)
  into `sql/`, `sql/README.md` updated (three exit checks now), zip
  re-verified: 368 entries, testzip clean, `sql/03_pricing.sql` byte-identical.
- Next: Procurement (5004) — build started 2026-12-04 on Babi's
  continue-module-wise direction. Blueprint §11 gate (no service starts
  until the previous check is green) is overridden by that direction:
  Catalog v2 and Pricing checks are still unrun on his machine and queue
  behind the builds.

## Procurement (5004) — built 2026-12-04

Greenfield build, 3 parallel tracks, on Babi's continue-module-wise direction
(§11 gate overridden — Catalog v2 and Pricing checks still unrun on his machine).

- Domain: 8 entities (Supplier, PurchaseOrder + Line, GoodsReceipt + Line,
  SupplierInvoice, ThreeWayMatch, SupplierReturn); Id = Guid.NewGuid() in every
  ctor; LineTotal / QtyRejected computed in factories.
- Application: 24 commands + 12 queries (one file each), repositories + UoW,
  validators, AddProcurementApplication(). 7 new outbox events appended to
  Contracts (additive only): PurchaseOrderCreated/Approved, GoodsReceived
  (with line items, so Inventory can post stock without a follow-up read),
  InvoiceMatched/Mismatch/Approved, SupplierReturnCompleted.
- Design rules the build settled: approve-then-submit (approval is a recorded
  decision, not a status — no APPROVED value in the DDL); receipt progress is
  driven by GRN posting, never by editing the PO; over-receipt strictly
  disallowed (no tolerance policy exists in the schema); 3-way match expected
  = Σ accepted qty × PO unit cost, variance = invoice − expected, zero →
  MATCHED; mismatch approval needs a person to resolve it, variance never
  rewritten; PO/GRN idempotency keys return the original document; document
  numbers client-supplied per M01; cross-service ids (Store/Sku/Uom) NOT
  validated in handlers; only Supplier has a delete (guarded, PO exists →
  409); wrong-state → 400, uniqueness/in-use → 409.
- Infrastructure: ProcurementDbContext (all 10 tables, ConfigureAuditable,
  tenant filter incl. outbox/inbox), EfRepository + 8 aggregate repos,
  OutboxWriter + RelayWorker, AddProcurementInfrastructure() (fail-fast on
  short Jwt key).
- Api: 6 controllers, 36 operations across 27 Swagger paths, hyphenated
  routes (/api/purchase-orders, /api/goods-receipts, /api/supplier-invoices,
  /api/three-way-matches, /api/supplier-returns), procurement.read/write
  split, approver/resolver ids from the JWT sub claim (missing → 401),
  match returns 201 pointing at the three-way-match, QC record takes
  {"passed": true}. Port 5004; procurement-api added to docker-compose
  (shares the existing postgres container, database anaya_procurement).
- Tests: 283 total — 271 unit + 12 DB-gated (PROCUREMENT_TEST_CONNECTION).
  HandlerTests 108, ValidatorTests 72, DomainTests 80, ProcurementApiTests 13
  (5+8, auth enforced, fixed sub Guid so attribution is assertable),
  ProcurementDbTests 4, ResultTests 6.
- Verified by Rio: all 5 Procurement projects build 0 warnings 0 errors;
  whole solution builds 0 errors (remaining warnings are NU1900 offline-NuGet
  noise only); live smoke /health 200, /health/ready 503 without DB, Swagger
  200, anonymous 401s, 27 API paths; file counts match the reports (8
  entities, 24+12, 6 controllers, 271 [Fact]/[Theory] + 12 RequiresPostgres).
- FRAMEWORK FIX (2026-12-04, found by the Infra agent, fixed at source):
  the inbox_events status CHECK in 04–07 and 12–16 said ('PENDING',
  'PROCESSED', 'FAILED') with default 'PENDING' — the Shared Kernel
  InboxEvent default is "RECEIVED", so the first consumer write with the
  default would have failed those CHECKs. Aligned all 9 files to
  ('RECEIVED', 'PROCESSED', 'FAILED') + DEFAULT 'RECEIVED', matching 01/02/03
  and the kernel; outbox CHECKs untouched (PENDING/PUBLISHED is correct
  there). 08–11 have no inbox CHECK at all — no fix needed. All 9 files
  re-parsed with pglast, 0 errors. ProcurementDbContext's check constraint +
  comment updated to match. Babi has only ever run 01/01b, so no live DB
  carries the old values.
- Template zip: sql/04_procurement.sql bundled (md5-verified identical to the
  framework copy) + sql/README.md updated. (Note: a background worker had
  already bundled sql/03_pricing.sql at 07:34, after the Pricing handover
  claimed it was there — the README records that fix.)
- `PROCUREMENT_EXIT_CHECK.md` written (2026-12-04): 10 tables, 271+12 tests,
  full PO → approve → submit → GRN → QC → post → invoice → match flow with
  exact request bodies verified against the controllers/DTOs.
- NOT verified: dotnet test (VM limit), authenticated/DB-backed behaviour,
  outbox publish — Babi runs the exit check.
- Next: Production (5005) — build started 2026-12-04, same 3-track pattern.

## Production (5005) — built 2026-12-04

Greenfield build, 3 parallel tracks, on Babi's continue-module-wise direction.

- Domain: 12 entities (Bom, BomLine, WorkCentre, WorkOrder, RawMaterialIssue,
  ProductionReceipt, QcInspection, ByProduct, ScrapRecord, Subcontractor,
  SubcontractOrder, ProductionCost); Id = Guid.NewGuid() in every ctor.
  **Bom deliberately does NOT implement IAuditable** — `boms.version` IS the
  bill version per sql/05 (no separate row-version column); stamping the
  audit Version would corrupt it. Documented on the entity.
- Application: 31 commands + 24 queries (one file each; the Tests agent's
  report said 26 queries — disk count is 24 query files / 24 query records,
  and the 55 validator cases = 31 + 24, so 24 is the verified number).
  6 new outbox events appended to Contracts (additive only):
  BomCreated, WorkOrderCreated/Released/Completed, RawMaterialIssued,
  ReceiptPosted. Receipt event is a single-SKU payload (one row in
  production_receipts: wo_id, fg_sku_id, qty_received, batch_id) — no
  line-items list; Inventory needs no follow-up read from it.
- Design rules the build settled: WO lifecycle DRAFT → RELEASED →
  IN_PROGRESS → QC_PENDING → COMPLETED → CLOSED, CANCELLED only from
  DRAFT/RELEASED/IN_PROGRESS; first issue auto-starts a RELEASED WO;
  Complete is the supervisor's explicit call (no auto-complete, covers
  accepted short production); receipt requires QC_PENDING + a PASS
  qc_inspection (reference_type WORK_ORDER) and caps at planned qty;
  issue cap = qty_per_unit × qty_planned × (1 + scrap/100), raw SKU must be
  on the BOM; one ACTIVE BOM per FG SKU (activate fails until the first is
  archived); BOM lines change only while DRAFT, a change = new version;
  costs recorded as entered, TotalCost computed (Material + Labour +
  Overhead), basis defaults WEIGHTED_AVERAGE (G1), one cost record per WO
  (second → 409); subcontractor = one row per (tenant, supplier), orders
  DRAFT → SENT → RECEIVED → CLOSED, orders never move stock themselves.
- Infrastructure: ProductionDbContext (all 14 tables; ConfigureBomExplicit —
  same columns/tenant filter/key but WITHOUT ConfigureAuditable, and
  SaveChangesAsync stamps UpdatedAt only for Bom, never Version — this was
  the one build error, CS0311, fixed in Infrastructure, not by changing the
  domain), EfRepository + 12 aggregate repos, OutboxWriter + RelayWorker,
  AddProductionInfrastructure() (fail-fast on short Jwt key).
- Api: 11 controllers, 55 operations across 40 routes, hyphenated paths
  (/api/work-orders, /api/qc-inspections, /api/production-receipts…),
  production.read/write split, port 5005; production-api added to
  docker-compose (shared postgres, database anaya_production). One fix:
  QcInspectionsController.List renamed the action's `result` query param to
  `qcResult` with [FromQuery(Name = "result")] — the `?result=PASS` query
  name is unchanged.
- Tests: 197 total — 191 unit + 6 DB-gated (PRODUCTION_TEST_CONNECTION).
  DomainTests 51, HandlerTests 73, ValidatorTests 55 cases (45 fact/theory +
  13 InlineData across 3 Theories), ProductionApiTests 8 (6+2, auth enforced,
  full flow BOM → activate → WO → release → issue → QC PASS → receipt →
  complete), ProductionDbTests 4, ResultTests 6.
- Verified by Rio: all 5 Production projects build 0 warnings 0 errors;
  whole solution builds 0 errors (remaining warnings are NU1900 offline-NuGet
  noise only); live smoke /health 200, /health/ready 503 without DB, Swagger
  200, anonymous 401s, 40 API paths; file counts match the reports (12
  entities, 31+24, 11 controllers, 191 unit cases incl. 13 InlineData rows +
  6 RequiresPostgres).
- `PRODUCTION_EXIT_CHECK.md` written (2026-12-04): 14 tables, 191+6 tests,
  full BOM → WO → release → issue → QC → receipt → complete → cost flow with
  exact request bodies verified against the controllers/DTOs.
- NOT verified: dotnet test (VM limit), authenticated/DB-backed behaviour,
  outbox publish — Babi runs the exit check.
- Next: Inventory (5006) — build started 2026-12-04, same 3-track pattern.

## Production store gap — fixed 2026-12-04 (found during the Inventory build)

The Inventory D+A agent found a real gap: `ProductionReceiptPosted` and
`ProductionRawMaterialIssued` carried no `StoreId`, and no `store_id` existed
on `work_orders` in sql/05 — so Production itself could not say which store
received the goods or issued the raw material, and the two Inventory consumers
could not be wired (wiring them to a guessed/default store would silently
mis-post stock in a multi-store deployment). Fixed at source, not worked
around:
- sql/05_production.sql (framework + template copy, md5-identical):
  `store_id uuid NOT NULL` added to work_orders (references identity.stores,
  no FK across services). Re-parsed with pglast, 0 errors.
- WorkOrder gains StoreId (property, ctor, Create factory + validation),
  CreateWorkOrderRequest + WorkOrderResponse gain StoreId, validator gains
  the NotEmpty rule, both events gain StoreId, both emit sites pass
  `workOrder.StoreId`, ProductionDbContext maps store_id.
- Inventory's two consumer handlers now take the store from the event
  (`evt.StoreId`); the STORE GAP doc comments are gone.
- Production tests updated (DomainTests, HandlerTests, ValidatorTests,
  ProductionDbTests, ProductionApiTests JSON body) — all 5 Production
  projects + Inventory Application rebuild 0 warnings 0 errors; Production
  Api re-smoke-tested live (/health 200, Swagger 200, anonymous 401).
- PRODUCTION_EXIT_CHECK.md Step 2 updated: the WO create body now includes
  `"storeId":"<store-id>"`.
- Only 01/01b were ever run live, so no live DB carries the old work_orders
  shape.

## Inventory (5006) — built and verified 2026-12-04

- Domain: 9 entities (Batch, InventoryLedger append-only, StockBalance with
  DB-generated available_qty, StockReservation, StockAllocation,
  StockAdjustment, CycleCount + Line, ReasonCode). ATP = Physical − Reserved
  − Allocated − Quarantine; ledger quantities-only, balances are projections;
  negative stock disallowed (G1); holds never break reservations.
- Application: 28 commands + 18 queries (file counts verified on disk),
  8 outbox event types (InventoryStockReceived/Adjusted,
  ReservationCreated/Released/Consumed, TransferCompleted,
  StockQuarantined, QuarantineReleased), 3 consumers
  (ProcurementGoodsReceived, ProductionReceiptPosted,
  ProductionRawMaterialIssued — idempotent via inbox_events, tenant + store
  taken from the event, never the ambient provider).
- Infrastructure: InventoryDbContext (all 11 tables), EfRepository + 9
  aggregate repos — including StockBalanceRepository.GetBySkuStoreForTenantAsync,
  which was missing (CS0535) at the D+A report; the Infra track added it —
  OutboxWriter + RelayWorker, 3 consumer workers, AddInventoryInfrastructure().
- Api: 9 controllers, 46 operations across 36 routes, hyphenated paths
  (/api/stock-balances, /api/cycle-counts, /api/reason-codes…),
  inventory.read/write split, port 5006; inventory-api added to
  docker-compose (shared postgres, database anaya_inventory).
- Tests: 163 total — all unit, 0 DB-gated (INVENTORY_TEST_CONNECTION does
  not exist). DomainTests 51, HandlerTests 61, ValidatorTests 45,
  ResultTests 6. No InventoryDbTests.cs, no InventoryApiTests.cs, no
  TestFixture.cs — the DB leg (generated available_qty, transfer idempotency
  unique key, inbox exactly-once) is proven only by the exit check, not by
  the test run. Backfilling DB + Api tests is the known follow-up.
- Verified by Rio: all 5 Inventory projects build 0 code warnings 0 errors;
  whole solution builds 0 errors (4 NU1900 offline-NuGet warnings, Pricing
  projects only); live smoke /health 200, /health/ready 503 without DB,
  Swagger 200, anonymous 401, 36 Swagger paths.
- `INVENTORY_EXIT_CHECK.md` written (2026-12-04): 11 tables, 163 unit tests,
  GRN consumer leg → reserve 5 → allocate 3 → quarantine 2 → ATP 18 on the
  canonical 28−5−3−2 example → idempotent transfer → approve-then-post
  adjustment → cycle count, with exact request bodies verified against the
  controllers/DTOs and Step 3 SQL verified against sql/06 column names
  (ledger carries document_type/document_id, not source_*; reservations,
  allocations and quarantine move balance buckets only, no ledger row).
- sql/06_inventory.sql was missing from the template copy (framework copy
  present all along) — copied 2026-12-04, md5-identical; sql/README.md
  updated (seven files); template zip refreshed.
- NOT verified: dotnet test (VM limit), authenticated/DB-backed behaviour,
  outbox publish, consumer redelivery — Babi runs the exit check.
- Next: Warehouse (5007) — not started. The queue on Babi's machine is now
  five exit checks deep: Catalog v2, Pricing, Procurement, Production,
  Inventory (ports 5002–5006).

## Inventory (5006) — built and verified 2026-12-04

Domain 9 entities; Application 28 commands + 18 queries; Infrastructure
DbContext + EfRepository + 9 aggregate repos + 3 consumer workers;
Api 9 controllers, 36 paths, 46 operations, port 5006; Tests 178
(169 unit + 9 DB-gated, INVENTORY_TEST_CONNECTION).
Verified here: all 5 projects build 0 warnings 0 errors; whole solution
builds 0 errors (only 4 NU1900 offline-NuGet warnings, on Pricing, not
code); Api smoke-tested live (/health 200, /health/ready 503 without a DB,
Swagger 200, anonymous 401s, 36 paths / 46 ops).
sql/06_inventory.sql bundled in the template (11 tables) + sql/README.md.
INVENTORY_EXIT_CHECK.md written — corrected at verification time: the draft
claimed 163 unit tests with no DB/Api tests, but the project has 178
(169 + 9 DB-gated, incl. InventoryApiTests + InventoryDbTests); it also
omitted the allocation approve step, without which the DRAFT allocation
holds nothing and the ATP-18 check fails — the check now approves the
allocation (hold commits at approval) and AddLine expects 200, not 201.

### Consumer outbox tenant — fixed 2026-12-04 (found during verification)

Inventory is the first service whose consumers emit outbox events
(InventoryStockReceived). The OutboxWriter stamps the tenant from
ITenantProvider, and a worker scope has no HTTP request, so those rows
would have carried the default tenant_id in a multi-tenant deployment
(the payload was always correct; only the column was wrong). Fixed with a
new kernel interface `IOverrideableTenantProvider : ITenantProvider`
(`OverrideTenantId`, Shared Kernel Tenancy.cs): each consumer worker sets
it from the event's tenant right after `CreateScope()`, before resolving
its handler. Inventory's HttpContextTenantProvider implements it, and the
Api registers the concrete provider, ITenantProvider and
IOverrideableTenantProvider from the same scoped instance. Pattern recorded
in SERVICE_BLUEPRINT.md §7 — every future consumer service copies it.
First attempt (resolving the concrete Api type from Infrastructure) broke
the build with CS0234 — Infrastructure may never reference Api; that is
why the override is a kernel interface. Pricing's consumer is unaffected
(it emits no outbox events).

## Warehouse (5007) — built and verified 2026-12-04

Domain 8 entities; Application 23 commands + 13 queries, 36 validators;
Infrastructure DbContext + EfRepository + 8 repos; Api 5 controllers,
24 paths, 36 operations, port 5007; Tests 173 (163 unit + 10 DB-gated,
WAREHOUSE_TEST_CONNECTION). No consumers by design — Warehouse publishes
5 events (WarehouseCreated, PutawayCompleted, PickCompleted,
StockTransferDispatched/Received) and consumes none; putaways are created
through the API from a GRN id, not auto-created from ProcurementGoodsReceived.
Verified here: all 5 projects build 0 warnings 0 errors; whole solution
builds 0 errors (only 4 NU1900 offline-NuGet warnings, on Pricing, not
code); Api smoke-tested live (/health 200, /health/ready 503 without a DB,
Swagger 200, anonymous 401s, 24 paths / 36 ops).
sql/07_warehouse.sql bundled in the template (10 tables) + sql/README.md.
WAREHOUSE_EXIT_CHECK.md written (warehouse → location → putaway → pick →
transfer, dispatch → short receipt 4 of 5, wrong-state + over-receipt 400s,
delete guards 409/204/404).
Verification fix: the D+A track did not create IInboxStore (no consumers,
so it looked unneeded) — but Infrastructure's EfInboxStore implements it,
so Infra + Api failed with CS0246. Added the one file
(Application/Repositories/IInboxStore.cs, copied from Inventory) in the
verification pass; both projects then built 0/0. It stays for the first
consumer this service gets.
Builder note: the entity `Warehouse` collides with the namespace
`Anaya.Warehouse` (CS0118) — bare `Warehouse` must be qualified as
`Domain.Warehouse` in any file under `Anaya.Warehouse.*`. Same will recur
in any future service whose entity name matches a namespace segment.

## POS (5008) — built and verified 2026-12-04

Domain 7 entities; Application 17 commands + 12 queries, 29 validators;
Infrastructure DbContext + EfRepository + 7 repos; Api 6 controllers,
23 paths, 29 operations, port 5008; Tests 205 (191 unit + 14 DB-gated,
POS_TEST_CONNECTION). No consumers by design — POS reads prices at sale
time via the Pricing API, owns no stock, creates reservations through
Inventory's API. Verified here: all 5 projects build 0 warnings 0 errors;
whole solution builds 0 errors (only 4 NU1900 offline-NuGet warnings, on
Pricing, not code); Api smoke-tested live (/health 200, /health/ready 503
without a DB, Swagger 200, anonymous 401s, 23 paths / 29 ops).
sql/08_pos.sql bundled in the template (9 tables) + sql/README.md.
POS_EXIT_CHECK.md written (open day → sale → payment → close day with
expected cash 5330, void with self-approval 400, offline conflict →
resolve → retry → synced, idempotency replay 200 / duplicate invoice 409).
No IInboxStore blocker this time — D+A created it up front (the Warehouse
lesson landed).

### Follow-up — Inventory consumer for PosSaleCompleted (owed, integration pass)

PosSaleCompleted carries its lines specifically so Inventory can post the
stock out and consume the reservation without a follow-up read, but
Inventory (built before POS) has no such consumer yet. Until it is added,
a completed POS sale does NOT move Inventory stock. Adding it is a small,
deliberate change to Inventory (handler + worker + wiring). Same applies
to PosSaleVoided (stock back). Recorded in POS_EXIT_CHECK.md §6; do not
let it drift — it is the first cross-service consumer added after the
fact, and the pattern to follow is the Procurement/Production consumers
already in Inventory. RETURNED is DDL-only until Returns (5010) lands;
its event will mark the sale RETURNED through a consumer.

### Builder note (POS)

The entity `Void` collides with `System.Void` — qualify as `Domain.Void`
outside the Domain project. Same lesson as Warehouse's
`Warehouse`/`Anaya.Warehouse` collision.

## Orders (5009) — built and verified 2026-12-04

Domain 8 entities; Application 32 commands + 14 queries, 46 validators;
Infrastructure DbContext + EfRepository + 8 repos; Api 6 controllers,
34 paths, 46 operations, port 5009; Tests 279 (263 unit + 16 DB-gated,
ORDERS_TEST_CONNECTION). No consumers by design — the credit gate runs as
a command before stock is reserved, fulfilment/delivery are driven through
this API. Verified here: all 5 projects build 0 warnings 0 errors; whole
solution builds 0 errors (only 4 NU1900 offline-NuGet warnings, on Pricing,
not code); Api smoke-tested live (/health 200, /health/ready 503 without a
DB, Swagger 200, anonymous 401s, 34 paths / 46 ops).
sql/09_orders.sql bundled in the template (10 tables) + sql/README.md.
ORDERS_EXIT_CHECK.md written (channel → customer → order → credit check →
confirm → allocate → fulfil → dispatch → deliver → close; blocked-customer
400, cancel releases credit, idempotency replay 200 / duplicate number 409).
Verification check: CloseOrderCommand does NOT release the reserved credit
— only CancelOrderCommand does (verified in code before writing the exit
check's §5 expectation; invoice settlement against the reserve belongs to
Finance). Command count note: 34 files in Commands/ = 32 command records +
2 helpers (OrderLinesHelper, FulfilmentLinesHelper).

### Follow-up — Inventory consumer for OrderConfirmed (owed, integration pass)

Same gap class as the POS-sale one: OrderConfirmed carries its lines so
Inventory can reserve the stock, but Inventory (built before Orders) has
no such consumer yet. Until added, a confirmed order reserves nothing in
Inventory. Owed in the integration pass after the services land, together
with the PosSaleCompleted/PosSaleVoided consumers. Recorded in
ORDERS_EXIT_CHECK.md §6 and the Tests README.

## Returns (5010) — built and verified 2026-12-04

Domain 5 entities; Application 14 commands + 9 queries, 23 validators;
Infrastructure DbContext + EfRepository + 5 repos; Api 4 controllers,
17 paths, 23 operations, port 5010; Tests 196 (180 unit + 16 DB-gated,
RETURNS_TEST_CONNECTION). No consumers by design — a return is started by
an operator through this API, referencing the source sale/order by plain
uuid. Verified here: all 5 projects build 0 warnings 0 errors; whole
solution builds 0 errors (only 4 NU1900 offline-NuGet warnings, on Pricing,
not code); Api smoke-tested live (/health 200, /health/ready 503 without a
DB, Swagger 200, anonymous 401s, 17 paths / 23 ops; DLL run needs
ASPNETCORE_URLS=http://localhost:5010 — launchSettings does not apply to a
DLL run).
sql/10_returns.sql bundled in the template (7 tables) + sql/README.md.
RETURNS_EXIT_CHECK.md written (receive → inspect → restock/refund/exchange/
dispose → close; refund approve-before-process; refund cap against
caller-declared ReturnedValue).

### Fix applied during verification — idempotent replay now returns 200, not 201 (cross-service)

Found by the Returns Tests agent: every create controller returned
CreatedAtAction (201) unconditionally, so an idempotent replay returned
201 while the POS/Orders Api tests asserted 200 — those assertions would
have failed on Babi's machine. Fixed at the kernel: Result<T> gained
IsReplay + SuccessReplay; the 7 idempotent creates (POS sale, Orders
order, Returns return, Procurement PO + GRN, Production work order,
Warehouse stock transfer) return SuccessReplay on the replay path and
their controllers return Ok (200) for a replay, 201 for a fresh create.
Inventory's transfer already returned 200 via ToActionResult and needed
no change. Convention recorded in SERVICE_BLUEPRINT.md. All 14 affected
projects build 0/0; whole solution 0 errors. The POS/Orders exit checks'
replay claims (200) are now true, not just written. The Returns Api test
was updated to assert 200.

### Follow-up — integration pass, Returns legs

The Returns events now exist, so INVENTORY_INTEGRATION_PASS_SPEC.md can be
extended: Inventory quarantines on ReturnReceived, posts stock back on
ReturnRestocked, writes off on ReturnDisposed, posts the replacement out
on ReturnExchanged; POS marks the original sale RETURNED on
ReturnReceived; Finance settles on ReturnRefunded. Owed with the other
consumer legs, after the services land.

### Design decision to confirm (refund cap)

Return lines carry no price (DDL has none), so the cap is enforced against
a caller-declared ReturnedValue per refund, cumulative across non-FAILED
refunds. Storing the value on the return or reading it from the source
sale needs a DDL change or a cross-service read — Babi's call.

## Customer (5011) — built and verified 2026-12-04

Domain 5 entities; Application 17 commands + 9 queries, 26 validators;
Infrastructure DbContext + EfRepository + 5 repos; Api 4 controllers,
18 paths, 26 operations, port 5011; Tests 169 (155 unit + 14 DB-gated,
CUSTOMER_TEST_CONNECTION). No consumers by design — points are earned
through this API by the till/POS, which passes the points to earn; no earn
formula invented (the DDL carries multipliers but no earn rule). Verified
here: all 5 projects build 0 warnings 0 errors; whole solution builds 0
errors (only 4 NU1900 offline-NuGet warnings, on Pricing, not code); Api
smoke-tested live (/health 200, /health/ready 503 without a DB, Swagger
200, anonymous 401s, 18 paths / 26 ops; DLL run needs ASPNETCORE_URLS —
and note the smoke-test kill: $! holds the shell wrapper, the real server
PID must be found via ps and killed, then the port re-checked).
sql/11_customer.sql bundled in the template (7 tables) + sql/README.md.
CUSTOMER_EXIT_CHECK.md written (create → tier → enrol → earn 120 →
over-redeem 400 → redeem → expire → adjust → transactions 4 →
deactivate/earn-400/reactivate; addresses one-default; delete guards).
No idempotency keys in this service, so no IsReplay handling applies.
Tier names/thresholds/multipliers TO CONFIRM at Phase 5; D-3 deferred
(identityKeyType defaults PHONE).

### Builder note (Customer)

The entity `Customer` collides with the namespace `Anaya.Customer`
(CS0118) — qualified as `Domain.Customer` everywhere outside the Domain
project, including in tests (the Tests agent hit it in 4 files). Same
lesson as Warehouse and POS.

## Finance (5012) — built and verified 2026-12-04

Domain 9 entities; Application 32 commands + 17 queries, 47 validators
(the two MarkOverdue sweeps have none by design); Infrastructure
DbContext + EfRepository + 9 repos; Api 8 controllers, 30 paths, 49
operations, port 5012; Tests 302 (288 unit + 14 DB-gated,
FINANCE_TEST_CONNECTION). No consumers by design — the money legs arrive
through this API; the three likely consumers (InvoiceMatched → payable,
OrderConfirmed → receivable, PosSaleCompleted → sale leg) need the chart
of accounts, structure only until the Phase 6 freeze (D-4 deferred).
Verified here: all 5 projects build 0 warnings 0 errors; whole solution
builds 0 errors (only 4 NU1900 offline-NuGet warnings, on Pricing, not
code); Api smoke-tested live (/health 200, /health/ready 503 without a
DB, Swagger 200, anonymous 401s, 30 paths / 49 ops; server killed by
real PID, port confirmed free). sql/12_finance.sql bundled in the
template (11 tables) + sql/README.md. FINANCE_EXIT_CHECK.md written
(GL → journal → post → payable → payments → settlement → reconcile;
unbalanced-post 400, overpayment 400, posted-entry edit/delete 400;
replay 200, duplicate number 409). Only CreateJournalEntry carries an
idempotency key. Settlement completion is a recorded decision, not a
computed proof (DDL gives settlements no line items). Payment-cap race:
read-then-write, two concurrent payments could both pass the cap — the
DDL carries no guard. First Tests attempt ended after only the scaffold
(7 facts) and was re-dispatched fresh against the landed surface; the
re-run delivered all 302 tests.

### Verification correction (Finance)

The Infra agent flagged Finance's Domain-local `IAuditable` /
`IHasTenant` / `IHasCreatedAt` as a deviation from the kernel pattern.
Checked: the Shared Kernel carries NO audit interfaces at all, and
every service's Domain defines them identically (Catalog, Customer,
Finance, Identity, Inventory, Orders, Pos, Pricing, Procurement,
Production, Returns, Warehouse). Finance follows the established
pattern — the flag was a false alarm, nothing to fix. Recorded here so
nobody "fixes" it later.

## GST (5013) — built and verified 2026-12-04

Domain 6 entities; Application 17 commands + 12 queries, 29 validators;
Infrastructure DbContext + EfRepository + 6 repos; Api 6 controllers,
20 paths, 29 operations, port 5013; Tests 186 (173 unit + 13 DB-gated,
GST_TEST_CONNECTION). No consumers by design — the tax legs arrive
through this API; the likely consumers (PosSaleCompleted/OrderConfirmed
→ ledger entry, Finance JournalEntryPosted → reconciliation input) need
the tax-computation rules the DDL does not carry (no rate table, no
HSN-rate mapping, no place-of-supply rule). Verified here: all 5 projects
build 0 warnings 0 errors; whole solution builds 0 errors (only 4 NU1900
offline-NuGet warnings, on Pricing, not code); Api smoke-tested live
(/health 200, /health/ready 503 without a DB, Swagger 200, anonymous
401s, 20 paths / 29 ops; server killed by real PID, port confirmed free).
sql/13_gst.sql bundled in the template (8 tables) + sql/README.md.
GST_EXIT_CHECK.md written (filing → file → e-invoice → e-way bill →
ledger → ITC → reconciliation → difference → resolve; over-ledger claim
400, FILED edit/delete 400, cancel-again 400). No idempotency keys in
this service (DDL has none), so no replay path; duplicates are 409s.
ITC cap: cumulative CLAIMED + new ≤ ledger-stated, reversed claim frees
its amount; read-then-write race, same class as Finance's payment-cap
race. Reconciliation is a recorded decision, not a computed proof.

### Verification corrections (GST)

- The GST Domain + Application projects were missing from Anaya.sln —
  the D+A agent did not add them and the Infra agent wrongly reported
  they had. Rio added both and re-verified the whole solution builds
  0 errors. (The Tests agent caught it; the Infra agent's claim was
  wrong.) Lesson: verify sln membership in the verification pass, do not
  trust the track report.
- The Infra agent's report said 11 events and the Tests agent's said 18
  Api paths — both wrong, verified on disk: 13 events, 20 paths / 29 ops.

## Planning (5014) — built and verified 2026-12-04

Domain 6 entities; Application 23 commands + 12 queries, 35 validators;
Infrastructure DbContext + EfRepository + 6 repos; Api 6 controllers,
20 paths, 35 operations, port 5014; Tests 201 (187 unit + 14 DB-gated,
PLANNING_TEST_CONNECTION). No consumers by design — actual quantities
arrive through this API via record-actual; the likely consumer
(PosSaleCompleted → record/accumulate actuals) needs the
actuals-aggregation rule the DDL does not carry. Verified here: all 5
projects build 0 warnings 0 errors; whole solution builds 0 errors
(only 4 NU1900 offline-NuGet warnings, on Pricing, not code); Api
smoke-tested live (/health 200, /health/ready 503 without a DB, Swagger
200, anonymous 401s, 20 paths / 35 ops; server killed by real PID, port
confirmed free). sql/14_planning.sql bundled in the template (8 tables)
+ sql/README.md. PLANNING_EXIT_CHECK.md written (plan → approve →
forecast → record actual → evaluate → suggestion → approve →
mark-ordered → OTB → assortment → delist → relist; K47 worked example
WAPE 25 / Bias 25 on forecast 120 / actual 96). No idempotency keys in
this service (DDL has none), so no replay path; duplicates are 409s.
No forecasting model, no replenishment algorithm, no WAPE/Bias
computation invented — the caller states quantities and computes
WAPE/Bias; this service records them. A suggestion never orders stock
by itself. OTB is a planning figure only (no cap). D+A registered its
own projects in the solution this time (the GST lesson landed); both
tracks confirmed all 4 Planning src projects listed.

### Verification note (Planning)

The Tests agent's report said "35 routes" for the Api surface — that
counts operations, not paths; verified on disk: 20 paths / 35 operations.

## Exceptions (5015) — built and verified 2026-12-04

Domain 6 entities; Application 17 commands + 12 queries, 29 validators;
Infrastructure DbContext + EfRepository + 6 repos; Api 6 controllers,
23 paths, 29 operations, port 5015; Tests 183 (169 unit + 14 DB-gated,
EXCEPTIONS_TEST_CONNECTION). No consumers by design — anomalies arrive
through this API from whatever detector raises them; a consumer would
need the detection rule itself and the DDL carries no rule definitions.
Verified here: all 5 projects build 0 warnings 0 errors; whole solution
builds 0 errors (only 4 NU1900 offline-NuGet warnings, on Pricing, not
code); Api smoke-tested live (/health 200, /health/ready 503 without a
DB, Swagger 200, anonymous 401s, 23 paths / 29 ops; server killed by
real PID, port confirmed free). sql/15_exceptions.sql bundled in the
template (8 tables) + sql/README.md. EXCEPTIONS_EXIT_CHECK.md written
(anomaly → investigate → resolve → case → assign → note → recommendation
→ approve → mark-executed → audit; approve-after-reject 400,
mark-executed-from-PENDING 400, close-from-OPEN 400). No idempotency
keys in this service (DDL has none), so no replay path; duplicates
(case number) are 409s. Human approval is the core rule: a recommendation
is a proposal only, approval writes the AiApproval row in the same unit
of work, approval does NOT apply the recommendation, EXECUTED is
recorded by the system that created the follow-on document. Babi's
decision (2026-12-04, superseded 2026-12-20): the AI layer is planned
later as home-grown frugal SLMs with C# agents (no Python — see Slice 13
notes); it plugs in here as the caller.

### Docker-compose fix (Exceptions Infra track, verified by Rio)

The `gst-api`, `planning-api` and `exceptions-api` blocks had been placed
*after* the `volumes:` header in docker/docker-compose.yml, so they
parsed as volume definitions, not services — `docker compose up -d
gst-api` / `planning-api` / `exceptions-api` would have failed with
"no such service". All three blocks now sit under `services:` (19
services total; volumes only pgdata, pgdata-identity, kcdata), verified
by YAML parse. The GST and Planning agents' earlier "YAML parse-verified"
claims evidently only checked that the file parses, not that their
service was under `services:`. Lesson: verify compose structure by
parsing and checking membership under `services:`, not by parse alone.
Recorded in EXCEPTIONS_EXIT_CHECK.md §5; the GST/Planning exit checks'
compose instructions now work as written.

## Reporting (5016) — built and verified 2026-12-04

MongoDB, not PostgreSQL: database `anaya_reporting`, 8 collections
(kpi_definitions + report_definitions seeded from D8, kpi_values,
report_snapshots, dashboards, dashlets, outbox_events, inbox_events).
Domain document classes; Application 8 commands + 11 queries, 19
validators; 12 consumers (18 event types, 18 workers); Infrastructure
Mongo repositories + relay; Api 6 controllers, 15 paths, 19 operations,
port 5016; Tests 137 (124 unit + 13 DB-gated, REPORTING_TEST_CONNECTION).
Verified here: all 5 projects build 0 warnings 0 errors; whole solution
builds 0 errors (only 4 NU1900 offline-NuGet warnings, on Pricing, not
code); Api smoke-tested live (/health 200, /health/ready 503 without
Mongo, Swagger 200, anonymous 401s, 15 paths / 19 ops; server killed by
real PID, port confirmed free). docker-compose has mongodb (mongo:8,
volume mongodbdata, 27017 localhost-only) + reporting-api, verified by
YAML parse AND membership under `services:` (21 services total).
REPORTING_EXIT_CHECK.md written (seed 52+24 → POS sale through the
consumer → K01 330 → recompute R01 → dashboard → dashlet →
with-dashlets). No SQL file for this service (MongoDB). Design spec:
REPORTING_DESIGN_SPEC.md; D8 extract: REPORTING_D8_EXTRACT.md (full
columns). No idempotency keys, no replay path; duplicates are 409s.
No new KPI formula invented; D8's formulas are the definitions.

### Verification corrections (Reporting)

- The first seed left KPI Owner/Priority, report Purpose and the real
  KPI Definition text null — the D+A agent said the extract did not carry
  those columns. The D8 workbook DOES carry them (my working extract had
  dropped the columns), so the seed was regenerated from the workbook
  with all columns, the seeder now passes Owner/Priority/Purpose, the
  doc comments were fixed, and all 5 projects rebuilt 0/0. The extract
  file was regenerated with full columns too.
- The design spec's §3 shorthand event names (GoodsReceived,
  InvoiceMatched, InvoiceMismatch) corrected to the real contract record
  names (ProcurementGoodsReceived, ProcurementInvoiceMatched,
  ProcurementInvoiceMismatch) — queues and routing keys use the real names.
- Known gaps recorded in the exit check, not hidden: K27/K36/K42 not fed
  (sale event lacks discount/tender/customer); K11/K13/K15 values null
  (stock event lacks unit cost/on-hand/available); K22–K26 not cut by
  supplier (Procurement events lack supplier id); K13 null in practice
  (K09 rows per-store, not per-SKU); K47 collision (evaluation replace
  wipes the sale-written actualQty on the same key; value still WAPE);
  voids reverse into the void's period (no sale date in the event).

## Integration (5017) — 2026-12-04

- Built + verified: Domain 6 entities (all IAuditable), Application 25 commands + 12
  queries + 37 validators, Infrastructure (DbContext 8 tables, EfRepository + 6 repos,
  EfInboxStore, OutboxWriter + relay on "anaya.events"), Api 6 controllers, 25 /api
  paths + /health = 26 paths, 37 ops + health = 38, port 5017, integration.read/write.
  Tests 206 (192 unit + 14 DB-gated, INTEGRATION_TEST_CONNECTION). Events: 11 new
  (ExternalSystemRegistered, WebhookRegistered, WebhookDeliveryRecorded/Delivered/Failed,
  ImportJobStarted/Completed/Failed, ExportJobStarted/Completed/Failed) — 128 total
  in Events.cs. No consumers by design; no idempotency keys (DDL none).
- Placeholder rule (Babi 2026-12-04): no live vendor calls. Deliveries recorded via
  API, never re-sent (retry = new row); jobs tracked, not run; config values never
  parsed, secrets as vault references only. IWebhookDispatcher is the swappable seam;
  the log-only default (Infrastructure/Services/LogOnlyWebhookDispatcher.cs) logs the
  would-be dispatch and reports Delivered:false, StatusCode:0 — no HTTP call. No
  handler calls it yet; the dispatcher worker does not exist yet.
- Verified by Rio: all 5 projects 0/0, whole solution 0 errors (only 4 NU1900
  offline-NuGet warnings on Pricing). Live smoke: /health 200, /health/ready 503
  without DB, Swagger 200, anonymous 401. Swagger path list dumped: 26 paths = 25
  /api + /health (the Infra agent's 25/37 was the /api-only count — both correct).
  Compose: integration-api under services:, 22 services, volumes only pgdata,
  pgdata-identity, kcdata, mongodbdata.
- INTEGRATION_EXIT_CHECK.md written (register → config → webhook → record delivery →
  mark delivered → import → export; outbox table; delete guards; no-consumer and
  no-idempotency positions stated). sql/16_integration.sql bundled (md5-identical to
  framework); sql/README.md updated (17 files, sixteen exit checks needing SQL).
- Smoke-test trap, same as before: killing the server by a ps-found PID in the same
  exec that started it can SIGTERM the exec shell itself — the server stays up. Kill
  by direct PID in a separate exec and re-check the port.

## Gateway (5000) — 2026-12-04 — LAST SERVICE, BACKEND COMPLETE

- Built + verified: one project only, `src/Services/Gateway/Anaya.Gateway/` (net8.0),
  YARP reverse proxy, single entry point for all 17 services. No database, no SQL,
  no layers, no events, no consumers. Tests 48 (14 Facts + 34 InlineData cases,
  all unit, 0 DB-gated) in `tests/Anaya.Gateway.Tests/`.
- **Package correction:** the brief said `Microsoft.ReverseProxy` 2.x — that package
  ID only ever existed as 1.0.0-previews (2.x nupkgs 404). The released package is
  **`Yarp.ReverseProxy` 2.3.0**, restored from nuget.org; same on Babi's machine.
- Routes: **19 routes, 17 clusters** — one prefix per service, prefix stripped so
  downstream sees its own routes unchanged (e.g. `/catalog/api/brands` →
  `http://catalog-api:5002/api/brands`). Cluster addresses are compose DNS names,
  never localhost. All 17 ports verified against each service's own launchSettings
  + Dockerfile, 5001–5017, no mismatch.
- Two anonymous Identity routes, listed FIRST in config order (otherwise the
  authenticated `/identity/{**catch-all}` would swallow them): `POST
  /identity/api/auth/*` (login/refresh/logout) and `POST /identity/api/tenants`
  (tenant self-registration). All other 17 prefixes require `AuthorizationPolicy:
  AuthenticatedUser`. **No fallback authorization policy** (unlike the services) —
  a fallback would challenge the anonymous routes too. Authorization header
  forwarded downstream unchanged; the gateway never checks `perm` claims — each
  service enforces its own.
- Verified by Rio: gateway project 0/0, tests 0/0, whole solution 0 errors (only 4
  NU1900 offline-NuGet warnings on Pricing). Live smoke: /health 200, /health/ready
  200, anonymous GET /catalog/api/brands → 401, anonymous POST
  /identity/api/auth/login → 502 (route matched as anonymous, forward attempted to
  identity-api:5001 which does not run here — proves the anonymous exception works),
  unknown path → 404, root → 404. Compose: 24 services (22 + gateway + pricing-api),
  both under `services:`, volumes unchanged.
- Compose change: `pricing-api` NEWLY ADDED (Pricing previously had no compose
  service, ran from host) so the /pricing route resolves inside the docker network.
  Unproven: pricing-api starting clean in docker — Babi should confirm
  `docker compose up -d pricing-api` then `GET http://localhost:5003/health` → 200
  before relying on /pricing. Authenticated forwarding to a live downstream also
  unproven here (no downstream runs in this VM) — GATEWAY_ROUTES.md carries the
  proof steps (sign in through the gateway, then GET /catalog/api/brands with the
  token). GATEWAY_ROUTES.md at template root: prefix table, auth rule, client
  example, known limits.

## Inventory integration pass L1–L5 — built 2026-12-19

- Five new Inventory consumers + workers (PosSaleCompleted/Voided,
  OrderConfirmed/Cancelled/FulfilmentDispatched), mirroring the GRN
  worker: exchange `anaya.events`, queues `inventory.<event-kebab>`,
  tenant override from the event, ack on success, nack/requeue on
  failure, inbox-idempotent. Adopted decisions (spec recommendations,
  reversible): L1/L2 direct PostOut/PostIn per line, no POS reservation;
  §4(a) confirm requires a fulfilling store, `OrderConfirmed.StoreId`
  Guid? → Guid; `OrderCancelled.WasConfirmed` (draft cancel = no-op,
  confirmed-but-missing reservation = failure); L5 partial consume —
  `StockReservation.Qty` original, new `QtyConsumed`/`RemainingQty`,
  release/expire lift remaining only, `ConsumeReservationCommand`
  optional Qty (API `?qty=`), DTO exposes QtyConsumed/RemainingQty.
- DDL: `stock_reservations.qty_consumed numeric(18,4) NOT NULL DEFAULT 0
  CHECK (0 <= qty_consumed <= qty)` in `sql/06_inventory.sql` + the
  identical anaya-complete copy; ALTER for existing DBs in
  INVENTORY_EXIT_CHECK §2f. EF maps qty_consumed, ignores RemainingQty.
- Orders test seeds now carry a fulfilling store by default; API/DB test
  payloads that confirm pass a storeId; Reporting's OrderConfirmed
  construction updated. Two pre-existing broken Inventory handler-test
  assertions fixed (release outbox count, expire DTO-snapshot status) —
  found by executing them, both unrelated to this change.
- Verified here: full `Anaya.sln` Release 0 errors (4 NU1900 offline
  warnings on Pricing only); touched projects 0/0. `dotnet test` cannot
  run in this VM; new/changed tests executed via reflection console
  harness 24/24. Live RabbitMQ/Postgres proof owed: INVENTORY_EXIT_CHECK
  §2f. Known limit: permanently-failing events hot-loop on requeue (no
  DLQ/backoff in the worker pattern); stale pre-change outbox payloads
  must be drained first.

## Inventory integration pass L6–L10 + stored refund cap — built 2026-12-19

- Slice 2 part A (Babi: "move on"). Five new Inventory consumers + workers
  (ReturnReceived/Restocked/Disposed/Exchanged/Refunded), mirroring L1–L5
  exactly: queues `inventory.return-*`, routing key = event name, tenant
  override from the event, inbox-idempotent, handler-owns-transaction,
  ack/nack, no generic base. L6 PostIn (RETURN/ReturnId) then quarantine
  in one transaction (the §7.1 sold-through trap); L7 releases restocked
  AND disposes disposed (mixed 7/3, one OUT row QUARANTINE_DISPOSAL);
  L8 disposes; L9 = L7 disposition + PostOut replacement
  (EXCHANGE/ReturnId), replacement availability judged after the restock
  release; L10 = L7 disposition only, Finance untouched. Duplicate SKUs
  aggregated, all validated before any movement. Dispose writes its
  single ledger OUT — no double-post. `StockBalanceRepository` lookups
  check tracked rows first (L6 quarantines on a balance PostIn just
  created in the same transaction; an EF query alone would miss it).
- Contract changes (Shared Contracts Events.cs): every Returns event's
  `StoreId` Guid? → Guid (required at receipt, §7.2(a) — CreateReturn
  refuses missing/empty; entity/column stay nullable for pre-rule rows,
  outcome on a legacy store-less return refused); `Lines` added to
  `ReturnExchanged`/`ReturnRefunded` (§7 option (i)) with the
  fully-accounted guard in CreateExchange/ProcessRefund exactly as
  MarkRestocked. Reporting's ReturnsHandler updated for non-nullable
  store. Stale pre-change Returns outbox payloads (empty store, no
  lines) fail and requeue in L6–L10 — drain before first run.
- Refund cap on stored ReturnedValue (D-A9): `return_lines.returned_value
  numeric(18,2) NOT NULL DEFAULT 0 CHECK (>= 0)` in `sql/10_returns.sql`
  + the identical anaya-complete copy; ALTER for existing DBs in
  RETURNS_EXIT_CHECK §5. Snapshot supplied per line at receipt
  (`AddReturnLineRequest.ReturnedValue`, optional on the wire, default
  0); cap = stored line total, cumulative across non-FAILED refunds.
  `CreateRefundRequest.ReturnedValue` retired (stale field ignored by
  JSON binding). `ReturnLineResponse` now exposes `returnedValue`.
- Tests: +11 Inventory handler tests (sold-through quarantine trap,
  never-stocked + duplicate aggregation, empty store, mixed 7/3,
  over-quarantine failure, dispose, exchange disposition+replacement,
  same-SKU replacement, unavailable replacement, refund disposition,
  no-lines failure), +4 Returns handler (missing store, stored-snapshot
  cap, unaccounted exchange/refund), +3 Returns domain; existing
  exchange/refund/API/DB flows updated to account lines and carry
  store + stored value.
- Verified here: full `Anaya.sln` Release build 0 warnings 0 errors.
  `dotnet test` cannot run in this VM; Inventory/Returns/Reporting unit
  tests executed via reflection console harness: 470 pass, 14 fail —
  all new/changed tests pass; the 14 failures are pre-existing in
  untouched areas (Inventory transfer/allocation/adjustment/cycle-count/
  expire/ATP assertions, Returns validator CustomerId + ListReturns,
  Reporting forecast). Live RabbitMQ/Postgres proof owed:
  INVENTORY_EXIT_CHECK §2g, RETURNS_EXIT_CHECK §7. L11–L13, POS
  RETURNED consumer and reconciliation untouched (other implementers).

## Inventory integration pass L11–L13 — built 2026-12-19

- Slice 2 part B (Babi: "move on"). Three new Inventory consumers +
  workers mirroring L1–L10 exactly (queues
  `inventory.procurement-supplier-return-completed`,
  `inventory.warehouse-stock-transfer-dispatched`,
  `inventory.warehouse-stock-transfer-received`; routing key = event
  name, tenant override from the event, inbox-idempotent,
  handler-owns-transaction, ack/nack, no generic base). L11 PostOut
  (SUPPLIER_RETURN/SupplierReturnId) from the GRN store; L12 PostOut per
  aggregated SKU from FromStoreId; L13 PostIn per aggregated SKU of
  QtyReceived into ToStoreId — document type TRANSFER, document id
  TransferId, movement TRANSFER_OUT/TRANSFER_IN. Short receipt leaves the
  difference in neither store; no Inventory in-transit balance invented
  (later story), gap explicit in the exit checks. All lines validated
  before any movement; no-lines/empty-store payloads fail and nack,
  never skip. Zero-received lines post nothing.
- Contract changes (Shared Contracts Events.cs):
  `ProcurementSupplierReturnCompleted` gains non-nullable `StoreId`
  (copied from the GRN onto `supplier_returns.store_id uuid NOT NULL` at
  create — both SQL copies; backfill ALTER in PROCUREMENT_EXIT_CHECK
  §2b; legacy store-less return refused at completion;
  `SupplierReturnResponse` exposes `storeId`);
  `WarehouseStockTransferDispatched`/`Received` gain `Lines`
  (SkuId/Qty, SkuId/QtyReceived) emitted from the transfer lines
  (dispatch pages past the 100-row ListAsync cap). Reporting consumes
  none of the three events (checked). Stale pre-change outbox payloads
  (empty store, no lines) fail and requeue — drain before first run.
- Cumulative supplier-return cap at source: APPROVED+COMPLETED
  (non-DRAFT) returns against the GRN/SKU + new qty ≤ GRN accepted qty,
  checked at create and at approve (DRAFTs don't count — no draft
  cancel/delete exists; two full-quantity drafts creatable, second
  approval rejected). Handler-enforced; concurrent approvals can race,
  Inventory's negative-stock guard is the backstop.
- Manual `TransferStock` fenced by documentation only (command/DTO/
  controller XML docs + INVENTORY §2c/§2h, WAREHOUSE §3b): direct
  adjustments only, no longer the transfer document's quantity leg. No
  code guard — the request carries no document reference to reject
  against. `StockPostingService.PostIn/PostOut` gained an optional
  movement-type override for TRANSFER_IN/TRANSFER_OUT, which also fixed
  manual TransferStock writing OUT/IN against its documented convention
  and its idempotency-replay lookup (which searched for a TRANSFER_IN
  row that was never written). CompleteAllocation's IN row still writes
  plain IN against its TRANSFER_IN doc — pre-existing, untouched.
- Tests: +9 Inventory handler (L11 post-out/redelivery/insufficient/
  no-store, L12+L13 full move + redelivery, short receipt 10→8,
  duplicate-SKU aggregation both legs, validate-all failure, no-lines
  failure), +3 Procurement handler (cap at create after approval, cap
  at second approval, partial quantities), +1 Procurement domain (empty
  store), Warehouse dispatch/receive payload line assertions extended.
  Five broken assertions in the exact tests touched were corrected
  (seed GRN/stock rows polluting outbox/ledger emptiness checks).
- Verified here: full `Anaya.sln` Release build 0 warnings 0 errors.
  `dotnet test` cannot run in this VM; Inventory/Procurement/Warehouse
  unit tests executed via reflection console harness: 604 pass, 19 fail,
  48 skip (DB-gated + API-fixture tests the harness cannot construct) —
  all new/changed tests pass; the 19 failures are pre-existing in
  untouched areas (Inventory expire/allocation/quarantine/dispose/
  adjustment/cycle-count/ATP, Procurement invoice-match, Warehouse
  validator property names). Live RabbitMQ/Postgres proof owed:
  INVENTORY_EXIT_CHECK §2h, PROCUREMENT_EXIT_CHECK §2b,
  WAREHOUSE_EXIT_CHECK §3b. POS RETURNED consumer and reconciliation
  untouched (part C).

## Slice 2 part C — POS RETURNED consumer + leg reconciliation — built 2026-12-19

- Slice 2 final part (Babi: "move on"). POS's first consumer:
  `ReturnReceivedHandler` + worker mirroring the Inventory consumers
  exactly (queue `pos.return-received`, routing key = event name, tenant
  override from the event, inbox-idempotent `ReturnReceived:{ReturnId}`,
  handler-owns-transaction, ack/nack, no generic base). POS already had
  the inbox table/store/DI — no DDL needed there. Only
  `SourceType = POS_SALE` is POS's; ORDER/other sources ack as a no-op
  (inbox kept). Sale COMPLETED → RETURNED (further partial returns stay
  RETURNED; `Sale.MarkReturned`), per-line returned quantity accumulates
  in new `sale_lines.qty_returned numeric(18,4) NOT NULL DEFAULT 0
  CHECK (0 <= qty_returned <= qty)` (both SQL copies; ALTER for existing
  DBs in POS_EXIT_CHECK §6; EF mapping + check constraint;
  `SaleLineResponse.qtyReturned`). Duplicate SKUs aggregate; a SKU on
  several sale lines allocates across them in line order; sale lines page
  past the 100-row repository cap.
- Repeat-return guard decision: Returns does NOT guard against the
  source sale (verified at CreateReturnCommand — SourceId is a
  cross-service reference it never reads, and no cumulative-return check
  exists there), so the cap is enforced in the POS consumer as the
  backstop: cumulative returned per SKU beyond sold, a SKU never sold, a
  DRAFT/VOIDED sale, or an unknown sale all fail and nack/requeue,
  mutating nothing (validate-all-before-mutate). GAP recorded, not
  silently scoped-in: a Returns-side guard at receipt (cumulative
  returns vs source document) still does not exist — it needs a
  cross-service read pattern the platform does not have yet; until then
  an over-return is created in Returns, its Inventory stock leg may post,
  and the POS leg requeues visibly. Fix belongs with the cross-service
  read / S-E5.8 return-policy work.
- Leg reconciliation (S-E1.9) in Inventory: on-demand
  `GET /api/reconciliation/stock` (inventory.read, optional store/SKU
  scope; MediatR query + validator, thin controller). Per (SKU, store):
  physical vs ledger projection, reserved vs ACTIVE reservations
  remaining, allocated vs APPROVED allocations, negative available,
  missing balance, unresolvable adjustment; break rows carry both sides,
  empty = clean. ADJUSTMENT sign recovery: ledger qty is
  Math.Abs(delta), so direction is recovered exactly from the
  Inventory-owned source document (StockAdjustment.QtyDelta /
  cycle-count counted−system variance, absolute quantities must agree)
  else UNRESOLVED_ADJUSTMENT — never silently clean. Boundary stated in
  code + INVENTORY_EXIT_CHECK §2i: quarantined qty reported, not
  reconciled against open returns (Returns-owned); sales↔stock POS-side;
  in-transit = L12/L13 ledger pair. No scheduler pattern exists in
  Inventory and Exceptions has no consumer (Inventory has no
  cross-service client pattern), so scheduled runs + automatic
  Exceptions casing are deferred to S-E12.6 — breaks return in the
  response. In-memory paging over the tenant's rows; set-based SQL is
  the S-E12.6 shape.
- Tests: +9 POS handler (mark RETURNED + line qty, second partial
  accumulates, redelivery no double-count, over-return fails mutating
  nothing, SKU never sold, ORDER no-op, voided-sale failure, unknown
  sale, multi-line allocation), +3 POS domain (MarkReturned
  completed/stays, draft+voided fail, RecordReturn cap), +8 Inventory
  handler (clean zero breaks, seeded ledger-without-balance break,
  balance-without-ledger break, reserved-bucket drift, signed adjustment
  recovered clean, cycle-count variance recovered clean, unresolvable
  adjustment reported, ledger-only missing balance). Exit-check test
  counts updated (POS 217, Inventory 219).
- Verified here: full `Anaya.sln` Release build 0 warnings 0 errors.
  `dotnet test` cannot run in this VM; POS + Inventory unit tests
  executed via reflection console harness: POS 189 pass / 8 fail,
  Inventory 196 pass / 8 fail (API-fixture + DB-gated not run by the
  harness) — all 20 new tests pass; the 16 failures are pre-existing in
  untouched areas (POS close-day expected-cash, validator property
  names; Inventory expire/allocation/quarantine/dispose/adjustment/
  cycle-count/ATP — same set parts A/B reported). Live RabbitMQ/Postgres
  proof owed: POS_EXIT_CHECK §6, INVENTORY_EXIT_CHECK §2i. Slice 2 is
  complete in code; next is Slice 3 (POS integrity core + FE
  foundation). No GitHub push (per instruction).

## Slice 3 — POS integrity core + FE foundation — built 2026-12-19

Stories: S-E2.1, S-E2.2, S-E2.11, S-E2.12, S-E5.1, S-E5.2 (backend core),
S-E11.1 (frontend foundation subset), S-E12.3 (CI start only). Price
authority (S-E2.3) and tax authority (S-E2.4) are Slice 6 per the backlog
plan — not claimed here.

- **Actor from JWT (S-E2.1):** `OpenedBy`/`VoidedBy`/`ApprovedBy`/
  `ResolvedBy` removed from POS request bodies; handlers take a `PosActor`
  built only from claims (`sub`, repeated `perm`, repeated `store_id`).
  Approver step-up: manager's own access token in
  `X-Approver-Authorization` header, validated (signature/issuer/audience/
  lifetime/tenant) by `ApproverTokenValidator`; approver must differ from
  actor, hold the approve permission, and be store-scoped. No PIN/password
  stored. `CreatedBy`/`UpdatedBy` stamped from actor via `IActorProvider`
  in `PosDbContext` (workers leave them null, never forged).
- **Granular permissions (S-E2.2):** 15 new `pos.*` codes; catalog 38→53.
  Cashier seed = sell/open/sync-write + reads (no void/close/resolve).
  Legacy `pos.write` implies only `pos.sell`/`pos.day.open`/
  `pos.sync.write` (reversible compat). Append-only `pos_audit_log`
  (DAY_OPENED/REOPENED/CLOSED/CLOSE_OVERRIDE, SALE_VOIDED,
  SYNC_CONFLICT_RESOLVED) + `GET /api/audit-log` (`pos.audit.read`,
  store-scoped). Discount/refund/drawer/reprint codes seeded; workflows
  are Slice 6.
- **Store scope (S-E2.11):** sale store/till must equal session's; actor
  must hold `pos.store.unrestricted` (Owner/Manager) or a `store_id`
  claim from Identity `UserStore` assignments; fail closed otherwise.
  Store price-list/assortment selection deferred (device provisioning
  S-E3.1 is Slice 4).
- **Concurrency + aggregates (S-E2.12):** `version` is an EF concurrency
  token on POS auditable aggregates; `DbUpdateConcurrencyException` maps
  to 409 via mediator behavior. Payment coverage and expected cash use
  set-based aggregates (no 100-row page-and-sum; >100 payments complete).
- **Business date (S-E5.1):** server-set `business_date` from
  `Pos:BusinessTimeZone`/`Pos:BusinessDayCutoff` (default Asia/Kolkata /
  00:00, reversible config). Partial unique index = one OPEN session per
  till, DB-enforced. Same-day re-open needs reason + `pos.day.reopen`
  approver, recorded. Stale OPEN session from an earlier business date
  blocks opening with an explicit message.
- **Close guards (S-E5.2):** drafts / unsynced offline queue / open sync
  conflicts block close (409 with counts) or need force-close reason +
  `pos.day.close.override` approver; both actors audited. Completion only
  in an OPEN session. Held sales don't exist yet (S-E5.4, Slice 6).
- **Identity:** tokens now carry `name` + repeated `store_id` claims
  (login + refresh). Existing tenants need the 15 codes seeded/mapped and
  users must re-login — see POS_EXIT_CHECK §8a.
- **Frontend foundation (S-E11.1 subset):** `lib/session.ts` claims
  decoding, permission checks mirroring backend, role landing
  (cashier→till), permission-gated nav, claims-driven shell (real
  name/role/store count; demo identity only with no session, labelled),
  live/demo discrimination (`kind`: demo only when unreachable; 401→login,
  403/5xx→honest error, never demo), POS client contract updated (no
  actor GUIDs; approver token header for void + force-close UI).
  NOT done: grid/form/queue primitives, component catalogue, E2E harness,
  switch-store, full route gating beyond nav/landing, logout wiring.
  S-E11.1 is therefore partial, not complete.
- **CI start (S-E12.3):** `.github/workflows/ci.yml` in anaya-complete —
  backend Release build gate, POS schema applies to fresh Postgres 16,
  frontend tsc/test/lint/build gates; `dotnet test` step
  continue-on-error until the ~16 pre-existing failures are cleared.
  No Mongo/RabbitMQ/contract tests yet. Workflow paths assume repo root
  mirrors anaya-complete (backend/ synced from template at check-in).
- **Implementation compromise, stated:** new handler dependencies
  (audit repo, session repo, queue/conflict repos) are optional
  constructor parameters to avoid breaking existing constructions;
  production DI registers all of them. A manually constructed handler
  without the audit repo would skip audit writing.
- **Tests:** +9 POS Slice 3 facts (`Slice3IntegrityTests`), Identity
  catalog/token tests updated, POS handler/API/validator tests updated to
  the actor contract, +6 frontend session tests. Verified here: full
  `Anaya.sln` Release build 0 warnings 0 errors; POS+Identity reflection
  harness 241 pass / 12 fail / 25 skip — all 12 failures are the known
  pre-existing set (POS close-day expected-cash 5530 vs 5630, 7 POS + 4
  Identity validator property-name); frontend tsc clean, vitest 150/150,
  lint clean, `next build` green. Live Postgres/Keycloak/RabbitMQ/Gateway
  proof owed: POS_EXIT_CHECK §8b. No GitHub push (per instruction).

## Slice 4 — master sync + device provisioning — built 2026-12-19

Stories: S-E3.1–S-E3.5, S-E2.13, S-E2.11 remainder (store price-list /
assortment selection). Not pushed; live proof owed (POS_EXIT_CHECK §9,
CATALOG_EXIT_CHECK Slice 4). `.github/workflows/ci.yml` remains unpushed
from Slice 3 (GitHub App lacks workflow permission — do not retry).

- **Ownership decision (adopted, reversible):** device registry + master
  pack live in POS (5008), not Identity — day-open/sale enforcement and
  fleet health are POS-local; till_id still references identity.registers.
  Catalog/Pricing remain master owners; POS holds a projection + feed.
- **S-E3.1 devices:** `enrolled_devices` (TILL bound store+register,
  HANDHELD bound store), PENDING→ACTIVE via one-time enrolment code
  (72h default, SHA-256 hash only, burned on use) → device credential
  (shown once, hash only, `X-Device-Credential` + `X-Tenant-Id`);
  revoke/reissue; capability/peripheral JSON profile (web-standards
  abstraction, no vendor SDK); heartbeat (version, queue depth/age/value,
  printer). ACTIVE+store+till enforced at day-open AND sale create.
  Permissions `pos.device.read/manage` (catalog 53→55; existing tenants
  need seeding). One live device per till (partial unique index).
- **S-E3.2 pack protocol:** `master_pack_items` projection (scopes ALL /
  STORE:{id} / PRICELIST:{id}) + append-only `master_changes` feed with
  DB-identity monotonic `pack_version` + `device_sync_acks` history.
  Snapshot = projection + checkpoint; delta = changes since acked
  version (capped, hasMore, forced flag); ack monotonic, cannot ack
  beyond latest; stale = un-acked changes + ack older than
  `Pos:SyncStaleHours` (24). Server wins for masters; charged price
  stands (unchanged). Effective-dating carried in payload/feed
  (price validFrom, tax effectiveFrom, promo startsAt).
  NOT built: customer + stock snapshot producers (entity types reserved;
  customer identity key not assumed) — S-E3.2 partial on that point.
- **S-E3.3 assortment:** `store_assortments` LISTED/DELISTED/BLOCKED/
  RECALLED (+reason required for block/recall); forced BLOCK/DELETE
  tombstones in feed; delisted excluded from fresh snapshot, recall
  tombstone retained; sale-line sellability enforced online (store with
  assortment rows sells only LISTED — adopted, reversible).
- **S-E2.11 remainder:** `store_price_list_assignments` (one per store) +
  device override; effective price list selects the pack price scope and
  is returned at enrol/snapshot; assignment change enters the feed.
- **S-E3.4 fleet:** `GET /api/devices/fleet` (online ≤5min heartbeat,
  sync lag, stale, queue depth/age/value heartbeat-reported, acked vs
  latest pack version, last closed day/Z, printer) + web fleet screen
  `/app/devices` (permission-gated nav, demo badge only when unreachable).
  Ageing alarms/escalation not built (S-E4.6/S-E12) — stale flag is the
  alarm surface for now.
- **S-E3.5 propagation:** master events enriched with full snapshots
  (optional trailing fields, back-compatible): SKU created/updated
  (incl. IsActive), category created/updated, UoM created/updated, tax
  slab created (new event), price changed (MRP/validity), promotion
  created (window/status). POS `MasterPropagationConsumerWorker`
  (queue pos.master-propagation, 9 routing keys, inbox idempotent)
  upserts pack + feed; deactivation = forced non-sellable tombstone.
  Catalog clears its SKU cache (Redis when configured) at source.
  NOT built: search-index + reporting propagation (no search index
  exists; Reporting consumers are their own story) — S-E3.5 partial.
- **S-E2.13 barcode:** `skus.plu_code` + partial unique indexes
  (tenant+barcode, tenant+PLU); duplicate barcode/PLU → 409 on create;
  `GET /catalog/api/skus/lookup?code=` exact indexed barcode→PLU→
  embedded→SKU-code; variable-measure EAN-13 parser (adopted defaults:
  prefix 21 weight grams, 22 price paise, check-digit validated);
  not-found 404 carries manager flow. Multiple barcodes per SKU remain
  S-E6.2. Till FE scan still uses search — wiring lookup into Sell is a
  follow-on (backend endpoint ready).
- **DDL:** 6 new POS tables appended to `sql/08_pos.sql`; PLU column +
  2 indexes appended to `sql/02_catalog.sql`; both copies updated
  (template + anaya-complete/db/sql, verified identical). Existing DBs
  run the appended blocks once.
- **Compromise, stated:** device/assortment/pack handler dependencies are
  optional constructor parameters (existing constructions keep compiling);
  production DI registers all — enforcement is unconditional in the
  running service, skippable only by manual construction in tests.
  Device endpoints are AllowAnonymous + credential (tenant header is not
  a secret); no rate limiting / mTLS / attestation yet.
- **Tests:** +5 POS facts (`Slice4DeviceSyncTests`), +4 Catalog facts
  (`BarcodeLookupTests`), Identity catalog count 53→55, +6 frontend
  tests. Verified here: full `Anaya.sln` Release 0 warnings 0 errors;
  reflection harness 9/9 new backend facts pass; frontend tsc clean,
  vitest 156/156, lint clean, `next build` green (incl. /app/devices).
  Not verified live: Postgres DDL/identity sequence, RabbitMQ
  propagation, device enrolment against running stack, Gateway routing,
  browser fleet screen against live POS.

## Slice 5 — offline-first PWA + ingestion (2026-12-19)

- **Ingestion protocol (S-E4.2):** `offline_ingestions` ledger, one row
  per (device, client document), payload + SHA-256 hash stored;
  `POST /pos/api/devices/{id}/ingestion/batch` (device credential),
  per-document atomic sale+lines+payments+ledger+conflicts+outbox,
  ack/reject with reason codes, duplicate same-payload → original
  outcome, different payload → DUPLICATE_MISMATCH + conflict, sequence
  reuse refused without a second ledger row, sequence gap/clock skew/
  late day → typed conflicts. Status/policy/admin-ledger endpoints.
- **Conflict execution (S-E4.3):** typed `sync_conflicts` with executed
  action/at; price/tax variance charged stands, blocked/unlisted/
  unknown SKU + oversell risk conflict, late sale unattached on business
  date (closed Z untouched); resolve executes ACCEPT_CHARGED_PRICE /
  ACCEPT_AS_LATE / REPOST_TO_SESSION / REVERSE_SALE (approver step-up,
  emits PosSaleVoided) / ACKNOWLEDGE. Exceptions' first consumer opens
  a human case per typed conflict (inbox-idempotent). HSN masters now
  propagate into the pack for offline tax. Close guard counts rejected
  ingestions. Fleet carries real ingestion figures.
- **Policy (S-E4.4, adopted defaults, config `Pos:Offline*`):** sale
  ₹100k, queued ₹500k/500 docs, pack warn 24h block 168h, return cap
  ₹5k, late window 72h, skew 15m. Permission `pos.offline.override`
  (catalog 56).
- **PWA/queue (S-E4.1/S-E4.5/S-E4.6):** manifest + hand-rolled service
  worker (no experimental useOffline) + /offline; IndexedDB queue
  (write-confirmed, quota alarms, legacy localStorage migrated once),
  master pack on device (snapshot/delta, ack after durable write),
  device identity bound documents, bounded-authority checks + override,
  sync badge in shell, export + manager-guarded FAILED clear, backoff,
  24h/72h escalation, offline RETURN (capped)/COUNT capture.
- **Demo (S-E5.13):** demo only with `ANAYA_DEMO=1`; unreachable =
  offline/error with queue visible; demo watermark + money-action
  acknowledgement; gateway 401 refresh-once then re-login.
- **DDL:** Slice 5 block appended to `sql/08_pos.sql`, both copies
  diff-identical. Existing DBs run it once; re-seed permissions.
- **Tests:** +10 POS facts (`Slice5IngestionTests`), +1 Exceptions
  fact, Identity count 56; frontend queue/pack/policy/ack tests
  (vitest 155). Verified here: full `Anaya.sln` Release 0/0; harness
  Slice5 10/10 + Exceptions 1/1 + Slice4 5/5 + Slice3 9/9; frontend
  tsc/lint clean, vitest green, `next build` green (manifest+offline).
  Pre-existing harness failures named, untouched: POS 14 (6 API-fixture
  ctor, 7 validator, 1 close expected-cash fake), Identity 7,
  Exceptions 6 — `dotnet test` still cannot run in this VM.
  Not verified live: Postgres DDL/EF translation, RabbitMQ HSN/conflict
  propagation, browser enrolment/PWA offline cold start/IndexedDB
  quota, gateway routing, Inventory oversell leg, demo/refresh live.

## Slice 6 — POS money authority + lifecycle/cash (built 2026-12-19, not checked in)

- **Price authority (S-E2.3):** online line-add resolves price from the
  store's effective price list in the master pack (version + explain
  snapshot on the line: `price_source/price_list_id/pack_version`,
  client claim recorded); ₹0.01 client price bills at master or the
  line fails loudly when no price/assignment exists. Manager override
  (`pos.price.override`, approver token + reason, audited) is the only
  way past. Offline ingestion unchanged in spirit: charged price
  stands, variance → conflict (Slice 5 rule intact).
- **Tax authority (S-E2.4):** GST from SKU HSN → HSN master in pack,
  fail-closed (no silent 0% anywhere: backend resolver, FE tax-rates,
  master-pack, offline add all block on unknown HSN). Tax-inclusive
  back-calculation (adopted default `Pos:PriceIncludesTax=true`),
  CGST/SGST vs IGST by place-of-supply config, cess, split stored per
  line. `pos.tax.override` manager path audited.
- **Discount/promo (S-E2.5/S-E2.6):** reason code required, cashier cap
  10% (config), manager override; bill discount prorated exactly;
  basket promotion from pack rule fields (percent/threshold/BOGO),
  code recorded per line, no stacking until S-E9.7 engine.
- **Invoice series (S-E2.7):** server serial per store+FY at completion
  (`INV/2026-27/000001`), draft placeholder burns nothing, uniqueness
  tenant+store+series+serial, gap report, offline block allocation.
- **Tender (S-E2.8/S-E2.9):** change cash-only (non-cash capped),
  electronic reference required + unique (spends once), capture-before-
  complete for electronic tenders, cash captures at completion,
  tender removal audited, CREDIT needs customer + due date. Voucher
  balance/credit-limit ledgers remain Customer/Finance (partial).
- **Void (S-E2.10):** line removal retained in `sale_line_voids` +
  audit; whole void refunds tenders + VOID_CASH_BACK drawer movement;
  post-close void blocked → return path.
- **Lifecycle (S-E5.3–S-E5.12):** cashier shift sign-on/off + blind
  handover + attribution (other cashier's open shift blocks selling);
  hold/recall with code, cross-till, expiry sweep, held list/value;
  drawer ledger (paid-in/out, petty, supplier, drop/pickup/safe, cash
  refund, exchange difference) with payout approval threshold;
  expected cash includes movements; blind denomination close, variance
  threshold + reason + manager; X live / Z sequential immutable
  snapshot + duplicate-marked reprint; structured receipt + reprint
  control; no-sale drawer open permission+audit, drawer-kick flag on
  cash completion; training mode excluded from stock/serial/X/Z;
  till F2 hold, split-tender guidance, lifecycle panel (shift/held/
  drawer), blind close screen (no expected prefill/preview).
- **Line handling (S-E2.14):** sell-UoM/pack multiplier (stock leg
  deducts base qty), serial capture, expiry block.
- **Permissions:** catalog 56 → 60 (`pos.price.override`,
  `pos.tax.override`, `pos.hold`, `pos.training`; cashier +hold/drawer).
  Re-seed + re-login.
- **DDL:** Slice 6 block appended to `sql/08_pos.sql`, both copies
  diff-identical. Existing DBs run it once.
- **Tests:** +9 POS facts (`Slice6MoneyTests`), Identity count 60,
  Slice 4 assortment test updated for money authority, close/domain
  tests updated for capture-at-complete + payout-negative expected.
  Verified here: full `Anaya.sln` Release 0 warnings/0 errors; harness
  Slice6 9/9, Slice5 10/10, Slice4 5/5, Slice3 9/9; full POS harness
  222 pass / 14 fail = exactly the pre-existing set (6 API-fixture
  ctor, 7 validator, 1 close expected-cash fake); frontend tsc clean,
  vitest 156/156, eslint clean, `next build` green. `dotnet test`
  still cannot run in this VM.
  Not verified live: Postgres DDL/EF translation (partial uniques,
  jsonb denominations/Z snapshot), pack propagation of price/HSN into
  a real till, gateway routing for lifecycle endpoints, printer/
  drawer hardware, multi-till invoice serial race (DB unique index is
  the backstop; handler retry not built).

## Slice 7 — handheld scanning (2026-12-19)

Stories S-E6.1–S-E6.9, S-E11.21, S-E11.23–S-E11.25 (partials noted).
Backend: Catalog barcode register (`sku_barcodes`, pack multiplier in
base units, tenant-unique active barcode) + GS1 parser/lookup; POS
handheld tasks + label queue + pack price-check; Inventory atomic
scan-deduct against ATP + COUNT/SCAN_DEDUCT consumers + blind-count
snapshot + recount queue; Procurement RECEIVE_DRAFT consumer (DRAFT
GRN, over-receipt guard at scan and at GRN create); Warehouse scan
pick (location→product verification, carton, short-pick prompt),
dispatch manifest guard, PICK_CONFIRM consumer. Shared event
`PosOfflineDocumentIngested` enriched with scanned lines + operator.
Permissions 60 → 63 (re-seed + re-login). SQL blocks appended to
02/07/08 in both copies — run once on existing DBs.
Frontend: `lib/scanner.ts` (wedge/Bluetooth-HID one pipeline, camera
BarcodeDetector + torch attempt + permission fallback, GS1/embedded
parsing, duplicate guard, beep/vibrate; SPP stated unavailable to web
pages), `/app/handheld` hub (tasks/price/register/count/receive/pick/
dispatch/labels, glove mode, offline queue incl. SCAN_DEDUCT).
Adopted decisions (reversible): online deduction atomic at register,
no scan-time reservation; offline COUNT never auto-posts; RECEIVE
stays DRAFT for QC; PICK_CONFIRM does not complete the pick; recount
tolerance max(2 units, 5%); label printer is a placeholder queue with
explicit PRINTED confirmation; dispatch manifest guard only when
scanned lines are supplied. Deferred: RETURN offline consumer
(Returns disposition/money policy), FEFO/recall trace (S-E8.3),
ASN/supplier-invoice receive depth (S-E11.2), full peripheral config
(S-E5.9/S-E5.10), scanner wiring into every legacy screen beyond the
handheld hub. Verification: full Anaya.sln Release 0 warnings /
0 errors (build via the real path, not the your_files symlink — the
symlink breaks NuGet project-reference restore); 18 new backend facts
harness-executed 18/18 (dotnet test cannot run in this VM); frontend
tsc clean, vitest 162/162 (6 new scanner tests), eslint clean,
next build green with /app/handheld. Not verified live: Postgres
DDL/EF translation, RabbitMQ consumers, gateway routing, enrolled
HANDHELD against the running stack, camera/torch, wedge/Bluetooth
hardware, label printer hardware, PWA offline cold start on a real
device, multi-till last-unit race against a live DB.

## Slice 8 — inventory depth (built 2026-12-20, not checked in)

Stories S-E8.1–S-E8.13, core built, partials exact below.
- **Allocation/in-transit (S-E8.1/S-E8.2):** allocation lifecycle
  DRAFT→APPROVED→DISPATCHED→PARTIALLY_RECEIVED→RECEIVED (+CANCELLED);
  `/complete` legacy route now dispatches (no teleport): source
  TRANSFER_OUT, destination `in_transit_qty` (never ATP), receipt
  confirmation converts to physical, short variance recorded, over-receipt
  rejected, InventoryTransferCompleted only on full receipt. Warehouse
  transfer L12/L13 consumers drive the same in-transit bucket.
  Partial: single-SKU allocation document (no multi-line distribution
  order/ASN document), ageing alarm not built.
- **Batch/FEFO/recall (S-E8.3):** `batch_balances` per SKU/store/batch
  maintained in StockPostingService (in/out/adjustment), negative batch
  stock disallowed, expired/recalled batch issue blocked, FEFO pick query,
  near-expiry filter, recall/expiry quarantines batch qty at every store,
  recall trace from ledger. DDL backfills from batch-tagged ledger
  (adjustments excluded, verify). Partial: serial tracking, POS FEFO
  auto-pick at till (S-E2.14 remainder).
- **Replenishment (S-E8.4/S-E8.5):** Planning `replenishment_parameters`
  (ROP/min/max/safety/lead/presentation, PO/TRANSFER source), deterministic
  signal engine (ATP+in-transit−lead demand vs max(ROP,safety), order-up-to
  max rounded to presentation), PENDING suggestion with linkage + dedupe,
  human approval retained, mark-ordered linkedDocumentId. Snapshot is
  caller-supplied (Planning never reads Inventory DB). Partial: automatic
  draft PO/transfer creation on approval (event+linkage ready), supplier
  lead-time feed (S-E10.14), parameter import UI.
- **Cycle count (S-E8.6):** server snapshot + blind + full-line posting
  (Slice 7) plus recount endpoint, batch dimension on lines, poster≠counter
  SoD for out-of-tolerance variance. Partial: freeze/partial-count modes,
  location-level count.
- **Adjustment control (S-E8.7):** creator≠approver SoD (creator from JWT),
  high-tier threshold |qty|≥100 needs `inventory.adjust.approve.high`,
  batch dimension. Approval-chain engine remains S-E9.5.
- **Reservation expiry (S-E8.8):** partial release, per-channel TTL
  defaults (POS 30m/OMS 24h/B2B 72h, adopted reversible), cross-tenant
  expiry worker every 15 min, sweep pages beyond 100.
- **Server ATP (S-E8.9):** Inventory posting/scan-deduct/reservation/
  allocation all enforce ATP server-side, negative stock disallowed,
  offline oversell exceptions (Slice 5/7). Partial: synchronous POS→
  Inventory pre-completion check (no service client seam; leg failure
  surfaces via consumer nack/exception).
- **Location balances/work (S-E8.10/S-E8.11):** Warehouse
  `location_balances` (putaway +, pick −, never negative), reconciliation
  query vs caller-supplied store physical, short-pick exceptions with
  resolution, generate-putaway/pick work drafts with location suggestion
  (same-SKU consolidation / free capacity / holder location). Partial:
  GRN/order event consumers for work generation (store→warehouse mapping
  not frozen), bin hierarchy/capacity enforcement, assortment-driven
  distribution plan document.
- **Allocation policy (S-E8.12):** `allocation_policies` per channel/store,
  deterministic scarce split (priority, safety floor, over-allocation flag).
- **Valuation (S-E8.13):** WAC per SKU/store (Gate G1, not FIFO) in
  `stock_valuations`, GRN event now carries PO unit cost, COGS snapshots
  append-only (`cogs_snapshots`, costKnown flag), valuation snapshot query
  for Reporting K12/K52. Ledger stays quantities-only. Partial: Finance
  posting consumer (Slice 12), returns/adjustment cost sourcing beyond
  current WAC.
- **Permissions:** catalog 63 → 66 (`inventory.adjust.approve.high`,
  `inventory.recall.manage`, `inventory.valuation.read`; stock keeper gets
  valuation.read only). Re-seed + re-login.
- **DDL:** Slice 8 blocks appended to `sql/06_inventory.sql`,
  `07_warehouse.sql`, `14_planning.sql`, both copies diff-identical;
  run once on existing DBs (ALTER notes in-file).
- **Frontend:** `/app/stock/depth` (batch balances FEFO order, in-transit,
  valuation; honest unreachable state, no demo figures) + nav entry.
- **Verification:** full Anaya.sln Release 0 warnings/0 errors (real path);
  reflection harness 15/15 new Slice 8 facts; regression harness
  Inventory/Planning/Warehouse/Identity domain+handler 450 pass / 10 fail =
  pre-existing stale assertions (7 Inventory seed-ledger/outbox counts,
  3 Identity role-count expectations stale since Slices 3/7); frontend
  tsc clean, vitest 163/163, eslint clean on touched files, next build
  green with /app/stock/depth. `dotnet test` cannot run in this VM.
  Not verified live: Postgres DDL/EF translation, RabbitMQ consumers,
  gateway routing, expiry worker against live DB, recall propagation live.

## Slice 9 — billing + delivery + POD + settlement (built 2026-12-20, not checked in)

Stories S-E7.1–S-E7.13, S-E11.8. Slice 8 checked in as `0af31aa1`.
- **Home delivery (S-E7.1):** address/contact/geo/slot/source on the order
  (customer identity key NOT assumed — no address master invented),
  serviceable-pincode master fail-closed, delivery slots with capacity
  booked at confirm, store-vs-warehouse sourcing recorded.
- **Invoice (S-E7.2):** order tax invoice at pack/dispatch, server serial
  per store+FY (`ORD-INV/2026-27/000001`), GST breakup derived from line
  tax snapshots (fail-closed, no silent 0%; explicit 0 = exempt),
  tax-inclusive back-calc, CGST/SGST vs IGST by config, one per order,
  `OrderInvoiceIssued` for Finance/GST. Close blocked without invoice;
  COD close blocked before collection recorded. Credit release against
  invoice stays Finance (Slice 12) — partial.
- **POD (S-E7.3):** delivered requires recipient + verified OTP (hash-only
  storage, 12h expiry) / signature ref / photo ref; rider assignment,
  out-for-delivery, attempts, geo, captured-by from JWT, offline POD
  idempotency-key replay. No vendor invented (refs are opaque).
- **Failed/RTO (S-E7.4):** reason + reattempt scheduling; RTO initiate →
  receipt emits stock leg; Inventory consumers post IN + quarantine for
  RTO and refused/damaged (2 new RabbitMQ queues), never straight to
  available, negative stock impossible on this leg.
- **Partial (S-E7.5):** delivery lines delivered/refused/damaged, derived
  PARTIALLY_DELIVERED (delivery/fulfilment/order), pro-rata goods +
  delivery-charge refund recorded on invoice, refused stock leg event.
- **Pick/pack (S-E7.6):** ordered qty on fulfilment lines, picked/short
  with reason (shortfall visible to Orders), pack record
  cartons/weight/dimensions feeding label/charge. Dispatch guard
  double-count fixed (split fulfilment second dispatch previously failed).
- **Dispatch docs (S-E7.7):** challan + manifest derived server-side,
  vehicle/driver/route/gate pass; AWB/e-way placeholder NOT_CONFIGURED
  until a carrier is frozen (Integration Slice 14).
- **Pickup (S-E7.8):** return pickup + exchange deliver-and-collect visit
  (exchange must link delivery), receipt emits `ReturnsPickupReceived`;
  return document stays in Returns.
- **Allocation (S-E7.9):** partial allocation + explicit backorder +
  promise date (full-allocation assertion retired as only path),
  substitution record capped at backorder, cancel-after-pick supervised
  (approver JWT ≠ creator, reason, reservation release via OrderCancelled).
- **Charges (S-E7.10):** charge rules flat/free-above/per-km/slot
  surcharge/COD fee, derived into order total, pro-rata refund on partial.
- **Tracking/notifications (S-E7.11):** tracking query (status/slot ETA/
  courier/rider/attempts/invoice), notification intent log config-gated
  via `INotificationGateway` placeholder — nothing sent, no vendor named.
- **COD/settlement (S-E7.12):** COD due derived from invoice at delivery
  creation, collection record (SHORT cased), courier remittance matching
  (expected derived from collections, shortage cased, courier charge
  payable), maker-checker approval (JWT approver ≠ creator).
- **Channel ingestion (S-E7.13):** staging + mapping queue, idempotent
  import to DRAFT order; marketplace contract placeholder, payload opaque.
  Finance-owned credit limit/receivable remains Slice 12 — partial
  (B2B credit gate unchanged in Orders).
- **Permissions:** catalog 66 → 70 (`orders.billing.write`,
  `orders.delivery.write`, `orders.settlement.write`,
  `orders.settlement.approve`; legacy `orders.write` implies
  billing/delivery only, never settlement approval). Re-seed + re-login.
- **DDL:** Slice 9 block appended to `sql/09_orders.sql`, all copies
  diff-identical, idempotent ALTERs — run once on existing DBs.
- **Frontend:** `/app/orders` (orders, deliveries/POD, COD outstanding,
  settlement, pickups; honest unreachable state) + nav, `lib/orders-api.ts`.
- **Verification:** full `Anaya.sln` Release 0 warnings/0 errors (real
  path); reflection harness Slice 9 facts 16/16; regression Orders
  HandlerTests 107 pass / 3 pre-existing stale outbox-empty assertions,
  DomainTests 95/1 pre-existing CreatedAt assertion, ValidatorTests
  40/6 pre-existing, Identity DomainTests 16/3 pre-existing stale role
  sets; frontend tsc clean, vitest 165/165, eslint clean on touched
  files, `next build` green with /app/orders. `dotnet test` cannot run
  in this VM.
  Not verified live: Postgres DDL/EF translation, RabbitMQ RTO/refusal
  consumers + 2 new queues, gateway routing for new endpoints, OTP
  delivery channel (placeholder), rider device offline POD sync,
  invoice serial race (DB unique index backstop), permission re-seed.

## Slice 10 Part A — customer/loyalty backend core (built 2026-12-20, not checked in)

Stories S-E13.1–S-E13.4, S-E13.6 + udhaar backend for S-E13.5. Part B
(till linking + customer/loyalty screens S-E11.5) not touched.
**D-3 FROZEN by Babi 2026-12-20: PHONE-FIRST identity** — normalised
mobile number is the customer identity key (his decision).

- **Identity (S-E13.1):** normalisation strips spaces/dashes/+91/91/0 →
  10-digit IN default (config `CustomerIdentity`), fail-closed invalid
  (IN mobiles start 6–9). Phone required on create/update, unique per
  tenant (partial unique index over live rows + handler guard; duplicate
  → 409 with existing id). Quick-create by phone (`CUST-{phone}` code,
  masked placeholder name). Lookup by any format; merged loser resolves
  to survivor. Dedupe report (duplicate/missing/invalid phone, run before
  creating the index on existing DBs). Merge maker-checker (approver ≠
  JWT actor + reason, audited): points balance+debt, open lots (expiry
  preserved), addresses, issued coupons, udhaar move to survivor; loser
  MERGED with `merged_into` pointer; points never lost, debt never
  forgiven. Consent+preferences (flag/timestamp/source/channel/language,
  opt-out honoured at issuance). Privacy export JSON (audited); erase
  maker-checker: PII anonymised, phone tombstoned (re-register possible),
  addresses deleted, coupons voided, points forfeited via EXPIRE ledger
  row, refused while udhaar outstanding; ledger rows kept de-identified.
- **Earn (S-E13.2):** `PosSaleCompleted` consumer (inbox-idempotent,
  tenant override; queues `customer.pos-sale-completed/-voided`,
  `customer.return-refunded`). Only with CustomerId; walk-in earns
  nothing, unknown customer nacks fail-closed, inactive/erased ack-no-earn,
  merged resolves to survivor, auto-enrol on first earn (adopted,
  reversible). Config `Loyalty`: earn enabled, points/rupee (default
  0.01 = 1pt/₹100), tax-inclusive base toggle, minimum bill, per-sale
  cap, excluded stores, excluded SKUs (pro-rata via new line amounts),
  tier multiplier, expiry months (12), point value (₹0.25), credit due
  days (30) — adopted reversible defaults. Contracts enriched with
  optional trailing fields only (CustomerId/TaxTotal/LineAmount on POS
  events, CustomerId on ReturnRefunded); POS/Returns emit sites wired —
  no POS linking logic touched (Part B). Void clawback + redeem/coupon/
  udhaar reversal; refund clawback on `ReturnRefunded` (money-back event;
  exchange does not claw back), proportional `floor(earned × refund ÷
  earn base)` per refund. Shortfall → audited points debt, offset by
  future earns; balance never below zero, never silent. Points lots
  (FIFO, expiry-bearing; opening-lot backfill in DDL), scheduled expiry
  worker per tenant + manual `expire-due`, liability query + 
  `LoyaltyLiabilityReported` feed for Finance (Slice 12).
- **Redeem (S-E13.3):** partial redeem, balance check fail-closed,
  double-spend guard = Version concurrency token (409 on race) +
  idempotency key; void restores. Coupon redeem at till (below).
  **Gift cards deferred**: no existing structure supports them — Finance
  (Slice 12), stated not invented.
- **Campaigns (S-E13.4):** segment = stored criteria (tier, points band,
  last-purchase recency/win-back, consent required by default);
  campaign DRAFT→ACTIVE→ENDED; issuance one single-use coupon per member
  (unique code, validity, FLAT/PERCENT value snapshot, min bill, cap;
  re-issue skips already-issued); till validate (no mutation) + redeem
  (ownership fail-closed, linkage recorded, single-use concurrency
  guard); void restores coupon. No notification sent — placeholder
  intent `NOT_SENT_PLACEHOLDER` only (vendor freeze = Slice 14).
- **Idempotency (S-E13.6):** key on earn/redeem/adjust/expire + udhaar
  debit/repay, unique per tenant; replay is a no-op returning current
  state; key reuse across accounts is 409. Consumer legs keyed per
  sale/refund.
- **Udhaar:** credit account in Customer (limit manager-set + audited,
  debit/repay limit-enforced fail-closed, FIFO allocation, ageing
  buckets, void reversal). Boundary: Finance receivable/GL = Slice 12.
- **Events:** `CustomerCreated` +phone/consent (internal bus only, mask
  in logs); new `CustomerMerged/Erased/ConsentChanged`,
  `LoyaltyPointsClawedBack/Expired`, `LoyaltyLiabilityReported`,
  `CouponsIssued`, `CouponRedeemed`, `CustomerCreditLimitChanged/
  Debited/Repaid`. All back-compatible.
- **Permissions:** catalog 70 → 80 (`customer.quick-create`,
  `customer.consent.write`, `customer.loyalty.redeem`,
  `customer.loyalty.adjust`, `customer.merge`, `customer.privacy.manage`,
  `customer.campaign.manage`, `customer.coupon.redeem`,
  `customer.credit.manage`, `customer.credit.transact`). Cashier gets
  till set (lookup via read, quick-create, consent, redeem, coupon,
  credit transact); manager gets all via All-minus-identity. Legacy
  `customer.write` implies till set only, never merge/privacy/adjust/
  campaign/credit-limit. Re-seed + re-login.
- **DDL:** Slice 10 block appended to `sql/11_customer.sql`, all 4 copies
  diff-identical (md5 `910248a5…`), idempotent ALTERs + opening lots;
  run dedupe report + merge before the unique index builds on existing
  data (index failure on duplicates is deliberate fail-closed).
- **Verification:** full `Anaya.sln` Release 0 warnings/0 errors (real
  path); reflection harness Customer unit facts 179/179 (incl. 30 new
  Slice 10 facts) + Identity PermissionCatalog facts 6/6; stale Identity
  role assertions updated to current catalog. `dotnet test` cannot run
  in this VM. Not verified live: Postgres DDL/EF translation (partial
  indexes, concurrency tokens), RabbitMQ consumers + 3 new queues,
  expiry worker against live DB, gateway routing for new endpoints,
  permission re-seed. Live proof: CUSTOMER_EXIT_CHECK §7.

## Slice 10 Part B — till linking + customer pack + screens (built 2026-12-20, not checked in)

Slice 10 is now complete. **D-3 was frozen by Babi on 2026-12-20:
phone-first customer identity** (normalised mobile number is the
identity key, duplicate/merge handling for shared/changed numbers) —
Babi's decision, not an adopted reversible default.

- **S-E13.5 till linking:** phone lookup + quick-create with consent
  capture at the till (Customer via gateway); attach/change/clear
  (walk-in one tap = null) pre-completion under `pos.sell`;
  attach-after-completion for a walk-in sale only, under new
  permission `pos.customer.attach` (catalog 80 → 81; cashier does not
  get it, manager/owner do), audited (masked phone), emits
  `PosSaleCustomerAttached` so earn posts retroactively exactly once.
  A completed sale never moves between customers or detaches; a bound
  customer tender blocks change/detach. Sale stores phone snapshot +
  attached-at.
- **Customer tenders:** new POS methods `POINTS`/`COUPON` beside
  `CREDIT`; all three require an identified customer (fail-closed,
  never walk-in). Free-text credit reference retired — CREDIT
  reference must be the attached customer id, due date required,
  limit enforced by the Customer udhaar debit at completion. POINTS
  reference `PTS:{saleId}:{points}`; COUPON reference is the code
  (single coupon per bill; pricing-engine stacking = Slice 11
  S-E9.7). Completion orchestration (frontend server action): settle
  against Customer first (udhaar debit / points redeem / coupon
  redeem, idempotency keys `pos-credit:`/`pos-redeem:` per payment;
  coupon same-sale replay safe), capture tender, then complete.
  Refusal leaves the sale draft. Void reverses via the existing
  Customer consumer. Partial: if Customer settle succeeds but POS
  completion then fails and the tender is removed instead of retrying
  completion, reversal is not automatic until void/manager
  adjustment.
- **Customer device-pack producer (Slice 4 deferral, unblocked by
  D-3):** POS consumes Customer/loyalty/credit events into master
  pack scope `ALL`, entity `CUSTOMER`, privacy-scoped fields only
  (phone, name, tier, points balance, udhaar limit/balance, consent,
  status, snapshot-at). Partial events merge into the stored
  snapshot; stale events never regress it. Merge = forced BLOCK
  tombstone with survivor pointer, PII cleared (+ survivor snapshot
  so combined balances show immediately); erase = forced DELETE
  tombstone, excluded from fresh snapshots. Bootstrap/repair:
  `POST /customer/api/customers/till-sync/republish`
  (`customer.write`). Tradeoff stated: scope is ALL (no frozen
  customer-store affinity), so every enrolled device receives the
  privacy-scoped pack fields. Till shows stale balances labelled
  with pack version/as-of.
- **Offline:** attach only from pack (merged resolves to survivor,
  erased/inactive never); quick-create offline refused (no invented
  server id); points/udhaar bounded by pack balance/limit, coupon
  blocked offline (coupon state not in pack). Ingestion accepts the
  sale but posts no debit/redeem — typed conflicts
  `LOYALTY_REDEEM_OFFLINE` / `COUPON_OFFLINE` / `CREDIT_OFFLINE` /
  `CUSTOMER_UNKNOWN_OFFLINE` for manager reconciliation, never
  silent double-spend. Earn leg still flows.
- **Returns linkage:** return captures customer phone (from source
  sale in UI); `ReturnReceived`/`ReturnExchanged` carry customer
  id/phone; refund methods `UDHAAR`/`POINTS` require identified
  customer. Customer consumer: UDHAAR repays FIFO capped at balance
  due (refuses with no balance due rather than inventing credit),
  POINTS credits `floor(amount / point value)`; earn clawback still
  applies; unknown customer fails closed.
- **S-E11.5 frontend:** till CustomerPicker (lookup/quick-create/
  consent/attach/walk-in, points + udhaar + consent shown, offline
  pack mode), POINTS/COUPON/Udhaar tenders, attach-after on receipt,
  `/app/customers` (search by phone, profile points/udhaar/consent,
  consent toggle, limit/repay, merge/erase/export permission-gated
  maker-checker, segments/campaigns/coupons basic, notification
  placeholder labelled), permission-gated nav (`customer.read`),
  returns UDHAAR/POINTS refund options when customer identified.
  Demo only under `ANAYA_DEMO=1` (Meera demo summary); unreachable =
  honest error, never demo figures.
- **New Customer APIs:** `GET /api/customers/till-summary?phone=`,
  `GET /api/customers/{id}/till-summary`,
  `POST /api/customers/till-sync/republish`,
  `GET /api/customer-segments`, `GET /api/campaigns`,
  `GET /api/coupons` (filters). Events: `PosSaleCustomerAttached`,
  `CustomerUpdated`, `CustomerTillSnapshotChanged`; trailing
  customer fields on return events.
- **DDL:** Part B blocks appended to `sql/08_pos.sql`
  (`sales.customer_phone`, `sales.customer_attached_at`, payment
  method check +POINTS/COUPON) and `sql/10_returns.sql`
  (`returns.customer_phone`, refund method check +UDHAAR/POINTS),
  all 4 copies each, idempotent, run once on existing DBs. No
  Customer DDL. Permission re-seed + re-login for
  `pos.customer.attach`.
- **Deferred, plainly:** gift cards → Finance Slice 12; loyalty
  liability posting → Slice 12 (feed exists); pricing-engine coupon
  stacking → Slice 11 S-E9.7; notification sending → vendor freeze.
- **Verification:** full `Anaya.sln` Release 0 warnings/0 errors
  (real path); reflection harness 27/27 (8 new POS Part B facts,
  6 new Customer Part B facts + 4 regressions, 2 new Returns facts
  + 1 regression, 6 Identity catalog facts). Frontend: `tsc
  --noEmit` clean, Vitest 172/172 (7 new), ESLint clean, `next
  build` green incl. `/app/customers`. `dotnet test` cannot run in
  this VM. Not verified live: Postgres DDL/EF translation, RabbitMQ
  customer-pack + attach-after consumers/queues, gateway routing,
  permission re-seed, browser till/customers, offline PWA
  pack/queue, printer/hardware. Live proof: POS_EXIT_CHECK Part B
  addendum + CUSTOMER_EXIT_CHECK §8.

## Slice 11 — domain-agnostic platform + tax/pricing engines (2026-12-20, NOT checked in)

Stories S-E9.1–S-E9.18, S-E11.16, S-E11.17. Retail is the default seed
configuration; other industry packs are seed DATA only (flags, labels,
numbering, reasons, workflows) — no invented vertical functionality or
regulatory claims. Adopted ownership (reversible): Identity (5001) owns
platform config — settings/feature flags, terminology labels, numbering,
approval chains, workflow definitions, reference codes, tenant calendar/
fiscal periods, industry templates, user data scopes, config audit.
Catalog owns custom attributes, HSN tenant overrides + tax-rate
resolution, UoM policy/conversion, media/kit/substitutes/SKU lifecycle,
variant-matrix generation. Shared Kernel owns the pure TaxEngine;
Pricing owns pricing rules + basket quote; Inventory owns stock policy;
Reporting owns tenant KPI definitions.

- **Config/flags/labels (S-E9.3):** typed settings (BOOL/INT/DECIMAL/
  STRING/JSON, validated), store override wins over tenant,
  `GET /identity/api/platform/config/effective`; every mutation writes
  `platform_config_audit` + `PlatformConfigChanged` outbox event in the
  same transaction. JWT embedding + per-service feature blocking NOT
  comprehensive (partial).
- **Numbering (S-E9.4):** series per tenant/store/document with
  `{FY}`/`{YYYY}`/`{MM}` tokens, fiscal-year/monthly reset, atomic
  allocation under a version concurrency token (conflict, never
  duplicate), offline blocks with report-used + gap = unreported tail.
  Existing POS/Orders serial paths and other caller-supplied document
  numbers NOT all replaced (partial).
- **Approvals (S-E9.5):** amount bands (narrowest chain wins), ordered/
  parallel distinct approvers, maker-checker (requester never approves
  own), delegation (never to requester), SLA due + overdue flag, audit
  actions. No covering chain = one-step pending manager approval,
  fail-closed, never auto-approve. Consumer wiring (PO/refund/
  adjustment/price/budget/AI), step-level claim enforcement, escalation
  scheduler/notifications NOT done (partial).
- **Workflows (S-E9.2):** versioned definitions (activating retires
  prior), JSON validation, transition check with required fields, retail
  seeds (PO, POS sale, return, adjustment). Existing aggregates NOT
  rewired to enforce configured workflows; guards beyond required
  fields not executed (partial).
- **Templates (S-E9.10):** RETAIL (default), GROCERY, APPAREL, PHARMA,
  MANUFACTURING, DISTRIBUTION as data; apply is idempotent, seeds only
  missing rows, preserves tenant edits. Dashboards/tax masters/full
  vertical provisioning not seeded (partial).
- **Calendar (S-E9.13):** tenant fiscal-year start, currency/rounding,
  timezone/language, 12 generated periods, OPEN/CLOSED/LOCKED (locked
  terminal), posting-allowed gate. Finance/GST/Planning consumers not
  yet wired; free-text fiscal year elsewhere not retired (partial).
- **Reference codes (S-E9.14):** extensible lists, system codes cannot
  deactivate. Existing reason masters in other services not migrated.
- **Data scopes (S-E9.12):** grants + fail-closed checker; comprehensive
  handler enforcement across services NOT done (partial).
- **Attributes (S-E9.1):** typed/required/searchable definitions per
  entity, typed values, required-completeness, search by value.
  Reporting aggregation by attribute dimension not wired (partial).
- **Tax (S-E9.6, S-E9.16, S-E9.18):** one Shared Kernel TaxEngine —
  inclusive back-calculation, CGST/SGST split vs IGST, cess over and
  above, reverse charge, composition/exempt charge no GST, unknown rate
  fails closed (never silent 0%), explicit 0% allowed, half-away
  rounding. Wired into POS SaleLine and Orders invoice lines (Slice 6
  totals preserved); Catalog tax preview uses the same engine. Rate
  resolution: tenant HSN override (effective-dated) → slab-by-HSN →
  global HSN → fail closed; slab/HSN update + end-date + rate-change
  impact preview (existing documents keep snapshots). Procurement
  supplier-invoice tax remains supplier-document stated; POS still
  resolves rate from the master pack, not an online Catalog call;
  GST ledger/filing is Slice 12 (partial).
- **Pricing (S-E9.7, incl. Slice 10 coupon stacking):** rules
  PERCENT_OFF/AMOUNT_OFF/THRESHOLD/BOGO/BUNDLE/COUPON_PERCENT/
  COUPON_FLAT with priority, stackable vs exclusive, exclusivity
  groups, SKU/category conditions, caps, pro-rata allocation, quote/
  simulate with applied+rejected trace and explain. Stacked discounts
  apply to remaining net, never double-discount. Promotion rule fields
  (percent/threshold/amount/buy/get/SKU/stackable) propagate through
  the master pack; POS stacking requires every applied promotion
  stackable, duplicate code rejected, codes accumulate comma-joined per
  line. POS does not call the Pricing quote service online; bundle
  value = percent only when ≤100 with a cap set, else amount per set
  (partial, documented).
- **Variants/UoM/catalog (S-E9.8, S-E9.9, S-E9.17):** variant matrix
  cartesian generation (cap 500, idempotent regeneration, children are
  real SKUs inheriting category/brand/UoM/HSN); barcode assignment +
  parent roll-up NOT done. RQ-08 adopted: `base_uom_id` stays NOT NULL
  stock UoM, purchase/sale UoM are policy over conversions (direct/
  inverse, unknown fails closed, fractional/min-qty rules);
  transaction-path conversion at GRN/POS/order/production NOT wired.
  Media (URL/reference only, no invented storage vendor), kit/bundle
  explosion with cycle guard (Inventory sale leg not rewired),
  substitutes, lifecycle ACTIVE/DISCONTINUED/DRAFT (discontinued
  unsellable, always returnable). Search index feed + idempotent
  creates NOT done.
- **Stock policy (S-E9.11):** per-SKU/tenant-default batch/serial
  tracking (serial requires batch), FEFO/FIFO/LIFO pick order with
  expired/recalled/non-active excluded, expiry alert window, sale gate
  (serial/batch required, expired blocked). Gate is API/engine; POS/
  Inventory posting enforcement NOT wired; recall trace = Slice 8.
- **Tenant KPIs (S-E9.15):** safe formula parser (arithmetic only, no
  code execution; missing component/div-zero fail closed) over stored
  KPI components, dimensions incl. attribute codes named, export-now
  CSV. Scheduled export execution + attribute-dimension aggregation
  deferred (Slice 13/14 scheduler).
- **Frontend (S-E11.16/S-E11.17):** `/app/admin` — templates, flags/
  settings, labels, numbering + allocation, approval chains + pending
  decisions, workflows, reference codes, calendar/periods, attributes,
  tax preview/HSN override, pricing rules + quote explain, stock
  policy, tenant KPIs; permission-gated (`platform.config.read/manage`,
  `platform.approval.act`), honest unreachable state, no demo figures.
  Nav Administration/Approvals/Settings now link here. Org hierarchy,
  roles/permissions matrix, team invite/user admin, variant/UoM/
  barcode/device-master management UI NOT built (partial).
- **Permissions 81 → 84:** `platform.config.read`,
  `platform.config.manage`, `platform.approval.act`. Owner all; Store
  Manager all three; Cashier/Stock Keeper read only.
  **Re-seed + re-login required.**
- **DDL:** idempotent Slice 11 blocks appended to `01_identity.sql`
  (15 platform tables), `02_catalog.sql` (`skus.lifecycle_status` +
  attribute/hsn-override/uom-policy/media/kit/substitute tables),
  `03_pricing.sql` (promotion rule columns + `pricing_rules`),
  `06_inventory.sql` (`sku_stock_policies`); all 4 SQL copies identical
  (md5-verified), run once on existing DBs. Reporting is Mongo
  (`tenant_kpi_definitions`), no SQL. Note: the
  `anaya-backend-framework/sql/` copies of 02/06 were already stale
  (missing Slice 4/7/8 blocks) and were synced from the template.
- **Verification:** full `Anaya.sln` Release 0 warnings/0 errors (real
  path); reflection harness 33/33 (30 new Slice 11 facts across
  Identity/Catalog/Pricing/Inventory/Reporting/POS + 2 permission
  catalog facts + 1 POS money regression). Frontend: `tsc --noEmit`
  clean, Vitest 176/176 (4 new), ESLint clean on touched files,
  `next build` green incl. `/app/admin`. `dotnet test` cannot run in
  this VM. Not verified live: Postgres DDL/EF translation (incl.
  nullable-scope unique indexes), numbering concurrency under parallel
  requests, permission re-seed, gateway routing, RabbitMQ/outbox
  events, POS pack propagation + stacking at a real till, Mongo tenant
  KPI collection, browser admin page, template apply on existing data.
  Live proof: IDENTITY/CATALOG/PRICING/POS/INVENTORY/REPORTING exit
  check Slice 11 addenda + FRONTEND_EXIT_CHECK.
- **Slice 12 readiness:** Finance/GST needs Babi's D-4 decision —
  built-in GL vs external accounting as book of record (see backlog
  Slice 12 row). GST ledger/ITC/settlement/read-model work can proceed
  without it; journal schema, chart of accounts, account determination
  and period-lock enforcement cannot be frozen without it.

## Slice 12 — Finance / GST (BUILT 2026-12-20, not checked in)

- **D-4 FREEZE (Babi, 2026-12-20): built-in GL in Anaya Finance is the
  book of record.** Export to external accounting/CA is an export
  concern, not the book. E-invoice/e-way vendor freeze still separate
  (placeholder only). E-commerce build-vs-buy and AI timing not assumed.
- **Scope clarification (Babi verbatim, 2026-12-20):** "Rio, I want to
  keep it simple finance module, traditional we are not building
  accounting here." Applied: simple traditional books — day book/cash
  book, sales/purchase registers, receivables (udhaar/B2B), supplier
  payables, expense entry, simple cash/bank reconciliation, GST
  summary from snapshots, COD/courier settlement queues, gift-card +
  loyalty-liability subledgers (deferred from Slice 10), COGS summary
  from Slice 8 snapshots. **Descoped:** complex chart-of-accounts
  hierarchy (flat traditional ledger heads only), elaborate
  posting-rule engine (fixed readable templates), period-close/year-end
  machinery (monthly OPEN/CLOSED/LOCKED + carry-forward summary only),
  TDS module (minimal deduction field/leg), budget module (WARN/BLOCK
  check API only), multi-entity consolidation, P&L/BS accounting
  statements (simple summary instead). Existing journal basics kept:
  balanced, posted immutable, reversal is a new entry.
- **Accounting integration point (Babi verbatim, 2026-12-20):** "We
  will keep integration point for accounting data for importing and
  exporting". Vendor-neutral CSV/JSON export datasets (day-book,
  sales/purchase registers, receipts, payments, expenses, receivables,
  payables, gst-summary) at `GET /finance/api/books/export/{dataset}`;
  import types opening-balances / account-mappings /
  payment-confirmations / receipt-confirmations at
  `POST /finance/api/books/import/{type}` with validation, batch
  idempotency key (replay does not re-post) and import log with
  per-row accept/reject reasons; account-mapping config aligns Anaya
  ledger codes to external codes on export. No external package named.
- **Stories:** S-E10.1 minimal templates + failed-posting queue;
  S-E10.2 minimal periods; S-E10.3 statement import/auto-match/
  unmatched queue; S-E10.4 AP/AR ageing + dunning log (no message
  sent) + maker-checker payment proposals + minimal TDS; S-E10.5
  budget check WARN/BLOCK API (PO synchronous enforcement partial);
  S-E10.6 GST ledger auto-posting from POS/Order/supplier-invoice/
  refund snapshots with HSN lines, manual caller-stated splits refused
  for real documents; S-E10.7 GSTR-1/3B generation, validation, JSON
  export, ARN tracking, e-invoice/e-way NOT_CONFIGURED placeholder
  queue; S-E10.8 GSTR-2B import, ITC matching (GSTIN + normalised
  invoice + ₹1 tolerance), eligibility/blocked reversal, 180-day due
  list, mismatch cases; S-E10.9 GST registrations + GSTIN checksum +
  composition/regular (composition claims no ITC); S-E10.10 supplier
  invoice approved → payable once + ITC, duplicate guard scoped
  supplier+invoice; S-E10.11 refund money legs (Finance settlement +
  GST credit note; loyalty clawback already Slice 10); S-E10.12 refund
  cap on stored ReturnedValue + pro-rata tax reversal from stored
  snapshot (missing snapshot cases, never guessed); S-E10.13 POS
  day-close settlement + variance + GST invoice register; S-E10.14
  supplier terms/price terms/PO suggestion + configurable 3-way
  tolerance auto-match (variance retained); S-E11.3/S-E11.10
  consolidated `/app/finance` + `/app/gst` workbenches (not 21
  separate SCR screens — flagged partial vs screen catalogue).
- **Consumers (new):** Finance 13 queues (POS sale/void, order
  invoice, GRN, supplier invoice, refund, day-close, COD, courier
  settlement, udhaar debit/repay, loyalty liability, COGS); GST 4
  queues (POS sale, order invoice, refund, supplier invoice). All
  inbox-idempotent; unpostable items case visibly (unknown COGS never
  silent-zero, missing tender/tax snapshot never guessed, closed
  period refused). POS publishers now carry tender + tax snapshots;
  Returns lines store tax snapshot; Inventory publishes COGS posted.
- **Permissions 84 → 89:** `finance.period.manage`,
  `finance.payment.approve`, `finance.export`, `gst.file`,
  `gst.itc.manage`. Owner/Store Manager inherit; Cashier/Stock Keeper
  unchanged. **Re-seed + re-login required.**
- **DDL:** idempotent Slice 12 blocks in `12_finance.sql` (11 new
  tables + extended columns), `13_gst.sql` (5 new tables + extended
  columns), `04_procurement.sql` (terms/tolerance + duplicate-index
  rescope), `10_returns.sql` (return-line tax snapshot); all 4 SQL
  copies md5-identical, run once on existing DBs. Check existing
  duplicates before new unique indexes (payables per invoice,
  supplier invoices per supplier+number, GST ledger source key).
- **Verification:** full `Anaya.sln` Release 0 warnings/0 errors
  (real path); harness 44/44 executing templates/periods/gift
  cards/proposals/ageing/statement/CSV/GSTIN/ITC matcher/summary/
  placeholder/tolerance/permissions; tests in code (Finance/GST/
  Procurement Slice12Tests, Identity catalog 89). Frontend:
  `tsc --noEmit` clean, Vitest 180/180 (4 new), ESLint clean on
  touched files, `next build` green incl. `/app/finance`, `/app/gst`.
  `dotnet test` cannot run in this VM. Not verified live: Postgres
  DDL/EF translation, RabbitMQ queues/routing/tenant override/
  redelivery, gateway routing, permission re-seed, browser pages,
  statement/2B file shapes from real sources, e-invoice/e-way vendor
  (NOT_CONFIGURED by design). Live proof: FINANCE/GST exit check
  Slice 12 addenda.
- **Partials flagged:** budget check not yet called synchronously by
  PO creation; gift-card POS tender not validated against gift-card
  ledger at till; failed-posting retry is manual resolve (no repost
  action); statement unmatch/ignore + e-way retry/cancel are
  domain/service-level without dedicated endpoints; dunning sends no
  message; GSTR portal filing/2B fetch external (ARN/import recorded);
  frontend consolidated workbenches vs SCR-116…136 catalogue.
- **Slice 13 readiness:** Planning/Exceptions/Reporting/Production
  (S-E14.*, S-E16.*) can start on deterministic rules. Babi decision
  at start: AI timing (answered 2026-12-20: deterministic engines only,
  future home-grown C# SLM agents — see Slice 13); RQ-06/RQ-08/17.8
  confirmations if still open.

## Slice 13 — Planning / Exceptions / Reporting / Production (BUILT 2026-12-20, not checked in)

- **AI direction (Babi, 2026-12-20, verbatim sequence):** "Deterministic
  engines only, Python AI later" was superseded the same day by "We will
  not use python rathen we will create small agents with AI models using
  c#", then "We will create home grown frugal ai (SLMs)", then "We will
  create chatbot and AI enabled searching on content and text", then
  "Chatbot we will provide for module level search", corrected by
  "Sorry not search chatbot is user assistant while working we will build
  in that way". Settled direction: **no Python anywhere; home-grown
  frugal AI — small language models (SLMs) built/run in-house with
  C#/.NET agents around them; no dependence on big external LLM APIs as
  the default. Future use cases: (1) a chatbot that is a user assistant
  while working — it assists the user inside the module as they work
  (guidance, next steps, help completing the task in context), not
  primarily a search box; (2) AI-enabled search over content and text as
  a separate use case.** None of that is built in Slice 13: no model
  built/trained/called, no search index invented. Slice 13 is
  deterministic engines only; the Exceptions API anticipates future C#
  SLM agents as callers (`SourceKind=CSHARP_SLM_AGENT`, interface seam
  `IAgentRecommendationSource`), human approval intact.
- **Stories:** S-E14.1 forecast engine (net actuals POS/Orders−Returns
  idempotent ingestion; MOVING_AVERAGE / WEIGHTED / EXPONENTIAL_SMOOTHING
  / SEASONAL_NAIVE / LINEAR_TREND rules with explicit parameters +
  explain; run record; WAPE/Bias); S-E14.2 replenishment quantity
  (forecast×lead + safety − ATP − in-transit, min/max/pack → PENDING
  suggestion, approval → draft PO via existing Slice 8 event);
  S-E14.3 OTB WARN/BLOCK commitments + assortment→allocation feed;
  S-E14.4 shared WEEK/MONTH planning calendar (code-validated);
  S-E14.5 deterministic detection rules (10 kinds, thresholds, severity
  escalation by doubling, routing, correlation dedupe → anomaly + case
  with SLA); S-E14.6 human-gated executions (maker-checker, before/after,
  execute/rollback as owning-service instruction events, no auto path);
  S-E14.7 hash-chained audit ingest + verify (tamper-evidence, append-only);
  S-E14.8 SLA escalation levels + auto-close policy sweep; S-E14.9 named
  KPI compute (K03/K06/K10/K12/K25/K28/K29/K30/K37/K46/K50/K51/K52 from
  real components; store opened_on/closed_on/selling_area added in
  Identity; missing components named, coverage map updated, unfed KPIs
  stay named with reasons); S-E14.10 recompute/backfill + stale-snapshot
  freshness; S-E14.11 exactly-once dedupe/rebuild check; S-E14.12 report
  schedules as PENDING delivery intents (Integration sends Slice 14,
  nothing sent); S-E16.1 subcontracting legs (issue/challan, FG/scrap/
  by-product/material return, receipt ≤ issued, Inventory instruction
  events; **17.8 still unconfirmed — standard shape, flagged reversible**;
  job-work GST recorded, e-way/e-invoice NOT_CONFIGURED); S-E16.2 MRP
  multi-level explosion (scrap, netting, cycle refusal) + production
  actuals feed; S-E16.3 routing operations/WIP + capacity board;
  S-E16.4 cost variance standard vs actual → unit cost event for Finance
  valuation/K06. Frontend Wave D consolidated workbenches `/app/planning`,
  `/app/exceptions` (approvals inbox), `/app/reporting`, `/app/production`
  (S-E11.11/12/13/9 partial vs SCR catalogue, flagged).
- **Permissions 89 → 95:** `planning.engine.run`, `planning.otb.commit`,
  `exceptions.rule.manage`, `exceptions.execute.approve`,
  `reporting.snapshot.manage`, `production.costing.close`.
  Owner/Store Manager inherit; Cashier/Stock Keeper unchanged.
  **Re-seed + re-login required.**
- **DDL:** idempotent Slice 13 blocks in `01_identity.sql` (store trading
  profile), `14_planning.sql` (demand_actuals, forecast_runs,
  planning_calendar_periods, otb_commitments), `15_exceptions.sql`
  (case severity/rule/correlation/SLA columns, detection_rules,
  recommendation_executions, audit_chain_entries), `05_production.sql`
  (routing_operations, subcontract_legs, production_actuals); all 4 SQL
  copies md5-identical (the backend-framework 14_planning copy was also
  synced with the Slice 8 block it was missing), run once on existing
  DBs. Reporting: new Mongo collection `report_schedules` (no SQL).
- **Verification:** full `Anaya.sln` Release 0 warnings/0 errors (real
  path); harness 37/37 executing forecast rules/WAPE/OTB/replenishment/
  detection/human-gate/SLA/audit-chain/KPI compute/freshness/dedupe/
  schedule/MRP/routing/capacity/subcontract/cost-variance/permissions;
  tests in code (Planning/Exceptions/Reporting/Production Slice13Tests,
  Identity catalog 95). Frontend: `tsc --noEmit` clean, Vitest 182/182
  (2 new), ESLint clean on touched files, `next build` green incl. the
  four new routes. `dotnet test` cannot run in this VM. Not verified
  live: Postgres DDL/EF translation, Mongo collection/indexes, RabbitMQ
  outbox routing for new instruction events, gateway routing to
  `/api/engines`, permission re-seed, browser pages against a running
  stack. Live proof: PLANNING/EXCEPTIONS/REPORTING/PRODUCTION exit-check
  Slice 13 addenda.
- **Partials flagged:** detection consumers not yet wired to source
  events (evaluate API + rules are live; POS/Inventory/Procurement/
  Planning event consumers are the follow-on — observations are fed
  explicitly, never guessed); forecast actuals ingestion is API-fed
  (POS/Orders/Returns publishers do not yet emit demand actuals);
  replenishment approval→draft PO relies on the Slice 8 downstream
  consumer; execution instructions are emitted for owning services to
  apply (price/stock/payment/finance appliers not built — human gate and
  rollback images are); audit ingest is API-fed (per-service publishers
  not wired); KPI components compute where fed, several KPIs remain
  RECORDED/NOT FED with reasons in the coverage map; report delivery is
  intent-only until Slice 14; subcontracting 17.8 unconfirmed; frontend
  consolidated workbenches vs SCR-021…054/137…182 catalogue.
- **Slice 14 readiness:** Integration dispatcher + 7 typed adapters vs
  fakes + remaining frontend waves can start; report-delivery intents and
  e-way/e-invoice placeholders wait on it. **E-commerce build-vs-buy:
  the plan does not place it in Slice 14** (Slice 14 is E15 + remaining
  E11; e-commerce was deferred to Phase 5/6 entry) — no decision needed
  to start Slice 14, still Babi's to freeze when reached. Vendor choices
  for the 7 integration points remain Babi's; adapters stay config/fakes.

## Slice 14 — Integration dispatcher/adapters + remaining frontend (BUILT 2026-12-20, checked in as `4589d259`)

- **Direction (Babi, 2026-12-20):** "Ok complete till 14 make logical
  end." Slice 13 checked in as `1939f8bf`. **E-commerce build-vs-buy is
  NOT frozen** — reversible Slice 14 default adopted: e-commerce/
  marketplace is a channel integration adapter (interface + config;
  order ingestion exists from Slice 9), **no storefront built**. Flagged
  for Babi to reverse/freeze. No Python; future AI remains home-grown
  frugal SLM + C# agents (user-assistant chatbot while working + AI
  search separately), not built here.
- **Stories:** S-E15.1 signed webhook dispatcher worker (HMAC-SHA256
  `X-Anaya-Signature`, retry/backoff 30s→1h cap, DEAD_LETTER DLQ,
  append-only attempt receipts incl. NOT_CONFIGURED, operator replay;
  transport config-gated `Integration:Dispatcher:Enabled`, default off =
  nothing sent); S-E15.2 typed adapters for all 7 points (payment,
  marketplace/OMS, logistics, e-invoice/e-way, bank, SSO, import/export
  — IMPORT_EXPORT system type added) with NOT_CONFIGURED registered
  defaults + deterministic Fake* contract-test adapters, **no vendor
  named/invented, no live vendor call**; S-E15.3 import/export pipeline
  (CSV/JSON parse, mapping templates incl. attr.* passthrough, per-entity
  validation, dry-run report, COMMIT_VALID/ALL_OR_NOTHING partial-commit,
  staged rows + ImportRowsCommitted event for the owning service, export
  CSV/JSON + SHA-256 hash + HOURLY/DAILY/WEEKLY schedule); S-E15.4
  event→webhook routing consumer on anaya.events (#, tenant-scoped from
  payload, exact/`Prefix.*`/`*` patterns, versioned envelope, dedupe per
  webhook+source event, own events skipped); S-E15.5 + S-E11.19
  integration admin `/app/integration` (health, adapter catalogue,
  systems, subscriptions, failure queue/DLQ replay, import/export
  centre, permission-gated).
- **Carry-overs closed:** S-E12.1 consumer DLQ — shared
  `ConsumerDeadLetter` (retry queue 30s TTL → main, DLQ after 5,
  replay by republish; handlers inbox-idempotent) wired into all 46
  consumer workers, nack-requeue-forever removed everywhere. Existing
  RabbitMQ queues must be deleted once before restart (inequivalent
  redeclare). RETURN offline consumer — Returns consumes offline RETURN
  → RECEIVED return + lines + ReturnReceived (quarantine/POS RETURNED),
  POS ingestion + FE capture now fail-closed without source sale id +
  scanned lines; ReturnedValue = capped total allocated by qty, tax
  split unknown offline (0, cases downstream, never guessed).
- **Frontend remaining waves:** S-E11.18 onboarding checklist
  (`/app/onboarding`, resumable; any-code demo verify removed —
  verification at identity-provider sign-in); S-E11.20 global search
  (`/app/search`, Ctrl-K routes there, module registry drives nav +
  search, entity routing phone/barcode/document, recents); S-E11.29
  audit (`/app/audit` chain verify + delivery trail); S-E11.30 a11y
  (skip link, focus-visible ring, live regions, 44px targets on new
  screens, contrast bump); S-E11.31 responsive/theme/print (light/dark
  toggle persisted, print styles); S-E11.32 i18n (en+hi framework, one
  en-IN money/date/qty formatter); S-E11.33 shell (env label from
  config, theme/language controls, registry nav — placeholder "Soon"
  nav removed); S-E11.34 perf (lookup cache + in-flight dedupe).
  Consolidated workbenches remain the pattern vs the 182-screen SCR
  catalogue — individual SCR screens beyond the workbenches are the
  honest partial (see below).
- **Permissions 95 → 97:** `integration.dispatch`,
  `integration.importexport`. Owner/Store Manager inherit.
  **Re-seed + re-login required.**
- **DDL:** idempotent Slice 14 block in `16_integration.sql`
  (webhook_delivery_attempts, import_job_rows, delivery/import/export
  columns, IMPORT_EXPORT + RETRYING/DEAD_LETTER checks); all 4 SQL
  copies md5-identical, run once on existing DBs.
- **Verification:** full `Anaya.sln` Release 0 warnings/0 errors (real
  path); reflection harness 41/41 (dispatcher lifecycle/backoff/DLQ/
  replay, signer verify/tamper/stale, routing patterns, 7 adapters
  NOT_CONFIGURED + fake contracts, import validation/partial-commit/
  dry-run/phone-first, export hash, DLQ budget, permissions 97);
  tests in code (Integration Slice14Tests, Identity catalog 97).
  Frontend: `tsc --noEmit` clean, Vitest 188/188 (6 new), ESLint clean
  on touched files, `next build` green incl. /app/integration, /search,
  /onboarding, /audit. `dotnet test` cannot run in this VM.
- **Partials flagged:** Slice 11 engine-enforcement wiring (approvals/
  workflows/numbering/calendar/data-scope/stock-gate/UoM/kit consumers)
  NOT in Slice 14 scope per plan — deferred honestly, unchanged.
  182-screen catalogue: consolidated workbenches per module, not 182
  individual SCR screens. Import commit stages rows + event; owning-
  service appliers (Catalog/Customer/Inventory) are the follow-on.
  Report-delivery intents can now route via webhooks; email/SMS sending
  still placeholder (no vendor). Search is registry + entity routing,
  no cross-entity server index. Hindi covers shell/shop-floor strings,
  not every screen. DLQ replay is RabbitMQ republish (runbook in
  INTEGRATION_EXIT_CHECK), no in-app DLQ browser for consumer queues.
- **Not verified live:** Postgres DDL/EF, RabbitMQ routing/DLQ/retry
  queues + queue-redeclare step, dispatcher HTTP to a real configured
  endpoint + signature verification by receiver, gateway routing to
  /integration/api/ops, permission re-seed, browser pages, offline
  RETURN end-to-end on a device. Live proof: INTEGRATION/RETURNS/POS
  exit-check Slice 14 addenda + FRONTEND_EXIT_CHECK.
- **Logical end:** Slices 1–14 built. Remaining program items are
  Babi decisions (e-commerce build-vs-buy, vendor freezes for the 7
  points, M01 sign-off, 17.8) + live proof on his machine + the future
  C# SLM agent phase. Checked in as `4589d259` (107 files); program
  close-out in STATUS.md + backlog plan (final docs commit).

## Live-proof fix — Identity login roles/permissions (2026-12-20)

First live login (Babi's machine, Keycloak + tenant Anaya Living)
minted a token with empty roles/permissions; seeding was correct.
Anonymous login/refresh run under `Tenancy:DefaultTenantId`, and
`GetWithRolesAsync`/`GetPermissionCodesForRolesAsync` were
tenant-filtered, so they matched nothing for real tenants. Both now
take `tenantId` explicitly with `IgnoreQueryFilters` + tenant
predicates (mirroring `GetStoreIdsAsync`); login/refresh pass
`user.TenantId`, authenticated callers the claim/user tenant.
EF-level regression `LoginRolesDbTests` (RequiresPostgres; not run in
VM — `dotnet test` cannot run here). Full solution Release 0/0.
Not yet checked in at writing; Babi approves check-in, then pulls,
rebuilds Identity, drops the `Tenancy__DefaultTenantId` workaround and
re-logins to confirm OWNER + permissions.

## Slice C — operations UI/backend (built 2026-12-26, not pushed)

- **Frontend:** allowlisted operations registry (`lib/operations-shared.ts`)
  + server-action gateway client (browser sends area/section/action ids,
  never URLs) + permission-gated, draft-resumable panels mounted on
  procurement (new `/app/procurement`), stock depth, warehouse, POS sell,
  orders, customers, finance, GST, planning, reporting. Covers supplier
  invoices/3-way match/returns/PO-GRN history; cycle counts,
  reservations/allocations release, batch recall, serial register;
  bin hierarchy tree, putaway/pick lifecycle, short-picks; X/Z +
  reprint, receipt reprint, bill discount/promotion, shift float,
  gift-card validate→capture, held-bill server recall; fulfilment
  pick/pack, channel/B2B/credit masters, settlement create/approve,
  pickup create, invoice/tracking lookup; customer ageing, merge
  picker (maker-checker), segment members, PERCENT coupons; statement
  manual match, dunning log, ITC eligibility both ways + reversal-due +
  mismatch, e-invoice/e-way NOT_CONFIGURED plainly; plans/forecasts/
  assortments, dashboard builder, weekly/monthly rollup recompute,
  schedule deactivate/reactivate.
- **Backend:** bin hierarchy (`parent_location_id` + `kind`
  ZONE/AISLE/RACK/SHELF/BIN, same-warehouse + cycle + child-delete
  guards); serial register (`serial_units`, status transitions,
  sold→RETURNED before restock, scrapped final); PRICE import applier
  (Pricing, via SetPriceCommand; skuId required, priceListCode or sole
  ACTIVE list) + SUPPLIER import applier (Procurement), both
  inbox-idempotent with per-row failures; G1 narrow anonymous gateway
  device routes (enrol/heartbeat/sync/ingestion, rate-limited, device
  credential validated in POS); G7 server version floor
  (`Pos:MinimumClientVersion` in offline policy response; client gate
  takes strongest of feed/server/config). SQL appends in
  `06_inventory.sql` + `07_warehouse.sql` (all copies) — run once.
- **Storefront:** loyalty redeem UI at checkout (balance, points input,
  use-max; BFF now forwards `loyaltyPointsToRedeem`), 429 rate-limit
  UX (Retry-After aware, cart-safe copy) on quote + place.
- **Verification:** frontend tsc clean, Vitest 242/242, ESLint clean on
  touched files, `next build` green incl. `/app/procurement`;
  storefront tsc clean, Vitest 38/38, ESLint clean, build green.
  Backend Release build + harness NOT run in this VM (no dotnet SDK on
  PATH this session) — Babi/parent must build `Anaya.sln` Release and
  run tests before push; new domain tests added
  (SliceCBinHierarchyTests, SliceCSerialTests).
- **Not pushed** — Slice B push approval still pending; parent batches.
