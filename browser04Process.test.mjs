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
  return { items: entries.map(id => ({ ProcessId: id, Name: 'chrome.exe', CommandLine: `chrome.exe --user-data-dir=/tmp/owned-${id}` })) };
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
