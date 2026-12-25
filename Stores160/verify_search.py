"""Replay trusted TRX (or published evidence). Only literal words are modelled for the two inventory UDFs."""
import json
from pathlib import Path
import sqlite3
import sys
import xml.etree.ElementTree as ET

if not __debug__:
    raise RuntimeError("Enable assertions")
path=Path(sys.argv[1])
commands=json.loads(path.read_text(encoding="utf-8"))["commands"] if path.suffix==".json" else [
    json.loads(line[4:]) for node in ET.parse(path).iter() if node.tag.endswith("StdOut") and node.text
    for line in node.text.splitlines() if line.startswith("S19 ")]
db=sqlite3.connect(":memory:")
db.executescript("""
CREATE TABLE vwЛица(КодЛица,Кличка);
INSERT INTO vwЛица VALUES(7,'North'),(8,''),(9,NULL);
CREATE TABLE vwСклады(КодСклада,Склад,IBAN,КодХранителя,КодРаспорядителя,КодРесурса,КодТипаСклада,Филиал,Примечание,От,До);
INSERT INTO vwСклады VALUES
(101,'Dock A','AX',7,9,4,1,'','',NULL,NULL),
(102,'Dock B','BX',7,10,5,2,'','','2026-01-01','2026-12-26'),
(103,'West','',8,9,4,3,'North','','2026-01-01','2026-12-20'),
(104,'East','',NULL,9,4,1,'','',NULL,NULL),
(105,'NullName','',9,9,4,1,'','',NULL,NULL),
(106,'O''Brien','',8,9,4,1,'','','2026-12-27','2027-01-10');
PRAGMA query_only=ON;
""")
expected=dict(zero=[],one=[101],two=[101,102],nickname=[101,102],ordered=[101,102],reverse=[],
              empty=[101,102,103,106],null=[],emptyKeeper=[103],missingKeeper=[],nullName=[],
              all=[101],duplicate=[102],disjoint=[],manager=[102],resource=[102],literal=[106],ui=[103])
expected["except"]=[]
assert len(commands)==len(expected) and {c["tag"] for c in commands}==expected.keys()
for c in commands:
    sql=c["sql"].replace("dbo.","")
    args={k:None if v=={} else v for k,v in c["args"].items()}
    if c["tag"]=="ui":
        sql=sql.replace("DATEADD(day,-1,До)","date(До,'-1 day')")
    else:
        pre,sql=sql.split("SELECT s.КодСклада AS Id")
        assert "fn_ReplaceKeySymbols(Инвентаризация.fn_SplitWords(@SearchText))" in pre
        assert "REPLACE(@pattern,'  ',' ')" in pre and "REPLACE(@pattern,N' ',N'% ')" in pre
        value=args["SearchText"]
        args["pattern"]=None if value is None else "%"+"% ".join(value.split())+"%"
        sql="SELECT s.КодСклада AS Id"+sql.replace("+","||")
    ids=[r[0] for r in db.execute(sql,args)]
    assert ids==expected[c["tag"]],(c["tag"],ids)
    print(c["tag"],ids)
# Same baseline, same instant. Alternatives are diagnostic only.
def ids(condition):
    return [r[0] for r in db.execute("SELECT КодСклада FROM vwСклады WHERE КодСклада IN(101,102,103,106) AND ("+
        condition+") ORDER BY КодСклада",dict(now="2026-12-25 12:00:00"))]
active="(От IS NULL OR От<=@now) AND (До IS NULL OR До>@now)"
variants={"legacy 1":("ifnull(До,'1980-01-01')<@now AND ifnull(datetime(До,'-1 day'),'2050-01-01')>@now",[101]),
          "legacy 0":("datetime(До,'-1 day')<@now",[102,103]),
          "candidate active":(active,[101,102]),"candidate inactive":("NOT ("+active+")",[103,106]),
          "candidate expired":("До<=@now",[103])}
for name,(predicate,want) in variants.items():
    assert ids(predicate)==want
    print("D5",name,want)
