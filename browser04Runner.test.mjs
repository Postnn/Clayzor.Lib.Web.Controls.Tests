import assert from 'node:assert/strict';
import { spawn } from 'node:child_process';
import { mkdtemp, readFile, rm, writeFile } from 'node:fs/promises';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { pathToFileURL } from 'node:url';
import { test } from 'node:test';
import { validateCompletionEvidence, validateIsolationSnapshot, validateStopEvidence } from '../../promts/Persons_Clayzor_Migration/evidence/browser04-isolation.mjs';
import { createExternalAbortHandler, createFailureRecorder, fetchJsonBounded, handleStepFailure,
  removeProfileBounded, runCleanupSteps, shouldRemoveProfile, waitForPageTarget, withTimeout } from '../../promts/Persons_Clayzor_Migration/evidence/browser04-lifecycle.mjs';
import { assertPrintOutcome, resolvePrintOutcome } from '../../promts/Persons_Clayzor_Migration/evidence/browser04-print.mjs';

test('empty page targets stop at the target deadline with bounded polls', async () => {
  let now = 0;
  let calls = 0;
  await assert.rejects(waitForPageTarget({
    listTargets: async () => { calls++; return []; },
    timeoutMs: 300,
    intervalMs: 50,
    now: () => now,
    sleep: async milliseconds => { now += milliseconds; }
  }), /Chrome page target timeout/);
  assert.equal(calls, 6);
  assert.equal(now, 300);
});

test('hung target response is bounded and aborts the request', async () => {
  let signal;
  await assert.rejects(fetchJsonBounded('http://127.0.0.1/json/list', {
    timeoutMs: 20,
    fetchImpl: (url, init) => {
      signal = init.signal;
      return new Promise(() => { });
    }
  }), /HTTP timeout/);
  assert.equal(signal.aborted, true);
});

test('hung target JSON body is bounded and aborts the request', async () => {
  let signal;
  await assert.rejects(fetchJsonBounded('http://127.0.0.1/json/list', {
    timeoutMs: 20,
    fetchImpl: (url, init) => {
      signal = init.signal;
      return { ok: true, json: () => new Promise(() => { }) };
    }
  }), /HTTP JSON timeout/);
  assert.equal(signal.aborted, true);
});

test('non-success HTTP and non-array targets fail fast', async () => {
  await assert.rejects(fetchJsonBounded('http://127.0.0.1/json/list', {
    fetchImpl: async () => ({ ok: false, status: 503 })
  }), /HTTP 503/);
  let calls = 0;
  await assert.rejects(waitForPageTarget({
    listTargets: async () => { calls++; return {}; },
    timeoutMs: 100
  }), /not an array/);
  assert.equal(calls, 1);
});

test('cleanup records stop and postflight errors while later measurements run', async () => {
  const calls = [];
  const errors = await runCleanupSteps([
    { name: 'stop', run: () => { calls.push('stop'); throw new Error('STOP_SENTINEL'); } },
    { name: 'postflight', run: () => { calls.push('postflight'); throw new Error('POSTFLIGHT_SENTINEL'); } },
    { name: 'final', run: () => { calls.push('final'); return 'measured'; } }
  ]);
  assert.deepEqual(calls, ['stop', 'postflight', 'final']);
  assert.deepEqual(errors.map(item => item.step), ['stop', 'postflight']);
  assert.match(errors[0].error, /STOP_SENTINEL/);
  assert.match(errors[1].error, /POSTFLIGHT_SENTINEL/);
});

test('hanging cleanup step is bounded and later measurements still run', async () => {
  const calls = [];
  const errors = await runCleanupSteps([
    { name: 'stop', run: () => new Promise(() => { }) },
    { name: 'postflight', run: () => { calls.push('postflight'); } },
    { name: 'final', run: () => { calls.push('final'); } }
  ], { timeoutMs: 20 });
  assert.deepEqual(calls, ['postflight', 'final']);
  assert.deepEqual(errors.map(item => item.step), ['stop']);
  assert.match(errors[0].error, /Cleanup timeout/);
});

test('cleanup timeout aborts the previous step before postflight starts', async () => {
  const events = [];
  const errors = await runCleanupSteps([
    { name: 'seal', run: async signal => {
      for (let index = 0; index < 4; index++) {
        events.push(`seal-${index}`);
        await new Promise(resolve => setTimeout(resolve, 50));
        if (signal.aborted) return;
      }
    } },
    { name: 'postflight', run: () => { events.push('postflight'); } }
  ], { timeoutMs: 20 });
  await new Promise(resolve => setTimeout(resolve, 70));
  assert.deepEqual(events, ['seal-0', 'postflight']);
  assert.deepEqual(errors.map(item => item.step), ['seal']);
});

test('primary failure JSON is readable before a blocked diagnostic finishes', async t => {
  const directory = await mkdtemp(join(tmpdir(), 'browser04-primary-'));
  t.after(() => rm(directory, { recursive: true, force: true }));
  const runId = '11111111-1111-4111-8111-111111111111';
  const recorder = createFailureRecorder({ output: directory, name: 'stub-scenario', runId });
  const primary = new Error('PRIMARY_SENTINEL');
  let evaluateStarted = false;
  let releaseEvaluate;
  const gate = new Promise(resolve => { releaseEvaluate = resolve; });
  const pending = handleStepFailure({
    error: primary, index: 2, step: { assert: 'x' }, steps: [], recorder,
    capture: async () => 'screenshot.png',
    evaluate: async () => { evaluateStarted = true; await gate; return { ok: true }; }
  });
  for (let attempt = 0; attempt < 200 && !evaluateStarted; attempt++)
    await new Promise(resolve => setTimeout(resolve, 5));
  assert.equal(evaluateStarted, true);
  const data = JSON.parse(await readFile(join(directory, 'stub-scenario-failure.json'), 'utf8'));
  assert.equal(data.runId, runId);
  assert.equal(data.scenario, 'stub-scenario');
  assert.equal(data.stage, 'step');
  assert.match(data.error, /PRIMARY_SENTINEL/);
  releaseEvaluate();
  await assert.rejects(pending, error => error === primary);
});

test('external process termination cannot erase an already recorded primary failure', async t => {
  const directory = await mkdtemp(join(tmpdir(), 'browser04-external-'));
  t.after(() => rm(directory, { recursive: true, force: true }));
  const moduleUrl = new URL('../../promts/Persons_Clayzor_Migration/evidence/browser04-lifecycle.mjs', import.meta.url).href;
  const code = `
    import { createFailureRecorder } from ${JSON.stringify(moduleUrl)};
    const recorder = createFailureRecorder({ output: ${JSON.stringify(directory)}, name: 'child',
      runId: '11111111-1111-4111-8111-111111111111' });
    await recorder.record(new Error('PRIMARY_BEFORE_KILL'), 'step');
    console.log('RECORDED');
    setInterval(() => { }, 1000);
  `;
  const child = spawn(process.execPath, ['--input-type=module', '-e', code], { stdio: ['ignore', 'pipe', 'pipe'] });
  let output = '';
  child.stdout.on('data', chunk => { output += chunk; });
  for (let attempt = 0; attempt < 200 && !output.includes('RECORDED'); attempt++)
    await new Promise(resolve => setTimeout(resolve, 25));
  assert.match(output, /RECORDED/);
  child.kill();
  await withTimeout(new Promise(resolve => child.once('exit', resolve)), 5000, 'Child exit timeout');
  const data = JSON.parse(await readFile(join(directory, 'child-failure.json'), 'utf8'));
  assert.equal(data.stage, 'step');
  assert.match(data.error, /PRIMARY_BEFORE_KILL/);
});

test('ignored abort skips dependent cleanup but keeps independent measurements', async () => {
  const events = [];
  const errors = await runCleanupSteps([
    { name: 'chrome-stop', timeoutMs: 20, run: () => new Promise(resolve =>
      setTimeout(() => { events.push('late-chrome-stop'); resolve(); }, 150)) },
    { name: 'profile-cleanup', dependsOn: ['chrome-stop'], run: () => { events.push('profile-cleanup'); } },
    { name: 'postflight', run: () => { events.push('postflight'); } }
  ], { abortGraceMs: 20 });
  await new Promise(resolve => setTimeout(resolve, 180));
  assert.equal(events.includes('profile-cleanup'), false);
  assert.equal(events.includes('postflight'), true);
  assert.deepEqual(errors.map(item => item.step), ['chrome-stop']);
  assert.deepEqual(errors.skipped.map(item => item.step), ['profile-cleanup']);
});

test('profile removal waits for confirmed Chrome stop and EBUSY exhaustion is an error', async () => {
  assert.equal(shouldRemoveProfile({ chromeStopped: false, stopFailure: true }), false);
  assert.equal(shouldRemoveProfile({ chromeStopped: true, stopFailure: false }), true);
  let calls = 0;
  await assert.rejects(removeProfileBounded('/tmp/owned', {
    attempts: 10, delayMs: 1,
    rmImpl: async () => { calls++; throw Object.assign(new Error('busy'), { code: 'EBUSY' }); }
  }), error => error.code === 'EBUSY');
  assert.equal(calls, 10);
});

test('profile removal aborts during EBUSY backoff', async () => {
  const controller = new AbortController();
  let calls = 0;
  const pending = removeProfileBounded('/tmp/owned', {
    signal: controller.signal, delayMs: 5000,
    rmImpl: async () => { calls++; throw Object.assign(new Error('busy'), { code: 'EBUSY' }); }
  });
  setTimeout(() => controller.abort(), 20);
  await assert.rejects(withTimeout(pending, 500, 'Profile abort timeout'), /Cleanup aborted/);
  assert.equal(calls, 1);
});

test('external abort preserves the first primary and exits through the bounded handler', async t => {
  const directory = await mkdtemp(join(tmpdir(), 'browser04-abort-'));
  t.after(() => rm(directory, { recursive: true, force: true }));
  const recorder = createFailureRecorder({ output: directory, name: 'stub', runId: '11111111-1111-4111-8111-111111111111' });
  await recorder.record(new Error('PRIMARY_SENTINEL'), 'step');
  const codes = [];
  const abort = createExternalAbortHandler({ recorder, onExit: code => codes.push(code) });
  await abort('SIGTERM');
  assert.deepEqual(codes, [1]);
  const data = JSON.parse(await readFile(join(directory, 'stub-failure.json'), 'utf8'));
  assert.equal(data.stage, 'step');
  assert.match(data.error, /PRIMARY_SENTINEL/);
});

test('primary evidence write timeout is bounded and does not replace the scenario error', async t => {
  const directory = await mkdtemp(join(tmpdir(), 'browser04-write-timeout-'));
  t.after(() => rm(directory, { recursive: true, force: true }));
  let signal;
  const recorder = createFailureRecorder({ output: directory, name: 'stub', runId: '11111111-1111-4111-8111-111111111111',
    timeoutMs: 20,
    writeFileImpl: (path, content, options) => {
      signal = options.signal;
      return new Promise(() => { });
    } });
  const primary = new Error('PRIMARY_SENTINEL');
  await recorder.record(primary, 'step');
  assert.equal(signal.aborted, true);
  assert.equal(recorder.evidenceErrors.length, 2);
  assert.equal(primary.message, 'PRIMARY_SENTINEL');
});

test('late primary write cannot overwrite a newer finalized failure', async t => {
  const directory = await mkdtemp(join(tmpdir(), 'browser04-late-write-'));
  t.after(() => rm(directory, { recursive: true, force: true }));
  let release;
  let calls = 0;
  const recorder = createFailureRecorder({ output: directory, name: 'stub', runId: '11111111-1111-4111-8111-111111111111',
    timeoutMs: 20,
    writeFileImpl: async (path, content, options) => {
      if (calls++ === 0 && !options.signal.aborted)
        await new Promise(resolve => { release = resolve; });
      await writeFile(path, content);
    } });
  const pending = recorder.record(new Error('PRIMARY_SENTINEL'), 'step');
  await new Promise(resolve => setTimeout(resolve, 50));
  await recorder.finalize({ marker: 'FINAL' });
  release();
  await pending;
  const data = JSON.parse(await readFile(join(directory, 'stub-failure-final.json'), 'utf8'));
  assert.equal(data.marker, 'FINAL');
  const primaryData = JSON.parse(await readFile(join(directory, 'stub-failure.json.fallback.json'), 'utf8'));
  assert.equal(primaryData.marker, undefined);
  assert.match(primaryData.error, /PRIMARY_SENTINEL/);
});

const stageCases = JSON.parse(await readFile(new URL('browser04-stage-cases.json', import.meta.url), 'utf8'));

function stageSnapshot() {
  return {
    isolated: true, requiredTransports: true,
    transport: 'Browser04GuardedConnection(ScriptedConnection)',
    transportTypes: ['Browser04GuardedConnection'], recipientPolicy: 'loopback-only',
    serverSettings: 'in-memory', backgroundOperations: Array.from({ length: 11 }, (_, index) => index),
    backgroundOperationsPending: 0, loggingProviders: ['ConsoleLoggerProvider'],
    openConnections: 0, openConnectionsAtSeal: 0, forcedConnectionCloses: 0,
    connectionAttempts: 2, preferenceLoads: 0, preferenceSaves: 0, postflightCompleted: true,
    unknownCommands: [], blockedTransports: []
  };
}

function stopSnapshot() {
  return {
    profileQueryError: null, taskkillError: null, taskkillExitCode: null,
    ownerValidationErrors: [], descendantStops: [], terminationErrors: [],
    chromeStopped: true, stopFailure: false, chromeExited: true, chromeError: null,
    chromeExitCode: 0, chromeSignal: null, gracefulStopAttempted: true,
    gracefulStopSucceeded: true, gracefulStopError: null, profileChromeProcessIds: []
  };
}

function completionSnapshot() {
  const final = { ...stageSnapshot(), postflightCompleted: true };
  return {
    final,
    observations: Array.from({ length: 40 }, (_, index) => ({
      phase: index < 20 ? 'sealed' : 'completed',
      snapshot: { ...structuredClone(final), postflightCompleted: index >= 20, openConnections: index < 20 ? 2 : 0 }
    })),
    stopEvidence: stopSnapshot(), cleanupSkipped: []
  };
}

test('shared stage matrix has identical runner outcomes', () => {
  for (const item of stageCases.stages) {
    const snapshot = { ...stageSnapshot(), ...item.change };
    if (item.valid) assert.equal(validateIsolationSnapshot(snapshot, item.stage), true, item.name);
    else assert.throws(() => validateIsolationSnapshot(snapshot, item.stage), undefined, item.name);
  }
});

test('shared stop matrix has identical runner outcomes', () => {
  for (const item of stageCases.stop) {
    const snapshot = { ...stopSnapshot(), ...item.change };
    if (item.remove) delete snapshot[item.remove];
    if (item.valid) assert.equal(validateStopEvidence(snapshot), true, item.name);
    else assert.throws(() => validateStopEvidence(snapshot), undefined, item.name);
  }
});

test('shared completion matrix rejects final divergence and mandatory cleanup skips', () => {
  for (const item of stageCases.completion) {
    const snapshot = completionSnapshot();
    Object.assign(snapshot.final, item.finalChange);
    const observation = snapshot.observations[item.observationIndex ?? 39];
    Object.assign(observation.snapshot, item.observationChange);
    if (item.observationPhase) observation.phase = item.observationPhase;
    if (item.shortObservations) snapshot.observations = snapshot.observations.slice(0, 1);
    if (item.cleanupSkipped) snapshot.cleanupSkipped = item.cleanupSkipped;
    if (item.valid) assert.equal(validateCompletionEvidence(snapshot), true, item.name);
    else assert.throws(() => validateCompletionEvidence(snapshot), undefined, item.name);
  }
});

test('print completion requires afterprint from the active B window', () => {
  const before = { frameConnected: true, sourceRootPresent: true, listenerCount: 1,
    frameWindowId: 2, afterprintEventCount: 1 };
  const cleanup = { frameConnected: false, sourceRootPresent: false, listenerCount: 0,
    frameWindowId: 2, afterprintEventCount: 1, parentClassRestored: true };
  const cancelled = resolvePrintOutcome(before, cleanup);
  assert.equal(cancelled.cleanupObserved, true);
  assert.equal(cancelled.afterprintObserved, false);
  assert.equal(cancelled.completed, false);
  assert.equal(cancelled.completionStatus, 'uncertain');
  assert.throws(() => assertPrintOutcome(before, cancelled, true),
    error => error.code === 'BROWSER04_PRINT_COMPLETION_UNKNOWN');
  const completed = resolvePrintOutcome(before, { ...cleanup, afterprintEventCount: 2, afterprintWindowIds: [2] });
  assert.equal(completed.afterprintObserved, true);
  assert.equal(completed.completed, true);
  assert.equal(completed.completionStatus, 'completed');
  assert.doesNotThrow(() => assertPrintOutcome(before, completed, true));
});

test('late afterprint A and an earlier B event cannot complete B', () => {
  const before = { frameConnected: true, sourceRootPresent: true, listenerCount: 1,
    frameWindowId: 2, afterprintEventCount: 1 };
  for (const after of [
    { frameWindowId: 1, afterprintEventCount: 9, afterprintWindowIds: [1] },
    { frameWindowId: 2, afterprintEventCount: 1, afterprintWindowIds: [2] },
    { frameWindowId: 2, afterprintEventCount: 2, afterprintWindowIds: [2, 1] }
  ]) {
    const outcome = resolvePrintOutcome(before, {
      frameConnected: false, sourceRootPresent: false, listenerCount: 0,
      parentClassRestored: true, ...after
    });
    assert.equal(outcome.cleanupObserved, true);
    assert.equal(outcome.afterprintObserved, false);
    assert.equal(outcome.completed, false);
    assert.throws(() => assertPrintOutcome(before, outcome, true),
      error => error.code === 'BROWSER04_PRINT_COMPLETION_UNKNOWN');
  }
});

test('active B remains valid before its afterprint event', () => {
  const before = { frameConnected: true, sourceRootPresent: true, listenerCount: 1,
    frameWindowId: 2, afterprintEventCount: 0 };
  const outcome = resolvePrintOutcome(before, {
    frameConnected: true, sourceRootPresent: true, listenerCount: 1,
    frameWindowId: 2, afterprintEventCount: 0, parentClassRestored: true
  });
  assert.equal(outcome.completionStatus, 'active');
  assert.equal(outcome.completed, false);
  assert.doesNotThrow(() => assertPrintOutcome(before, outcome, true));
});

test('late primary rename cannot overwrite separately finalized failure', async t => {
  const directory = await mkdtemp(join(tmpdir(), 'browser04-late-rename-'));
  t.after(() => rm(directory, { recursive: true, force: true }));
  let release;
  let calls = 0;
  const recorder = createFailureRecorder({ output: directory, name: 'stub', runId: '11111111-1111-4111-8111-111111111111',
    timeoutMs: 20,
    writeFileImpl: async (path, content) => { await writeFile(path, content); },
    renameImpl: async (from, to) => {
      if (calls++ === 0) await new Promise(resolve => { release = resolve; });
      const { rename } = await import('node:fs/promises');
      await rename(from, to);
    } });
  const pending = recorder.record(new Error('PRIMARY_SENTINEL'), 'step');
  for (let attempt = 0; attempt < 200 && !release; attempt++) await new Promise(resolve => setTimeout(resolve, 5));
  assert.equal(typeof release, 'function');
  await recorder.finalize({ marker: 'FINAL', isolation: { final: { isolated: true } } });
  release();
  await pending;
  const finalData = JSON.parse(await readFile(join(directory, 'stub-failure-final.json'), 'utf8'));
  assert.equal(finalData.marker, 'FINAL');
  assert.equal(finalData.isolation.final.isolated, true);
  const primaryData = JSON.parse(await readFile(join(directory, 'stub-failure.json'), 'utf8'));
  assert.equal(primaryData.marker, undefined);
  assert.match(primaryData.error, /PRIMARY_SENTINEL/);
});

test('synthetic SIGTERM waits for the same delayed primary write before exit', async t => {
  const directory = await mkdtemp(join(tmpdir(), 'browser04-sigterm-write-'));
  t.after(() => rm(directory, { recursive: true, force: true }));
  const moduleUrl = new URL('../../promts/Persons_Clayzor_Migration/evidence/browser04-lifecycle.mjs', import.meta.url).href;
  const code = `
    import { writeFile } from 'node:fs/promises';
    import { createFailureRecorder, createExternalAbortHandler } from ${JSON.stringify(moduleUrl)};
    const recorder = createFailureRecorder({ output: ${JSON.stringify(directory)}, name: 'child',
      runId: '11111111-1111-4111-8111-111111111111', timeoutMs: 1000,
      writeFileImpl: async (path, content, options) => {
        console.log('WRITE_STARTED');
        await new Promise(resolve => setTimeout(resolve, 80));
        await writeFile(path, content, options);
        process.emit('SIGTERM');
      } });
    process.once('SIGTERM', createExternalAbortHandler({ recorder }));
    await recorder.record(new Error('PRIMARY_DELAYED'), 'step', { action: 'wait' });
  `;
  const child = spawn(process.execPath, ['--input-type=module', '-e', code], { stdio: ['ignore', 'pipe', 'pipe'] });
  let stderr = '';
  child.stderr.on('data', chunk => { stderr += chunk; });
  const exitCode = await withTimeout(new Promise(resolve => child.once('exit', resolve)), 5000, 'Child exit timeout');
  assert.equal(exitCode, 1);
  const data = JSON.parse(await readFile(join(directory, 'child-failure.json'), 'utf8'));
  assert.equal(data.stage, 'step');
  assert.equal(data.runId, '11111111-1111-4111-8111-111111111111');
  assert.match(data.error, /PRIMARY_DELAYED/);
  assert.match(stderr, /PRIMARY_DELAYED/);
});

test('primary write failure leaves bounded sanitized fallback diagnostics', async t => {
  const directory = await mkdtemp(join(tmpdir(), 'browser04-fallback-'));
  t.after(() => rm(directory, { recursive: true, force: true }));
  const marker = 'R9_ARTIFICIAL_SECRET';
  const url = `http://127.0.0.1:15240/__browser04/isolation?token=${marker}`;
  const errors = [];
  t.mock.method(console, 'error', message => { errors.push(String(message)); });
  let calls = 0;
  const recorder = createFailureRecorder({ output: directory, name: 'stub', runId: '11111111-1111-4111-8111-111111111111',
    sensitiveValues: [marker], timeoutMs: 100,
    writeFileImpl: async (path, content, options) => {
      if (calls++ === 0) throw new Error(`WRITE_FAILED ${url}`);
      await writeFile(path, content, options);
    } });
  await recorder.record(new Error(`HTTP 503: ${url}`), 'preflight');
  const fallback = JSON.parse(await readFile(join(directory, 'stub-failure.json.fallback.json'), 'utf8'));
  const serialized = JSON.stringify({ fallback, errors });
  assert.equal(serialized.includes(marker), false);
  assert.match(fallback.error, /HTTP 503/);
  assert.match(fallback.error, /\/__browser04\/isolation/);
  assert.equal(fallback.error.includes('token='), false);
  assert.equal(recorder.evidenceErrors.some(item => item.includes(marker)), false);
});

test('HTTP errors and timeouts omit query parameters before recording', async () => {
  const marker = 'R9_ARTIFICIAL_SECRET';
  const url = `http://127.0.0.1:15240/__browser04/isolation?token=${marker}`;
  await assert.rejects(fetchJsonBounded(url, {
    fetchImpl: async () => ({ ok: false, status: 503 })
  }), error => !String(error).includes(marker) && String(error).includes('HTTP 503') &&
    String(error).includes('/__browser04/isolation') && !String(error).includes('token='));
  await assert.rejects(fetchJsonBounded(url, {
    timeoutMs: 20, fetchImpl: () => new Promise(() => { })
  }), error => !String(error).includes(marker) && String(error).includes('HTTP timeout') &&
    !String(error).includes('token='));
});

test('hung Local State read blocks profile removal but not independent postflight', async () => {
  const events = [];
  const errors = await runCleanupSteps([
    { name: 'chrome-stop', run: () => { events.push('chrome-stop'); } },
    { name: 'password-cache', timeoutMs: 20, run: () => new Promise(() => { }) },
    { name: 'profile-cleanup', dependsOn: ['chrome-stop', 'password-cache'], run: () => { events.push('profile-cleanup'); } },
    { name: 'postflight', run: () => { events.push('postflight'); } }
  ], { abortGraceMs: 5 });
  await new Promise(resolve => setTimeout(resolve, 40));
  assert.deepEqual(events, ['chrome-stop', 'postflight']);
  assert.deepEqual(errors.map(item => item.step), ['password-cache']);
  assert.deepEqual(errors.skipped, [{ step: 'profile-cleanup', reason: 'dependency:password-cache' }]);
});

async function readInjectedSource() {
  const runner = await readFile(new URL('../../promts/Persons_Clayzor_Migration/evidence/browser04-r10.mjs', import.meta.url), 'utf8');
  const match = runner.match(/Page\.addScriptToEvaluateOnNewDocument', \{ source: (String\.raw)?`([\s\S]*?)` \}\);/);
  assert.ok(match, 'Внедряемый источник не найден');
  return match[1] ? String.raw({ raw: [match[2]] }) : Function(`return \`${match[2]}\``)();
}

test('browser injection source compiles as page JavaScript', async () => {
  const source = await readInjectedSource();
  assert.doesNotThrow(() => new Function(source));
});

test('injected background probe skips transparent wrappers', async () => {
  const source = await readInjectedSource();
  const window = { addEventListener() { }, removeEventListener() { } };
  window.top = window;
  const document = { body: { parentElement: null } };
  const panel = { parentElement: null };
  const wrapper = { parentElement: panel };
  const target = { parentElement: wrapper };
  const getComputedStyle = element => ({
    backgroundColor: element === panel ? 'rgb(12, 34, 56)' : 'rgba(0, 0, 0, 0)'
  });
  new Function('window', 'document', 'getComputedStyle', `${source}; return window;`)(
    window, document, getComputedStyle);
  assert.equal(window.__colorVisible('rgba(0, 0, 0, 0)'), false);
  assert.equal(window.__surroundingBackground(target), 'rgb(12, 34, 56)');
});

test('afterprint recorder is attached with the production listener after document rewrite', async () => {
  const source = await readInjectedSource();
  const nativeListeners = [];
  const window = {
    addEventListener(name, callback) { nativeListeners.push({ name, callback }); },
    removeEventListener() { }
  };
  window.top = window;
  const document = { body: {} };
  new Function('window', 'document', `${source}; return window;`)(window, document);
  let productionCalls = 0;
  const production = () => { productionCalls++; };
  window.addEventListener('afterprint', production);
  assert.equal(nativeListeners.filter(item => item.name === 'afterprint').length, 1);
  const wrapped = nativeListeners[0].callback;
  window.__browser04HoldAfterprintCleanup = true;
  wrapped({ isTrusted: false });
  assert.equal(productionCalls, 0);
  assert.equal(window.__afterprintEvents.length, 1);
  window.__browser04HoldAfterprintCleanup = false;
  assert.equal(window.__browser04ReleaseAfterprint(), true);
  assert.equal(productionCalls, 1);
  assert.equal(window.__afterprintEvents.length, 1);
  wrapped({ isTrusted: false });
  assert.equal(productionCalls, 2);
  assert.equal(window.__afterprintEvents.length, 2);
  assert.equal(window.__browser04AfterprintCount(window.__browser04WindowId), 2);
  assert.equal(window.__afterprintListeners.has(production), true);
});

test('repeated external abort shares one wait and permits finalization', async t => {
  const directory = await mkdtemp(join(tmpdir(), 'browser04-repeated-abort-'));
  t.after(() => rm(directory, { recursive: true, force: true }));
  const moduleUrl = new URL('../../promts/Persons_Clayzor_Migration/evidence/browser04-lifecycle.mjs', import.meta.url).href;
  const code = `
    import { createFailureRecorder, createExternalAbortHandler } from ${JSON.stringify(moduleUrl)};
    const recorder=createFailureRecorder({output:${JSON.stringify(directory)},name:'child',runId:'11111111-1111-4111-8111-111111111111'});
    const abort=createExternalAbortHandler({recorder,onExit:()=>{}});
    process.on('SIGTERM',abort);
    const main=(async()=>{try{await new Promise(resolve=>setTimeout(resolve,150));}
      finally{await recorder.finalize({marker:'FINAL'});console.log('FINAL_WRITTEN');}})();
    const first=process.emit('SIGTERM');
    const second=process.emit('SIGTERM');
    await main;
  `;
  const child = spawn(process.execPath, ['--input-type=module', '-e', code], { stdio: ['ignore', 'pipe', 'pipe'] });
  let output = '';
  child.stdout.on('data', chunk => { output += chunk; });
  const exitCode = await withTimeout(new Promise(resolve => child.once('exit', resolve)), 5000, 'Child exit timeout');
  assert.equal(exitCode, 0);
  assert.match(output, /FINAL_WRITTEN/);
  const finalData = JSON.parse(await readFile(join(directory, 'child-failure-final.json'), 'utf8'));
  assert.equal(finalData.marker, 'FINAL');
});

test('final evidence write failure has its own fallback', async t => {
  const directory = await mkdtemp(join(tmpdir(), 'browser04-final-fallback-'));
  t.after(() => rm(directory, { recursive: true, force: true }));
  let failed = false;
  const recorder = createFailureRecorder({ output: directory, name: 'stub', runId: '11111111-1111-4111-8111-111111111111',
    writeFileImpl: async (path, content, options) => {
      if (!failed && path.includes('stub-failure-final.json.') && !path.endsWith('.fallback.json')) {
        failed = true;
        throw new Error('FINAL_WRITE_SENTINEL');
      }
      await writeFile(path, content, options);
    } });
  await recorder.record(new Error('PRIMARY_SENTINEL'), 'step');
  await recorder.finalize({ marker: 'FINAL', isolation: { final: { isolated: true } } });
  const fallback = JSON.parse(await readFile(join(directory, 'stub-failure-final.json.fallback.json'), 'utf8'));
  assert.equal(fallback.marker, 'FINAL');
  assert.equal(fallback.isolation.final.isolated, true);
});

test('diagnostic sanitizer strips malformed and relative URL queries', async () => {
  const { sanitizeDiagnostic } = await import('../../promts/Persons_Clayzor_Migration/evidence/browser04-lifecycle.mjs');
  for (const value of [
    'failed http://127.0.0.1:99999/__browser04/isolation?token=SECRET&other=1',
    'GET /__browser04/isolation?token=SECRET&other=1 failed'
  ]) {
    const sanitized = sanitizeDiagnostic(value, ['SECRET']);
    assert.equal(sanitized.includes('SECRET'), false);
    assert.equal(sanitized.includes('token='), false);
    assert.equal(sanitized.includes('other=1'), false);
    assert.equal(sanitized.includes('/__browser04/isolation'), true);
  }
});
