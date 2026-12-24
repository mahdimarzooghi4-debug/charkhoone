import importlib.util
import pathlib
import sys
import unittest
from unittest.mock import patch
from contextlib import redirect_stdout
import io

module_path=pathlib.Path(__file__).with_name("customer-web-audience-repair.py")
spec=importlib.util.spec_from_file_location("repair",module_path)
repair=importlib.util.module_from_spec(spec);spec.loader.exec_module(repair)
class RepairTests(unittest.TestCase):
    def setUp(self):
        self.direct=[]
        self.scope=[]
        self.operations=[]
    def get(self,path,*args):
        if path=="clients":
            q=next(x for x in args if x.startswith("clientId=")).split("=")[1]
            return [{"id":q,"clientId":q,"enabled":True,"publicClient":False,"attributes":{}}]
        if path.endswith("/default-client-scopes"):return [{"id":"shared","name":"profile"}]
        if path.endswith("/optional-client-scopes"):return []
        if path.startswith("client-scopes/"):return self.scope
        if path.startswith("clients/"+repair.CLIENT+"/protocol-mappers"):return self.direct
        raise AssertionError(path)
    def cli(self,*args,body=None):
        self.operations.append((args,body))
        assert args[1].startswith("clients/"+repair.CLIENT+"/protocol-mappers/models")
        if args[0]=="create":self.direct.append({**body,"id":"new-mapper"})
        elif args[0]=="delete":self.direct.clear()
        else:raise AssertionError(args)
        return ""
    def run_mode(self,*args):
        with patch.object(repair,"get",self.get),patch.object(repair,"cli",self.cli),patch.object(sys,"argv",["test",*args]),redirect_stdout(io.StringIO()) as out:
            repair.main()
            return out.getvalue()
    def test_dry_run_apply_scoped_and_rollback(self):
        self.assertIn("READ_ONLY_NO_CHANGE",self.run_mode())
        self.assertEqual(self.operations,[])
        self.assertIn("APPLIED_AND_VERIFIED",self.run_mode("--apply"))
        self.assertEqual(len(self.operations),1)
        self.assertEqual(self.direct[0]["config"],repair.MAPPER["config"])
        self.assertIn("NO_CHANGE_DIRECT",self.run_mode("--apply"))
        self.assertEqual(len(self.operations),1)
        self.assertIn("ROLLED_BACK_DEDICATED",self.run_mode("--rollback"))
        self.assertEqual(len(self.operations),2)
    def test_keycloak_normalized_mapper_is_not_duplicated_and_can_rollback(self):
        self.direct=[{**repair.MAPPER,"id":"new-mapper","config":{**repair.MAPPER["config"],
                      "introspection.token.claim":"true","userinfo.token.claim":"false"}}]
        self.assertIn("NO_CHANGE_DIRECT",self.run_mode("--apply"))
        self.assertEqual(self.operations,[])
        self.assertIn("ROLLED_BACK_DEDICATED",self.run_mode("--rollback"))
        self.assertEqual(len(self.operations),1)
    def test_conflicting_client_audience_fails_closed(self):
        self.direct=[{**repair.MAPPER,"id":"new-mapper","config":{**repair.MAPPER["config"],"included.client.audience":""}}]
        with self.assertRaises(RuntimeError): self.run_mode("--rollback")
        self.assertEqual(self.operations,[])
    def test_bridge_conflict_fails_closed(self):
        self.scope.append({"protocolMapper":"oidc-audience-mapper","config":{"included.custom.audience":repair.BRIDGE,"access.token.claim":"true"}})
        with self.assertRaises(RuntimeError): self.run_mode("--apply")
        self.assertEqual(self.operations,[])
if __name__=="__main__":unittest.main()
