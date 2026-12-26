// Slice C operations workbenches: one allowlisted section registry drives
// every module panel. The server action only ever calls paths defined
// here (never a client-supplied URL), each section is permission-gated
// to mirror the backend, and rows render live data only — an
// unreachable/forbidden service is labelled, never shown as empty.
export type OpsField = {
  name: string; label: string; type?: 'text' | 'number' | 'date' | 'select';
  options?: string[]; required?: boolean; placeholder?: string;
};
export type OpsAction = {
  id: string; label: string; method: 'GET' | 'POST' | 'PUT' | 'DELETE';
  path: string; // {id} = row id, {code} = row code/serialNumber
  permission: string; fields?: OpsField[]; confirm?: string;
  // fields whose values come from the row instead of an input
  fromRow?: Record<string, string>;
};
export type OpsSection = {
  id: string; title: string; hint: string; permission: string;
  listPath: string; // GET, may contain {field} filled from lookup inputs
  lookupFields?: OpsField[];
  create?: { label: string; path: string; permission: string; fields: OpsField[] };
  actions?: OpsAction[];
  note?: string;
};
export type OpsArea =
  | 'procurement' | 'inventory' | 'warehouse' | 'pos' | 'orders'
  | 'customer' | 'finance' | 'gst' | 'planning' | 'reporting';

const f = (name: string, label: string, extra: Partial<OpsField> = {}): OpsField =>
  ({ name, label, ...extra });
const num = (name: string, label: string, required = false) =>
  f(name, label, { type: 'number', required });
const req = (name: string, label: string) => f(name, label, { required: true });
const act = (id: string, label: string, path: string, permission: string,
  extra: Partial<OpsAction> = {}): OpsAction =>
  ({ id, label, method: 'POST', path, permission, ...extra });

export const OPS_SECTIONS: Record<OpsArea, OpsSection[]> = {
  procurement: [
    {
      id: 'supplier-invoices', title: 'Supplier invoices & 3-way match',
      hint: 'Record the supplier bill, match it to the GRN (PO + GRN + invoice), approve, then mark paid. Variances stay visible on the match record.',
      permission: 'procurement.read',
      listPath: '/procurement/api/supplier-invoices?page=1&pageSize=50',
      create: {
        label: 'Record supplier invoice', path: '/procurement/api/supplier-invoices',
        permission: 'procurement.write',
        fields: [req('invoiceNumber', 'Invoice number'), req('supplierId', 'Supplier ID'),
          f('poId', 'Purchase order ID (optional)'),
          f('invoiceDate', 'Invoice date', { type: 'date', required: true }),
          num('amount', 'Amount ₹', true), num('taxAmount', 'Tax ₹', true)],
      },
      actions: [
        act('match', 'Match to GRN (3-way)', '/procurement/api/supplier-invoices/{id}/match',
          'procurement.write', { fields: [req('grnId', 'GRN ID')] }),
        act('approve', 'Approve', '/procurement/api/supplier-invoices/{id}/approve', 'procurement.write'),
        act('paid', 'Mark paid', '/procurement/api/supplier-invoices/{id}/mark-paid', 'procurement.write'),
      ],
    },
    {
      id: 'three-way', title: '3-way match results',
      hint: 'PO vs GRN vs invoice outcomes with tolerance variances. Resolve only after checking the variance.',
      permission: 'procurement.read',
      listPath: '/procurement/api/three-way-matches?page=1&pageSize=50',
      actions: [act('resolve', 'Resolve', '/procurement/api/three-way-matches/{id}/resolve',
        'procurement.write', { confirm: 'Resolve this match? The variance stays on record.' })],
    },
    {
      id: 'supplier-returns', title: 'Supplier returns',
      hint: 'Return damaged/short goods against the GRN they arrived on.',
      permission: 'procurement.read',
      listPath: '/procurement/api/supplier-returns?page=1&pageSize=50',
      create: {
        label: 'Raise supplier return', path: '/procurement/api/supplier-returns',
        permission: 'procurement.write',
        fields: [req('grnId', 'GRN ID'), req('skuId', 'SKU ID'), num('qty', 'Qty', true),
          req('reasonCode', 'Reason code')],
      },
      actions: [
        act('approve', 'Approve', '/procurement/api/supplier-returns/{id}/approve', 'procurement.write'),
        act('complete', 'Complete (goods sent back)', '/procurement/api/supplier-returns/{id}/complete', 'procurement.write'),
      ],
    },
    {
      id: 'po-history', title: 'Purchase order history',
      hint: 'Every PO with status — open one in Receive stock to goods-receive against it.',
      permission: 'procurement.read',
      listPath: '/procurement/api/purchase-orders?page=1&pageSize=50',
      actions: [
        act('submit', 'Submit', '/procurement/api/purchase-orders/{id}/submit', 'procurement.write'),
        act('approve', 'Approve', '/procurement/api/purchase-orders/{id}/approve', 'procurement.write'),
        act('close', 'Close', '/procurement/api/purchase-orders/{id}/close', 'procurement.write'),
        act('cancel', 'Cancel', '/procurement/api/purchase-orders/{id}/cancel', 'procurement.write',
          { confirm: 'Cancel this purchase order?' }),
      ],
    },
    {
      id: 'grn-history', title: 'GRN history',
      hint: 'Goods receipts with QC state. Posting a GRN moves stock in — do it from Receive stock after QC.',
      permission: 'procurement.read',
      listPath: '/procurement/api/goods-receipts?page=1&pageSize=50',
      actions: [
        act('qc', 'Submit for QC', '/procurement/api/goods-receipts/{id}/submit-for-qc', 'procurement.write'),
        act('post', 'Post (stock in)', '/procurement/api/goods-receipts/{id}/post', 'procurement.write',
          { confirm: 'Post this GRN? Stock will move in.' }),
        act('reject', 'Reject', '/procurement/api/goods-receipts/{id}/reject', 'procurement.write'),
      ],
    },
    {
      id: 'suppliers', title: 'Suppliers',
      hint: 'Supplier master. PRICE and SUPPLIER import files apply through Integration → Import centre (appliers live since Slice C).',
      permission: 'procurement.read',
      listPath: '/procurement/api/suppliers?page=1&pageSize=50',
      create: {
        label: 'Add supplier', path: '/procurement/api/suppliers', permission: 'procurement.write',
        fields: [req('code', 'Code'), req('name', 'Name'), f('gstin', 'GSTIN'),
          f('paymentTerms', 'Payment terms')],
      },
      actions: [act('deactivate', 'Deactivate', '/procurement/api/suppliers/{id}/deactivate', 'procurement.write')],
    },
  ],
  inventory: [
    {
      id: 'cycle-counts', title: 'Cycle counts',
      hint: 'Count a store section blind, recount variances (different person), then post. Posting adjusts stock to counted qty.',
      permission: 'inventory.read',
      listPath: '/inventory/api/cycle-counts?page=1&pageSize=50',
      create: {
        label: 'Start a cycle count', path: '/inventory/api/cycle-counts', permission: 'inventory.write',
        fields: [req('storeId', 'Store ID'), f('countDate', 'Count date', { type: 'date', required: true })],
      },
      actions: [
        act('start', 'Start counting', '/inventory/api/cycle-counts/{id}/start', 'inventory.write'),
        act('add-line', 'Add counted line', '/inventory/api/cycle-counts/{id}/lines', 'inventory.write',
          { fields: [req('skuId', 'SKU ID'), num('systemQty', 'System qty', true), num('countedQty', 'Counted qty', true)] }),
        act('complete', 'Complete count', '/inventory/api/cycle-counts/{id}/complete', 'inventory.write'),
        act('post', 'Post adjustments', '/inventory/api/cycle-counts/{id}/post', 'inventory.write',
          { confirm: 'Post this count? Stock adjusts to the counted quantities.' }),
      ],
    },
    {
      id: 'reservations', title: 'Reservations',
      hint: 'Stock held for orders/channels. Release frees ATP immediately; partial release frees part.',
      permission: 'inventory.read',
      listPath: '/inventory/api/reservations?page=1&pageSize=50',
      actions: [
        act('release', 'Release', '/inventory/api/reservations/{id}/release', 'inventory.write'),
        act('partial', 'Partial release', '/inventory/api/reservations/{id}/partial-release',
          'inventory.write', { fields: [num('qty', 'Qty to release', true)] }),
        act('consume', 'Consume', '/inventory/api/reservations/{id}/consume', 'inventory.write'),
      ],
    },
    {
      id: 'allocations', title: 'Allocations',
      hint: 'Store-to-store / channel allocations: approve → dispatch (in-transit) → confirm receipt. No teleporting stock.',
      permission: 'inventory.read',
      listPath: '/inventory/api/allocations?page=1&pageSize=50',
      actions: [
        act('approve', 'Approve', '/inventory/api/allocations/{id}/approve', 'inventory.write'),
        act('dispatch', 'Dispatch', '/inventory/api/allocations/{id}/dispatch', 'inventory.write'),
        act('receipt', 'Confirm receipt', '/inventory/api/allocations/{id}/confirm-receipt', 'inventory.write'),
        act('complete', 'Complete', '/inventory/api/allocations/{id}/complete', 'inventory.write'),
        act('cancel', 'Cancel', '/inventory/api/allocations/{id}/cancel', 'inventory.write'),
      ],
    },
    {
      id: 'batches', title: 'Batches & recall',
      hint: 'Recall quarantines every balance of the batch and traces where it went. It cannot be undone from here.',
      permission: 'inventory.read',
      listPath: '/inventory/api/batches?page=1&pageSize=50',
      create: {
        label: 'Register batch', path: '/inventory/api/batches', permission: 'inventory.write',
        fields: [req('skuId', 'SKU ID'), req('batchCode', 'Batch code'),
          f('manufacturingDate', 'Manufactured', { type: 'date' }),
          f('expiryDate', 'Expiry', { type: 'date' })],
      },
      actions: [
        act('recall', 'Recall batch', '/inventory/api/batches/{id}/recall', 'inventory.recall.manage',
          { confirm: 'Recall this batch? All its stock is quarantined everywhere.' }),
        act('status', 'Set status', '/inventory/api/batches/{id}/status', 'inventory.write',
          { fields: [f('status', 'Status', { type: 'select', required: true, options: ['ACTIVE', 'QUARANTINE', 'EXPIRED', 'RECALLED'] })] }),
      ],
    },
    {
      id: 'serials', title: 'Serial tracking',
      hint: 'One row per serialised unit (phones, appliances). Search by serial; sold units must return before restocking.',
      permission: 'inventory.read',
      listPath: '/inventory/api/serial-units?page=1&pageSize=50',
      create: {
        label: 'Register serial', path: '/inventory/api/serial-units', permission: 'inventory.write',
        fields: [req('skuId', 'SKU ID'), req('serialNumber', 'Serial number'),
          f('storeId', 'Store ID'), f('batchId', 'Batch ID'), f('reference', 'Reference (GRN/bill)')],
      },
      actions: [
        act('transition', 'Move / change status', '/inventory/api/serial-units/{id}/transition',
          'inventory.write', {
            fields: [f('status', 'New status', {
              type: 'select', required: true,
              options: ['IN_STOCK', 'RESERVED', 'SOLD', 'RETURNED', 'QUARANTINE', 'SCRAPPED'],
            }), f('storeId', 'Store ID'), f('reference', 'Reference')],
          }),
      ],
    },
  ],
  warehouse: [
    {
      id: 'bins', title: 'Bin hierarchy (zone → aisle → rack → shelf → bin)',
      hint: 'Locations nest under a parent in the same warehouse. A bin with children cannot be deleted; cycles are refused.',
      permission: 'warehouse.read',
      listPath: '/warehouse/api/storage-locations?page=1&pageSize=100',
      create: {
        label: 'Add location / bin', path: '/warehouse/api/storage-locations', permission: 'warehouse.write',
        fields: [req('warehouseId', 'Warehouse ID'), req('code', 'Code'), f('zone', 'Zone label'),
          f('kind', 'Kind', { type: 'select', options: ['ZONE', 'AISLE', 'RACK', 'SHELF', 'BIN'] }),
          f('parentLocationId', 'Parent location ID'), num('capacity', 'Capacity')],
      },
      actions: [
        act('reparent', 'Reparent / reclassify', '/warehouse/api/storage-locations/{id}',
          'warehouse.write', {
            method: 'PUT',
            fields: [f('zone', 'Zone label'), num('capacity', 'Capacity'),
              f('parentLocationId', 'Parent location ID'),
              f('kind', 'Kind', { type: 'select', options: ['ZONE', 'AISLE', 'RACK', 'SHELF', 'BIN'] })],
          }),
        act('delete', 'Delete', '/warehouse/api/storage-locations/{id}', 'warehouse.write',
          { method: 'DELETE', confirm: 'Delete this location?' }),
      ],
    },
    {
      id: 'putaways', title: 'Putaway lifecycle',
      hint: 'Dock → bin: start, add lines (SKU + bin + qty), complete. Completion is the stock-location truth.',
      permission: 'warehouse.read',
      listPath: '/warehouse/api/putaways?page=1&pageSize=50',
      create: {
        label: 'New putaway', path: '/warehouse/api/putaways', permission: 'warehouse.write',
        fields: [req('grnId', 'GRN ID'), req('warehouseId', 'Warehouse ID'),
          f('putawayDate', 'Date', { type: 'date' })],
      },
      actions: [
        act('start', 'Start', '/warehouse/api/putaways/{id}/start', 'warehouse.write'),
        act('line', 'Add line', '/warehouse/api/putaways/{id}/lines', 'warehouse.write',
          { fields: [req('skuId', 'SKU ID'), req('locationId', 'Bin / location ID'), num('qty', 'Qty', true)] }),
        act('complete', 'Complete', '/warehouse/api/putaways/{id}/complete', 'warehouse.write'),
      ],
    },
    {
      id: 'picks', title: 'Pick lifecycle',
      hint: 'Bin → dispatch: start, scan/add picked lines, complete. Short picks raise exceptions, never silent zeroes.',
      permission: 'warehouse.read',
      listPath: '/warehouse/api/picks?page=1&pageSize=50',
      create: {
        label: 'New pick', path: '/warehouse/api/picks', permission: 'warehouse.write',
        fields: [req('orderId', 'Order ID'), req('warehouseId', 'Warehouse ID')],
      },
      actions: [
        act('start', 'Start', '/warehouse/api/picks/{id}/start', 'warehouse.write'),
        act('scan', 'Scan pick', '/warehouse/api/picks/{id}/scan', 'warehouse.write',
          { fields: [req('skuId', 'SKU ID'), num('qty', 'Qty picked', true), f('locationCode', 'Bin code scanned')] }),
        act('complete', 'Complete', '/warehouse/api/picks/{id}/complete', 'warehouse.write'),
        act('cancel', 'Cancel', '/warehouse/api/picks/{id}/cancel', 'warehouse.write'),
      ],
    },
    {
      id: 'short-picks', title: 'Short-pick exceptions',
      hint: 'Picks that could not be filled in full, awaiting a human resolution.',
      permission: 'warehouse.read',
      listPath: '/warehouse/api/work/short-pick-exceptions',
      actions: [act('resolve', 'Resolve', '/warehouse/api/work/short-pick-exceptions/{id}/resolve',
        'warehouse.write', { fields: [req('resolution', 'Resolution')] })],
    },
  ],
  pos: [
    {
      id: 'held-sales', title: 'Held bills (server-side, any till)',
      hint: 'Held carts live on the server: refresh, switch device, or hand over — recall with the code into an open day session.',
      permission: 'pos.hold',
      listPath: '/pos/api/lifecycle/held-sales?storeId={storeId}',
      lookupFields: [req('storeId', 'Store ID')],
      actions: [act('recall', 'Recall into session', '/pos/api/sales/{id}/recall', 'pos.hold',
        { fields: [req('recallCode', 'Recall code'), f('targetDaySessionId', 'Open day session ID')] })],
    },
    {
      id: 'sales', title: 'Recent bills — reprint, discount, promotion',
      hint: 'Receipt reprint is permission-gated and audited. Bill discount/promotion apply before completion; completed bills are immutable.',
      permission: 'pos.read',
      listPath: '/pos/api/sales?page=1&pageSize=30',
      actions: [
        act('reprint', 'Reprint receipt', '/pos/api/sales/{id}/receipt/reprint', 'pos.reprint'),
        act('discount', 'Bill discount', '/pos/api/sales/{id}/bill-discount', 'pos.sell',
          { fields: [num('amount', 'Discount ₹', true), req('reasonCode', 'Reason code')] }),
        act('promotion', 'Apply promotion', '/pos/api/sales/{id}/promotion', 'pos.sell',
          { fields: [req('promotionCode', 'Promotion code')] }),
        act('hold', 'Hold bill', '/pos/api/sales/{id}/hold', 'pos.hold',
          { fields: [req('reason', 'Reason'), req('recallCode', 'Recall code')] }),
      ],
    },
    {
      id: 'gift-cards', title: 'Gift-card tender (validate, then capture)',
      hint: 'At the till: validate the card for the tender amount first; capture redeems it against the bill. Never tender an unvalidated card.',
      permission: 'finance.read',
      listPath: '/finance/api/books/gift-cards',
      actions: [
        act('validate', 'Validate for amount', '/finance/api/books/gift-cards/{code}/validate?amount={amount}',
          'finance.read', { method: 'GET', fields: [num('amount', 'Tender ₹', true)] }),
        act('capture', 'Capture (redeem)', '/finance/api/books/gift-cards/{code}/redeem',
          'finance.write', {
            fields: [num('amount', 'Tender ₹', true), f('saleId', 'Bill / sale ID'),
              f('reference', 'Reference')],
            confirm: 'Capture this gift-card tender? The balance reduces immediately.',
          }),
      ],
      note: 'Validate is read-only; capture is the money movement.',
    },
    {
      id: 'xz-reports', title: 'X / Z reports',
      hint: 'X is a mid-day snapshot (no close); Z is the immutable day-close snapshot. Enter the day session ID.',
      permission: 'pos.read',
      listPath: '/pos/api/lifecycle/day-sessions/{daySessionId}/x-report',
      lookupFields: [req('daySessionId', 'Day session ID')],
      actions: [
        act('z', 'View Z report', '/pos/api/lifecycle/day-sessions/{daySessionId}/z-report',
          'pos.read', { method: 'GET' }),
        act('z-reprint', 'Reprint Z (duplicate marked)',
          '/pos/api/lifecycle/day-sessions/{daySessionId}/z-report/reprint', 'pos.reprint'),
      ],
    },
    {
      id: 'shifts', title: 'Shift float & handover',
      hint: 'Open a shift with its counted float; close with the handover count so the next cashier starts blind-checked.',
      permission: 'pos.read',
      listPath: '/pos/api/day-sessions?page=1&pageSize=20',
      create: {
        label: 'Open shift', path: '/pos/api/lifecycle/shifts', permission: 'pos.day.open',
        fields: [req('daySessionId', 'Day session ID'), num('openingFloat', 'Opening float ₹', true)],
      },
      note: 'X/Z reports and Z reprint live on Close the day; shift close needs the shift ID from the till session.',
    },
  ],
  orders: [
    {
      id: 'fulfilments', title: 'Fulfilment pick / pack',
      hint: 'Create the fulfilment for an order, record picked quantities (short picks stay visible), pack, dispatch.',
      permission: 'orders.read',
      listPath: '/orders/api/fulfilments?page=1&pageSize=50',
      create: {
        label: 'New fulfilment', path: '/orders/api/fulfilments', permission: 'orders.write',
        fields: [req('orderId', 'Order ID'), f('warehouseId', 'Warehouse ID')],
      },
      actions: [
        act('line', 'Add line', '/orders/api/fulfilments/{id}/lines', 'orders.write',
          { fields: [req('orderLineId', 'Order line ID'), num('qty', 'Qty', true)] }),
        act('picked', 'Mark picked', '/orders/api/fulfilments/{id}/picked', 'orders.write'),
        act('packed', 'Mark packed', '/orders/api/fulfilments/{id}/packed', 'orders.write'),
        act('dispatch', 'Dispatch', '/orders/api/fulfilments/{id}/dispatch', 'orders.write'),
        act('delivered', 'Mark delivered', '/orders/api/fulfilments/{id}/delivered', 'orders.write'),
        act('cancel', 'Cancel', '/orders/api/fulfilments/{id}/cancel', 'orders.write'),
      ],
    },
    {
      id: 'channels', title: 'Channel masters',
      hint: 'Where orders come from (store, phone, marketplace placeholder). No channel vendor is configured.',
      permission: 'orders.read',
      listPath: '/orders/api/channels?page=1&pageSize=50',
      create: {
        label: 'Add channel', path: '/orders/api/channels', permission: 'orders.write',
        fields: [req('code', 'Code'), req('name', 'Name')],
      },
    },
    {
      id: 'b2b', title: 'B2B customers & credit',
      hint: 'Trade customers with credit limits. Block stops new credit orders immediately.',
      permission: 'orders.read',
      listPath: '/orders/api/b2b-customers?page=1&pageSize=50',
      create: {
        label: 'Add B2B customer', path: '/orders/api/b2b-customers', permission: 'orders.write',
        fields: [req('code', 'Code'), req('legalName', 'Legal name'), f('gstin', 'GSTIN'),
          num('creditLimit', 'Credit limit ₹', true), f('paymentTerms', 'Payment terms')],
      },
      actions: [
        act('block', 'Block', '/orders/api/b2b-customers/{id}/block', 'orders.write'),
        act('unblock', 'Unblock', '/orders/api/b2b-customers/{id}/unblock', 'orders.write'),
      ],
    },
    {
      id: 'credit-checks', title: 'Credit checks',
      hint: 'Run a credit check against an order before confirming on credit.',
      permission: 'orders.read',
      listPath: '/orders/api/credit-checks?page=1&pageSize=50',
      create: {
        label: 'Run credit check', path: '/orders/api/credit-checks', permission: 'orders.write',
        fields: [req('orderId', 'Order ID'), num('requestedAmount', 'Requested ₹')],
      },
    },
    {
      id: 'settlements', title: 'Courier settlements',
      hint: 'Create from COD collections, approve maker-checker style. Amounts must reconcile to collections.',
      permission: 'orders.read',
      listPath: '/orders/api/settlements?page=1&pageSize=50',
      create: {
        label: 'Create settlement', path: '/orders/api/settlements',
        permission: 'orders.settlement.write',
        fields: [req('courier', 'Courier'), req('remittanceReference', 'Remittance reference'),
          num('remittedAmount', 'Remitted ₹', true), num('courierChargePayable', 'Courier charge ₹', true),
          req('codCollectionIds', 'COD collection IDs (comma-separated)')],
      },
      actions: [act('approve', 'Approve settlement', '/orders/api/settlements/{id}/approve',
        'orders.settlement.approve')],
    },
    {
      id: 'pickups', title: 'Pickup requests',
      hint: 'Returns/exchange pickups from the customer. Create here, confirm picked-up on the order screen.',
      permission: 'orders.read',
      listPath: '/orders/api/pickups?page=1&pageSize=50',
      create: {
        label: 'Create pickup', path: '/orders/api/pickups', permission: 'orders.delivery.write',
        fields: [req('orderId', 'Order ID'),
          f('pickupType', 'Type', { type: 'select', required: true, options: ['RETURN', 'EXCHANGE'] }),
          f('address', 'Address'), f('phone', 'Phone'), f('courier', 'Courier')],
      },
    },
    {
      id: 'order-docs', title: 'Order invoice & tracking lookup',
      hint: 'Enter an order ID to see its tax invoice or tracking timeline exactly as the server holds it.',
      permission: 'orders.read',
      listPath: '/orders/api/orders/{orderId}/tracking',
      lookupFields: [req('orderId', 'Order ID')],
    },
  ],
  customer: [
    {
      id: 'ageing', title: 'Udhaar ageing (per customer)',
      hint: 'Enter a customer ID: outstanding split into current / 1–30 / 31–60 / 61–90 / 90+ day buckets.',
      permission: 'customer.read',
      listPath: '/customer/api/customers/{customerId}/credit/ageing',
      lookupFields: [req('customerId', 'Customer ID')],
    },
    {
      id: 'merge', title: 'Merge duplicate customers',
      hint: 'Phone-first identity: on the duplicate row, enter the survivor + a second-person approver. Loyalty/udhaar move; the duplicate becomes a tombstone.',
      permission: 'customer.read',
      listPath: '/customer/api/customers?page=1&pageSize=50',
      actions: [act('merge', 'Merge this duplicate away', '/customer/api/customers/{id}/merge',
        'customer.merge', {
          fields: [req('survivorCustomerId', 'Surviving customer ID'),
            req('approverId', 'Approver user ID (second person)'), req('reason', 'Reason')],
          confirm: 'Merge this customer into the survivor? This cannot be undone.',
        })],
    },
    {
      id: 'segments', title: 'Segments & members',
      hint: 'Rule-based segments (tier, points, recency). Members are evaluated live — consent is respected.',
      permission: 'customer.campaign.manage',
      listPath: '/customer/api/customer-segments?page=1&pageSize=50',
      create: {
        label: 'Create segment', path: '/customer/api/customer-segments',
        permission: 'customer.campaign.manage',
        fields: [req('name', 'Name'), f('tier', 'Tier'), num('minPoints', 'Min points'),
          num('maxPoints', 'Max points'), num('lastPurchaseWithinDays', 'Bought within days'),
          num('noPurchaseForDays', 'No purchase for days')],
      },
      actions: [act('members', 'View members', '/customer/api/customer-segments/{id}/members',
        'customer.campaign.manage', { method: 'GET' })],
    },
    {
      id: 'campaigns', title: 'Campaigns & PERCENT coupons',
      hint: 'Coupon value type FLAT (₹ off) or PERCENT (% off, capped by max discount). Issue coupons to segment members, then activate.',
      permission: 'customer.campaign.manage',
      listPath: '/customer/api/campaigns?page=1&pageSize=50',
      create: {
        label: 'Create campaign', path: '/customer/api/campaigns',
        permission: 'customer.campaign.manage',
        fields: [req('name', 'Name'), req('segmentId', 'Segment ID'),
          f('couponValueType', 'Coupon type', { type: 'select', required: true, options: ['PERCENT', 'FLAT'] }),
          num('couponValue', 'Value (% or ₹)', true), num('minBillAmount', 'Min bill ₹'),
          num('maxDiscount', 'Max discount ₹ (PERCENT cap)'),
          num('couponValidityDays', 'Validity days'), f('codePrefix', 'Code prefix')],
      },
      actions: [
        act('activate', 'Activate', '/customer/api/campaigns/{id}/activate', 'customer.campaign.manage'),
        act('issue', 'Issue coupons', '/customer/api/campaigns/{id}/issue-coupons', 'customer.campaign.manage'),
        act('end', 'End', '/customer/api/campaigns/{id}/end', 'customer.campaign.manage'),
      ],
    },
    {
      id: 'coupons', title: 'Coupons',
      hint: 'Issued coupons with status. Validate/redeem happens at the till against the bill.',
      permission: 'customer.read',
      listPath: '/customer/api/coupons?page=1&pageSize=50',
    },
  ],
  finance: [
    {
      id: 'statement', title: 'Bank statement — manual match',
      hint: 'Auto-match first, then match leftover lines by hand to a settlement or payment. Unmatched lines stay queued, never forced.',
      permission: 'finance.read',
      listPath: '/finance/api/books/statement-lines',
      actions: [
        act('match', 'Match manually', '/finance/api/books/statement-lines/{id}/match',
          'finance.write', { fields: [f('settlementId', 'Settlement ID'), f('paymentId', 'Payment ID'), f('note', 'Note')] }),
      ],
      note: 'Import + auto-match are in the books panel above.',
    },
    {
      id: 'dunning', title: 'Dunning (payment reminders log)',
      hint: 'Record a reminder against an overdue receivable. No message is sent — sending needs a configured vendor (NOT_CONFIGURED).',
      permission: 'finance.read',
      listPath: '/finance/api/books/dunning',
      create: {
        label: 'Log dunning reminder', path: '/finance/api/books/dunning', permission: 'finance.write',
        fields: [req('receivableId', 'Receivable ID'),
          f('channel', 'Channel', { type: 'select', required: true, options: ['CALL', 'WHATSAPP', 'SMS', 'EMAIL', 'VISIT'] }),
          req('note', 'Note')],
      },
    },
    {
      id: 'ageing', title: 'AP / AR ageing',
      hint: 'Payables and receivables by age bucket, straight from the books.',
      permission: 'finance.read',
      listPath: '/finance/api/books/ageing',
    },
  ],
  gst: [
    {
      id: 'itc', title: 'ITC claims & eligibility (both ways)',
      hint: 'Mark a claim eligible or blocked; blocked/reversed ITC leaves the credit pool. 180-day reversal-due list is below.',
      permission: 'gst.read',
      listPath: '/gst/api/gst-books/itc/claims',
      actions: [
        act('eligible', 'Mark eligible', '/gst/api/gst-books/itc/claims/{id}/eligibility',
          'gst.itc.manage', { fields: [f('eligibility', 'Eligibility', { type: 'select', required: true, options: ['ELIGIBLE', 'BLOCKED', 'INELIGIBLE'] }), f('reason', 'Reason')] }),
        act('reverse', 'Reverse ITC', '/gst/api/gst-books/itc/claims/{id}/reverse', 'gst.itc.manage',
          { confirm: 'Reverse this ITC claim?' }),
      ],
    },
    {
      id: 'itc-due', title: 'ITC reversal due (180 days)',
      hint: 'Supplier invoices unpaid past 180 days whose ITC must be reversed.',
      permission: 'gst.read',
      listPath: '/gst/api/gst-books/itc/reversal-due',
    },
    {
      id: 'itc-mismatch', title: 'ITC mismatch cases (GSTR-2B)',
      hint: 'Books vs 2B differences awaiting resolution.',
      permission: 'gst.read',
      listPath: '/gst/api/gst-books/itc/mismatch-cases',
      actions: [act('resolve', 'Resolve', '/gst/api/gst-books/itc/mismatch-cases/{id}/resolve', 'gst.itc.manage')],
    },
    {
      id: 'einvoice', title: 'E-invoice queue',
      hint: 'Vendor is NOT_CONFIGURED: requests queue honestly and nothing is filed until Babi freezes a provider.',
      permission: 'gst.read',
      listPath: '/gst/api/gst-books/e-invoices',
      actions: [
        act('retry', 'Retry', '/gst/api/gst-books/e-invoices/{id}/retry', 'gst.write'),
        act('cancel', 'Cancel', '/gst/api/gst-books/e-invoices/{id}/cancel', 'gst.write'),
      ],
      note: 'NOT_CONFIGURED placeholder — no e-invoice vendor is connected.',
    },
    {
      id: 'eway', title: 'E-way bill queue',
      hint: 'Vendor is NOT_CONFIGURED: requests queue honestly and no e-way bill is generated until a provider is frozen.',
      permission: 'gst.read',
      listPath: '/gst/api/gst-books/e-way-bills',
      note: 'NOT_CONFIGURED placeholder — no e-way vendor is connected.',
    },
  ],
  planning: [
    {
      id: 'plans', title: 'Plans',
      hint: 'Season/period plans by store. Approve locks the plan for OTB checks.',
      permission: 'planning.read',
      listPath: '/planning/api/plans?page=1&pageSize=50',
      create: {
        label: 'Create plan', path: '/planning/api/plans', permission: 'planning.write',
        fields: [req('planType', 'Plan type'), req('period', 'Period (e.g. 2027-01)'), f('storeId', 'Store ID')],
      },
      actions: [act('approve', 'Approve', '/planning/api/plans/{id}/approve', 'planning.write')],
    },
    {
      id: 'forecasts', title: 'Forecasts',
      hint: 'SKU × store × period forecast quantities; record actuals to measure WAPE/Bias.',
      permission: 'planning.read',
      listPath: '/planning/api/forecasts?page=1&pageSize=50',
      create: {
        label: 'Create forecast', path: '/planning/api/forecasts', permission: 'planning.write',
        fields: [req('skuId', 'SKU ID'), req('storeId', 'Store ID'), req('period', 'Period'),
          num('forecastQty', 'Forecast qty', true)],
      },
      actions: [act('actual', 'Record actual', '/planning/api/forecasts/{id}/record-actual',
        'planning.write', { fields: [num('actualQty', 'Actual qty', true)] })],
    },
    {
      id: 'assortments', title: 'Assortments',
      hint: 'Which SKUs each store carries from when. Delist stops replenishment/sale eligibility.',
      permission: 'planning.read',
      listPath: '/planning/api/assortments?page=1&pageSize=50',
      create: {
        label: 'Add to assortment', path: '/planning/api/assortments', permission: 'planning.write',
        fields: [req('storeId', 'Store ID'), req('skuId', 'SKU ID'),
          f('effectiveFrom', 'Effective from', { type: 'date', required: true })],
      },
      actions: [
        act('delist', 'Delist', '/planning/api/assortments/{id}/delist', 'planning.write'),
        act('relist', 'Relist', '/planning/api/assortments/{id}/relist', 'planning.write'),
      ],
    },
  ],
  reporting: [
    {
      id: 'dashboards', title: 'Dashboard builder',
      hint: 'Create dashboards, set the default, delete. Dashlets are added per dashboard in the builder API.',
      permission: 'reporting.read',
      listPath: '/reporting/api/dashboards?page=1&pageSize=50',
      create: {
        label: 'Create dashboard', path: '/reporting/api/dashboards', permission: 'reporting.write',
        fields: [req('name', 'Name'),
          f('ownerType', 'Owner type', { type: 'select', required: true, options: ['ROLE', 'USER', 'TENANT'] }),
          req('ownerId', 'Owner (role/user)'),
          f('isDefault', 'Default?', { type: 'select', options: ['false', 'true'] })],
      },
      actions: [
        act('default', 'Make default', '/reporting/api/dashboards/{id}', 'reporting.write',
          { method: 'PUT', fromRow: { name: 'name' }, fields: [f('isDefault', 'Default', { type: 'select', options: ['true'] })] }),
        act('delete', 'Delete', '/reporting/api/dashboards/{id}', 'reporting.write',
          { method: 'DELETE', confirm: 'Delete this dashboard?' }),
      ],
    },
    {
      id: 'rollups', title: 'Weekly / monthly rollups',
      hint: 'Recompute KPI snapshots for a period; weekly (2027-W03) and monthly (2027-01) periods roll up from daily truth.',
      permission: 'reporting.read',
      listPath: '/reporting/api/report-snapshots?page=1&pageSize=50',
      create: {
        label: 'Recompute rollup', path: '/reporting/api/engines/recompute?period={period}',
        permission: 'reporting.snapshot.manage',
        fields: [req('period', 'Period (2027-01 or 2027-W03)')],
      },
    },
    {
      id: 'schedules', title: 'Report schedules',
      hint: 'Scheduled report deliveries. Deactivate stops future runs; delivery itself routes via Integration (no email/SMS vendor).',
      permission: 'reporting.read',
      listPath: '/reporting/api/engines/schedules',
      create: {
        label: 'New schedule', path: '/reporting/api/engines/schedules', permission: 'reporting.write',
        fields: [req('reportCode', 'Report code'),
          f('cadence', 'Cadence', { type: 'select', required: true, options: ['DAILY', 'WEEKLY', 'MONTHLY'] }),
          req('recipientRole', 'Recipient role'),
          f('channel', 'Channel', { type: 'select', required: true, options: ['WEBHOOK', 'EMAIL', 'SMS'] }),
          req('nextDueAt', 'Next due (ISO datetime)')],
      },
      actions: [
        act('deactivate', 'Deactivate', '/reporting/api/engines/schedules/{id}/deactivate', 'reporting.write'),
        act('reactivate', 'Reactivate', '/reporting/api/engines/schedules/{id}/reactivate', 'reporting.write'),
      ],
    },
  ],
};

export function findSection(area: OpsArea, sectionId: string): OpsSection | null {
  return OPS_SECTIONS[area]?.find((s) => s.id === sectionId) ?? null;
}
export function canUse(permissions: string[], permission: string): boolean {
  if (permissions.includes(permission)) return true;
  // Legacy implication mirrored from session.ts for UI gating only;
  // the service enforces the real rule.
  return permissions.includes('pos.write')
    && ['pos.sell', 'pos.day.open', 'pos.sync.write'].includes(permission);
}

/** Fill {id}/{code}/{field} placeholders; returns null if any is missing. */
export function fillPath(path: string, values: Record<string, string>): string | null {
  let missing = false;
  const out = path.replace(/\{(\w+)\}/g, (_, key: string) => {
    const v = values[key];
    if (!v) { missing = true; return ''; }
    return encodeURIComponent(v);
  });
  return missing ? null : out;
}

/** Build a JSON body from form fields: numbers/booleans coerced,
 * empty optional fields omitted (never sent as ""), row values merged. */
export function buildBody(fields: OpsField[], values: Record<string, string>,
  row?: Record<string, unknown>, fromRow?: Record<string, string>):
  Record<string, unknown> {
  const body: Record<string, unknown> = {};
  for (const [name, rowKey] of Object.entries(fromRow ?? {})) {
    if (row && row[rowKey] !== undefined) body[name] = row[rowKey];
  }
  for (const field of fields) {
    const raw = (values[field.name] ?? '').trim();
    if (!raw) continue;
    if (field.type === 'number') {
      const n = Number(raw);
      if (Number.isFinite(n)) body[field.name] = n;
    } else if (field.name.endsWith('Ids')) {
      body[field.name] = raw.split(',').map((s) => s.trim()).filter(Boolean);
    } else if (raw === 'true' || raw === 'false') {
      body[field.name] = raw === 'true';
    } else {
      body[field.name] = raw;
    }
  }
  return body;
}

export function missingRequired(fields: OpsField[],
  values: Record<string, string>): string[] {
  return fields.filter((x) => x.required && !(values[x.name] ?? '').trim())
    .map((x) => x.label);
}

/** Flatten a list/object response into table rows. */
export function rowsOf(data: unknown): Record<string, unknown>[] {
  if (Array.isArray(data)) return data as Record<string, unknown>[];
  if (data && typeof data === 'object') {
    const items = (data as { items?: unknown }).items;
    if (Array.isArray(items)) return items as Record<string, unknown>[];
    return [data as Record<string, unknown>];
  }
  return [];
}

/** Display columns: stable, human-first ordering, ids shortened. */
export function columnsOf(rows: Record<string, unknown>[]): string[] {
  const seen: string[] = [];
  for (const row of rows.slice(0, 20)) {
    for (const key of Object.keys(row)) {
      if (!seen.includes(key) && typeof row[key] !== 'object') seen.push(key);
    }
  }
  const rank = (k: string) =>
    /^(code|name|.*[Nn]umber|status|state)$/.test(k) ? 0
      : /(amount|total|qty|balance|price|value)/i.test(k) ? 1
        : /id$/i.test(k) ? 3 : 2;
  return seen.sort((a, b) => rank(a) - rank(b)).slice(0, 8);
}

export function cellText(value: unknown): string {
  if (value === null || value === undefined || value === '') return '—';
  if (typeof value === 'boolean') return value ? 'Yes' : 'No';
  if (typeof value === 'number')
    return value.toLocaleString('en-IN', { maximumFractionDigits: 2 });
  const s = String(value);
  if (/^[0-9a-f]{8}-[0-9a-f-]{27}$/i.test(s)) return `${s.slice(0, 8)}…`;
  if (/^\d{4}-\d{2}-\d{2}T/.test(s)) return s.slice(0, 16).replace('T', ' ');
  return s;
}

/** PERCENT coupon preview (server stays authority at redeem). */
export function percentCouponDiscount(bill: number, percent: number,
  maxDiscount?: number | null, minBill = 0): number {
  if (bill < minBill || percent <= 0) return 0;
  const raw = Math.round(bill * Math.min(percent, 100)) / 100;
  return maxDiscount != null ? Math.min(raw, maxDiscount) : raw;
}

/** Gift-card tender guard used before capture. */
export function giftCardTenderError(balance: number | null, status: string | null,
  amount: number): string | null {
  if (!(amount > 0)) return 'Enter the tender amount.';
  if (status && status !== 'ACTIVE') return `Gift card is ${status}.`;
  if (balance != null && amount > balance)
    return `Amount exceeds gift card balance ₹${balance.toLocaleString('en-IN')}.`;
  return null;
}

/** Bin tree from flat locations (parentLocationId), cycle-safe. */
export type BinNode = { id: string; code: string; kind: string; depth: number };
export function binTree(rows: Record<string, unknown>[]): BinNode[] {
  const byId = new Map(rows.map((r) => [String(r.id), r]));
  const depthOf = (r: Record<string, unknown>): number => {
    let depth = 0; let cur = r; const guard = new Set<string>();
    while (cur.parentLocationId && byId.has(String(cur.parentLocationId))
      && !guard.has(String(cur.id)) && depth < 12) {
      guard.add(String(cur.id));
      cur = byId.get(String(cur.parentLocationId))!;
      depth += 1;
    }
    return depth;
  };
  return rows.map((r) => ({
    id: String(r.id), code: String(r.code ?? ''), kind: String(r.kind ?? 'BIN'),
    depth: depthOf(r),
  })).sort((a, b) => a.depth - b.depth || a.code.localeCompare(b.code));
}
