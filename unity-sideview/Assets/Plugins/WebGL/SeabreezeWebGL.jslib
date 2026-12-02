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
      if (typeof FS !== 'undefined' && typeof FS.syncfs === 'function') {
        FS.syncfs(false, function (err) {
          if (err && typeof console !== 'undefined') console.warn('[SeabreezeWebGL] IDBFS sync error:', err);
        });
      }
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
  }
});
