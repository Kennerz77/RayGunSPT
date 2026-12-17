using System.Collections.Generic;
using BepInEx.Configuration;
using UnityEngine;

namespace Raygun
{
    /// <summary>
    /// The Ray Gun's body never goes black (user, 2026-11-09: "the red is there but the lighting makes it and its PaP
    /// version look black"). Its materials are Unity's Standard (Specular setup), which takes its ambient light and
    /// reflections from Unity's scene settings; EFT leaves those at 0 (it lights its own guns with its own shaders), so
    /// the gun only ever saw direct lights and went near black in shade, indoors and at night. A faint fill of its own
    /// colour (F12 "Look > Fill light") stands in for the missing ambient. Pack-a-Punch's painted copies get it too
    /// (their colour map is the camo). The glowing parts (cell tubes, dial, sight) and the glass are left alone.
    ///
    /// Materials are found from the Ray Gun models we already know (the gun in the hands, PaP-painted models, the menu
    /// character), plus a slow fallback look over every loaded material (20 s). That look also feeds the cell tubes to
    /// <see cref="RaygunPlasma"/>, which used to scan every material in the game every 2 s (a hitch on the big heap).
    /// </summary>
    internal static class RaygunLook
    {
        private const string Prefix = "mtl_wpn_t7_zmb_raygun";
        private const string TubeMaterial = "mtl_wpn_t7_zmb_raygun_power";
        private static readonly string[] Skip = { "_power", "_meter", "_reticle", "_glass" };

        public static ConfigEntry<float> Fill;

        private static readonly HashSet<Material> Seen = new HashSet<Material>();
        private static readonly List<Material> Filled = new List<Material>();
        public static readonly List<(Material mat, Color glow)> Tubes = new List<(Material, Color)>();
        private static readonly List<Material> Shared = new List<Material>();
        private static readonly int EmissionColor = Shader.PropertyToID("_EmissionColor");
        private static readonly int EmissionMap = Shader.PropertyToID("_EmissionMap");
        private static float _nextFullLook;

        // A scene that gives Unity's standard look something to mirror (the zombies core does, on its maps) already lights
        // the gun: the whole fill on top of that washed it out next to the other wonder weapons (user, 2026-12-14)
        private const float LitShare = 0.2f;
        private static bool _lit;

        private static bool SceneLit => RenderSettings.reflectionIntensity > 0.05f && RenderSettings.customReflectionTexture != null;

        public static void Bind(ConfigFile config)
        {
            Fill = config.Bind("Look", "Fill light", 0.34f, new ConfigDescription(
                "A faint glow of the gun's own colour so it never reads black in shade or at night (EFT gives our shader no " +
                "ambient light). 0 = off.", new AcceptableValueRange<float>(0f, 0.6f)));
            Fill.SettingChanged += (_, __) => Reapply();
        }

        /// <summary>Every material on this Ray Gun model (a new one, or one PaP just painted).</summary>
        public static void Model(Transform root)
        {
            if (root == null)
                return;
            foreach (Renderer r in root.GetComponentsInChildren<Renderer>(true))
            {
                r.GetSharedMaterials(Shared);
                foreach (Material m in Shared)
                    Take(m);
            }
        }

        /// <summary>Now and then: every loaded material (copies EFT makes, models we never saw).</summary>
        public static void Tick()
        {
            if (_lit != SceneLit)
            {
                _lit = !_lit;
                Reapply();
            }
            if (Time.unscaledTime < _nextFullLook)
                return;
            _nextFullLook = Time.unscaledTime + 20f;
            foreach (Material m in Resources.FindObjectsOfTypeAll<Material>())
                Take(m);
            for (int i = Filled.Count - 1; i >= 0; i--)
                if (Filled[i] == null)
                    Filled.RemoveAt(i);
            Seen.RemoveWhere(m => m == null);
        }

        private static void Take(Material m)
        {
            if (m == null || !Seen.Add(m))
                return;
            string name = m.name;
            NeutralCamoSpec(m, name);
            if (!name.StartsWith(Prefix))
                return;
            if (name.StartsWith(TubeMaterial))
            {
                Tubes.Add((m, m.GetColor(EmissionColor)));
                return;
            }
            foreach (string part in Skip)
                if (name.Contains(part))
                    return;
            if (name.Contains("(icon)") || name.Contains("(ori)") || !m.HasProperty(EmissionColor) || m.mainTexture == null)
                return;
            // A part that already glows on its own keeps its own glow; a PaP-painted copy may carry the fill copied from
            // its original (the red body's map), so it's always re-pointed at its own camo
            // (the bundle's own fill: emission map = its colour map; that one is ours to set)
            if (m.IsKeywordEnabled("_EMISSION") && !name.Contains("(115)") && m.GetTexture(EmissionMap) != m.mainTexture)
                return;
            Filled.Add(m);
            Set(m);
            RaygunPlugin.Log.LogInfo($"Ray Gun look: fill light on {name} (shader {m.shader?.name}, fill {Fill?.Value ?? 0.16f:0.00})");
        }

        private static readonly int SpecGlossMap = Shader.PropertyToID("_SpecGlossMap");
        private static readonly int SpecColor = Shader.PropertyToID("_SpecColor");
        private static readonly int Glossiness = Shader.PropertyToID("_Glossiness");

        /// <summary>
        /// A PaP-painted copy of the Ray Gun's body (default camo, not Origins): PaP swaps the colour map for the camo but
        /// keeps the body's own spec map, the original's deep red. In Unity's Standard (Specular) shader a strong coloured
        /// spec also darkens the colour under it, so the camo came out black and red, nothing like the other guns' (user,
        /// 2026-11-26). A plain glossy grey spec instead, as PaP gives the game's own guns.
        /// </summary>
        private static void NeutralCamoSpec(Material m, string name)
        {
            if (!name.Contains("(115)") || name.Contains("(ori)") || name.Contains("(orm)") || !name.Contains("zmb_raygun")
                || !m.HasProperty(SpecGlossMap))
                return;
            m.SetTexture(SpecGlossMap, null);
            m.DisableKeyword("_SPECGLOSSMAP");
            if (m.HasProperty(SpecColor))
                m.SetColor(SpecColor, new Color(0.3f, 0.3f, 0.33f, 1f));
            if (m.HasProperty(Glossiness))
                m.SetFloat(Glossiness, 0.8f);
            RaygunPlugin.Log.LogInfo($"Ray Gun look: neutral camo spec on {name}");
        }

        private static void Set(Material m)
        {
            float k = (Fill?.Value ?? 0.34f) * (_lit ? LitShare : 1f);
            if (k <= 0.001f)
            {
                m.DisableKeyword("_EMISSION");
                m.SetColor(EmissionColor, Color.black);
                return;
            }
            m.SetTexture(EmissionMap, m.mainTexture);
            m.SetColor(EmissionColor, new Color(k, k, k, 1f));
            m.EnableKeyword("_EMISSION");
            m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
        }

        private static void Reapply()
        {
            foreach (Material m in Filled)
                if (m != null)
                    Set(m);
        }
    }
}
