import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { test } from 'node:test';
import { runInNewContext } from 'node:vm';

const source = readFileSync(new URL('../../src/Kesco.App.Web.Persons/wwwroot/js/personsDossierPrint.js', import.meta.url), 'utf8');
const gridSource = readFileSync(new URL('../../src/Clayzor.Lib.Web.Controls/wwwroot/js/clayGridPrint.js', import.meta.url), 'utf8');

function createHarness(failFirst = false) {
    const children = new Set();
    const classes = new Set();
    const listeners = new Set();
    const calls = [];
    const frames = new Set();
    const gridListeners = new Map();
    const gridCalls = [];
    const clayGridPrint = { printHtml() { return 'grid'; } };
    const body = {
        classList: {
            add(value) { classes.add(value); },
            remove(value) { classes.delete(value); },
            contains(value) { return classes.has(value); }
        },
        appendChild(root) { children.add(root); }
    };
    const document = {
        body,
        createElement(tag) {
            if (tag === 'iframe') {
                const frame = {
                    style: {},
                    remove() { frames.delete(frame); children.delete(frame); },
                    contentWindow: {
                        document: {
                            open() {}, write() {}, close() {}
                        },
                        addEventListener(name, callback) { gridListeners.set(name, callback); },
                        removeEventListener(name) { gridListeners.delete(name); },
                        print(...args) { gridCalls.push(args); }
                    }
                };
                frames.add(frame);
                return frame;
            }
            assert.equal(tag, 'div');
            const root = {
                className: '', innerHTML: '',
                remove() { children.delete(root); }
            };
            return root;
        }
    };
    const window = { clayGridPrint };
    let now = 0;
    window.performance = { now: () => ++now };
    window.print = (...args) => {
        calls.push(args);
        if (failFirst && calls.length === 1) throw new Error('print failed');
        return true;
    };
    const events = new EventTarget();
    window.addEventListener = (name, callback, options = {}) => {
        if (name !== 'afterprint') return;
        const item = { callback, once: options.once === true, wrapped: null };
        item.wrapped = event => {
            if (item.once) listeners.delete(item);
            callback(event);
        };
        listeners.add(item);
        events.addEventListener(name, item.wrapped, options);
    };
    window.removeEventListener = (name, callback) => {
        if (name !== 'afterprint') return;
        for (const item of [...listeners]) {
            if (item.callback !== callback) continue;
            listeners.delete(item);
            events.removeEventListener(name, item.wrapped);
        }
    };
    runInNewContext(source, { window, document });
    const dispatch = (timestamp = window.performance.now()) => {
        const event = new Event('afterprint');
        Object.defineProperty(event, 'timeStamp', { value: timestamp });
        events.dispatchEvent(event);
    };
    return { window, document, children, classes, listeners, calls, clayGridPrint, frames, gridListeners, gridCalls, dispatch };
}

test('empty print HTML never opens a blank native print', () => {
    const h = createHarness();
    assert.equal(h.window.print(''), false);
    assert.equal(h.window.print('   '), false);
    assert.equal(h.calls.length, 0);
    assert.equal(h.children.size, 0);
    assert.equal(h.classes.size, 0);
    assert.equal(h.listeners.size, 0);
});

test('native exception cleans root class and listener before retry', () => {
    const h = createHarness(true);
    assert.equal(h.window.print('<section>A</section>'), false);
    assert.equal(h.children.size, 0);
    assert.equal(h.classes.size, 0);
    assert.equal(h.listeners.size, 0);
    assert.equal(h.window.print('<section>B</section>'), true);
    assert.equal(h.calls.length, 2);
    assert.equal(h.children.size, 1);
    assert.match([...h.children][0].innerHTML, /B/);
    assert.equal(h.listeners.size, 1);
    h.dispatch();
    assert.equal(h.children.size, 0);
    assert.equal(h.classes.size, 0);
    assert.equal(h.listeners.size, 0);
});

test('A to B is single-flight and each session cleans exactly once', () => {
    const h = createHarness();
    assert.equal(h.window.print('<section>A</section>'), true);
    assert.equal(h.window.print('<section>B</section>'), true);
    assert.equal(h.calls.length, 1);
    assert.equal(h.children.size, 1);
    assert.equal(h.listeners.size, 1);
    assert.match([...h.children][0].innerHTML, /A/);
    h.dispatch();
    assert.equal(h.calls.length, 2);
    assert.equal(h.children.size, 1);
    assert.equal(h.listeners.size, 1);
    assert.match([...h.children][0].innerHTML, /B/);
    h.dispatch();
    assert.equal(h.children.size, 0);
    assert.equal(h.classes.size, 0);
    assert.equal(h.listeners.size, 0);
    h.dispatch();
    assert.equal(h.calls.length, 2);
});

for (const timestamp of [1, 2, 3]) {
    test(`late afterprint A at t=${timestamp} finishes A before queued B and cannot clean B`, () => {
        const h = createHarness();
        assert.equal(h.window.print('<section>A</section>'), true);
        const staleListener = [...h.listeners][0].callback;
        assert.equal(h.window.print('<section>B</section>'), true);
        assert.equal(h.calls.length, 1);
        assert.match([...h.children][0].innerHTML, /A/);
        h.dispatch(timestamp);
        assert.equal(h.calls.length, 2);
        assert.equal(h.children.size, 1);
        assert.equal(h.classes.size, 1);
        assert.equal(h.listeners.size, 1);
        assert.match([...h.children][0].innerHTML, /B/);
        staleListener({ timeStamp: timestamp });
        assert.equal(h.children.size, 1);
        assert.equal(h.classes.size, 1);
        assert.equal(h.listeners.size, 1);
        h.dispatch(4);
        assert.equal(h.children.size, 0);
        assert.equal(h.classes.size, 0);
        assert.equal(h.listeners.size, 0);
        h.dispatch(timestamp);
        assert.equal(h.calls.length, 2);
    });
}

test('cancel clears active and queued sessions without native print or afterprint', () => {
    const h = createHarness();
    assert.equal(h.window.print('<section>A</section>'), true);
    assert.equal(h.window.print('<section>B</section>'), true);
    h.window.personsDossierPrint.cancel();
    assert.equal(h.children.size, 0);
    assert.equal(h.classes.size, 0);
    assert.equal(h.listeners.size, 0);
    assert.equal(h.calls.length, 1);
    h.dispatch();
    assert.equal(h.calls.length, 1);
});

test('cancel and explicit repeat call native print once per command', () => {
    const h = createHarness();
    h.window.print('<section>A</section>');
    h.dispatch();
    assert.equal(h.calls.length, 1);
    assert.equal(h.children.size, 0);
    h.window.print('<section>B</section>');
    assert.equal(h.calls.length, 2);
    assert.equal(h.children.size, 1);
    h.dispatch();
    assert.equal(h.calls.length, 2);
});

test('plain native print and ClayGrid API keep their behavior', () => {
    const h = createHarness();
    h.window.print('<section>A</section>');
    assert.equal(h.window.print(), true);
    assert.equal(h.calls.length, 2);
    assert.deepEqual(h.calls[1], []);
    assert.equal(h.children.size, 0);
    assert.equal(h.classes.size, 0);
    assert.equal(h.listeners.size, 0);
    assert.equal(h.window.clayGridPrint, h.clayGridPrint);
    assert.equal(h.window.clayGridPrint.printHtml(), 'grid');
});


test('real ClayGrid print runs beside the Persons wrapper without creating a dossier root', async () => {
    const h = createHarness();
    runInNewContext(gridSource, { window: h.window, document: h.document });
    const printing = h.window.clayGridPrint.printHtml('<main>grid</main>');
    assert.equal(h.frames.size, 1);
    assert.equal([...h.children].filter(root => root.className === 'persons-print-root').length, 0);
    assert.equal(h.gridCalls.length, 1);
    h.gridListeners.get('afterprint')();
    await printing;
    assert.equal(h.frames.size, 0);
    assert.equal(h.children.size, 0);
});
