using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PeppolOman.Portal.Data.Migrations
{
    /// <summary>Makes audit_logs append-only and tamper-evident (SHA-256 hash chain computed in the database).</summary>
    public partial class AuditImmutability : Migration
    {
        protected override void Up(MigrationBuilder m)
        {
            m.Sql(@"
CREATE OR REPLACE FUNCTION audit_logs_chain() RETURNS trigger AS $$
DECLARE prev text;
BEGIN
  PERFORM pg_advisory_xact_lock(hashtext('audit_logs_chain'));
  SELECT hash INTO prev FROM audit_logs ORDER BY id DESC LIMIT 1;
  NEW.previous_hash := prev;
  NEW.hash := encode(sha256(convert_to(
      coalesce(prev,'') || '|' || extract(epoch from NEW.timestamp)::text || '|' || coalesce(NEW.user_id,'') || '|' ||
      NEW.action || '|' || coalesce(NEW.entity_type,'') || '|' || coalesce(NEW.entity_id,'') || '|' ||
      coalesce(NEW.previous_value,'') || '|' || coalesce(NEW.new_value,'') || '|' || coalesce(NEW.ip_address,''), 'UTF8')), 'hex');
  RETURN NEW;
END $$ LANGUAGE plpgsql;

CREATE TRIGGER trg_audit_logs_chain BEFORE INSERT ON audit_logs FOR EACH ROW EXECUTE FUNCTION audit_logs_chain();

CREATE OR REPLACE FUNCTION audit_logs_immutable() RETURNS trigger AS $$
BEGIN
  RAISE EXCEPTION 'audit_logs is append-only: % is not permitted', TG_OP;
END $$ LANGUAGE plpgsql;

CREATE TRIGGER trg_audit_logs_no_update BEFORE UPDATE OR DELETE ON audit_logs FOR EACH ROW EXECUTE FUNCTION audit_logs_immutable();
CREATE TRIGGER trg_audit_logs_no_truncate BEFORE TRUNCATE ON audit_logs FOR EACH STATEMENT EXECUTE FUNCTION audit_logs_immutable();
");
        }

        protected override void Down(MigrationBuilder m)
        {
            m.Sql(@"
DROP TRIGGER IF EXISTS trg_audit_logs_no_truncate ON audit_logs;
DROP TRIGGER IF EXISTS trg_audit_logs_no_update ON audit_logs;
DROP TRIGGER IF EXISTS trg_audit_logs_chain ON audit_logs;
DROP FUNCTION IF EXISTS audit_logs_immutable();
DROP FUNCTION IF EXISTS audit_logs_chain();");
        }
    }
}
