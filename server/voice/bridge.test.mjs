// The RCC's C++ voice bridge against the real relay. Not a native-client test.
// usage: node server/voice/bridge.test.mjs <path to voice-bridge-driver.exe>
import assert from 'node:assert/strict';
import http from 'node:http';
import readline from 'node:readline';
import {spawn} from 'node:child_process';
import {randomBytes} from 'node:crypto';
import {startRelay} from './relay.mjs';

const driver = process.argv[2];
assert.ok(driver, 'pass the voice-bridge-driver executable');
const key = randomBytes(32).toString('hex');
const relay = await startRelay({key});

const accounts = new Map([[101, {enabled: true, blocked: []}], [202, {enabled: true, blocked: []}], [303, {enabled: false, blocked: []}]]);
let stateUp = true;
const state = http.createServer(async (request, response) => {
  let body = '';
  for await (const chunk of request) body += chunk;
  if (!stateUp) return response.writeHead(503).end();
  const players = JSON.parse(body).players.map(userId => ({userId, ...accounts.get(userId)}));
  response.writeHead(200, {'Content-Type': 'application/json'}).end(JSON.stringify({players}));
});
await new Promise(resolve => state.listen(0, '127.0.0.1', resolve));

const child = spawn(driver, [`http://127.0.0.1:${relay.port}`, `http://127.0.0.1:${state.address().port}/`],
  {env: {...process.env, RYZON_VOICE_CONTROL_KEY: key}, stdio: ['pipe', 'pipe', 'inherit']});
const lines = readline.createInterface({input: child.stdout})[Symbol.asyncIterator]();
const send = line => child.stdin.write(line + '\n');
const wait = ms => new Promise(resolve => setTimeout(resolve, ms));
const drain = async () => {
  await wait(1200);
  send('drain');
  const events = [];
  for (;;) {
    const {value, done} = await lines.next();
    assert.ok(!done, 'driver exited');
    if (value === 'end') return events;
    if (value.startsWith('event ')) events.push(value.slice(6));
  }
};
const authorized = async id => {
  send(`authorized ${id}`);
  const {value, done} = await lines.next();
  assert.ok(!done, 'driver exited');
  return value === 'authorized true';
};
const status = async id => (await fetch(`http://127.0.0.1:${relay.port}/rooms/job-test/participants/${id}/status`,
  {headers: {Authorization: `Bearer ${key}`}})).status;
const joinEvents = id => ['JoinedVoice', 'UserTurnAuth', 'VoiceChatSubscriptionInitialBatchEmpty'].map(name => `${id} ${name}`);

try {
  send('add c1 101'); send('add c2 202'); send('add c3 303');
  send('position c1 1 2 3');
  send('capability c1');
  assert.deepEqual(await drain(), joinEvents('c1'));
  send('capability c2');
  assert.deepEqual((await drain()).filter(e => e.startsWith('c2 ')), joinEvents('c2'));
  assert.equal(await status('c1'), 200);
  assert.equal(await status('c2'), 200);
  assert.equal(await authorized(101), true);
  assert.equal(await authorized(202), true);
  assert.equal(await authorized(303), false);
  assert.equal(await authorized(999), false);

  send('capability c3');
  assert.deepEqual(await drain(), []);
  assert.equal(await status('c3'), 404, 'an ineligible player joined');

  accounts.get(101).enabled = false; // opt-out during the session
  await wait(3500);
  assert.equal(await status('c1'), 404, 'opt-out did not remove the player');
  assert.equal(await authorized(101), false, 'runtime permission survived opt-out');
  accounts.get(101).enabled = true;
  send('capability c1');
  assert.deepEqual(await drain(), [], 'a revoked join came back without rejoining the game');

  send('remove c2');
  assert.equal(await authorized(202), false, 'runtime permission survived disconnect');
  await wait(800);
  assert.equal(await status('c2'), 404, 'leaving did not remove the player');

  send('add c4 202'); send('capability c4');
  assert.deepEqual(await drain(), joinEvents('c4'));
  stateUp = false; // consent can no longer be checked
  await wait(11000);
  assert.equal(await status('c4'), 404, 'voice stayed open without consent checks');
  assert.equal(await authorized(202), false, 'runtime permission survived state failure');
  console.log('PASS: C++ voice bridge join, eligibility, opt-out revocation, leave and fail-closed checks');
} finally {
  send('quit');
  await new Promise(resolve => child.once('exit', resolve));
  state.close();
  await relay.close();
}
