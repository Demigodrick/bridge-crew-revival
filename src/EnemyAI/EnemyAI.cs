// EnemyAIPlugin - was EnemyAI.dll v0.2.6 (rocky.stbc.enemyai).
// Enemy AI plugin: config, log, scoped patch registration, patch-order check.
// Gated by the F3D toggle (Flight3D.Enabled). Toggle off = vanilla, except the hotkey + ROLL rows (section 9).
// Merged into StbcRevival.dll (Revival 0.8.5); namespace and file name unchanged.
// EnemyAI - Build 2.6 (v0.2.6): production polish pass - cached clone-field lookups + dead-counter removal.
//
// Separate DLL from RollPatch. Own BepInPlugin GUID, own Harmony
// instance, own log file (enemy-ai.log). The v0.1.2 diag module
// (EnemyAIDiag) still runs and logs; the behaviour module
// (EnemyAIBehavior) adds, per behavior-design.md (FINAL, 26 Nov
// 2026): gate/spawn/cloning, weighted-random pattern selector +
// run caps, height band, attacker cap + stickiness + role rule,
// juke, and the probabilistic retreat roll. Build 2 (v0.2.1, in
// EnemyAIBuild2.cs) adds LOS + hide (§20), rolls (§21), and agility
// (agility-design.md: faster nose, six maneuvers, random spawn
// orientation, hard speed cap 5000). v0.2.2 (EnemyAIBuild2.cs +
// EnemyAIBehavior.cs) retuned from Cleo's v0.2.1 flight: delta-based
// rolls capped at 180 deg/s over 3 s, Aegis-anchored nose retune,
// shallower/longer VerticalLoop, vertical variety, 3D retreats, the
// reposition origin-marker fix, speed/turn tradeoff, per-faction
// smoothing, lookahead marker, 0.25 s decision throttle, corrected
// per-ship speed cap. v0.2.3 adds Cleo's Episode 5 items: (1) a
// friendly keep-clear rule (Federation markers pushed radially out
// to 500 m from the player ship), (2) a visual-only cruise attitude
// (per-ship sine-wave bank/pitch on the body transform, so ships
// look pitched/banked while flying, no extra vertical movement),
// and (3) dive-bomb rolls rarer (juke 1 in 4 -> ~1 in 7) and slower
// (4 s, peak 135 deg/s). v0.2.4 unifies the motion: ONE transition
// (tau 1.2/1.5/1.8 s by agility class) drives the marker, the speed
// share, and (through the smoothed marker) the bank; reposition and
// hide glide through it instead of teleporting; the juke's separate
// lerp is gone; rolls never overlap a maneuver start; LateralSlide
// is a smooth sine; VerticalLoop is a steeper, longer, full-speed
// arc; ColdOrbit bobs bigger and slower; Orbit patterns tilt into
// big sweeping arcs; height bands widened 50 m each side. v0.2.5
// (bug-fix pass, 28 Nov 2026): Refl FieldInfo/PropertyInfo/
// MethodInfo caching keyed by (type, name) + cached field writes
// in Patch_SpeedCap and TuneNose; dead code removed (ResultTau,
// IsKlingon, RoomDiagnostics, 10 write-only fields); AutoFlush
// and the empty catch guards deliberately unchanged (see plan).
// v0.2.6 (production polish pass, 28 Nov 2026): the last two
// uncached AccessTools.Field lookups (clone-field writes) now use
// the Refl cache; four per-ship counters that were incremented but
// never read (losSuppressedCount, hideCount, rollCount,
// maneuverCount) are removed - the heartbeat reports the static
// counters (LosSuppressed, Rolls, Maneuvers) and the live hide
// count instead. No behaviour change; AutoFlush and the empty
// catch guards unchanged (see plan).
//
// Version 0.2.6. Unity 5.4.4p1 / BepInEx 5 / HarmonyX / net35.

using System;
using System.IO;
using System.Reflection;
using BepInEx;
using BepInEx.Configuration;
using HarmonyLib;
using StbcRevival;
using UnityEngine;

namespace EnemyAI
{
    public class EnemyAIPlugin
    {
        public const string Version = "0.2.6";

        internal static bool HostOnlyWarned;

        // Master switch for the behaviour (design §11, Appendix A):
        // BepInEx config "EnemyAI.Behavior.Enabled", default true.
        // Off = stock AI, diag logging only. The gate (F3D + host)
        // still applies on top of this.
        internal static ConfigEntry<bool> BehaviorEnabledEntry;

        internal static bool BehaviorEnabled()
        {
            try
            {
                if (BehaviorEnabledEntry == null) return true;
                return BehaviorEnabledEntry.Value;
            }
            catch { return true; }
        }

        internal static void Register(Harmony harmony)
        {
            // Room gate is NOT read here. v0.1.0 read it in Awake and
            // black-screened the game: touching NDIOGIGMPBH before
            // Photon initializes poisons the type for the session
            // (see EnemyAIRoomGate header). The gate arms itself on
            // the first ship spawn, and only then is it read.
            // Config lives in stbc.revival.cfg, bound once in
            // Plugin.Awake (MergedConfig); pick the entry up here.
            BehaviorEnabledEntry = MergedConfig.EnemyBehaviorEnabled;

            Write("START EnemyAI behaviour merged into StbcRevival 0.8.5 (ex v" + Version + ")"
                + " | room gate deferred (reads on first mission sample)"
                + " | behavior.enabled=" + BehaviorEnabled());

            try
            {
                RegisterPatches(harmony);
                Write("START patches applied OK (diag + behaviour)");
            }
            catch (Exception e)
            {
                Write("START PATCH FAILURE: " + e);
                StbcRevival.Plugin.Log.LogError("enemy-ai: patch failure: " + e);
            }

            // Bracket-order verdict is DEFERRED to the first mission
            // sample (EnemyAIPlugin.CheckBracketOnce, called from
            // Patch_Sample): at this point ScienceEffects has not
            // applied yet — it patches in Patches.ApplyDeferred
            // (Plugin.cs:455), after this Register — so a startup
            // check can never see its 600 postfix and would report a
            // false MISMATCH. The line below just records that the
            // verdict is pending.
            Write("MHHGGHHKMKN patch order: startup check deferred to first mission sample (ScienceEffects applies in ApplyDeferred, after this Register)");
        }

        // Scoped registration: every [HarmonyPatch] class in the
        // EnemyAI files, listed explicitly in declaration order.
        // Never PatchAll on the merged assembly - that would pick up
        // Revival's own patch classes too.
        private static void RegisterPatches(Harmony harmony)
        {
            Type[] patchTypes = new Type[]
            {
                typeof(Patch_BehaviorSpawnPrefix),
                typeof(Patch_BehaviorSpawnPostfix),
                typeof(Patch_BehaviorDespawn),
                typeof(Patch_BehaviorAttackSelector),
                typeof(Patch_BehaviorTarget),
                typeof(Patch_BehaviorNav),
                typeof(Patch_BehaviorBackstop),
                typeof(Patch_FireSuppress),
                typeof(Patch_RollCompose),
                // Patch_SpeedCap_SavePristine / _RestorePristine are NOT applied
                // (30 Nov 2026): they put the tree's speed back before the
                // game's move ran, which cancelled Revival's own handling of
                // enemy speed while 3D was on (slowing into turns, easing in
                // to a destination, engine power). Revival's stays; the
                // Patch_SpeedCap postfix still runs last and sets its share
                // for the next tick.
                typeof(Patch_SpeedCap),
                typeof(Patch_Spawn),
                typeof(Patch_Despawn),
                typeof(Patch_CaptureAttackSelector),
                typeof(Patch_Sample),
                typeof(Patch_TargetChange),
                typeof(Patch_NavPlacement),
            };
            foreach (Type patchType in patchTypes)
                harmony.CreateClassProcessor(patchType).Patch();
        }

        // Option B bracket check (merge plan section 4.2): the
        // MHHGGHHKMKN patch order on AgentShip must be prefixes
        // [save 800, Revival 400, restore 300] and postfixes
        // [ScienceEffects (High), Revival 400, ours 0 (Last)]. Log the
        // effective order on the first mission sample (deferred —
        // see Register) so a wrong order is visible in
        // enemy-ai.log instead of silent.
        // One-shot deferred bracket check (see Register above).
        private static bool s_bracketChecked;

        internal static void CheckBracketOnce()
        {
            if (s_bracketChecked) return;
            s_bracketChecked = true;
            try
            {
                LogPatchOrder();
            }
            catch (Exception e)
            {
                Write("MHHGGHHKMKN patch-order check failed: " + e.Message);
            }
        }

        private static void LogPatchOrder()
        {
            MethodInfo move = AccessTools.DeclaredMethod(typeof(AI.AgentShip), "MHHGGHHKMKN");
            if (move == null)
            {
                Write("MHHGGHHKMKN patch order: AgentShip.MHHGGHHKMKN not found");
                return;
            }
            HarmonyLib.Patches info = Harmony.GetPatchInfo(move);
            if (info == null)
            {
                Write("MHHGGHHKMKN patch order: no patches found");
                return;
            }
            Patch[] prefixes = new Patch[info.Prefixes.Count];
            info.Prefixes.CopyTo(prefixes, 0);
            Array.Sort(prefixes, (a, b) => b.priority.CompareTo(a.priority));
            Patch[] postfixes = new Patch[info.Postfixes.Count];
            info.Postfixes.CopyTo(postfixes, 0);
            // The order they run in: postfixes too go from the highest priority down.
            Array.Sort(postfixes, (a, b) => b.priority.CompareTo(a.priority));
            string pre = "";
            for (int i = 0; i < prefixes.Length; i++)
            {
                if (i > 0) pre += ", ";
                pre += PatchName(prefixes[i]);
            }
            string post = "";
            for (int i = 0; i < postfixes.Length; i++)
            {
                if (i > 0) post += ", ";
                post += PatchName(postfixes[i]);
            }
            bool ok = postfixes.Length >= 3
                && postfixes[postfixes.Length - 1].PatchMethod != null
                && postfixes[postfixes.Length - 1].PatchMethod.DeclaringType == typeof(Patch_SpeedCap);
            Write("MHHGGHHKMKN patch order: prefixes [" + pre + "] postfixes [" + post + "] - bracket "
                + (ok ? "OK" : "MISMATCH (expected ours last)"));
        }

        private static string PatchName(Patch patch)
        {
            if (patch.PatchMethod != null && patch.PatchMethod.DeclaringType != null)
                return patch.PatchMethod.DeclaringType.Name + "." + patch.PatchMethod.Name
                    + ":" + patch.priority;
            return patch.owner + ":" + patch.priority;
        }

        // One log sink for the whole DLL. Every line carries the
        // "enemy-ai:" prefix so it greps cleanly out of enemy-ai.log
        // and can never be mistaken for a roll-patch.log line.
        internal static void Write(string line)
        {
            MergedLog.Enemy(line);
        }

        // Diag runs on the host only (the AI tree only ticks there).
        // Returns false on a client, and logs the fact exactly once.
        // And only in a 3D MOVEMENT mission: with the toggle off this
        // used to write a line per AI ship per second (flushed to disk)
        // on every host, in every mission. Off is stock Revival: no
        // samples, no event lines.
        internal static bool DiagActive()
        {
            // The diag only writes log lines (a SAMPLE per ship per second,
            // TARGET, PATTERN...): nothing to gather unless they are wanted.
            if (!MergedLog.Verbose) return false;
            if (!EnemyAIRoomGate.IsHostOrSolo())
            {
                if (!HostOnlyWarned)
                {
                    HostOnlyWarned = true;
                    Write("NOTHOST diag idle: this client is not the host, AI state is host-side only");
                }
                return false;
            }
            bool? f3d = EnemyAIRoomGate.ReadF3D();
            return f3d.HasValue && f3d.Value;
        }
    }
}
