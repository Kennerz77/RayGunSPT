using System.Collections.Generic;
using BepInEx.Configuration;
using EFT;
using HarmonyLib;
using UnityEngine;

namespace Raygun
{
    /// <summary>
    /// Other players holding a Ray Gun (third person): the left hand sat off the grip while standing and walking (the
    /// user, 2026-11-10; running and reloading looked fine). EFT's hand IK (Player.IkApply) pulls the left hand onto the
    /// gun's left marker (Player._markers[0]); just before it runs, that marker is moved by F12 "Look > Third person:
    /// left hand ..." in the gun's own axes, for other players only, and never while they sprint or reload. Each frame
    /// starts from where the animation put the marker, so the offset never adds up.
    /// </summary>
    internal static class RaygunThirdPersonHand
    {
        private static ConfigEntry<float> _right, _up, _forward;
        private static readonly AccessTools.FieldRef<Player, Transform[]> Markers = AccessTools.FieldRefAccess<Player, Transform[]>("_markers");

        // Per marker: the position we last wrote and the animation's own under it
        private static readonly Dictionary<Transform, (Vector3 written, Vector3 baseLocal)> Last = new Dictionary<Transform, (Vector3, Vector3)>();

        public static void Bind(ConfigFile config)
        {
            ConfigDescription D(string text) => new ConfigDescription(text, new AcceptableValueRange<float>(-0.25f, 0.25f));
            _right = config.Bind("Look", "Third person: left hand right (m)", 0f, D("Other players' Ray Gun, standing and walking: their left hand moved along the gun's side (+ right)."));
            _up = config.Bind("Look", "Third person: left hand up (m)", 0f, D("Other players' Ray Gun, standing and walking: their left hand moved up (+) or down."));
            _forward = config.Bind("Look", "Third person: left hand forward (m)", 0f, D("Other players' Ray Gun, standing and walking: their left hand moved toward the muzzle (+) or back."));
        }

        public static void Enable(Harmony harmony)
        {
            var m = AccessTools.Method(typeof(Player), nameof(Player.IkApply));
            if (m != null)
                harmony.Patch(m, prefix: new HarmonyMethod(typeof(RaygunThirdPersonHand), nameof(Before)));
        }

        private static void Before(Player __instance)
        {
            try
            {
                if (__instance == null || __instance.IsYourPlayer || !RaygunIds.Is(__instance.HandsController?.Item))
                    return;
                Vector3 offset = new Vector3(_right?.Value ?? 0f, _up?.Value ?? 0f, _forward?.Value ?? 0f);
                Transform[] markers = Markers(__instance);
                Transform left = markers != null && markers.Length > 0 ? markers[0] : null;
                if (left == null)
                    return;
                // Where the animation has it this frame: a fresh pose if it moved since our write, else our base
                Vector3 baseLocal = Last.TryGetValue(left, out var last) && (left.localPosition - last.written).sqrMagnitude < 1e-10f
                    ? last.baseLocal
                    : left.localPosition;
                bool busy = __instance.MovementContext != null && __instance.MovementContext.IsSprintEnabled
                            || __instance.HandsController is Player.FirearmController fc && fc.IsInReloadOperation();
                Vector3 want = busy || offset == Vector3.zero ? baseLocal : baseLocal + offset;
                left.localPosition = want;
                Last[left] = (want, baseLocal);
            }
            catch
            {
                // a pose tweak never breaks the game's IK
            }
        }
    }
}
