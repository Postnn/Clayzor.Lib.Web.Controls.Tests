"""Replay trusted R2FORM commands on the synthetic S07 and #146 calendars."""
import json
import sqlite3
import sys
import xml.etree.ElementTree as ET

if not __debug__:
    raise RuntimeError("Enable assertions")
commands=[json.loads(line[7:]) for node in ET.parse(sys.argv[1]).iter()
          if node.tag.endswith("StdOut") and node.text
          for line in node.text.splitlines() if line.startswith("R2FORM ")]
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

def run(c,expected):
    sql=c["sql"].replace("dbo.","").replace("DATEADD(day,-1,До)","date(До,'-1 day')")
    args={k:None if v=={} else v[:10] if isinstance(v,str) and "T00:" in v else v for k,v in c["args"].items()}
    rows=db.execute(sql,args).fetchall()
    ids=[row[0] for row in rows]
    assert ids==expected[args["Start"]-1:args["Finish"]],(ids,expected)
    assert all(row[-1]==len(expected) for row in rows)
    return ids


for tag,expected,repeats in [("both",[12,15,20,22,29],1),("single",[12,51,15,20,52,22,29],2)]:
    ids=[i for c in commands if c["tag"]==tag for i in run(c,expected)]
    assert ids==expected*repeats
    print(tag,ids)

db.executescript("""
PRAGMA query_only=OFF;
DELETE FROM vwСклады;
CREATE TABLE vwКарточкиФизЛиц(КодЛица,От,До,Подпись);
CREATE TABLE vwКарточкиЮрЛиц(КодЛица,От,До,Подпись);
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

db.execute("PRAGMA query_only=ON")
dates=[c for c in commands if c["tag"].startswith("date")]
assert len(dates)==14
for c in dates:
    expected={"date1":[103,109,113,127],"date2":[107,109],"date3":[103,107],"date4":[101,137]}
    if c["tag"]=="date0":
        ids={None:[101,103,107,109,113,127,131,137],"2028-02-29":[101,107,131,137],
             "2028-02-28":[101,103,113,127,131,137]}[c["args"].get("Day","")[:10] or None]
    else:
        ids=expected[c["tag"]]
    print(c["tag"],run(c,ids))
