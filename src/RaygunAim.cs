using System.Reflection;
using EFT;
using EFT.InventoryLogic;
using HarmonyLib;
using UnityEngine;

namespace Raygun
{
    /// <summary>
    /// The Ray Gun's bolts go where the player looks: still out of the muzzle, but aimed at whatever is under the
    /// middle of the screen from the hip, and through the ring sight ("rg_sight" in the model) when aiming down the
    /// sights, plus the F12 offset. EFT fires along the
    /// muzzle's own axis, and the gun is held at an angle in the hand, so the bolts went low and to the right.
    /// Just before each shot the muzzle point is turned onto the aim point.
    /// </summary>
    internal static class RaygunAim
    {
        private const float MaxRange = 1500f;
        // Hits closer than this are the player's own gun, arms or body
        private const float MinRange = 1.2f;

        private static FieldInfo _player;

        // Aimed shots closer together than this are one burst (full auto is 0.145 s a shot)
        private const float BurstGap = 0.35f;
        private static float _lastAimedShot = -10f;
        private static Vector3 _sightDir = Vector3.forward;

        public static void Enable(Harmony harmony)
        {
            _player = AccessTools.Field(typeof(Player.FirearmController), "_player");
            harmony.Patch(AccessTools.Method(typeof(Player.FirearmController), nameof(Player.FirearmController.Shot)),
                new HarmonyMethod(typeof(RaygunAim).GetMethod(nameof(ShotPrefix), BindingFlags.Static | BindingFlags.NonPublic)));
        }

        private static void ShotPrefix(Player.FirearmController __instance, Weapon weapon, int chamberIndex)
        {
            try
            {
                if (!RaygunSettings.AimAtCentre.Value || !RaygunIds.Is(weapon) || !(_player?.GetValue(__instance) is Player player) || !player.IsYourPlayer)
                    return;
                // The Ray Gun has two chambers, each with its own fireport. Shot reads CurrentFireport (position and
                // direction) before it switches CurrentChamberIndex to the chamber being fired, so that's the one the
                // bolt really leaves from; the firing chamber's is aimed too, in case the two are already the same
                BifacialTransform current = __instance.CurrentFireport;
                BifacialTransform firing = weapon.IsMultiBarrel && __instance.MultiBarrelsFireports != null && chamberIndex >= 0
                                           && chamberIndex < __instance.MultiBarrelsFireports.Length
                    ? __instance.MultiBarrelsFireports[chamberIndex]
                    : __instance.Fireport;
                Camera cam = Camera.main;
                if (current?.Original == null || cam == null)
                    return;
                Vector3 from = cam.transform.position, forward = cam.transform.forward;
                if (__instance.IsAiming && RaygunSettings.AimThroughSight.Value && Sight(current.Original) is Transform sight)
                {
                    // Through the sight as it sits at rest: in a burst the next shot comes while the gun is still
                    // easing back from the last kick (the smoother fire, 2026-11-08), and the kicked sight sent aimed
                    // shots low. The first shot of a burst takes the sight's direction (in the camera's own axes),
                    // the rest of the burst keeps it
                    if (Time.time - _lastAimedShot > BurstGap)
                        _sightDir = cam.transform.InverseTransformDirection((sight.position - from).normalized);
                    _lastAimedShot = Time.time;
                    forward = cam.transform.TransformDirection(_sightDir);
                    // cm at 10 m: 1 cm is a thousandth of the distance
                    forward = (forward + cam.transform.right * (RaygunSettings.SightShotRight.Value * 0.001f)
                                       + cam.transform.up * (RaygunSettings.SightShotUp.Value * 0.001f)).normalized;
                }
                Vector3 target = AimPoint(from, forward);
                if (firing != null && firing != current && firing.Original != null && firing.Original != current.Original)
                    AimAt(__instance, player, firing, target);
                AimAt(__instance, player, current, target);
            }
            catch (System.Exception e)
            {
                RaygunPlugin.Log.LogWarning($"Ray Gun aim skipped: {e.Message}");
            }
        }

        /// <summary>
        /// Turns the fireport's muzzle so the shot EFT builds from it goes through the target: from the fireport's
        /// projected position (BifacialTransform.position, not the muzzle bone; they differ by the view's offset and
        /// tilt), along the muzzle's shot direction, then through EFT's own AdjustShotVectors (it pulls the start back
        /// and, with some FOV settings, squashes the direction in the hands' space). That last step isn't a plain
        /// rotation, so the turn is refined a few times.
        /// </summary>
        private static void AimAt(Player.FirearmController controller, Player player, BifacialTransform fireport, Vector3 target)
        {
            Transform muzzle = fireport.Original;
            for (int i = 0; i < 3; i++)
            {
                Vector3 position = fireport.position;
                Vector3 direction = muzzle.TransformDirection(player.LocalShotDirection);
                if (direction.sqrMagnitude < 1e-6f)
                    return;
                controller.AdjustShotVectors(ref position, ref direction);
                Vector3 want = target - position;
                if (want.sqrMagnitude < 1e-6f)
                    return;
                Quaternion turn = Quaternion.FromToRotation(direction, want);
                if (Quaternion.Angle(turn, Quaternion.identity) < 0.001f)
                    return;
                muzzle.rotation = turn * muzzle.rotation;
            }
        }

        private static Transform _sightRoot, _sight;

        /// <summary>The ring sight marker on the gun this muzzle belongs to.</summary>
        private static Transform Sight(Transform muzzle)
        {
            Transform root = muzzle.root;
            if (root != _sightRoot || _sight == null)
            {
                _sightRoot = root;
                _sight = null;
                foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
                {
                    if (t.name == "rg_sight")
                    {
                        _sight = t;
                        break;
                    }
                }
            }
            return _sight;
        }

        /// <summary>The first solid thing along the view beyond arm's reach, or a point far out.</summary>
        private static Vector3 AimPoint(Vector3 from, Vector3 forward)
        {
            float best = MaxRange;
            foreach (RaycastHit hit in Physics.RaycastAll(from, forward, MaxRange, ~0, QueryTriggerInteraction.Ignore))
            {
                if (hit.distance >= MinRange && hit.distance < best)
                    best = hit.distance;
            }
            return from + forward * best;
        }
    }
}
