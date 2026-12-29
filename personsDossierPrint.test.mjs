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
    const frameCalls = [];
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
        documentElement: { className: '' },
        baseURI: 'http://localhost/Dossier.aspx',
        head: { querySelectorAll: () => [] },
        createElement(tag) {
            if (tag === 'iframe') return createFrame();
            assert.equal(tag, 'div');
            return { className: '', innerHTML: '', remove() { } };
        }
    };
    function createFrame() {
        const frameListeners = new Set();
        const events = new EventTarget();
        const frame = {
            className: '', style: {}, listeners: frameListeners, printRoot: null,
            setAttribute() { },
            remove() { frames.delete(frame); children.delete(frame); },
            dispatchAfterprint(timestamp = 0) {
                const event = new Event('afterprint');
                Object.defineProperty(event, 'timeStamp', { value: timestamp });
                events.dispatchEvent(event);
            }
        };
        const contentDocument = {
            documentElement: { className: '' },
            open() { }, write() { }, close() { },
            head: { appendChild() { } },
            body: { appendChild(root) { frame.printRoot = root; } },
            createElement(tag) {
                assert.equal(tag, 'div');
                return { className: '', innerHTML: '' };
            }
        };
        frame.contentWindow = {
            document: contentDocument,
            addEventListener(name, callback, options = {}) {
                if (name !== 'afterprint') return;
                if (!frame.className.includes('persons-print-frame')) gridListeners.set(name, callback);
                const item = { callback, once: options.once === true, wrapped: null };
                item.wrapped = event => {
                    if (item.once) frameListeners.delete(item);
                    callback(event);
                };
                frameListeners.add(item);
                events.addEventListener(name, item.wrapped, options);
            },
            removeEventListener(name, callback) {
                if (name !== 'afterprint') return;
                if (!frame.className.includes('persons-print-frame')) gridListeners.delete(name);
                for (const item of [...frameListeners]) {
                    if (item.callback !== callback) continue;
                    frameListeners.delete(item);
                    events.removeEventListener(name, item.wrapped);
                }
            },
            print(...args) {
                if (frame.className.includes('persons-print-frame')) {
                    frameCalls.push({ frame, args });
                    if (failFirst && frameCalls.length === 1) throw new Error('print failed');
                } else {
                    gridCalls.push(args);
                }
                return true;
            }
        };
        frame.contentDocument = contentDocument;
        frames.add(frame);
        return frame;
    }
    const window = { clayGridPrint };
    window.performance = { now: () => 0 };
    window.print = (...args) => {
        calls.push(args);
        return true;
    };
    window.addEventListener = (name, callback, options = {}) => {
        if (name !== 'afterprint') return;
        const item = { callback, once: options.once === true, wrapped: null };
        item.wrapped = event => {
            if (item.once) listeners.delete(item);
            callback(event);
        };
        listeners.add(item);
    };
    window.removeEventListener = (name, callback) => {
        if (name !== 'afterprint') return;
        for (const item of [...listeners]) if (item.callback === callback) listeners.delete(item);
    };
    runInNewContext(source, { window, document });
    const activeListeners = () => [...frames].reduce((count, frame) => count + frame.listeners.size, 0);
    return { window, document, children, classes, listeners, calls, frameCalls, clayGridPrint, frames, gridListeners, gridCalls, activeListeners };
}

test('empty print HTML never opens a blank native print', () => {
    const h = createHarness();
    assert.equal(h.window.print(''), false);
    assert.equal(h.window.print('   '), false);
    assert.equal(h.calls.length, 0);
    assert.equal(h.frameCalls.length, 0);
    assert.equal(h.children.size, 0);
    assert.equal(h.classes.size, 0);
    assert.equal(h.activeListeners(), 0);
});

test('native exception cleans frame class and listener before retry', () => {
    const h = createHarness(true);
    assert.equal(h.window.print('<section>A</section>'), false);
    assert.equal(h.children.size, 0);
    assert.equal(h.classes.size, 0);
    assert.equal(h.activeListeners(), 0);
    assert.equal(h.window.print('<section>B</section>'), true);
    assert.equal(h.frameCalls.length, 2);
    assert.equal(h.children.size, 1);
    assert.match([...h.children][0].printRoot.innerHTML, /B/);
    assert.equal(h.activeListeners(), 1);
    [...h.children][0].dispatchAfterprint();
    assert.equal(h.children.size, 0);
    assert.equal(h.classes.size, 0);
    assert.equal(h.activeListeners(), 0);
});

test('A to B is single-flight and each frame cleans exactly once', () => {
    const h = createHarness();
    assert.equal(h.window.print('<section>A</section>'), true);
    const frameA = [...h.children][0];
    assert.equal(h.window.print('<section>B</section>'), true);
    assert.equal(h.frameCalls.length, 1);
    assert.match(frameA.printRoot.innerHTML, /A/);
    frameA.dispatchAfterprint();
    assert.equal(h.frameCalls.length, 2);
    const frameB = [...h.children][0];
    assert.notEqual(frameA, frameB);
    assert.match(frameB.printRoot.innerHTML, /B/);
    assert.equal(h.activeListeners(), 1);
    frameB.dispatchAfterprint();
    assert.equal(h.children.size, 0);
    assert.equal(h.classes.size, 0);
    assert.equal(h.activeListeners(), 0);
    frameB.dispatchAfterprint();
    assert.equal(h.frameCalls.length, 2);
});

for (const timestamp of [1, 2, 3]) {
    test(`late afterprint A at t=${timestamp} finishes A before queued B and cannot clean B`, () => {
        const h = createHarness();
        assert.equal(h.window.print('<section>A</section>'), true);
        const frameA = [...h.children][0];
        const staleListener = [...frameA.listeners][0].callback;
        assert.equal(h.window.print('<section>B</section>'), true);
        frameA.dispatchAfterprint(timestamp);
        const frameB = [...h.children][0];
        assert.equal(h.frameCalls.length, 2);
        assert.match(frameB.printRoot.innerHTML, /B/);
        staleListener({ timeStamp: timestamp });
        assert.equal(h.children.size, 1);
        assert.equal(h.classes.size, 1);
        assert.equal(h.activeListeners(), 1);
        frameB.dispatchAfterprint(4);
        assert.equal(h.children.size, 0);
        assert.equal(h.classes.size, 0);
        assert.equal(h.activeListeners(), 0);
        frameA.dispatchAfterprint(timestamp);
        assert.equal(h.frameCalls.length, 2);
    });
}

test('cancel clears active and queued sessions without native print or afterprint', () => {
    const h = createHarness();
    assert.equal(h.window.print('<section>A</section>'), true);
    const frameA = [...h.children][0];
    assert.equal(h.window.print('<section>B</section>'), true);
    h.window.personsDossierPrint.cancel();
    assert.equal(h.children.size, 0);
    assert.equal(h.classes.size, 0);
    assert.equal(h.activeListeners(), 0);
    assert.equal(h.frameCalls.length, 1);
    frameA.dispatchAfterprint();
    assert.equal(h.frameCalls.length, 1);
});

test('cancel and explicit repeat call native print once per command', () => {
    const h = createHarness();
    h.window.print('<section>A</section>');
    [...h.children][0].dispatchAfterprint();
    assert.equal(h.frameCalls.length, 1);
    assert.equal(h.children.size, 0);
    h.window.print('<section>B</section>');
    assert.equal(h.frameCalls.length, 2);
    assert.equal(h.children.size, 1);
    [...h.children][0].dispatchAfterprint();
    assert.equal(h.frameCalls.length, 2);
});

test('plain native print and ClayGrid API keep their behavior', () => {
    const h = createHarness();
    h.window.print('<section>A</section>');
    assert.equal(h.window.print(), true);
    assert.equal(h.calls.length, 1);
    assert.deepEqual(h.calls[0], []);
    assert.equal(h.children.size, 0);
    assert.equal(h.classes.size, 0);
    assert.equal(h.activeListeners(), 0);
    assert.equal(h.window.clayGridPrint, h.clayGridPrint);
    assert.equal(h.window.clayGridPrint.printHtml(), 'grid');
});

test('real ClayGrid print is independent from an active Persons frame', async () => {
    const h = createHarness();
    h.window.print('<section>A</section>');
    const personsFrame = [...h.children][0];
    runInNewContext(gridSource, { window: h.window, document: h.document });
    const printing = h.window.clayGridPrint.printHtml('<main>grid</main>');
    assert.equal(h.frames.size, 2);
    h.gridListeners.get('afterprint')();
    await printing;
    assert.equal(h.frames.size, 1);
    assert.equal(h.children.size, 1);
    assert.equal(personsFrame.printRoot.innerHTML, '<section>A</section>');
    assert.equal(h.activeListeners(), 1);
    personsFrame.dispatchAfterprint();
    assert.equal(h.children.size, 0);
});

test('late afterprint after cancel cannot clean the next person print', () => {
    const h = createHarness();
    h.window.print('<section>A</section>');
    const frameA = [...h.children][0];
    const staleListener = [...frameA.listeners][0].callback;
    h.window.personsDossierPrint.cancel();
    h.window.print('<section>B</section>');
    const frameB = [...h.children][0];
    assert.notEqual(frameA, frameB);
    frameA.dispatchAfterprint(3);
    staleListener({ timeStamp: 3 });
    assert.equal(h.children.size, 1);
    assert.equal(h.classes.size, 1);
    assert.equal(h.activeListeners(), 1);
    assert.match(frameB.printRoot.innerHTML, /B/);
    frameB.dispatchAfterprint(4);
    assert.equal(h.children.size, 0);
    assert.equal(h.classes.size, 0);
    assert.equal(h.activeListeners(), 0);
});

test('next person print completes without any event from cancelled A', () => {
    const h = createHarness();
    h.window.print('<section>A</section>');
    h.window.personsDossierPrint.cancel();
    h.window.print('<section>B</section>');
    const frameB = [...h.children][0];
    assert.equal(h.frameCalls.length, 2);
    frameB.dispatchAfterprint();
    assert.equal(h.children.size, 0);
    assert.equal(h.classes.size, 0);
    assert.equal(h.activeListeners(), 0);
    h.window.print('<section>C</section>');
    assert.equal(h.frameCalls.length, 3);
    [...h.children][0].dispatchAfterprint();
    assert.equal(h.children.size, 0);
});
