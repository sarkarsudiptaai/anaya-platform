-- ============================================================
-- Anaya Platform — Catalog Service
-- Module: Catalog & Tax (D2 Modules 02, 03, 14)
-- Database: anaya_catalog
-- Source docs: D5 Data Model; R1-R4 ecosystem revisions;
--   M01 freeze draft (Option B, 2026-11-16); planning-steps PDF
--   (distributed microservices direction, 2026-11-17)
-- Ginesys: Unknown — to verify
-- PostgreSQL 16. DDL only — no seed data.
-- ============================================================

CREATE SCHEMA IF NOT EXISTS catalog;
SET search_path TO catalog;

-- ------------------------------------------------------------
-- categories
-- ------------------------------------------------------------
CREATE TABLE IF NOT EXISTS categories (
    id          uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id   uuid NOT NULL,
    code        text NOT NULL,
    name        text NOT NULL,
    parent_id   uuid REFERENCES categories (id),
    created_at  timestamptz NOT NULL DEFAULT now(),
    updated_at  timestamptz NOT NULL DEFAULT now(),
    created_by  uuid,
    updated_by  uuid,
    version     integer NOT NULL DEFAULT 1,
    UNIQUE (tenant_id, code)
);
COMMENT ON TABLE categories IS 'Product groupings, arranged in a tree of parent and child groups.';
CREATE INDEX IF NOT EXISTS idx_categories_tenant_id ON categories (tenant_id);
CREATE INDEX IF NOT EXISTS idx_categories_parent_id ON categories (parent_id);

-- ------------------------------------------------------------
-- brands
-- ------------------------------------------------------------
CREATE TABLE IF NOT EXISTS brands (
    id          uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id   uuid NOT NULL,
    name        text NOT NULL,
    created_at  timestamptz NOT NULL DEFAULT now(),
    updated_at  timestamptz NOT NULL DEFAULT now(),
    created_by  uuid,
    updated_by  uuid,
    version     integer NOT NULL DEFAULT 1,
    UNIQUE (tenant_id, name)
);
COMMENT ON TABLE brands IS 'Product brands sold by the business.';
CREATE INDEX IF NOT EXISTS idx_brands_tenant_id ON brands (tenant_id);

-- ------------------------------------------------------------
-- uoms
-- ------------------------------------------------------------
CREATE TABLE IF NOT EXISTS uoms (
    id                  uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id           uuid NOT NULL,
    code                text NOT NULL,
    name                text NOT NULL,
    is_base             boolean NOT NULL DEFAULT false,
    base_uom_id         uuid REFERENCES uoms (id),
    conversion_factor   numeric(18,4),
    created_at          timestamptz NOT NULL DEFAULT now(),
    updated_at          timestamptz NOT NULL DEFAULT now(),
    created_by          uuid,
    updated_by          uuid,
    version             integer NOT NULL DEFAULT 1,
    UNIQUE (tenant_id, code)
);
-- TO CONFIRM: UoM per SKU values (RQ-08)
COMMENT ON TABLE uoms IS 'Units of measure, with conversion to a base unit where one applies.';
CREATE INDEX IF NOT EXISTS idx_uoms_tenant_id ON uoms (tenant_id);
CREATE INDEX IF NOT EXISTS idx_uoms_base_uom_id ON uoms (base_uom_id);

-- ------------------------------------------------------------
-- skus
-- ------------------------------------------------------------
CREATE TABLE IF NOT EXISTS skus (
    id          uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id   uuid NOT NULL,
    sku_code    text NOT NULL,
    name        text NOT NULL,
    category_id uuid NOT NULL REFERENCES categories (id),
    brand_id    uuid REFERENCES brands (id),
    base_uom_id uuid NOT NULL REFERENCES uoms (id),
    make_or_buy text NOT NULL CHECK (make_or_buy IN ('MAKE', 'BUY')),
    hsn_code    text,
    barcode     text,
    is_active   boolean NOT NULL DEFAULT true,
    created_at  timestamptz NOT NULL DEFAULT now(),
    updated_at  timestamptz NOT NULL DEFAULT now(),
    created_by  uuid,
    updated_by  uuid,
    version     integer NOT NULL DEFAULT 1,
    UNIQUE (tenant_id, sku_code)
);
-- TO CONFIRM: HSN per SKU
COMMENT ON TABLE skus IS 'One sellable or makeable product, bought finished or made in house.';
CREATE INDEX IF NOT EXISTS idx_skus_tenant_id ON skus (tenant_id);
CREATE INDEX IF NOT EXISTS idx_skus_category_id ON skus (category_id);
CREATE INDEX IF NOT EXISTS idx_skus_brand_id ON skus (brand_id);
CREATE INDEX IF NOT EXISTS idx_skus_base_uom_id ON skus (base_uom_id);

-- ------------------------------------------------------------
-- sku_uom_conversions (junction)
-- ------------------------------------------------------------
CREATE TABLE IF NOT EXISTS sku_uom_conversions (
    id          uuid NOT NULL DEFAULT gen_random_uuid(),
    tenant_id   uuid NOT NULL,
    sku_id      uuid NOT NULL REFERENCES skus (id),
    from_uom_id uuid NOT NULL REFERENCES uoms (id),
    to_uom_id   uuid NOT NULL REFERENCES uoms (id),
    factor      numeric(18,4) NOT NULL,
    created_at  timestamptz NOT NULL DEFAULT now(),
    PRIMARY KEY (sku_id, from_uom_id, to_uom_id)
);
COMMENT ON TABLE sku_uom_conversions IS 'How one unit of a product converts to another unit for that product.';
CREATE INDEX IF NOT EXISTS idx_sku_uom_conversions_tenant_id ON sku_uom_conversions (tenant_id);
CREATE INDEX IF NOT EXISTS idx_sku_uom_conversions_sku_id ON sku_uom_conversions (sku_id);

-- ------------------------------------------------------------
-- variant_groups
-- ------------------------------------------------------------
CREATE TABLE IF NOT EXISTS variant_groups (
    id          uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id   uuid NOT NULL,
    name        text NOT NULL,
    description text,
    created_at  timestamptz NOT NULL DEFAULT now(),
    updated_at  timestamptz NOT NULL DEFAULT now(),
    created_by  uuid,
    updated_by  uuid,
    version     integer NOT NULL DEFAULT 1
);
-- RQ-06: structure only, no variant SKUs in pilot range.
COMMENT ON TABLE variant_groups IS 'A group of product variants, such as sizes or flavours of one product.';
CREATE INDEX IF NOT EXISTS idx_variant_groups_tenant_id ON variant_groups (tenant_id);

-- ------------------------------------------------------------
-- sku_variants
-- ------------------------------------------------------------
CREATE TABLE IF NOT EXISTS sku_variants (
    id                uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id         uuid NOT NULL,
    variant_group_id  uuid NOT NULL REFERENCES variant_groups (id),
    sku_id            uuid NOT NULL REFERENCES skus (id),
    attribute_name    text NOT NULL,
    attribute_value   text,
    created_at        timestamptz NOT NULL DEFAULT now(),
    updated_at        timestamptz NOT NULL DEFAULT now(),
    created_by        uuid,
    updated_by        uuid,
    version           integer NOT NULL DEFAULT 1,
    UNIQUE (variant_group_id, sku_id, attribute_name)
);
COMMENT ON TABLE sku_variants IS 'One variant of a product, with the attribute that makes it different.';
CREATE INDEX IF NOT EXISTS idx_sku_variants_tenant_id ON sku_variants (tenant_id);
CREATE INDEX IF NOT EXISTS idx_sku_variants_variant_group_id ON sku_variants (variant_group_id);
CREATE INDEX IF NOT EXISTS idx_sku_variants_sku_id ON sku_variants (sku_id);

-- ------------------------------------------------------------
-- tax_slabs
-- ------------------------------------------------------------
CREATE TABLE IF NOT EXISTS tax_slabs (
    id              uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id       uuid NOT NULL,
    code            text NOT NULL,
    cgst_rate       numeric(5,2),
    sgst_rate       numeric(5,2),
    igst_rate       numeric(5,2),
    effective_from  date,
    effective_to    date,
    created_at      timestamptz NOT NULL DEFAULT now(),
    updated_at      timestamptz NOT NULL DEFAULT now(),
    created_by      uuid,
    updated_by      uuid,
    version         integer NOT NULL DEFAULT 1,
    UNIQUE (tenant_id, code, effective_from)
);
COMMENT ON TABLE tax_slabs IS 'A tax rate set with the dates it applies from and to.';
CREATE INDEX IF NOT EXISTS idx_tax_slabs_tenant_id ON tax_slabs (tenant_id);

-- ------------------------------------------------------------
-- hsn_masters
-- ------------------------------------------------------------
CREATE TABLE IF NOT EXISTS hsn_masters (
    id          uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id   uuid NOT NULL,
    hsn_code    text NOT NULL UNIQUE,
    description text,
    gst_rate    numeric(5,2),
    created_at  timestamptz NOT NULL DEFAULT now(),
    updated_at  timestamptz NOT NULL DEFAULT now(),
    created_by  uuid,
    updated_by  uuid,
    version     integer NOT NULL DEFAULT 1
);
-- TO CONFIRM: rates at implementation
COMMENT ON TABLE hsn_masters IS 'HSN codes with their descriptions and GST rates.';
CREATE INDEX IF NOT EXISTS idx_hsn_masters_tenant_id ON hsn_masters (tenant_id);

-- ------------------------------------------------------------
-- outbox_events (transactional outbox)
-- ------------------------------------------------------------
CREATE TABLE IF NOT EXISTS outbox_events (
    id              uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id       uuid NOT NULL,
    aggregate_type  text NOT NULL,
    aggregate_id    uuid NOT NULL,
    event_type      text NOT NULL,
    payload         jsonb NOT NULL,
    occurred_at     timestamptz NOT NULL DEFAULT now(),
    published_at    timestamptz,
    status          text NOT NULL CHECK (status IN ('PENDING', 'PUBLISHED', 'FAILED'))
);
COMMENT ON TABLE outbox_events IS 'Events waiting to be published to other services; written in the same transaction as the change.';
CREATE INDEX IF NOT EXISTS idx_outbox_events_tenant_id ON outbox_events (tenant_id);
CREATE INDEX IF NOT EXISTS idx_outbox_events_status ON outbox_events (status);
CREATE INDEX IF NOT EXISTS idx_outbox_events_aggregate ON outbox_events (aggregate_type, aggregate_id);

-- ------------------------------------------------------------
-- inbox_events (idempotent consumer log)
-- ------------------------------------------------------------
CREATE TABLE IF NOT EXISTS inbox_events (
    event_id     text PRIMARY KEY,
    tenant_id    uuid NOT NULL,
    received_at  timestamptz NOT NULL DEFAULT now(),
    processed_at timestamptz,
    status       text NOT NULL CHECK (status IN ('RECEIVED', 'PROCESSED', 'FAILED'))
);
COMMENT ON TABLE inbox_events IS 'Events received from other services, kept so each one is processed only once.';
CREATE INDEX IF NOT EXISTS idx_inbox_events_tenant_id ON inbox_events (tenant_id);
CREATE INDEX IF NOT EXISTS idx_inbox_events_status ON inbox_events (status);

-- Slice 4 (S-E2.13): PLU key + exact barcode/PLU lookup indexes.
-- Existing databases: run these three statements once.
ALTER TABLE skus ADD COLUMN IF NOT EXISTS plu_code text;
CREATE UNIQUE INDEX IF NOT EXISTS uq_skus_tenant_barcode
    ON skus (tenant_id, barcode) WHERE barcode IS NOT NULL;
CREATE UNIQUE INDEX IF NOT EXISTS uq_skus_tenant_plu
    ON skus (tenant_id, plu_code) WHERE plu_code IS NOT NULL;

-- Slice 7 (S-E6.2): barcode register — many barcodes per SKU (primary /
-- pack with base-unit multiplier / alias), tenant-unique while active.
-- Existing databases: run this block once.
CREATE TABLE IF NOT EXISTS sku_barcodes (
    id             uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id      uuid NOT NULL,
    sku_id         uuid NOT NULL REFERENCES skus (id),
    barcode        text NOT NULL,
    kind           text NOT NULL CHECK (kind IN ('PRIMARY', 'PACK', 'ALIAS')),
    qty_multiplier numeric(18,4) NOT NULL DEFAULT 1 CHECK (qty_multiplier > 0),
    uom_code       text,
    is_active      boolean NOT NULL DEFAULT true,
    created_at     timestamptz NOT NULL DEFAULT now(),
    updated_at     timestamptz NOT NULL DEFAULT now(),
    created_by     uuid,
    updated_by     uuid,
    version        integer NOT NULL DEFAULT 1
);
COMMENT ON TABLE sku_barcodes IS 'Barcode register: pack/alias barcodes with base-unit multiplier; a scan resolves to exactly one SKU.';
CREATE UNIQUE INDEX IF NOT EXISTS uq_sku_barcodes_tenant_barcode_active
    ON sku_barcodes (tenant_id, barcode) WHERE is_active;
CREATE INDEX IF NOT EXISTS idx_sku_barcodes_sku ON sku_barcodes (sku_id);

-- ============================================================
-- Slice 11 (2026-12-20) catalog platform (E9): custom attributes, HSN tenant
-- rates, UoM policy, media/kit/substitutes, SKU lifecycle. Idempotent.
-- ============================================================
SET search_path TO catalog;
ALTER TABLE skus ADD COLUMN IF NOT EXISTS lifecycle_status text NOT NULL DEFAULT 'ACTIVE';
CREATE TABLE IF NOT EXISTS attribute_definitions (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id uuid NOT NULL,
    entity_type text NOT NULL, code text NOT NULL, label text NOT NULL,
    data_type text NOT NULL CHECK (data_type IN ('TEXT','NUMBER','BOOL','DATE','ENUM')),
    is_required boolean NOT NULL DEFAULT false, is_searchable boolean NOT NULL DEFAULT true,
    enum_values_json jsonb, sort_order integer NOT NULL DEFAULT 0, is_active boolean NOT NULL DEFAULT true,
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid, updated_by uuid,
    version integer NOT NULL DEFAULT 1
);
CREATE UNIQUE INDEX IF NOT EXISTS uq_attribute_definitions ON attribute_definitions (tenant_id, entity_type, code);
CREATE TABLE IF NOT EXISTS attribute_values (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id uuid NOT NULL,
    definition_id uuid NOT NULL, entity_type text NOT NULL, entity_id uuid NOT NULL,
    value_text text, value_number numeric(18,4), value_bool boolean, value_date date,
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid, updated_by uuid,
    version integer NOT NULL DEFAULT 1
);
CREATE UNIQUE INDEX IF NOT EXISTS uq_attribute_values ON attribute_values (tenant_id, definition_id, entity_id);
CREATE INDEX IF NOT EXISTS idx_attribute_values_search ON attribute_values (tenant_id, entity_type, value_text);
CREATE TABLE IF NOT EXISTS hsn_tenant_rates (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id uuid NOT NULL,
    hsn_code text NOT NULL, gst_rate numeric(5,2) NOT NULL, cess_rate numeric(5,2) NOT NULL DEFAULT 0,
    effective_from date NOT NULL, effective_to date, reason text,
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid, updated_by uuid,
    version integer NOT NULL DEFAULT 1
);
CREATE UNIQUE INDEX IF NOT EXISTS uq_hsn_tenant_rates ON hsn_tenant_rates (tenant_id, hsn_code, effective_from);
CREATE TABLE IF NOT EXISTS sku_uom_policies (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id uuid NOT NULL,
    sku_id uuid NOT NULL, stock_uom_id uuid NOT NULL, purchase_uom_id uuid, sale_uom_id uuid,
    allow_fractional boolean NOT NULL DEFAULT false, min_sale_qty numeric(18,4),
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid, updated_by uuid,
    version integer NOT NULL DEFAULT 1
);
CREATE UNIQUE INDEX IF NOT EXISTS uq_sku_uom_policies ON sku_uom_policies (tenant_id, sku_id);
CREATE TABLE IF NOT EXISTS sku_media (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id uuid NOT NULL,
    sku_id uuid NOT NULL, url text NOT NULL, media_type text NOT NULL DEFAULT 'IMAGE',
    sort_order integer NOT NULL DEFAULT 0, is_primary boolean NOT NULL DEFAULT false,
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid, updated_by uuid,
    version integer NOT NULL DEFAULT 1
);
CREATE INDEX IF NOT EXISTS idx_sku_media ON sku_media (tenant_id, sku_id);
CREATE TABLE IF NOT EXISTS kit_components (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id uuid NOT NULL,
    kit_sku_id uuid NOT NULL, component_sku_id uuid NOT NULL, qty numeric(18,4) NOT NULL,
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid, updated_by uuid,
    version integer NOT NULL DEFAULT 1
);
CREATE UNIQUE INDEX IF NOT EXISTS uq_kit_components ON kit_components (tenant_id, kit_sku_id, component_sku_id);
CREATE TABLE IF NOT EXISTS sku_substitutes (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id uuid NOT NULL,
    sku_id uuid NOT NULL, substitute_sku_id uuid NOT NULL,
    priority integer NOT NULL DEFAULT 1, reason text,
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid, updated_by uuid,
    version integer NOT NULL DEFAULT 1
);
CREATE UNIQUE INDEX IF NOT EXISTS uq_sku_substitutes ON sku_substitutes (tenant_id, sku_id, substitute_sku_id);
