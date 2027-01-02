-- ============================================================================
-- Service: Exceptions & AI Approval
-- Module: Exceptions, Anomaly Detection & AI Approval (Module 15 / D9 Phase 7)
-- Database: anaya_exceptions
-- Source docs: R4 Settle/Analyze/Learn (Anomaly Detection Rules A01-A09,
--   AI Approval Workflow AI01-AI07), D7 Transaction & Failure Scenarios,
--   D9 Roadmap (RQ-53 audit trail).
-- Ginesys: Unknown — to verify.
-- Conventions: snake_case, plural table names; PK id uuid DEFAULT
--   gen_random_uuid(); money numeric(18,2); quantities numeric(18,4);
--   rates numeric(5,2); timestamps timestamptz. Foreign keys only within
--   this file. Cross-service references are plain uuid columns.
-- ============================================================================

CREATE SCHEMA IF NOT EXISTS exceptions;
SET search_path TO exceptions;

-- ---------------------------------------------------------------------------
-- anomaly_events: detected anomalies, one per rule hit.
-- Rules A01-A09: sales spike/drop, POS void/discount abuse, refund fraud,
--   inventory discrepancy/shrinkage, invoice vs PO/GRN mismatch,
--   margin-breaking price change, payment failure/duplicate, loyalty abuse,
--   SLA meta-rule.
-- ---------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS anomaly_events (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id uuid NOT NULL,
    rule_code text NOT NULL,
    entity_type text NOT NULL,
    entity_id uuid NOT NULL,
    severity text NOT NULL DEFAULT 'MEDIUM' CHECK (severity IN ('LOW', 'MEDIUM', 'HIGH', 'CRITICAL')),
    payload jsonb NOT NULL DEFAULT '{}'::jsonb,
    status text NOT NULL DEFAULT 'OPEN' CHECK (status IN ('OPEN', 'INVESTIGATING', 'RESOLVED', 'DISMISSED')),
    detected_at timestamptz NOT NULL DEFAULT now(),
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid,
    updated_by uuid,
    version integer NOT NULL DEFAULT 1
);
COMMENT ON TABLE anomaly_events IS 'Detected anomalies, one per rule hit, with severity and status.';

CREATE INDEX IF NOT EXISTS idx_anomaly_events_tenant_id ON anomaly_events (tenant_id);
CREATE INDEX IF NOT EXISTS idx_anomaly_events_rule_code ON anomaly_events (rule_code);
CREATE INDEX IF NOT EXISTS idx_anomaly_events_entity_id ON anomaly_events (entity_id);

-- ---------------------------------------------------------------------------
-- exception_cases: human-owned cases opened from anomalies or failures.
-- ---------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS exception_cases (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id uuid NOT NULL,
    case_number text NOT NULL,
    source_type text NOT NULL,
    source_id uuid NOT NULL,
    title text NOT NULL,
    status text NOT NULL DEFAULT 'OPEN' CHECK (status IN ('OPEN', 'INVESTIGATING', 'RESOLVED', 'CLOSED')),
    assigned_to uuid,
    opened_at timestamptz NOT NULL DEFAULT now(),
    closed_at timestamptz,
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid,
    updated_by uuid,
    version integer NOT NULL DEFAULT 1,
    UNIQUE (tenant_id, case_number)
);
COMMENT ON TABLE exception_cases IS 'Human-owned cases opened from anomalies or failures.';

CREATE INDEX IF NOT EXISTS idx_exception_cases_tenant_id ON exception_cases (tenant_id);
CREATE INDEX IF NOT EXISTS idx_exception_cases_source_id ON exception_cases (source_id);
CREATE INDEX IF NOT EXISTS idx_exception_cases_assigned_to ON exception_cases (assigned_to);

-- ---------------------------------------------------------------------------
-- case_notes: notes on an exception case (junction-style table: id + FKs +
-- tenant_id + created_at).
-- ---------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS case_notes (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id uuid NOT NULL,
    case_id uuid NOT NULL REFERENCES exception_cases (id),
    author uuid NOT NULL,
    note text NOT NULL,
    created_at timestamptz NOT NULL DEFAULT now()
);
COMMENT ON TABLE case_notes IS 'Notes written on an exception case.';

CREATE INDEX IF NOT EXISTS idx_case_notes_tenant_id ON case_notes (tenant_id);
CREATE INDEX IF NOT EXISTS idx_case_notes_case_id ON case_notes (case_id);

-- ---------------------------------------------------------------------------
-- ai_recommendations: AI recommendations that change stock, price, payment
-- or financial records. AI never posts directly; human approval creates a
-- follow-on document only.
-- ---------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS ai_recommendations (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id uuid NOT NULL,
    recommendation_type text NOT NULL CHECK (recommendation_type IN ('STOCK', 'PRICE', 'PAYMENT', 'FINANCE')),
    entity_id uuid NOT NULL,
    payload jsonb NOT NULL,
    confidence numeric(5,2),
    status text NOT NULL DEFAULT 'PENDING' CHECK (status IN ('PENDING', 'APPROVED', 'REJECTED', 'EXECUTED')),
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid,
    updated_by uuid,
    version integer NOT NULL DEFAULT 1
);
COMMENT ON TABLE ai_recommendations IS 'AI recommendations on stock, price, payment or finance, awaiting human approval.';

CREATE INDEX IF NOT EXISTS idx_ai_recommendations_tenant_id ON ai_recommendations (tenant_id);
CREATE INDEX IF NOT EXISTS idx_ai_recommendations_entity_id ON ai_recommendations (entity_id);

-- ---------------------------------------------------------------------------
-- ai_approvals: human approval decisions on AI recommendations.
-- ---------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS ai_approvals (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id uuid NOT NULL,
    recommendation_id uuid NOT NULL REFERENCES ai_recommendations (id),
    approver uuid NOT NULL,
    decision text NOT NULL CHECK (decision IN ('APPROVED', 'REJECTED')),
    reason text,
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid,
    updated_by uuid,
    version integer NOT NULL DEFAULT 1
);
COMMENT ON TABLE ai_approvals IS 'Human approval decisions on AI recommendations.';

CREATE INDEX IF NOT EXISTS idx_ai_approvals_tenant_id ON ai_approvals (tenant_id);
CREATE INDEX IF NOT EXISTS idx_ai_approvals_recommendation_id ON ai_approvals (recommendation_id);
CREATE INDEX IF NOT EXISTS idx_ai_approvals_approver ON ai_approvals (approver);

-- ---------------------------------------------------------------------------
-- audit_events: append-only audit trail (RQ-53). No updated_at, no
-- updated_by, no version: rows are never changed, only added.
-- ---------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS audit_events (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id uuid NOT NULL,
    actor_id uuid NOT NULL,
    action text NOT NULL,
    entity_type text NOT NULL,
    entity_id uuid NOT NULL,
    before_payload jsonb,
    after_payload jsonb,
    created_at timestamptz NOT NULL DEFAULT now()
);
COMMENT ON TABLE audit_events IS 'Append-only audit trail of who did what to which record.';

CREATE INDEX IF NOT EXISTS idx_audit_events_tenant_id ON audit_events (tenant_id);
CREATE INDEX IF NOT EXISTS idx_audit_events_entity_id ON audit_events (entity_id);
CREATE INDEX IF NOT EXISTS idx_audit_events_actor_id ON audit_events (actor_id);

-- ---------------------------------------------------------------------------
-- outbox_events: transactional outbox; events published to other services.
-- ---------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS outbox_events (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id uuid NOT NULL,
    aggregate_type text NOT NULL,
    aggregate_id uuid NOT NULL,
    event_type text NOT NULL,
    payload jsonb NOT NULL,
    occurred_at timestamptz NOT NULL DEFAULT now(),
    published_at timestamptz,
    status text NOT NULL DEFAULT 'PENDING' CHECK (status IN ('PENDING', 'PUBLISHED', 'FAILED')),
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid,
    updated_by uuid,
    version integer NOT NULL DEFAULT 1
);
COMMENT ON TABLE outbox_events IS 'Events this service publishes to other services.';

CREATE INDEX IF NOT EXISTS idx_outbox_events_tenant_id ON outbox_events (tenant_id);
CREATE INDEX IF NOT EXISTS idx_outbox_events_status ON outbox_events (status);

-- ---------------------------------------------------------------------------
-- inbox_events: received events, processed exactly once.
-- ---------------------------------------------------------------------------
CREATE TABLE IF NOT EXISTS inbox_events (
    event_id text PRIMARY KEY,
    tenant_id uuid NOT NULL,
    aggregate_type text,
    aggregate_id uuid,
    event_type text,
    payload jsonb,
    received_at timestamptz NOT NULL DEFAULT now(),
    processed_at timestamptz,
    status text CHECK (status IN ('RECEIVED', 'PROCESSED', 'FAILED')),
    created_at timestamptz NOT NULL DEFAULT now(),
    updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid,
    updated_by uuid,
    version integer NOT NULL DEFAULT 1
);
COMMENT ON TABLE inbox_events IS 'Events received from other services, processed exactly once.';

CREATE INDEX IF NOT EXISTS idx_inbox_events_tenant_id ON inbox_events (tenant_id);
CREATE INDEX IF NOT EXISTS idx_inbox_events_status ON inbox_events (status);

-- Slice 13 (S-E14.5-S-E14.8): deterministic detection + human gate + audit chain.
SET search_path TO exceptions;
ALTER TABLE exception_cases ADD COLUMN IF NOT EXISTS severity text;
ALTER TABLE exception_cases ADD COLUMN IF NOT EXISTS rule_code text;
ALTER TABLE exception_cases ADD COLUMN IF NOT EXISTS correlation_key text;
ALTER TABLE exception_cases ADD COLUMN IF NOT EXISTS sla_due_at timestamptz;
ALTER TABLE exception_cases ADD COLUMN IF NOT EXISTS escalation_level integer NOT NULL DEFAULT 0;
ALTER TABLE exception_cases ADD COLUMN IF NOT EXISTS resolved_at timestamptz;
CREATE UNIQUE INDEX IF NOT EXISTS uq_exception_cases_correlation
    ON exception_cases (tenant_id, correlation_key) WHERE correlation_key IS NOT NULL;
CREATE TABLE IF NOT EXISTS detection_rules (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id uuid NOT NULL, code text NOT NULL, kind text NOT NULL,
    threshold numeric(18,4) NOT NULL, base_severity text NOT NULL DEFAULT 'MEDIUM',
    sla_hours integer NOT NULL DEFAULT 24, route_to_user_id uuid,
    is_active boolean NOT NULL DEFAULT true,
    created_at timestamptz NOT NULL DEFAULT now(), updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid, updated_by uuid, version integer NOT NULL DEFAULT 1,
    UNIQUE (tenant_id, code)
);
CREATE TABLE IF NOT EXISTS recommendation_executions (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id uuid NOT NULL, recommendation_id uuid,
    recommendation_type text NOT NULL CHECK (recommendation_type IN ('STOCK', 'PRICE', 'PAYMENT', 'FINANCE')),
    entity_id uuid NOT NULL, source_kind text NOT NULL DEFAULT 'DETERMINISTIC_RULE',
    before_json jsonb NOT NULL, after_json jsonb NOT NULL, explain text NOT NULL DEFAULT '',
    status text NOT NULL DEFAULT 'PROPOSED'
        CHECK (status IN ('PROPOSED', 'APPROVED', 'REJECTED', 'EXECUTED', 'ROLLED_BACK')),
    proposed_by uuid NOT NULL, approved_by uuid,
    executed_at timestamptz, rolled_back_at timestamptz,
    created_at timestamptz NOT NULL DEFAULT now(), updated_at timestamptz NOT NULL DEFAULT now(),
    created_by uuid, updated_by uuid, version integer NOT NULL DEFAULT 1
);
CREATE INDEX IF NOT EXISTS idx_recommendation_executions_status
    ON recommendation_executions (tenant_id, status);
CREATE TABLE IF NOT EXISTS audit_chain_entries (
    id uuid PRIMARY KEY DEFAULT gen_random_uuid(),
    tenant_id uuid NOT NULL, sequence bigint NOT NULL,
    actor_id uuid NOT NULL, action text NOT NULL, entity_type text NOT NULL,
    entity_id uuid NOT NULL, before_json jsonb, after_json jsonb,
    prev_hash text NOT NULL, hash text NOT NULL, source_service text NOT NULL DEFAULT '',
    occurred_at timestamptz NOT NULL, created_at timestamptz NOT NULL DEFAULT now(),
    UNIQUE (tenant_id, sequence)
);
