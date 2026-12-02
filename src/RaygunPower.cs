using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Raygun
{
    /// <summary>
    /// The Ray Gun in the hands lights up only when it's switched on: the tube, the dial's backlight and the sight
    /// glow while the power switch (tag_switch_animate) sits where the idle has it ("rg_switch_on" in the model, the
    /// import's copy of that turn), and are dark while it's off, as at the start of the first raise, where the left
    /// thumb flicks it on. The glow comes up quickly once it's on. Per gun, through property blocks: the shared
    /// materials (and every other Ray Gun) keep glowing.
    /// </summary>
    internal static class RaygunPower
    {
        private const string SwitchOn = "rg_switch_on", Switch = "tag_switch_animate";
        private static readonly string[] GlowParts = { "_power", "_meter", "_reticle" };
        private static readonly int EmissionColor = Shader.PropertyToID("_EmissionColor");

        // Turn (degrees) off the "on" turn still counted as on; the switch flicks through 30
        private const float OnWithin = 8f;
        // Glow per second coming up (and going down)
        private const float Rise = 7f, Fall = 12f;

        private static Transform _root, _switch, _on;
        private static List<Renderer> Renderers = new List<Renderer>();
        private static readonly List<Material> Shared = new List<Material>();
        private static readonly MaterialPropertyBlock Block = new MaterialPropertyBlock();
        private static readonly MaterialPropertyBlock Empty = new MaterialPropertyBlock();
        private static float _level = 1f;
        private static bool _dimmed;
        private static int _frame = -1;

        /// <summary>Once a frame, for the Ray Gun rig in the hands.</summary>
        // One state per Ray Gun rig. It was a single shared one: with two Ray Guns in a match (each player can have one
        // since 2026-11-09) the rigs took turns, each turn starting over, and a rig left dimmed mid boot-up kept its
        // tube, dial and sight dark for good (user, 2026-11-10: grey after Pack-a-Punch)
        private class State
        {
            public Transform Root, Switch, On;
            public List<Renderer> Renderers = new List<Renderer>();
            public float Level = 1f;
            public bool Dimmed;
            public int Frame = -1;
        }

        private static readonly Dictionary<Transform, State> States = new Dictionary<Transform, State>();

        private static void Use(State s)
        {
            _root = s.Root;
            _switch = s.Switch;
            _on = s.On;
            Renderers = s.Renderers;
            _level = s.Level;
            _dimmed = s.Dimmed;
        }

        private static void Keep(State s)
        {
            s.Root = _root;
            s.Switch = _switch;
            s.On = _on;
            s.Level = _level;
            s.Dimmed = _dimmed;
        }

        public static void Update(Transform root)
        {
            if (root == null)
                return;
            if (!States.TryGetValue(root, out State st))
            {
                foreach (Transform dead in States.Keys.Where(k => k == null).ToList())
                    States.Remove(dead);
                States[root] = st = new State();
                Use(st);
                Find(root);
                // A pooled model may still carry an old dimming: its glow parts handed back to their materials
                Apply(1f);
                Keep(st);
            }
            if (st.Frame == Time.frameCount)
                return;
            st.Frame = Time.frameCount;
            Use(st);
            try
            {
                Step();
            }
            finally
            {
                Keep(st);
            }
        }

        private static float _nextDescribe;
        private static string _lastDescribed;

        private static void Step()
        {
            // Investigating (user, 2026-11-10): the Pack-a-Punched Ray Gun's tube and dial are grey in first person only
            // Once per first-person model: the description holds the pulsing emission, so it "changed" on nearly
            // every check
            if (_root != null && Time.time >= _nextDescribe)
            {
                _nextDescribe = Time.time + 3f;
                string key = _root.GetInstanceID().ToString();
                if (key != _lastDescribed)
                {
                    _lastDescribed = key;
                    RaygunPlugin.Log.LogInfo($"Ray Gun glow (first person {_root.name}, level {_level:0.00}): {RaygunGlow.Describe(_root.gameObject)}");
                }
            }
            Brighten();
            if (_switch == null || _on == null)
                return;

            bool on = Quaternion.Angle(_switch.localRotation, _on.localRotation) <= OnWithin;
            _level = Mathf.MoveTowards(_level, on ? 1f : 0f, Time.deltaTime * (on ? Rise : Fall));
            if (_level >= 1f)
            {
                if (_dimmed)
                    Apply(1f);
                _dimmed = false;
                return;
            }
            _dimmed = true;
            Apply(_level * _level);
        }

        private static void Find(Transform root)
        {
            _root = root;
            _switch = _on = null;
            Renderers.Clear();
            _level = 1f;
            _dimmed = false;
            // The gun's sounds at the F12 levels
            RaygunSounds.Register(root.GetComponentInChildren<WeaponSoundPlayer>(true));
            foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
            {
                if (t.name == Switch)
                    _switch = t;
                else if (t.name == SwitchOn)
                    _on = t;
            }
            foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
            {
                if (r.name == "rg_upgraded_materials" || r.name == "rg_plain_materials")
                    continue;
                r.GetSharedMaterials(Shared);
                foreach (Material m in Shared)
                {
                    if (m != null && IsGlow(m.name))
                    {
                        Renderers.Add(r);
                        break;
                    }
                }
            }
            _brightAt = -1f;
            Brighten();
            RaygunLook.Model(root);
        }

        // F12 "Look > Gun brightness": the body's colour lifted (the user, 2026-11-09: the Ray Gun read very dark in the
        // dim zombies map). Each material's own colour is kept and the setting applied to it, so it never adds up.
        private static readonly Dictionary<Material, Color> BaseColour = new Dictionary<Material, Color>();
        private static readonly int ColorId = Shader.PropertyToID("_Color");
        private static float _brightAt = -1f;

        private static void Brighten()
        {
            float k = RaygunSettings.GunBrightness?.Value ?? 1f;
            if (_root == null || Mathf.Approximately(k, _brightAt))
                return;
            _brightAt = k;
            foreach (Renderer r in _root.GetComponentsInChildren<Renderer>(true))
            {
                if (r.name == "rg_upgraded_materials" || r.name == "rg_plain_materials")
                    continue;
                r.GetSharedMaterials(Shared);
                foreach (Material m in Shared)
                {
                    if (m == null || IsGlow(m.name) || !m.HasProperty(ColorId))
                        continue;
                    if (!BaseColour.TryGetValue(m, out Color c))
                        BaseColour[m] = c = m.GetColor(ColorId);
                    m.SetColor(ColorId, new Color(Mathf.Clamp01(c.r * k), Mathf.Clamp01(c.g * k), Mathf.Clamp01(c.b * k), c.a));
                }
            }
        }

        private static bool IsGlow(string name)
        {
            foreach (string part in GlowParts)
                if (name.Contains(part))
                    return true;
            return false;
        }

        /// <summary>Glow parts at <paramref name="level"/> of their material's own glow; 1 hands them back to it.</summary>
        private static void Apply(float level)
        {
            foreach (Renderer r in Renderers)
            {
                if (r == null)
                    continue;
                r.GetSharedMaterials(Shared);
                for (int i = 0; i < Shared.Count; i++)
                {
                    Material m = Shared[i];
                    if (m == null || !IsGlow(m.name))
                        continue;
                    if (level >= 1f)
                    {
                        r.SetPropertyBlock(Empty, i);
                        continue;
                    }
                    Block.Clear();
                    Block.SetColor(EmissionColor, m.GetColor(EmissionColor) * level);
                    r.SetPropertyBlock(Block, i);
                }
            }
        }
    }
}
