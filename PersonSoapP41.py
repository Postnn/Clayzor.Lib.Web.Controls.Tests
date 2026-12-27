"""P41. Сверка srv.asmx с клиентом Styles без HTTP и без исполнения кода сервера."""
import json
from pathlib import Path
import re
import subprocess
import sys
import xml.etree.ElementTree as ET

ROOT = Path(sys.argv[1])
WEB = ROOT / "Kesco.App.Web.Mvc.Persons" / "Kesco.Persons.Web"
NS = "http://tempuri.org/"
ENV = "http://schemas.xmlsoap.org/soap/envelope/"
TEXT = "ООО <А> & Б"
XML = '<SearchResult><Row ID="7" Name="А &amp; Б" /></SearchResult>'
SEARCH = {"searchText": "007", "searchParams": "header=А Б&footer=Ещё"}
BANK = {"searchText": "007", "searchParams": "personcheck=1&persontype=1"}
ID = {"id": 7}
DATED = dict(ID, date="20240229")
CASES = [
    ("Search", SEARCH, XML, {}),
    ("SearchBIK", BANK, 1, {"id": 7}),
    ("SearchSWIFT", BANK, 1, {"id": 7}),
    ("GetCaption", ID, TEXT, {}),
    ("GetPersonID", {}, "7", {}),
    ("GetFullName", DATED, TEXT, {}),
    ("GetType", ID, 2, {}),
    ("GetInn", ID, "001234", {}),
    ("GetInfo", DATED, None, dict(fullName=TEXT, inn="001", corAccount="002", bik="003",
                                  bProject="А", kpp="", jAddress="Город")),
    ("GetContactInfo", ID, None, dict(workPhones="01, 02", postAddress=TEXT)),
    ("GetContactTypes", {}, "20;Телефон;13;Адрес", {}),
    ("RW_GetCaption", ID, TEXT, {}),
    ("RW_GetFormatCaption", ID, "Тест(000007)", {}),
    ("RW_Search", SEARCH, XML, {}),
    ("IsCountryInCustomUnion", {"idCountry": 7}, 2, {}),
    ("Contact", dict(АдресИндекс="001234", АдресОбласть="", АдресГород="Город", Адрес=TEXT, КодСтраны=7), "001234, Город, Дом", {}),
]


def kind(value):
    return "int" if isinstance(value, int) else "void" if value is None else "string"


def main():
    if not __debug__:
        raise RuntimeError("Запустите без -O")
    assert 'Class="Kesco.Persons.Web.srv"' in (WEB / "srv.asmx").read_text("utf-8-sig")
    source = (WEB / "srv.asmx.cs").read_text("utf-8-sig")
    assert f'[WebService(Namespace = "{NS}")]' in source
    project = ET.parse(WEB / "Kesco.Persons.Web.csproj")
    assert project.find(".//{*}Compile[@Include='srv.asmx.cs']") is not None
    assert project.find(".//{*}Content[@Include='srv.asmx']") is not None
    assert len(re.findall(r"\[\s*(?:[\w.]+\.)?WebMethod(?:Attribute)?\b", source)) == 16
    assert not re.search(r"\[WebMethod[^]]*\]\s*public string GetSQL_PersonLink", source)
    declarations = re.findall(r'\[WebMethod\([^]]*?\)\]\s*public\s+(\w+)\s+(\w+)\(([^)]*)\)', source, re.S)
    assert len(declarations) == len(CASES) == source.count("[WebMethod("), declarations
    calls = []
    for (ret, method, parameters), (name, args, result, outputs) in zip(declarations, CASES):
        assert name == method and ret == kind(result)
        fields = [f"{kind(v)} {k}" for k, v in args.items()]
        out = [f"out {kind(v)} {k}" for k, v in outputs.items()]
        assert parameters == ", ".join(out + fields if name in ("SearchBIK", "SearchSWIFT") else fields + out)
        # Синтетический ответ ASMX, не результат вызова рабочей службы.
        envelope = ET.Element("soap:Envelope", {"xmlns:soap": ENV})
        response = ET.SubElement(ET.SubElement(envelope, "soap:Body"), name + "Response", xmlns=NS)
        values = {name + "Result": result} if result is not None else {}
        values.update(outputs)
        for key, value in values.items():
            ET.SubElement(response, key).text = str(value)
        decoded = ET.fromstring(ET.tostring(envelope, encoding="utf-8"))[0][0]
        assert decoded.tag == f"{{{NS}}}{name}Response"
        assert all(len(child) == 0 for child in decoded)
        assert [node.text or "" for node in decoded] == list(map(str, values.values()))
        if result == XML:
            assert ET.fromstring(decoded[0].text)[0].get("Name") == "А & Б"
        calls.append(dict(response=decoded.tag.split("}")[1], method=name, args=[item for pair in args.items() for item in pair],
                          outputs=[dict(nodeName=n.tag.split("}")[1], nodeTypedValue=n.text or "") for n in decoded]))
    process = subprocess.run(["node", str(Path(__file__).with_suffix(".mjs")), str(ROOT / "Styles" / "script.js")],
                             input=json.dumps(calls).encode(), stdout=subprocess.PIPE, check=True, timeout=30)
    wire = json.loads(process.stdout)
    assert len(wire) == 16
    for i, (request, (name, args, _, _)) in enumerate(zip(wire, CASES), 1):
        assert request["headers"]["soapaction"] == f'"{NS}{name}"'
        assert request["headers"]["Content-Type"].startswith("text/xml")
        root = ET.fromstring(request["body"])
        assert root.tag == f"{{{ENV}}}Envelope" and root[0].tag == f"{{{ENV}}}Body"
        method = root[0][0]
        assert method.tag == f"{{{NS}}}{name}"
        assert [(n.tag, n.text or "") for n in method] == [(f"{{{NS}}}{k}", str(v)) for k, v in args.items()]
        print(f"P41-S{i:02} {name} OK")


if __name__ == "__main__":
    main()
