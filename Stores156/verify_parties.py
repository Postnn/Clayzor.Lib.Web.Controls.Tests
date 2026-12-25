"""Check the exact plan projection with an isolated model of the Persons read threshold."""
from pathlib import Path
import json
import sqlite3
import sys
import xml.etree.ElementTree as ET

if not __debug__:
    raise RuntimeError("Enable assertions")
path=Path(sys.argv[1])
if path.suffix==".json":
    sql=json.loads(path.read_text(encoding="utf-8"))["plan"]
else:
    captures=[json.loads(line[5:]) for node in ET.parse(path).iter() if node.tag.endswith("StdOut") and node.text
              for line in node.text.splitlines() if line.startswith("PLAN ")]
    assert len(set(captures))==1 and len(captures)==4
    sql=captures[0]
sql=sql.replace("dbo.","").replace("DATEADD(day,-1,s.До)","date(s.До,'-1 day')")
db=sqlite3.connect(":memory:")
levels={71:1,72:4,801:0,802:0}
db.create_function("fn_Лица_УровеньДоступа",1,levels.get)
db.executescript("""
CREATE TABLE vwЛица(КодЛица,Кличка);
INSERT INTO vwЛица VALUES(71,'Same'),(72,'Same'),(801,'Secret A'),(802,'Secret B');
CREATE TABLE vwСклады(КодСклада,КодТипаСклада,КодХранителя,КодРаспорядителя,От,До);
INSERT INTO vwСклады VALUES(41,21,71,72,NULL,NULL),(42,21,801,72,NULL,NULL),(43,21,71,802,NULL,NULL),
 (44,21,NULL,72,NULL,NULL),(45,21,71,NULL,NULL,NULL),(46,21,801,802,NULL,NULL),(47,21,999,998,NULL,NULL);
CREATE TABLE ТипыСкладов(КодТипаСклада,ТипСклада);
INSERT INTO ТипыСкладов VALUES(21,'Type');
CREATE TABLE vwОтчётыПоСкладам(КодТипаОтчётаПоСкладам,КодСклада,Порядок,Склад,Ресурс,Хранитель,Распорядитель);
INSERT INTO vwОтчётыПоСкладам SELECT 1,КодСклада,60-КодСклада,'Dock','Goods','#801','#802' FROM vwСклады;
INSERT INTO vwОтчётыПоСкладам VALUES(2,41,12,'Other','Goods','Other','Other');
PRAGMA query_only=ON;
""")
db.row_factory=sqlite3.Row
rows=list(db.execute(sql,{"Report":1}))
assert [r["Id"] for r in rows]==[47,46,45,44,43,42,41]
for row,pair in zip(rows,[(None,None),(None,None),(71,None),(None,72),(71,None),(None,72),(71,72)]):
    assert (row["KeeperId"],row["ManagerId"])==pair
    assert (row["Keeper"],row["Manager"])==tuple("Same" if i else None for i in pair)
    print(row["Id"],pair)
levels[71]=0
assert all(r["KeeperId"] is None and r["Keeper"] is None for r in db.execute(sql,{"Report":1}))
print("7 rows, independent join visibility, order and revocation OK")
