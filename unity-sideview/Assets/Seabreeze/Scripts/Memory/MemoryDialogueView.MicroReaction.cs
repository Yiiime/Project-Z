using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using static Seabreeze.UIPrimitives;

namespace Seabreeze
{
    /// <summary>
    /// Pillar 7 Fast-Slow Dual-Brain dialogue presentation layer:
    /// - Instant (<50ms) Live2D micro-expression + damped physical recoil/lean-in impulse
    /// - Organic acoustic micro-cue via AmbientAudio
    /// - Ephemeral translucent thinking bubble that smoothly bridges LLM generation latency
    ///   without EVER writing to MemoryLab or mutating authoritative dialogue history.
    /// </summary>
    public sealed partial class MemoryDialogueView
    {
        RectTransform microBubbleRow, microBubblePanel;
        TextMeshProUGUI microBubbleText;
        Image microBubbleSurface;
        CanvasGroup microBubbleGroup;

        MicroReaction activeMicroReaction;
        float microStartedAt;
        bool microBubbleVisible;

        // Damped spring state applied cleanly on top of SetPose()
        float portraitImpulseX, portraitImpulseY, portraitImpulseScale;
        float portraitVelX, portraitVelY, portraitVelScale;
        float portraitShiverTimer;
        Vector2 portraitBasePos;
        float portraitBaseScale = 1f;

        void EnsureMicroBubble()
        {
            if (microBubbleRow != null || content == null) return;
            microBubbleRow = Rect("Ephemeral micro reaction", content, Vector2.up, Vector2.up, Vector2.zero, Vector2.zero);
            microBubbleRow.anchorMax = Vector2.one;
            microBubbleGroup = microBubbleRow.gameObject.AddComponent<CanvasGroup>();
            microBubbleGroup.blocksRaycasts = false;
            microBubbleGroup.interactable = false;

            microBubbleSurface = FinalKitAssets.Bubble("bubble-npc", microBubbleRow, Vector2.up, Vector2.up, Vector2.zero, new Vector2(240, 74));
            microBubbleSurface.raycastTarget = false;
            microBubblePanel = microBubbleSurface.rectTransform;

            microBubbleText = Label("Micro cue text", microBubblePanel.transform, Vector2.up, Vector2.up, new Vector2(34, -20), new Vector2(200, 32), "", 21, BubbleInk);
            microBubbleText.richText = false;
            microBubbleText.lineSpacing = 4;
            microBubbleRow.gameObject.SetActive(false);
        }

        public void TriggerPlayerMicroReaction(string actorId, string playerText)
        {
            if (ScriptedOpen || string.IsNullOrEmpty(actorId) || playerPanel == null || !playerPanel.gameObject.activeSelf)
                return;
            ApplyMicroReaction(actorId, DialogueMicroReactor.AnalyzeUtterance(actorId, playerText));
        }

        public void TriggerEvidenceMicroReaction(string actorId, string evidenceId, bool highImpact = true)
        {
            if (ScriptedOpen || string.IsNullOrEmpty(actorId) || playerPanel == null || !playerPanel.gameObject.activeSelf)
                return;
            ApplyMicroReaction(actorId, DialogueMicroReactor.AnalyzeEvidencePresentation(actorId, evidenceId, highImpact));
        }

        void ApplyMicroReaction(string actorId, MicroReaction reaction)
        {
            if (reaction == null) return;
            activeMicroReaction = reaction;
            microStartedAt = Time.unscaledTime;
            microBubbleVisible = false;

            // 1. Instant Live2D micro-expression or portrait motion (non-talking, held cleanly until real reply arrives)
            if (character != null && character.IsVisible && actorId == selectedActor && !string.IsNullOrEmpty(reaction.Expression))
            {
                character.StopPortraitMotion();
                var profile = character.CurrentProfile;
                bool playedMotion = false;
                if (profile != null && profile.portraitMotions != null && profile.portraitMotions.Length > 0)
                {
                    character.SetState(null, false);
                    playedMotion = character.PlayPortraitMotion(reaction.Expression);
                }
                if (!playedMotion)
                {
                    bool supported = reaction.Expression == "neutral"
                        || profile?.FindExpression(reaction.Expression) != null
                        || Live2DCharacterView.SupportsExternalExpression(profile, reaction.Expression);
                    if (supported)
                    {
                        portraitEmotion = reaction.Expression;
                        expressionEndsAt = 0;
                        character.SetState(reaction.Expression, false);
                    }
                }
            }

            // 2. Physical portrait spring impulse
            FirePortraitImpulse(reaction.Impulse, reaction.Tone == DialogueReactionTone.Shock ? 1.15f : 0.85f);

            // 3. Subtle organic audio micro-cue
            AmbientAudio.Instance?.PlayReactionCue((int)reaction.Tone, reaction.Tone == DialogueReactionTone.Shock ? 1.15f : 0.85f);

            // 4. Notify WorldTensionDirector if the utterance probed Truman/secret topics
            if (reaction.IsSensitiveProbe && reaction.TensionSeverity > 0.1f)
                WorldTensionDirector.Instance?.NotifySensitiveUtterance(actorId, reaction.TensionSeverity, reaction.TensionReason);

            EnsureMicroBubble();
            RefreshHistoryLayout();
        }

        public void NotifyAuthoritativeReply(string actorId, string stateEmotion, string expression)
        {
            ClearMicroReaction();
            if (string.IsNullOrEmpty(actorId)) return;

            WorldTensionDirector.Instance?.NotifyCheckpointEmotion(actorId, stateEmotion);

            if (actorId != selectedActor) return;
            string emo = (stateEmotion ?? "").Trim().ToLowerInvariant();
            string expr = (expression ?? "").Trim().ToLowerInvariant();
            if (emo == "shocked" || emo == "scared" || expr == "shock" || expr == "surprise")
                FirePortraitImpulse(PortraitImpulseKind.Recoil, 1f);
            else if (emo == "angry" || emo == "tense" || expr == "gloom" || expr == "angry")
                FirePortraitImpulse(PortraitImpulseKind.Shiver, 0.9f);
            else if (emo == "curious" || emo == "interested" || expr == "starry_curious")
                FirePortraitImpulse(PortraitImpulseKind.LeanIn, 0.7f);
            else if (emo == "moved" || emo == "relieved" || expr == "smile" || expr == "happy")
                FirePortraitImpulse(PortraitImpulseKind.Nod, 0.65f);
        }

        public void ClearMicroReaction()
        {
            activeMicroReaction = null;
            microBubbleVisible = false;
            if (microBubbleRow != null && microBubbleRow.gameObject.activeSelf)
            {
                microBubbleRow.gameObject.SetActive(false);
                RefreshHistoryLayout();
            }
        }

        void ResetMicroReactionVisuals()
        {
            activeMicroReaction = null;
            microBubbleVisible = false;
            portraitImpulseX = portraitImpulseY = portraitImpulseScale = 0f;
            portraitVelX = portraitVelY = portraitVelScale = 0f;
            portraitShiverTimer = 0f;
            if (microBubbleRow != null) microBubbleRow.gameObject.SetActive(false);
        }

        void FirePortraitImpulse(PortraitImpulseKind kind, float strength = 1f)
        {
            float s = Mathf.Clamp(strength, 0.3f, 1.5f);
            switch (kind)
            {
                case PortraitImpulseKind.Recoil:
                    portraitVelX -= 165f * s;
                    portraitVelY += 48f * s;
                    portraitVelScale -= 0.14f * s;
                    portraitShiverTimer = Mathf.Max(portraitShiverTimer, 0.16f);
                    break;
                case PortraitImpulseKind.Shiver:
                    portraitShiverTimer = Mathf.Max(portraitShiverTimer, 0.24f);
                    portraitVelScale += 0.06f * s;
                    break;
                case PortraitImpulseKind.LeanIn:
                    portraitVelX += 92f * s;
                    portraitVelScale += 0.11f * s;
                    break;
                case PortraitImpulseKind.Nod:
                    portraitVelY -= 85f * s;
                    portraitVelScale += 0.05f * s;
                    break;
            }
        }

        void TickMicroReaction()
        {
            float dt = Mathf.Min(0.05f, Time.unscaledDeltaTime);

            // 1. Update physically-damped portrait spring (stiffness=150, damping=18)
            const float stiffness = 150f;
            const float damping = 18f;
            portraitVelX += (-portraitImpulseX * stiffness - portraitVelX * damping) * dt;
            portraitVelY += (-portraitImpulseY * stiffness - portraitVelY * damping) * dt;
            portraitVelScale += (-portraitImpulseScale * stiffness - portraitVelScale * damping) * dt;
            portraitImpulseX = Mathf.Clamp(portraitImpulseX + portraitVelX * dt, -26f, 22f);
            portraitImpulseY = Mathf.Clamp(portraitImpulseY + portraitVelY * dt, -18f, 18f);
            portraitImpulseScale = Mathf.Clamp(portraitImpulseScale + portraitVelScale * dt, -0.025f, 0.028f);

            float shiverX = 0f;
            if (portraitShiverTimer > 0f)
            {
                portraitShiverTimer = Mathf.Max(0f, portraitShiverTimer - dt);
                shiverX = Mathf.Sin(Time.unscaledTime * 115f) * 4.5f * (portraitShiverTimer / 0.24f);
            }

            if (portrait != null && playerPanel != null && playerPanel.gameObject.activeSelf && !entering && !Closing)
            {
                portrait.anchoredPosition = portraitBasePos + new Vector2(portraitImpulseX + shiverX, portraitImpulseY);
                float scale = Mathf.Max(0.85f, portraitBaseScale + portraitImpulseScale);
                portrait.localScale = Vector3.one * scale;
            }

            // 2. Drive ephemeral thinking bubble while waiting on LLM reply
            if (activeMicroReaction == null) return;

            bool stillWaiting = memory?.Conversations != null && memory.Conversations.Sending && !ScriptedOpen &&
                playerPanel != null && playerPanel.gameObject.activeSelf;
            if (!stillWaiting)
            {
                ClearMicroReaction();
                return;
            }

            float elapsed = Time.unscaledTime - microStartedAt;
            if (elapsed < 0.10f) return;

            EnsureMicroBubble();
            if (microBubbleRow == null) return;

            int dotCount = 1 + ((int)(elapsed * 2.6f) % 3);
            string dots = dotCount == 1 ? " ·" : dotCount == 2 ? " ··" : " ···";
            string cueText = elapsed < 2.4f
                ? activeMicroReaction.ThinkingCue + dots
                : activeMicroReaction.ThinkingCue + "（" + activeMicroReaction.SlowFollowCue + dots + "）";

            bool needLayout = !microBubbleVisible || microBubbleText.text != cueText;
            microBubbleText.text = cueText;
            microBubbleSurface.color = IsDaylight
                ? new Color(DayNpcTint.r, DayNpcTint.g, DayNpcTint.b, 0.82f)
                : new Color(0.92f, 0.94f, 1f, 0.80f);
            microBubbleText.color = IsDaylight
                ? new Color(DayInk.r, DayInk.g, DayInk.b, 0.78f)
                : new Color(BubbleInk.r, BubbleInk.g, BubbleInk.b, 0.78f);

            float fadeIn = Mathf.Clamp01((elapsed - 0.10f) / 0.18f);
            float breathe = 0.88f + 0.12f * Mathf.Sin(elapsed * 3.8f);
            microBubbleGroup.alpha = fadeIn * breathe;

            if (!microBubbleRow.gameObject.activeSelf) microBubbleRow.gameObject.SetActive(true);
            microBubbleVisible = true;
            if (needLayout) RefreshHistoryLayout();
        }

        float LayoutMicroBubble(float width, float y)
        {
            if (microBubbleRow == null || !microBubbleRow.gameObject.activeSelf || activeMicroReaction == null)
                return y;
            microBubbleRow.SetAsLastSibling();
            string shown = microBubbleText.text ?? "";
            float maxWidth = Mathf.Min(520f, width * 0.84f);
            float bubbleWidth = Mathf.Clamp(microBubbleText.GetPreferredValues(shown).x + 68f, 140f, maxWidth);
            float textHeight = Mathf.Max(28f, microBubbleText.GetPreferredValues(shown, bubbleWidth - 68f, 0).y);
            microBubbleRow.anchoredPosition = new Vector2(8f, -y);
            microBubbleRow.sizeDelta = new Vector2(-16f, textHeight + 44f);
            microBubblePanel.sizeDelta = new Vector2(bubbleWidth, textHeight + 44f);
            microBubbleText.rectTransform.sizeDelta = new Vector2(bubbleWidth - 68f, textHeight);
            microBubbleText.ForceMeshUpdate();
            return y + textHeight + 54f;
        }

        string ActiveMicroStatusText()
        {
            if (activeMicroReaction == null) return "对方正在想怎么说…";
            string name = SevenCharacterCatalog.Name(selectedActor);
            if (activeMicroReaction.Tone == DialogueReactionTone.Shock) return name + "神色微动…";
            if (activeMicroReaction.Tone == DialogueReactionTone.Challenge) return name + "停顿了一下…";
            return name + "正在回应…";
        }
    }
}
