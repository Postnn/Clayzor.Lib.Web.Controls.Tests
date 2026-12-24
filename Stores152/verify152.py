"""Run with a trusted profile TRX (or published JSON), optionally followed by legacy client log files.
Checks §2, §4 and §7. SQLite in memory uses BINARY, not a SQL Server collation.
"""
from pathlib import Path
import json
import re
import sqlite3
import sys
import xml.etree.ElementTree as ET

if not __debug__:
    raise RuntimeError("Enable assertions")


def read(path):
    if path.suffix==".json":
        return json.loads(path.read_text(encoding="utf-8"))
    return {"commands":[json.loads(line[5:]) for node in ET.parse(path).iter()
                        if node.tag.endswith("StdOut") and node.text
                        for line in node.text.splitlines() if line.startswith("S152 ")]}


data=read(Path(sys.argv[1]))
commands={(c["tag"],c["i"]):c for c in data["commands"]}
assert len(commands)==len(data["commands"])
used=set()
db=sqlite3.connect(":memory:")
db.executescript("""
CREATE TABLE vwСклады(physical INTEGER PRIMARY KEY,КодСклада INT,Склад,IBAN,Филиал,Примечание,От,До,
 КодТипаСклада,КодРесурса,КодХранителя,КодРаспорядителя,КодМестаХранения,КодПодразделенияРаспорядителя);
CREATE TABLE ТипыСкладов(КодТипаСклада,ТипСклада);
CREATE TABLE Ресурсы(КодРесурса,РесурсРус);
CREATE TABLE vwЛица(КодЛица,Кличка);
CREATE TABLE МестаХранения(КодМестаХранения,МестоХранения);
CREATE TABLE vwПодразделенияЛиц(КодПодразделенияЛица,Подразделение);
INSERT INTO vwЛица VALUES(7,'Alpha'),(8,'Alpha');
INSERT INTO МестаХранения VALUES(7,'Alpha'),(8,'Alpha');
INSERT INTO vwПодразделенияЛиц VALUES(7,'Alpha'),(8,'Alpha');
""")


def execute(c,revert=False):
    sql=c["sql"].replace("dbo.","").replace("DATEADD(day,-1,До)","date(До,'-1 day')")
    if revert:
        sql,n=re.subn(r"ISNULL\(CONVERT\(nvarchar\(max\),(\(SELECT [^)]+\))\),CASE WHEN [^#]+#'.+? END\)",r"\1",sql)
        assert n==1,sql
    sql=sql.replace("ISNULL(","ifnull(").replace("CONVERT(nvarchar(max),","(")
    sql=sql.replace("N'#'+CONVERT(nvarchar(11),","'#'||(")
    db.execute("PRAGMA query_only=ON")
    try:
        return db.execute(sql,{k:None if v=={} else v for k,v in c["args"].items()}).fetchall()
    finally:
        db.execute("PRAGMA query_only=OFF")


def page(tag,i,ids,total):
    c=commands[tag,i]
    used.add((tag,i))
    rows=execute(c)
    assert [r[0] for r in rows]==ids,(tag,i,rows,ids)
    assert all(r[-1]==total for r in rows)
    return c


def directory(commands_by_version):
    db.execute("DELETE FROM vwСклады")
    db.executemany("INSERT INTO vwСклады(КодСклада,КодТипаСклада,КодРесурса) VALUES(?,?,?)",
                   [(-811,-1,1),(-812,-1,2),(819,19,2),(820,20,2),(821,21,2),(822,-1,2)])
    for name,c in commands_by_version.items():
        rows=execute(c)
        actual=sorted(row[0] for row in rows)
        expected=[-812,-811,821,822] if name=="earlyclient" else [-812,821]
        assert actual==expected and all(row[-1]==len(expected) for row in rows)
        print(name,actual)


db.executemany("INSERT INTO vwСклады(КодСклада,КодРаспорядителя) VALUES(?,?)",[(41,7),(42,7),(43,9),(44,None)])
for i in [0,1]:
    page("intersection1",i,[41],1)
    page("intersectionboth",i,[41],1)
    page("intersection0",i,[],0)
db.execute("INSERT INTO vwСклады(КодСклада,КодРаспорядителя) VALUES(45,7)")
page("intersectionPages",0,[41],2)
page("intersectionPages",1,[45],2)
print("manager 7 minus 42 -> 41; minus 41,42 -> empty; paged -> 41,45")
db.execute("DELETE FROM vwСклады")
for key,ref in [(6,None),(5,8),(4,999),(3,7),(2,None),(1,999)]:
    db.execute("""INSERT INTO vwСклады(КодСклада,КодХранителя,КодРаспорядителя,КодМестаХранения,КодПодразделенияРаспорядителя)
                  VALUES(?,?,?,?,?)""",(key,ref,ref,ref,ref))
for name in ["Хранитель","Распорядитель","МестоХранения","ПодразделениеРаспорядителя"]:
    tag="missing-"+name
    i=0
    for direction,order in [("ASC",[2,6,1,4,3,5]),("DESC",[3,5,1,4,2,6])]:
        for size in [1,2]:
            old=[]
            for pos in range(0,6,size):
                c=page(tag,i,order[pos:pos+size],6)
                assert ("END) "+direction+", КодСклада)") in c["sql"]
                old.extend(r[0] for r in execute(c,True))
                i+=1
            assert old!=order
            print(name,direction,size,order,"reverted",old)
    db.execute("DELETE FROM vwСклады WHERE КодСклада IN (5,6)")
    page(tag,6,[2,1],4)
    page(tag,7,[4,3],4)
    for k,v in [(5,8),(6,None)]:
        db.execute("""INSERT INTO vwСклады(КодСклада,КодХранителя,КодРаспорядителя,КодМестаХранения,КодПодразделенияРаспорядителя)
                      VALUES(?,?,?,?,?)""",(k,v,v,v,v))
assert used==set(commands)
binary=data.get("binary",{})
for log in sys.argv[2:]:
    path=Path(log)
    binary[path.stem]=next(json.loads(line[10:]) for line in path.read_text(encoding="utf-8-sig").splitlines() if line.startswith("DIRECTORY "))
if binary:
    assert {"earlyclient","samepublic","legacy","sameclient","recompiled"}<=set(binary)
    directory(binary)
print("OK",len(used),"app commands",len(binary),"binary calls")
