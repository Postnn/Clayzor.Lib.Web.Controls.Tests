"""Replay trusted R3 commands with python -X utf8 -I verify_projection.py <TRX or evidence.json>.

Only adapters: SQLite in memory, dbo prefix, TOP -> LIMIT, null parameters.
The active-person function is never used because Day is NULL on every command.
"""
import json
from pathlib import Path
import re
import sqlite3
import sys
import xml.etree.ElementTree as ET

if not __debug__:
    raise RuntimeError("Enable assertions")


def commands(path):
    if path.suffix == ".json":
        return json.loads(path.read_text(encoding="utf-8"))["commands"]
    return [json.loads(line[3:]) for node in ET.parse(path).iter()
            if node.tag.endswith("StdOut") and node.text
            for line in node.text.splitlines() if line.startswith("R3 ")]


db = sqlite3.connect(":memory:")
db.executescript("""
CREATE TABLE vwСклады(seq INTEGER PRIMARY KEY,КодСклада INT,Склад,IBAN,КодТипаСклада,КодРесурса,
                       КодХранителя,КодРаспорядителя,От,До);
CREATE TABLE ТипыСкладов(КодТипаСклада,Псевдоним);
CREATE TABLE Ресурсы(КодРесурса,РесурсРус);
CREATE TABLE vwЛица(КодЛица,Кличка);
CREATE TABLE active(КодЛица);
INSERT INTO ТипыСкладов VALUES(19,'Other'),(21,'Depot');
INSERT INTO Ресурсы VALUES(2,'Goods');
INSERT INTO vwЛица VALUES(1,'A'),(2,'B'),(7,'M1'),(8,'M2');
INSERT INTO vwСклады(КодСклада,Склад,IBAN,КодТипаСклада,КодРесурса,КодХранителя,КодРаспорядителя)
 VALUES(6501,'Alpha','A1',21,2,2,8),(99,'Zulu','Z9',21,2,1,8),(98,'Zulu','Z8',21,2,1,7),
       (97,'Selected','XX',21,2,1,7),(96,'Forbidden','NO',19,2,1,8),
       (95,'Rail','',21,2,2,7),(94,'','',21,2,2,8),(93,'','RY',21,2,2,7),(92,'Dock','RX',21,2,2,7);
PRAGMA query_only=ON;
""")
columns = ["Id","Name","Iban","TypeName","Resource","Keeper","Manager"]
order = [98,99,93,94,6501,92,95]
records = commands(Path(sys.argv[1]))
assert len(records) == 11
by_tag = {p["tag"]:p for p in records}
assert set(by_tag) == {"cut","quick","expanded","forbidden"} | {"resolve"+str(k) for k in order}


def check(packet, mutation=None):
    tag = packet["tag"]
    sql = packet["sql"]
    if mutation:
        old, replacement = mutation
        assert sql.count(old) == 1
        sql = sql.replace(old,replacement)
    assert packet["args"]["Day"] == {} and packet["args"]["Selected1"] == 97
    args = {k: None if v == {} else v for k,v in packet["args"].items()}
    sql = sql.replace("dbo.","").replace("fn_ДействующиеЛица(@Day)","active")
    sql, count = re.subn(r"TOP \(@Take\)","",sql)
    assert count == 1
    cursor = db.execute(sql+" LIMIT @Take",args)
    assert [c[0] for c in cursor.description] == columns == packet["columns"]
    raw = cursor.fetchall()
    if tag.startswith("resolve") or tag == "forbidden":
        expected = [] if tag == "forbidden" else [int(tag[7:])]
        assert packet["more"] is None
    else:
        expected = order[:args["Take"]]
        assert packet["more"] == (len(raw) == args["Take"])
    actual = [r[0] for r in raw]
    assert actual == expected, f"{tag} order {actual} expected {expected}"
    items = packet["items"]
    assert len(items) == len(raw)-int(bool(packet["more"]))
    for row,item in zip(raw,items):
        for name,value in zip(columns,row):
            assert value == item[name], f"{tag} {row[0]} {name} SQL={value!r} Dapper={item[name]!r}"
        direct = "/".join(x for x in row[1:3] if x)
        reverse = "/".join(x for x in row[2:0:-1] if x)
        assert item["DisplayName"] == direct
        assert item["FullName"] == (direct or "_"*21)
        assert item["Caption"] == reverse
    if not mutation:
        print(tag, actual, "visible",len(items),"HasMore",packet["more"])


for record in records:
    check(record)
# Re-run each independent substitution on fresh copies of every command, preserving the original fixture.
for mutation, witness in [(("s.IBAN Iban","s.Склад Iban"),"resolve92"),
                          (("s.IBAN Iban","'' Iban"),"resolve92"),
                          (("q.Keeper,q.Name,q.Id","q.Name,q.Id"),"cut")]:
    failures = {}
    for packet in records:
        try:
            check(packet,mutation)
        except AssertionError as mismatch:
            failures[packet["tag"]] = str(mismatch)
    assert failures.get(witness), mutation
    print("DETECTED",mutation, len(failures), "of",len(records), failures[witness])
print("OK 11 commands, seven columns, three captions, three negative controls")
