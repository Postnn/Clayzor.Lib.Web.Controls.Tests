"""Replay a captured StoreSoapRead command on an isolated Unicode model. No SQL Server code-page claim."""
from pathlib import Path
import json
import sqlite3
import sys
import xml.etree.ElementTree as ET

if not __debug__:
    raise RuntimeError("Enable assertions")
path=Path(sys.argv[1])
if path.suffix==".json":
    item=json.loads(path.read_text(encoding="utf-8"))["read"]
else:
    captures=[json.loads(line[7:]) for node in ET.parse(path).iter() if node.tag.endswith("StdOut") and node.text
              for line in node.text.splitlines() if line.startswith("S20SQL ")]
    assert len(captures)==2 and captures[0]==captures[1]
    item=captures[0]
assert item["args"]=={"Id":42}
assert item["sql"].count("CONVERT(varchar(100),")==2
sql=item["sql"].replace("CONVERT(varchar(100),","short_text(").replace("dbo.","").replace("+","||")
db=sqlite3.connect(":memory:")
db.create_function("short_text",1,lambda s:None if s is None else s[:100])
db.create_function("LEN",1,lambda s:None if s is None else len(s.rstrip(" ")))
db.executescript("""
CREATE TABLE vwСклады(КодСклада,Склад,IBAN,КодХранителя,КодРаспорядителя,КодТипаСклада,КодРесурса);
CREATE TABLE vwЛица(КодЛица,Кличка);
INSERT INTO vwЛица VALUES(7,'Банк & Ко'),(8,'');
INSERT INTO vwСклады VALUES(42,'Склад <А> & Б','I',7,9,2,183),(43,'','I',8,NULL,2,NULL),
 (44,'N','',99,9,1,183),(46,NULL,'I',7,9,2,183),(47,'','',NULL,NULL,NULL,NULL);
""")
db.execute("INSERT INTO vwЛица VALUES(9,?)",("Я"*104,))
db.execute("INSERT INTO vwСклады VALUES(45,?,'',9,9,1,183)",("Ж"*105,))
db.execute("PRAGMA query_only=ON")
def row(i):
    return db.execute(sql,{"Id":i}).fetchone()
assert row(42)==(7,9,2,183,"I/Склад <А> & Б","Банк & Ко",7,"Банк & Ко","Склад <А> & Б")
assert row(43)==(8,None,2,None,"I","",8,"","")
assert row(44)[4:]==("N",None,None,None,"N")
assert row(45)[4:]==("Ж"*100,"Я"*100,9,"Я"*104,"Ж"*105)
assert row(46)[4] is None
assert row(47)[4]==""
assert row(999) is None
print("S20 SQL: 7 rows including missing, hidden keeper, NULL, empty and 100/104/105 OK")
