import assert from 'node:assert/strict';
import {randomBytes} from 'node:crypto';
import {setTimeout as delay} from 'node:timers/promises';
import {startRelay} from './relay.mjs';
import {packUserIds} from './native-room.mjs';

// Real WebRTC/Opus transport with generated tones; never requests a microphone.
const key = randomBytes(32).toString('hex');
const relay = await startRelay({key, executablePath: process.env.RYZON_CHROMIUM_PATH});
const base = `http://127.0.0.1:${relay.port}`;
async function request(method, path, body = {}, expected = 200, authorization = `Bearer ${key}`) {
  const response = await fetch(base + path, {method, headers: {authorization, 'content-type': 'application/json'},
    body: method === 'GET' ? undefined : JSON.stringify(body)});
  const json = await response.json();
  assert.equal(response.status, expected, `${method} ${path}: ${JSON.stringify(json)}`);
  return json;
}
function installClient(configuration) {
  const state = {audio: new AudioContext({sampleRate: 48000})};
  const gather = pc => pc.iceGatheringState === 'complete' ? Promise.resolve() : new Promise((resolve, reject) => {
    const timer = setTimeout(() => reject(new Error('client_ice_timeout')), 10000);
    pc.addEventListener('icegatheringstatechange', () => { if (pc.iceGatheringState === 'complete') {clearTimeout(timer); resolve();} });
  });
  window.testVoice = {
    async publish(frequency) {
      await state.audio.resume();
      const oscillator = state.audio.createOscillator();
      oscillator.frequency.value = frequency;
      const gain = state.audio.createGain();
      gain.gain.value = 0.2;
      const destination = state.audio.createMediaStreamDestination();
      oscillator.connect(gain).connect(destination);
      oscillator.start();
      state.oscillator = oscillator;
      const pc = state.publisher = new RTCPeerConnection(configuration);
      const candidates = [];
      pc.onicecandidate = event => {if (event.candidate) candidates.push(event.candidate.toJSON());};
      pc.addTransceiver(destination.stream.getAudioTracks()[0], {direction: 'sendonly', streams: [destination.stream]});
      await pc.setLocalDescription(await pc.createOffer());
      await gather(pc);
      return {sdp: pc.localDescription.sdp.split('\r\n').filter(line => !line.startsWith('a=candidate:') && line !== 'a=end-of-candidates').join('\r\n'), candidates};
    },
    async acceptPublish(sdp) { await state.publisher.setRemoteDescription({type: 'answer', sdp}); },
    async subscribe(sdp) {
      const pc = state.subscriber = new RTCPeerConnection(configuration);
      pc.ontrack = event => {
        const playback = state.playback = new Audio();
        playback.srcObject = new MediaStream([event.track]);
        playback.volume = 0;
        playback.play().catch(() => {});
        const source = state.audio.createMediaStreamSource(new MediaStream([event.track]));
        const analyser = state.analyser = state.audio.createAnalyser();
        analyser.fftSize = 8192;
        const silent = state.audio.createGain();
        silent.gain.value = 0;
        source.connect(analyser).connect(silent).connect(state.audio.destination);
      };
      await pc.setRemoteDescription({type: 'offer', sdp});
      await pc.setLocalDescription(await pc.createAnswer());
      await gather(pc);
      return pc.localDescription.sdp;
    },
    async sample() {
      const analyser = state.analyser;
      if (!analyser) return {rms: 0, frequency: 0, connected: false};
      const data = new Float32Array(analyser.fftSize);
      analyser.getFloatTimeDomainData(data);
      const spectrum = new Float32Array(analyser.frequencyBinCount);
      analyser.getFloatFrequencyData(spectrum);
      let peak = 1;
      for (let i = 2; i < spectrum.length; ++i) if (spectrum[i] > spectrum[peak]) peak = i;
      const inbound = [...(await state.subscriber.getStats()).values()].filter(s => s.type === 'inbound-rtp' && s.kind === 'audio');
      const outbound = [...(await state.publisher.getStats()).values()].filter(s => s.type === 'outbound-rtp' && s.kind === 'audio');
      return {rms: Math.sqrt(data.reduce((sum, n) => sum + n * n, 0) / data.length),
        frequency: peak * state.audio.sampleRate / analyser.fftSize,
        audioState: state.audio.state,
        audioTime: state.audio.currentTime,
        source: [...(await state.publisher.getStats()).values()].filter(s => s.type === 'media-source').map(s => ({level: s.audioLevel, energy: s.totalAudioEnergy})),
        inbound: inbound.map(s => ({packets: s.packetsReceived, energy: s.totalAudioEnergy})),
        outbound: outbound.map(s => ({packets: s.packetsSent, bytes: s.bytesSent})),
        connected: state.subscriber.connectionState === 'connected'};
    },
    reset(iceServers) {
      state.publisher?.close(); state.subscriber?.close(); state.oscillator?.stop();
      state.playback?.pause();
      if (state.playback) state.playback.srcObject = null;
      state.analyser = null;
      configuration = {iceServers, iceTransportPolicy: 'relay'};
    },
    close() { state.publisher?.close(); state.subscriber?.close(); state.oscillator?.stop(); return state.audio.close(); },
  };
}
async function waitSample(page, predicate, label) {
  let last;
  for (let i = 0; i < 80; ++i) {
    last = await page.evaluate(() => window.testVoice.sample());
    if (predicate(last)) return last;
    await delay(100);
  }
  assert.fail(`${label}: ${JSON.stringify(last)}`);
}
try {
  const ice = {};
  await request('POST', '/rooms/test', {}, 401, 'Bearer wrong-key');
  await request('POST', '/rooms/test');
  await request('POST', '/rooms/other');
  await request('POST', '/rooms/test/participants/denied', {userId: 3, consented: false, authorized: true}, 403);
  for (const [id, userId] of [['a', 1], ['b', 2]]) {
    ice[id] = await request('POST', `/rooms/test/participants/${id}`, {userId, consented: true, authorized: true, muted: false, position: [0, 0, 0]});
  }
  await request('POST', '/rooms/test/participants/duplicate', {userId: 1, consented: true, authorized: true}, 409);
  await request('POST', '/rooms/other/participants/foreign', {userId: 3, consented: true, authorized: true});
  assert.equal((await request('GET', '/rooms/other/participants/foreign/status')).muted, true);
  await request('POST', '/rooms/test/participants/a/subscribe', {publisherIds: ['foreign']}, 400);
  const a = await relay.browser.newPage();
  const b = await relay.browser.newPage();
  await a.evaluate(installClient, {iceServers: ice.a.iceServers, iceTransportPolicy: 'relay'});
  await b.evaluate(installClient, {iceServers: ice.b.iceServers, iceTransportPolicy: 'relay'});
  const events = [];
  const native = async (id, event, args, expected = 200) => {
    const result = await request('POST', `/rooms/test/native/participants/${id}/events`, {event, args}, expected);
    if (result.events) events.push(...result.events);
    return result;
  };
  await native('a', 'VoiceChatClientVoiceCapability', []);
  await native('b', 'VoiceChatClientVoiceCapabilityWithConfig', [0]);
  const session = events.find(e => e.event === 'JoinedVoice').args[2];
  const turnEvent = events.find(e => e.event === 'UserTurnAuth' && e.participantId === 'a');
  assert.deepEqual(turnEvent.args.slice(0, 3), [session, ice.a.iceServers[0].username, ice.a.iceServers[0].credential]);
  assert.deepEqual(turnEvent.args[4], ice.a.iceServers[0].urls);
  await native('a', 'PublishingHandshakeInitiated', ['v=0', 0, 'wrong-session'], 422);
  for (const [id, page, frequency] of [['a', a, 440], ['b', b, 880]]) {
    const offer = await page.evaluate(frequency => window.testVoice.publish(frequency), frequency);
    await native(id, 'RelayCandidatesGathered', [0, JSON.stringify({candidates: offer.candidates}), true, session, '', 0]);
    await native(id, 'PublishingHandshakeInitiated', [offer.sdp, 0, session]);
    const answer = events.find(e => e.event === 'PublishingHandshakeAcked' && e.participantId === id);
    assert.equal(answer.args[1], session);
    await page.evaluate(sdp => window.testVoice.acceptPublish(sdp), answer.args[0]);
  }
  const answered = new Set();
  for (let attempt = 0; attempt < 80; ++attempt) {
    events.push(...(await request('POST', '/rooms/test/native/tick')).events);
    for (const offer of events.filter(e => e.event === 'SubscriptionHandshakeInitiated')) {
      if (answered.has(offer.participantId)) continue;
      const state = JSON.parse(offer.args[1]);
      assert.equal(state.length, 1);
      assert.equal(state[0].feed.tracks[0].mediaType, 'audio');
      assert.ok(offer.args[0].includes(`a=mid:${state[0].feed.tracks[0].mid}`));
      const page = offer.participantId === 'a' ? a : b;
      const sdp = await page.evaluate(sdp => window.testVoice.subscribe(sdp), offer.args[0]);
      await native(offer.participantId, 'SubscriptionHandshakeAcked', [offer.args[4], sdp, packUserIds(state.map(s => s.userId)), session]);
      answered.add(offer.participantId);
    }
    if (events.filter(e => e.event === 'SubscriptionHandshakeCompleted').length === 2) break;
    await delay(100);
  }
  assert.equal(answered.size, 2);
  assert.equal(events.filter(e => e.event === 'PublishingHandshakeCompleted').length, 2);
  assert.equal(events.filter(e => e.event === 'SubscriptionHandshakeCompleted').length, 2);
  const aReceived = await waitSample(a, s => s.connected && s.rms > 0.03 && Math.abs(s.frequency - 880) < 30, 'A receives B tone');
  const bReceived = await waitSample(b, s => s.connected && s.rms > 0.03 && Math.abs(s.frequency - 440) < 30, 'B receives A tone');
  console.log('PASS: real bidirectional WebRTC audio; decoded tones', Math.round(aReceived.frequency), Math.round(bReceived.frequency));
  assert.ok(relay.turnStats().allocations >= 4);
  assert.ok(relay.turnStats().forwardedPackets > 10);
  console.log('PASS: forced TURN relay audio with authenticated allocations');
  console.log('PASS: native capability, TURN-auth, publishing, feed-state and subscription event contracts');
  await native('a', 'PublishStateChange', [1, session]);
  await waitSample(b, s => s.rms < 0.002, 'mute silences A for B');
  await waitSample(a, s => s.rms > 0.03, 'A can still hear B while muted');
  await native('a', 'PublishStateChange', [0, session]);
  await native('a', 'SubscribeStateChange', [1, packUserIds([2]), session]);
  await waitSample(a, s => s.rms < 0.002, 'local mute silences B only for A');
  await waitSample(b, s => s.rms > 0.03, 'local mute leaves A audible to B');
  await native('a', 'SubscribeStateChange', [0, packUserIds([2]), session]);
  await request('PATCH', '/rooms/test/participants/a', {position: [500, 0, 0]});
  await waitSample(a, s => s.rms < 0.002, 'distance silences B for A');
  await waitSample(b, s => s.rms < 0.002, 'distance silences A for B');
  await request('PATCH', '/rooms/test/participants/a', {position: [0, 0, 0], blocked: [2]});
  await waitSample(a, s => s.rms < 0.002, 'blocked B stays silent');
  await waitSample(b, s => s.rms < 0.002, 'blocked A stays silent');
  await request('PATCH', '/rooms/test/participants/a', {blocked: []});
  await waitSample(a, s => s.rms > 0.03, 'audio returns after unblock');
  await waitSample(b, s => s.rms > 0.03, 'audio returns in both directions');
  const reconnectStart = events.length;
  await native('a', 'ClientRetryJoinWithConfig', [0]);
  const reconnectEvents = events.slice(reconnectStart);
  assert.ok(reconnectEvents.some(e => e.event === 'ReJoinedVoice' && e.participantId === 'a'));
  const newTurn = reconnectEvents.find(e => e.event === 'UserTurnAuth' && e.participantId === 'a');
  assert.notEqual(newTurn.args[1], ice.a.iceServers[0].username);
  await a.evaluate(iceServers => window.testVoice.reset(iceServers), [{username: newTurn.args[1], credential: newTurn.args[2], urls: newTurn.args[4]}]);
  const renewedOffer = await a.evaluate(() => window.testVoice.publish(440));
  await native('a', 'RelayCandidatesGathered', [0, JSON.stringify({candidates: renewedOffer.candidates}), true, session, '', 0]);
  await native('a', 'PublishingHandshakeInitiated', [renewedOffer.sdp, 0, session]);
  const renewedAnswer = events.slice(reconnectStart).find(e => e.event === 'PublishingHandshakeAcked' && e.participantId === 'a');
  await a.evaluate(sdp => window.testVoice.acceptPublish(sdp), renewedAnswer.args[0]);
  const reanswered = new Set();
  for (let attempt = 0; attempt < 80; ++attempt) {
    events.push(...(await request('POST', '/rooms/test/native/tick')).events);
    for (const offer of events.slice(reconnectStart).filter(e => e.event === 'SubscriptionHandshakeInitiated')) {
      if (reanswered.has(offer.participantId)) continue;
      const state = JSON.parse(offer.args[1]);
      const page = offer.participantId === 'a' ? a : b;
      const sdp = await page.evaluate(sdp => window.testVoice.subscribe(sdp), offer.args[0]);
      await native(offer.participantId, 'SubscriptionHandshakeAcked', [offer.args[4], sdp, packUserIds(state.map(s => s.userId)), session]);
      reanswered.add(offer.participantId);
    }
    if (events.slice(reconnectStart).filter(e => e.event === 'SubscriptionHandshakeCompleted').length === 2) break;
    await delay(100);
  }
  assert.equal(reanswered.size, 2);
  await waitSample(a, s => s.rms > 0.03 && Math.abs(s.frequency - 880) < 30, 'A receives B after reconnect');
  await waitSample(b, s => s.rms > 0.03 && Math.abs(s.frequency - 440) < 30, 'B receives new A track after reconnect');
  console.log('PASS: native retry/rejoin, fresh TURN credentials and replacement audio routes');
  await request('PATCH', '/rooms/test/participants/a', {consented: false});
  await waitSample(b, s => s.rms < 0.002, 'opt-out silences A');
  await request('GET', '/rooms/test/participants/a/status', {}, 404);
  await request('DELETE', '/rooms/test');
  await request('GET', '/rooms/test/participants/b/status', {}, 404);
  await a.evaluate(() => window.testVoice.close());
  await b.evaluate(() => window.testVoice.close());
  console.log('PASS: authorization, room isolation, default mute, mute, distance gating, block, opt-out and cleanup');
} catch (error) {
  console.error('TURN counters', relay.turnStats());
  throw error;
} finally {
  await relay.close();
}
