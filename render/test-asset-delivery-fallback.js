'use strict';
const assert = require('node:assert/strict');
const zlib = require('node:zlib');
const { get, MAX_ASSET } = require('./src/assetDeliveryFallback');
(async () => {
  const bytes = Buffer.from('version 2.00\nmesh fixture');
  const calls = [];
  const fetchImpl = async (url, options) => {
    calls.push({ url, options });
    return calls.length === 1
      ? new Response(null, { status: 302, headers: { location: 'https://t0.rbxcdn.com/fixture' } })
      : new Response(zlib.gzipSync(bytes));
  };
  assert.deepEqual(await get(123, { fetchImpl }), bytes);
  assert.equal(calls.length, 2);
  for (const { options } of calls) {
    assert.equal(options.credentials, 'omit');
    assert.equal(options.redirect, 'manual');
    assert.equal(options.headers.Cookie, undefined);
    assert.equal(options.headers.Authorization, undefined);
  }
  for (const response of [
    new Response('no', { status: 403 }),
    new Response('<html>challenge</html>'),
    new Response(JSON.stringify({ errors: [{ message: 'missing' }] })),
    new Response('large', { headers: { 'content-length': String(MAX_ASSET + 1) } }),
    new Response(null, { status: 302, headers: { location: 'https://untrusted.example/asset' } }),
    new Response(null, { status: 302, headers: { location: 'http://t0.rbxcdn.com/asset' } }),
  ]) await assert.rejects(get(123, { fetchImpl: async () => response }));
  await assert.rejects(get(123, { base: '' }));
  await assert.rejects(get('../cookie'));
  console.log('Asset fallback: redirect, credential isolation, gzip, error pages, limits and configuration passed.');
})().catch(error => { console.error(error); process.exitCode = 1; });
