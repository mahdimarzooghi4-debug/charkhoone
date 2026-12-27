-- Draft only; do not apply without separate deployment/role approval.
-- Run as migration owner, inside one transaction:
-- psql -v ON_ERROR_STOP=1 -1 -v app_role=... -f deploy/bank-manual-review-grants.sql
-- Separate reviewed signing key, runtime and exact bank mapping are required.
GRANT SELECT, INSERT ON TABLE public.central_bank_manual_review_grants TO :"app_role";
GRANT UPDATE ("RevokedBy", "RevokedAtUtc") ON TABLE public.central_bank_manual_review_grants TO :"app_role";
GRANT SELECT, INSERT ON TABLE public.bank_manual_review_decisions TO :"app_role";
GRANT SELECT, INSERT ON TABLE public.bank_manual_review_references TO :"app_role";
GRANT SELECT, INSERT ON TABLE public.bank_manual_review_key_guard TO :"app_role";

-- Validate effective runtime rights, not just ACL text, so inherited owner,
-- public or parent-role privileges fail this transaction rather than silently
-- granting alteration/deletion of decision or nomination history.
SELECT set_config('charkhoone.manual_review_app_role', :'app_role', true);
DO $$
DECLARE
    runtime_role text := current_setting('charkhoone.manual_review_app_role');
    target regclass;
    col record;
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname=runtime_role AND NOT rolsuper AND NOT rolbypassrls) THEN
        RAISE EXCEPTION 'Invalid or privileged manual review runtime role';
    END IF;
    FOREACH target IN ARRAY ARRAY['public.central_bank_manual_review_grants'::regclass,'public.bank_manual_review_decisions'::regclass,'public.bank_manual_review_references'::regclass,'public.bank_manual_review_key_guard'::regclass] LOOP
        IF NOT has_table_privilege(runtime_role,target,'SELECT')
           OR NOT has_table_privilege(runtime_role,target,'INSERT')
           OR has_table_privilege(runtime_role,target,'UPDATE')
           OR has_table_privilege(runtime_role,target,'DELETE')
           OR has_table_privilege(runtime_role,target,'TRUNCATE')
           OR has_table_privilege(runtime_role,target,'REFERENCES')
           OR has_table_privilege(runtime_role,target,'TRIGGER') THEN
            RAISE EXCEPTION 'Unsafe effective runtime rights on %',target;
        END IF;
        IF pg_has_role(runtime_role,(SELECT relowner FROM pg_class WHERE oid=target),'MEMBER') THEN
            RAISE EXCEPTION 'Runtime user must not own or inherit ownership on %',target;
        END IF;
        FOR col IN SELECT attname FROM pg_attribute WHERE attrelid=target AND attnum>0 AND NOT attisdropped LOOP
            IF has_column_privilege(runtime_role,target,col.attname,'UPDATE') IS DISTINCT FROM
               (target='public.central_bank_manual_review_grants'::regclass AND col.attname IN ('RevokedBy','RevokedAtUtc')) THEN
                RAISE EXCEPTION 'Unexpected column UPDATE right on %.%',target,col.attname;
            END IF;
        END LOOP;
    END LOOP;
END $$;
-- Existing exact bank/nomination/plan reads, row locks and audit INSERT must
-- already be separately authorized; do not broaden them through this script.
