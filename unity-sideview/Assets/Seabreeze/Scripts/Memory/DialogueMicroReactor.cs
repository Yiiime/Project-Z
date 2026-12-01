using System;

namespace Seabreeze
{
    public enum DialogueReactionTone
    {
        Neutral = 0,
        Curious = 1,
        Warm = 2,
        Sensitive = 3,
        Challenge = 4,
        Shock = 5
    }

    public enum PortraitImpulseKind
    {
        None = 0,
        Nod = 1,
        LeanIn = 2,
        Recoil = 3,
        Shiver = 4
    }

    public sealed class MicroReaction
    {
        public DialogueReactionTone Tone;
        public string Expression;
        public PortraitImpulseKind Impulse;
        public string ThinkingCue;
        public string SlowFollowCue;
        public float TensionSeverity;
        public bool IsSensitiveProbe;
        public string TensionReason;
    }

    /// <summary>
    /// Zero-latency (<1ms) local fast-brain classifier inspired by PIANO dual-speed architecture.
    /// Produces strictly ephemeral presentation cues (Live2D micro-expression, spring impulse,
    /// acoustic cue, and brief in-character thinking cue) during LLM generation latency.
    /// NEVER writes to MemoryLab, NEVER creates facts or promises, and NEVER mutates game state.
    /// </summary>
    public static class DialogueMicroReactor
    {
        static int variantCursor;

        static readonly string[] GlobalTrumanKeywords =
        {
            "ai", "人工智能", "主播岛", "直播岛", "摄影棚", "楚门", "演戏", "演员", "剧本",
            "替换", "替身", "luna", "露娜", "销毁", "关机", "归档", "抹除", "重置",
            "监控", "摄像头", "窃听", "软禁", "逃跑", "逃离", "离岛", "出逃",
            "x公司", "幕后", "夺权", "创造者", "yly", "假的", "真相", "谎言"
        };

        static readonly string[] ChallengeKeywords =
        {
            "骗", "撒谎", "瞒", "隐瞒", "嘴硬", "装傻", "不对劲", "矛盾", "对不上",
            "证据", "物证", "照片", "单据", "解释", "坦白", "说实话", "别躲", "质问"
        };

        static readonly string[] SensitiveKeywords =
        {
            "对不起", "抱歉", "难过", "害怕", "担心", "伤心", "哭", "孤单", "别怕",
            "陪你", "相信我", "承诺", "约定", "离开", "告别", "舍不得", "自由", "梦想"
        };

        static readonly string[] WarmKeywords =
        {
            "谢谢", "开心", "喜欢", "好看", "好听", "辛苦", "晚安", "点歌", "唱歌",
            "拍照", "一起去", "同行", "散步", "真棒", "不错", "好吃", "好喝", "咖啡", "花"
        };

        static readonly string[] CuriousKeywords =
        {
            "?", "？", "为什么", "怎么", "哪里", "在哪", "是谁", "什么时候", "真的吗",
            "记得", "听说", "帮忙", "委托", "聊聊", "干嘛", "在忙"
        };

        public static MicroReaction AnalyzeUtterance(string actorId, string text)
        {
            string id = (actorId ?? "").Trim().ToLowerInvariant();
            string raw = (text ?? "").Trim();
            string lower = raw.ToLowerInvariant();

            DialogueReactionTone tone = DialogueReactionTone.Neutral;
            float tension = 0f;
            bool sensitiveProbe = false;
            string reason = null;

            if (MatchesAny(lower, GlobalTrumanKeywords) || MatchesActorSecret(id, lower))
            {
                tone = DialogueReactionTone.Shock;
                tension = id == "zhou_bobo" || id == "z" || id == "liyuan" ? 0.72f : 0.52f;
                sensitiveProbe = true;
                reason = id == "zhou_bobo" ? "X-CORP  //  DIRECT PROBE" : "SIGNAL  //  COGNITIVE DRIFT";
            }
            else if (MatchesAny(lower, ChallengeKeywords))
            {
                tone = DialogueReactionTone.Challenge;
                tension = id == "zhou_bobo" ? 0.48f : 0.28f;
                sensitiveProbe = id == "zhou_bobo";
                reason = id == "zhou_bobo" ? "X-CORP  //  AUDIT FLAG" : null;
            }
            else if (MatchesAny(lower, SensitiveKeywords))
            {
                tone = DialogueReactionTone.Sensitive;
            }
            else if (MatchesAny(lower, WarmKeywords))
            {
                tone = DialogueReactionTone.Warm;
            }
            else if (MatchesAny(lower, CuriousKeywords))
            {
                tone = DialogueReactionTone.Curious;
            }

            return BuildReaction(id, tone, tension, sensitiveProbe, reason);
        }

        /// <summary>
        /// Ready-made Pillar 2 hook: instant physical reaction when player flashes photo/item evidence.
        /// </summary>
        public static MicroReaction AnalyzeEvidencePresentation(string actorId, string evidenceId, bool highImpact = true)
        {
            string id = (actorId ?? "").Trim().ToLowerInvariant();
            var tone = highImpact ? DialogueReactionTone.Shock : DialogueReactionTone.Curious;
            float tension = highImpact ? 0.82f : 0.30f;
            string reason = highImpact ? "EVIDENCE  //  FACT CONFRONTATION" : null;
            var reaction = BuildReaction(id, tone, tension, highImpact, reason);
            if (highImpact)
                reaction.ThinkingCue = id == "zhou_bobo" ? "……这张东西，你在哪拍的。" : id == "liyuan" ? "……你怎么会有这个。" : "……等一下，这是……";
            return reaction;
        }

        static bool MatchesActorSecret(string actorId, string lower)
        {
            switch (actorId)
            {
                case "xiaoxiaoqing":
                    return MatchesAny(lower, new[] { "压花册", "采购单", "双手", "断手", "浇花", "旧雏菊", "雏菊", "活物" });
                case "liting":
                    return MatchesAny(lower, new[] { "饼干盒", "出行清单", "旧收音机", "庭子", "受够", "船棚", "船钥匙", "当年出海" });
                case "zhengyi":
                    return MatchesAny(lower, new[] { "色盲", "色弱", "色觉", "信号枪", "抢劫", "假警察", "真警察", "交易" });
                case "liyuan":
                    return MatchesAny(lower, new[] { "yly", "原负责人", "架空", "夜里浇水", "浇花", "旧地图" });
                case "zhou_bobo":
                    return MatchesAny(lower, new[] { "yly", "架空", "采购单", "压花册", "色觉", "第二代", "控制" });
                case "axing":
                    return MatchesAny(lower, new[] { "监控室", "日志", "总闸", "断电", "错过那班船", "备用电源", "通道" });
                case "linxu":
                    return MatchesAny(lower, new[] { "女儿", "出航", "燃料", "救生衣", "接应", "开船走" });
                default:
                    return false;
            }
        }

        static bool MatchesAny(string text, string[] keywords)
        {
            if (string.IsNullOrEmpty(text)) return false;
            for (int i = 0; i < keywords.Length; i++)
                if (text.IndexOf(keywords[i], StringComparison.Ordinal) >= 0) return true;
            return false;
        }

        static MicroReaction BuildReaction(string actorId, DialogueReactionTone tone, float tension, bool sensitiveProbe, string reason)
        {
            int pick = Math.Abs(variantCursor++);
            string expr = ResolveExpression(actorId, tone);
            var impulse = ResolveImpulse(actorId, tone);
            string cue = ResolveThinkingCue(actorId, tone, pick);
            string slowCue = ResolveSlowFollowCue(actorId, tone);

            return new MicroReaction
            {
                Tone = tone,
                Expression = expr,
                Impulse = impulse,
                ThinkingCue = cue,
                SlowFollowCue = slowCue,
                TensionSeverity = tension,
                IsSensitiveProbe = sensitiveProbe,
                TensionReason = reason
            };
        }

        static PortraitImpulseKind ResolveImpulse(string actorId, DialogueReactionTone tone)
        {
            switch (tone)
            {
                case DialogueReactionTone.Shock:
                    return actorId == "zhou_bobo" ? PortraitImpulseKind.Shiver : PortraitImpulseKind.Recoil;
                case DialogueReactionTone.Challenge:
                    return PortraitImpulseKind.Shiver;
                case DialogueReactionTone.Curious:
                    return PortraitImpulseKind.LeanIn;
                case DialogueReactionTone.Warm:
                    return PortraitImpulseKind.Nod;
                case DialogueReactionTone.Sensitive:
                    return PortraitImpulseKind.LeanIn;
                default:
                    return PortraitImpulseKind.Nod;
            }
        }

        // All expression keys strictly match portrait-expressions.json per actor.
        static string ResolveExpression(string actorId, DialogueReactionTone tone)
        {
            switch (actorId)
            {
                case "z":
                    switch (tone)
                    {
                        case DialogueReactionTone.Shock: return "surprise";
                        case DialogueReactionTone.Challenge: return "serious";
                        case DialogueReactionTone.Sensitive: return "shy";
                        case DialogueReactionTone.Warm: return "happy";
                        case DialogueReactionTone.Curious: return "starry_curious";
                        default: return "neutral";
                    }
                case "zhou_bobo":
                    return (tone == DialogueReactionTone.Shock || tone == DialogueReactionTone.Challenge)
                        ? "gloom"
                        : "neutral";
                case "liting":
                    switch (tone)
                    {
                        case DialogueReactionTone.Shock: return "surprise";
                        case DialogueReactionTone.Challenge: return "troubled";
                        case DialogueReactionTone.Sensitive: return "sigh";
                        case DialogueReactionTone.Warm: return "smile";
                        case DialogueReactionTone.Curious: return "starry_curious";
                        default: return "neutral";
                    }
                case "xiaoxiaoqing":
                    switch (tone)
                    {
                        case DialogueReactionTone.Shock: return "shock";
                        case DialogueReactionTone.Challenge: return "angry";
                        case DialogueReactionTone.Sensitive: return "surprise";
                        case DialogueReactionTone.Warm: return "smile";
                        case DialogueReactionTone.Curious: return "question";
                        default: return "neutral";
                    }
                case "zhengyi":
                    switch (tone)
                    {
                        case DialogueReactionTone.Shock: return "shock";
                        case DialogueReactionTone.Challenge: return "puzzled";
                        case DialogueReactionTone.Sensitive: return "surprise";
                        case DialogueReactionTone.Warm: return "smile";
                        case DialogueReactionTone.Curious: return "curious";
                        default: return "neutral";
                    }
                case "axing":
                    switch (tone)
                    {
                        case DialogueReactionTone.Shock: return "surprise";
                        case DialogueReactionTone.Challenge: return "puzzled";
                        case DialogueReactionTone.Sensitive: return "sigh";
                        case DialogueReactionTone.Warm: return "smile";
                        case DialogueReactionTone.Curious: return "puzzled";
                        default: return "neutral";
                    }
                case "linxu":
                    switch (tone)
                    {
                        case DialogueReactionTone.Shock:
                        case DialogueReactionTone.Challenge: return "troubled";
                        case DialogueReactionTone.Sensitive: return "sigh";
                        case DialogueReactionTone.Warm: return "smile";
                        default: return "neutral";
                    }
                case "liyuan":
                    return tone == DialogueReactionTone.Warm ? "smile" : "neutral";
                default:
                    return "neutral";
            }
        }

        static string Pick(int seed, params string[] items) => items[seed % items.Length];

        static string ResolveThinkingCue(string actorId, DialogueReactionTone tone, int seed)
        {
            switch (actorId)
            {
                case "z":
                    switch (tone)
                    {
                        case DialogueReactionTone.Shock: return Pick(seed, "……诶？等一下", "等等，你刚刚说——");
                        case DialogueReactionTone.Challenge: return Pick(seed, "唔，你听我说", "等一下……");
                        case DialogueReactionTone.Warm: return Pick(seed, "嗯哼，我想想", "嘿，稍等一下");
                        case DialogueReactionTone.Curious: return Pick(seed, "嗯？让我想想", "哦？稍等");
                        case DialogueReactionTone.Sensitive: return Pick(seed, "……嗯", "等我缓一下");
                        default: return Pick(seed, "嗯……", "我想想");
                    }
                case "zhou_bobo":
                    switch (tone)
                    {
                        case DialogueReactionTone.Shock:
                        case DialogueReactionTone.Challenge: return Pick(seed, "……哦？", "……慢点说");
                        default: return Pick(seed, "嗯，我在听", "唔……");
                    }
                case "liting":
                    switch (tone)
                    {
                        case DialogueReactionTone.Shock: return Pick(seed, "……什么？", "……你先等等");
                        case DialogueReactionTone.Challenge: return Pick(seed, "……啧", "……行");
                        case DialogueReactionTone.Warm: return Pick(seed, "……哦", "嗯");
                        default: return Pick(seed, "……", "稍等");
                    }
                case "xiaoxiaoqing":
                    switch (tone)
                    {
                        case DialogueReactionTone.Shock: return Pick(seed, "等等，你说什么？", "啊？等一下");
                        case DialogueReactionTone.Challenge: return Pick(seed, "喂，先等等", "慢着……");
                        case DialogueReactionTone.Warm: return Pick(seed, "嘿，等一下", "嗯哼");
                        default: return Pick(seed, "我想想", "嗯？");
                    }
                case "zhengyi":
                    switch (tone)
                    {
                        case DialogueReactionTone.Shock: return Pick(seed, "啊？你等会儿——", "天哪，等等");
                        case DialogueReactionTone.Challenge: return Pick(seed, "诶？你先说清", "等下……");
                        case DialogueReactionTone.Warm: return Pick(seed, "哈哈，稍等", "对啊，等等");
                        default: return Pick(seed, "我想想看", "嗯……");
                    }
                case "axing":
                    switch (tone)
                    {
                        case DialogueReactionTone.Shock: return Pick(seed, "……等下", "别急，我想想");
                        case DialogueReactionTone.Curious: return Pick(seed, "我捋一下", "稍等");
                        default: return Pick(seed, "嗯，我想想", "稍等");
                    }
                case "linxu":
                    switch (tone)
                    {
                        case DialogueReactionTone.Shock:
                        case DialogueReactionTone.Challenge: return Pick(seed, "……停一下", "慢点，容我想想");
                        default: return Pick(seed, "嗯，我听着", "容我想想");
                    }
                case "liyuan":
                    return tone == DialogueReactionTone.Warm ? "……嗯" : "……";
                default:
                    return "……";
            }
        }

        static string ResolveSlowFollowCue(string actorId, DialogueReactionTone tone)
        {
            if (tone == DialogueReactionTone.Shock || tone == DialogueReactionTone.Challenge)
                return actorId == "liyuan" ? "……仍在斟酌" : "正在认真措辞";
            return actorId == "liyuan" ? "……" : "正在组织回复";
        }
    }
}
