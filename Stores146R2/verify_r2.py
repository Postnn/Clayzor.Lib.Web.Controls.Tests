"""Independent command checks. Use only a trusted fresh TRX or the reviewed evidence fixture.
python -X utf8 -I verify_r2.py <focus.trx | evidence.json>
"""
import datetime
import json
from pathlib import Path
import re
import sqlite3
import sys
import xml.etree.ElementTree as ET

if not __debug__:
    raise RuntimeError("Run without -O")


def commands(path):
    if path.suffix == ".json":
        yield from json.loads(path.read_text(encoding="utf-8"))["commands"]
        return
    for node in ET.parse(path).iter():
        if node.tag.endswith("StdOut") and node.text:
            for line in node.text.splitlines():
                if line.startswith("R2 "):
                    yield json.loads(line[3:])


db = sqlite3.connect(":memory:")
log = {}
for item in commands(Path(sys.argv[1])):
    key = item["tag"],item["index"]
    assert key not in log
    log[key] = item
used = set()


def execute(tag, index=0, replace=None):
    item = log[tag,index]
    used.add((tag,index))
    sql = item["sql"].replace("dbo.", "").replace("ISNULL(", "ifnull(")
    sql = sql.replace("DATEADD(day,-1,До)", "date(До,'-1 day')")
    if "--151" in sys.argv and "N'#'" in sql:
        # SQL Server CONVERT в двух строковых выражениях §7. NULL остаётся NULL.
        sql = sql.replace("ISNULL(", "ifnull(").replace("CONVERT(nvarchar(max),", "(")
        sql = sql.replace("N'#'+CONVERT(nvarchar(11),", "'#'||(")
    if "fn_ДействующиеЛица" in sql:
        assert item["args"]["Day"] == {}
        sql = sql.replace("fn_ДействующиеЛица(@Day)", "active")
    top = re.search(r"TOP \((@\w+)\)",sql)
    if top:
        sql = sql.replace(top[0],"",1)+"\nLIMIT "+top[1]
    if replace:
        old,new = replace
        assert sql.count(old)==1, old
        sql = sql.replace(old,new)
    args = {k: None if v=={} else v for k,v in item["args"].items()}
    for key in item["dates"]:
        args[key] = datetime.datetime.fromisoformat(args[key]).date().isoformat()
    db.execute("PRAGMA query_only=ON")
    try:
        return db.execute(sql,args).fetchall()
    finally:
        db.execute("PRAGMA query_only=OFF")


# Physical order is independent of Store ID. Adjacent pairs tie on all four fields.
db.executescript("""
CREATE TABLE vwСклады(seq INTEGER PRIMARY KEY,КодСклада INT,Склад,IBAN,Филиал,Примечание,От,До,
 КодТипаСклада,КодРесурса,КодРаспорядителя,КодХранителя,КодМестаХранения,КодПодразделенияРаспорядителя);
CREATE TABLE vwПодразделенияЛиц(КодПодразделенияЛица,Подразделение);
CREATE TABLE vwЛица(КодЛица,Кличка);
CREATE TABLE ТипыСкладов(КодТипаСклада,Псевдоним,ТипСклада);
CREATE TABLE Ресурсы(КодРесурса,РесурсРус);
CREATE TABLE МестаХранения(КодМестаХранения,МестоХранения);
CREATE TABLE active(КодЛица);
""")
for seq in range(32):
    store = 32-seq
    a,b,c,d = map(int, f"{seq//2:04b}")
    db.execute("INSERT INTO vwСклады(seq,КодСклада,Склад,IBAN,Филиал,Примечание,От) VALUES(?,?,?,?,?,?,?)",
               (seq,store,a,1-b,c,1-d,store))
auto = "Склад ASC, IBAN DESC, Филиал ASC, Примечание DESC, КодСклада"
desc = "Склад ASC, IBAN DESC, Филиал ASC, КодСклада DESC"
expected = [key for low in range(31,0,-2) for key in (low,low+1)]


def collect(tag,clause,mutation=None):
    result = []
    for i in range(7):
        command = log[tag,i]
        assert "ROW_NUMBER() OVER(ORDER BY "+clause+")" in command["sql"]
        args = command["args"]
        assert (args["Start"],args["Finish"]) == (5*i+1,5*i+5)
        rows = execute(tag,i,mutation)
        assert len(rows)==min(5,32-5*i) and all(row[-1]==32 for row in rows)
        result.extend(row[0] for row in rows)
    assert sorted(result)==list(range(1,33))
    return result


assert collect("id-auto",auto)==expected
assert collect("id-desc",desc)==list(range(32,0,-1))
print("stable",expected,"explicit DESC",collect("id-desc",desc))
for drop in [", КодСклада",", Филиал ASC",", Примечание DESC",", Филиал ASC, Примечание DESC"]:
    changed = collect("id-auto",auto,(auto,auto.replace(drop,"")))
    assert changed != expected, drop
    print("detected removal",drop,changed[:5])
db.executescript("""
DELETE FROM vwСклады;
INSERT INTO vwЛица VALUES(7,'Alpha');
INSERT INTO vwСклады(КодСклада,КодХранителя) VALUES(1,999),(2,NULL),(3,7);
""")
current = [r[0] for r in execute("caption")]
# SQLite BINARY order is a local example. The differing null buckets do not require a collation assumption.
legacy = [r[0] for r in db.execute("""SELECT s.КодСклада FROM vwСклады s LEFT JOIN vwЛица k
 ON k.КодЛица=s.КодХранителя ORDER BY ifnull(k.Кличка,'#'||s.КодХранителя),s.КодСклада""")]
if "--151" in sys.argv:
    assert current==[2,1,3] and legacy==[2,1,3]
else:
    assert current==[1,2,3] and legacy==[2,1,3]
print("caption by ID 1=>#999, 2=>NULL, 3=>Alpha; current",current,"V4 model",legacy)

db.executescript("""
CREATE TABLE НастройкиПараметры(Параметр,ЗначениеПоУмолчанию);
CREATE TABLE vwНастройки(Параметр,Значение,КодНастройкиКлиента,КодНастройкиОбщей);
INSERT INTO НастройкиПараметры VALUES ('StoreSrchText','DEFAULT'),('StoreSrchChecked','');
INSERT INTO vwНастройки VALUES ('StoreSrchText','LOCAL',11,0),('StoreSrchText','COMMON',0,0),
 ('StoreSrchChecked','Text',0,0),('StoreSrchText','OTHER',11,9);
""")
for clid,expected_rows in {
    11:[("COMMON","COMMON"),("LOCAL","COMMON")],
    12:[("COMMON","COMMON")],
    0:[("COMMON","DEFAULT")]
}.items():
    rows=execute("profile"+str(clid))
    assert [(v,h) for k,v,h in rows if k=="StoreSrchText"]==expected_rows
    assert rows[0]==("StoreSrchChecked","Text","" if clid==0 else "Text")
    print("profile",clid,rows)

db.executescript("""
DELETE FROM vwСклады;
DELETE FROM vwЛица;
INSERT INTO vwЛица VALUES(10,'Keeper'),(11,'Owner');
INSERT INTO ТипыСкладов(КодТипаСклада,Псевдоним) VALUES(21,'Depot'),(19,'Other');
INSERT INTO Ресурсы VALUES(2,'Goods');
INSERT INTO МестаХранения VALUES(80,'ABCT00:19'),(81,'ABCT00:18');
""")
assert execute("string")==[(80,"ABCT00:19")]
for key,name,iban in [(92,"Dock","RX"),(93,"","RY"),(94,"",""),(95,"Rail",""),(96,"Other","OUT"),(97,"Selected","XX")]:
    db.execute("""INSERT INTO vwСклады(КодСклада,Склад,IBAN,КодТипаСклада,КодРесурса,КодХранителя,КодРаспорядителя)
                  VALUES(?,?,?,?,2,10,11)""",(key,name,iban,19 if key==96 else 21))
for i,ids in enumerate([[93,94,92,95],[93,94,92,95],[92],[93],[94],[95],[]]):
    rows=execute("captions",i)
    assert [r[0] for r in rows]==ids
    assert all(r[3:]==("Depot","Goods","Keeper","Owner") for r in rows)
print("captions, exclusion, forbidden ID and literal T00: OK")

for n in [499,500,501,503]:
    db.execute("DELETE FROM vwСклады")
    db.executemany("""INSERT INTO vwСклады(КодСклада,Склад,IBAN,КодТипаСклада,КодРесурса)
                   VALUES(?,?,?,21,2)""",((x,"S"+str(x),"I"+str(x)) for x in range(6001,6001+n)))
    tag=f"limit{n}"
    for i in [0,1]:
        assert [r[0] for r in execute(tag,i)]==list(range(6001,6001+min(n,501)))
    assert execute(tag,2)[0][0]==min(6500,6000+n)
    assert [r[0] for r in execute(tag,3)]==([6501] if n>500 else [])
    if n==503:
        tail=execute(tag,4)
        assert [r[0] for r in tail]==[6501,6502,6503] and all(r[-1]==503 for r in tail)
    print(tag,"visible",min(n,500),"HasMore",n>500)

# 2308, its child 301 and sibling 302 under a synonym parent. 400 is outside this subtree.
db.executescript("""
CREATE TABLE ТипыДокументов(КодТипаДокумента,Parent,L,R);
CREATE TABLE vwДокументы(КодДокумента,НазваниеДокумента,КодТипаДокумента);
CREATE TABLE vwЛицаДокументов(КодДокумента,КодЛица);
INSERT INTO ТипыДокументов VALUES(800,NULL,1,12),(2308,800,2,7),(301,2308,3,4),(302,800,8,9),(400,NULL,20,21);
INSERT INTO vwДокументы VALUES(41,'D41',2308),(42,'D42',301),(43,'D43',302),(44,'D44',301),(45,'D45',302),(46,'D46',400);
INSERT INTO vwЛицаДокументов VALUES(41,7),(42,8),(43,7),(43,8),(44,7),(44,7),(45,9),(46,7),(46,8);
""")
for group,expected_ids in enumerate([[41,42,43,44],[43],[41,43,44],[42,43]]):
    for i in range(8):
        result=execute("docs",group*8+i)
        ids=expected_ids if i<2 else [x for x in expected_ids if x==39+i]
        assert result==[(x,"D"+str(x)) for x in ids],(group,i,result)
    print("documents",group,expected_ids)
assert set(log)==used
print("OK",len(used),"R2 commands, no SQL Server evidence")
