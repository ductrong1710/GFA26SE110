import json, re, subprocess, sys
from pathlib import Path
run,repo,out=sys.argv[1:]
manifest={x["tc"]:x for x in json.loads(Path(__file__).with_name("browser_checkpoints.json").read_text())}
jobs=json.loads(subprocess.check_output(["gh","api",f"repos/{repo}/actions/runs/{run}/jobs?per_page=100"]))
results={}
for job in jobs["jobs"]:
    if job["conclusion"]!="success":
        continue
    log=subprocess.check_output(["gh","api",f"repos/{repo}/actions/jobs/{job['id']}/logs"]).decode("utf-8",errors="replace")
    if not re.search(r"\b1 passed\b",log):
        continue
    for tc in sorted(set(re.findall(r"REPORT5_TC_PASS (TC-\d{3})(?!\d)",log))):
        if tc not in manifest:
            raise ValueError("Unknown TC checkpoint "+tc)
        entry=manifest[tc]
        results.setdefault(tc,{"tc":tc,"run":run,"url":job["html_url"],"source":entry["path"]+" checkpoint after pinned source line "+str(entry["after"])})
Path(out).write_text(json.dumps(list(results.values()),indent=2),encoding="utf-8")
print(json.dumps(list(results.values())))
