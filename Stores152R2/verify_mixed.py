"""Replay synthetic catalog commands from this folder's evidence.json, or two trusted TRX files."""
import json
from pathlib import Path
import sqlite3
import sys
import xml.etree.ElementTree as ET

if not __debug__:
    raise RuntimeError("Enable assertions")


def packets(path):
    return [json.loads(line[4:]) for node in ET.parse(path).iter()
            if node.tag.endswith("StdOut") and node.text
            for line in node.text.splitlines() if line.startswith("MIX ")]


def run(packet):
    assert len(packet["persons"]) == 1
    command = packet["persons"][0]
    sql = command["sql"].replace("dbo.", "").replace("DATEADD(day,-1,До)", "date(До,'-1 day')")
    args = {k: None if v == {} else v for k,v in command["args"].items()}
    sql = sql.replace(" + "," || ")
    rows = db.execute(sql,args).fetchall()
    assert all(row[-1] == len(rows) for row in rows)
    return sorted(row[0] for row in rows)


if __name__ == "__main__":
    if len(sys.argv)==3:
        data={"before":packets(sys.argv[1]),"after":packets(sys.argv[2])}
    else:
        data=json.loads(Path(sys.argv[1]).read_text(encoding="utf-8"))
    db=sqlite3.connect(":memory:")
    db.executescript("""
    CREATE TABLE vwСклады(КодСклада INTEGER,Склад,IBAN,Филиал,Примечание,От,До,КодТипаСклада,КодРесурса,КодХранителя,КодРаспорядителя,КодМестаХранения,КодПодразделенияРаспорядителя);
CREATE TABLE ТипыСкладов(КодТипаСклада,ТипСклада);
CREATE TABLE Ресурсы(КодРесурса,РесурсРус);
CREATE TABLE vwЛица(КодЛица,Кличка);
CREATE TABLE МестаХранения(КодМестаХранения,МестоХранения);
CREATE TABLE vwПодразделенияЛиц(КодПодразделенияЛица,Подразделение);

    INSERT INTO vwСклады(КодСклада,Склад,IBAN,Филиал,Примечание,От,До,КодТипаСклада,КодРесурса) VALUES(211,'pear','A','B','C',NULL,NULL,1,1),(223,'plum','','B','C',NULL,NULL,1,1);
    PRAGMA query_only=ON;
    """)
    before={x["query"]:x for x in data["before"]}
    after={x["query"]:x for x in data["after"]}
    assert len(before)==len(after)==22 and before.keys()==after.keys()
    for query,old in sorted(before.items()):
        now=after[query]
        conflict=query.startswith(("Search=pear&StoreSrchTextMode=23","Search=pear&StoreSrchTextMode=24",
                                   "Search=211&StoreSrchTextMode="))
        if conflict:
            word=query.split("&")[0].split("=")[1]
            assert old["input"]==old["parsed"]["Value"]==word and old["button"]==1
            assert len(old["users"])==2 and "SearchMode" in old["keys"]
            assert old["persons"][0]["args"]["p0"]==""
            assert word not in now["rejection"] and "StoreSrchTextMode" in now["rejection"]
            ids=run(old)
            assert ids==([223] if word=="pear" and "Mode=23" in query else [211,223])
            print(query,ids,"-> blocked before both channels")
        if conflict or query=="Search=pear&StoreSrchText=plum":
            assert now["parsed"] is None and not now["users"] and not now["persons"] and not now["button"]
            continue
        assert "SearchMode" not in now["keys"]
        expected=[211]
        if query in ("Search=&_Search=pear","StoreSrchTextMode=24","StoreSrchText=&StoreSrchTextMode=24"):
            expected=[211,223]
        if query in ("StoreSrchTextMode=23","Search=&StoreSrchTextMode=23"):
            expected=[223]
        assert run(now)==expected,(query,run(now),expected)
        print(query,expected)
    print("OK",len(after),"pairs; synthetic SQLite, no production data")
