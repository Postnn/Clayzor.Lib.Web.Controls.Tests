// P41. Реальный клиент V2 с изолированной заменой MSXML и HTTP.
import { readFileSync } from 'node:fs';
import { runInNewContext } from 'node:vm';
import assert from 'node:assert/strict';

const script = readFileSync(process.argv[2], 'utf8');
const start = script.indexOf('function wsdirect(');
const end = script.indexOf('function wsdirectResult(', start);
assert.ok(start >= 0 && end > start);
const calls = JSON.parse(readFileSync(0, 'utf8'));
const escape = text => String(text).replaceAll('&', '&amp;').replaceAll('<', '&lt;').replaceAll('>', '&gt;');

class Element {
    constructor(name) { this.name = name; this.children = []; this.attributes = {}; }
    createElement(name) { return new Element(name); }
    setAttribute(key, value) { this.attributes[key] = value; }
    appendChild(child) { this.children.push(child); }
    get xml() {
        const attrs = Object.entries(this.attributes).map(([k, v]) => ' ' + k + '="' + escape(v) + '"').join('');
        const value = escape(this.text ?? '') + this.children.map(node => node.xml).join('');
        return this.name ? '<' + this.name + attrs + '>' + value + '</' + this.name + '>' : value;
    }
}

const wire = [];
for (const { response, method, args, outputs } of calls) {
    const node = { nodeName: response, childNodes: outputs };
    const http = {
        status: 200, headers: {},
        open(verb, url, async) { assert.deepEqual([verb, url, async], ['POST', '/Persons/srv.asmx', false]); },
        setRequestHeader(k, v) { this.headers[k] = v; },
        send(body) { wire.push({ headers: this.headers, body }); },
        responseXML: { selectSingleNode: path => { assert.equal(path, '*/*/*'); return node; } }
    };
    const scope = {
        xmlhttpProgID: 'http', DOMDocument_ProgID: 'xml',
        ActiveXObject: function (id) { return id === 'http' ? http : new Element(); },
        wsdirect_registerError() {}, kescoErrors: {},
        window: { execScript() {
            scope.wsdirectSetParamObj[scope.wsdirectSetParamName] = scope.wsdirectSetParamValue;
        } }
    };
    runInNewContext(script.slice(start, end), scope, { timeout: 1000 });
    const result = scope.wsdirect('/Persons/srv.asmx', method, args);
    assert.equal(result.error, 0);
    assert.equal(result.value, outputs[0].nodeTypedValue);
    for (const field of outputs) assert.equal(result[field.nodeName], field.nodeTypedValue);
    node.nodeName = 'p:' + response;
    assert.equal(scope.wsdirectObj(http, method).error, 24);
    node.nodeName = 'OtherResponse';
    assert.equal(scope.wsdirectObj(http, method).error, 24);
    node.nodeName = 'soap:Fault';
    node.childNodes = [{ nodeTypedValue: 'soap:Server' }, { nodeTypedValue: 'denied' }];
    http.status = 500;
    assert.equal(scope.wsdirectObj(http, method).error, 23);
    http.status = 401;
    assert.equal(scope.wsdirectObj(http, method).error, 22);
}
process.stdout.write(JSON.stringify(wire));
