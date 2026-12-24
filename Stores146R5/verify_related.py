"""Replay trusted FK5 commands. Optional fk, constant, subquery or old mutation must fail."""
import json
from pathlib import Path
import re
import sqlite3
import sys
import xml.etree.ElementTree as ET

if not __debug__:
    raise RuntimeError("Enable assertions")
path=Path(sys.argv[1])
commands=json.loads(path.read_text())["related"] if path.suffix==".json" else [
    json.loads(line[4:]) for node in ET.parse(path).iter() if node.tag.endswith("StdOut") and node.text
    for line in node.text.splitlines() if line.startswith("FK5 ")]
mutation=sys.argv[2] if len(sys.argv)>2 else "original"
fields=["Распорядитель","Хранитель","МестоХранения","ПодразделениеРаспорядителя"]
keys=["КодРаспорядителя","КодХранителя","КодМестаХранения","КодПодразделенияРаспорядителя"]
vectors=[[999,111,None,10,2,999,7,8,9,None,111,10],
         [111,999,10,None,999,2,8,9,None,7,10,111],
         [10,None,111,9,8,7,999,2,10,111,None,999],
         [None,10,9,111,7,8,2,999,111,10,999,None]]
assert all(len(set(row))==4 for row in zip(*vectors))
rank={None:0,10:1,111:2,2:3,999:4,7:5,9:5,8:6}
db=sqlite3.connect(":memory:")
db.executescript("""
CREATE TABLE vwСклады(physical INTEGER PRIMARY KEY,КодСклада INT,Склад,IBAN,Филиал,Примечание,От,До,
 КодТипаСклада,КодРесурса,КодРаспорядителя,КодХранителя,КодМестаХранения,КодПодразделенияРаспорядителя);
CREATE TABLE vwЛица(КодЛица,Кличка);
CREATE TABLE МестаХранения(КодМестаХранения,МестоХранения);
CREATE TABLE vwПодразделенияЛиц(КодПодразделенияЛица,Подразделение);
""")
for table in ("vwЛица","МестаХранения","vwПодразделенияЛиц"):
    db.executemany("INSERT INTO "+table+" VALUES(?,?)",[(7,"Alpha"),(8,"Beta"),(9,"Alpha")])
db.executemany("INSERT INTO vwСклады(КодСклада,"+",".join(keys)+") VALUES(?,?,?,?,?)",
               [(i,*(v[i-1] for v in vectors)) for i in range(12,0,-1)])
db.execute("PRAGMA query_only=ON")
index={(c["field"],c["direction"],c["size"],c["page"]):c for c in commands}
assert len(index)==len(commands)==144
failed=set()
for k,field in enumerate(fields):
    key,other=keys[k],keys[(k+1)%4]
    for direction,sign in [("ASC",1),("DESC",-1)]:
        expected=sorted(range(1,13),key=lambda i:(sign*rank[vectors[k][i-1]],i))
        for size in (1,2):
            ids=[]
            for page in range(1,12//size+1):
                c=index[field,direction,size,page]
                sql=c["sql"].replace("dbo.","").replace("DATEADD(day,-1,До)","date(До,'-1 day')")
                original=sql
                if mutation=="old":
                    sql=re.sub(r"ISNULL\(CONVERT\(nvarchar\(max\),(\(SELECT [^)]+\))\),CASE WHEN [^#]+#'.+? END\)",r"\1",sql)
                elif mutation=="subquery":
                    sql=sql.replace("=s."+key+"))","=s."+other+"))")
                elif mutation in ("fk","constant"):
                    sql=sql.replace("nvarchar(11),s."+key+")","nvarchar(11),"+("999" if mutation=="constant" else "s."+other)+")")
                assert mutation=="original" or sql!=original
                sql=sql.replace("ISNULL(","ifnull(").replace("CONVERT(nvarchar(max),","(")
                sql=sql.replace("N'#'+CONVERT(nvarchar(11),","'#'||(")
                rows=db.execute(sql,{a:None if b=={} else b for a,b in c["args"].items()}).fetchall()
                assert len(rows)==size and all(r[-1]==12 for r in rows)
                ids.extend(r[0] for r in rows)
            print(field,direction,size,ids)
            if ids!=expected:
                failed.add(field)
assert not failed,(mutation,sorted(failed))
