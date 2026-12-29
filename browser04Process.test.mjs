import assert from 'node:assert/strict';
import { EventEmitter } from 'node:events';
import { test } from 'node:test';
import { stopOwnedChrome } from '../../promts/Persons_Clayzor_Migration/evidence/browser04-process.mjs';

function fixture(entries, exitCode = 0) {
  const kills = [];
  const inventory = [...entries];
  const browser = { pid: 100, exitCode: null, signalCode: null };
  const spawnSyncImpl = () => {
    const current = inventory.length ? inventory.shift() : [];
    return { status: 0, stderr: '', stdout: JSON.stringify(current) };
  };
  let resolveExit;
  const browserExitPromise = new Promise(resolve => { resolveExit = resolve; });
  const spawnImpl = (name, args) => {
    const child = new EventEmitter();
    const id = Number(args[1]);
    kills.push(id);
    queueMicrotask(() => {
      if (id === 100) {
        browser.exitCode = exitCode;
        resolveExit({ chromeExited: true, chromeExitCode: browser.exitCode, chromeSignal: null });
      }
      child.emit('exit', 0);
    });
    return child;
  };
  return { browser, browserExitPromise, spawnImpl, spawnSyncImpl, kills };
}

function response(entries) {
  return { items: entries.map(id => ({ ProcessId: id, Name: 'chrome.exe', CommandLine: 'chrome.exe --user-data-dir=/tmp/owned' })) };
}

test('empty process inventory fails without killing any PID', async () => {
  const browser = { pid: 100, exitCode: null, signalCode: null };
  const kills = [];
  const evidence = await stopOwnedChrome({ browser, browserExitPromise: Promise.resolve(null), profile: '/tmp/owned',
    spawnSyncImpl: () => ({ status: 0, stderr: '', stdout: '' }),
    spawnImpl: () => { kills.push(100); return new EventEmitter(); } });
  assert.equal(evidence.chromeStopped, false);
  assert.equal(evidence.stopFailure, true);
  assert.match(evidence.profileQueryError, /Пустой ответ/);
  assert.equal(kills.length, 0);
});

test('stale descendant PID is skipped after ownership recheck', async () => {
  const browser = { pid: 100, exitCode: 0, signalCode: null };
  const kills = [];
  const responses = [response([100, 200]), response([200]), response([]), response([])];
  const spawnSyncImpl = () => ({ status: 0, stderr: '', stdout: JSON.stringify(responses.shift() ?? { items: [] }) });
  const evidence = await stopOwnedChrome({ browser, browserExitPromise: Promise.resolve({ chromeExited: true, chromeExitCode: 0 }),
    profile: '/tmp/owned', spawnSyncImpl,
    spawnImpl: () => { kills.push(1); return new EventEmitter(); } });
  assert.equal(evidence.chromeStopped, true, JSON.stringify(evidence));
  assert.deepEqual(evidence.stalePidsSkipped, [200]);
  assert.equal(kills.length, 0);
});

test('graceful DevTools close avoids racy taskkill of exiting descendants', async () => {
  const browser = { pid: 100, exitCode: 0, signalCode: null };
  const kills = [];
  const inventory = [response([100, 200]), { items: [] }, { items: [] }];
  let resolveExit;
  const browserExitPromise = new Promise(resolve => { resolveExit = resolve; });
  const evidence = await stopOwnedChrome({ browser, browserExitPromise, profile: '/tmp/owned',
    gracefulClose: async () => {
      inventory.length = 0;
      inventory.push({ items: [] });
      browser.exitCode = 0;
      resolveExit({ chromeExited: true, chromeExitCode: 0, chromeSignal: null });
    },
    spawnSyncImpl: () => ({ status: 0, stderr: '', stdout: JSON.stringify(inventory.shift() ?? { items: [] }) }),
    spawnImpl: () => { kills.push(1); return new EventEmitter(); } });
  assert.equal(evidence.chromeStopped, true, JSON.stringify(evidence));
  assert.equal(evidence.gracefulStopAttempted, true);
  assert.equal(evidence.gracefulStopSucceeded, true);
  assert.equal(evidence.gracefulStopError, null);
  assert.deepEqual(evidence.descendantStops, []);
  assert.deepEqual(kills, []);
});

test('failed graceful close is recorded and guarded taskkill remains the fallback', async () => {
  const f = fixture([response([100]), response([]), response([])]);
  const evidence = await stopOwnedChrome({ ...f, profile: '/tmp/owned',
    gracefulClose: async () => { throw new Error('CDP close unavailable'); } });
  assert.equal(evidence.chromeStopped, true, JSON.stringify(evidence));
  assert.equal(evidence.gracefulStopAttempted, true);
  assert.equal(evidence.gracefulStopSucceeded, false);
  assert.match(evidence.gracefulStopError, /CDP close unavailable/);
  assert.deepEqual(f.kills, [100]);
});

test('owned root and descendants stop only after profile validation', async () => {
  const f = fixture([response([100, 200]), response([200]), response([200]), response([])]);
  const evidence = await stopOwnedChrome({ ...f, profile: '/tmp/owned' });
  assert.equal(evidence.chromeStopped, true, JSON.stringify(evidence));
  assert.equal(evidence.stopFailure, false);
  assert.deepEqual(f.kills, [100, 200]);
});

test('root from another profile is not killed', async () => {
  const browser = { pid: 100, exitCode: null, signalCode: null };
  const kills = [];
  const other = { items: [{ ProcessId: 100, Name: 'chrome.exe', CommandLine: 'chrome.exe --user-data-dir=/tmp/other' }] };
  const evidence = await stopOwnedChrome({ browser, browserExitPromise: Promise.resolve(null), profile: '/tmp/owned',
    spawnSyncImpl: () => ({ status: 0, stderr: '', stdout: JSON.stringify(other) }),
    spawnImpl: () => { kills.push(100); return new EventEmitter(); } });
  assert.equal(evidence.chromeStopped, false);
  assert.equal(evidence.stopFailure, true);
  assert.equal(kills.length, 0);
});

test('common profile prefix is not ownership and 255 is not success', async () => {
  const browser = { pid: 100, exitCode: 0, signalCode: null };
  const kills = [];
  const other = { items: [{ ProcessId: 200, Name: 'chrome.exe', CommandLine: 'chrome.exe --user-data-dir=/tmp/owned-other' }] };
  const responses = [other, other, other, { items: [] }];
  const spawnSyncImpl = () => ({ status: 0, stderr: '', stdout: JSON.stringify(responses.shift() ?? { items: [] }) });
  const spawnImpl = () => {
    kills.push(200);
    const child = new EventEmitter();
    queueMicrotask(() => child.emit('exit', 255));
    return child;
  };
  const evidence = await stopOwnedChrome({ browser, browserExitPromise: Promise.resolve({ chromeExited: true, chromeExitCode: 0 }),
    profile: '/tmp/owned', spawnSyncImpl, spawnImpl });
  assert.equal(evidence.chromeStopped, false, JSON.stringify(evidence));
  assert.equal(evidence.stopFailure, true);
  assert.equal(kills.length, 0);
});

test('owned descendant exit 255 remains a failure when final inventory is empty', async () => {
  const browser = { pid: 100, exitCode: 0, signalCode: null };
  const owned = { items: [{ ProcessId: 200, Name: 'chrome.exe', CommandLine: 'chrome.exe --user-data-dir=/tmp/owned' }] };
  const responses = [owned, owned, owned, { items: [] }];
  const spawnSyncImpl = () => ({ status: 0, stderr: '', stdout: JSON.stringify(responses.shift() ?? { items: [] }) });
  const spawnImpl = () => {
    const child = new EventEmitter();
    queueMicrotask(() => child.emit('exit', 255));
    return child;
  };
  const evidence = await stopOwnedChrome({ browser, browserExitPromise: Promise.resolve({ chromeExited: true, chromeExitCode: 0 }),
    profile: '/tmp/owned', spawnSyncImpl, spawnImpl });
  assert.equal(evidence.stopFailure, true, JSON.stringify(evidence));
});

test('nonzero root taskkill is a failure even when the root exits', async () => {
  const browser = { pid: 100, exitCode: null, signalCode: null };
  const child = new EventEmitter();
  let resolveExit;
  const browserExitPromise = new Promise(resolve => { resolveExit = resolve; });
  const spawnImpl = () => {
    queueMicrotask(() => {
      browser.exitCode = 0;
      resolveExit({ chromeExited: true, chromeExitCode: 0 });
      child.emit('exit', 1);
    });
    return child;
  };
  const evidence = await stopOwnedChrome({ browser, browserExitPromise,
    profile: '/tmp/owned', spawnImpl,
    spawnSyncImpl: () => ({ status: 0, stderr: '', stdout: JSON.stringify(response([100])) }) });
  assert.equal(evidence.stopFailure, true);
});

test('quoted profile path with spaces is matched exactly', async () => {
  const browser = { pid: 100, exitCode: 0, signalCode: null };
  const owned = { items: [{ ProcessId: 200, Name: 'chrome.exe',
    CommandLine: '"C:\\Program Files\\chrome.exe" --user-data-dir="C:\\Temp\\Owned Profile"' }] };
  const responses = [owned, owned, owned, { items: [] }];
  const spawnSyncImpl = () => ({ status: 0, stderr: '', stdout: JSON.stringify(responses.shift() ?? { items: [] }) });
  const spawnImpl = () => {
    const child = new EventEmitter();
    queueMicrotask(() => child.emit('exit', 0));
    return child;
  };
  const evidence = await stopOwnedChrome({ browser, browserExitPromise: Promise.resolve({ chromeExited: true, chromeExitCode: 0 }),
    profile: 'C:\\Temp\\Owned Profile', spawnSyncImpl, spawnImpl });
  assert.equal(evidence.chromeStopped, true, JSON.stringify(evidence));
  assert.equal(evidence.stopFailure, false);
});

test('ambiguous user-data-dir argument fails closed', async () => {
  const browser = { pid: 100, exitCode: 0, signalCode: null };
  const kills = [];
  const ambiguous = { items: [{ ProcessId: 200, Name: 'chrome.exe',
    CommandLine: 'chrome.exe --user-data-dir=/tmp/owned --user-data-dir=/tmp/owned' }] };
  const evidence = await stopOwnedChrome({ browser, browserExitPromise: Promise.resolve(null), profile: '/tmp/owned',
    spawnSyncImpl: () => ({ status: 0, stderr: '', stdout: JSON.stringify(ambiguous) }),
    spawnImpl: () => { kills.push(200); return new EventEmitter(); } });
  assert.equal(evidence.chromeStopped, false);
  assert.equal(evidence.stopFailure, true);
  assert.equal(kills.length, 0);
});

test('reassigned PID with a different profile is not killed', async () => {
  const browser = { pid: 100, exitCode: 0, signalCode: null };
  const kills = [];
  const owned = { items: [{ ProcessId: 200, Name: 'chrome.exe', CommandLine: 'chrome.exe --user-data-dir=/tmp/owned' }] };
  const other = { items: [{ ProcessId: 200, Name: 'chrome.exe', CommandLine: 'chrome.exe --user-data-dir=/tmp/other' }] };
  const responses = [owned, other, other];
  const spawnSyncImpl = () => ({ status: 0, stderr: '', stdout: JSON.stringify(responses.shift() ?? other) });
  const evidence = await stopOwnedChrome({ browser, browserExitPromise: Promise.resolve({ chromeExited: true, chromeExitCode: 0 }),
    profile: '/tmp/owned', spawnSyncImpl, spawnImpl: () => { kills.push(200); return new EventEmitter(); } });
  assert.equal(evidence.stopFailure, true);
  assert.equal(kills.length, 0);
});

test('exit 128 means the owned process disappeared', async () => {
  const browser = { pid: 100, exitCode: 0, signalCode: null };
  const owned = { items: [{ ProcessId: 200, Name: 'chrome.exe', CommandLine: 'chrome.exe --user-data-dir=/tmp/owned' }] };
  const responses = [owned, owned, owned, { items: [] }];
  const spawnSyncImpl = () => ({ status: 0, stderr: '', stdout: JSON.stringify(responses.shift() ?? { items: [] }) });
  const spawnImpl = () => {
    const child = new EventEmitter();
    queueMicrotask(() => child.emit('exit', 128));
    return child;
  };
  const evidence = await stopOwnedChrome({ browser, browserExitPromise: Promise.resolve({ chromeExited: true, chromeExitCode: 0 }),
    profile: '/tmp/owned', spawnSyncImpl, spawnImpl });
  assert.equal(evidence.chromeStopped, true, JSON.stringify(evidence));
  assert.equal(evidence.stopFailure, false);
});
