import assert from 'node:assert/strict';
import { EventEmitter } from 'node:events';
import { test } from 'node:test';
import { stopOwnedChrome } from '../../promts/Persons_Clayzor_Migration/evidence/browser04-process.mjs';

function processEntry(commandLine, id = 200, creationDate = '20261229110000.000000+180') {
  return { ProcessId: id, Name: 'chrome.exe', CommandLine: commandLine, CreationDate: creationDate };
}

function response(...items) {
  return { items };
}

async function run(responses, options = {}) {
  const browser = { pid: 100, exitCode: 0, signalCode: null };
  const kills = [];
  const queries = [];
  const empty = response();
  const evidence = await stopOwnedChrome({
    browser,
    browserExitPromise: Promise.resolve(options.exit ?? { chromeExited: true, chromeExitCode: 0, chromeSignal: null }),
    profile: options.profile ?? '/tmp/owned',
    gracefulClose: options.close,
    spawnSyncImpl: (name, args) => {
      queries.push({ name, args });
      if (options.query) return options.query;
      return { status: 0, stderr: '', stdout: JSON.stringify(responses.shift() ?? empty) };
    },
    spawnImpl: () => {
      kills.push(200);
      const child = new EventEmitter();
      queueMicrotask(() => child.emit('exit', 0));
      return child;
    },
    ...options.extra
  });
  return { evidence, kills, queries };
}

function assertNoKill(result, stopped) {
  assert.equal(result.evidence.chromeStopped, stopped, JSON.stringify(result.evidence));
  assert.equal(result.evidence.stopFailure, !stopped);
  assert.equal(result.kills.length, 0);
  assert.equal(result.evidence.taskkillExitCode, null);
  assert.equal(result.evidence.descendantStops.length, 0);
}

test('empty process inventory fails without killing any PID', async () => {
  const result = await run([], { query: { status: 0, stderr: '', stdout: '' } });
  assertNoKill(result, false);
  assert.match(result.evidence.profileQueryError, /Пустой ответ/);
});

test('failed inventory fails without killing any PID', async () => {
  const result = await run([], { query: { status: 1, stderr: 'inventory failed', stdout: '' } });
  assertNoKill(result, false);
  assert.match(result.evidence.profileQueryError, /inventory failed/);
});

test('an already exited browser with an empty profile is stopped', async () => {
  const result = await run([response(), response()], { close: async () => { } });
  assertNoKill(result, true);
});

test('graceful DevTools close succeeds without taskkill', async () => {
  const owned = response(processEntry('chrome.exe --user-data-dir=/tmp/owned'));
  const result = await run([owned, response()], { close: async () => { } });
  assertNoKill(result, true);
  assert.equal(result.evidence.gracefulStopAttempted, true);
  assert.equal(result.evidence.gracefulStopSucceeded, true);
});

test('failed graceful close has no forced fallback', async () => {
  const owned = response(processEntry('chrome.exe --user-data-dir=/tmp/owned'));
  const result = await run([owned, owned], { close: async () => { throw new Error('CDP close unavailable'); } });
  assertNoKill(result, false);
  assert.match(result.evidence.gracefulStopError, /CDP close unavailable/);
  assert.match(result.evidence.profileQueryError, /taskkill отключён/);
  assert.match(result.evidence.terminationErrors.join('; '), /taskkill отключён/);
});

test('owned root and descendants remaining after close fail without killing', async () => {
  const owned = response(processEntry('chrome.exe --user-data-dir=/tmp/owned', 100),
    processEntry('chrome.exe --user-data-dir=/tmp/owned', 200));
  const result = await run([owned, owned]);
  assertNoKill(result, false);
  assert.deepEqual(result.evidence.profileChromeProcessIds, [100, 200]);
});

test('stale owned PIDs are diagnosed but never killed', async () => {
  const owned = response(processEntry('chrome.exe --user-data-dir=/tmp/owned', 100),
    processEntry('chrome.exe --user-data-dir=/tmp/owned', 200));
  const result = await run([owned, response()]);
  assertNoKill(result, false);
  assert.deepEqual(result.evidence.stalePidsSkipped, [100, 200]);
});

test('root from another profile is ignored and not killed', async () => {
  const other = response(processEntry('chrome.exe --user-data-dir=/tmp/other', 100));
  const result = await run([other, other], { close: async () => { } });
  assertNoKill(result, true);
});

test('common profile prefix is not ownership', async () => {
  const other = response(processEntry('chrome.exe --user-data-dir=/tmp/owned-other'));
  const result = await run([other, other], { close: async () => { } });
  assertNoKill(result, true);
});

test('profile switch after end of options cannot select a process', async () => {
  const candidate = response(processEntry('chrome.exe -- --user-data-dir=/tmp/owned'));
  const result = await run([candidate, candidate]);
  assertNoKill(result, false);
  assert.match(result.evidence.profileQueryError, /Неоднозначный профиль/);
});

test('dangling duplicate user-data-dir cannot select a process', async () => {
  const candidate = response(processEntry('chrome.exe --user-data-dir=/tmp/owned --user-data-dir'));
  const result = await run([candidate, candidate]);
  assertNoKill(result, false);
  assert.match(result.evidence.profileQueryError, /Неоднозначный профиль/);
});

test('repeated and empty user-data-dir arguments fail closed', async () => {
  for (const commandLine of [
    'chrome.exe --user-data-dir=/tmp/owned --user-data-dir=/tmp/owned',
    'chrome.exe --user-data-dir= --note=/tmp/owned',
    'chrome.exe --user-data-dir "" --note=/tmp/owned'
  ]) {
    const candidate = response(processEntry(commandLine));
    const result = await run([candidate, candidate]);
    assertNoKill(result, false);
    assert.match(result.evidence.profileQueryError, /Неоднозначный профиль/);
  }
});

test('profile text in another argument is not ownership', async () => {
  const candidate = response(processEntry('chrome.exe --note=/tmp/owned'));
  const result = await run([candidate, candidate]);
  assertNoKill(result, false);
  assert.match(result.evidence.profileQueryError, /Неоднозначный профиль/);
});

test('same PID and profile with a new creation time is never killed', async () => {
  const original = response(processEntry('chrome.exe --user-data-dir=/tmp/owned', 200, '20261229110000.000000+180'));
  const reassigned = response(processEntry('chrome.exe --user-data-dir=/tmp/owned', 200, '20261229120000.000000+180'));
  assert.notDeepEqual(original.items[0].CreationDate, reassigned.items[0].CreationDate);
  const result = await run([original, reassigned]);
  assertNoKill(result, false);
  assert.match(result.evidence.profileQueryError, /конкретному запуску/);
});

test('reassigned PID with a different profile is not killed', async () => {
  const owned = response(processEntry('chrome.exe --user-data-dir=/tmp/owned'));
  const other = response(processEntry('chrome.exe --user-data-dir=/tmp/other'));
  const result = await run([owned, other]);
  assertNoKill(result, false);
});

test('Chromium single-dash and slash profile switches cannot be missed', async () => {
  for (const commandLine of [
    'chrome.exe -user-data-dir="C:/Temp/Owned Profile"',
    'chrome.exe /user-data-dir="C:/Temp/Owned Profile"'
  ]) {
    const owned = response(processEntry(commandLine));
    const result = await run([owned, owned], { profile: 'C:\\Temp\\Owned Profile', close: async () => { } });
    assertNoKill(result, false);
    assert.deepEqual(result.evidence.profileChromeProcessIds, [200]);
  }
});

test('quoted profile path with spaces and case normalization succeeds', async () => {
  const owned = response(processEntry('"C:\\Program Files\\chrome.exe" --user-data-dir="c:/temp/owned profile/"'));
  const result = await run([owned, response()], { profile: 'C:\\Temp\\Owned Profile', close: async () => { } });
  assertNoKill(result, true);
  assert.equal(result.queries[0].args[1].includes('.Contains'), false);
});

test('nonzero Chrome exit codes and signals fail through browserExitPromise', async () => {
  for (const chromeExitCode of [255, 128]) {
    const result = await run([response(), response()], {
      close: async () => { },
      exit: { chromeExited: true, chromeExitCode, chromeSignal: null, chromeError: null }
    });
    assertNoKill(result, false);
    assert.equal(result.evidence.chromeExitCode, chromeExitCode);
  }
  const signaled = await run([response(), response()], {
    close: async () => { },
    exit: { chromeExited: true, chromeExitCode: null, chromeSignal: 'SIGTERM', chromeError: null }
  });
  assertNoKill(signaled, false);
  assert.equal(signaled.evidence.chromeSignal, 'SIGTERM');
});

test('browser exit error remains a failure with an empty inventory', async () => {
  const result = await run([response(), response()], {
    exit: { chromeExited: true, chromeExitCode: null, chromeSignal: null, chromeError: 'spawn failure' }
  });
  assertNoKill(result, false);
  assert.equal(result.evidence.chromeError, 'spawn failure');
  assert.equal(result.evidence.terminationErrors.some(error => error.includes('Chrome exit null')), false);
});

test('Chrome exit 255 is a failure even with two empty inventories', async () => {
  const result = await run([response(), response()], {
    close: async () => { },
    exit: { chromeExited: true, chromeExitCode: 255, chromeSignal: null, chromeError: null }
  });
  assertNoKill(result, false);
  assert.equal(result.evidence.chromeExited, true);
  assert.equal(result.evidence.chromeExitCode, 255);
});

test('Browser.close exception is a failure even with exit 0 and empty inventories', async () => {
  const result = await run([response(), response()], {
    close: async () => { throw new Error('close failed'); },
    exit: { chromeExited: true, chromeExitCode: 0, chromeSignal: null, chromeError: null }
  });
  assertNoKill(result, false);
  assert.equal(result.evidence.chromeExited, true);
  assert.match(result.evidence.gracefulStopError, /close failed/);
});
