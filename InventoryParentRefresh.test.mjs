import { readFileSync } from 'node:fs';
import { test } from 'node:test';
import { runInNewContext } from 'node:vm';
import assert from 'node:assert/strict';

const source = readFileSync(new URL(
    '../../src/Kesco.App.Web.Inventory/wwwroot/js/app.js', import.meta.url), 'utf8');

function createApp(opener, child = {}) {
    const sandbox = {
        window: Object.assign(child, { opener, addEventListener() {} }),
        document: { documentElement: {} },
        MutationObserver: class { observe() {} },
    };
    runInNewContext(source, sandbox);
    return sandbox.window.clayModelEquipmentForm;
}

test('refreshOpener waits for the opener and reports a late failure', async () => {
    let reject;
    const pending = new Promise((_, fail) => { reject = fail; });
    pending.catch(() => {});
    const app = createApp({ refresh: () => pending });
    let outcome = 'pending';
    const refresh = Promise.resolve(app.refreshOpener()).then(value => { outcome = value; });
    await Promise.resolve();
    assert.equal(outcome, 'pending');
    reject(new Error('refresh failed after dispatch'));
    await refresh;
    assert.equal(outcome, false);
});

test('refreshOpener distinguishes confirmation, explicit refusal and standalone entry', async () => {
    assert.equal(await createApp({ refresh: async () => undefined }).refreshOpener(), true);
    assert.equal(await createApp({ refresh: async () => false }).refreshOpener(), false);
    assert.equal(await createApp(null).refreshOpener(), null);
});

const formWindowSource = readFileSync(new URL(
    '../../src/Clayzor.Lib.Web.Controls/wwwroot/js/clayFormWindow.js', import.meta.url), 'utf8');

test('managed children refresh the opener registration captured when each child was opened', async () => {
    const children = [{}, {}];
    const parent = {
        open: () => children.shift(),
        location: { origin: 'https://inventory.example' },
        setInterval: () => 1,
    };
    runInNewContext(formWindowSource, { window: parent });
    const windowApi = parent.clayFormWindow;
    const refreshed = [];
    const reference = name => ({ invokeMethodAsync: async () => { refreshed.push(name); } });
    windowApi.registerRefresh('A', reference('A'));
    windowApi.registerRefresh('B', reference('B'));

    const childA = windowApi.openHandle('https://inventory.example/A', 'a', {}, 'a', 'A');
    const childB = windowApi.openHandle('https://inventory.example/B', 'b', {});
    assert.equal(await createApp(parent, childA).refreshOpener(), true);
    assert.deepEqual(refreshed, ['A']);
    assert.equal(await createApp(parent, childB).refreshOpener(), true);
    assert.deepEqual(refreshed, ['A', 'B']);
    windowApi.unregisterRefresh('A');
    assert.equal(await createApp(parent, childA).refreshOpener(), false);
    assert.deepEqual(refreshed, ['A', 'B']);
});

test('addressed callers do not fall back to an unrelated global refresh', async () => {
    let calls = 0;
    const opener = { refresh: async () => { calls++; } };
    assert.equal(await createApp(opener).refreshOpener(true), false);
    assert.equal(calls, 0);
    assert.equal(await createApp(opener).refreshOpener(), true);
    assert.equal(calls, 1);
});

test('a closed opener is an update failure, not a standalone card', async () => {
    const opener = { closed: true, refresh: () => assert.fail('Closed opener must not be used') };
    assert.equal(await createApp(opener).refreshOpener(), false);
    assert.equal(await createApp(null).refreshOpener(), null);
});
