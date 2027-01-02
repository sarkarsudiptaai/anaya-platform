namespace Anaya.Identity.Domain;

/// <summary>
/// The platform permission catalog (blueprint section 8): 97 codes, seeded as one
/// permission row per code for every new tenant, plus the four standard roles and
/// their v1 mappings. Roles are just named bundles of these codes — a service
/// never checks a role name, only the <c>perm</c> claims in the JWT.
/// </summary>
public static class PermissionCatalog
{
    // Identity (6).
    public const string TenantsManage = "identity.tenants.manage";
    public const string UsersManage = "identity.users.manage";
    public const string RolesManage = "identity.roles.manage";
    public const string PermissionsManage = "identity.permissions.manage";
    public const string StoresManage = "identity.stores.manage";
    public const string ApprovalLimitsManage = "identity.approval-limits.manage";

    // Catalog.
    public const string CatalogRead = "catalog.read";
    public const string CatalogWrite = "catalog.write";

    // Pricing.
    public const string PricingRead = "pricing.read";
    public const string PricingWrite = "pricing.write";

    // Procurement.
    public const string ProcurementRead = "procurement.read";
    public const string ProcurementWrite = "procurement.write";

    // Production.
    public const string ProductionRead = "production.read";
    public const string ProductionWrite = "production.write";
    // Slice 13: WO costing close / variance.
    public const string ProductionCostingClose = "production.costing.close";

    // Inventory.
    public const string InventoryRead = "inventory.read";
    public const string InventoryWrite = "inventory.write";
    // Slice 8 inventory depth.
    public const string InventoryAdjustApproveHigh = "inventory.adjust.approve.high";
    public const string InventoryRecallManage = "inventory.recall.manage";
    public const string InventoryValuationRead = "inventory.valuation.read";

    // Warehouse.
    public const string WarehouseRead = "warehouse.read";
    public const string WarehouseWrite = "warehouse.write";

    // POS. PosWrite is the legacy coarse code (pre-Slice-3 tokens): it now
    // implies only pos.sell / pos.day.open / pos.sync.write at enforcement.
    public const string PosRead = "pos.read";
    public const string PosWrite = "pos.write";
    // Granular POS actions (Slice 3, S-E2.2). Discount/refund/drawer/reprint
    // are seeded now so roles are ready when Slice 6 wires those actions.
    public const string PosSell = "pos.sell";
    public const string PosDayOpen = "pos.day.open";
    public const string PosDayClose = "pos.day.close";
    public const string PosDayCloseOverride = "pos.day.close.override";
    public const string PosDayReopen = "pos.day.reopen";
    public const string PosVoid = "pos.void";
    public const string PosVoidApprove = "pos.void.approve";
    public const string PosDiscountOverride = "pos.discount.override";
    public const string PosRefund = "pos.refund";
    public const string PosDrawer = "pos.drawer";
    public const string PosReprint = "pos.reprint";
    public const string PosSyncWrite = "pos.sync.write";
    public const string PosSyncResolve = "pos.sync.resolve";
    public const string PosAuditRead = "pos.audit.read";
    public const string PosStoreUnrestricted = "pos.store.unrestricted";
    // Slice 4 device provisioning + fleet (S-E3.1/S-E3.4).
    public const string PosDeviceRead = "pos.device.read";
    public const string PosDeviceManage = "pos.device.manage";
    // Slice 5 bounded offline authority override + FAILED queue clear/export.
    public const string PosOfflineOverride = "pos.offline.override";
    // Slice 6 money authority + lifecycle.
    public const string PosPriceOverride = "pos.price.override";
    public const string PosTaxOverride = "pos.tax.override";
    public const string PosHold = "pos.hold";
    public const string PosTraining = "pos.training";
    // Slice 7 handheld scanning (S-E6.1–S-E6.9): task inbox + label queue.
    public const string PosHandheldRead = "pos.handheld.read";
    public const string PosHandheldManage = "pos.handheld.manage";
    public const string PosLabelPrint = "pos.label.print";
    // Slice 10 Part B: attach a customer to a COMPLETED walk-in sale
    // (retroactive earn) — manager action, audited; cashier attaches
    // pre-completion under pos.sell only.
    public const string PosCustomerAttach = "pos.customer.attach";

    // Orders.
    public const string OrdersRead = "orders.read";
    public const string OrdersWrite = "orders.write";
    // Slice 9 billing/delivery/settlement (E7). Legacy orders.write implies
    // billing/delivery writes at enforcement, never settlement approval.
    public const string OrdersBillingWrite = "orders.billing.write";
    public const string OrdersDeliveryWrite = "orders.delivery.write";
    public const string OrdersSettlementWrite = "orders.settlement.write";
    public const string OrdersSettlementApprove = "orders.settlement.approve";

    // Returns.
    public const string ReturnsRead = "returns.read";
    public const string ReturnsWrite = "returns.write";

    // Customer.
    public const string CustomerRead = "customer.read";
    public const string CustomerWrite = "customer.write";
    // Slice 10 Part A customer/loyalty (D-3 phone-first identity).
    // Till: quick-create, consent capture, points/coupon redeem, udhaar
    // transact. Manager: adjust, merge, privacy, campaigns, credit limit.
    public const string CustomerQuickCreate = "customer.quick-create";
    public const string CustomerConsentWrite = "customer.consent.write";
    public const string CustomerLoyaltyRedeem = "customer.loyalty.redeem";
    public const string CustomerLoyaltyAdjust = "customer.loyalty.adjust";
    public const string CustomerMerge = "customer.merge";
    public const string CustomerPrivacyManage = "customer.privacy.manage";
    public const string CustomerCampaignManage = "customer.campaign.manage";
    public const string CustomerCouponRedeem = "customer.coupon.redeem";
    public const string CustomerCreditManage = "customer.credit.manage";
    public const string CustomerCreditTransact = "customer.credit.transact";

    // Finance.
    public const string FinanceRead = "finance.read";
    public const string FinanceWrite = "finance.write";
    // Slice 12 simple traditional books: period close/lock, payment
    // approval (maker-checker checker), accounting export.
    public const string FinancePeriodManage = "finance.period.manage";
    public const string FinancePaymentApprove = "finance.payment.approve";
    public const string FinanceExport = "finance.export";

    // GST.
    public const string GstRead = "gst.read";
    public const string GstWrite = "gst.write";
    // Slice 12: filing a generated return, ITC matching/reversal.
    public const string GstFile = "gst.file";
    public const string GstItcManage = "gst.itc.manage";

    // Planning.
    public const string PlanningRead = "planning.read";
    public const string PlanningWrite = "planning.write";
    // Slice 13 deterministic engines: run forecast/replenishment, OTB commit.
    public const string PlanningEngineRun = "planning.engine.run";
    public const string PlanningOtbCommit = "planning.otb.commit";

    // Exceptions.
    public const string ExceptionsRead = "exceptions.read";
    public const string ExceptionsWrite = "exceptions.write";
    // Slice 13: detection-rule config; human approval of executions.
    public const string ExceptionsRuleManage = "exceptions.rule.manage";
    public const string ExceptionsExecuteApprove = "exceptions.execute.approve";

    // Reporting.
    public const string ReportingRead = "reporting.read";
    public const string ReportingWrite = "reporting.write";
    // Slice 13: snapshot recompute/schedules.
    public const string ReportingSnapshotManage = "reporting.snapshot.manage";

    // Slice 11 domain-agnostic platform (E9): config read for every role
    // (flags/labels evaluation), manage for owner/manager, approval act for
    // approvers. Re-seed + re-login required.
    public const string PlatformConfigRead = "platform.config.read";
    public const string PlatformConfigManage = "platform.config.manage";
    public const string PlatformApprovalAct = "platform.approval.act";

    /// <summary>
    /// Platform-owner permission (owner console across ALL tenants).
    /// Deliberately NOT in <see cref="All"/>: the catalog is seeded into every
    /// tenant and OWNER receives all of it, so listing this code there would
    /// let any tenant owner suspend/bill every other tenant. Grant it only in
    /// the dedicated platform-operator tenant (manual SQL in
    /// docs/OWNER_CONSOLE.md) or via an IdP claim mapping; tenant signup and
    /// sync-permissions never create it.
    /// </summary>
    public const string PlatformOwner = "platform.owner";

    // Integration.
    public const string IntegrationRead = "integration.read";
    public const string IntegrationWrite = "integration.write";
    // Slice 14: dispatch/replay + import/export pipeline operation.
    public const string IntegrationDispatch = "integration.dispatch";
    public const string IntegrationImportExport = "integration.importexport";

    /// <summary>All 97 codes (89 through Slice 12 + 6 Slice 13 engines).</summary>
    public static readonly IReadOnlyList<string> All = new[]
    {
        TenantsManage, UsersManage, RolesManage, PermissionsManage, StoresManage, ApprovalLimitsManage,
        CatalogRead, CatalogWrite,
        PricingRead, PricingWrite,
        ProcurementRead, ProcurementWrite,
        ProductionRead, ProductionWrite, ProductionCostingClose,
        InventoryRead, InventoryWrite, InventoryAdjustApproveHigh, InventoryRecallManage,
        InventoryValuationRead,
        WarehouseRead, WarehouseWrite,
        PosRead, PosWrite, PosSell, PosDayOpen, PosDayClose, PosDayCloseOverride,
        PosDayReopen, PosVoid, PosVoidApprove, PosDiscountOverride, PosRefund,
        PosDrawer, PosReprint, PosSyncWrite, PosSyncResolve, PosAuditRead,
        PosStoreUnrestricted, PosDeviceRead, PosDeviceManage, PosOfflineOverride,
        PosPriceOverride, PosTaxOverride, PosHold, PosTraining,
        PosHandheldRead, PosHandheldManage, PosLabelPrint, PosCustomerAttach,
        OrdersRead, OrdersWrite, OrdersBillingWrite, OrdersDeliveryWrite,
        OrdersSettlementWrite, OrdersSettlementApprove,
        ReturnsRead, ReturnsWrite,
        CustomerRead, CustomerWrite, CustomerQuickCreate, CustomerConsentWrite,
        CustomerLoyaltyRedeem, CustomerLoyaltyAdjust, CustomerMerge,
        CustomerPrivacyManage, CustomerCampaignManage, CustomerCouponRedeem,
        CustomerCreditManage, CustomerCreditTransact,
        FinanceRead, FinanceWrite, FinancePeriodManage, FinancePaymentApprove,
        FinanceExport,
        GstRead, GstWrite, GstFile, GstItcManage,
        PlanningRead, PlanningWrite, PlanningEngineRun, PlanningOtbCommit,
        ExceptionsRead, ExceptionsWrite, ExceptionsRuleManage, ExceptionsExecuteApprove,
        ReportingRead, ReportingWrite, ReportingSnapshotManage,
        PlatformConfigRead, PlatformConfigManage, PlatformApprovalAct,
        IntegrationRead, IntegrationWrite, IntegrationDispatch, IntegrationImportExport,
    };

    // Standard roles (v1 mapping — changeable later via SetRolePermissions).
    public const string OwnerCode = "OWNER";
    public const string StoreManagerCode = "STORE_MANAGER";
    public const string CashierCode = "CASHIER";
    public const string StockKeeperCode = "STOCK_KEEPER";

    public const string OwnerName = "Owner";
    public const string StoreManagerName = "Store Manager";
    public const string CashierName = "Cashier";
    public const string StockKeeperName = "Stock Keeper";

    /// <summary>All 97 codes.</summary>
    public static readonly IReadOnlyList<string> OwnerPermissions = All;

    /// <summary>All except the four identity.*.manage codes for tenants, users, roles and permissions.</summary>
    public static readonly IReadOnlyList<string> StoreManagerPermissions = All
        .Where(c => c != TenantsManage && c != UsersManage && c != RolesManage && c != PermissionsManage)
        .ToList();

    /// <summary>Cashier can sell and open the day, but cannot void, close,
    /// override, resolve sync conflicts or read the audit log (S-E2.2).</summary>
    public static readonly IReadOnlyList<string> CashierPermissions = new[]
    {
        PosRead, PosSell, PosDayOpen, PosSyncWrite, PosHold, PosDrawer,
        PosHandheldRead, PosLabelPrint,
        OrdersRead, ReturnsRead, ReturnsWrite,
        CustomerRead, CustomerQuickCreate, CustomerConsentWrite,
        CustomerLoyaltyRedeem, CustomerCouponRedeem, CustomerCreditTransact,
        InventoryRead, CatalogRead, PlatformConfigRead,
    };

    public static readonly IReadOnlyList<string> StockKeeperPermissions = new[]
    {
        InventoryRead, InventoryWrite, InventoryValuationRead, WarehouseRead, WarehouseWrite, CatalogRead, ProcurementRead, ProductionRead,
        PosHandheldRead, PosHandheldManage, PosLabelPrint, PlatformConfigRead,
    };

    /// <summary>One standard role definition: its code, display name and v1 permission set.</summary>
    public sealed record StandardRoleDefinition(string Code, string Name, IReadOnlyList<string> Permissions);

    public static readonly IReadOnlyList<StandardRoleDefinition> StandardRoles = new[]
    {
        new StandardRoleDefinition(OwnerCode, OwnerName, OwnerPermissions),
        new StandardRoleDefinition(StoreManagerCode, StoreManagerName, StoreManagerPermissions),
        new StandardRoleDefinition(CashierCode, CashierName, CashierPermissions),
        new StandardRoleDefinition(StockKeeperCode, StockKeeperName, StockKeeperPermissions),
    };

    /// <summary>The module part of a code (<c>catalog</c> in <c>catalog.read</c>).</summary>
    public static string ModuleFor(string code) => code.Split('.')[0];

    /// <summary>
    /// A readable display name derived from the code, used when seeding permission
    /// rows (e.g. <c>identity.tenants.manage</c> becomes "Identity — Tenants (Manage)").
    /// </summary>
    public static string DisplayNameFor(string code)
    {
        var parts = code.Split('.');
        var module = ModuleDisplay(parts[0]);
        if (parts.Length == 2)
        {
            return $"{module} ({ActionDisplay(parts[1])})";
        }

        return parts.Length == 3
            ? $"{module} — {ResourceDisplay(parts[1])} ({ActionDisplay(parts[2])})"
            : $"{module} — {string.Join(" ", parts[1..].Select(Capitalize))}";
    }

    private static string ModuleDisplay(string module) => module switch
    {
        "identity" => "Identity",
        "catalog" => "Catalog",
        "pricing" => "Pricing",
        "procurement" => "Procurement",
        "production" => "Production",
        "inventory" => "Inventory",
        "warehouse" => "Warehouse",
        "pos" => "POS",
        "orders" => "Orders",
        "returns" => "Returns",
        "customer" => "Customer",
        "finance" => "Finance",
        "gst" => "GST",
        "planning" => "Planning",
        "exceptions" => "Exceptions",
        "reporting" => "Reporting",
        "integration" => "Integration",
        "platform" => "Platform",
        _ => Capitalize(module),
    };

    private static string ResourceDisplay(string resource) => resource switch
    {
        "tenants" => "Tenants",
        "users" => "Users",
        "roles" => "Roles",
        "permissions" => "Permissions",
        "stores" => "Stores",
        "approval-limits" => "Approval Limits",
        _ => Capitalize(resource),
    };

    private static string ActionDisplay(string action) => action switch
    {
        "read" => "Read",
        "write" => "Write",
        "manage" => "Manage",
        _ => Capitalize(action),
    };

    private static string Capitalize(string value) =>
        value.Length == 0 ? value : char.ToUpperInvariant(value[0]) + value[1..];
}
