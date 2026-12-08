"""Report 5 release audit: verify traceability and execution without counting unverified links."""
import argparse, json, zipfile
from xml.etree import ElementTree as ET
from pathlib import Path

NS={"s":"http://schemas.openxmlformats.org/spreadsheetml/2006/main"}
REL="{http://schemas.openxmlformats.org/officeDocument/2006/relationships}id"

def rows(file, sheet_name):
    with zipfile.ZipFile(file) as z:
        wb=ET.fromstring(z.read("xl/workbook.xml"))
        rel=ET.fromstring(z.read("xl/_rels/workbook.xml.rels"))
        paths={x.attrib["Id"]:x.attrib["Target"] for x in rel}
        target=next(s for s in wb.findall("s:sheets/s:sheet",NS) if s.get("name")==sheet_name)
        path=paths[target.get(REL)]
        path=path.lstrip("/") if path.startswith("/") else "xl/"+path
        shared=[]
        if "xl/sharedStrings.xml" in z.namelist():
            for si in ET.fromstring(z.read("xl/sharedStrings.xml")).findall("s:si",NS):
                shared.append("".join(t.text or "" for t in si.findall(".//s:t",NS)))
        def value(c):
            if c.get("t")=="inlineStr":return "".join(t.text or "" for t in c.findall(".//s:t",NS))
            v=c.find("s:v",NS)
            if v is None:return ""
            return shared[int(v.text)] if c.get("t")=="s" else (v.text or "")
        result=[]
        for row in ET.fromstring(z.read(path)).findall("s:sheetData/s:row",NS):
            current={}
            for c in row.findall("s:c",NS):
                col="".join(x for x in c.get("r","") if x.isalpha())
                current[col]=value(c)
            result.append(current)
        headers=result.pop(0)
        return [{name:row.get(col,"") for col,name in headers.items()} for row in result]

def audit(path):
    cases=rows(path,"Test Cases")
    trace=rows(path,"R3 Traceability")
    in_scope=[r for r in trace if r.get("Type") in {"FR","BR"}]
    approved=[r for r in in_scope if r.get("Coverage decision","").strip().lower() in {"verified","verified passed","covered and passed"}]
    missing=[r.get("ID") for r in in_scope if r not in approved]
    counted=[r for r in cases if r.get("Counted")=="Yes"]
    pending=[r["TC ID"] for r in counted if r.get("Selected run result") not in {"Passed","Failed"}]
    result={"test":"TC-380 / NFR-14","required_fr_br":len(in_scope),"verified_fr_br":len(approved),
            "unverified_ids":missing,"counted_cases":len(counted),"unexecuted_counted":pending,
            "result":"Passed" if in_scope and not missing else "Failed"}
    return result

if __name__=="__main__":
    p=argparse.ArgumentParser()
    p.add_argument("workbook",type=Path)
    p.add_argument("--out",type=Path)
    args=p.parse_args()
    result=audit(args.workbook)
    s=json.dumps(result,indent=2)
    if args.out:args.out.write_text(s,encoding="utf-8")
    print(s)
    raise SystemExit(0 if result["result"]=="Passed" else 1)
