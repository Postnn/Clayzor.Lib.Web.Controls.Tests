"""Execute the Dapper SELECT on the Dock fixture. No HTTP or production connections."""
import json
import sqlite3
import sys

def execute(case):
    db=sqlite3.connect(":memory:")
    db.executescript("""
    CREATE TABLE vwЛица(КодЛица,Кличка);
    INSERT INTO vwЛица VALUES(7,'North'),(8,''),(9,NULL);
    CREATE TABLE vwСклады(КодСклада,Склад,IBAN,КодХранителя,КодРаспорядителя,КодРесурса,КодТипаСклада,От,До);
    INSERT INTO vwСклады VALUES
    (101,'Dock A','AX',7,9,4,1,NULL,NULL),
    (102,'Dock B','BX',7,10,5,2,'2026-01-01','2026-12-26'),
    (103,'West','',8,9,4,3,'2026-01-01','2026-12-20'),
    (104,'East','',NULL,9,4,1,NULL,NULL),
    (105,'NullName','',9,9,4,1,NULL,NULL),
    (106,'O''Brien','',8,9,4,1,'2026-12-27','2027-01-10'),
    (107,'Solo','',8,NULL,4,1,NULL,NULL),
    (108,'Boundary','',8,NULL,4,1,'2026-12-25',NULL),
    (109,'Boundary','',8,NULL,4,1,NULL,'2026-12-25'),
    (110,'Boundary','',8,NULL,4,1,'2026-12-26',NULL),
    (111,'Boundary','',8,NULL,4,1,NULL,'2026-12-24'),
    (112,'Boundary','',8,NULL,5,1,NULL,'2026-12-24'),
    (113,'Other','',8,NULL,4,1,NULL,'2026-12-24'),
    (114,'Boundary','',8,NULL,4,1,NULL,'2026-12-24'),
    (115,'Boundary','',8,NULL,4,2,NULL,'2026-12-24'),
    (116,'two one','',8,NULL,4,1,NULL,NULL),
    (117,'two','',8,NULL,4,1,'2026-12-26',NULL);
    CREATE TABLE people(КодЛица,first_day,last_day);
    INSERT INTO people VALUES(7,NULL,NULL),(8,NULL,NULL),(9,NULL,NULL),(10,NULL,NULL);
    """)
    # Only the specified person ceases to be active on the control day.
    db.execute("UPDATE people SET last_day='2026-12-25' WHERE КодЛица=?",(case["expired"],))
    db.execute("PRAGMA query_only=ON")
    args={k:(v[:10] if k=="D" else v) for k,v in case["args"].items()}
    sql=case["sql"].split("SELECT s.КодСклада AS Id",1)[1]
    sql="SELECT s.КодСклада AS Id"+sql.replace("dbo.","").replace("+","||")
    # The inventory UDFs are identity for the literal fixture words.
    args["pattern"]=None if args["SearchText"] is None else "%"+"% ".join(args["SearchText"].split())+"%"
    sql=sql.replace("fn_ДействующиеЛица(@D)","(SELECT КодЛица FROM people WHERE (first_day IS NULL OR first_day<=@D) AND (last_day IS NULL OR last_day>@D))")
    try:
        return [r[0] for r in db.execute(sql,args)]
    finally:
        db.close()

if __name__=="__main__":
    if len(sys.argv)==1:
        print(json.dumps(execute(json.load(sys.stdin))))
    else:
        import xml.etree.ElementTree as ET
        from pathlib import Path
        if not __debug__:
            raise RuntimeError("Enable assertions")
        rows=json.loads(Path(sys.argv[1]).read_text(encoding="utf-8"))["cases"]
        for row in rows:
            root=ET.fromstring(row["response"])
            if row["fault"]:
                assert row["command"] is None and root.find(".//{*}Fault") is not None
                continue
            ids=execute(row["command"])
            count=int(root.find(".//{http://tempuri.org/}SearchResult").text)
            assert ids==row["ids"]==row["expected"] and count==len(ids)
            print(row["version"],row["filter"],row["command"]["expired"],ids,count)
        print("verified",len(rows))
