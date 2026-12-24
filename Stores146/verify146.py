"""Independent #146 model: python -I verify146.py <trusted Stores TRX>.

Only synthetic rows. Dapper's expanded SELECTs use SQLite in memory. Dates are
calendar ISO strings. TOP becomes LIMIT, DATEADD becomes date, dbo is removed.
No server collation, Windows security, trigger or execution plan is simulated.
"""
from collections import defaultdict
import json
import re
import sqlite3
import sys
import xml.etree.ElementTree as ET

if not __debug__:
    raise RuntimeError("Run without -O: assertions are part of this fixture")
log = defaultdict(list)
for node in ET.parse(sys.argv[1]).iter():
    if node.tag.endswith("StdOut"):
        for line in (node.text or "").splitlines():
            if line.startswith("S146 "):
                command = json.loads(line[5:])
                group = log[command["tag"]]
                assert command["i"] == len(group), command["tag"]
                group.append(command)
seen = set()
db = sqlite3.connect(":memory:")
db.executescript("""
CREATE TABLE vwСклады(КодСклада INTEGER PRIMARY KEY, Склад, IBAN, Филиал, Примечание,
 От, До, КодТипаСклада, КодРесурса, КодХранителя, КодРаспорядителя,
 КодПодразделенияРаспорядителя, КодМестаХранения);
CREATE TABLE vwКарточкиФизЛиц(КодЛица, От, До, Подпись);
CREATE TABLE vwКарточкиЮрЛиц(КодЛица, От, До, Подпись);
CREATE TABLE vwЛица(КодЛица, Кличка, БИК, SWIFT);
CREATE TABLE ТипыСкладов(КодТипаСклада, ТипСклада, Псевдоним, КорневойРесурс);
CREATE TABLE Ресурсы(КодРесурса, РесурсРус);
CREATE TABLE vwПодразделенияЛиц(КодПодразделенияЛица, Подразделение);
CREATE TABLE МестаХранения(КодМестаХранения, МестоХранения);
CREATE TABLE active(КодЛица);
""")



def run(tag, index=0, invert=False):
    item = log[tag][index]
    seen.add((tag, index))
    sql = item["sql"].replace("dbo.", "").replace("DATEADD(day,-1,До)", "date(До,'-1 day')")
    if "--151" in sys.argv and "N'#'" in sql:
        # SQL Server CONVERT в двух строковых выражениях §7. NULL остаётся NULL.
        sql = sql.replace("ISNULL(", "ifnull(").replace("CONVERT(nvarchar(max),", "(")
        sql = sql.replace("N'#'+CONVERT(nvarchar(11),", "'#'||(")
    # These lookups all have Day=NULL. Never emulate fn_ДействующиеЛица on a nonempty date.
    if "fn_ДействующиеЛица" in sql:
        assert item["args"]["Day"] == {}
        sql = sql.replace("fn_ДействующиеЛица(@Day)", "active")
    top = re.search(r"TOP \((@\w+|\d+)\)", sql)
    if top:
        sql = sql.replace(top[0], "", 1) + "\nLIMIT " + top[1]
    if invert:
        assert sql.count(" NOT IN ") >= 1 and "NOT (" in sql
        sql = sql.replace("NOT (", "(", 1)
    args = {k: None if v == {} else v[:10] if isinstance(v, str) and "T00:" in v else v
            for k, v in item["args"].items()}
    assert sql.lstrip().startswith(("SELECT", "-- Один запрос"))
    return db.execute(sql, args).fetchall()


def check(tag, ids):
    rows = run(tag)
    actual = sorted(r[0] for r in rows)
    assert actual == ids, (tag, actual, ids)
    assert all(r[-1] == len(ids) for r in rows), tag
    print(tag, actual)


def clear():
    db.execute("DELETE FROM vwСклады")


# Oracle written as explicit membership at midnight, not inferred from generated predicates.
db.executescript("""
INSERT INTO vwСклады(КодСклада,От,До,КодХранителя,КодРаспорядителя) VALUES
 (101,NULL,NULL,NULL,NULL),
 (103,'2028-02-28','2028-02-29',NULL,NULL),
 (107,'2028-02-29','2028-03-01',NULL,NULL),
 (109,'2028-03-01',NULL,NULL,NULL),
 (113,NULL,'2028-03-02',61,64),
 (127,NULL,'2028-03-03',63,62),
 (131,'2028-02-27','2028-03-02',63,64),
 (137,NULL,NULL,NULL,NULL);
INSERT INTO vwКарточкиФизЛиц VALUES
 (61,'2027-01-01','2028-02-29','former'),
 (63,'2027-01-01','2028-02-29','same'),
 (63,'2028-02-29','2029-01-01','same');
INSERT INTO vwКарточкиЮрЛиц VALUES
 (62,'2027-01-01','2028-02-29','former'),
 (64,'2027-01-01','2029-01-01','same'),
 (64,'2028-02-28','2028-03-01','same');
""")
all_ids = [101,103,107,109,113,127,131,137]
open_ids = [101,137]
calendar = {
    "minus": [[101,103,113,127,131,137], [107,109], [103,107,109], [103], open_ids],
    "day": [[101,107,131,137], [103,109,113,127], [107,109], [103,107], open_ids],
    "plus": [[101,109,131,137], [103,107,113,127], [109], [103,107,113,131], open_ids],
}
for mode in range(5):
    for day, expected in calendar.items():
        check(f"date-{mode}-{day}", expected[mode])
    check(f"date-{mode}-absent", calendar["day"][mode])
    check(f"dotted-{mode}", calendar["day"][mode])
    check(f"date-{mode}-empty", open_ids if mode == 4 else all_ids)
    if mode == 4:
        check("date-4-bad", open_ids)
    else:
        assert f"date-{mode}-bad" not in log
check("actual", calendar["day"][0])
check("actual-on", calendar["day"][0])
check("actual-off", calendar["day"][1])
check("date-ui", calendar["day"][0])

clear()
db.executemany("INSERT INTO vwСклады(КодСклада,Склад) VALUES(?,?)",
               [(211,"pear"),(223,"plum"),(227,"lime"),(229,"fig")])
for name, result in [("old",[211]),("old-with-saved",[211]),("direct",[223]),("saved",[227]),("hint",[229]),
                     ("old-empty",[211,223,227,229])]:
    check(name, result)

clear()
db.executemany("INSERT INTO vwСклады(КодСклада,Примечание,Филиал) VALUES(?,?,?)",
               [(301,"red","blue"),(302,"red","x"),(303,"x","blue"),(304,"",""),
                (305,None,"x"),(306,"red blue","blue red"),(307,None,None),(308,"red blue","z")])
check("general12", [301,302,303,304,305,308])
check("general16", [302,303,304,305,308])
check("and12-12", [301,302,303,304])
check("and12-16", [302,304])
check("and16-12", [303,304])
check("and16-16", [304])
mutated = sorted(row[0] for row in run("and12-16", invert=True))
assert mutated == [301,303] and mutated != [302,304]
print("intentional branch inversion in memory only", mutated, "instead of", [302,304])


def pages(tag, expected, size):
    union = []
    assert len(log[tag]) == (len(expected)+size-1)//size
    for i in range(len(log[tag])):
        rows = run(tag,i)
        ids = [r[0] for r in rows]
        assert ids == expected[i*size:(i+1)*size], (tag,i,ids,expected)
        assert all(r[-1] == len(expected) for r in rows)
        union.extend(ids)
        print(tag, i+1, ids if len(ids)<10 else (ids[0],ids[-1]), "count", rows[0][-1])
    assert union == expected and len(set(union)) == len(union)


clear()
# Different keys deliberately have different orders. IDs 31 and 32 share a label.
db.executescript("""
INSERT INTO vwЛица VALUES(31,'M','',''),(32,'M','',''),(33,'A','','');
INSERT INTO ТипыСкладов VALUES(31,'M','M',1),(32,'M','M',1),(33,'A','A',1);
INSERT INTO Ресурсы VALUES(31,'M'),(32,'M'),(33,'A');
INSERT INTO vwПодразделенияЛиц VALUES(31,'M'),(32,'M'),(33,'A');
INSERT INTO МестаХранения VALUES(31,'M'),(32,'M'),(33,'A');
""")
labels = ["Хранитель","Распорядитель","ПодразделениеРаспорядителя","МестоХранения",
          "ТипыСкладов.ТипСклада","Ресурсы.РесурсРус"]
base = [401,409,419,421,431,433,439,443]
iban = ["Z","M","M","X","X","A","Z","B"]
codes = [31,32,33,None,999,33,32,31]
for j, key in enumerate(base):
    refs = [codes[(j+i)%8] for i in range(6)]
    db.execute("""INSERT INTO vwСклады(КодСклада,IBAN,КодХранителя,КодРаспорядителя,
        КодПодразделенияРаспорядителя,КодМестаХранения,КодТипаСклада,КодРесурса)
        VALUES(?,?,?,?,?,?,?,?)""", (key,iban[j],*refs))
for i, key in enumerate(labels):
    def rank(j):
        # NULL first, then A then M. Reverse one-character IBAN, break ties by ID.
        code = codes[(j+i)%8]
        if "--151" in sys.argv and i < 4:
            # При отсутствующей подписи #999 следует за NULL, но перед A на BINARY.
            return {None:0,999:1,33:2,31:3,32:3}[code], -ord(iban[j]), base[j]
        return {None:0,999:0,33:1,31:2,32:2}[code], -ord(iban[j]), base[j]
    pages("sort-"+key,[base[j] for j in sorted(range(8),key=rank)],3)
pages("limit-page",base,3)

clear()
db.executescript("""
DELETE FROM ТипыСкладов;
DELETE FROM Ресурсы;
DELETE FROM vwЛица;
DELETE FROM МестаХранения;
INSERT INTO ТипыСкладов VALUES(-1,'virtual','v',NULL),(1,'account','a',1),
 (19,'nineteen','n',2),(20,'twenty','t',2),(21,'warehouse','w',2);
INSERT INTO Ресурсы VALUES(1,'cash'),(2,'goods');
INSERT INTO vwЛица VALUES(71,'bic','01',''),(72,'swift','','XY'),(73,'none','',''),(74,'both','02','ZZ');
""")
db.executemany("INSERT INTO vwСклады(КодСклада,Склад,КодТипаСклада,КодРесурса) VALUES(?,?,?,?)",
               [(-811,"v1",-1,1),(-812,"v2",-1,2),(801,"a",1,1),(819,"n",19,2),
                (820,"t",20,2),(821,"w",21,2),(822,"positive",-1,2)])


def lookup(tag, expected, candidates):
    assert len(log[tag]) == len(candidates)+2
    for index in (0,1):
        ids = sorted(r[0] for r in run(tag,index))
        assert ids == expected, (tag,index,ids,expected)
    for index, key in enumerate(candidates,2):
        assert log[tag][index]["args"]["Id"] == key
        actual = [r[0] for r in run(tag,index)]
        assert actual == ([key] if key in expected else []), (tag,key,actual)
    print(tag, "quick, expanded and by ID", expected)


for group, types, stores, catalog in [
        (-2,[-1,20,21],[-812,820,821],[-812,821]),
        (2,[20,21],[820,821],[821]),
        (-1,[-1,1],[-811,801],[-811,801]),
        (1,[1],[801],[801])]:
    lookup("Type"+str(group),types,[-1,19,20,21])
    lookup("Store"+str(group),stores,[-811,-812,819,820,821,822])
    check("catalog"+str(group),catalog)
    check("overload"+str(group),catalog)
# Historical predicate 6450b246: the group admitted every type -1 without checking sign or root.
previous = sorted(row[0] for row in db.execute(
    "SELECT КодСклада FROM vwСклады WHERE КодТипаСклада=-1 OR КодТипаСклада>20"))
assert previous == [-812,-811,821,822]
print("historical -2",previous,"current",sorted(row[0] for row in run("overload-2")))
lookup("selected",[-812,821],[821])
lookup("bank",[71,72,74],[71,72,73,74])
lookup("keeper",[71,72,73,74],[71,72,73,74])

clear()
series = list(range(6001,6504))
db.executemany("INSERT INTO МестаХранения VALUES(?,?)",[(i,str(i)) for i in series])
db.executemany("INSERT INTO vwСклады(КодСклада) VALUES(?)",[(i,) for i in series])
boundary = [r[0] for r in run("boundary")]
assert boundary == series[:501]
assert [r[0] for r in run("boundary",1)] == series[:501]
for i, ids in enumerate(([6500],[6501],[]),2):
    assert [r[0] for r in run("boundary",i)] == ids
print("last visible",boundary[499],"control row",boundary[500])
pages("page501",series,500)
assert seen == {(tag,n) for tag,group in log.items() for n in range(len(group))}
print("OK",len(seen),"captured commands. SQL Server remains unverified.")
