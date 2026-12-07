import assert from 'node:assert/strict';
import dgram from 'node:dgram';
import {randomBytes} from 'node:crypto';
import {startTurn} from './turn.mjs';

const turn = await startTurn();
const client = dgram.createSocket('udp4');
await new Promise(resolve => client.bind(0, '127.0.0.1', resolve));
function header(type, length = 0) {
  const bytes = Buffer.alloc(20);
  bytes.writeUInt16BE(type); bytes.writeUInt16BE(length, 2);
  bytes.writeUInt32BE(0x2112a442, 4); randomBytes(12).copy(bytes, 8);
  return bytes;
}
async function exchange(bytes, expectReply) {
  return new Promise((resolve, reject) => {
    const received = response => {clearTimeout(timer); resolve(response);};
    const timer = setTimeout(() => {client.off('message', received); expectReply ? reject(new Error('TURN response timeout')) : resolve(null);}, 200);
    client.once('message', received);
    client.send(bytes, turn.port, '127.0.0.1');
  });
}
try {
  const request = header(3);
  const challenge = await exchange(request, true);
  assert.equal(challenge.readUInt16BE(), 0x113);
  assert.equal(challenge.readUInt16BE(20), 9);
  assert.equal(challenge[26] * 100 + challenge[27], 401);
  assert.deepEqual(challenge.subarray(8, 20), request.subarray(8, 20));
  assert.equal(turn.stats().activeAllocations, 0);
  const binding = await exchange(header(1), true);
  assert.equal(binding.readUInt16BE(), 0x101);
  assert.equal(binding.readUInt16BE(20), 0x20);
  assert.equal(await exchange(header(3, 4), false), null);
  const badFingerprint = Buffer.concat([header(1, 8), Buffer.from('8028000400000000', 'hex')]);
  assert.equal(await exchange(badFingerprint, false), null);
  assert.equal(await exchange(header(0x16), false), null);
  assert.equal(turn.stats().activeAllocations, 0);
  const credential = turn.issueCredentials();
  turn.revoke(credential.username);
  assert.throws(() => turn.renew(credential.username), /expired/);
  assert.throws(() => turn.allowPeer('not-an-ip', 7), /invalid_media_peer/);
  console.log('PASS: TURN challenge, transaction binding, malformed lengths, fingerprints, unauthenticated data and credential revocation');
} finally {
  client.close();
  await turn.close();
}
