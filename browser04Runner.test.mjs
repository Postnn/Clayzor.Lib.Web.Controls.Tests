import assert from 'node:assert/strict';
import { test } from 'node:test';
import { fetchJsonBounded, runCleanupSteps, waitForPageTarget } from '../../promts/Persons_Clayzor_Migration/evidence/browser04-lifecycle.mjs';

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

test('cleanup records stop and postflight errors without replacing the primary error', async () => {
  const primary = new Error('PRIMARY_SENTINEL');
  const calls = [];
  const errors = await runCleanupSteps([
    { name: 'stop', run: () => { calls.push('stop'); throw new Error('STOP_SENTINEL'); } },
    { name: 'postflight', run: () => { calls.push('postflight'); throw new Error('POSTFLIGHT_SENTINEL'); } },
    { name: 'final', run: () => { calls.push('final'); return 'measured'; } }
  ]);
  assert.deepEqual(calls, ['stop', 'postflight', 'final']);
  assert.equal(primary.message, 'PRIMARY_SENTINEL');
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
