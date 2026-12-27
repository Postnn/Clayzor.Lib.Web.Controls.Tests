// Синтетические документы и транзакции в памяти. Исполняется клиентский код рабочего комплекта Controls.
import assert from 'node:assert/strict';
import test from 'node:test';
import vm from 'node:vm';
import { webcrypto } from 'node:crypto';
import { readFile } from 'node:fs/promises';

const js = await readFile(new URL('../../../src/Clayzor.Lib.Web.Controls/wwwroot/js/clayDraftStore.js', import.meta.url), 'utf8');

function storage() {
    const tables = { keys: new Map(), drafts: new Map() };
    const held = new Set();
    return {
        locks: {
            async request(key, options, callback) {
                assert.equal(options.ifAvailable, true);
                if (held.has(key)) return callback(null);
                held.add(key);
                try { return await callback({name: key}); }
                finally { held.delete(key); }
            }
        },
        open() {
            const req = { result: {
                transaction(name) {
                    const table = tables[name];
                    const tx = { objectStore() { return {
                        get(id) {
                            const request = { result: table.get(id) };
                            queueMicrotask(() => request.onsuccess?.());
                            return request;
                        },
                        put(record) { table.set(record.id, record); },
                        delete(id) { table.delete(id); }
                    }; } };
                    setImmediate(() => tx.oncomplete());
                    return tx;
                }
            } };
            queueMicrotask(() => req.onsuccess());
            return req;
        }
    };
}

function tab(indexedDB, session = new Map()) {
    const roots = new Map();
    const listeners = new Set();
    function mount(selector) {
        const input = { type: 'text', value: '', dataset: { draftKey: 'name' },
            matches: () => true, closest: () => null };
        roots.set(selector, { input, contains: element => element === input });
        return text => {
            input.value = text;
            for (const listener of listeners) listener({ target: input, isTrusted: true });
        };
    }
    const document = {
        querySelectorAll(selector) {
            if (selector === 'input,textarea,select') return [...roots.values()].map(x => x.input);
            return roots.has(selector) ? [roots.get(selector)] : [];
        },
        addEventListener(name, fn) { if (name === 'input') listeners.add(fn); },
        removeEventListener(name, fn) { if (name === 'input') listeners.delete(fn); }
    };
    const window = {};
    vm.runInNewContext(js, { window, document, navigator: { locks: indexedDB.locks }, indexedDB, crypto: webcrypto,
        TextEncoder, TextDecoder, btoa, atob, sessionStorage: {
            getItem: key => session.get(key), setItem: (key, value) => session.set(key, value)
        } });
    return { store: window.clayDraftStore, mount, roots, session };
}

test('Stores scope remains isolated across operators, tabs and a replaced root', async () => {
    const db = storage();
    const a = tab(db), b = tab(db);
    const inputA = a.mount('#store-42-a');
    b.mount('#store-42-b');
    const register = (t, id, user, root) => t.store.register('Stores.Card', id, user, 1, root);
    await assert.rejects(register(a,'42','54'), /ambiguous/);
    const one = await register(a,'42','54','#store-42-a');
    const two = await register(b,'42','87','#store-42-b');
    const otherTab = tab(db, new Map(a.session));
    otherTab.mount('#store-42-c');
    const three = await register(otherTab,'42','54','#store-42-c');
    const key = 'clay-draft:54:Stores.Card:42';
    assert.notEqual(a.session.get(key), otherTab.session.get(key));
    await a.store.saveTyped(one.registrationId,'A54');
    await b.store.saveTyped(two.registrationId,'B87');
    await otherTab.store.saveTyped(three.registrationId,'C54');
    inputA('field-A');
    assert.equal((await a.store.readEditorCloseState(one.registrationId)).hasRaw, true);
    assert.equal((await b.store.readEditorCloseState(two.registrationId)).hasRaw, false);
    const rev = (await a.store.readEditorCloseState(one.registrationId)).revision;
    a.roots.delete('#store-42-a');
    const inputNext = a.mount('#store-43');
    const next = await register(a,'43','54','#store-43');
    assert.equal(next.hasDraft, false);
    inputNext('field-43');
    assert.equal((await a.store.readEditorCloseState(next.registrationId)).hasRaw, true);
    assert.equal((await a.store.readEditorCloseState(one.registrationId)).revision, rev);
    await a.store.unregister(next.registrationId);
    for (const [t, initial, user, expected] of [[a,one,'54','A54'], [b,two,'87','B87'], [otherTab,three,'54','C54']]) {
        await t.store.unregister(initial.registrationId);
        const reopened = tab(db, t.session);
        reopened.mount('#replacement');
        const result = await register(reopened,'42',user,'#replacement');
        assert.equal(result.typedState, expected);
        await reopened.store.unregister(result.registrationId);
    }
});
