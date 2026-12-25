"""Check the legacy WSDL projection and local exchanges. Use only the synthetic fixtures."""
import sys
import json
from pathlib import Path
import xml.etree.ElementTree as ET
from collections import Counter

if not __debug__:
    raise RuntimeError("Enable assertions")

w="{http://schemas.xmlsoap.org/wsdl/}"
x="{http://www.w3.org/2001/XMLSchema}"
ns="http://tempuri.org/"
methods=["Search","GetCaption","GetCaption_Keeper","GetCaption_Keeper1","GetInfo"]
protocols={"srvSoap":("http://schemas.xmlsoap.org/wsdl/soap/","http://schemas.xmlsoap.org/soap/envelope/","text/xml"),
           "srvSoap12":("http://schemas.xmlsoap.org/wsdl/soap12/","http://www.w3.org/2003/05/soap-envelope","application/soap+xml")}

def project(text):
    import io
    prefixes=dict(event for _,event in ET.iterparse(io.StringIO(text),events=["start-ns"]))
    def qname(value):
        prefix,local=value.split(":")
        return "{"+prefixes[prefix]+"}"+local
    doc=ET.fromstring(text)
    assert doc.get("targetNamespace")==ns
    schema=next(s for s in doc.iter(x+"schema") if s.get("targetNamespace")==ns)
    assert schema.get("elementFormDefault")=="qualified"
    fields={}
    for wrapper in schema.findall(x+"element"):
        fields[wrapper.get("name")]=[[part.get("name"),qname(part.attrib["type"]),part.get("minOccurs","1"),
            part.get("maxOccurs","1"),part.get("nillable","false")] for part in wrapper.findall(x+"complexType/"+x+"sequence/"+x+"element")]
    messages={m.attrib["name"]:[[p.attrib["name"],qname(p.attrib["element"])] for p in m] for m in doc.findall(w+"message")}
    interface=doc.find(w+"portType")
    operations={op.attrib["name"]:[qname(op.find(w+d).attrib["message"]) for d in ("input","output")] for op in interface.findall(w+"operation")}
    assert set(operations)==set(methods)
    bindings={}
    for binding in doc.findall(w+"binding"):
        name=binding.attrib["name"]
        soap="{"+protocols[name][0]+"}"
        actions={}
        for op in binding.findall(w+"operation"):
            declaration=op.find(soap+"operation")
            actions[op.attrib["name"]]=[declaration.attrib["soapAction"],declaration.attrib["style"],
                *[op.find(w+d+"/"+soap+"body").attrib["use"] for d in ("input","output")]]
        assert set(actions)==set(methods)
        bindings[name]=[qname(binding.attrib["type"]),binding.find(soap+"binding").attrib["transport"],actions]
    service=doc.find(w+"service")
    ports={p.attrib["name"]:[qname(p.attrib["binding"]),p[0].attrib["location"]] for p in service.findall(w+"port")}
    return dict(service=service.attrib["name"],portType=interface.attrib["name"],wrappers=fields,
                messages=messages,operations=operations,bindings=bindings,ports=ports)

def check(data):
    old=data["legacy"]
    fresh=project(data["wsdl"])
    diff={k:[old[k],fresh[k]] for k in old if old[k]!=fresh[k]}
    assert not diff,diff
    assert set(old["bindings"])==set(protocols)
    counts=Counter()
    for source in ["client","wire"]:
        for pair in data[source]:
            request=ET.fromstring(pair["Input"])
            response=ET.fromstring(pair["Output"])
            binding=next(k for k,(_,env,_) in protocols.items() if request.tag=="{"+env+"}Envelope")
            _,env,mime=protocols[binding]
            env="{"+env+"}"
            assert request.tag==response.tag
            def body(root):
                part=root.find(env+"Body")
                assert len(part)==1
                return part[0]
            args=body(request)
            method=args.tag.split("}")[-1]
            assert method in methods
            action=old["bindings"][binding][2][method][0]
            assert pair["RequestType"].startswith(mime+";") and pair["ResponseType"].startswith(mime+";")
            if binding=="srvSoap":
                assert pair["Action"]=='"'+action+'"'
            else:
                assert 'action="'+action+'"' in pair["RequestType"]
            def fields(element,key):
                assert element.tag=="{"+ns+"}"+key
                assert [v.tag for v in element]==["{"+ns+"}"+f[0] for f in old["wrappers"][key]]
            fields(args,method)
            result=body(response)
            if pair["Status"]==200:
                fields(result,method+"Response")
                counts[source,binding,"ok"]+=1
            else:
                assert pair["Status"]==500 and result.tag==env+"Fault"
                counts[source,binding,"fault"]+=1
    for binding in protocols:
        assert counts["client",binding,"ok"]==8 and counts["client",binding,"fault"]==1
        assert counts["wire",binding,"ok"]==28 and counts["wire",binding,"fault"]==23
    print("WSDL semantic diff",diff)
    for k,v in sorted(counts.items()):
        print(*k,v)

if __name__=="__main__":
    if len(sys.argv)==2:
        check(json.loads(Path(sys.argv[1]).read_text(encoding="utf-8")))
    else:
        trx,legacy,destination=map(Path,sys.argv[1:])
        lines=[line for node in ET.parse(trx).iter() if node.tag.endswith("StdOut") and node.text
               for line in node.text.splitlines()]
        data={"legacy":project(legacy.read_text(encoding="utf-8-sig")),
              "wsdl":next(s[5:] for s in lines if s.startswith("WSDL "))}
        for key in ["CLIENT","WIRE"]:
            data[key.lower()]=[json.loads(s[len(key)+1:]) for s in lines if s.startswith(key+" ")]
        check(data)
        data["diff"]={}
        destination.write_text(json.dumps(data,ensure_ascii=False,indent=2),encoding="utf-8")
