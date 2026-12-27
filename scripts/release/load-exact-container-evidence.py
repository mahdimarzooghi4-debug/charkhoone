"""Release-candidate CI only: verify and load the exact successful container workflow artifacts.
No registry push, credentials to production or live deployment. Fail closed on missing provenance.
"""
from __future__ import annotations

import hashlib
import json
import os
import re
import subprocess
import sys
import tarfile
import time
import zipfile
from pathlib import Path

REPO = "mahdimarzooghi4-debug/charkhoone"
BRANCHES = {"feature/bank-plan-structured-20261227", "feature/acceptance-security-remediation-20261227"}
ARTIFACTS = {"api":"charkhoone-customer-otp-api", "worker":"charkhoone-unified-worker", "web":"charkhoone-customer-session-web"}

def require(ok, message):
    if not ok:
        raise RuntimeError(message)

def sha256(path):
    with open(path,"rb") as f:
        return hashlib.file_digest(f,"sha256").hexdigest()

def gh(path):
    return json.loads(subprocess.check_output(["gh","api",path]))

def checked_payload(archive: Path, folder: Path, service: str, expected_sha: str):
    """Read only the three named artifact entries; no generic archive extraction."""
    name = f"charkhoone-{service}.tar.gz"
    with zipfile.ZipFile(archive) as z:
        require(sorted(z.namelist()) == sorted(["SHA256SUMS","release-manifest.txt",name]), "wrong archive entries")
        for entry in ("SHA256SUMS","release-manifest.txt",name):
            with z.open(entry) as src, open(folder/entry,"xb") as dst:
                import shutil
                shutil.copyfileobj(src,dst)
    sums={}
    for line in (folder/"SHA256SUMS").read_text().splitlines():
        digest, filename=line.split("  ",1)
        require(filename in (name,"release-manifest.txt") and filename not in sums and re.fullmatch(r"[a-f0-9]{64}",digest),"invalid inner checksum")
        sums[filename]=digest
    require(set(sums)=={name,"release-manifest.txt"} and all(sha256(folder/key)==value for key,value in sums.items()),"inner checksum mismatch")
    manifest=dict(line.split("=",1) for line in (folder/"release-manifest.txt").read_text().splitlines())
    tag=f"charkhoone-{service}:{expected_sha}"
    require(manifest.get("git_sha")==expected_sha and manifest.get("image")==tag and manifest.get("deployment")=="none", "wrong release manifest")
    payload=folder/name
    with tarfile.open(payload,"r:gz") as t:
        saved=json.load(t.extractfile("manifest.json"))
        require(len(saved)==1 and saved[0].get("RepoTags")==[tag],"unexpected image archive tag")
        cfg_path=saved[0].get("Config","")
        require(re.fullmatch(r"blobs/sha256/[0-9a-f]{64}",cfg_path),"unsupported image config path")
        cfg=t.extractfile(cfg_path).read()
        config_id="sha256:"+hashlib.sha256(cfg).hexdigest()
        require(cfg_path.endswith(config_id.split(":")[1]),"image config hash mismatch")
        cfg_json=json.loads(cfg)
        require(cfg_json["config"]["Labels"]["org.opencontainers.image.revision"]==expected_sha,"image revision mismatch")
        idx=json.load(t.extractfile("index.json"))
        indexed=idx["manifests"]
        require(len(indexed)==1 and re.fullmatch(r"sha256:[0-9a-f]{64}",indexed[0]["digest"]),"invalid image index")
        ids={config_id,indexed[0]["digest"]}
        require(manifest["image_id"] in ids,"manifest image id mismatch")
    return tag,payload,ids

def wait_run(sha, branch):
    until=time.monotonic()+900
    while time.monotonic()<until:
        records=gh(f"repos/{REPO}/actions/workflows/container-images.yml/runs?head_sha={sha}&event=push&per_page=20")["workflow_runs"]
        candidates=[r for r in records if r["head_sha"]==sha and r["head_branch"]==branch and r["event"]=="push"
                    and r.get("head_repository",{}).get("full_name")==REPO]
        if candidates:
            newest=max(candidates,key=lambda r:(r["run_number"],r["run_attempt"]))
            if newest["status"]=="completed":
                require(newest["conclusion"]=="success","exact container workflow failed")
                return newest["id"]
        time.sleep(10)
    raise RuntimeError("exact container workflow did not finish in time")

def main():
    sha=os.environ.get("GITHUB_SHA","")
    branch=os.environ.get("GITHUB_REF_NAME","")
    require(os.environ.get("GITHUB_ACTIONS")=="true" and os.environ.get("GITHUB_EVENT_NAME")=="push" and os.environ.get("GITHUB_REPOSITORY")==REPO
            and branch in BRANCHES and re.fullmatch(r"[a-f0-9]{40}",sha),"release CI scope required")
    require(subprocess.check_output(["git","rev-parse","HEAD"],text=True).strip()==sha,"checkout mismatch")
    temp=Path(os.environ["RUNNER_TEMP"])/"exact-container-evidence"
    proof=temp/"verified-inputs.json"
    if len(sys.argv)==3 and sys.argv[1]=="--bind-scan":
        data=json.loads(proof.read_text())
        out=Path(sys.argv[2])/"metadata"
        manifest=dict(line.split("=",1) for line in (out/"evidence-manifest.txt").read_text().splitlines())
        require(data["sha"]==sha and manifest["release_sha"]==sha,"scan sha mismatch")
        for service,a in data["images"].items():
            require(manifest[f"{service}_image_id"]==a["loaded_image_id"],"scan image identity mismatch")
        (out/"exact-container-inputs.json").write_text(json.dumps(data,indent=2)+"\n")
        with (out/"artifact-sha256.txt").open("a") as f:f.write(sha256(out/"exact-container-inputs.json")+"  metadata/exact-container-inputs.json\n")
        return
    require(len(sys.argv)==1,"invalid command")
    temp.mkdir()
    run=wait_run(sha,branch)
    inputs={"sha":sha,"branch":branch,"container_run_id":run,"images":{}}
    artifacts=gh(f"repos/{REPO}/actions/runs/{run}/artifacts?per_page=100")["artifacts"]
    for service,prefix in ARTIFACTS.items():
        matches=[a for a in artifacts if a["name"]==f"{prefix}-{sha}" and not a["expired"]]
        require(len(matches)==1,"missing or duplicate exact container artifact")
        a=matches[0]
        require(a.get("workflow_run",{}).get("head_sha")==sha and a.get("workflow_run",{}).get("id")==run,"wrong artifact provenance")
        d=a.get("digest","")
        require(re.fullmatch(r"sha256:[0-9a-f]{64}",d),"artifact has no sha256 digest")
        folder=temp/service;folder.mkdir()
        archive=folder/"artifact.zip"
        # curl drops Authorization on cross-host redirects; restrict scheme to HTTPS.
        url=f"https://api.github.com/repos/{REPO}/actions/artifacts/{int(a['id'])}/zip"
        subprocess.run(["curl","--fail","--silent","--show-error","--location","--proto","=https","--proto-redir","=https",
                        "--retry","2","-H","Authorization: Bearer "+os.environ["GH_TOKEN"],"-o",str(archive),url],check=True)
        require(sha256(archive)==d.split(":")[1] and archive.stat().st_size==a["size_in_bytes"],"artifact hash/length mismatch")
        tag,payload,ids=checked_payload(archive,folder,service,sha)
        subprocess.run(["docker","load","-i",str(payload)],check=True)
        loaded=subprocess.check_output(["docker","image","inspect",tag,"--format","{{.Id}}"],text=True).strip()
        require(loaded in ids,"loaded image identity mismatch")
        inputs["images"][service]={"artifact_id":a["id"],"artifact_digest":d,"archive_sha256":sha256(payload),"loaded_image_id":loaded}
        archive.unlink();payload.unlink()
    proof.write_text(json.dumps(inputs,indent=2)+"\n")
    print("EXACT_CONTAINER_ARCHIVES_VERIFIED_AND_LOADED",run)

if __name__=="__main__":
    main()
