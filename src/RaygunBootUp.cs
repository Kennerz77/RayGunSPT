using HarmonyLib;
using UnityEngine;

namespace Raygun
{
    /// <summary>
    /// The original's first raise (the cell pushed home and the gun booting up, with its sound) only when the gun is newly in
    /// your hands: bought off the wall, or (Kennerz Zombies) out of the mystery box or Pack-a-Punch. Every other draw is
    /// The original's plain pullout. The Ray Gun's controller picks the draw by its own "RgBootUp" bool (OUT TO IDLE ARM = first
    /// raise, OUT TO IDLE = pullout; RgImporter.AddBootUpChoice); it's set here as EFT starts the draw (SetActiveParam).
    /// Other mods ask for it with <see cref="Next"/> just before drawing the gun.
    /// </summary>
    public static class RaygunBootUp
    {
        public const string Param = "RgBootUp";
        private static readonly int ParamHash = Animator.StringToHash(Param);
        private static float _until = -1f;

        /// <summary>The next Ray Gun draw (within 10 s) is the boot-up.</summary>
        public static void Next() => _until = Time.time + 10f;

        internal static void Enable(Harmony harmony)
        {
            var m = AccessTools.Method(typeof(ObjectInHandsAnimator), nameof(ObjectInHandsAnimator.SetActiveParam));
            if (m != null)
                harmony.Patch(m, prefix: new HarmonyMethod(typeof(RaygunBootUp), nameof(ActivePrefix)));
        }

        private static void ActivePrefix(ObjectInHandsAnimator __instance, bool active)
        {
            if (!active)
                return;
            try
            {
                var a = __instance?.Animator;
                if (a == null || !a.HasParameter(ParamHash))
                    return;
                bool boot = Time.time < _until;
                a.SetBool(ParamHash, boot);
                if (boot)
                    _until = -1f;
            }
            catch (System.Exception e)
            {
                RaygunPlugin.Log.LogWarning($"Ray Gun boot-up choice failed: {e.Message}");
            }
        }
    }
}
