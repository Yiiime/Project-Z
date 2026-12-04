using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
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
        [DllImport("__Internal")] static extern void SeabreezeWebGL_ImeOpen(string id, float xNorm, float yNorm, float wNorm, float hNorm, string text, string placeholder, int maxLength, string styleJson, string gameObjectName);
        [DllImport("__Internal")] static extern void SeabreezeWebGL_ImeUpdateRect(string id, float xNorm, float yNorm, float wNorm, float hNorm);
        [DllImport("__Internal")] static extern void SeabreezeWebGL_ImeSetText(string id, string text);
        [DllImport("__Internal")] static extern void SeabreezeWebGL_ImeClose(string id);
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

        public static bool IsImeInputOpen
        {
            get
            {
#if UNITY_WEBGL && !UNITY_EDITOR
                return dispatcher != null && dispatcher.HasActiveIme;
#else
                return false;
#endif
            }
        }

        public static void OpenImeInput(
            string id,
            Rect normalizedCanvasRect,
            string text,
            string placeholder,
            int maxLength,
            string styleJson,
            Action<string> onChange,
            Action<string> onSubmit,
            Action<string> onBlur,
            Action<string> onCancel)
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            EnsureDispatcher().OpenImeInput(id, normalizedCanvasRect, text, placeholder, maxLength, styleJson, onChange, onSubmit, onBlur, onCancel);
#endif
        }

        public static void UpdateImeInputRect(string id, Rect normalizedCanvasRect)
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            if (dispatcher != null && !string.IsNullOrEmpty(id))
                SeabreezeWebGL_ImeUpdateRect(id, normalizedCanvasRect.x, normalizedCanvasRect.y, normalizedCanvasRect.width, normalizedCanvasRect.height);
#endif
        }

        public static void SetImeInputText(string id, string text)
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            if (dispatcher != null && !string.IsNullOrEmpty(id))
                SeabreezeWebGL_ImeSetText(id, text ?? "");
#endif
        }

        public static void CloseImeInput(string id = "")
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            if (dispatcher != null) dispatcher.CloseImeInput(id ?? "");
#endif
        }

        public static void BindTmpInput(
            TMP_InputField field,
            string id,
            string styleJson,
            Action onSubmit,
            Action onCancel = null,
            Func<bool> canOpen = null)
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            if (field == null) return;
            var binder = field.GetComponent<WebGLTmpImeBinder>() ?? field.gameObject.AddComponent<WebGLTmpImeBinder>();
            binder.Configure(field, id, styleJson, onSubmit, onCancel, canOpen);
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

            sealed class ActiveIme
            {
                public string Id;
                public Action<string> OnChange;
                public Action<string> OnSubmit;
                public Action<string> OnBlur;
                public Action<string> OnCancel;
            }

            readonly Dictionary<string, ActiveStream> active = new Dictionary<string, ActiveStream>();
            ActiveIme activeIme;
            public bool HasActiveIme => activeIme != null;

            public void OpenImeInput(
                string id,
                Rect norm,
                string text,
                string placeholder,
                int maxLength,
                string styleJson,
                Action<string> onChange,
                Action<string> onSubmit,
                Action<string> onBlur,
                Action<string> onCancel)
            {
                if (string.IsNullOrEmpty(id)) id = "ime";
                activeIme = new ActiveIme
                {
                    Id = id,
                    OnChange = onChange,
                    OnSubmit = onSubmit,
                    OnBlur = onBlur,
                    OnCancel = onCancel
                };
                WebGLInput.captureAllKeyboardInput = false;
                SeabreezeWebGL_ImeOpen(
                    id,
                    Mathf.Clamp01(norm.x),
                    Mathf.Clamp01(norm.y),
                    Mathf.Clamp(norm.width, 0.05f, 1f),
                    Mathf.Clamp(norm.height, 0.02f, 1f),
                    text ?? "",
                    placeholder ?? "",
                    maxLength,
                    styleJson ?? "{}",
                    gameObject.name);
            }

            public void CloseImeInput(string id)
            {
                if (activeIme != null && (string.IsNullOrEmpty(id) || activeIme.Id == id))
                {
                    activeIme = null;
                    WebGLInput.captureAllKeyboardInput = true;
                }
                SeabreezeWebGL_ImeClose(id ?? "");
            }

            public void OnWebGLImeEvent(string payload)
            {
                JObject evt;
                try { evt = JObject.Parse(payload); } catch { return; }
                string id = (string)evt["id"] ?? "";
                string kind = (string)evt["kind"] ?? "";
                string text = (string)evt["text"] ?? "";
                var current = activeIme;
                if (current == null || current.Id != id) return;

                if (kind == "change")
                {
                    try { current.OnChange?.Invoke(text); } catch (Exception ex) { Debug.LogWarning("[WebGLIme] change error: " + ex.Message); }
                }
                else if (kind == "submit")
                {
                    try { current.OnSubmit?.Invoke(text); } catch (Exception ex) { Debug.LogWarning("[WebGLIme] submit error: " + ex.Message); }
                }
                else if (kind == "blur")
                {
                    activeIme = null;
                    WebGLInput.captureAllKeyboardInput = true;
                    try { current.OnBlur?.Invoke(text); } catch (Exception ex) { Debug.LogWarning("[WebGLIme] blur error: " + ex.Message); }
                }
                else if (kind == "cancel")
                {
                    activeIme = null;
                    WebGLInput.captureAllKeyboardInput = true;
                    try { current.OnCancel?.Invoke(text); } catch (Exception ex) { Debug.LogWarning("[WebGLIme] cancel error: " + ex.Message); }
                }
            }

            void OnDestroy()
            {
                WebGLInput.captureAllKeyboardInput = true;
                SeabreezeWebGL_ImeClose("");
            }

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

        sealed class WebGLTmpImeBinder : MonoBehaviour
        {
            TMP_InputField field;
            string id;
            string styleJson;
            Action onSubmit;
            Action onCancel;
            Func<bool> canOpen;
            bool imeOpen;
            bool unityTextHidden;
            bool savedCustomCaret;
            Color savedCaretColor;
            string lastSyncedText = "";
            Rect lastNorm;
            readonly Vector3[] corners = new Vector3[4];

            void SetUnityTextHidden(bool hidden)
            {
                if (field == null || unityTextHidden == hidden) return;
                unityTextHidden = hidden;
                if (field.textComponent != null)
                {
                    var cg = field.textComponent.GetComponent<CanvasGroup>() ?? field.textComponent.gameObject.AddComponent<CanvasGroup>();
                    cg.alpha = hidden ? 0f : 1f;
                }
                if (field.placeholder != null)
                {
                    var cg = field.placeholder.GetComponent<CanvasGroup>() ?? field.placeholder.gameObject.AddComponent<CanvasGroup>();
                    cg.alpha = hidden ? 0f : 1f;
                }
                if (hidden)
                {
                    savedCustomCaret = field.customCaretColor;
                    savedCaretColor = field.caretColor;
                    field.customCaretColor = true;
                    field.caretColor = Color.clear;
                }
                else
                {
                    field.customCaretColor = savedCustomCaret;
                    field.caretColor = savedCaretColor;
                }
                foreach (var caret in field.GetComponentsInChildren<TMP_SelectionCaret>(true))
                    caret.enabled = !hidden;
            }

            public void Configure(TMP_InputField target, string imeId, string style, Action submit, Action cancel, Func<bool> ready)
            {
                field = target;
                id = string.IsNullOrEmpty(imeId) ? ("tmp-" + target.GetInstanceID()) : imeId;
                styleJson = style ?? "{}";
                onSubmit = submit;
                onCancel = cancel;
                canOpen = ready;
            }

            bool TryComputeNormalizedRect(out Rect norm)
            {
                norm = default;
                if (field == null || Screen.width <= 0 || Screen.height <= 0) return false;
                var rt = field.textViewport != null ? field.textViewport : (RectTransform)field.transform;
                if (rt == null) return false;
                rt.GetWorldCorners(corners);
                var canvas = rt.GetComponentInParent<Canvas>(true)?.rootCanvas;
                var cam = canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay ? canvas.worldCamera : null;
                Vector2 bl = RectTransformUtility.WorldToScreenPoint(cam, corners[0]);
                Vector2 tr = RectTransformUtility.WorldToScreenPoint(cam, corners[2]);
                float x = Mathf.Clamp01(Mathf.Min(bl.x, tr.x) / Screen.width);
                float right = Mathf.Clamp01(Mathf.Max(bl.x, tr.x) / Screen.width);
                float yBottom = Mathf.Clamp01(Mathf.Min(bl.y, tr.y) / Screen.height);
                float yTop = Mathf.Clamp01(Mathf.Max(bl.y, tr.y) / Screen.height);
                float w = right - x;
                float h = yTop - yBottom;
                if (w < 0.02f || h < 0.01f) return false;
                // Convert Unity bottom-left screen coordinates to CSS top-left normalized coordinates.
                norm = new Rect(x, 1f - yTop, w, h);
                return true;
            }

            void LateUpdate()
            {
                if (field == null) return;
                bool allowed = field.interactable && field.gameObject.activeInHierarchy && (canOpen == null || canOpen());
                if (!allowed)
                {
                    if (imeOpen) CloseSelf();
                    return;
                }

                if (!imeOpen && field.isFocused)
                {
                    if (TryComputeNormalizedRect(out var rect))
                    {
                        imeOpen = true;
                        SetUnityTextHidden(true);
                        lastNorm = rect;
                        lastSyncedText = field.text ?? "";
                        string placeholderText = (field.placeholder as TMP_Text)?.text ?? "";
                        OpenImeInput(
                            id,
                            rect,
                            lastSyncedText,
                            placeholderText,
                            field.characterLimit > 0 ? field.characterLimit : 300,
                            styleJson,
                            HandleChange,
                            HandleSubmit,
                            HandleBlur,
                            HandleCancel);
                    }
                    return;
                }

                if (imeOpen)
                {
                    foreach (var caret in field.GetComponentsInChildren<TMP_SelectionCaret>(true))
                        if (caret.enabled) caret.enabled = false;
                    string currentText = field.text ?? "";
                    if (currentText != lastSyncedText)
                    {
                        lastSyncedText = currentText;
                        SetImeInputText(id, currentText);
                    }
                    if (TryComputeNormalizedRect(out var rect) &&
                        (Mathf.Abs(rect.x - lastNorm.x) > 0.002f ||
                         Mathf.Abs(rect.y - lastNorm.y) > 0.002f ||
                         Mathf.Abs(rect.width - lastNorm.width) > 0.002f ||
                         Mathf.Abs(rect.height - lastNorm.height) > 0.002f))
                    {
                        lastNorm = rect;
                        UpdateImeInputRect(id, rect);
                    }
                }
            }

            void HandleChange(string text)
            {
                if (field == null) return;
                lastSyncedText = text ?? "";
                field.SetTextWithoutNotify(lastSyncedText);
                field.onValueChanged?.Invoke(lastSyncedText);
            }

            void HandleSubmit(string text)
            {
                if (field == null) return;
                lastSyncedText = text ?? "";
                field.SetTextWithoutNotify(lastSyncedText);
                field.onValueChanged?.Invoke(lastSyncedText);
                onSubmit?.Invoke();
                if (field != null)
                {
                    string after = field.text ?? "";
                    lastSyncedText = after;
                    if (imeOpen) SetImeInputText(id, after);
                }
            }

            void HandleBlur(string text)
            {
                imeOpen = false;
                SetUnityTextHidden(false);
                if (field == null) return;
                lastSyncedText = text ?? "";
                field.SetTextWithoutNotify(lastSyncedText);
                field.onValueChanged?.Invoke(lastSyncedText);
                field.DeactivateInputField();
                if (EventSystem.current != null && EventSystem.current.currentSelectedGameObject == field.gameObject)
                    EventSystem.current.SetSelectedGameObject(null);
            }

            void HandleCancel(string text)
            {
                imeOpen = false;
                SetUnityTextHidden(false);
                if (field == null) return;
                lastSyncedText = text ?? "";
                field.SetTextWithoutNotify(lastSyncedText);
                field.onValueChanged?.Invoke(lastSyncedText);
                field.DeactivateInputField();
                if (EventSystem.current != null && EventSystem.current.currentSelectedGameObject == field.gameObject)
                    EventSystem.current.SetSelectedGameObject(null);
                onCancel?.Invoke();
            }

            void CloseSelf()
            {
                if (!imeOpen) return;
                imeOpen = false;
                SetUnityTextHidden(false);
                CloseImeInput(id);
            }

            void OnDisable() => CloseSelf();
            void OnDestroy() => CloseSelf();
        }
#endif
    }
}
