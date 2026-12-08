import json, sys
from pathlib import Path
source=Path(sys.argv[1])
manifest=json.loads(Path(__file__).with_name("browser_checkpoints.json").read_text())
for path in sorted({x["path"] for x in manifest}):
    file=source/path
    lines=file.read_text().splitlines()
    for c in sorted((x for x in manifest if x["path"]==path and not x.get("evidenceOnly")),key=lambda x:x["after"],reverse=True):
        i=c["after"]
        assert lines[i-1]==c["anchor"], (path,c["tc"],lines[i-1])
        marker=('console.log("REPORT5_TC_PASS '+c["tc"]+'")') if c["tc"] else ""
        if marker and c["when"]: marker="if ("+c["when"]+") "+marker
        lines[i:i]=([c["code"]] if c["code"] else [])+(["    "+marker] if marker else [])
    file.write_text("\n".join(lines)+"\n")
