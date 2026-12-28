"""Offline unit fixture proving exact archive identity and rejecting changed input."""
import hashlib
import importlib.util
import io
import json
from pathlib import Path
import tarfile
import tempfile
import unittest
import zipfile

spec=importlib.util.spec_from_file_location("exact",Path(__file__).with_name("load-exact-container-evidence.py"))
exact=importlib.util.module_from_spec(spec);spec.loader.exec_module(exact)
SHA="a"*40

class ExactArchiveTests(unittest.TestCase):
    def fixture(self,root,wrong_tag=False,bad_sum=False):
        tag="charkhoone-api:"+SHA
        config=json.dumps({"config":{"Labels":{"org.opencontainers.image.revision":SHA}}}).encode()
        digest=hashlib.sha256(config).hexdigest()
        cfg="blobs/sha256/"+digest
        index="sha256:"+"b"*64
        payload=root/"charkhoone-api.tar.gz"
        with tarfile.open(payload,"w:gz") as t:
            for n,data in [(cfg,config),("manifest.json",json.dumps([{"Config":cfg,"RepoTags":["wrong" if wrong_tag else tag]}]).encode()),("index.json",json.dumps({"manifests":[{"digest":index}]}).encode())]:
                info=tarfile.TarInfo(n);info.size=len(data);t.addfile(info,io.BytesIO(data))
        manifest=root/"release-manifest.txt"
        manifest.write_text(f"git_sha={SHA}\nimage={tag}\nimage_id={index}\ndeployment=none\n")
        sums=root/"SHA256SUMS"
        sums.write_text(f"{'0'*64 if bad_sum else exact.sha256(payload)}  {payload.name}\n{exact.sha256(manifest)}  {manifest.name}\n")
        archive=root/"artifact.zip"
        with zipfile.ZipFile(archive,"w") as z:
            for f in (payload,manifest,sums):z.write(f,f.name)
        return archive,tag,index
    def test_exact(self):
        with tempfile.TemporaryDirectory() as d:
            root=Path(d);archive,tag,index=self.fixture(root);out=root/"out";out.mkdir()
            result,_,ids=exact.checked_payload(archive,out,"api",SHA);self.assertEqual(tag,result);self.assertIn(index,ids)
    def test_wrong_tag(self):
        with tempfile.TemporaryDirectory() as d:
            root=Path(d);archive,_,_=self.fixture(root,wrong_tag=True);out=root/"out";out.mkdir()
            with self.assertRaises(RuntimeError):exact.checked_payload(archive,out,"api",SHA)
    def test_bad_checksum(self):
        with tempfile.TemporaryDirectory() as d:
            root=Path(d);archive,_,_=self.fixture(root,bad_sum=True);out=root/"out";out.mkdir()
            with self.assertRaises(RuntimeError):exact.checked_payload(archive,out,"api",SHA)
if __name__=="__main__":unittest.main()
