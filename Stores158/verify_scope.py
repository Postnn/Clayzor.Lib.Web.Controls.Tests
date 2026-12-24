"""Trusted synthetic commands from StoreScopeCommands. SQLite models rows, not server permissions."""
import json
import sqlite3
import sys
import xml.etree.ElementTree as ET

if not __debug__:
    raise RuntimeError("Enable assertions")
commands=[json.loads(line[5:]) for node in ET.parse(sys.argv[1]).iter()
          if node.tag.endswith("StdOut") and node.text
          for line in node.text.splitlines() if line.startswith("S158 ")]
assert len(commands)==4
db=sqlite3.connect(":memory:")
db.create_function("fn_Лица_УровеньДоступа",1,lambda i:int(i!=12))
db.executescript("""
CREATE TABLE roles(КодРоли,КодЛица);
INSERT INTO roles VALUES(1,0),(2,7),(3,8),(4,9);
CREATE TABLE ТипыОтчётовПоСкладам(КодТипаОтчётаПоСкладам,ТипОтчётаПоСкладам,КодРоли1,КодРоли2,КодРесурса);
INSERT INTO ТипыОтчётовПоСкладам VALUES(1,'global',1,0,1),(2,'local',0,2,4),(3,'keeper',3,0,4),
 (4,'other party',4,0,4),(5,'other branch',1,0,5),(6,'no role',7,8,1);
CREATE TABLE vwОтчётыПоСкладам(КодТипаОтчётаПоСкладам,КодСклада);
INSERT INTO vwОтчётыПоСкладам VALUES(1,42),(4,42);
CREATE TABLE Ресурсы(КодРесурса,L,R,РесурсРус);
INSERT INTO Ресурсы VALUES(1,1,6,'root'),(4,2,3,'item'),(5,7,8,'other'),(183,10,11,'RUB'),(90,12,13,'FX');
CREATE TABLE active(КодЛица);
INSERT INTO active VALUES(7),(8),(12);
CREATE TABLE vwЛица(КодЛица,Кличка,ИНН,ОГРН,БИК,КорСчет,SWIFT);
INSERT INTO vwЛица(КодЛица,Кличка) VALUES(7,'Company'),(8,'Bank'),(9,'Expired'),(12,'Hidden'),(15,'Signer');
CREATE TABLE vwКарточкиЮрЛиц(КодЛица,КраткоеНазваниеРус,КраткоеНазваниеЛат,АдресЮридический,АдресЮридическийЛат,КПП,От,До);
INSERT INTO vwКарточкиЮрЛиц(КодЛица,КраткоеНазваниеРус,КраткоеНазваниеЛат) VALUES(7,'Лицо','Company'),(8,'Банк','Bank'),(9,'Закрыт','Old'),(12,'Скрыт','Hidden');
CREATE TABLE vwКарточкиФизЛиц(КодЛица,ФамилияРус,ИмяРус,ОтчествоРус,ФамилияЛат,ИмяЛат,ОтчествоЛат,АдресЮридический,АдресЮридическийЛат,КПП,От,До);
CREATE TABLE vwСклады(КодСклада,КодРаспорядителя,КодТипаСклада,КодРесурса,Склад,IBAN,КодХранителя,От,До);
INSERT INTO vwСклады VALUES(1,7,1,183,'A','',8,NULL,NULL),(2,7,8,183,'B','',8,NULL,NULL),
 (3,7,2,90,'C','',8,'2028-02-29',NULL),(4,7,3,90,'D','',8,NULL,'2028-03-01'),
 (5,7,1,90,'E','',8,NULL,NULL),(6,7,4,183,'F','',8,NULL,NULL),(7,8,2,90,'G','',8,NULL,NULL),
 (8,7,2,90,'H','',9,NULL,NULL),(9,7,2,90,'I','',12,NULL,NULL),(10,7,2,90,'J','',8,NULL,'2028-02-29');
CREATE TABLE vwСвязиЛиц(КодЛицаРодителя,КодЛицаПотомка,КодТипаСвязиЛиц,Параметр,От,До,Описание);
INSERT INTO vwСвязиЛиц VALUES(7,15,1,1,'2027','2029','Director'),(7,8,1,1,'2027','2029','A'),
 (7,8,1,1,'2027','2029','B'),(7,9,1,1,'2027','2028-02-29','Old'),(8,7,1,1,'2027','2029','Reverse'),
 (7,9,1,2,'2027','2029','Wrong'),(7,9,2,1,'2027','2029','Type');
PRAGMA query_only=ON;
""")
def run(i,**extra):
    item=commands[i]
    sql=item["sql"].replace("Инвентаризация.dbo.fn_ТекущиеРоли()","roles").replace("dbo.","")
    sql=sql.replace("fn_ДействующиеЛица(@Day)","active").replace("ISNULL(","ifnull(").replace("CONVERT(bit,CASE","(CASE")
    args={k:(v[:10] if k=="Day" else v) for k,v in item["args"].items()}
    return db.execute(sql,dict(args,**extra)).fetchall()

assert run(0)==[(1,"global",1),(2,"local",0),(3,"keeper",0)]
assert run(0,Resource=5)==[(5,"other branch",0)]
assert run(1)[0][:3]==(7,"Лицо","Company")
assert not run(1,Person=9) and not run(1,Person=12)
assert [r[0] for r in run(2)]==[1,2,3,4]
assert run(3)==[(8,"Bank",None),(15,"Signer","Director")]
print("S13 roles and resource tree, S17 cards, accounts, dates and signers OK")
