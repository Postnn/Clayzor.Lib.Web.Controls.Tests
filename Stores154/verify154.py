"""Synthetic SQLite model of S07/S08 commands captured after Dapper. Run only on trusted input."""
import json
from pathlib import Path
import sqlite3
import sys
import xml.etree.ElementTree as ET

if not __debug__:
    raise RuntimeError("Enable assertions")


def load(path):
    if path.suffix==".json":
        return json.loads(path.read_text(encoding="utf-8"))["commands"]
    return [json.loads(line[4:]) for node in ET.parse(path).iter()
            if node.tag.endswith("StdOut") and node.text
            for line in node.text.splitlines() if line.startswith("S07 ")]


db=sqlite3.connect(":memory:")
db.executescript("""
CREATE TABLE vwСклады(КодСклада INT,Склад,IBAN,Филиал,Примечание,От,До,
 КодТипаСклада,КодРесурса,КодХранителя,КодРаспорядителя,КодМестаХранения,КодПодразделенияРаспорядителя);
CREATE TABLE ТипыСкладов(КодТипаСклада,ТипСклада);
CREATE TABLE Ресурсы(КодРесурса,РесурсРус);
CREATE TABLE vwЛица(КодЛица,Кличка);
CREATE TABLE МестаХранения(КодМестаХранения,МестоХранения);
CREATE TABLE vwПодразделенияЛиц(КодПодразделенияЛица,Подразделение);
INSERT INTO ТипыСкладов VALUES(21,'Type');
INSERT INTO Ресурсы VALUES(2,'Goods');
INSERT INTO vwЛица VALUES(7,'Keeper'),(8,'Owner');
INSERT INTO МестаХранения VALUES(4,'Depot');
INSERT INTO vwПодразделенияЛиц VALUES(9,'Shipping');
INSERT INTO vwСклады(КодСклада,Склад,IBAN,КодМестаХранения) VALUES
 (29,'E','X',1),(20,'C','Y',3),(12,'A','Z',4),(22,'D','D',5),(15,'B','B',7),
 (51,'A1','',2),(52,'C1',NULL,2),(53,'D1','F',NULL),(54,'B1',NULL,NULL);
UPDATE vwСклады SET КодТипаСклада=21,КодРесурса=2,КодХранителя=7,КодРаспорядителя=8,КодПодразделенияРаспорядителя=9 WHERE КодСклада=12;
PRAGMA query_only=ON;
""")
expected=[12,15,20,22,29]
commands=sorted(load(Path(sys.argv[1])),key=lambda c:c["page"])
assert [c["page"] for c in commands]==[1,2,3]
seen=[]
for command in commands:
    sql=command["sql"].replace("dbo.","").replace("DATEADD(day,-1,До)","date(До,'-1 day')")
    args={k:None if v=={} else v for k,v in command["args"].items()}
    cursor=db.execute(sql,args)
    rows=cursor.fetchall()
    if command["page"]==1:
        row=dict(zip([col[0] for col in cursor.description],rows[0]))
        assert [row[k] for k in ("TypeName","Storage","Resource","Keeper","Manager","ManagerDepartment")]==["Type","Depot","Goods","Keeper","Owner","Shipping"]
    ids=[row[0] for row in rows]
    assert all(row[-1]==5 for row in rows)
    assert ids==expected[2*command["page"]-2:2*command["page"]]
    print("S07",command["page"],ids,"total=5")
    seen.extend(ids)
assert seen==expected
for remove in (" AND (s.КодМестаХранения IS NOT NULL)", " AND (s.IBAN IS NOT NULL AND s.IBAN<>'')"):
    assert sql.count(remove)==1
    ids=[row[0] for row in db.execute(sql.replace(remove,""),dict(args,Start=1,Finish=99))]
    assert ids!=expected
    print("one condition removed",ids)
