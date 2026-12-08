"""Create synchronized Report 5 evidence files from an actual versioned TRX run."""
import argparse, csv, io, json, re
from collections import Counter, defaultdict
from pathlib import Path
from xml.etree import ElementTree as ET
import xlsxwriter
from docx import Document
from docx.shared import Inches, Pt, RGBColor
from docx.oxml import OxmlElement
from docx.oxml.ns import qn

ROOT = Path(__file__).resolve().parent
REPO = "https://github.com/ductrong1710/GFA26SE110"
BASE_BE = "5473f66d05c53cb7815c8c1b220afc562befb9d9"
BASE_FE = "3f29b01bc5cb4a8ac9015dd11b254f0c60fcef39"
p=argparse.ArgumentParser()
p.add_argument("--trx",required=True,type=Path)
p.add_argument("--run",required=True)
p.add_argument("--sha",required=True)
p.add_argument("--date",required=True)
p.add_argument("--artifact",required=True)
p.add_argument("--browser-evidence",type=Path)
p.add_argument("--out",required=True,type=Path)
a=p.parse_args()
a.out.mkdir(parents=True,exist_ok=True)
runid="CI-"+a.run
url=REPO+"/actions/runs/"+a.run
artifact=REPO+"/actions/runs/"+a.run+"/artifacts/"+a.artifact

def read_sheets(path):
    parts=re.split(r"<PARSED TEXT FOR SHEET: \d+ / \d+ TABS\nTAB NAME: ([^>\n]+)>\n",path.read_text(encoding="utf-8"))
    result={}
    for name,body in zip(parts[1::2],parts[2::2]):
        rows=list(csv.reader(io.StringIO(body.strip("\n"))))
        if not rows: raise ValueError("Empty sheet "+name)
        width=len(rows[0])
        # The indexed historical CI inventory is truncated at its final row; preserve intact rows only.
        if name=="CI Evidence" and len(rows[-1])!=width: rows.pop()
        if any(len(r)!=width for r in rows): raise ValueError("Malformed CSV "+name)
        result[name]=[r[1:] for r in rows]
    return result

def dicts(sheet): return [dict(zip(sheet[0],r)) for r in sheet[1:]]
def sheet(rows,header): return [header]+[[r.get(h,"") for h in header] for r in rows]
def num(v): return int(float(v or 0))
def tcid(i): return f"TC-{i:03d}"
base=read_sheets(ROOT/"Test_Cases_baseline.txt")
unit=read_sheets(ROOT/"Unit_Test_baseline.txt")
cases=dicts(base["Test Cases"])
commitments=dicts(base["Commitment"])
bycover={c["Covers"]:c for c in commitments}
metadata=json.loads((ROOT/"new_component_cases.json").read_text(encoding="utf-8"))
byid={c["TC ID"]:c for c in cases}
assert len(byid)==341
raw=[]
for trx in sorted(a.trx.rglob("*.trx")):
    root=ET.parse(trx).getroot()
    definitions={e.get("id"):e for e in root.findall(".//{*}UnitTest")}
    for result in root.findall(".//{*}UnitTestResult"):
        name=result.get("testName","")
        d=definitions.get(result.get("testId"))
        method=d.find("{*}TestMethod") if d is not None else None
        cls=method.get("className","") if method is not None else ""
        methodname=method.get("name","") if method is not None else ""
        level="Component" if "FarmMonitoring.UnitTests" in (cls+" "+name) else "Integration"
        raw.append({"name":name,"class":cls,"method":methodname,"id":result.get("testId",""),
            "outcome":result.get("outcome",""),"duration":result.get("duration",""),"start":result.get("startTime",""),
            "file":trx.name,"level":level})
assert raw,"No TRX test results"
assert all(r["level"] in ("Component","Integration") for r in raw)
outcomes=Counter(r["outcome"] for r in raw)
name_index=defaultdict(list)
direct=defaultdict(list)
for r in raw:
    name_index[r["name"]].append(r)
    for n in set(re.findall(r"(?<![A-Za-z0-9])TC[-_](\d{3})(?!\d)",r["name"]+" "+r["method"])):
        direct[tcid(int(n))].append(r)
reviewed=json.loads((ROOT/"reviewed_integration_cases.json").read_text(encoding="utf-8"))
for tc,cls,method,argument,condition in reviewed:
    matches=[r for r in raw if cls in r["class"]+" "+r["name"] and re.search(r"\b"+re.escape(method)+r"\b",r["method"]+" "+r["name"]) and (argument is None or argument in r["name"])]
    if matches: direct[tc]=matches
old_evidence={c["TC ID"]:c.get("Evidence / assertion","") for c in cases}
old_counted={c["TC ID"]:c["Counted"] for c in cases}
original_fields=list(base["Test Cases"][0])
for m in metadata:
    c=bycover[m["covers"]]
    row={h:"" for h in original_fields}
    row.update({"TC ID":m["id"],"Covers":m["covers"],"Type":"Feature rule","Workflow":c["Workflow"],
        "Level":"Component","Technique":"Boundary value" if m["kind"]=="B" else "Equivalence partitioning",
        "Title / condition":m["title"],"Related IDs":m["related"],"Precondition":"Isolated fixture; no database or live provider",
        "Test data":m["data"],"Procedure":"Execute "+m["fn"]+" using the specified input and assert the expected result.",
        "Expected result":m["expected"],"Owner":c["Owner"],"Slot":"Component rule "+m["kind"],"Counted":"No",
        "Scope":"Core","Execution mode":"CI","Source method / API":m["matchClass"]+"."+m["method"],
        "Selected run result":"Not run"})
    assert m["id"] not in byid
    cases.append(row);byid[m["id"]]=row
    direct[m["id"]]=[r for r in raw if m["matchClass"] in (r["class"]+" "+r["name"]) and re.search(r"\b"+re.escape(m["method"])+r"\b",r["name"]+" "+r["method"])]
# Separate the new, correctly allocated proposed commitment from the historical allocation.
selection={
"F-01":[1,311,2],"F-02":[3,342,313],"F-03":[4,5,7],"F-04":[355,356,357],
"F-05":[319,10,320],"F-06":[323,11,343],"F-07":[16,17,333],"F-08":[358,359,360],
"F-09":[362,363,364],"F-10":[346,347,348],"F-11":[19,336,20],"F-12":[365,366,368],
"F-13":[327,21,328],"F-14":[369,370,371],"F-15":[349,350,351],"F-16":[14,329,330],
"F-17":[22,344,338],"F-18":[339,340,345],"F-19":[24,341,25],"F-20":[352,353,354]}
selected={tcid(i) for ids in selection.values() for i in ids}
for feature,ids in selection.items():
    for i,k in zip(ids,("N","B","A")):
        c=byid[tcid(i)];assert c["Covers"]==feature and c["Level"]=="Component",(feature,i)
        c["Slot"]="Component rule "+k
        c["Technique"]="Boundary value" if k=="B" else "Equivalence partitioning"
for c in cases:
    c["Original counted"]=old_counted.get(c["TC ID"],"")
    if c["Covers"].startswith("F-") and c["Type"]=="Feature rule":
        c["Counted"]="Yes" if c["TC ID"] in selected else "No"
        if c["Counted"]=="No": c["Slot"]="Supplemental rule coverage"
    c["Previous evidence"]=old_evidence.get(c["TC ID"],"")
    c["Selected run result"]="Not run"
    c["Evidence / assertion"]=""
    c["Round 3"]="";c["Run 3"]=""
# Match explicit TC tags and previous exact test identities; do not infer from broad suite totals.
used=set()
for c in sorted(cases,key=lambda x:(x["Counted"]!="Yes",x["TC ID"])):
    id=c["TC ID"]
    if c["Level"] not in ("Component","Integration"): continue
    matches=direct.get(id,[])
    old=old_evidence.get(id,"").split(" | ")[0]
    if not matches and old.startswith("FarmMonitoring."): matches=name_index.get(old,[])
    if not matches: continue
    matches=[r for r in matches if r["level"]==c["Level"]]
    if not matches: continue
    keys={(r["name"],r["id"]) for r in matches}
    if keys & used: continue
    if any(r["outcome"]=="Failed" for r in matches): result="Failed"
    elif all(r["outcome"]=="Passed" for r in matches): result="Passed"
    else: continue
    used |= keys
    c["Selected run result"]=result;c["Round 3"]=result;c["Run 3"]=runid
    c["Evidence / assertion"]="; ".join(r["name"]+" | "+r["id"] for r in matches)+" | "+url+" | "+artifact
    c["Execution mode"]="CI"
# The prior browser run used the same product source (only verification code changed).
# Each scenario is registered at most once; no inferred UI or NFR result.
browser=[("TC-299","public-rental-and-repair","147303790621",
    "Public consultation to verified deposit, agreement, installation and activated rental; public-consultation.spec.js"),
    ("TC-302","crop-chrome","147303790778",
    "Owner journal, Admin assignment, Engineer advice, follow-up, resolution and reopening; crop-support.spec.js")]
for id,scenario,job,description in browser:
    c=byid[id];c.update({"Selected run result":"Passed","Round 3":"Passed","Run 3":"CI-48015606576",
        "Execution mode":"CI","Evidence / assertion":description+" | "+REPO+"/actions/runs/48015606576/job/"+job})
# Explicit checkpoint IDs must appear in a successful browser job log; no inference from totals.
if a.browser_evidence:
    for evidence in json.loads(a.browser_evidence.read_text(encoding="utf-8")):
        id=evidence["tc"]
        c=byid[id]
        assert c["Level"]=="System"
        c.update({"Selected run result":"Passed","Round 3":"Passed","Run 3":"CI-"+str(evidence["run"]),
            "Execution mode":"CI","Evidence / assertion":evidence["source"]+" | "+evidence["url"]})
# Preserve all historical raw rows; append current exact test rows.
rawheader=base["CI Evidence"][0]
base["CI Evidence"] += [[r["level"],r["name"],r["outcome"],r["duration"],r["start"],r["id"],r["file"],url] for r in raw]
counted=[c for c in cases if c["Counted"]=="Yes"]
assert len(counted)==196,(len(counted),Counter(x["Level"] for x in counted))
assert Counter(c["Level"] for c in counted)=={"Component":60,"Integration":84,"System":52}
def count(rows):
    total=len(rows);passed=sum(x["Selected run result"]=="Passed" for x in rows)
    failed=sum(x["Selected run result"]=="Failed" for x in rows)
    return total,passed+failed,passed,failed,total-passed-failed,passed/total if total else 0
for c in commitments:
    f=c["Covers"];rows=[x for x in counted if x["Covers"]==f]
    if f.startswith("F-"):
        c.update({"Min Component":3,"Min Integration":2,"Min System":2,
                  "Rule allocation basis":"Three Component (N/B/A), two Integration, two System"})
    n,e,passed,failed,missing,ratio=count(rows)
    c.update({"Designed counted":n,"Executed counted":e,"Passed counted":passed,
        "Main pass":sum(x["Type"]=="Feature main flow" and x["Selected run result"]=="Passed" for x in rows),
        "Coverage status":"Passed" if n==num(c["Min total"]) and passed==n else ("Failed" if e==n else "Execution pending")})
base["Commitment"]=sheet(commitments,base["Commitment"][0])
base["Test Cases"]=sheet(cases,original_fields+["Original counted","Previous evidence"])
for r in dicts(base["Traceability"]):
    pass
traces=dicts(base["Traceability"])
for tr in traces:
    ids=list(dict.fromkeys(re.findall(r"TC-\d{3}",tr["TC links"])))
    for m in metadata:
        if tr["ID"] in re.findall(r"(?:FR|BR)-\d{3}",m["related"]): ids.append(m["id"])
    ids=list(dict.fromkeys(ids))
    tr["TC links"]=", ".join(ids)
    tr["Verified related TC"]=", ".join(i+" ("+byid[i]["Selected run result"]+")" for i in ids if i in byid and byid[i]["Selected run result"] in ("Passed","Failed")) or "No verified result"
    tr["Acceptance status"]="Linked design; all linked results present" if ids and all(i in byid and byid[i]["Selected run result"] in ("Passed","Failed") for i in ids) else "Execution evidence incomplete"
base["Traceability"]=sheet(traces,base["Traceability"][0])
for name,key in [("By Workflow","Workflow"),("By Owner","Owner"),("By Type","Type")]:
    groups=list(dict.fromkeys(x[key] for x in counted))
    base[name]=[base[name][0]]+[[g,*count([x for x in counted if x[key]==g])] for g in groups]
n,e,passed,failed,missing,rate=count(counted)
stats=[["Metric / level","Required / target","Designed","Executed","Passed","Failed","Not run","Result / ratio"]]
for level,minimum in [("Component",60),("Integration",84),("System",52)]:
    stats.append([level,minimum,*count([x for x in counted if x["Level"]==level])])
stats.append(["All commitment tests",196,n,e,passed,failed,missing,rate])
main=[x for x in counted if x["Type"]=="Feature main flow"]
stats.append(["Mandatory feature main flows",20,*count(main)])
ci=sum(x["Selected run result"] in ("Passed","Failed") and x["Execution mode"]=="CI" for x in counted)
stats.append(["CI executed counted cases",0.5,n,ci,"","","",ci/n])
demo=dicts(base["Demo Scenarios"])
demostat={}
for typ in ("Main","Exception"):
    rr=[x for x in demo if x["Type"]==typ];d=len(rr);dp=sum(x["Result"]=="Passed" for x in rr);df=sum(x["Result"]=="Failed" for x in rr)
    demostat[typ]=(dp,d)
    stats.append(["UAT "+typ.lower(),.75 if typ=="Main" else .5,d,dp+df,dp,df,d-dp-df,dp/d if d else 0])
stats.append([])
stats.append(["Release criterion","Threshold","Measured / evidence","Decision"])
gates=[
["Committed test count executed","196",e,"Met" if e>=196 else "Not met"],
["Committed test pass rate",">75%",rate,"Met" if rate>.75 else "Not met"],
["No unexecuted commitment cases","0",missing,"Met" if missing==0 else "Not met"],
["Mandatory main-flow pass rate","≥75%",count(main)[5],"Met" if count(main)[5]>=.75 else "Not met"],
["Executed in CI","≥50%",ci/n,"Met" if ci/n>=.5 else "Not met"],
["Use case completion","≥27 of 35 and ≥20 medium UC","Not verified","Not demonstrated"],
["Open Critical / Major","≤1 / ≤3","Severity register not complete","Not demonstrated"],
["Main demo pass rate","≥75%",demostat["Main"][0]/demostat["Main"][1],"Met" if demostat["Main"][0]/demostat["Main"][1]>=.75 else "Not met"],
["Exception demo pass rate","≥50%",demostat["Exception"][0]/demostat["Exception"][1],"Met" if demostat["Exception"][0]/demostat["Exception"][1]>=.5 else "Not met"],
["R2 planned pass rate","≥90%",rate,"Met" if rate>=.9 else "Not met"],
["R2 core acceptance","100%","Not verified","Not demonstrated"],
["Independent authorship","Repository demonstration","Not assessed","Not demonstrated"],
["Process grades","Each ≥2; overall ≥5","Not supplied","Not demonstrated"]]
stats+=gates;base["Test Statistics"]=stats
base["Test Runs"].append([runid,a.date,a.sha,"ubuntu-24.04 / .NET 10 / PostgreSQL 18","Full backend regression",
    sum(r["level"]=="Component" for r in raw),sum(r["level"]=="Integration" for r in raw),len(raw),
    outcomes["Passed"],outcomes["Failed"],len(raw)-outcomes["Passed"]-outcomes["Failed"],url,artifact,
    "dotnet test FarmMonitoring.slnx --configuration Release --no-build --no-restore --logger trx --results-directory TestResults",
    "Product source "+BASE_BE+"; verification-only changes; no staging or physical acceptance"])
if a.browser_evidence:
    ev=json.loads(a.browser_evidence.read_text(encoding="utf-8"))
    if ev:
        br=str(ev[0]["run"])
        base["Test Runs"].append(["CI-"+br,a.date,BASE_BE+" / "+BASE_FE,"Integrated Playwright / disposable PostgreSQL",
            "Explicit system-condition checkpoints","","",len(ev),len(ev),0,0,REPO+"/actions/runs/"+br,"",
            "Report 5 browser verification with explicit checkpoints","Only checkpoint markers from passed jobs; not staging UAT"])
base["Test Runs"].append(["CI-48015606576","08/12/2026",BASE_BE+" / "+BASE_FE,"Integrated Playwright / disposable PostgreSQL",
    "Browser matrix: 7 jobs","","",7,7,0,0,REPO+"/actions/runs/48015606576","",
    "Report 5 browser verification workflow","Seven successful scenario jobs; not seven additional counted TCs; not UAT"])
for r in raw:
    if r["outcome"]=="Failed":
        base["Execution Issues"].append([runid+" / "+r["name"],"Failed in full regression",url+" | "+artifact])
for book in (base,unit):
    for row in book["Cover"][1:]:
        if row[0]=="Backend tested revision":row[1]=a.sha
        if row[0]=="Frontend tested revision":row[1]=BASE_FE
        if row[0]=="CI run":row[1]=url
        if row[0]=="TRX artifact":row[1]=artifact
        if row[0]=="Selected backend run":row[1]=runid
        if row[0]=="Document issue date":row[1]=a.date
        if row[0]=="Round policy":row[1]="Rounds 1–2 preserved; Round 3 records the selected regression and reviewed browser evidence."
        if row[0]=="Commitment status":row[1]="Proposed reconstructed commitment; 3 Component / 2 Integration / 2 System per feature. Signed Review 2 baseline not supplied."
# Unit workbook, one sheet per function, previous rounds retained.
reg=dicts(unit["Unit Register"])
regmap={r["TC ID"]:r for r in reg}
for m in metadata:
    reg.append({"TC ID":m["id"],"Function":m["fn"],"Type N/A/B":m["kind"],"Counted":"No",
        "Selected run result":"Not run","Selected run":"","Evidence":""})
for r in reg:
    c=byid[r["TC ID"]]
    r.update({"Counted":c["Counted"],"Selected run result":c["Selected run result"],"Selected run":c["Run 3"],"Evidence":c["Evidence / assertion"]})
unit["Unit Register"]=sheet(reg,unit["Unit Register"][0])
fnrows=dicts(unit["Functions"]);fnmap={r["Function"]:r for r in fnrows}
for m in metadata:
    if m["fn"] not in fnmap:
        name=("U%02d "%(len(fnrows)+1)+m["fn"].split(".")[0])[:31]
        f={"Sheet":name,"Function":m["fn"],"Related":m["related"],"Designed cases":0,"Verified passed":0,"TC IDs":""}
        fnrows.append(f);fnmap[m["fn"]]=f
        unit[name]=[["Condition / assertion"]]+[[label] for label in ["Function","TC ID","Precondition","Input / selected test condition","Procedure","Expected return / exception","Type (N/A/B)","Round 1 (P/F)","Run 1","Date 1","Round 2 (P/F)","Run 2","Date 2","Round 3 (P/F)","Run 3","Date 3","Defect ID","Evidence (TRX test name / ID)","Counted in Commitment"]]
    f=fnmap[m["fn"]];s=unit[f["Sheet"]];col=len(s[0]);s[0].append("UTCID%02d"%col)
    vals={"Function":m["fn"],"TC ID":m["id"],"Precondition":"Isolated fixture","Input / selected test condition":m["data"],
          "Procedure":"Invoke "+m["fn"],"Expected return / exception":m["expected"],"Type (N/A/B)":m["kind"]}
    for row in s[1:]:row.append(vals.get(row[0],""))
for f in fnrows:
    s=unit[f["Sheet"]];labels={row[0]:row for row in s[1:]}
    ids=labels["TC ID"][1:]
    for j,id in enumerate(ids,1):
        c=byid[id];rr=c["Selected run result"];run=c["Run 3"]
        values={"Round 3 (P/F)":{"Passed":"P","Failed":"F"}.get(rr,"Not run"),"Run 3":run,"Date 3":a.date if run else "",
            "Evidence (TRX test name / ID)":c["Evidence / assertion"],"Counted in Commitment":c["Counted"]}
        for label,v in values.items():
            if label in labels:labels[label][j]=v
    f["Designed cases"]=len(ids);f["Verified passed"]=sum(byid[i]["Selected run result"]=="Passed" for i in ids);f["TC IDs"]=", ".join(ids)
unit["Functions"]=sheet(fnrows,unit["Functions"][0])
u=[["Case type","Designed","Passed","Failed","Not run","Share"]]
for k in ("N","B","A"):
    rr=[byid[r["TC ID"]] for r in reg if r["Type N/A/B"]==k]
    nn,ee,pp,ff,mm,ra=count(rr);u.append([k,nn,pp,ff,mm,nn/len(reg)])
unit["Statistics"]=u

# Use computed caches for numeric metrics and retain exact raw execution IDs.
def write_book(book,path):
    w=xlsxwriter.Workbook(str(path),{"strings_to_formulas":False,"strings_to_urls":False})
    head=w.add_format({"bold":True,"font_color":"#FFFFFF","bg_color":"#17365D","text_wrap":True,"valign":"vcenter","border":1})
    body=w.add_format({"text_wrap":True,"valign":"top","border":1,"border_color":"#D6DDE5","font_size":10})
    pct=w.add_format({"num_format":"0.0%","border":1,"border_color":"#D6DDE5"})
    good=w.add_format({"font_color":"#166534","bg_color":"#DCFCE7","text_wrap":True})
    bad=w.add_format({"font_color":"#991B1B","bg_color":"#FEE2E2","text_wrap":True})
    for name,rows in book.items():
        sh=w.add_worksheet(name[:31]);sh.freeze_panes(1,1);sh.hide_gridlines(2)
        if not rows:continue
        headers=rows[0]
        for j,h in enumerate(headers):
            sh.write(0,j,h,head)
            longest=max([len(str(r[j])) for r in rows[:101] if len(r)>j]+[len(str(h))])
            sh.set_column(j,j,min(53,max(13,longest*.55+2)))
        sh.set_row(0,32)
        for i,row in enumerate(rows[1:],1):
            for j,v in enumerate(row):
                h=headers[j] if j<len(headers) else ""
                numeric=h in {"Min Component","Min Integration","Min System","Min total","Designed counted","Executed counted","Passed counted","Main pass","Designed","Executed","Passed","Failed","Not run","Unit","Integration","Total","Skipped","Designed cases","Verified passed"}
                if isinstance(v,(int,float)): sh.write_number(i,j,v,pct if ("rate" in str(h).lower() or "ratio" in str(h).lower() or h=="Share") else body)
                elif numeric and re.fullmatch(r"\d+(?:\.\d+)?",str(v)):sh.write_number(i,j,float(v),body)
                else:sh.write(i,j,str(v),good if v in ("Passed","Met","P") else bad if v in ("Failed","Not run","Not met","F","Not demonstrated") else body)
            sh.set_row(i,32 if name not in ("Test Cases","Traceability") else 56)
        if len(headers)>1 and len(rows)>1:sh.autofilter(0,0,len(rows)-1,len(headers)-1)
    w.close()

write_book(base,a.out/"Report5_Test_Cases.xlsx")
write_book(unit,a.out/"Report5_Unit_Test.xlsx")
d=Document()
sec=d.sections[0];sec.top_margin=Inches(.75);sec.bottom_margin=Inches(.75);sec.left_margin=Inches(.85);sec.right_margin=Inches(.85)
normal=d.styles["Normal"];normal.font.name="Times New Roman";normal.font.size=Pt(11)
for sty in ("Title","Heading 1","Heading 2"):
    d.styles[sty].font.name="Times New Roman";d.styles[sty].font.color.rgb=RGBColor.from_string("17365D")
d.styles["Heading 1"].font.size=Pt(15)
footer=sec.footer.paragraphs[0];footer.alignment=2;footer.add_run("FA26SE181 | Report 5 | ")
field=OxmlElement("w:fldSimple");field.set(qn("w:instr"),"PAGE");footer._p.append(field)
d.add_heading("CAPSTONE PROJECT REPORT",0)
d.add_heading("Report 5 – Software Test Documentation",1)
d.add_paragraph("UAV-Assisted IoT Platform for Farm Monitoring and Sensor Data Collection")
d.add_paragraph("FA26SE181 | SEP490 / SET490\nSupervisor: Nguyen Van Chien\nTruong Duc Trong — SE182423\nPham Tuyet Ngoc — SE180605\nHoang Thi Nhat Le — SE180395\nTruong Gia Bao — SE180545\nHo Chi Minh City, December 2026")
d.add_paragraph("Document issue date: "+a.date+"\nSelected backend run: "+runid)
d.add_page_break()
table_no=0
def table(caption,headers,rows):
    global table_no
    table_no+=1;d.add_paragraph("Table "+str(table_no)+". "+caption,style="Caption")
    t=d.add_table(rows=1,cols=len(headers));t.style="Table Grid"
    for cell,v in zip(t.rows[0].cells,headers):
        cell.text=str(v);cell.paragraphs[0].runs[0].bold=True
        shade=OxmlElement("w:shd");shade.set(qn("w:fill"),"DCE6F1");cell._tc.get_or_add_tcPr().append(shade)
    tr=t.rows[0]._tr.get_or_add_trPr();tr.append(OxmlElement("w:tblHeader"))
    for row in rows:
        cells=t.add_row().cells
        for c,v in zip(cells,row):c.text=str(v)
        for c in cells:
            for p in c.paragraphs:
                for r in p.runs:r.font.size=Pt(9)
    return t
d.add_heading("Record of Changes",1)
table("Revision history",["Date","A/M/D","Change"],[["08/12/2026","A","Initial test documentation and companion workbooks"],[a.date,"M","Retained historical rounds; revised component allocation and current CI evidence"]])
d.add_heading("1. Test Environment & Test Data",1)
d.add_paragraph("Product source: Backend "+BASE_BE+"; Frontend "+BASE_FE+". Verification commit: "+a.sha+". The test branch extends the pinned backend with verification sources; product branches remain separate.")
table("Environment and test levels",["Item","Configuration"],[["Backend","ubuntu-24.04, .NET 10, xUnit, PostgreSQL 18 disposable fixture, FFmpeg"],["Frontend","Playwright Chrome, Edge, Firefox; disposable backend, mock PayOS"],["Component","Isolated validators, calculators, fake repositories; normal, boundary, abnormal"],["Integration","API and migrated PostgreSQL; invalid input, authorization, transitions"],["System / E2E","Browser role workflows and NFRs"],["Acceptance","Staging, representative workflow owners, separate demo register"]])
d.add_paragraph("Backend: dotnet restore FarmMonitoring.slnx; dotnet build FarmMonitoring.slnx --configuration Release; dotnet test FarmMonitoring.slnx --configuration Release --no-build --no-restore --logger trx --results-directory TestResults.")
d.add_paragraph("CI provisions PostgreSQL 18; fixtures create and dispose isolated databases, seed synthetic accounts, farms, zones and device records. Browser workflows use synthetic data and mock provider payments. No production credentials or actual customer data. Physical UAV and staging validation require separate evidence.")
d.add_heading("2. Test Cases & Test Procedures",1)
d.add_paragraph("Proposed reconstructed Review 2 baseline: 20 features × 7 + 4 workflows + 44 transitions/checkpoints + 8 NFRs = 196. The signed Review 2 commitment has not been supplied. Each feature is allocated three Component, two Integration and two System cases. Supplemental cases remain registered; historic allocation is retained in the workbook.")
table("Minimum by level",["Level","Required"],[["Component",60],["Integration",84],["System",52],["Total",196],["UAT (excluded)",8]])
table("Feature commitment",["Covers","Workflow","Feature","Designed","Executed","Passed"],[[r["Covers"],r["Workflow"],r["Capability / condition"],r["Designed counted"],r["Executed counted"],r["Passed counted"]] for r in commitments if r["Kind"]=="Feature"])
d.add_paragraph("Select the pinned environment, prepare the stated precondition and input, execute the test procedure, assert the expected result, and retain the run ID and evidence. All procedures and round records are in the Test Cases workbook.")
for f in ["WF-01","WF-02","WF-03","WF-04","Shared"]:
    d.add_heading(f+" representative tests",2)
    sample=[]
    for feat in [r["Covers"] for r in commitments if r["Kind"]=="Feature" and r["Workflow"]==f]:
        sample.extend(x for x in counted if x["Covers"]==feat and x["Level"]=="Component" and x["Slot"].endswith("B"))
        sample.extend(x for x in counted if x["Covers"]==feat and x["Type"]=="Feature main flow")
    table(f+" selected cases",["TC / Covers / level / technique / owner","Input and procedure","Expected result / round result"],
          [[x["TC ID"]+" / "+x["Covers"]+"\n"+x["Level"]+"; "+x["Technique"]+"\n"+x["Owner"],x["Test data"]+"\n"+x["Procedure"],x["Expected result"]+"\n"+x["Selected run result"]+" "+x["Run 3"]] for x in sample])
d.add_heading("3. Test Report",1)
d.add_paragraph("Selected full backend evidence: "+url+"\nTRX artifact: "+artifact)
table("Raw regression results",["Level","Total","Passed","Failed","Other"],[[level,len(rr),sum(x["outcome"]=="Passed" for x in rr),sum(x["outcome"]=="Failed" for x in rr),sum(x["outcome"] not in ("Passed","Failed") for x in rr)] for level in ("Component","Integration") for rr in [[r for r in raw if r["level"]==level]]])
table("Commitment results by level",["Level","Designed","Executed","Passed","Failed","Not run","Pass rate"],[[level,*count([c for c in counted if c["Level"]==level])[:5],f"{count([c for c in counted if c['Level']==level])[5]:.1%}"] for level in ("Component","Integration","System")]+[["Total",n,e,passed,failed,missing,f"{rate:.1%}"]])
for k in ("By Workflow","By Owner","By Type"):
    table(k,base[k][0],[[*r[:-1],f"{r[-1]:.1%}"] for r in base[k][1:]])
table("Council 1.1 and R2 release gates",["Criterion","Threshold","Measured","Decision"],[[g[0],g[1],f"{g[2]:.1%}" if isinstance(g[2],float) else g[2],g[3]] for g in gates])
d.add_paragraph("Release decision: "+("All documented gates met." if all(g[3]=="Met" for g in gates) else "Submission readiness not demonstrated. Unexecuted cases and unverified release gates remain."))
d.add_heading("4. Defect Summary",1)
table("Severity definitions",["Severity","Definition"],[["Critical","Show-stopper; user cannot complete a use case"],["Major","Clear business logic error"],["Minor","Limited nonblocking impact"],["Cosmetic","Visual/text issue without behavior impact"]])
failed_raw=[r for r in raw if r["outcome"]=="Failed"]
table("Failed regression executions",["Test","Status","Evidence"],[[r["name"],"Failed; triage required",url] for r in failed_raw] or [["None in selected backend run","Passed","TRX"]])
d.add_paragraph("Open Critical/Major defect thresholds require a reviewed defect register and issue disposition; CI failure counts are not severity counts.")
d.add_heading("5. Non-Functional Test Results",1)
nr=dicts(base["NFR Results"])
table("NFR measurements",["NFR / TC","Target and measurement method","Result / measured value"],[[x["NFR"]+" / "+x["TC ID"],x["Target"]+"\n"+x["Measurement condition"],x["Result"]+" / "+x["Measured value"]] for x in nr])
d.add_heading("6. Validation Results",1)
table("Staging validation scenarios",["DS / WF / OBJ","Scenario / expected","Owner / result / evidence"],[[x["DS ID"]+" / "+x["Workflow"]+" / "+x["OBJ"],x["Scenario"]+"\n"+x["Expected outcome"],x["Owner"]+"\n"+x["Result"]+"\n"+x["Evidence"]] for x in demo])
d.add_paragraph("Staging participants, dated execution and feedback are recorded only when actual acceptance evidence is supplied. Browser CI is not representative-user UAT.")
d.add_heading("7. Coverage & Traceability Matrix",1)
d.add_paragraph("The matrix counts distinct requirement conditions, not repeated test executions. A linked passing assertion does not establish full requirement acceptance. The companion Traceability sheet retains the full design and result links.")
for pref in ["FR-","BR-","TR-","WF-","NFR-"]:
    rows=[x for x in traces if x["ID"].startswith(pref)]
    if not rows:continue
    d.add_heading(pref.rstrip("-")+" conditions",2)
    table("Requirement conditions and test results",["ID / priority","Condition","TC / execution evidence"],[[x["ID"]+" / "+x["Priority / type"],x["Requirement / condition"],x["TC links"]+"\n"+x["Verified related TC"]] for x in rows])
d.add_paragraph("Companion workbooks: Report5_Test_Cases.xlsx; Report5_Unit_Test.xlsx. Source: "+REPO+"/tree/test/report5-verification/docs/testing/report5.")
d.save(a.out/"Report5_Software_Test_Documentation.docx")
summary={"run":a.run,"sha":a.sha,"raw":dict(outcomes),"registered":len(cases),"commitment":{"designed":n,"executed":e,"passed":passed,"failed":failed,"not_run":missing,"pass_rate":rate},"gates":gates}
(a.out/"verification_summary.json").write_text(json.dumps(summary,indent=2,ensure_ascii=False),encoding="utf-8")
print(json.dumps(summary,ensure_ascii=False))
