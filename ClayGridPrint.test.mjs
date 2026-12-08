import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { test } from 'node:test';
import { runInNewContext } from 'node:vm';

const path = '../../src/Clayzor.Lib.Web.Controls/wwwroot/js/clayGridPrint.js';
const source = readFileSync(new URL(path, import.meta.url), 'utf8');

function createHarness(failAt) {
    const inserted = new Set();
    const listeners = new Map();
    const window = {};
    const state = { html: '', printCount: 0 };
    const body = {
        appendChild(iframe) { inserted.add(iframe); },
        removeChild(iframe) { inserted.delete(iframe); },
    };
    const document = {
        body,
        createElement(tag) {
            assert.equal(tag, 'iframe');
            const iframe = {
                style: {},
                remove() { inserted.delete(iframe); },
                contentWindow: {
                    document: {
                        open() {},
                        write(html) {
                            if (failAt === 'write') throw new Error('write failed');
                            state.html = html;
                        },
                        close() {},
                    },
                    addEventListener(name, listener) { listeners.set(name, listener); },
                    removeEventListener(name) { listeners.delete(name); },
                    print: failAt === 'missing' ? undefined : function () {
                        state.printCount++;
                        if (failAt === 'print') throw new Error('print failed');
                    },
                },
            };
            return iframe;
        },
    };
    runInNewContext(source, { window, document });
    return { print: window.clayGridPrint.printHtml, inserted, listeners, state };
}

test('removes the frame when the browser closes or cancels the print dialog', async () => {
    const { print, inserted, listeners, state } = createHarness();
    const printing = print('<main>rows</main>');
    assert.equal(inserted.size, 1);
    assert.equal(state.html, '<main>rows</main>');
    assert.equal(state.printCount, 1);
    listeners.get('afterprint')();
    await printing;
    assert.equal(inserted.size, 0);
});

for (const failAt of ['print', 'write', 'missing']) {
    test(`cleans up after ${failAt} fails`, async () => {
        const { print, inserted, listeners } = createHarness(failAt);
        await assert.rejects(print('<main>rows</main>'));
        assert.equal(inserted.size, 0);
        assert.equal(listeners.size, 0);
    });
}
