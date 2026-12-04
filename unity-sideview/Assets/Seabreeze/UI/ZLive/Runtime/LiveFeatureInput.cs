using System;
using UnityEngine;
using UnityEngine.UIElements;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

namespace ZLive {
public sealed partial class LiveFeatureController {
    bool sendingInput;
    int inputRevision;
    Keyboard inputKeyboard;
    bool imeComposing;
    int imeCommitFrame=-1;
    bool ChatInputComposing => imeComposing||imeCommitFrame==Time.frameCount;

    void BindInputKeyboard() {
        if(inputKeyboard==Keyboard.current)return;
        ReleaseInputKeyboard();inputKeyboard=Keyboard.current;
        if(inputKeyboard!=null)inputKeyboard.onIMECompositionChange+=OnChatComposition;
    }
    void OnChatComposition(IMECompositionString composition) {
        bool active=composition.Count>0;
        if(imeComposing&&!active)imeCommitFrame=Time.frameCount;
        imeComposing=active;
    }
    void ReleaseInputKeyboard() {
#if UNITY_WEBGL && !UNITY_EDITOR
        CloseWebGLChatIme();
#endif
        if(inputKeyboard!=null)inputKeyboard.onIMECompositionChange-=OnChatComposition;
        inputKeyboard=null;imeComposing=false;imeCommitFrame=-1;
    }

#if UNITY_WEBGL && !UNITY_EDITOR
    const string WebGLChatImeId = "zlive-chat";
    bool webglChatImeOpen;

    bool TryGetWebGLChatRect(out Rect norm) {
        norm = default;
        if (input == null || document == null || document.rootVisualElement == null) return false;
        var rootRect = document.rootVisualElement.worldBound;
        var wb = input.worldBound;
        var cb = composer != null ? composer.worldBound : wb;
        if (rootRect.width < 1f || rootRect.height < 1f || wb.width < 10f || cb.height < 10f) return false;
        float x = wb.x;
        float w = Mathf.Max(10f, wb.width - 4f);
        float y = cb.y + 1f;
        float h = Mathf.Max(10f, cb.height - 2f);
        norm = new Rect(
            Mathf.Clamp01(x / rootRect.width),
            Mathf.Clamp01(y / rootRect.height),
            Mathf.Clamp(w / rootRect.width, 0.05f, 1f),
            Mathf.Clamp(h / rootRect.height, 0.02f, 1f));
        return true;
    }

    void SetWebGLChatInputHidden(bool hidden) {
        if (input == null) return;
        input.style.opacity = hidden ? new StyleFloat(0f) : StyleKeyword.Null;
    }

    void OpenWebGLChatIme() {
        if (disposed || leaving || Preloading || chatCollapsed || !connected || SessionInputBlocked || input == null) return;
        if (!TryGetWebGLChatRect(out var rect)) return;
        webglChatImeOpen = true;
        SetWebGLChatInputHidden(true);
        composer?.AddToClassList("focused");
        int limit = (bool?)state?["call"]?["active"] == true ? 360 : 120;
        Seabreeze.WebGLPlatformBridge.OpenImeInput(
            WebGLChatImeId,
            rect,
            input.value ?? "",
            input.textEdition?.placeholder ?? "和 Z 聊聊…",
            limit,
            "{\"bg\":\"transparent\",\"color\":\"#f5f2fa\",\"placeholderColor\":\"rgba(245,242,250,0.45)\",\"border\":\"none\",\"radius\":0,\"padding\":\"0\",\"fontScale\":0.38}",
            text => {
                input.SetValueWithoutNotify(text ?? "");
                inputRevision++;
                RefreshSessionControls();
            },
            text => {
                input.SetValueWithoutNotify(text ?? "");
                inputRevision++;
                RefreshSessionControls();
                Send();
            },
            text => {
                webglChatImeOpen = false;
                SetWebGLChatInputHidden(false);
                input.SetValueWithoutNotify(text ?? "");
                inputRevision++;
                input.Blur();
                composer?.RemoveFromClassList("focused");
                RefreshSessionControls();
            },
            text => {
                webglChatImeOpen = false;
                SetWebGLChatInputHidden(false);
                input.SetValueWithoutNotify(text ?? "");
                inputRevision++;
                input.Blur();
                composer?.RemoveFromClassList("focused");
                RefreshSessionControls();
            });
    }

    void CloseWebGLChatIme() {
        if (!webglChatImeOpen) return;
        webglChatImeOpen = false;
        SetWebGLChatInputHidden(false);
        Seabreeze.WebGLPlatformBridge.CloseImeInput(WebGLChatImeId);
    }

    void TickWebGLChatIme() {
        if (!webglChatImeOpen) return;
        if (disposed || leaving || Preloading || chatCollapsed || !connected || SessionInputBlocked || input == null || input.panel == null) {
            CloseWebGLChatIme();
            return;
        }
        if (TryGetWebGLChatRect(out var rect))
            Seabreeze.WebGLPlatformBridge.UpdateImeInputRect(WebGLChatImeId, rect);
    }
#endif

    void ConfigureChatInput() {
        BindInputKeyboard();
        // Drafts are plain text. Rich-text indices must not affect an IME cursor.
        input.Query<TextElement>().ForEach(text=>text.enableRichText=false);
        input.RegisterValueChangedCallback(_=>inputRevision++);
        input.RegisterCallback<KeyDownEvent>(e=>{
            if(e.keyCode!=KeyCode.Return&&e.keyCode!=KeyCode.KeypadEnter)return;
            if(ChatInputComposing)return; // Enter belongs to the IME while choosing a character.
            e.StopImmediatePropagation();Send();
        },TrickleDown.TrickleDown);
        input.RegisterCallback<FocusOutEvent>(_=>{if(imeComposing){imeComposing=false;imeCommitFrame=Time.frameCount;}});
#if UNITY_WEBGL && !UNITY_EDITOR
        input.RegisterCallback<FocusInEvent>(_=>OpenWebGLChatIme());
        input.RegisterCallback<PointerDownEvent>(_=>OpenWebGLChatIme(), TrickleDown.TrickleDown);
        input.schedule.Execute(()=>{BindInputKeyboard();UpdateChatInputLimit();TickWebGLChatIme();}).Every(100);
#else
        input.schedule.Execute(()=>{BindInputKeyboard();UpdateChatInputLimit();}).Every(100);
#endif
    }

    void UpdateChatInputLimit() {
        if(input==null||ChatInputComposing)return;
        int limit=(bool?)state?["call"]?["active"]==true?360:120;
        int length=Math.Max(limit,input.value?.Length??0);
        if(input.maxLength!=length)input.maxLength=length;
    }

    void ReplaceChatDraft(string text,int limit=0) {
        text=text??"";
        // Voice recognition can finish while the player is composing another word.
        // Wait for commitment and keep any intervening edit instead of overwriting it.
        if(ChatInputComposing){
            int revision=inputRevision;
            IVisualElementScheduledItem pending=null;
            pending=input.schedule.Execute(()=>{
                if(disposed||revision!=inputRevision){pending.Pause();return;}
                if(ChatInputComposing)return;
                pending.Pause();ReplaceChatDraft(text,limit);
            }).Every(50);
            return;
        }
        if(limit==0)limit=(bool?)state?["call"]?["active"]==true?360:120;
        input.SelectRange(0,0);
        input.maxLength=Math.Max(limit,text.Length);
        input.value=text;
        input.SelectRange(text.Length,text.Length);
#if UNITY_WEBGL && !UNITY_EDITOR
        if(webglChatImeOpen)Seabreeze.WebGLPlatformBridge.SetImeInputText(WebGLChatImeId,text);
#endif
    }

    void RestoreFailedDraft(string text,int clearedRevision) {
        if(inputRevision==clearedRevision&&string.IsNullOrEmpty(input.value)&&!ChatInputComposing)
            ReplaceChatDraft(text);
        // If another draft exists, keep it; the failed send is reported separately.
    }

    void AppendChatEmoji(string emoji) {
        if(ChatInputComposing)return;
        string draft=input.value+emoji;
        int end=Math.Min(input.maxLength,draft.Length);
        if(end>0&&end<draft.Length&&char.IsHighSurrogate(draft[end-1]))end--;
        ReplaceChatDraft(draft.Substring(0,end));
    }
}
}
