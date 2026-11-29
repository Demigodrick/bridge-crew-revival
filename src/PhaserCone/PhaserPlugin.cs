// PhaserPlugin - was PhaserDLL.dll v0.1.12 (rocky.stbc.phasercone).
// Phaser cone plugin: config, log, patch registration, sweep manager seed.
// Gated by the F3D toggle (Flight3D.Enabled). Toggle off = vanilla, except the hotkey + ROLL rows (section 9).
// Merged into StbcRevival.dll (Revival 0.8.5); namespace and file name unchanged.
// PhaserDLL - v0.1.10: the phaser cone (Cleo's design, approved 26 Nov 2026).
//
// Separate DLL from RollPatch and EnemyAI. Own BepInPlugin GUID, own Harmony
// instance, own log file (phaser-cone.log), own config. It never patches
// RollPatch or EnemyAI code, never touches their files, and never patches AI
// ships (FireWeaponGroup / NPCPhaser.Fire). PLAYER ONLY.
//
// The cone: two synced copies of Cleo's teardrop mesh. An invisible convex
// MeshCollider trigger (the decimated 252-tri mesh) in world space at the
// player ship, and visible per-vertex-fresnel render copies (the pretty mesh)
// on the tactical AND helm 3D maps. A Harmony prefix on
// BeamWeaponClient.IsTargetInCone returns the cone's verdict, so the cone
// gates the stock FIRE button (the TAC FIRE button invokes the stock onClick,
// which requires CanFire).
//
// Fire gate = the MATH check (authoritative, deterministic). The trigger is
// the independent physics confirmation; on disagreement the math wins and a
// PHASERCONE MISMATCH line is written. Config UseTriggerAsGate (default
// false) makes the trigger the gate when it has a fresh report for the
// current target.
//
// Version 0.1.10. Unity 5.4.4p1 / BepInEx 5 / HarmonyX / net35.
//
// v0.1.5 (26 Nov 2026, Cleo's flight feedback): cone size VERIFIED, not
// changed - the SCALE lines prove the rendered length is the curve value
// (WorldToNavMap x 0.20 m): 7.5 km = 0.0634 m tac, 15 km = 0.1038 m,
// 20 km = 0.1258 m. The small look at low pips is the curve, not a bug
// (7.5 km is genuinely short range). Slew 8 -> 6.4 deg/s (20% slower,
// Cleo's call) and the slew now eases in over the first 0.4 s of a move
// and eases out over the last 8 deg, instead of a constant speed.
// NOTE: the live BepInEx config file already has SweepRateDegPerSec = 8,
// so the code default change alone does NOT take effect -
// set-sweep-015.ps1 sets it to 6.4 in the config file after install.
// No cone composition fix: proven (26 Nov) the cone already follows the
// map parent automatically and the inverse-pitch composition would break
// it, so ApplyPivotRotation is untouched.
//
// v0.1.6 (27 Nov 2026, Cleo's 199 flight feedback): slew 6.4 -> 5.76 deg/s
// (another 10% slower, Cleo's call; ease in/out and the 0.5 s re-aim are
// unchanged). Cone 10% bigger across the board: the RENDER scale is x1.10
// (length and diameter) to account for the new teardrop shape; the trigger
// and the gate math are untouched, so the fire decision is unchanged.
// Cone now tracks map zoom on both maps: the WorldToNavMap curve is
// zoom-aware per station (proven by the 199 flight log, tac and helm
// curves differ ~12.5% at the same range), but ApplyScale only ran on a
// range change, so a zoom change left the cone at the old size. The tick
// now re-scales when either station's curve moves (0.5 s cadence, ZOOM
// log line, 2 s throttle). NOTE: the live BepInEx config file already has
// SweepRateDegPerSec = 6.4, so the code default change alone does NOT take
// effect - set-sweep-016.ps1 sets it to 5.76 in the config file after install.
//
// v0.1.7 (27 Nov 2026, 203 flight feedback): the trigger/math alignment
// is a PROFILE fix, not a trigger shrink - the old 5-point table's tail
// chord underestimated the real teardrop radius by up to 0.39 mesh units
// (~2900 m at 20 km), which is exactly the 7 one-directional MISMATCHes
// ("trigger True, math False" at the far end); the table is now the 27
// measured pretty-mesh rings. Bolt attribution: PollBolts() logs each new
// BeamTurretBolt once as PLAYER or ENEMY (firing-ship field CICJEEAADBB,
// proven by RollPatch 0.2.202), so the log proves whether the player's
// bolts fire when the cone is green. TRIGGER parent log: the trigger root
// GO's full hierarchy path at build. Sweep, slew, size, zoom, gate logic
// unchanged.
//
// v0.1.8 (27 Nov 2026, Cleo's 206 flight feedback): envelope narrowed
// +/-70 -> +/-55 deg (140 -> 110 total, Cleo's call: "bring the angle in").
// The live config already has EnvelopeDeg = 70, so the code default change
// alone does NOT take effect - set-envelope-017.ps1 sets it to 55 in the
// config file after install (same pattern as the slew sets). The envelope is
// the sweep limit only (RecomputeDesired clamps yaw/pitch to +/-env); the
// 27-ring profile, the trigger mesh, slew 5.76, size x1.10, zoom scaling and
// gate logic are unchanged. Green is now a stricter condition, so a green
// target is well within the fire arc. The fire condition itself is NOT
// changed here - a separate diagnostics agent is investigating whether the
// game uses the old arc for the actual fire decision.
// "Doesn't shoot" (199 flight): investigated, NOT the gate - the log shows
// CANFIRE True (allowed, gateRan=True, locked=True, green, agree=147,
// mismatch=0) twice, but ZERO FIRE lines, so OnFirePhasers never ran: the
// FIRE press never reached the game. The hands are the blocker (broken,
// separate research task). No gate change in this build.
//
// v0.1.12 (28 Nov 2026, Cleo 23:24 EST flight feedback): envelope narrowed
// +/-55 -> +/-40 deg (110 -> 80 total, Cleo's call: "bring the angle in
// 15 degrees"). NOTE: the live config already has EnvelopeDeg = 55, so
// the code default change alone does NOT take effect -
// set-envelope-022.ps1 sets it to 40 in the config file after install
// (same pattern as the slew/envelope sets). Sweep 6.62, 0.5 s re-aim,
// size x1.10, green = inside AND CanFire, all unchanged.
//
// v0.1.11 (28 Nov 2026, FPS round 2 + production polish):
// no behaviour change. BuildRender and ResolveNavMaps retry their scene
// searches at 1 Hz instead of every frame while a map is still missing
// (GameObject.Find / FindObjectsOfType); fresnel divides once per vertex
// instead of a Vector3 divide; the fresnel defaults are the single
// source of truth (PhaserPlugin binds PhaserCone.Fresnel* instead of
// duplicated literals); silent catches now say why they swallow.
// Sweep 6.62, envelope +/-40 (was +/-55 before v0.1.12), 0.5 s re-aim, size x1.10, green = inside
// AND CanFire, all unchanged.
//
// v0.1.10 (28 Nov 2026, audit bug-fix pass, Cleo: bug fixing NOW):
// perf + dead-code only, no behaviour change. CurveAt caches a direct
// delegate for NavMap.WorldToNavMap (was MethodInfo.Invoke + new
// object[] + boxing per call); fresnel caches Camera.main and uses
// x*x when FresnelPower == 2f; PollBolts reuses one scratch HashSet.
// Six dead getters removed (IsBuilt, IsLocked, TargetName, YawDeg,
// PitchDeg, Range - verified no callers, no string lookups, no
// cross-DLL refs). NOT changed: AutoFlush (the log is the only flight
// diagnostic - a buffered flush could lose the lines before a crash),
// the empty catch blocks (best-effort destroys / already-logged
// material build / diagnostic-only bolt poll), NoteTrigger (live:
// PhaserConeTrigger calls it). Sweep 6.62, envelope +/-40 (was +/-55 before v0.1.12), 0.5 s
// re-aim, size x1.10, green = inside AND CanFire, all unchanged.
//
// v0.1.9 (27 Nov 2026, Cleo's 208 flight feedback): slew 5.76 -> 6.62 deg/s
// (15% faster, Cleo's call; ease in/out and the 0.5 s re-aim unchanged).
// NOTE: the live config already has SweepRateDegPerSec = 5.76, so the code
// default change alone does NOT take effect - set-sweep-018.ps1 sets it to
// 6.62 in the config file after install. Green is now the fire condition,
// not just the cone geometry: the lock requires MathInside AND CanFire
// (the game's full check - range, cooldown, power, energy, and the gate
// itself). Root cause of "green but not shooting": MathInside alone is
// looser than CanFire, so the cone showed green while a stock check
// (usually the cooldown between shots) blocked the fire, typically with
// the target just outside the cone's edge. The fire condition itself is
// NOT changed - only the colour now agrees with it. Envelope +/-40 (was +/-55 before v0.1.12),
// 0.5 s re-aim, size x1.10, trigger, gate logic unchanged.
//
// v0.1.4 (26 Nov 2026, Cleo's flight feedback): the fresnel HUE never
// reached the GPU - the mesh.colors upload was gated on ALPHA delta only,
// so a lock hue change (orange->green) with a static view never uploaded
// and the visible cone stayed orange while LOCK/FIRE said green. The
// upload is now forced on hue change (lastHue per copy, with a FRESNEL
// hue uploaded log line). Slew 20 -> 8 deg/s (40%, Cleo's call) and the
// desired bearing is lerped (halfway per 0.5 s re-aim) so the cone stops
// chasing the re-aim jumps (FIRE yaw swung +27.5 to -29.3). agree/mismatch
// now compare the trigger's fresh report against the math (before,
// verdict==math always when UseTriggerAsGate was off, so agree just
// counted Gate calls - and the 60 s heartbeat never fired inside the
// short D5 engagement, so agree stayed 0). The alternating CANFIRE False
// is the stock fire cycle (cooldown between shots), benign - the cone
// never blocked a shot. NOTE: the live BepInEx config file already has
// SweepRateDegPerSec = 20, so the code default change alone does NOT take
// effect - set-sweep-014.ps1 sets it to 8 in the config file after install.
//
// v0.1.3 (26 Nov 2026, Cleo's flight feedback): the gate/slew/lock were
// STILL dead in 0.1.2 - FMDNNFLLMMN is a PUBLIC PROPERTY on SubsystemFacade,
// not a field on Subsystem, so GetField returned null on every call (the
// same trap as ICIOFECOJKP in v0.1.1, one member deeper). All reflection
// reads now go through FindMember (property-first hierarchy walk). ReadPips
// fixed the same way (OANIPEEJPKG + CLCKBILCFMP are properties). The
// CURVE fallback log now says whether the method or the NavMap is missing,
// and the heartbeat proves the cone reaches the target (tgtMapR vs coneLen).
//
// v0.1.2 (26 Nov 2026, Cleo's flight feedback): the cone pointed backwards
// (render +Z vs dead-ahead root -Z - now +180 deg yaw, tip at the nose),
// the fire gate never engaged (GetShip read ICIOFECOJKP with GetField but
// it is a PROPERTY - now GetProperty, with loud GETSHIP diagnostics),
// helm gets a render copy too, the render length comes from the game's own
// WorldToNavMap curve (not the linear factor), and the fresnel is way down
// (power 2.0, centre 0.08, rim 0.30 - config-tunable).

using System;
using System.IO;
using BepInEx;
using BepInEx.Configuration;
using HarmonyLib;
using StbcRevival;
using UnityEngine;

namespace PhaserDLL
{
    public class PhaserPlugin
    {
        public const string Version = "0.1.12";

        internal static ConfigEntry<bool> EnabledEntry;
        internal static ConfigEntry<bool> UseTriggerAsGateEntry;
        internal static ConfigEntry<float> SweepRateEntry;
        internal static ConfigEntry<float> EnvelopeEntry;
        internal static ConfigEntry<float> ReaimIntervalEntry;
        internal static ConfigEntry<float> FresnelPowerEntry;
        internal static ConfigEntry<float> FresnelCentreAlphaEntry;
        internal static ConfigEntry<float> FresnelRimAlphaEntry;

        internal static bool Enabled()
        {
            try
            {
                if (EnabledEntry == null) return true;
                return EnabledEntry.Value;
            }
            catch { return true; }
        }

        internal static bool UseTriggerAsGate()
        {
            try
            {
                if (UseTriggerAsGateEntry == null) return false;
                return UseTriggerAsGateEntry.Value;
            }
            catch { return false; }
        }

        internal static float SweepRateDegPerSec()
        {
            try
            {
                if (SweepRateEntry == null) return 6.62f;
                return SweepRateEntry.Value;
            }
            catch { return 6.62f; }
        }

        internal static float EnvelopeDeg()
        {
            try
            {
                if (EnvelopeEntry == null) return 40f;
                return EnvelopeEntry.Value;
            }
            catch { return 40f; }
        }

        internal static float ReaimIntervalS()
        {
            try
            {
                if (ReaimIntervalEntry == null) return 0.5f;
                return ReaimIntervalEntry.Value;
            }
            catch { return 0.5f; }
        }

        // Fresnel look (v0.1.2: way down from the v0.1.0/0.1.1 values,
        // which saturated the 1,788-tri mesh into fully opaque).
        // Defaults: power 2.0, centre alpha 0.08, rim alpha 0.30.
        internal static float FresnelPower()
        {
            try
            {
                if (FresnelPowerEntry == null) return PhaserCone.FresnelPower;
                return FresnelPowerEntry.Value;
            }
            catch { return PhaserCone.FresnelPower; }
        }

        internal static float FresnelCentreAlpha()
        {
            try
            {
                if (FresnelCentreAlphaEntry == null) return PhaserCone.FresnelCentreAlpha;
                return FresnelCentreAlphaEntry.Value;
            }
            catch { return PhaserCone.FresnelCentreAlpha; }
        }

        internal static float FresnelRimAlpha()
        {
            try
            {
                if (FresnelRimAlphaEntry == null) return PhaserCone.FresnelRimAlpha;
                return FresnelRimAlphaEntry.Value;
            }
            catch { return PhaserCone.FresnelRimAlpha; }
        }

        internal static void Register(Harmony harmony)
        {
            // The room gate is NOT read here. Same rule as EnemyAI
            // (25 Nov 2026 black screen): touching the Photon type
            // before a mission is running poisons it for the session.
            // The gate is armed by the manager tick, which only touches
            // Photon after a BeamWeaponClient exists (a mission is
            // running) - same safety argument as the old IsTargetInCone
            // arming, but the cone no longer waits for the first shot
            // (v0.1.1: v0.1.0 only armed from the prefix, so with the
            // toggle on and no firing the cone never appeared).
            // Config lives in stbc.revival.cfg, bound once in
            // Plugin.Awake (MergedConfig); pick the entries up here.
            EnabledEntry = MergedConfig.PhaserEnabled;
            UseTriggerAsGateEntry = MergedConfig.PhaserUseTriggerAsGate;
            SweepRateEntry = MergedConfig.PhaserSweepRateDegPerSec;
            EnvelopeEntry = MergedConfig.PhaserEnvelopeDeg;
            ReaimIntervalEntry = MergedConfig.PhaserReaimIntervalS;
            FresnelPowerEntry = MergedConfig.PhaserFresnelPower;
            FresnelCentreAlphaEntry = MergedConfig.PhaserFresnelCentreAlpha;
            FresnelRimAlphaEntry = MergedConfig.PhaserFresnelRimAlpha;


            Write("START PhaserDLL merged into StbcRevival 0.8.5 (ex v" + Version + ")"
                + " | room gate armed by the manager tick (client found = mission running)"
                + " | enabled=" + Enabled()
                + " | useTriggerAsGate=" + UseTriggerAsGate()
                + " | sweep=" + SweepRateDegPerSec().ToString("F2") + " deg/s"
                + " | size=x1.10"
                + " | envelope=+/-" + EnvelopeDeg().ToString("F0") + " deg"
                + " | reaim=" + ReaimIntervalS().ToString("F2") + " s"
                + " | fresnel power=" + FresnelPower().ToString("F1") + " centre=" + FresnelCentreAlpha().ToString("F2") + " rim=" + FresnelRimAlpha().ToString("F2"));

            try
            {
                PhaserPatches.ApplyAll(harmony);
            }
            catch (Exception e)
            {
                Write("START PATCH FAILURE: " + e);
                StbcRevival.Plugin.Log.LogError("phaser-cone: patch failure: " + e);
            }

            // v0.1.1: seed the sweep manager at load. v0.1.0 created it
            // only inside EnsureBuilt, which is only reached from the
            // IsTargetInCone prefix (or the tick, which needs the
            // manager) - so the cone never built until the first shot.
            // The manager is a persistent root GO (DontDestroyOnLoad);
            // its tick finds the client, arms the gate, and builds the
            // cone as soon as a mission is running, with no firing.
            // Creating a GameObject touches no Photon type, so the
            // black-screen rule still holds.
            try
            {
                PhaserCone.EnsureManager();
                Write("MANAGER seeded at load (DontDestroyOnLoad); tick arms the gate + builds the cone when a mission is running, no fire needed");
            }
            catch (Exception e)
            {
                Write("MANAGER seed at load FAILED (" + e.GetType().Name + ": " + e.Message + "); cone falls back to the v0.1.0 seed (first shot)");
                StbcRevival.Plugin.Log.LogError("phaser-cone: manager seed failed: " + e);
            }
        }

        // One log sink for the whole DLL. Every line carries the
        // "phaser-cone:" prefix so it greps cleanly out of
        // phaser-cone.log and can never be mistaken for a
        // roll-patch.log or enemy-ai.log line. It never throws: a
        // logging failure must not break the game.
        internal static void Write(string line)
        {
            MergedLog.Phaser(line);
        }
    }
}
