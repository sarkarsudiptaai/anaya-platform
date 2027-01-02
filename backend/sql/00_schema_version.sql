-- Schema version record (2027-01-02). Idempotent: safe to re-run.
-- Apply once per database before numbered files; migration runner records
-- each applied file here and skips recorded ones (see docs/PROVISIONING.md).
CREATE TABLE IF NOT EXISTS public.schema_version (
    file_name   text PRIMARY KEY,
    applied_at  timestamptz NOT NULL DEFAULT now(),
    checksum    text
);
INSERT INTO public.schema_version (file_name) VALUES ('00_schema_version.sql')
ON CONFLICT (file_name) DO NOTHING;
