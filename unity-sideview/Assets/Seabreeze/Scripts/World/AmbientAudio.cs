using UnityEngine;

namespace Seabreeze
{
    public class AmbientAudio : MonoBehaviour
    {
        public static AmbientAudio Instance { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() { Instance = null; }

        AudioSource ocean, steps, studioHum, staticBurst, reactionCue, shutterCue, wallMurmur;
        AudioClip[] reactionClips;
        AudioClip shutterClip, evidenceChimeClip, murmurTickClip;
        float foot, wallMurmurTarget;

        public void Initialize()
        {
            if (Instance != null && Instance != this) { Destroy(this); return; }
            Instance = this;
            ocean = gameObject.AddComponent<AudioSource>();
            ocean.clip = MakeOcean();
            ocean.loop = true;
            ocean.volume = .15f;
            ocean.Play();

            steps = gameObject.AddComponent<AudioSource>();
            steps.clip = MakeStep();
            steps.volume = .075f;

            // Studio electrical hum (55/110Hz + faint fluorescent hiss) — strictly silent at Calm tier.
            studioHum = gameObject.AddComponent<AudioSource>();
            studioHum.clip = MakeStudioHum();
            studioHum.loop = true;
            studioHum.volume = 0f;
            studioHum.Play();

            staticBurst = gameObject.AddComponent<AudioSource>();
            staticBurst.clip = MakeStaticBurst();
            staticBurst.playOnAwake = false;
            staticBurst.volume = 0f;

            reactionCue = gameObject.AddComponent<AudioSource>();
            reactionCue.playOnAwake = false;
            reactionCue.volume = 0.08f;
            reactionClips = new[]
            {
                MakeReactionClip(0), // Neutral: soft paper/breath brush
                MakeReactionClip(1), // Curious: light airy upward harmonic
                MakeReactionClip(2), // Warm: gentle warm pluck
                MakeReactionClip(3), // Sensitive: muted low resonance
                MakeReactionClip(4), // Challenge: crisp wooden double-tap
                MakeReactionClip(5), // Shock: tight low pulse + breath shimmer
            };

            shutterCue = gameObject.AddComponent<AudioSource>();
            shutterCue.playOnAwake = false;
            shutterClip = MakeCameraShutter();
            evidenceChimeClip = MakeEvidenceLockChime();
            murmurTickClip = MakeMurmurTick();

            // Muffled through-wall voice murmur loop (silent unless near an occupied room wall)
            wallMurmur = gameObject.AddComponent<AudioSource>();
            wallMurmur.clip = MakeWallMurmurLoop();
            wallMurmur.loop = true;
            wallMurmur.volume = 0f;
            wallMurmur.Play();
        }

        void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        public void PlayCameraShutter(bool isEvidence)
        {
            if (shutterCue == null) return;
            if (shutterClip != null)
            {
                shutterCue.pitch = Random.Range(0.97f, 1.04f);
                shutterCue.PlayOneShot(shutterClip, 0.22f);
            }
            if (isEvidence && evidenceChimeClip != null)
            {
                shutterCue.pitch = 1f;
                shutterCue.PlayOneShot(evidenceChimeClip, 0.14f);
            }
        }

        public void SetWallMurmur(float normalizedProximity)
        {
            wallMurmurTarget = Mathf.Clamp01(normalizedProximity);
        }

        public void PlayMurmurTick(float pitch = 1f)
        {
            if (shutterCue == null || murmurTickClip == null) return;
            shutterCue.pitch = Mathf.Clamp(pitch, 0.72f, 1.35f);
            shutterCue.PlayOneShot(murmurTickClip, 0.11f);
        }

        public void PlayStaticBurst(float power, AnomalyPulseKind kind)
        {
            if (staticBurst == null || staticBurst.clip == null || power <= 0.02f) return;
            float vol = Mathf.Clamp(power * (kind == AnomalyPulseKind.StudioFlicker ? 0.075f : 0.135f), 0.02f, 0.145f);
            staticBurst.pitch = kind == AnomalyPulseKind.StudioFlicker
                ? Random.Range(0.68f, 0.88f)
                : Random.Range(0.92f, 1.32f);
            staticBurst.panStereo = Random.Range(-0.28f, 0.28f);
            staticBurst.PlayOneShot(staticBurst.clip, vol);
        }

        public void PlayReactionCue(int toneIndex, float intensity = 1f)
        {
            if (reactionCue == null || reactionClips == null || reactionClips.Length == 0) return;
            int idx = Mathf.Clamp(toneIndex, 0, reactionClips.Length - 1);
            var clip = reactionClips[idx];
            if (clip == null) return;
            reactionCue.pitch = Random.Range(0.96f, 1.04f);
            reactionCue.panStereo = -0.14f; // Slightly left toward the Live2D portrait
            reactionCue.PlayOneShot(clip, Mathf.Clamp(0.085f * intensity, 0.03f, 0.13f));
        }

        void Update()
        {
            if (GameSession.Instance == null || ocean == null)
                return;
            float target = GameSession.Instance.CurrentPlace == PlaceId.Cafe ? .035f : .15f;
            ocean.volume = Mathf.Lerp(ocean.volume, target, Time.unscaledDeltaTime * 2);

            if (studioHum != null)
            {
                var td = WorldTensionDirector.Instance;
                float tension = td != null ? td.EffectiveTension : 0f;
                float flicker = td != null ? td.StudioFlickerFactor : 0f;
                bool active = !GameSession.Instance.IsAtTitle && !NativeLiveHost.IsActive &&
                    !(GameSession.Instance.FirstDay?.FilmActive ?? false);
                float humTarget = active ? Mathf.Clamp01(Mathf.InverseLerp(0.18f, 1f, tension)) * 0.062f + flicker * 0.028f : 0f;
                studioHum.volume = Mathf.Lerp(studioHum.volume, humTarget, Time.unscaledDeltaTime * 3.5f);
            }

            if (wallMurmur != null)
            {
                bool active = !GameSession.Instance.IsAtTitle && !NativeLiveHost.IsActive &&
                    !(GameSession.Instance.FirstDay?.FilmActive ?? false);
                float murmurVol = active ? wallMurmurTarget * 0.115f : 0f;
                wallMurmur.volume = Mathf.Lerp(wallMurmur.volume, murmurVol, Time.unscaledDeltaTime * 5f);
            }

            var w = WorldDirector.Instance;
            if (w == null || w.Player == null)
                return;
            var p = w.Player.GetComponent<PlayerController>();
            if (!GameSession.Instance.InputBlocked && p.Grounded && Mathf.Abs(p.MoveAxis) > .1f)
            {
                foot += Time.deltaTime;
                if (foot > .34f)
                {
                    foot = 0;
                    steps.pitch = Random.Range(.85f, 1.12f);
                    steps.Play();
                }
            }
        }

        static AudioClip MakeOcean()
        {
            int rate = 22050, n = rate * 16;
            float[] data = new float[n];
            var rng = new System.Random(23);
            float filter = 0;
            for (int i = 0; i < n; i++)
            {
                float t = (float)i / rate;
                filter = filter * .965f + ((float)rng.NextDouble() * 2 - 1) * .035f;
                float swell = .55f + .3f * Mathf.Sin(2 * Mathf.PI * t / 8) + .12f * Mathf.Sin(2 * Mathf.PI * t / 4);
                float edge = Mathf.Min(1, Mathf.Min(t, 16 - t) * 2);
                data[i] = filter * swell * edge * 3;
            }

            var c = AudioClip.Create("Original synthesized shoreline", n, 1, rate, false);
            c.SetData(data, 0);
            return c;
        }

        static AudioClip MakeStep()
        {
            int rate = 22050, n = 2205;
            float[] data = new float[n];
            var rng = new System.Random(17);
            for (int i = 0; i < n; i++)
            {
                float t = (float)i / n;
                data[i] = ((float)rng.NextDouble() - .5f) * Mathf.Exp(-t * 14) * .7f;
            }

            var c = AudioClip.Create("Soft pavement step", n, 1, rate, false);
            c.SetData(data, 0);
            return c;
        }

        static AudioClip MakeStudioHum()
        {
            int rate = 22050, n = rate * 4;
            float[] data = new float[n];
            var rng = new System.Random(107);
            float lp = 0f;
            for (int i = 0; i < n; i++)
            {
                float t = (float)i / rate;
                float buzz = Mathf.Sin(2f * Mathf.PI * 55f * t) * 0.42f
                           + Mathf.Sin(2f * Mathf.PI * 110f * t) * 0.24f
                           + Mathf.Sin(2f * Mathf.PI * 165f * t) * 0.10f;
                float raw = (float)rng.NextDouble() * 2f - 1f;
                lp = lp * 0.92f + raw * 0.08f;
                float slowMod = 0.85f + 0.15f * Mathf.Sin(2f * Mathf.PI * t * 0.5f);
                data[i] = (buzz * 0.55f + lp * 0.35f) * slowMod;
            }
            var c = AudioClip.Create("Studio fluorescent hum", n, 1, rate, false);
            c.SetData(data, 0);
            return c;
        }

        static AudioClip MakeStaticBurst()
        {
            int rate = 22050, n = (int)(rate * 0.14f);
            float[] data = new float[n];
            var rng = new System.Random(313);
            float prev = 0f;
            for (int i = 0; i < n; i++)
            {
                float u = (float)i / n;
                float env = Mathf.Sin(Mathf.PI * u) * Mathf.Exp(-u * 3.2f);
                float white = (float)rng.NextDouble() * 2f - 1f;
                float hp = white - prev * 0.65f;
                prev = white;
                float glitchTone = Mathf.Sin(2f * Mathf.PI * (820f + 420f * u) * ((float)i / rate)) * 0.22f;
                data[i] = Mathf.Clamp((hp * 0.68f + glitchTone) * env, -1f, 1f);
            }
            var c = AudioClip.Create("Broadcast static crackle", n, 1, rate, false);
            c.SetData(data, 0);
            return c;
        }

        static AudioClip MakeReactionClip(int variant)
        {
            int rate = 22050;
            float duration = variant == 5 ? 0.12f : variant == 0 ? 0.065f : 0.095f;
            int n = Mathf.Max(256, (int)(rate * duration));
            float[] data = new float[n];
            var rng = new System.Random(701 + variant * 37);
            float lp = 0f;
            for (int i = 0; i < n; i++)
            {
                float t = (float)i / rate;
                float u = (float)i / n;
                float attack = Mathf.Clamp01(u / 0.08f);
                float decay = Mathf.Exp(-u * 5.2f);
                float env = attack * decay;
                float white = (float)rng.NextDouble() * 2f - 1f;
                lp = lp * 0.88f + white * 0.12f;

                float sample;
                switch (variant)
                {
                    case 1: // Curious: light rising fifth shimmer
                        float fCur = Mathf.Lerp(520f, 760f, u);
                        sample = (Mathf.Sin(2f * Mathf.PI * fCur * t) * 0.55f + lp * 0.2f) * env;
                        break;
                    case 2: // Warm: soft warm bell-pluck
                        sample = (Mathf.Sin(2f * Mathf.PI * 440f * t) * 0.45f + Mathf.Sin(2f * Mathf.PI * 660f * t) * 0.25f) * env;
                        break;
                    case 3: // Sensitive: muted warm low tone
                        sample = (Mathf.Sin(2f * Mathf.PI * 260f * t) * 0.52f + lp * 0.18f) * env;
                        break;
                    case 4: // Challenge: subtle dry double-click
                        float click2 = u > 0.42f ? Mathf.Exp(-(u - 0.42f) * 16f) : 0f;
                        sample = (Mathf.Sin(2f * Mathf.PI * 340f * t) * (Mathf.Exp(-u * 18f) + click2 * 0.7f) + lp * 0.25f * env) * 0.65f;
                        break;
                    case 5: // Shock: tight low impact + subtle airy breath intake
                        float fDrop = Mathf.Lerp(210f, 115f, u);
                        float breath = (white - lp) * 0.28f * Mathf.Sin(Mathf.PI * u);
                        sample = Mathf.Sin(2f * Mathf.PI * fDrop * t) * Mathf.Exp(-u * 6.5f) * 0.72f + breath;
                        break;
                    default: // Neutral: whisper-soft organic brush
                        sample = (lp * 0.45f + Mathf.Sin(2f * Mathf.PI * 390f * t) * 0.15f) * env;
                        break;
                }
                data[i] = Mathf.Clamp(sample, -1f, 1f);
            }
            var c = AudioClip.Create("Micro reaction cue " + variant, n, 1, rate, false);
            c.SetData(data, 0);
            return c;
        }

        static AudioClip MakeCameraShutter()
        {
            int rate = 22050, n = (int)(rate * 0.11f);
            float[] data = new float[n];
            var rng = new System.Random(911);
            float prev = 0f;
            for (int i = 0; i < n; i++)
            {
                float u = (float)i / n;
                float t = (float)i / rate;
                float w = (float)rng.NextDouble() * 2f - 1f;
                float hp = w - prev * 0.72f;
                prev = w;
                float click1 = Mathf.Exp(-u * 38f);
                float click2 = u > 0.36f ? Mathf.Exp(-(u - 0.36f) * 32f) * 0.75f : 0f;
                float mech = Mathf.Sin(2f * Mathf.PI * 1450f * t) * 0.25f * (click1 + click2);
                data[i] = Mathf.Clamp((hp * 0.65f * (click1 + click2) + mech), -1f, 1f);
            }
            var c = AudioClip.Create("Camera mechanical shutter", n, 1, rate, false);
            c.SetData(data, 0);
            return c;
        }

        static AudioClip MakeEvidenceLockChime()
        {
            int rate = 22050, n = (int)(rate * 0.24f);
            float[] data = new float[n];
            for (int i = 0; i < n; i++)
            {
                float t = (float)i / rate;
                float u = (float)i / n;
                float note1 = Mathf.Sin(2f * Mathf.PI * 660f * t) * Mathf.Exp(-u * 7f) * 0.45f;
                float note2 = u > 0.22f ? Mathf.Sin(2f * Mathf.PI * 990f * t) * Mathf.Exp(-(u - 0.22f) * 6.5f) * 0.45f : 0f;
                data[i] = Mathf.Clamp(note1 + note2, -1f, 1f);
            }
            var c = AudioClip.Create("Evidence capture chime", n, 1, rate, false);
            c.SetData(data, 0);
            return c;
        }

        static AudioClip MakeWallMurmurLoop()
        {
            int rate = 22050, n = rate * 4;
            float[] data = new float[n];
            var rng = new System.Random(523);
            float lp1 = 0f, lp2 = 0f;
            for (int i = 0; i < n; i++)
            {
                float t = (float)i / rate;
                // Two muffled low-pass formant bands simulating voices heard through a wooden/plaster wall
                float cadenceA = Mathf.Max(0f, Mathf.Sin(2f * Mathf.PI * 1.15f * t) * Mathf.Sin(2f * Mathf.PI * 3.7f * t));
                float cadenceB = Mathf.Max(0f, Mathf.Sin(2f * Mathf.PI * 0.85f * t + 2.2f) * Mathf.Sin(2f * Mathf.PI * 2.9f * t));
                float voiceA = Mathf.Sin(2f * Mathf.PI * (145f + 22f * Mathf.Sin(t * 5.2f)) * t) * cadenceA;
                float voiceB = Mathf.Sin(2f * Mathf.PI * (205f + 26f * Mathf.Sin(t * 4.1f + 1.3f)) * t) * cadenceB * 0.78f;
                float raw = (float)rng.NextDouble() * 2f - 1f;
                lp1 = lp1 * 0.94f + (voiceA + voiceB + raw * 0.14f) * 0.06f;
                lp2 = lp2 * 0.91f + lp1 * 0.09f;
                data[i] = Mathf.Clamp(lp2 * 4.2f, -1f, 1f);
            }
            var c = AudioClip.Create("Muffled through-wall murmur", n, 1, rate, false);
            c.SetData(data, 0);
            return c;
        }

        static AudioClip MakeMurmurTick()
        {
            int rate = 22050, n = (int)(rate * 0.12f);
            float[] data = new float[n];
            float lp = 0f;
            for (int i = 0; i < n; i++)
            {
                float t = (float)i / rate;
                float u = (float)i / n;
                float env = Mathf.Sin(Mathf.PI * u) * Mathf.Exp(-u * 3f);
                float tone = Mathf.Sin(2f * Mathf.PI * 185f * t) * 0.6f + Mathf.Sin(2f * Mathf.PI * 290f * t) * 0.35f;
                lp = lp * 0.86f + tone * 0.14f;
                data[i] = Mathf.Clamp(lp * env * 2.4f, -1f, 1f);
            }
            var c = AudioClip.Create("Through-wall voice cadence tick", n, 1, rate, false);
            c.SetData(data, 0);
            return c;
        }
    }
}
