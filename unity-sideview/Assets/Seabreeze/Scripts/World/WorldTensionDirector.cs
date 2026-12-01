using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace Seabreeze
{
    public enum TensionTier
    {
        Calm = 0,
        Uneasy = 1,
        Cracking = 2,
        Critical = 3
    }

    public enum AnomalyPulseKind
    {
        ScanlineTear,
        StudioFlicker,
        SignalSpike,
        CognitiveCrack,
        SensitiveTopic
    }

    /// <summary>
    /// Central mind-to-world sensory signal hub for Pillar 7 (and future Pillars 2 & 3).
    /// Reads real MemoryLab world_suspicion / actor emotions from checkpoints, tracks CompanyAlert,
    /// and drives URP glitch overlays, studio lighting flickers, audio electrical hum, BGM tape-wow,
    /// and subtle camera impulses. Strictly zero artifacts at Calm tier so Day 0-1 stays pristine.
    /// </summary>
    public sealed class WorldTensionDirector : MonoBehaviour
    {
        public static WorldTensionDirector Instance { get; private set; }

        static readonly string[] SignalStamps =
        {
            "CAM-03  //  SIGNAL DRIFT",
            "X-CORP  //  MONITOR FEED",
            "CH-07  //  SYNC ERR 0x7F",
            "STAGE-DOME  //  LAMP DIP",
            "REC ●  //  ARCHIVE LOCK"
        };

        GameSession session;
        string parsedCheckpoint = "";
        string parsedWorldId = "";
        readonly Dictionary<string, int> lastActorSuspicion = new Dictionary<string, int>(StringComparer.Ordinal);
        readonly Dictionary<string, string> actorEmotions = new Dictionary<string, string>(StringComparer.Ordinal);

        float zSuspicion;
        float maxActorSuspicion;
        float meanActorSuspicion;
        bool hasVerifiedCrack;

        float dialogueSpike;
        float glitchBurst;
        float studioFlicker;
        float shakePower;
        float shakePhase;
        float nextAmbientAnomalyAt;
        float stampExpiresAt;
        string activeSignalStamp = "";
        float debugOverride = -1f;
        float smoothedTension;
        int stampCursor;

        public event Action<float, AnomalyPulseKind> PulseTriggered;

        public float ZSuspicion => zSuspicion;
        public float MaxActorSuspicion => maxActorSuspicion;
        public float MeanActorSuspicion => meanActorSuspicion;
        public float CompanyAlert => session?.State != null ? Mathf.Clamp(session.State.companyAlert, 0f, 100f) : 0f;
        public float DebugOverride => debugOverride;
        public bool IsDebugOverridden => debugOverride >= 0f;
        public float RawTension => ComputeRawTension();
        public float EffectiveTension => smoothedTension;
        public TensionTier CurrentTier => ClassifyTier(smoothedTension);
        public float GlitchBurst => glitchBurst;
        public float StudioFlickerFactor => studioFlicker;
        public Vector2 CameraShakeOffset { get; private set; }
        public string ActiveSignalStamp => Time.unscaledTime < stampExpiresAt ? activeSignalStamp : "";
        public bool HasVerifiedCrack => hasVerifiedCrack;

        public static string TierLabel(TensionTier tier)
        {
            switch (tier)
            {
                case TensionTier.Uneasy: return "异样";
                case TensionTier.Cracking: return "裂痕";
                case TensionTier.Critical: return "失控";
                default: return "平静";
            }
        }

        public static TensionTier ClassifyTier(float normalized)
        {
            if (normalized >= 0.75f) return TensionTier.Critical;
            if (normalized >= 0.45f) return TensionTier.Cracking;
            if (normalized >= 0.20f) return TensionTier.Uneasy;
            return TensionTier.Calm;
        }

        public void Initialize(GameSession owner)
        {
            if (Instance != null && Instance != this)
            {
                Destroy(this);
                return;
            }
            Instance = this;
            session = owner;
            nextAmbientAnomalyAt = Time.unscaledTime + 12f;
        }

        void OnEnable()
        {
            if (Instance == null) Instance = this;
        }

        void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        public void SetDebugOverride(float normalizedLevel)
        {
            debugOverride = normalizedLevel < 0f ? -1f : Mathf.Clamp01(normalizedLevel);
            if (debugOverride >= 0f)
            {
                smoothedTension = debugOverride;
                nextAmbientAnomalyAt = Time.unscaledTime + (debugOverride >= 0.75f ? 3.5f : debugOverride >= 0.45f ? 7f : 14f);
                if (debugOverride >= 0.20f)
                    TriggerAnomalyPulse(Mathf.Lerp(0.32f, 0.92f, debugOverride),
                        debugOverride >= 0.45f ? AnomalyPulseKind.ScanlineTear : AnomalyPulseKind.StudioFlicker);
            }
            else
            {
                glitchBurst = 0f;
                studioFlicker = 0f;
                stampExpiresAt = 0f;
            }
        }

        public void SetCompanyAlert(float value)
        {
            if (session?.State == null) return;
            session.State.companyAlert = Mathf.Clamp(value, 0f, 100f);
            session.NotifyChanged();
            session.Save();
        }

        public void AddCompanyAlert(float delta, string reason = null)
        {
            if (session?.State == null || Mathf.Approximately(delta, 0f)) return;
            float before = session.State.companyAlert;
            session.State.companyAlert = Mathf.Clamp(before + delta, 0f, 100f);
            if (delta > 0f)
            {
                float pulse = Mathf.Clamp(0.28f + delta * 0.025f, 0.28f, 0.95f);
                TriggerAnomalyPulse(pulse, AnomalyPulseKind.SignalSpike,
                    string.IsNullOrEmpty(reason) ? "X-CORP  //  ALERT +" + Mathf.RoundToInt(delta) : reason);
            }
            session.NotifyChanged();
            session.Save();
        }

        public void NotifySensitiveUtterance(string actorId, float severity, string reason = null)
        {
            if (session == null || session.IsAtTitle) return;
            if (session.FirstDay != null && session.FirstDay.Active) return;
            float clamped = Mathf.Clamp01(severity);
            dialogueSpike = Mathf.Max(dialogueSpike, clamped * 0.42f);
            if (clamped >= 0.45f)
            {
                string stamp = string.IsNullOrEmpty(reason)
                    ? (actorId == "zhou_bobo" ? "X-CORP  //  DIRECT PROBE" : "SIGNAL  //  COGNITIVE DRIFT")
                    : reason;
                TriggerAnomalyPulse(Mathf.Lerp(0.26f, 0.68f, clamped), AnomalyPulseKind.SensitiveTopic, stamp);
            }
        }

        public void NotifyCheckpointEmotion(string actorId, string emotion)
        {
            if (string.IsNullOrEmpty(actorId) || string.IsNullOrEmpty(emotion)) return;
            actorEmotions[actorId] = emotion;
            string e = emotion.Trim().ToLowerInvariant();
            if (e == "shocked" || e == "scared")
            {
                dialogueSpike = Mathf.Max(dialogueSpike, 0.34f);
                TriggerAnomalyPulse(0.42f, AnomalyPulseKind.CognitiveCrack, "BIO-SYNC  //  STRESS SPIKE");
            }
            else if (e == "tense" || e == "anxious" || e == "angry")
            {
                dialogueSpike = Mathf.Max(dialogueSpike, 0.18f);
            }
        }

        public void TriggerAnomalyPulse(float intensity, AnomalyPulseKind kind, string customStamp = null)
        {
            float power = Mathf.Clamp01(intensity);
            if (power <= 0.01f) return;

            switch (kind)
            {
                case AnomalyPulseKind.StudioFlicker:
                    studioFlicker = Mathf.Max(studioFlicker, power);
                    glitchBurst = Mathf.Max(glitchBurst, power * 0.35f);
                    shakePower = Mathf.Max(shakePower, power * 0.03f);
                    break;
                case AnomalyPulseKind.CognitiveCrack:
                case AnomalyPulseKind.SignalSpike:
                    glitchBurst = Mathf.Max(glitchBurst, power);
                    studioFlicker = Mathf.Max(studioFlicker, power * 0.72f);
                    shakePower = Mathf.Max(shakePower, power * 0.085f);
                    break;
                case AnomalyPulseKind.SensitiveTopic:
                    glitchBurst = Mathf.Max(glitchBurst, power * 0.75f);
                    studioFlicker = Mathf.Max(studioFlicker, power * 0.55f);
                    shakePower = Mathf.Max(shakePower, power * 0.045f);
                    break;
                default: // ScanlineTear
                    glitchBurst = Mathf.Max(glitchBurst, power);
                    studioFlicker = Mathf.Max(studioFlicker, power * 0.30f);
                    shakePower = Mathf.Max(shakePower, power * 0.06f);
                    break;
            }

            if (power >= 0.32f || !string.IsNullOrEmpty(customStamp))
            {
                activeSignalStamp = !string.IsNullOrEmpty(customStamp)
                    ? customStamp
                    : SignalStamps[(stampCursor++) % SignalStamps.Length];
                stampExpiresAt = Time.unscaledTime + Mathf.Lerp(0.16f, 0.42f, power);
            }

            AmbientAudio.Instance?.PlayStaticBurst(power, kind);
            PulseTriggered?.Invoke(power, kind);
        }

        public string GetActorEmotion(string actorId)
        {
            return !string.IsNullOrEmpty(actorId) && actorEmotions.TryGetValue(actorId, out string e) ? e : "relaxed";
        }

        float ComputeRawTension()
        {
            if (debugOverride >= 0f) return debugOverride;
            if (session == null || !session.IsReady || session.IsAtTitle) return 0f;
            if (session.FirstDay != null && session.FirstDay.Active) return 0f;

            // Weighted fusion of Z's cognitive suspicion, island-wide suspicion, company alert, and transient dialogue spikes.
            float zNorm = Mathf.Clamp01(zSuspicion / 100f);
            float maxNorm = Mathf.Clamp01(maxActorSuspicion / 100f);
            float alertNorm = Mathf.Clamp01(CompanyAlert / 100f);
            float crackBonus = hasVerifiedCrack ? 0.18f : 0f;
            float baseTension = Mathf.Max(
                zNorm * 0.72f + maxNorm * 0.28f,
                alertNorm * 0.92f,
                (zNorm * 0.45f + alertNorm * 0.55f));
            return Mathf.Clamp01(baseTension + crackBonus + dialogueSpike);
        }

        void Update()
        {
            float dt = Time.unscaledDeltaTime;
            SyncFromCheckpoint();

            bool suppressed = session == null || !session.IsReady || session.IsAtTitle ||
                NativeLiveHost.IsActive || (session.FirstDay != null && session.FirstDay.FilmActive);

            float target = suppressed ? 0f : ComputeRawTension();
            float smoothSpeed = target > smoothedTension ? 2.6f : 1.15f;
            smoothedTension = Mathf.MoveTowards(smoothedTension, target, dt * smoothSpeed);

            dialogueSpike = Mathf.MoveTowards(dialogueSpike, 0f, dt * 0.055f);
            glitchBurst = Mathf.MoveTowards(glitchBurst, 0f, dt * 2.4f);
            studioFlicker = Mathf.MoveTowards(studioFlicker, 0f, dt * 3.1f);
            shakePower = Mathf.MoveTowards(shakePower, 0f, dt * 0.42f);

            if (shakePower > 0.0005f && !suppressed)
            {
                shakePhase += dt * 78f;
                CameraShakeOffset = new Vector2(
                    Mathf.Sin(shakePhase * 1.31f) * shakePower,
                    Mathf.Cos(shakePhase * 1.97f) * shakePower * 0.65f);
            }
            else
            {
                CameraShakeOffset = Vector2.zero;
            }

            if (suppressed) return;
            TickAmbientAnomalies();
        }

        void TickAmbientAnomalies()
        {
            var tier = CurrentTier;
            if (tier == TensionTier.Calm) return;
            if (Time.unscaledTime < nextAmbientAnomalyAt) return;

            if (tier == TensionTier.Uneasy)
            {
                nextAmbientAnomalyAt = Time.unscaledTime + UnityEngine.Random.Range(24f, 40f);
                var kind = UnityEngine.Random.value < 0.55f ? AnomalyPulseKind.StudioFlicker : AnomalyPulseKind.ScanlineTear;
                TriggerAnomalyPulse(UnityEngine.Random.Range(0.20f, 0.34f), kind);
            }
            else if (tier == TensionTier.Cracking)
            {
                nextAmbientAnomalyAt = Time.unscaledTime + UnityEngine.Random.Range(11f, 20f);
                var kind = UnityEngine.Random.value < 0.38f ? AnomalyPulseKind.StudioFlicker : AnomalyPulseKind.ScanlineTear;
                TriggerAnomalyPulse(UnityEngine.Random.Range(0.42f, 0.68f), kind);
            }
            else
            {
                nextAmbientAnomalyAt = Time.unscaledTime + UnityEngine.Random.Range(4.5f, 9.5f);
                var kind = UnityEngine.Random.value < 0.30f ? AnomalyPulseKind.StudioFlicker : AnomalyPulseKind.SignalSpike;
                TriggerAnomalyPulse(UnityEngine.Random.Range(0.68f, 0.96f), kind);
            }
        }

        void SyncFromCheckpoint()
        {
            string worldId = session?.State?.memory?.worldId ?? "";
            string cp = session?.State?.memory?.checkpoint ?? "";
            if (worldId != parsedWorldId)
            {
                parsedWorldId = worldId;
                parsedCheckpoint = "";
                lastActorSuspicion.Clear();
                actorEmotions.Clear();
                zSuspicion = 0f;
                maxActorSuspicion = 0f;
                meanActorSuspicion = 0f;
                hasVerifiedCrack = false;
            }
            if (cp == parsedCheckpoint) return;
            parsedCheckpoint = cp;
            if (string.IsNullOrEmpty(cp)) return;

            try
            {
                var root = JObject.Parse(cp);
                var actors = root["world"]?["actors"] as JObject;
                if (actors == null) return;

                float sum = 0f, max = 0f, zVal = 0f;
                int count = 0;
                int biggestJump = 0;
                string jumpedActor = null;

                foreach (var prop in actors.Properties())
                {
                    var info = prop.Value?["info"] as JObject;
                    if (info == null) continue;
                    string emotion = (string)info["emotion"];
                    if (!string.IsNullOrEmpty(emotion)) actorEmotions[prop.Name] = emotion;

                    int susp = (int?)info["world_suspicion"] ?? 0;
                    if (lastActorSuspicion.TryGetValue(prop.Name, out int prev) && susp > prev)
                    {
                        int jump = susp - prev;
                        if (jump > biggestJump)
                        {
                            biggestJump = jump;
                            jumpedActor = prop.Name;
                        }
                    }
                    lastActorSuspicion[prop.Name] = susp;

                    if (prop.Name == "z") zVal = susp;
                    if (susp > max) max = susp;
                    sum += susp;
                    count++;
                }

                zSuspicion = zVal;
                maxActorSuspicion = max;
                meanActorSuspicion = count > 0 ? sum / count : 0f;

                var narrated = root["world"]?["zNarrated"] as JArray;
                hasVerifiedCrack = false;
                if (narrated != null)
                {
                    foreach (var item in narrated)
                    {
                        if ((string)item?["id"] == "conflicting_evidence")
                        {
                            hasVerifiedCrack = true;
                            break;
                        }
                    }
                }

                // Trigger a visceral cognitive-crack shimmer whenever an actor's suspicion genuinely rises!
                if (biggestJump >= 3 && !session.IsAtTitle && !(session.FirstDay?.Active ?? false))
                {
                    float power = Mathf.Clamp(0.32f + biggestJump * 0.04f, 0.32f, 0.85f);
                    string stamp = jumpedActor == "z" ? "Z-01  //  COGNITIVE CRACK" : "ANOMALY  //  SUSPICION +" + biggestJump;
                    TriggerAnomalyPulse(power, AnomalyPulseKind.CognitiveCrack, stamp);
                }
            }
            catch
            {
                // Ignore partial/malformed checkpoint text without disturbing gameplay.
            }
        }
    }
}
