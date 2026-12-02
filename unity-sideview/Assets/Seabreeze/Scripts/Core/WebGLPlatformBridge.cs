using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.Networking;

namespace Seabreeze
{
    public readonly struct WebGLHttpResponse
    {
        public readonly int StatusCode;
        public readonly string Body;
        public readonly string ContentType;
        public readonly string Error;
        public bool IsSuccess => StatusCode >= 200 && StatusCode < 300 && string.IsNullOrEmpty(Error);

        public WebGLHttpResponse(int statusCode, string body, string contentType, string error)
        {
            StatusCode = statusCode;
            Body = body ?? "";
            ContentType = contentType ?? "";
            Error = error ?? "";
        }
    }

    public readonly struct WebGLBytesResponse
    {
        public readonly int StatusCode;
        public readonly byte[] Data;
        public readonly string Error;
        public bool IsSuccess => StatusCode >= 200 && StatusCode < 300 && string.IsNullOrEmpty(Error);

        public WebGLBytesResponse(int statusCode, byte[] data, string error)
        {
            StatusCode = statusCode;
            Data = data;
            Error = error ?? "";
        }
    }

    /// <summary>
    /// Browser-side HTTP, Fetch ReadableStream, IndexedDB sync, and Blob URL bridge for Unity WebGL.
    /// Compiled as safe no-op stubs outside UNITY_WEBGL so desktop builds stay untouched.
    /// </summary>
    public static class WebGLPlatformBridge
    {
#if UNITY_WEBGL && !UNITY_EDITOR
        [DllImport("__Internal")] static extern string SeabreezeWebGL_GetPageOrigin();
        [DllImport("__Internal")] static extern string SeabreezeWebGL_GetBasePath();
        [DllImport("__Internal")] static extern string SeabreezeWebGL_GetConfigValue(string key);
        [DllImport("__Internal")] static extern void SeabreezeWebGL_SyncFS();
        [DllImport("__Internal")] static extern string SeabreezeWebGL_CreateBlobUrl(byte[] data, int length, string mimeType);
        [DllImport("__Internal")] static extern void SeabreezeWebGL_RevokeBlobUrl(string url);
        [DllImport("__Internal")] static extern void SeabreezeWebGL_StreamOpen(string id, string url, string method, string headersJson, string body, string gameObjectName);
        [DllImport("__Internal")] static extern void SeabreezeWebGL_StreamAbort(string id);
        [DllImport("__Internal")] static extern int SeabreezeWebGL_PcmOpen(int sampleRate);
        [DllImport("__Internal")] static extern int SeabreezeWebGL_PcmPush(int id, float[] samples, int sampleCount);
        [DllImport("__Internal")] static extern void SeabreezeWebGL_PcmStart(int id);
        [DllImport("__Internal")] static extern void SeabreezeWebGL_PcmPause(int id);
        [DllImport("__Internal")] static extern void SeabreezeWebGL_PcmSetVolume(int id, float volume);
        [DllImport("__Internal")] static extern int SeabreezeWebGL_PcmGetPlayedSamples(int id);
        [DllImport("__Internal")] static extern float SeabreezeWebGL_PcmGetRms(int id);
        [DllImport("__Internal")] static extern void SeabreezeWebGL_PcmClose(int id);
#endif

        public static bool IsWebGLRuntime
        {
            get
            {
#if UNITY_WEBGL && !UNITY_EDITOR
                return true;
#else
                return false;
#endif
            }
        }

        public static string PageOrigin
        {
            get
            {
#if UNITY_WEBGL && !UNITY_EDITOR
                return (SeabreezeWebGL_GetPageOrigin() ?? "").TrimEnd('/');
#else
                return "";
#endif
            }
        }

        public static string BasePath
        {
            get
            {
#if UNITY_WEBGL && !UNITY_EDITOR
                var path = SeabreezeWebGL_GetBasePath() ?? "";
                if (string.IsNullOrEmpty(path) || path == "/") return "";
                return path.StartsWith("/", StringComparison.Ordinal) ? path.TrimEnd('/') : "/" + path.TrimEnd('/');
#else
                return "";
#endif
            }
        }

        public static string GetConfigValue(string key)
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            return SeabreezeWebGL_GetConfigValue(key) ?? "";
#else
            return "";
#endif
        }

        public static string PublicApiBaseUrl
        {
            get
            {
                var configured = GetConfigValue("apiBaseUrl");
                if (!string.IsNullOrEmpty(configured)) return configured.TrimEnd('/');
                var origin = PageOrigin;
                var basePath = BasePath;
                if (string.IsNullOrEmpty(origin)) return "/z/api";
                return origin + basePath + "/api";
            }
        }

        public static string VideoBaseUrl
        {
            get
            {
                var configured = GetConfigValue("videoBaseUrl");
                if (!string.IsNullOrEmpty(configured)) return configured.TrimEnd('/');
                var cdn = GetConfigValue("cdnBaseUrl");
                if (!string.IsNullOrEmpty(cdn)) return cdn.TrimEnd('/') + "/Videos";
                var origin = PageOrigin;
                var basePath = BasePath;
                return (string.IsNullOrEmpty(origin) ? "" : origin) + basePath + "/Videos";
            }
        }

        public static void SyncPersistentStorage()
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            SeabreezeWebGL_SyncFS();
#endif
        }

        public static string CreateBlobUrl(byte[] bytes, string mimeType)
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            if (bytes == null || bytes.Length == 0) return "";
            return SeabreezeWebGL_CreateBlobUrl(bytes, bytes.Length, mimeType ?? "application/octet-stream");
#else
            return "";
#endif
        }

        public static void RevokeBlobUrl(string url)
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            if (!string.IsNullOrEmpty(url)) SeabreezeWebGL_RevokeBlobUrl(url);
#endif
        }

        public static int PcmStreamOpen(int sampleRate)
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            return SeabreezeWebGL_PcmOpen(sampleRate);
#else
            return 0;
#endif
        }

        public static bool PcmStreamPush(int id, float[] samples, int sampleCount)
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            if (id <= 0 || samples == null || sampleCount <= 0) return false;
            return SeabreezeWebGL_PcmPush(id, samples, sampleCount) != 0;
#else
            return false;
#endif
        }

        public static void PcmStreamStart(int id)
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            if (id > 0) SeabreezeWebGL_PcmStart(id);
#endif
        }

        public static void PcmStreamPause(int id)
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            if (id > 0) SeabreezeWebGL_PcmPause(id);
#endif
        }

        public static void PcmStreamSetVolume(int id, float volume)
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            if (id > 0) SeabreezeWebGL_PcmSetVolume(id, volume);
#endif
        }

        public static int PcmStreamGetPlayedSamples(int id)
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            return id > 0 ? SeabreezeWebGL_PcmGetPlayedSamples(id) : 0;
#else
            return 0;
#endif
        }

        public static float PcmStreamGetRms(int id)
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            return id > 0 ? SeabreezeWebGL_PcmGetRms(id) : 0f;
#else
            return 0f;
#endif
        }

        public static void PcmStreamClose(int id)
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            if (id > 0) SeabreezeWebGL_PcmClose(id);
#endif
        }

        public static async Task<WebGLHttpResponse> SendJsonAsync(
            string method,
            string url,
            string jsonBody,
            IDictionary<string, string> headers,
            int timeoutSeconds,
            CancellationToken ct)
        {
            using (var request = new UnityWebRequest(url, method))
            {
                request.downloadHandler = new DownloadHandlerBuffer();
                if (jsonBody != null)
                {
                    var bytes = Encoding.UTF8.GetBytes(jsonBody);
                    request.uploadHandler = new UploadHandlerRaw(bytes) { contentType = "application/json" };
                    request.SetRequestHeader("Content-Type", "application/json");
                }
                if (headers != null)
                {
                    foreach (var pair in headers)
                    {
                        if (!string.IsNullOrEmpty(pair.Key) && pair.Value != null)
                            request.SetRequestHeader(pair.Key, pair.Value);
                    }
                }
                if (timeoutSeconds > 0) request.timeout = timeoutSeconds;

                var op = request.SendWebRequest();
                using (ct.Register(() => { try { request.Abort(); } catch { } }))
                {
                    while (!op.isDone)
                    {
                        ct.ThrowIfCancellationRequested();
                        await Task.Yield();
                    }
                }
                ct.ThrowIfCancellationRequested();

                int code = (int)request.responseCode;
                string body = request.downloadHandler?.text ?? "";
                string contentType = request.GetResponseHeader("Content-Type") ?? "";
                if (request.result == UnityWebRequest.Result.ConnectionError ||
                    request.result == UnityWebRequest.Result.DataProcessingError)
                {
                    return new WebGLHttpResponse(code, body, contentType, request.error ?? "connection_error");
                }
                return new WebGLHttpResponse(code, body, contentType, "");
            }
        }

        public static async Task<WebGLBytesResponse> DownloadBytesAsync(
            string url,
            IDictionary<string, string> headers,
            int timeoutSeconds,
            CancellationToken ct)
        {
            using (var request = UnityWebRequest.Get(url))
            {
                if (headers != null)
                {
                    foreach (var pair in headers)
                    {
                        if (!string.IsNullOrEmpty(pair.Key) && pair.Value != null)
                            request.SetRequestHeader(pair.Key, pair.Value);
                    }
                }
                if (timeoutSeconds > 0) request.timeout = timeoutSeconds;

                var op = request.SendWebRequest();
                using (ct.Register(() => { try { request.Abort(); } catch { } }))
                {
                    while (!op.isDone)
                    {
                        ct.ThrowIfCancellationRequested();
                        await Task.Yield();
                    }
                }
                ct.ThrowIfCancellationRequested();

                int code = (int)request.responseCode;
                if (request.result != UnityWebRequest.Result.Success)
                {
                    return new WebGLBytesResponse(code, null, request.error ?? ("http_" + code));
                }
                return new WebGLBytesResponse(code, request.downloadHandler?.data, "");
            }
        }

        public static Task OpenLineStreamAsync(
            string method,
            string url,
            IDictionary<string, string> headers,
            string body,
            Action<int, string> onOpen,
            Func<string, bool> onLine,
            CancellationToken ct)
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            return EnsureDispatcher().OpenLineStreamAsync(method, url, headers, body, onOpen, onLine, ct);
#else
            throw new PlatformNotSupportedException("WebGL Fetch streaming is only available in UNITY_WEBGL runtime.");
#endif
        }

#if UNITY_WEBGL && !UNITY_EDITOR
        static WebGLStreamDispatcher dispatcher;
        static WebGLStreamDispatcher EnsureDispatcher()
        {
            if (dispatcher != null) return dispatcher;
            var host = new GameObject("__SeabreezeWebGLStreams");
            UnityEngine.Object.DontDestroyOnLoad(host);
            dispatcher = host.AddComponent<WebGLStreamDispatcher>();
            return dispatcher;
        }

        sealed class WebGLStreamDispatcher : MonoBehaviour
        {
            sealed class ActiveStream
            {
                public Action<int, string> OnOpen;
                public Func<string, bool> OnLine;
                public TaskCompletionSource<bool> Done = new TaskCompletionSource<bool>();
            }

            readonly Dictionary<string, ActiveStream> active = new Dictionary<string, ActiveStream>();

            public Task OpenLineStreamAsync(
                string method,
                string url,
                IDictionary<string, string> headers,
                string body,
                Action<int, string> onOpen,
                Func<string, bool> onLine,
                CancellationToken ct)
            {
                string id = Guid.NewGuid().ToString("N");
                var entry = new ActiveStream { OnOpen = onOpen, OnLine = onLine };
                active[id] = entry;
                string headersJson = headers != null ? JsonConvert.SerializeObject(headers) : "{}";
                var reg = ct.Register(() =>
                {
                    if (active.Remove(id))
                    {
                        SeabreezeWebGL_StreamAbort(id);
                        entry.Done.TrySetCanceled(ct);
                    }
                });
                entry.Done.Task.ContinueWith(_ => reg.Dispose(), TaskScheduler.Default);
                SeabreezeWebGL_StreamOpen(id, url, method ?? "GET", headersJson, body ?? "", gameObject.name);
                return entry.Done.Task;
            }

            public void OnWebGLStreamEvent(string payload)
            {
                JObject evt;
                try { evt = JObject.Parse(payload); } catch { return; }
                string id = (string)evt["id"];
                if (string.IsNullOrEmpty(id) || !active.TryGetValue(id, out var entry)) return;

                string kind = (string)evt["kind"] ?? "";
                int status = (int?)evt["status"] ?? 0;
                string contentType = (string)evt["contentType"] ?? "";
                string data = (string)evt["data"] ?? "";

                if (kind == "open")
                {
                    try { entry.OnOpen?.Invoke(status, contentType); }
                    catch (Exception ex)
                    {
                        active.Remove(id);
                        SeabreezeWebGL_StreamAbort(id);
                        entry.Done.TrySetException(ex);
                    }
                }
                else if (kind == "line")
                {
                    try
                    {
                        bool keepGoing = entry.OnLine == null || entry.OnLine(data);
                        if (!keepGoing)
                        {
                            active.Remove(id);
                            SeabreezeWebGL_StreamAbort(id);
                            entry.Done.TrySetResult(true);
                        }
                    }
                    catch (Exception ex)
                    {
                        active.Remove(id);
                        SeabreezeWebGL_StreamAbort(id);
                        entry.Done.TrySetException(ex);
                    }
                }
                else if (kind == "end")
                {
                    active.Remove(id);
                    entry.Done.TrySetResult(true);
                }
                else if (kind == "aborted")
                {
                    active.Remove(id);
                    entry.Done.TrySetCanceled();
                }
                else
                {
                    active.Remove(id);
                    entry.Done.TrySetException(new InvalidOperationException(string.IsNullOrEmpty(data) ? "stream_error" : data));
                }
            }
        }
#endif
    }
}
