mergeInto(LibraryManager.library, {
  SeabreezeWebGL_GetPageOrigin: function () {
    var value = (typeof window !== 'undefined' && window.location && window.location.origin) ? window.location.origin : '';
    var size = lengthBytesUTF8(value) + 1;
    var ptr = _malloc(size);
    stringToUTF8(value, ptr, size);
    return ptr;
  },

  SeabreezeWebGL_GetBasePath: function () {
    var path = (typeof window !== 'undefined' && window.location && window.location.pathname) ? window.location.pathname : '/';
    if (path.endsWith('/index.html')) {
      path = path.slice(0, -'/index.html'.length);
    } else if (path.endsWith('/')) {
      path = path.slice(0, -1);
    } else {
      var slash = path.lastIndexOf('/');
      path = slash > 0 ? path.slice(0, slash) : '';
    }
    var size = lengthBytesUTF8(path) + 1;
    var ptr = _malloc(size);
    stringToUTF8(path, ptr, size);
    return ptr;
  },

  SeabreezeWebGL_GetConfigValue: function (keyPtr) {
    var key = UTF8ToString(keyPtr);
    var cfg = (typeof window !== 'undefined' && window.__PROJECT_Z_CONFIG__) ? window.__PROJECT_Z_CONFIG__ : null;
    var value = (cfg && typeof cfg[key] === 'string') ? cfg[key] : '';
    var size = lengthBytesUTF8(value) + 1;
    var ptr = _malloc(size);
    stringToUTF8(value, ptr, size);
    return ptr;
  },

  SeabreezeWebGL_SyncFS: function () {
    try {
      if (typeof FS === 'undefined' || typeof FS.syncfs !== 'function') return;
      if (window.__seabreezeSyncing) {
        window.__seabreezeSyncPending = true;
        return;
      }
      var runSync = function () {
        window.__seabreezeSyncing = true;
        window.__seabreezeSyncPending = false;
        FS.syncfs(false, function (err) {
          window.__seabreezeSyncing = false;
          if (err && typeof console !== 'undefined') console.warn('[SeabreezeWebGL] IDBFS sync error:', err);
          if (window.__seabreezeSyncPending) runSync();
        });
      };
      runSync();
    } catch (e) {
      if (typeof console !== 'undefined') console.warn('[SeabreezeWebGL] IDBFS sync exception:', e);
    }
  },

  SeabreezeWebGL_CreateBlobUrl: function (dataPtr, length, mimePtr) {
    var mime = UTF8ToString(mimePtr) || 'application/octet-stream';
    var copy = new Uint8Array(HEAPU8.buffer, dataPtr, length).slice();
    var url = URL.createObjectURL(new Blob([copy], { type: mime }));
    var size = lengthBytesUTF8(url) + 1;
    var ptr = _malloc(size);
    stringToUTF8(url, ptr, size);
    return ptr;
  },

  SeabreezeWebGL_RevokeBlobUrl: function (urlPtr) {
    try {
      var url = UTF8ToString(urlPtr);
      if (url) URL.revokeObjectURL(url);
    } catch (e) {}
  },

  SeabreezeWebGL_StreamOpen: function (idPtr, urlPtr, methodPtr, headersJsonPtr, bodyPtr, goNamePtr) {
    var id = UTF8ToString(idPtr);
    var url = UTF8ToString(urlPtr);
    var method = UTF8ToString(methodPtr) || 'GET';
    var headersJson = UTF8ToString(headersJsonPtr);
    var bodyText = UTF8ToString(bodyPtr);
    var goName = UTF8ToString(goNamePtr);

    var streams = window.__seabreezeStreams || (window.__seabreezeStreams = new Map());
    var controller = new AbortController();
    streams.set(id, controller);

    var emit = function (payload) {
      try {
        SendMessage(goName, 'OnWebGLStreamEvent', JSON.stringify(payload));
      } catch (e) {}
    };

    var headers = {};
    if (headersJson) {
      try {
        var parsed = JSON.parse(headersJson);
        if (parsed && typeof parsed === 'object') headers = parsed;
      } catch (e) {}
    }

    var opts = {
      method: method,
      headers: headers,
      credentials: 'same-origin',
      cache: 'no-store',
      signal: controller.signal
    };
    if (method !== 'GET' && method !== 'HEAD' && bodyText) {
      opts.body = bodyText;
    }

    fetch(url, opts)
      .then(function (response) {
        var contentType = response.headers.get('content-type') || '';
        emit({ id: id, kind: 'open', status: response.status, contentType: contentType, data: '' });
        if (!response.ok || !response.body) {
          return response.text().then(function (errText) {
            emit({ id: id, kind: 'error', status: response.status, contentType: contentType, data: errText || ('http_' + response.status) });
          });
        }
        var reader = response.body.getReader();
        var decoder = new TextDecoder('utf-8');
        var buffer = '';

        function pump() {
          return reader.read().then(function (step) {
            if (step.done) {
              buffer += decoder.decode();
              if (buffer.length > 0) {
                emit({ id: id, kind: 'line', status: response.status, contentType: contentType, data: buffer.replace(/\r$/, '') });
              }
              emit({ id: id, kind: 'end', status: response.status, contentType: contentType, data: '' });
              return;
            }
            buffer += decoder.decode(step.value, { stream: true });
            var nl;
            while ((nl = buffer.indexOf('\n')) >= 0) {
              var line = buffer.slice(0, nl).replace(/\r$/, '');
              buffer = buffer.slice(nl + 1);
              emit({ id: id, kind: 'line', status: response.status, contentType: contentType, data: line });
            }
            return pump();
          });
        }
        return pump();
      })
      .catch(function (err) {
        if (err && err.name === 'AbortError') {
          emit({ id: id, kind: 'aborted', status: 0, contentType: '', data: 'aborted' });
        } else {
          emit({ id: id, kind: 'error', status: 0, contentType: '', data: (err && err.message) ? err.message : 'fetch_failed' });
        }
      })
      .finally(function () {
        if (streams.get(id) === controller) streams.delete(id);
      });
  },

  SeabreezeWebGL_StreamAbort: function (idPtr) {
    var id = UTF8ToString(idPtr);
    var streams = window.__seabreezeStreams;
    if (!streams) return;
    var controller = streams.get(id);
    if (controller) {
      streams.delete(id);
      try { controller.abort(); } catch (e) {}
    }
  },

  SeabreezeWebGL_PcmOpen: function (sampleRate) {
    try {
      var pcm = window.__seabreezePcm;
      if (!pcm) {
        pcm = window.__seabreezePcm = {
          nextId: 1,
          streams: new Map(),
          getCtx: function () {
            var Ctx = window.AudioContext || window.webkitAudioContext;
            if (!Ctx) return null;
            var ctx = window.__seabreezeAudioCtx;
            if (!ctx || ctx.state === 'closed') {
              ctx = window.__seabreezeAudioCtx = new Ctx();
            }
            if (ctx.state === 'suspended') {
              ctx.resume().catch(function () {});
            }
            return ctx;
          },
          stopSources: function (st) {
            if (!st || !st.sources) return;
            st.sources.forEach(function (src) {
              try { src.onended = null; } catch (e) {}
              try { src.stop(); } catch (e) {}
              try { src.disconnect(); } catch (e) {}
            });
            st.sources.clear();
          },
          scheduleChunk: function (st, samples, sampleOffset) {
            var ctx = st.ctx;
            if (!ctx || ctx.state !== 'running' || !samples || samples.length === 0) return;
            var now = ctx.currentTime;
            var startAt;
            if (!st.audioAnchored || st.nextScheduleCtxTime < now + 0.005) {
              startAt = now + 0.02;
              st.audioAnchored = true;
              st.anchorSamples = sampleOffset;
              st.anchorCtxTime = startAt;
            } else {
              startAt = st.nextScheduleCtxTime;
            }
            var buf = ctx.createBuffer(1, samples.length, st.sampleRate);
            buf.getChannelData(0).set(samples);
            var src = ctx.createBufferSource();
            src.buffer = buf;
            src.connect(st.gainNode);
            st.sources.add(src);
            src.onended = function () {
              st.sources.delete(src);
              try { src.disconnect(); } catch (e) {}
            };
            src.start(startAt);
            st.nextScheduleCtxTime = startAt + (samples.length / st.sampleRate);
          },
          scheduleFromCursor: function (st) {
            pcm.stopSources(st);
            st.audioAnchored = false;
            st.nextScheduleCtxTime = 0;
            var cur = Math.max(0, Math.min(st.totalSamples, Math.floor(st.cursorSamples)));
            st.wallAnchorSamples = cur;
            st.wallAnchorMs = (typeof performance !== 'undefined' ? performance.now() : Date.now());
            if (!st.ctx || st.ctx.state !== 'running') return;
            for (var i = 0; i < st.chunks.length; i++) {
              var ch = st.chunks[i];
              var chEnd = ch.offset + ch.samples.length;
              if (chEnd <= cur) continue;
              if (ch.offset < cur) {
                pcm.scheduleChunk(st, ch.samples.subarray(cur - ch.offset), cur);
              } else {
                pcm.scheduleChunk(st, ch.samples, ch.offset);
              }
            }
          },
          getPlayedSamples: function (st) {
            if (!st || !st.started) return 0;
            if (st.paused) return Math.floor(st.cursorSamples);
            var ctx = st.ctx;
            var nowMs = (typeof performance !== 'undefined' ? performance.now() : Date.now());
            if (ctx && ctx.state === 'running') {
              if (!st.audioAnchored) {
                if (st.wallAnchorMs > 0) {
                  var preElapsed = Math.max(0, (nowMs - st.wallAnchorMs) / 1000);
                  var prePos = Math.min(st.totalSamples, Math.floor(st.wallAnchorSamples + preElapsed * st.sampleRate));
                  st.cursorSamples = Math.max(st.cursorSamples, prePos);
                }
                pcm.scheduleFromCursor(st);
              }
              if (st.audioAnchored) {
                var elapsed = Math.max(0, ctx.currentTime - st.anchorCtxTime);
                var pos = Math.min(st.totalSamples, Math.floor(st.anchorSamples + elapsed * st.sampleRate));
                st.cursorSamples = Math.max(st.cursorSamples, pos);
                return Math.floor(st.cursorSamples);
              }
            }
            if (ctx && ctx.state === 'suspended') {
              ctx.resume().catch(function () {});
            }
            var wallElapsed = Math.max(0, (nowMs - st.wallAnchorMs) / 1000);
            var wallPos = Math.min(st.totalSamples, Math.floor(st.wallAnchorSamples + wallElapsed * st.sampleRate));
            st.cursorSamples = Math.max(st.cursorSamples, wallPos);
            return Math.floor(st.cursorSamples);
          },
          getRms: function (st) {
            if (!st || !st.started || st.paused || st.totalSamples === 0) return 0;
            var pos = pcm.getPlayedSamples(st);
            if (pos >= st.totalSamples) return 0;
            var windowLen = 256;
            var remaining = Math.min(windowLen, st.totalSamples - pos);
            var sumSq = 0;
            var count = 0;
            for (var i = 0; i < st.chunks.length && count < remaining; i++) {
              var ch = st.chunks[i];
              var chEnd = ch.offset + ch.samples.length;
              if (chEnd <= pos) continue;
              var start = Math.max(0, pos - ch.offset);
              var end = Math.min(ch.samples.length, start + (remaining - count));
              for (var j = start; j < end; j++) {
                var v = ch.samples[j];
                sumSq += v * v;
                count++;
              }
            }
            return count > 0 ? Math.sqrt(sumSq / count) : 0;
          }
        };
      }
      var ctx = pcm.getCtx();
      var gainNode = ctx ? ctx.createGain() : null;
      if (gainNode && ctx) {
        gainNode.gain.value = 1;
        gainNode.connect(ctx.destination);
      }
      var id = pcm.nextId++;
      pcm.streams.set(id, {
        ctx: ctx,
        gainNode: gainNode,
        sampleRate: sampleRate > 0 ? sampleRate : 24000,
        chunks: [],
        sources: new Set(),
        totalSamples: 0,
        started: false,
        paused: false,
        audioAnchored: false,
        anchorSamples: 0,
        anchorCtxTime: 0,
        nextScheduleCtxTime: 0,
        cursorSamples: 0,
        wallAnchorSamples: 0,
        wallAnchorMs: 0
      });
      return id;
    } catch (e) {
      if (typeof console !== 'undefined') console.warn('[SeabreezeWebGL] PcmOpen error:', e);
      return 0;
    }
  },

  SeabreezeWebGL_PcmPush: function (id, dataPtr, sampleCount) {
    try {
      var pcm = window.__seabreezePcm;
      if (!pcm) return 0;
      var st = pcm.streams.get(id);
      if (!st) return 0;
      if (sampleCount <= 0) return 1;
      var copy = new Float32Array(HEAPF32.buffer, dataPtr, sampleCount).slice();
      var offset = st.totalSamples;
      st.chunks.push({ offset: offset, samples: copy });
      st.totalSamples += sampleCount;
      if (st.started && !st.paused) {
        if (st.ctx && st.ctx.state === 'running') {
          if (!st.audioAnchored) {
            pcm.scheduleFromCursor(st);
          } else {
            pcm.scheduleChunk(st, copy, offset);
          }
        }
      }
      return 1;
    } catch (e) {
      if (typeof console !== 'undefined') console.warn('[SeabreezeWebGL] PcmPush error:', e);
      return 0;
    }
  },

  SeabreezeWebGL_PcmStart: function (id) {
    try {
      var pcm = window.__seabreezePcm;
      if (!pcm) return;
      var st = pcm.streams.get(id);
      if (!st) return;
      if (st.ctx && st.ctx.state === 'suspended') {
        st.ctx.resume().catch(function () {});
      }
      if (st.started && !st.paused) return;
      st.started = true;
      st.paused = false;
      pcm.scheduleFromCursor(st);
    } catch (e) {}
  },

  SeabreezeWebGL_PcmPause: function (id) {
    try {
      var pcm = window.__seabreezePcm;
      if (!pcm) return;
      var st = pcm.streams.get(id);
      if (!st || !st.started || st.paused) return;
      st.cursorSamples = pcm.getPlayedSamples(st);
      st.paused = true;
      st.audioAnchored = false;
      st.nextScheduleCtxTime = 0;
      pcm.stopSources(st);
    } catch (e) {}
  },

  SeabreezeWebGL_PcmSetVolume: function (id, volume) {
    try {
      var pcm = window.__seabreezePcm;
      if (!pcm) return;
      var st = pcm.streams.get(id);
      if (!st || !st.gainNode) return;
      var v = Math.max(0, Math.min(2, Number(volume) || 0));
      if (st.gainNode.gain.value !== v) st.gainNode.gain.value = v;
    } catch (e) {}
  },

  SeabreezeWebGL_PcmGetPlayedSamples: function (id) {
    try {
      var pcm = window.__seabreezePcm;
      if (!pcm) return 0;
      var st = pcm.streams.get(id);
      return pcm.getPlayedSamples(st);
    } catch (e) {
      return 0;
    }
  },

  SeabreezeWebGL_PcmGetRms: function (id) {
    try {
      var pcm = window.__seabreezePcm;
      if (!pcm) return 0;
      var st = pcm.streams.get(id);
      return pcm.getRms(st);
    } catch (e) {
      return 0;
    }
  },

  SeabreezeWebGL_PcmClose: function (id) {
    try {
      var pcm = window.__seabreezePcm;
      if (!pcm) return;
      var st = pcm.streams.get(id);
      if (!st) return;
      pcm.streams.delete(id);
      pcm.stopSources(st);
      if (st.gainNode) {
        try { st.gainNode.disconnect(); } catch (e) {}
      }
      st.chunks.length = 0;
    } catch (e) {}
  }
});
