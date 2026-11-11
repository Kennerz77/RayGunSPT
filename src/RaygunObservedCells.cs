using System;
using EFT;
using EFT.InventoryLogic;
using HarmonyLib;

namespace Raygun
{
    /// <summary>
    /// Fika multiplayer (2026-11-10): another player's Ray Gun, as seen on this game. The shooter's game puts the next
    /// cell back in the chamber after every shot (<see cref="RaygunCells"/>), but that runs only for the shooter: on
    /// the other games the copy of the gun just lost its cell each shot. From the third shot both chambers were empty
    /// there, and replaying the shot threw an IndexOutOfRangeException (no loaded chamber), so that player's shot flash
    /// and effects were missing for everyone else.
    /// Here, on the other games: when the copy's cell is fired (its round leaves the chamber for the shell port, then is
    /// taken out of its slot), the same next cell is put back in, with the same rule as the shooter's (one charge down,
    /// Porter's X2 every second shot). Only the copy on this game changes; nothing is sent. Our own gun is untouched.
    /// </summary>
    internal static class RaygunObservedCells
    {
        // The copy's chamber whose round has just gone to the shell port, until its slot is emptied
        private static Weapon _weapon;
        private static int _chamber = -1, _level, _logs;

        public static void Enable(Harmony harmony)
        {
            harmony.Patch(AccessTools.Method(typeof(Firearms), nameof(Firearms.MoveAmmoFromChamberToShellPort)),
                prefix: new HarmonyMethod(typeof(RaygunObservedCells), nameof(ShellPortPrefix)));
            harmony.Patch(AccessTools.Method(typeof(Slot), nameof(Slot.RemoveItem)),
                postfix: new HarmonyMethod(typeof(RaygunObservedCells), nameof(RemoveItemPostfix)));
        }

        private static void ShellPortPrefix(Firearms __instance, bool ammoIsUsed, int chamberIndex)
        {
            try
            {
                _weapon = null;
                if (!ammoIsUsed || __instance == null || __instance._isYourPlayer)
                    return;
                Player player = __instance.Player;
                if (player == null || player.IsYourPlayer || !(player.HandsController?.Item is Weapon weapon) || !RaygunIds.Is(weapon))
                    return;
                if (chamberIndex < 0 || chamberIndex >= weapon.Chambers.Length || !(weapon.Chambers[chamberIndex].ContainedItem is Ammo cell))
                    return;
                int level = RaygunIds.CellLevel(cell);
                if (level < 1)
                    return;
                _weapon = weapon;
                _chamber = chamberIndex;
                _level = level;
            }
            catch (Exception e)
            {
                _weapon = null;
                if (_logs++ < 5)
                    RaygunPlugin.Log.LogWarning($"Ray Gun (other player's) shot skipped: {e.Message}");
            }
        }

        private static void RemoveItemPostfix(Slot __instance)
        {
            if (_weapon == null)
                return;
            Weapon weapon = _weapon;
            int chamber = _chamber;
            try
            {
                if (chamber < 0 || chamber >= weapon.Chambers.Length || weapon.Chambers[chamber] != __instance || __instance.ContainedItem != null)
                    return;
                _weapon = null;
                Ammo cell = RaygunCells.Refill(weapon, chamber, _level);
                if (_logs < 5 && cell == null)
                    RaygunPlugin.Log.LogInfo($"Ray Gun (other player's): chamber {chamber} spent (charge {_level} was its last)");
            }
            catch (Exception e)
            {
                _weapon = null;
                if (_logs++ < 5)
                    RaygunPlugin.Log.LogWarning($"Ray Gun (other player's) cell refill skipped: {e.Message}");
            }
        }
    }
}
