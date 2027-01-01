import assert from 'node:assert/strict';
import test from 'node:test';
import vm from 'node:vm';
import { readFile } from 'node:fs/promises';

const script = await readFile(new URL('../../src/Kesco.App.Web.Transactions/wwwroot/js/transactionsEditor.js', import.meta.url), 'utf8');

function host() {
    const window = { opener: null };
    vm.runInNewContext(script, { window, setTimeout });
    return window;
}

test('pendingInput compares only current expected fields and accepts unchanged input', () => {
    const window = host();
    const fields = [
        { key: 'Description', value: 'new', expected: 'old', unchanged: false },
        { key: 'Amount', value: '1.25', expected: '1.25', unchanged: true },
        { key: 'Other', value: 'foreign', expected: null, unchanged: true },
    ].map(x => ({
        getAttribute: () => x.key,
        querySelector: () => ({ value: x.value }),
    }));
    const root = { querySelectorAll: () => fields };
    assert.equal(window.transactionsEditor.pendingInput(root, { Description: 'old', Amount: '1.25' }), true);
    assert.equal(window.transactionsEditor.pendingInput(root, { Description: 'new', Amount: '1.25' }), false);
    assert.equal(window.transactionsEditor.pendingInput(root, { Amount: '1.25' }), false);
    assert.equal(window.transactionsEditor.pendingInput(null, {}), false);
    const technical = [{
        getAttribute: () => 'StoreAfter',
        querySelector: () => ({ value: '#-1' }),
    }];
    assert.equal(window.transactionsEditor.pendingInput({ querySelectorAll: () => technical }, { StoreAfter: '#-1' }), false);
    technical[0].querySelector = () => ({ value: '#-1 ' });
    assert.equal(window.transactionsEditor.pendingInput({ querySelectorAll: () => technical }, { StoreAfter: '#-1' }), true);
});

test('refreshParent distinguishes no opener, refused refresh and exact acknowledged target', async () => {
    const window = host();
    assert.equal(await window.transactionsEditor.refreshParent('parent'), null);
    let calls = [];
    window.opener = {
        closed: false,
        clayFormWindow: {
            refreshOpenedChild: async (child, id) => { calls.push({ child, id }); return true; },
        },
    };
    assert.equal(await window.transactionsEditor.refreshParent('parent'), true);
    assert.deepEqual(calls, [{ child: window, id: 'parent' }]);
    window.opener.closed = true;
    assert.equal(await window.transactionsEditor.refreshParent('parent'), false);
});
