import assert from 'node:assert/strict';
import { spawn } from 'node:child_process';
import { mkdtemp, readFile, rm, writeFile } from 'node:fs/promises';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { pathToFileURL } from 'node:url';
import { test } from 'node:test';
import { createExternalAbortHandler, createFailureRecorder, fetchJsonBounded, handleStepFailure,
  removeProfileBounded, runCleanupSteps, shouldRemoveProfile, waitForPageTarget, withTimeout } from '../../promts/Persons_Clayzor_Migration/evidence/browser04-lifecycle.mjs';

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
  assert.equal(recorder.evidenceErrors.length, 1);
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
  const data = JSON.parse(await readFile(join(directory, 'stub-failure.json'), 'utf8'));
  assert.equal(data.marker, 'FINAL');
});
