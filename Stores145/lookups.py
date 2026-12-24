"""Replay projected lookup SQL on synthetic in-memory tables. ValidAt uses an empty set for absent parties."""
import sqlite3,sys,re,json,xml.etree.ElementTree as ET
commands={c["name"]:c for e in ET.parse(sys.argv[1]).iter() if e.tag.endswith("StdOut") and e.text
          for line in e.text.splitlines() if line.startswith("LOOKUP ") for c in [json.loads(line[7:])]}
db=sqlite3.connect(":memory:")
db.executescript("""
create table vwСклады(КодСклада,Склад,IBAN,КодТипаСклада,КодРесурса,КодРаспорядителя,КодХранителя,От,До);
create table active(КодЛица);
insert into active values(4);
create table ТипыСкладов(КодТипаСклада,ТипСклада,Псевдоним,КорневойРесурс);
insert into ТипыСкладов values(19,'n','n',2),(-1,'v','v',2),(1,'a','a',1),(20,'w','w',2),(21,'x','x',2);
create table Ресурсы(КодРесурса,РесурсРус,L,R);
insert into Ресурсы values(1,'a',1,2),(2,'b',3,8),(5,'c',4,5);
create table vwЛица(КодЛица,Кличка,БИК,SWIFT);
insert into vwЛица values(4,'a','1',''),(8,'b','','');
create table vwПодразделенияЛиц(КодПодразделенияЛица,Подразделение,КодЛица);
insert into vwПодразделенияЛиц values(1,'a',7),(2,'b',8);
create table МестаХранения(КодМестаХранения,МестоХранения);
insert into МестаХранения values(4,'m');
create table vwДокументы(КодДокумента,НазваниеДокумента,КодТипаДокумента);
insert into vwДокументы values(1,'a',2308),(2,'b',2308),(3,'c',2308),(4,'d',2304),(5,'e',100);
create table ТипыДокументов(КодТипаДокумента,Parent,L,R);
insert into ТипыДокументов values(2308,null,1,2),(2304,null,3,4),(100,null,5,6);
create table vwЛицаДокументов(КодДокумента,КодЛица);
insert into vwЛицаДокументов values(1,1),(2,2),(3,1),(3,2),(4,1),(4,2),(5,1),(5,2);
""")
def run(name,expected,override=None):
    c=commands[name]
    sql=c["sql"].replace("dbo.","").replace("ISNULL(","ifnull(").replace("fn_ДействующиеЛица(@Day)","active")
    m=re.search(r"TOP \((\w+|@\w+)\)",sql)
    sql=sql.replace(m[0],"")+"\n LIMIT "+m[1]
    args={k:None if v=={} else v for k,v in c["args"].items()}
    args.update(override or {})
    ids=sorted(x[0] for x in db.execute(sql,args))
    assert ids==expected,(name,ids,expected)
    print(name,override,ids)
for n,ids in enumerate([[4],[],[4,8],[8],[1,3,4],[1,3],[1,2,3,4],[3],[2,5],[4],[1],[-1,20,21]]):
    run("scope."+str(n),ids)
for i,t,r,m,until in [(-1,-1,1,4,None),(-2,-1,2,4,None),(7,21,5,4,None),(8,21,5,4,None),(9,20,5,4,None),(10,1,5,4,None),(11,21,5,6,None),(12,21,5,4,"2026-12-21")]:
    db.execute("insert into vwСклады values(?,'ABC','XYZ',?,?,?,null,null,?)",(i,t,r,m,until))
for group in [1,2,-1,-2]:
    name="store"+str(group)
    run(name+".0",[10] if abs(group)==1 else [8,9])
    run(name+".1",[] if abs(group)==1 else [8])
    run(name+".2",[10] if abs(group)==1 else [8,9])
    for r in [1,2]:
        run(name+".0",[-r] if group==-r else [],{"Resource":r})
db.executemany("insert into vwСклады values(?,'ABC','XYZ',?,?,?,null,null,null)",
    [(13,21,5,None),(14,20,5,8),(15,-1,2,4),(16,19,5,4)])
run("people.0",[1,2])
run("people.1",[1,2,5])
run("docs.0",[1,2,3,4])
run("docs.1",[1,2,3,4])
run("docs.2",[3,4])
for n,ids in enumerate([[7,8,9,12,14],[7,8,9,12,14],[8],[],[7,8,9,12,13,14]],2):
    run("people."+str(n),ids)
print("OK",len(commands),"commands, 8 parameter variants")
