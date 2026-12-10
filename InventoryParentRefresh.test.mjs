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
        URLSearchParams,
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
    runInNewContext(formWindowSource, { window: parent, URL });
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

test('a managed card cannot acknowledge an unrelated grid after an opener reload', async () => {
    const calls = [];
    const child = {};
    const parent = {
        location: { origin: 'https://inventory.example', href: 'https://inventory.example/grid' },
        open: url => {
            child.location = new URL(url, parent.location.href);
            return child;
        },
        setInterval: () => 1,
    };
    const register = id => {
        runInNewContext(formWindowSource, { window: parent, URL });
        parent.clayFormWindow.registerRefresh(id, { invokeMethodAsync: async () => { calls.push(id); } });
    };
    register('A');
    parent.clayFormWindow.openHandle('/TerritorialEntity/TerritorialEntity_form?id=42', 'territory', {}, 'territory', 'A');
    const card = createApp(parent, child);
    assert.equal(await card.refreshOpener(), true);
    assert.deepEqual(calls, ['A']);

    register('B');
    assert.equal(await card.refreshOpener(), false);
    assert.equal(await card.refreshOpener(), false);
    assert.deepEqual(calls, ['A']);
    assert.equal(await createApp(null, { location: child.location }).refreshOpener(), false);
    assert.equal(child.location.searchParams.get('id'), '42');
    assert.equal(child.location.searchParams.get('_clayParentRefresh'), 'A');
});

test('parent markers keep application-relative paths and do not leave their origin', () => {
    const opened = [];
    const parent = {
        location: { origin: 'https://inventory.example', href: 'https://inventory.example/Inventory/grid/special' },
        document: { baseURI: 'https://inventory.example/Inventory/' },
        open: url => { opened.push(url); return {}; },
        setInterval: () => 1,
    };
    runInNewContext(formWindowSource, { window: parent, URL });
    parent.clayFormWindow.registerRefresh('A', { invokeMethodAsync: async () => true });
    parent.clayFormWindow.openHandle('TerritorialEntity/TerritorialEntity_form?id=42', 'territory', {});
    parent.clayFormWindow.openHandle('https://external.example/card?id=42', 'external', {});
    assert.equal(opened[0], 'https://inventory.example/Inventory/TerritorialEntity/TerritorialEntity_form?id=42&_clayParentRefresh=A');
    assert.equal(opened[1], 'https://external.example/card?id=42');
});
