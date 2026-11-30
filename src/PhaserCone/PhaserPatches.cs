// PhaserPatches - was PhaserDLL.dll v0.1.12 (rocky.stbc.phasercone).
// Phaser cone Harmony patches: IsTargetInCone gate, CanFire + OnFirePhasers logging.
// Gated by the F3D toggle (Flight3D.Enabled). Toggle off = vanilla, except the hotkey + ROLL rows (section 9).
// Merged into StbcRevival.dll (Revival 0.8.5); namespace and file name unchanged.
// PhaserPatches - the Harmony patches. Each is applied in its own
// try/catch so a logging-only patch failing (wrong method name, a
// signature change) can never kill the fire gate. Only the
// IsTargetInCone prefix is load-bearing; the other two are logging.
//
// What is NOT patched: FireWeaponGroup (AI), NPCPhaser, BeamWeapon,
// TOSTacticalPlotter (stock 2D cone), Scanner / TacticalTargetUI,
// any RollPatch or EnemyAI code. The beam, damage, precision fire,
// and scan systems are unchanged.

using System;
using HarmonyLib;
using Sector;
using Sector.Spacecraft.Subsystems;

namespace PhaserDLL
{
    internal static class PhaserPatches
    {
        internal static void ApplyAll(Harmony harmony)
        {
            // 1. THE GATE - prefix on BeamWeaponClient.IsTargetInCone.
            // Returns the cone's verdict for the player ship; stock for
            // everything else (gate off, non-player ship, no target,
            // build failure). Fail-open by design: any error runs stock.
            try
            {
                harmony.Patch(
                    AccessTools.Method(typeof(BeamWeaponClient), "IsTargetInCone"),
                    prefix: new HarmonyMethod(typeof(Patch_IsTargetInCone), "Prefix"));
                PhaserPlugin.Write("PATCH IsTargetInCone prefix OK (the fire gate)");
            }
            catch (Exception e)
            {
                PhaserPlugin.Write("PATCH IsTargetInCone FAILED (" + e.GetType().Name + ": " + e.Message + ") - phasers stay stock, cone cannot gate fire");
            }

            // 2. CanFire prefix + postfix, logging only: which condition
            // blocked a shot (cone vs range vs other). Proves the cone
            // is the thing blocking/allowing fire. The prefix resets the
            // gate-verdict flag so the postfix never blames the cone on
            // a stale verdict (v0.1.2: the old log blamed the cone for
            // stock cooldown blocks). Change-only (see PhaserCone).
            try
            {
                harmony.Patch(
                    AccessTools.Method(typeof(BeamWeaponClient), "CanFire"),
                    prefix: new HarmonyMethod(typeof(Patch_CanFire), "Prefix"),
                    postfix: new HarmonyMethod(typeof(Patch_CanFire), "Postfix"));
                PhaserPlugin.Write("PATCH CanFire prefix+postfix OK (logging only)");
            }
            catch (Exception e)
            {
                PhaserPlugin.Write("PATCH CanFire FAILED (" + e.GetType().Name + ": " + e.Message + ") - logging only, gate unaffected");
            }

            // 3. OnFirePhasers prefix, logging only: FIRE presses with the
            // cone state. Change-only (one line per press).
            try
            {
                harmony.Patch(
                    AccessTools.Method(typeof(ConsoleTactical), "OnFirePhasers"),
                    prefix: new HarmonyMethod(typeof(Patch_OnFirePhasers), "Prefix"));
                PhaserPlugin.Write("PATCH OnFirePhasers prefix OK (logging only)");
            }
            catch (Exception e)
            {
                PhaserPlugin.Write("PATCH OnFirePhasers FAILED (" + e.GetType().Name + ": " + e.Message + ") - logging only, gate unaffected");
            }
        }
    }

    // No [HarmonyPatch] attributes here on purpose: ApplyAll patches
    // manually (one try/catch per patch). Attributes would double-patch
    // if PatchAll were ever called on this assembly.
    internal static class Patch_IsTargetInCone
    {
        // __0 is the target (HOLJLCLENCA). Return false to skip the
        // original with the cone's verdict in __result; true runs stock.
        static bool Prefix(BeamWeaponClient __instance, HOLJLCLENCA __0, ref bool __result)
        {
            return PhaserCone.Gate(__instance, __0, ref __result);
        }
    }

    internal static class Patch_CanFire
    {
        // Logging only. Change-only: PhaserCone.LogCanFire logs only
        // when the result flips or a FIRE attempt is in flight.
        private static bool s_lastResult;
        private static bool s_haveLast;

        // Reset the gate-verdict flag at the START of each CanFire
        // evaluation, so the postfix knows whether Gate ran during
        // THIS call (a short-circuit before IsTargetInCone leaves it
        // false and the cone is never blamed for a stock block).
        static void Prefix()
        {
            PhaserCone.GateRanThisCall = false;
        }

        static void Postfix(BeamWeaponClient __instance, bool __result)
        {
            try
            {
                if (!s_haveLast || __result != s_lastResult)
                {
                    s_haveLast = true;
                    s_lastResult = __result;
                    PhaserCone.LogCanFire(__instance, __result);
                }
            }
            catch { } // logging only: a logging failure must never throw back into the game's CanFire call.
        }
    }

    internal static class Patch_OnFirePhasers
    {
        static void Prefix()
        {
            PhaserCone.LogFirePress();
        }
    }
}
