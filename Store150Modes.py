"""Check the commands from Store150RecoveryTests.Predicates in a synthetic SQLite model."""
import json
import sqlite3
import sys
import xml.etree.ElementTree as ET

if not __debug__:
    raise RuntimeError("Enable assertions")
db = sqlite3.connect(":memory:")
db.executescript("""
CREATE TABLE vwСклады(КодСклада,Склад,IBAN,Филиал,Примечание,От,До,КодТипаСклада,КодРесурса,КодХранителя,КодРаспорядителя,КодМестаХранения,КодПодразделенияРаспорядителя);
CREATE TABLE ТипыСкладов(КодТипаСклада,ТипСклада);
CREATE TABLE Ресурсы(КодРесурса,РесурсРус);
CREATE TABLE vwЛица(КодЛица,Кличка);
CREATE TABLE МестаХранения(КодМестаХранения,МестоХранения);
CREATE TABLE vwПодразделенияЛиц(КодПодразделенияЛица,Подразделение);

INSERT INTO vwСклады(КодСклада,Склад) VALUES(31,''),(32,'X'),(33,NULL);
""")
results = {}
for node in ET.parse(sys.argv[1]).iter():
    if node.tag.endswith("StdOut"):
        for line in (node.text or "").splitlines():
            if line.startswith("S150 "):
                command = json.loads(line[5:])
                sql = command["sql"].replace("dbo.", "").replace("DATEADD(day,-1,До)", "date(До,'-1 day')")
                args = {k: None if v == {} else v for k,v in command["args"].items()}
                rows = db.execute(sql,args).fetchall()
                assert all(row[-1] == len(rows) for row in rows)
                key = (command["mode"],command["i"])
                assert key not in results
                results[key] = sorted(row[0] for row in rows)
print(results)
assert results == {(23,0):[31], (24,0):[32], (23,1):[32], (24,1):[32],
                   (23,2):[31,32,33], (24,2):[31,32,33]}
