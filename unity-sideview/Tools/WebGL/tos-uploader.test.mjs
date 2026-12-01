import assert from 'node:assert/strict';
import test from 'node:test';
import {metadataForWebGLFile} from './tos-uploader.mjs';

test('metadataForWebGLFile assigns exact Content-Encoding, Content-Type, and Cache-Control headers', () => {
  const wasmBr = metadataForWebGLFile('Build/abc123.wasm.br');
  assert.equal(wasmBr.contentType, 'application/wasm');
  assert.equal(wasmBr.contentEncoding, 'br');
  assert.match(wasmBr.cacheControl, /immutable/);

  const jsBr = metadataForWebGLFile('Build/abc123.framework.js.br');
  assert.equal(jsBr.contentType, 'application/javascript; charset=utf-8');
  assert.equal(jsBr.contentEncoding, 'br');
  assert.match(jsBr.cacheControl, /immutable/);

  const dataBr = metadataForWebGLFile('Build/abc123.data.br');
  assert.equal(dataBr.contentType, 'application/octet-stream');
  assert.equal(dataBr.contentEncoding, 'br');
  assert.match(dataBr.cacheControl, /immutable/);

  const catalog = metadataForWebGLFile('ServerData/WebGL/catalog_1.json');
  assert.equal(catalog.contentType, 'application/json; charset=utf-8');
  assert.equal(catalog.contentEncoding, undefined);
  assert.equal(catalog.cacheControl, 'no-cache');

  const mp4 = metadataForWebGLFile('Videos/intro.mp4');
  assert.equal(mp4.contentType, 'video/mp4');
});
