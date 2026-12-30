import assert from 'node:assert/strict';
import { webcrypto } from 'node:crypto';
import { readFile } from 'node:fs/promises';
import vm from 'node:vm';

const script = await readFile(new URL('../../src/Clayzor.Lib.Web.Controls/wwwroot/js/claySelectAdvancedSearch.js', import.meta.url), 'utf8');
const requestId = '1234567890abcdef1234567890abcdef';
const secondId = 'abcdef1234567890abcdef1234567890';
const parentOrigin = 'https://parent.example';
const childOrigin = 'https://directory.example';

function browser(href) {
    const callbacks = new Set();
    const timeoutCallbacks = new Set();
    const intervalCallbacks = new Set();
    const win = {
        location: new URL(href),
        closed: false,
        close() { this.closed = true; },
        addEventListener(_, callback) { callbacks.add(callback); },
        removeEventListener(_, callback) { callbacks.delete(callback); },
        setTimeout(callback) { timeoutCallbacks.add(callback); return callback; },
        clearTimeout(callback) { timeoutCallbacks.delete(callback); },
        setInterval(callback) { intervalCallbacks.add(callback); return callback; },
        clearInterval(callback) { intervalCallbacks.delete(callback); },
        message(event) { return Promise.all([...callbacks].map(listener => listener(event))); },
        timeOut() { for (const callback of [...timeoutCallbacks]) callback(); },
        tick() { for (const callback of [...intervalCallbacks]) callback(); },
    };
    vm.runInNewContext(script, { window: win, document: { referrer: parentOrigin }, URL, URLSearchParams, crypto: webcrypto });
    return win;
}

function transport(invokeMethodAsync) {
    const parent = browser(parentOrigin);
    const children = new Map();
    parent.clayFormWindow = {
        openHandle(href) {
            const child = browser(href);
            child.opener = parent;
            child.postMessage = (data, origin) => {
                assert.equal(origin, childOrigin);
                if (!child.dropAck)
                    void child.message({ origin: parentOrigin, source: parent, data });
            };
            children.set(child.location.searchParams.get('requestId'), child);
            return child;
        },
    };
    const open = (id, multiple = false, recovery = null, query = '') => {
        parent.claySelectAdvancedSearch.open(childOrigin + '/search.aspx' + query, id, { invokeMethodAsync }, multiple, true, recovery);
        return children.get(id);
    };
    const choose = (child, id, value, decision = false) => {
        parent.postMessage = (data, origin) => {
            child.delivery = data;
            assert.equal(origin, parentOrigin);
            void parent.message({ origin: childOrigin, source: child, data });
        };
        return decision ? child.claySelectAdvancedSearch.returnDecision(id, value) :
            child.claySelectAdvancedSearch.returnValue(id, value);
    };
    return { parent, open, choose };
}

// Явный отказ разрешает другую строку, при потере квитанции повторяется прежняя.
{
    const received = [];
    const fixture = transport(async (method, _, revision, value) => {
        if (method !== 'ApplyAsync') return;
        received.push([revision, value]);
        return value === 41 ? 'Rejected' : 'Accepted';
    });
    const child = fixture.open(requestId);
    assert.equal(await fixture.choose(child, requestId, 41, true), 'Rejected');
    child.dropAck = true;
    const lost = fixture.choose(child, requestId, 42, true);
    child.timeOut();
    assert.equal(await lost, 'Unavailable');
    assert.equal(await fixture.choose(child, requestId, 43, true), 'Unavailable');
    child.dropAck = false;
    assert.equal(await fixture.choose(child, requestId, 42, true), 'Accepted');
    assert.deepEqual(received, [[1, 41], [2, 42]]);
}

export async function runAdvancedSearchFixture() {
    const calls = [];
    const { parent, open, choose } = transport(async (method, id, revision, value) => {
        calls.push({ method, id, revision, value });
        if (method === 'CancelAsync') return;
        if (value === 11) return 'Rejected';
        if (value === 99) return 'Stale';
        if (value === 51) throw new Error('Disconnected');
        return 'Accepted';
    });

    const child = open(requestId);
    const message = { type: 'clay-select-return', requestId, value: 42, revision: 1, receipt: requestId };
    await parent.message({ origin: 'https://foreign.example', source: child, data: message });
    await parent.message({ origin: childOrigin, source: {}, data: message });
    await parent.message({ origin: childOrigin, source: child, data: { ...message, requestId: secondId } });
    await parent.message({ origin: childOrigin, source: child, data: { ...message, value: [] } });
    assert.equal(calls.length, 0);

    const parameters = child.location.searchParams;
    parameters.append('unknown', '1');
    parameters.append('UNKNOWN', '2');
    parameters.append('REQUESTID', secondId);
    assert.equal(await choose(child, requestId, 42), false);
    assert.equal(calls.length, 0);
    parameters.delete('REQUESTID');
    for (const key of ['return', 'returnOrigin', 'requestId', 'returnAck']) {
        parameters.set(key.toUpperCase(), parameters.get(key));
        parameters.delete(key);
    }
    assert.equal(await choose(child, requestId, 11), false);
    assert.equal(child.closed, false);
    assert.ok(parent.claySelectAdvancedSearch.requests[requestId]);
    assert.equal(await choose(child, requestId, 42), true);
    assert.equal(child.closed, true);
    assert.deepEqual(calls.map(call => call.revision), [1, 2]);
    parent.tick();
    assert.equal(calls.at(-1).method, 'CancelAsync');

    const lost = open(requestId, true);
    const stale = open(secondId);
    lost.dropAck = true;
    const first = choose(lost, requestId, []);
    await Promise.resolve();
    lost.timeOut();
    assert.equal(await first, false);
    assert.equal(lost.closed, false);
    assert.equal(await choose(lost, requestId, [123]), false);
    lost.dropAck = false;
    assert.equal(await choose(lost, requestId, []), true);
    const empties = calls.filter(call => Array.isArray(call.value));
    assert.deepEqual(empties.map(call => call.revision), [1]);
    assert.equal(empties[0].value.length, 0);
    assert.equal(await choose(stale, secondId, 99), false);
    assert.equal(stale.closed, false);

    const disconnected = open(requestId);
    assert.equal(await choose(disconnected, requestId, 51), false);
    assert.equal(disconnected.closed, false);
    disconnected.location.hash = '#changed';
    parent.closed = true;
    assert.equal(await choose(disconnected, requestId, 51), false);
    parent.closed = false;

    let release;
    const guarded = transport(() => new Promise(resolve => { release = resolve; }));
    const guardedChild = guarded.open(requestId);
    const awaiting = guarded.choose(guardedChild, requestId, 12);
    const ack = { type: 'clay-select-ack', requestId, revision: 1, receipt: guardedChild.delivery.receipt, decision: 'Accepted' };
    await guardedChild.message({ origin: 'https://foreign.example', source: guarded.parent, data: ack });
    await guardedChild.message({ origin: parentOrigin, source: {}, data: ack });
    await guardedChild.message({ origin: parentOrigin, source: guarded.parent, data: { ...ack, revision: 2 } });
    await guardedChild.message({ origin: parentOrigin, source: guarded.parent, data: { ...ack, receipt: secondId } });
    assert.equal(guardedChild.closed, false);
    guardedChild.location.hash = '#new-context';
    release('Accepted');
    await Promise.resolve();
    guardedChild.timeOut();
    assert.equal(await awaiting, false);
    assert.equal(guardedChild.closed, false);

    let responses = 0;
    let releaseLate;
    const overlap = transport(() => {
        responses++;
        return responses === 1 ? new Promise(resolve => { releaseLate = resolve; }) : Promise.resolve('Accepted');
    });
    const overlapChild = overlap.open(requestId);
    const uncertain = overlap.choose(overlapChild, requestId, 18);
    overlapChild.timeOut();
    assert.equal(await uncertain, false);
    assert.equal(await overlap.choose(overlapChild, requestId, 18), true);
    releaseLate('Rejected');
    await Promise.resolve();
    assert.equal(overlapChild.closed, true);

    parent.clayFormWindow.openHandle = () => null;
    open(secondId);
    assert.equal(calls.at(-1).method, 'CancelAsync');
    return 'origin/source/request, rejected retry, lost ack, empty multiple, stale context, disconnect, blocked popup';
}

await runAdvancedSearchFixture();

export async function runCircuitReplacementFixture() {
    const url = childOrigin + '/search.aspx';
    const proof = '1'.repeat(32);
    const bindingId = '2'.repeat(32);
    const nextBinding = '3'.repeat(32);
    for (const selection of [107, [107, 9], []]) {
        const multiple = Array.isArray(selection);
        const oldCalls = [];
        const newCalls = [];
        const fixture = transport(async method => {
            oldCalls.push(method);
            throw new Error('Circuit disposed');
        });
        const child = fixture.open(requestId, multiple, { key: proof, bindingId });
        const bridge = fixture.parent.claySelectAdvancedSearch;
        const successor = {
            async invokeMethodAsync(method, id, revision, value) {
                if (method === 'ReadyForSelectionAsync') return true;
                newCalls.push({ method, id, revision, value });
                return 'Accepted';
            },
        };

        assert.equal(await fixture.choose(child, requestId, selection), false);
        assert.deepEqual(oldCalls, ['ReadyForSelectionAsync']);
        assert.equal(child.closed, false);
        assert.equal(child.location.search.includes(proof), false);
        assert.equal(await bridge.resumeUndispatched(url, secondId, proof, nextBinding, successor, multiple), false);
        assert.equal(await bridge.resumeUndispatched(url, requestId, secondId, nextBinding, successor, multiple), false);
        assert.equal(await bridge.resumeUndispatched(parentOrigin + '/search.aspx', requestId, proof, nextBinding, successor, multiple), false);
        assert.equal(await bridge.resumeUndispatched(url, requestId, proof, nextBinding, successor, !multiple), false);
        assert.equal(await bridge.resumeUndispatched(url, requestId, proof, nextBinding, successor, multiple), true);
        bridge.detach(requestId, bindingId);

        const envelope = { type: 'clay-select-return', requestId, revision: 1, receipt: requestId, value: selection };
        await fixture.parent.message({ source: child, origin: parentOrigin, data: envelope });
        await fixture.parent.message({ source: {}, origin: childOrigin, data: envelope });
        await fixture.parent.message({ source: child, origin: childOrigin, data: { ...envelope, revision: 2 } });
        await fixture.parent.message({ source: child, origin: childOrigin, data: { ...envelope, value: multiple ? [1] : 1 } });
        assert.equal(newCalls.length, 0);

        assert.equal(await fixture.choose(child, requestId, selection), true);
        assert.deepEqual(newCalls, [{ method: 'ApplyAsync', id: requestId, revision: 1, value: selection }]);
        assert.equal(child.closed, true);
    }

    const uncertain = transport(async method => {
        if (method === 'ReadyForSelectionAsync') return true;
        throw new Error('Lost callback response');
    });
    const existing = uncertain.open(requestId, false, { key: proof, bindingId });
    const bridge = uncertain.parent.claySelectAdvancedSearch;
    const never = { invokeMethodAsync() { assert.fail('Unproven receiver obtained selection'); } };
    assert.equal(await bridge.resumeUndispatched(url, requestId, proof, nextBinding, never, false), false);
    assert.equal(await uncertain.choose(existing, requestId, 107), false);
    bridge.detach(requestId, bindingId);
    assert.equal(await bridge.resumeUndispatched(url, requestId, proof, nextBinding, never, false), false);
    assert.equal(existing.closed, false);
    assert.equal(await uncertain.choose(existing, requestId, 108), false);
}

await runCircuitReplacementFixture();

export async function runAcceptedReceiptReplayFixture() {
    const proof = '1'.repeat(32);
    const bindingId = '2'.repeat(32);
    for (const selection of [107, [107, 9], []]) {
        const calls = [];
        let disconnected = false;
        const fixture = transport(async (method, id) => {
            calls.push({ method, id });
            if (method === 'CancelAsync') return;
            if (disconnected) throw new Error('Circuit disposed');
            return method === 'ReadyForSelectionAsync' ? true : 'Accepted';
        });
        const child = fixture.open(requestId, Array.isArray(selection), { key: proof, bindingId });
        const bridge = fixture.parent.claySelectAdvancedSearch;
        const deliverAck = child.postMessage;
        let firstAck;
        const decisions = [];
        const acceptedByParent = new Promise(resolve => {
            child.postMessage = (message, origin) => {
                decisions.push(message.decision);
                if (message.decision === 'Accepted' && !firstAck) {
                    firstAck = message;
                    resolve();
                }
                if (Array.isArray(selection) && selection.length === 0 && child.dropAck)
                    throw new Error('Child ACK delivery failed');
                deliverAck(message, origin);
            };
        });
        child.dropAck = true;
        const first = fixture.choose(child, requestId, selection);
        await acceptedByParent;
        child.timeOut();
        assert.equal(await first, false);
        assert.equal(child.closed, false);
        assert.deepEqual(calls.map(call => call.method), ['ReadyForSelectionAsync', 'ApplyAsync']);

        child.dropAck = false;
        disconnected = true;
        bridge.detach(requestId, bindingId);
        const matching = { ...child.delivery };
        await fixture.parent.message({ origin: childOrigin, source: {}, data: matching });
        await fixture.parent.message({ origin: parentOrigin, source: child, data: matching });
        assert.deepEqual(decisions, ['Accepted']);
        await fixture.parent.message({ origin: childOrigin, source: child, data: { ...matching, revision: 2 } });
        await fixture.parent.message({ origin: childOrigin, source: child, data: {
            ...matching, value: Array.isArray(selection) ? [1] : 1,
        }});
        assert.equal(child.closed, false);
        assert.equal(calls.length, 2);
        assert.deepEqual(decisions, ['Accepted', 'Stale', 'Stale']);

        assert.equal(await fixture.choose(child, requestId, selection), true);
        assert.notEqual(child.delivery.receipt, firstAck.receipt);
        assert.equal(child.closed, true);
        assert.equal(calls.length, 2);

        const cancelled = fixture.open(secondId, true, { key: proof, bindingId });
        cancelled.close();
        fixture.parent.tick();
        assert.equal(bridge.requests[secondId], undefined);
        assert.deepEqual(calls.at(-1), { method: 'CancelAsync', id: secondId });
        assert.equal(calls.filter(call => call.method === 'ApplyAsync').length, 1);
    }
}

await runAcceptedReceiptReplayFixture();

// Resource picker uses the ordinary single-ID protocol, without an acknowledgement.
{
    const parent = browser('http://localhost:5020/Equipment/ModelEquipmentForm?id=7');
    const origin = 'http://localhost:5023';
    const calls = [];
    const children = [];
    parent.clayFormWindow = {
        openHandle(href) {
            const child = browser(href);
            child.opener = parent;
            children.push(child);
            return child;
        },
    };
    const receiver = { async invokeMethodAsync(...args) { calls.push(args); } };
    const term = 'Газ + "Ё"';
    for (const id of [requestId, secondId]) {
        parent.claySelectAdvancedSearch.open(origin + '/Search.aspx?ResourceRoot=2,3&search=' +
            encodeURIComponent(term), id, receiver);
    }
    const [a, b] = children;
    assert.equal(a.location.searchParams.get('search'), term);
    assert.equal(a.location.searchParams.get('ResourceRoot'), '2,3');
    assert.equal(a.location.searchParams.get('returnOrigin'), parent.location.origin);
    const message = (source, id, from = origin) => parent.message({ source, origin: from,
        data: { type: 'clay-select-return', requestId: id, value: 42 } });
    await message(a, secondId);
    await message(b, secondId, 'http://localhost:5000');
    assert.deepEqual(calls, []);
    a.close();
    await message(a, requestId);
    assert.deepEqual(calls, [], 'Closed picker must not commit a queued result before the close timer runs');
    parent.tick();
    assert.deepEqual(calls, [['CancelAsync', requestId]]);
    await Promise.all([message(b, secondId), message(b, secondId)]);
    await message(b, secondId);
    assert.deepEqual(calls, [['CancelAsync', requestId], ['CompleteAsync', secondId, 42]]);
    assert.equal(b.closed, true);
}

// The V3 callback is a separate POST adapter. Simulate a URL-encoded form round trip.
{
    const code = await readFile(new URL('../../src/Clayzor.Lib.Web.Controls/wwwroot/js/clayFormWindow.js', import.meta.url), 'utf8');
    const data = {};
    let deliveries = 0;
    const window = { location: new URL('http://localhost:5023/Search.aspx'), opener: { closed: false } };
    const document = {
        createElement(tag) {
            if (tag === 'input') return {};
            assert.equal(tag, 'form');
            return {
                appendChild(field) { data[field.name] = field.value; },
                submit() { deliveries++; }
            };
        },
        body: { appendChild() {} }
    };
    vm.runInNewContext(code, { window, document, URL });
    const text = 'Газ + "Ё" и 100%';
    const result = [{ value: '42', label: text }];
    const url = 'http://localhost:5020/DialogResult.ashx';
    assert.equal(await window.clayDialogResult.finish(url, text, 'key', false, result), true);
    const form = new URLSearchParams(new URLSearchParams(data).toString());
    assert.equal(form.get('control'), text);
    assert.equal(form.get('callbackkey'), 'key');
    assert.equal(form.get('multiReturn'), '1');
    assert.equal(form.get('escaped'), '1');
    assert.deepEqual(JSON.parse(unescape(form.get('value'))), result);
    assert.equal(deliveries, 1);
}

await runItemReturnFixture();

export async function runItemReturnFixture() {
    const calls = [];
    const fixture = transport(async (method, id, revision, value) => {
        calls.push(value);
        return 'Accepted';
    });
    const child = fixture.open(requestId, false, null, '?returnFormat=items');
    const item = { value: 27, label: 'Тема', sectionId: 12 };
    for (const bad of [27, [], [item, item]])
        assert.equal(await fixture.choose(child, requestId, bad), false);
    assert.equal(await fixture.choose(child, requestId, [item]), true);
    assert.deepEqual(calls, [[item]]);
    const legacy = fixture.open(secondId);
    assert.equal(await fixture.choose(legacy, secondId, [item]), false);
    assert.equal(await fixture.choose(legacy, secondId, 27), true);
    assert.equal(calls[1], 27);
}


export async function runNaturalSearchParentFixture() {
    for (const items of [true, false]) {
        const item = { value: 27, label: 'Иванова', sectionId: 12 };
        const naturalCalls = [];
        const natural = transport(async (method, id, revision, value) => {
            if (method === 'ApplyAsync') naturalCalls.push({ id, revision, value });
            return 'Accepted';
        });
        const search = natural.open(requestId, false, null, items ? '?returnFormat=items' : '');
        search.dropAck = true;
        const first = natural.choose(search, requestId, items ? [item] : item.value);
        await Promise.resolve();
        search.timeOut();
        assert.equal(await first, false);
        assert.equal(search.closed, false);
        search.dropAck = false;
        assert.equal(await natural.choose(search, requestId, items ? [item] : item.value), true);
        assert.equal(naturalCalls.length, 1);

        const parentCalls = [];
        const parent = transport(async (method, id, revision, value) => {
            if (method === 'ApplyAsync') parentCalls.push({ id, revision, value });
            return 'Accepted';
        });
        const dossier = parent.open(secondId, false, null, items ? '?returnFormat=items' : '');
        assert.equal(await parent.choose(dossier, secondId, items ? [item] : item.value), true);
        assert.equal(parentCalls.length, 1);
        assert.equal(parentCalls[0].value, items ? parentCalls[0].value : item.value);
        if (items) {
            assert.equal(parentCalls[0].value[0].value, item.value);
            assert.equal(parentCalls[0].value[0].sectionId, 12);
        }
        assert.equal(naturalCalls[0].value, items ? naturalCalls[0].value : item.value);
        if (items) assert.equal(naturalCalls[0].value[0].sectionId, 12);
    }
    return 'Natural → Search → parent: ID/items, sectionId, delayed retry after lost ACK';
}

await runNaturalSearchParentFixture();


export async function runR2EditorItemsFixture() {
    for (const invalid of ['13\u001fA', { ID: 0, PersonID: 7, ShortNameRus: 'ООО Новое' }]) {
        const calls = [];
        const fixture = transport(async method => { calls.push(method); return 'Accepted'; });
        const child = fixture.open(requestId, false, null, '?returnFormat=items');
        assert.equal(await fixture.choose(child, requestId, invalid), false);
        assert.equal(calls.filter(method => method === 'ApplyAsync').length, 0);
    }

    const values = [
        JSON.parse('["13\\u001fA"]'),
        JSON.parse('[{"ID":0,"PersonID":7,"ShortNameRus":"ООО Новое"}]')
    ];
    for (const value of values) {
        const applied = [];
        const fixture = transport(async (method, id, revision, result) => {
            if (method === 'ApplyAsync') applied.push(result);
            return 'Accepted';
        });
        const child = fixture.open(requestId, false, null, '?returnFormat=items');
        assert.equal(await fixture.choose(child, requestId, value), true);
        assert.equal(applied.length, 1);
        assert.equal(applied[0], value);
    }
    return 'PE-013: scalar/object rejected, DocView/local arrays accepted once';
}

await runR2EditorItemsFixture();
