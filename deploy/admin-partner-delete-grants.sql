-- Apply as Charkhoone database owner after migration 20261219100000.
-- psql -v ON_ERROR_STOP=1 -1 -v app_role=<actual API runtime role> -f this-file
-- No blanket DELETE, table ownership, or other financial rights.
GRANT EXECUTE ON FUNCTION public.charkhoone_delete_unused_partner(text,uuid,uuid) TO :"app_role";
SELECT has_function_privilege(:'app_role','public.charkhoone_delete_unused_partner(text,uuid,uuid)','EXECUTE') AS can_delete_unused_partner;
