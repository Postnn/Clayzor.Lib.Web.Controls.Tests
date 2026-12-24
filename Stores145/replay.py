"""Replay captured Dapper statements on an in-memory relational fixture. Not SQL Server."""
from pathlib import Path
import json,sqlite3,sys,xml.etree.ElementTree as ET
fixture=json.loads(Path(__file__).with_name("Search.json").read_text(encoding="utf-8-sig"))
commands={c["name"]:c for e in ET.parse(sys.argv[1]).iter() if e.tag.endswith("StdOut") and e.text
          for line in e.text.splitlines() if line.startswith("COMMAND ") for c in [json.loads(line[8:])]}
db=sqlite3.connect(":memory:")
db.executescript("""
create table vwСклады(КодСклада integer,Склад text,IBAN text,Филиал text,Примечание text,От text,До text,
КодТипаСклада integer,КодМестаХранения integer,КодХранителя integer,КодРаспорядителя integer,
КодПодразделенияРаспорядителя integer,КодРесурса integer,КодДоговора integer);
create table vwКарточкиФизЛиц(КодЛица integer,От text,До text);
create table vwКарточкиЮрЛиц(КодЛица integer,От text,До text);
""")
def add(i,*values):
    db.execute("insert into vwСклады values("+",".join(["?"]*14)+")",[i,*values,*([None]*(13-len(values)))])
def reset():
    db.execute("delete from vwСклады")
passed=set()
def check(name,ids,total=None,ordered=False):
    c=commands[name]
    sql=c["sql"].replace("dbo.","").replace("DATEADD(day,-1,До)","date(До,'-1 day')").replace(" + "," || ")
    if "--151" in sys.argv and "N'#'" in sql:
        # SQL Server CONVERT в двух строковых выражениях §7. NULL остаётся NULL.
        sql = sql.replace("ISNULL(", "ifnull(").replace("CONVERT(nvarchar(max),", "(")
        sql = sql.replace("N'#'+CONVERT(nvarchar(11),", "'#'||(")
    args={k:None if v=={} else v[:10] if isinstance(v,str) and "T00:" in v else v for k,v in c["args"].items()}
    rows=db.execute(sql,args).fetchall()
    got=[x[0] for x in rows]
    if not ordered: got.sort()
    assert got==ids,(name,got,ids)
    assert all(x[-1]==(total or len(ids)) for x in rows),name
    print(name,got,"total",total or len(ids))
    passed.add(name)
for i,v in fixture["text"]["fieldById"].items(): add(int(i),"","","",v)
add(9,"","","",None)
for mode,ids in fixture["text"]["expected"].items(): check("text"+mode,ids)
reset()
for r in fixture["dates"]["rows"]:
    people=[]
    for role,table in [("K","Физ"),("M","Юр")]:
        key=len(people)*100+r["id"] if r[role]!=None else None
        people.append(key)
        if key: db.execute("insert into vwКарточки"+table+"Лиц values(?,?,?)",(key,"2020-01-01","2027-01-01" if r[role] else "2026-12-21"))
    add(r["id"],"","","",None,r["from"],r["untilExclusive"],1,None,*people)
for mode,ids in fixture["dates"]["expected"].items(): check("date"+mode,ids)
check("empty",list(range(1,9)))
check("missingDate",[1,2,7,8])
check("disabledDate",list(range(1,9)))
check("explicitEmpty",list(range(1,9)))
check("open",[1,6])
reset()
add(1,"ABC","ABC","A",None,None,None,21,4,9,7,5,6,8)
add(2,"ZZZ","ABC","A",None,None,None,21,4,9,7,5,6,9)
add(3,"альфа","бета",None,None,None,None,1,6)
add(4,"бета альфа")
add(5,"_"*21)
add(41,"z")
add(42,"z")
add(123,"z")
add(-1,"v",None,None,None,None,None,-1,None,None,None,None,1)
add(-2,"v",None,None,None,None,None,-1,None,None,None,None,2)
check("nine",[123])
check("ten",[])
check("name",[1,2])
check("both",[1])
check("split",[4])
check("apostrophe",[4])
check("neg12",[-2,-1,1,2,3,5,41,42,123])
check("neg16",[-2,-1,1,2,5,41,42,123])
check("all",[1])
check("missing",[-2,-1,4,5,41,42,123])
check("unknown",[5])
check("excluded",[-2,-1,1,2,3,4,5,123])
check("manager",[1,2])
check("group",[-2,1,2])
for name in ["disabled","direct2","direct3"]: check(name,[1,2])
check("enabled",[2])
add(19,"x",None,None,None,None,None,19)
add(20,"x",None,None,None,None,None,20)
add(21,"x",None,None,None,None,None,21)
add(22,"x",None,None,None,None,None,-1,None,None,None,None,2)
check("oldgroup",[-2,1,2,21])
check("notin",[3])
check("present",[1,2,3])
reset()
db.executemany("insert into vwСклады(КодСклада,Склад) values(?, 'same')",((i,) for i in range(10000,0,-1)))
check("page1",[1,2,3,4,5],10000,True)
check("page2",[6,7,8,9,10],10000,True)
reset()
db.executescript("""
create table ТипыСкладов(КодТипаСклада,ТипСклада);
create table Ресурсы(КодРесурса,РесурсРус);
create table vwЛица(КодЛица,Кличка);
create table МестаХранения(КодМестаХранения,МестоХранения);
create table vwПодразделенияЛиц(КодПодразделенияЛица,Подразделение);
""")
for table in ["ТипыСкладов","Ресурсы","vwЛица","МестаХранения","vwПодразделенияЛиц"]:
    db.executemany("insert into "+table+" values(?,?)",[(1,"Z"),(2,"A")])
# For each sort column choose a different pair of tied rows. One absent and one last.
import itertools
orders=[x for x in itertools.permutations([1,2,3,4]) if x[1]<x[2]]
for row in range(1,5):
    def val(column,values=(None,"A","A","Z")): return values[orders[column].index(row)]
    def code(column): return val(column,(None,2,2,1))
    dates=(None,"2026-01-02","2026-01-02","2026-01-03")
    add(row,val(3),val(4),val(2),val(9),val(10,dates),val(11,dates),code(0),code(1),code(6),code(7),code(8),code(5))
for i,order in enumerate(orders):
    check(f"sort{i}.1",list(order[:2]),4,True)
    check(f"sort{i}.2",list(order[2:]),4,True)
assert passed==set(commands)
print("OK",len(passed))
