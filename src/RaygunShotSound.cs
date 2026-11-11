using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace Raygun
{
    /// <summary>
    /// The Ray Gun's shot as the original plays it: its front blast and its surround echo together (ray_shot_mix.wav, the
    /// cascading fade), one whole sound per shot, overlapping the shots before it. EFT's own weapon sound player cuts
    /// the last shot off when the next one starts, so at the original's pace (a shot every ~0.27 s) only the start of each was
    /// heard (the user, 2026-11-07: "can't hear the new raygun sound"); the gun's own shot bank is silent now and this
    /// plays it instead, for every Ray Gun shot (yours in your head, others' where they stand).
    /// </summary>
    internal static class RaygunShotSound
    {
        private const int Voices = 8;
        private static AudioClip _clip;
        private static bool _tried;
        private static readonly List<AudioSource> Pool = new List<AudioSource>();
        private static int _next;

        /// <summary>A Ray Gun bolt has just left the gun at this point.</summary>
        /// <summary>Set by the PaP bridge when PaP leaves the infused Ray Gun's shot to us (kept here so this class never
        /// loads the PaP bridge: Ray Gun runs without PaP).</summary>
        public static bool UpgradedToo;

        public static void Play(Vector3 at, bool upgraded)
        {
            if (!_tried)
            {
                _tried = true;
                // The original's shot as heard in play (the user's video, 2026-11-08): mostly the light "act" layer, a little of the
                // front blast, no surround echo (that made it heavy); 99_Tools notes in CONTEXT.md
                _clip = Wav.Load(Path.Combine(RaygunPlugin.Dir, "sounds", "ray_shot_classic.wav"))
                        ?? Wav.Load(Path.Combine(RaygunPlugin.Dir, "sounds", "ray_shot_mix.wav"))
                        ?? Wav.Load(Path.Combine(RaygunPlugin.Dir, "sounds", "ray_shot_f.wav"));
                if (_clip == null)
                    RaygunPlugin.Log.LogWarning("Ray Gun shot sound missing (sounds\\ray_shot_mix.wav)");
            }
            if (_clip == null)
                return;
            // Pack-a-Punched: the same shot (user, 2026-11-09), unless an older PaP plays our registered one itself
            if (upgraded && !UpgradedToo)
                return;
            AudioSource s = Voice();
            if (s == null)
                return;
            Camera cam = Camera.main;
            bool mine = cam != null && Vector3.Distance(cam.transform.position, at) < 2.5f;
            s.transform.position = at;
            s.spatialBlend = mine ? 0f : 1f;
            s.rolloffMode = AudioRolloffMode.Logarithmic;
            s.minDistance = 4f;
            s.maxDistance = 120f;
            s.volume = RaygunSettings.ShotVolume.Value;
            s.pitch = Random.Range(0.98f, 1.02f);
            s.clip = _clip;
            s.Play();
            Flux(at, mine);
        }

        // ---------- the original's flux layer: the long electric swoosh under each shot (left or right at random) ----------

        private const int FluxVoices = 3;
        private const float FluxLevel = 0.45f; // under the shot, not over it
        private static AudioClip[] _flux;
        private static readonly List<AudioSource> FluxPool = new List<AudioSource>();
        private static int _nextFlux;

        private static void Flux(Vector3 at, bool mine)
        {
            if (_flux == null)
            {
                _flux = new[]
                {
                    Wav.Load(Path.Combine(RaygunPlugin.Dir, "sounds", "wpn_ray_flux_l.wav")),
                    Wav.Load(Path.Combine(RaygunPlugin.Dir, "sounds", "wpn_ray_flux_r.wav")),
                };
                if (_flux[0] == null && _flux[1] == null)
                    RaygunPlugin.Log.LogWarning("Ray Gun flux sounds missing (sounds/wpn_ray_flux_l.wav, _r.wav)");
            }
            AudioClip clip = _flux[Random.Range(0, 2)] ?? _flux[0] ?? _flux[1];
            if (clip == null)
                return;
            // A few voices only: at full auto the newest swoosh takes the oldest one's place (no build-up)
            if (FluxPool.Count < FluxVoices)
            {
                var go = new GameObject("Raygun_FluxVoice");
                Object.DontDestroyOnLoad(go);
                AudioSource src = go.AddComponent<AudioSource>();
                src.playOnAwake = false;
                FluxPool.Add(src);
            }
            AudioSource s = FluxPool[_nextFlux++ % FluxPool.Count];
            if (s == null)
                return;
            s.transform.position = at;
            s.spatialBlend = mine ? 0f : 1f;
            s.rolloffMode = AudioRolloffMode.Logarithmic;
            s.minDistance = 3f;
            s.maxDistance = 60f;
            s.volume = RaygunSettings.ShotVolume.Value * FluxLevel;
            s.pitch = Random.Range(0.97f, 1.03f);
            s.clip = clip;
            s.Play();
        }

        private static AudioSource Voice()
        {
            if (Pool.Count < Voices)
            {
                var go = new GameObject("Raygun_ShotVoice");
                Object.DontDestroyOnLoad(go);
                AudioSource src = go.AddComponent<AudioSource>();
                src.playOnAwake = false;
                Pool.Add(src);
                return src;
            }
            for (int i = 0; i < Pool.Count; i++)
                if (Pool[i] == null)
                    Pool[i] = new GameObject("Raygun_ShotVoice").AddComponent<AudioSource>();
            AudioSource s = Pool[_next % Pool.Count];
            _next++;
            return s;
        }
    }
}
