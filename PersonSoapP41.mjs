// P41. Реальный клиент V2 с изолированной заменой MSXML и HTTP.
import { readFileSync, readSync, writeSync } from 'node:fs';
import { runInNewContext } from 'node:vm';
import assert from 'node:assert/strict';

const script = readFileSync(process.argv[2], 'utf8');
const start = script.indexOf('function wsdirect(');
const end = script.indexOf('function wsdirectResult(', start);
assert.ok(start >= 0 && end > start);
// Режим adapter связывает синхронный wsdirect с тестом HandleAsync через два локальных потока.
const adapter = process.argv[3] === 'adapter';
function receive() {
    const bytes = [];
    const ch = Buffer.alloc(1);
    while (readSync(0, ch, 0, 1, null) === 1) {
        if (ch[0] === 10) return JSON.parse(Buffer.from(bytes).toString('utf8'));
        bytes.push(ch[0]);
    }
    throw new Error('Нет ответа адаптера');
}
const calls = adapter ? [receive()] : JSON.parse(readFileSync(0, 'utf8'));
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
        send(body) {
            const request = { headers: this.headers, body };
            if (!adapter) { wire.push(request); return; }
            writeSync(1, JSON.stringify(request) + '\n');
            const reply = receive();
            this.status = reply.status;
            Object.assign(node, reply.node);
        },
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
    if (adapter) {
        writeSync(1, JSON.stringify(result) + '\n');
        continue;
    }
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
if (!adapter) process.stdout.write(JSON.stringify(wire));
