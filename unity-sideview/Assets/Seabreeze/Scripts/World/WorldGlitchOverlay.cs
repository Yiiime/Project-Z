using TMPro;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;

namespace Seabreeze
{
    /// <summary>
    /// Couples WorldTensionDirector to both URP 2D Post-Processing Volume (ChromaticAberration,
    /// FilmGrain, Vignette, ColorAdjustments, LensDistortion) and a custom scanline/tear overlay shader.
    /// Completely disabled at Calm tier (zero GPU cost and pixel-identical cozy visuals).
    /// </summary>
    public sealed class WorldGlitchOverlay : MonoBehaviour
    {
        static readonly int PropTension = Shader.PropertyToID("_Tension");
        static readonly int PropBurst = Shader.PropertyToID("_Burst");
        static readonly int PropFlicker = Shader.PropertyToID("_Flicker");
        static readonly int PropUnscaledTime = Shader.PropertyToID("_UnscaledTime");
        static readonly int PropSeed = Shader.PropertyToID("_Seed");

        GameSession session;
        Canvas overlayCanvas;
        RawImage glitchImage;
        Material glitchMaterial;
        TextMeshProUGUI signalStamp;

        Volume postVolume;
        VolumeProfile runtimeProfile;
        ChromaticAberration chromatic;
        Vignette vignette;
        FilmGrain grain;
        ColorAdjustments colorAdjust;
        LensDistortion lens;

        float seed;

        public void Initialize(GameSession owner)
        {
            session = owner;
            BuildVolume();
            BuildOverlayCanvas();
            SetVisualsActive(false);
        }

        void BuildVolume()
        {
            var go = new GameObject("World Anomaly URP Volume");
            go.transform.SetParent(transform, false);
            postVolume = go.AddComponent<Volume>();
            postVolume.isGlobal = true;
            postVolume.priority = 50f;
            postVolume.weight = 0f;

            runtimeProfile = ScriptableObject.CreateInstance<VolumeProfile>();
            runtimeProfile.name = "Seabreeze Runtime Anomaly Profile";

            chromatic = runtimeProfile.Add<ChromaticAberration>(true);
            chromatic.intensity.overrideState = true;
            chromatic.intensity.value = 0f;

            vignette = runtimeProfile.Add<Vignette>(true);
            vignette.color.overrideState = true;
            vignette.color.value = new Color(0.03f, 0.06f, 0.13f, 1f);
            vignette.intensity.overrideState = true;
            vignette.intensity.value = 0f;
            vignette.smoothness.overrideState = true;
            vignette.smoothness.value = 0.42f;

            grain = runtimeProfile.Add<FilmGrain>(true);
            grain.type.overrideState = true;
            grain.type.value = FilmGrainLookup.Medium1;
            grain.intensity.overrideState = true;
            grain.intensity.value = 0f;
            grain.response.overrideState = true;
            grain.response.value = 0.75f;

            colorAdjust = runtimeProfile.Add<ColorAdjustments>(true);
            colorAdjust.saturation.overrideState = true;
            colorAdjust.saturation.value = 0f;
            colorAdjust.contrast.overrideState = true;
            colorAdjust.contrast.value = 0f;
            colorAdjust.colorFilter.overrideState = true;
            colorAdjust.colorFilter.value = Color.white;

            lens = runtimeProfile.Add<LensDistortion>(true);
            lens.intensity.overrideState = true;
            lens.intensity.value = 0f;

            postVolume.profile = runtimeProfile;
        }

        void BuildOverlayCanvas()
        {
            var go = new GameObject("World Anomaly Overlay", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler));
            go.transform.SetParent(transform, false);
            overlayCanvas = go.GetComponent<Canvas>();
            overlayCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
            overlayCanvas.sortingOrder = 140; // Above world/HUD (100), below Dialogue (150) & QuickVerify (2600)
            var scaler = go.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;

            var surfaceGo = new GameObject("Glitch Surface", typeof(RectTransform), typeof(CanvasRenderer), typeof(RawImage));
            surfaceGo.transform.SetParent(go.transform, false);
            var rect = (RectTransform)surfaceGo.transform;
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;

            glitchImage = surfaceGo.GetComponent<RawImage>();
            glitchImage.raycastTarget = false;
            glitchImage.texture = Texture2D.whiteTexture;
            glitchImage.color = Color.white;

            var shader = Resources.Load<Shader>("Atmosphere/WorldAnomalyGlitch");
            if (shader != null && shader.isSupported)
            {
                glitchMaterial = new Material(shader) { name = "World Anomaly Glitch Material" };
                glitchImage.material = glitchMaterial;
            }
            else
            {
                glitchImage.color = Color.clear;
            }

            // Subliminal broadcast corner stamp (only flashes briefly during high-tension bursts)
            var stampGo = new GameObject("Broadcast Signal Stamp", typeof(RectTransform), typeof(TextMeshProUGUI));
            stampGo.transform.SetParent(go.transform, false);
            var sRect = (RectTransform)stampGo.transform;
            sRect.anchorMin = new Vector2(0f, 1f);
            sRect.anchorMax = new Vector2(0f, 1f);
            sRect.pivot = new Vector2(0f, 1f);
            sRect.anchoredPosition = new Vector2(28f, -22f);
            sRect.sizeDelta = new Vector2(460f, 34f);

            signalStamp = stampGo.GetComponent<TextMeshProUGUI>();
            signalStamp.font = Resources.Load<TMP_FontAsset>("Fonts/SeabreezeChinese") ?? TMP_Settings.defaultFontAsset;
            signalStamp.fontSize = 16f;
            signalStamp.characterSpacing = 3.2f;
            signalStamp.color = new Color(0.65f, 0.94f, 1f, 0f);
            signalStamp.raycastTarget = false;
            signalStamp.richText = false;
            signalStamp.text = "";
        }

        void SetVisualsActive(bool active)
        {
            if (overlayCanvas != null && overlayCanvas.enabled != active)
                overlayCanvas.enabled = active;
            if (postVolume != null && postVolume.enabled != active)
                postVolume.enabled = active;
        }

        void LateUpdate()
        {
            var director = WorldTensionDirector.Instance;
            if (director == null || session == null || !session.IsReady || session.IsAtTitle ||
                NativeLiveHost.IsActive || (session.FirstDay != null && session.FirstDay.FilmActive))
            {
                SetVisualsActive(false);
                return;
            }

            float tension = director.EffectiveTension;
            float burst = director.GlitchBurst;
            float flicker = director.StudioFlickerFactor;

            bool anyEffect = tension > 0.02f || burst > 0.01f || flicker > 0.01f;
            if (!anyEffect)
            {
                SetVisualsActive(false);
                return;
            }

            SetVisualsActive(true);

            // 1. Update URP Volume Post-Processing parameters
            float postDrive = Mathf.Clamp01(Mathf.Max(Mathf.InverseLerp(0.18f, 1f, tension), burst * 0.9f));
            postVolume.weight = postDrive > 0.005f ? 1f : 0f;

            // Chromatic aberration spikes sharply during bursts and hums faintly at high tension
            chromatic.intensity.value = Mathf.Clamp01(Mathf.InverseLerp(0.35f, 1f, tension) * 0.24f + burst * 0.72f);

            // Studio vignette & subtle cold desaturation as Truman dome feels sterile
            float coldShift = Mathf.InverseLerp(0.35f, 1f, tension);
            vignette.intensity.value = Mathf.Clamp(coldShift * 0.28f + burst * 0.14f, 0f, 0.45f);
            grain.intensity.value = Mathf.Clamp(Mathf.InverseLerp(0.20f, 1f, tension) * 0.26f + burst * 0.35f, 0f, 0.65f);
            colorAdjust.saturation.value = -(coldShift * 18f + burst * 16f);
            colorAdjust.contrast.value = coldShift * 8f + burst * 10f;
            colorAdjust.colorFilter.value = Color.Lerp(Color.white, new Color(0.88f, 0.95f, 1f, 1f), coldShift * 0.45f + flicker * 0.35f);
            lens.intensity.value = -(burst * 0.09f);

            // 2. Update custom scanline/tear shader overlay
            if (glitchMaterial != null)
            {
                if (burst > 0.02f) seed += Time.unscaledDeltaTime * 3.7f;
                glitchMaterial.SetFloat(PropTension, tension);
                glitchMaterial.SetFloat(PropBurst, burst);
                glitchMaterial.SetFloat(PropFlicker, flicker);
                glitchMaterial.SetFloat(PropUnscaledTime, Time.unscaledTime);
                glitchMaterial.SetFloat(PropSeed, seed);
            }

            // 3. Subliminal broadcast corner stamp
            if (signalStamp != null)
            {
                string stamp = director.ActiveSignalStamp;
                bool showStamp = !string.IsNullOrEmpty(stamp) && (burst > 0.12f || tension >= 0.45f);
                if (showStamp)
                {
                    signalStamp.text = stamp;
                    float jitterX = Mathf.Sin(Time.unscaledTime * 85f) * burst * 4f;
                    signalStamp.rectTransform.anchoredPosition = new Vector2(28f + jitterX, -22f);
                    float a = Mathf.Clamp01(0.35f + burst * 0.55f);
                    signalStamp.color = stamp.Contains("ALERT") || stamp.Contains("CRACK")
                        ? new Color(1f, 0.45f, 0.52f, a)
                        : new Color(0.68f, 0.95f, 1f, a);
                }
                else if (signalStamp.color.a > 0f)
                {
                    signalStamp.text = "";
                    signalStamp.color = new Color(0.68f, 0.95f, 1f, 0f);
                }
            }
        }

        void OnDestroy()
        {
            if (glitchMaterial != null) Destroy(glitchMaterial);
            if (runtimeProfile != null) Destroy(runtimeProfile);
        }
    }
}
