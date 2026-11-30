// EnemyAIBuild2 - was EnemyAI.dll v0.2.6 (rocky.stbc.enemyai).
// Enemy AI Build 2: LOS + hide, rolls, agility, speed/turn tradeoff, hard speed cap, Option B bracket.
// Gated by the F3D toggle (Flight3D.Enabled). Toggle off = vanilla, except the hotkey + ROLL rows (section 9).
// Merged into StbcRevival.dll (Revival 0.8.5); namespace and file name unchanged.
// EnemyAIBuild2 - Build 2 (v0.2.1): LOS + hide (behavior-design §20),
// rolls (§21), agility (§agility-design).
//
// Separate DLL from RollPatch. Never touches RollPatch code, its DLL,
// or its staging. Own Harmony instance (the plugin's PatchAll picks
// up every patch class in this assembly).
//
// SPEED CAP (Cleo, 26 Nov 2026): no ship's speed may exceed 5000,
// the max speed of the Aegis without routes. Finding (decompile,
// C:\STBCREV\decompile\full\): there is NO temporary speed-boost
// mechanism in the AI code - no overdrive, no impulse burst, no
// engine-boost call. The speed share (blackboard EMFCFEPAGHL) is set
// only by the pattern's move node (AI/JIJPOKNLMBM.cs, a BT node whose
// constructor takes the pattern's speed argument: Strafe approach 2,
// strafe 0.5, reset 3 - AI/Strafe.cs:13/:35/:54). The boost pass is
// therefore marker-geometry only: a far marker makes the pattern use
// its approach/reset speed (share up to 3). The DLL never writes the
// speed share, so no maneuver can raise it. The maximum AI combat
// speed is share 3 x _maxSpeed 60 x fixedDeltaTime 0.02 x
// UnitToMeterScale 10 = 36 system units/s (AI/AgentShip.cs:2620,
// :2632), far below 5000 in any unit. The large JIJPOKNLMBM speed
// values (~700-1900) are the game's own impulse/warp travel speeds,
// used by travel nodes, never by combat patterns, and never invoked
// by this DLL. The cap is therefore satisfied by construction; the
// MHHGGHHKMKN postfix below is a hard safety net that clamps the
// velocity to 5000 during a maneuver if it ever exceeded it (it
// should never fire - a SPEEDCAP line would prove it did).
//
// DESIGN CORRECTIONS applied here (all from prefab reads at
// implementation time, 26 Nov 2026):
//   - Romulan Scout: the agility design said its SmoothDamp time is
//     the 0.5 s code default (0.5 -> 0.3 s). Its prefab
//     ("Ship - Romulan Scout.prefab") actually sets
//     _tngFaceSmoothTime: 1.5, _tngFaceMaxSpeed: 30. Corrected:
//     1.5 -> 0.9 s (Fighter factor x0.6), tau 0.9 s, not 0.3 s.
//   - Romulan Medium (Aquila): the design assumed a curve path
//     (x2 -> ~2 s, §9.3). Its prefab ("Ship - Romulan Medium.prefab")
//     actually sets _tngUseSmoothDamp: 1, _tngFaceSmoothTime: 2,
//     _tngFaceMaxSpeed: 25, _maxSpeed: 30. Corrected: SmoothDamp,
//     factor x0.5 (Medium) -> 2.0 -> 1.0 s, tau 1.0 s.
//   - D'deridex: confirmed 2.5 -> 1.25 s (x0.5 Capital), as designed.
//   - The design's "150 u/s at _maxSpeed 50" (§6.1.4) is loose: it
//     ignores the fixedDeltaTime x UnitToMeterScale (x0.2) factor in
//     MHHGGHHKMKN. The real max is ~36 system units/s, not 150.
//   - Spawn orientation is set in the JFBMOICFCEL PREFIX (SetupSpawn),
//     as the agility design §2.4/§5.1 specifies (the base call
//     captures the rotation at :1112), with a guard that skips the
//     write if the ship has not been placed yet (position near zero).
//   - The breakaway-roll trigger rides the 1 Hz Backstop (same
//     cadence as the diag sample loop the design names), not the diag
//     Patch_Sample itself, so all behaviour stays in this module.
//   - The LOS reposition is stored as an ABSOLUTE destination (the
//     verified-clear candidate position), not as an offset added to
//     the pattern's marker: the candidate was verified as a
//     destination, so the ship flies to it. The height bias is still
//     added on top, per agility §7.
//   - Hide exit "attacker no longer has LOS" is implemented as the
//     attacker being destroyed, having stopped targeting this ship,
//     or having left the fight (> 15000 m): a rock blocking the
//     attacker's LOS is the hide WORKING, not a reason to exit (the
//     ship would pop out after 1 s and never recover shields).
//   - The hide "attacker" includes the player's ship (checked
//     directly by LOS): the §3 attacker registry only tracks AI
//     ships, so without the player a Romulan shot only by the player
//     would never hide.

using System;
using System.Collections.Generic;
using System.Reflection;
using AI;
using HarmonyLib;
using Sector;
using UnityEngine;

namespace EnemyAI
{
    // Maneuver kind (agility-design §4).
    internal enum ManeuverKind
    {
        None,
        BoostPass,
        ColdOrbit,
        VerticalLoop,
        DriftTurn,
        LateralSlide,
        Corkscrew
    }

    // Agility class (agility-design §3.2, Appendix A).
    internal enum AgilityClass
    {
        None,
        Fighter,
        Medium,
        Capital
    }

    internal static class EnemyAIAgility
    {
        // Cleo's speed cap (26 Nov 2026): 5000, the max speed of the
        // Aegis without routes. DISPLAY units (engineering console
        // shows maxSpeed x 100). Retained as the reference value;
        // the velocity clamp in Patch_SpeedCap is now the real
        // per-ship limit (3 x _maxSpeed x 0.2 m/s), not this number
        // in m/s (v0.2.1 compared a ~30 m/s velocity against 5000
        // and never fired).
        internal const double SpeedCap = 5000.0;

        // ---- class mapping (agility-design Appendix A) ----
        internal static AgilityClass ClassFor(ShipClass cls)
        {
            switch (cls)
            {
                case ShipClass.KlingonD5:
                case ShipClass.KlingonBird:
                case ShipClass.RomulanScoutSniper:
                case ShipClass.RomulanScoutMineLayer:
                case ShipClass.Science:
                    return AgilityClass.Fighter;
                case ShipClass.KlingonWarbird:
                case ShipClass.KlingonFlagship:
                case ShipClass.RomulanMedium:
                case ShipClass.Pirate:
                case ShipClass.Federation:
                    return AgilityClass.Medium;
                case ShipClass.RomulanDeridex:
                    return AgilityClass.Capital;
                default:
                    return AgilityClass.None;
            }
        }

        // v0.2.2 - target nose time constant by agility class,
        // anchored on the PLAYER ship (Cleo: base it on the Aegis).
        // Aegis full-speed turn rate: max yaw 7 deg/s
        // (SimpleEngineClient._maxYawVel; live _maxYawAcc = 3.00
        // deg/s^2). The AI nose closes exponentially with
        // tau = 1 / (25 calls/s x curve value), so the initial rate
        // for a demanded angle D is D / tau. For a 30 deg demand:
        // Fighter 10 deg/s (1.4x Aegis), Medium 6.7 deg/s (~1.0x
        // Aegis), Capital 5 deg/s (0.7x Aegis). Smaller ships faster,
        // larger ships slower - the ratios to the Aegis at a 30 deg
        // demand are Fighter 1.4x, Medium 1.0x, Capital 0.7x.
        internal static float TargetTau(AgilityClass ac)
        {
            if (ac == AgilityClass.Fighter) return 3.0f;
            if (ac == AgilityClass.Medium) return 4.5f;
            if (ac == AgilityClass.Capital) return 6.0f;
            return 0f;
        }

        // Spawn orientation bounds by agility class (§5.2).
        internal static void SpawnBounds(AgilityClass ac, out float pitchBound, out float rollBound)
        {
            if (ac == AgilityClass.Fighter) { pitchBound = 30f; rollBound = 45f; return; }
            if (ac == AgilityClass.Medium) { pitchBound = 20f; rollBound = 30f; return; }
            if (ac == AgilityClass.Capital) { pitchBound = 15f; rollBound = 20f; return; }
            pitchBound = 0f; rollBound = 0f;
        }

        // ---- faster nose (§3.1), v0.2.2 retune ----
        // At spawn: the multiplier is derived PER SHIP from its own
        // stock rate, not a hardcoded class multiplier. Curve ships:
        // read the stock curve's left-end value t0 (the initial turn
        // rate factor), tau_stock = 1 / (25 x t0), mult =
        // tau_stock / tau_target(class); the curve is scaled by mult
        // (shape preserved). SmoothDamp ships: _tngFaceSmoothTime is
        // the time constant itself, so it is set to tau_target
        // directly. Per-ship instance fields only; the prefab asset
        // is untouched. Returns false if the tune could not be
        // applied (ship keeps its stock rate).
        internal static bool TuneNose(AgentShip ship, BehaviorState st)
        {
            if (ship == null || st == null) return false;
            AgilityClass ac = ClassFor(st.shipClass);
            if (ac == AgilityClass.None) return false;
            float targetTau = TargetTau(ac);
            if (targetTau <= 0f) return false;
            try
            {
                object useSmooth = Refl.Get(ship, "_tngUseSmoothDamp");
                bool smooth = false;
                if (useSmooth != null) smooth = Convert.ToBoolean(useSmooth);
                if (smooth)
                {
                    object oldObj = Refl.Get(ship, "_tngFaceSmoothTime");
                    if (oldObj == null) return false;
                    float oldTime = Convert.ToSingle(oldObj);
                    if (oldTime <= 0f || float.IsNaN(oldTime)) return false;
                    // The SmoothDamp time IS the time constant: set it
                    // to the class target directly (v0.2.1 multiplied
                    // it by 0.5-0.6, which made it far too fast).
                    float newTime = targetTau;
                    FieldInfo f = Refl.Field(typeof(AgentShip), "_tngFaceSmoothTime");
                    if (f == null) return false;
                    f.SetValue(ship, newTime);
                    st.steeringPath = "smoothdamp";
                    st.turnRateMultiplier = oldTime / newTime;
                    st.agilityTau = targetTau;
                    st.agilityTuned = true;
                    st.agilitySmoothOld = oldTime;
                    st.agilitySmoothNew = newTime;
                    return true;
                }
                else
                {
                    object curveObj = Refl.Get(ship, "_turnRateCurve");
                    AnimationCurve curve = curveObj as AnimationCurve;
                    if (curve == null) return false;
                    Keyframe[] keys = curve.keys;
                    if (keys == null || keys.Length == 0) return false;
                    // Stock tau from the curve's left-end value (the
                    // initial turn rate factor). Fall back to the
                    // largest keyframe value if the first key is ~0
                    // (a ramp-up curve). Clamp the multiplier so a
                    // degenerate curve can never produce an extreme.
                    float t0 = keys[0].value;
                    if (t0 < 0.05f)
                    {
                        float m = 0f;
                        for (int i = 0; i < keys.Length; i++)
                            if (keys[i].value > m) m = keys[i].value;
                        t0 = m;
                    }
                    if (t0 < 0.05f) return false;
                    float tauStock = 1f / (25f * t0);
                    float mult = tauStock / targetTau;
                    if (mult < 0.3f) mult = 0.3f;
                    if (mult > 3.0f) mult = 3.0f;
                    Keyframe[] scaled = new Keyframe[keys.Length];
                    for (int i = 0; i < keys.Length; i++)
                    {
                        scaled[i] = new Keyframe(keys[i].time, keys[i].value * mult,
                            keys[i].inTangent * mult, keys[i].outTangent * mult);
                    }
                    AnimationCurve replacement = new AnimationCurve(scaled);
                    FieldInfo f = Refl.Field(typeof(AgentShip), "_turnRateCurve");
                    if (f == null) return false;
                    f.SetValue(ship, replacement);
                    st.steeringPath = "curve";
                    st.turnRateMultiplier = mult;
                    st.agilityTau = targetTau;
                    st.agilityTuned = true;
                    st.agilitySmoothOld = tauStock;
                    st.agilitySmoothNew = targetTau;
                    return true;
                }
            }
            catch (Exception e)
            {
                EnemyAIPlugin.Write("AGILITY error: name=" + st.name + " tune-failed (" + e.Message + ")");
                return false;
            }
        }

        // ---- random spawn orientation (§5.1) ----
        // In the JFBMOICFCEL prefix, after classification and the
        // nose tune, before the base call captures the rotation
        // (:1112). Guard: if the ship has not been placed yet
        // (position near zero), skip the write entirely.
        internal static void RandomizeSpawnOrientation(AgentShip ship, BehaviorState st)
        {
            if (ship == null || st == null) return;
            AgilityClass ac = ClassFor(st.shipClass);
            if (ac == AgilityClass.None) return;
            try
            {
                SystemTransform st2 = ship.ALPAOOKFIEE;
                if (st2 == null) return;
                Vector3d pos = st2.Position;
                if (pos.sqrMagnitude < 1.0) return; // not placed yet; do not touch
                float pitchBound, rollBound;
                SpawnBounds(ac, out pitchBound, out rollBound);
                float pitch = EnemyAIBehavior.RandUniform(st.random, -pitchBound, pitchBound);
                float roll = EnemyAIBehavior.RandUniform(st.random, -rollBound, rollBound);
                float yaw = EnemyAIBehavior.RandUniform(st.random, 0f, 360f);
                st.spawnPitch = pitch;
                st.spawnRoll = roll;
                st.spawnYaw = yaw;
                Quaternion rot = Quaternion.Euler(pitch, yaw, roll);
                st2.UpdatePositionRotation(pos, rot);
            }
            catch (Exception e)
            {
                EnemyAIPlugin.Write("AGILITY error: name=" + st.name + " spawn-ori-failed (" + e.Message + ")");
            }
        }

        // The AGILITY line at spawn (§8.2): ship, class, steering
        // path, multiplier/smooth time, resulting tau, spawn
        // orientation. Written from SetupSpawn after the tune and
        // the orientation, so one line carries both.
        internal static void LogAgility(BehaviorState st)
        {
            if (st == null) return;
            string line = "AGILITY name=" + st.name
                + " class=" + ClassFor(st.shipClass)
                + " path=" + st.steeringPath
                + " mult=" + EnemyAIDiag.N(st.turnRateMultiplier, "F2")
                + " tau=" + EnemyAIDiag.N(st.agilityTau, "F2");
            if (st.steeringPath == "smoothdamp")
            {
                line += " smooth=" + EnemyAIDiag.N(st.agilitySmoothOld, "F2")
                    + "->" + EnemyAIDiag.N(st.agilitySmoothNew, "F2");
            }
            else if (st.steeringPath == "curve")
            {
                // v0.2.2: agilitySmoothOld/New carry the stock tau and
                // the target tau for curve ships (the per-ship anchor).
                line += " tauStock=" + EnemyAIDiag.N(st.agilitySmoothOld, "F2");
            }
            line += " spawnP=" + EnemyAIDiag.N(st.spawnPitch, "F0")
                + " spawnR=" + EnemyAIDiag.N(st.spawnRoll, "F0")
                + " spawnY=" + EnemyAIDiag.N(st.spawnYaw, "F0")
                // v0.2.4: the one motion-transition tau for this ship.
                + " motionTau=" + EnemyAIDiag.N(EnemyAIBehavior.MotionTauFor(st.shipClass), "F1");
            EnemyAIPlugin.Write(line);
        }

        // ---- maneuvers (§4) ----
        // Weights out of 10 per maneuver roll (§4.8), by ship class:
        // [BoostPass, ColdOrbit, VerticalLoop, DriftTurn, LateralSlide, Corkscrew].
        // v0.2.2: VerticalLoop weight 2 -> 1 (it fires half as often;
        // the dive bombs were too frequent as well as too steep).
        internal static int[] ManeuverWeights(ShipClass cls)
        {
            switch (cls)
            {
                case ShipClass.KlingonD5:
                case ShipClass.KlingonBird:
                    return new int[] { 3, 2, 1, 1, 1, 1 };
                case ShipClass.RomulanScoutSniper:
                case ShipClass.RomulanScoutMineLayer:
                    return new int[] { 3, 2, 1, 1, 1, 1 };
                case ShipClass.Science:
                    return new int[] { 3, 2, 1, 1, 1, 1 };
                case ShipClass.KlingonWarbird:
                case ShipClass.KlingonFlagship:
                    return new int[] { 3, 3, 1, 0, 0, 1 };
                case ShipClass.RomulanMedium:
                case ShipClass.Federation:
                    return new int[] { 3, 2, 1, 0, 0, 1 };
                case ShipClass.Pirate:
                    return new int[] { 3, 2, 1, 1, 0, 1 };
                case ShipClass.RomulanDeridex:
                    return new int[] { 4, 3, 1, 0, 0, 0 };
                default:
                    return new int[] { 0, 0, 0, 0, 0, 0 };
            }
        }

        internal static string ManeuverName(ManeuverKind m)
        {
            switch (m)
            {
                case ManeuverKind.BoostPass: return "BoostPass";
                case ManeuverKind.ColdOrbit: return "ColdOrbit";
                case ManeuverKind.VerticalLoop: return "VerticalLoop";
                case ManeuverKind.DriftTurn: return "DriftTurn";
                case ManeuverKind.LateralSlide: return "LateralSlide";
                case ManeuverKind.Corkscrew: return "Corkscrew";
                default: return "None";
            }
        }

        // Orbit radius by agility class (§4.3): Fighter 600, Medium 800, Capital 1000.
        internal static float OrbitRadius(AgilityClass ac)
        {
            if (ac == AgilityClass.Fighter) return 600f;
            if (ac == AgilityClass.Medium) return 800f;
            if (ac == AgilityClass.Capital) return 1000f;
            return 800f;
        }

        // Try to start a maneuver on a juke re-roll (§4.1). 1 in 3
        // chance, only while the juke gate holds, no maneuver active,
        // separation elapsed, and not LOS-suppressed / repositioning /
        // hiding. Returns true if a maneuver started (the caller then
        // skips the plain juke); false means "do a plain juke".
        internal static bool TryStartManeuver(AgentShip ship, BehaviorState st, MNIJEDINGOI bb)
        {
            if (ship == null || st == null || bb == null) return false;
            if (st.maneuver != ManeuverKind.None) return false;
            // v0.2.4 - one transition at a time: never start a maneuver
            // while a roll is active (the roll is a 4 s blend; starting
            // a maneuver on top of it is two independent motions firing
            // at once — the "dive bomb roll" overlap). Defer to the
            // next juke re-roll, 3-6 s later, by which time the roll is
            // done. The juke re-roll still happens (the caller falls
            // through to the plain juke).
            if (st.rolling) return false;
            float now = Time.time;
            if (now < st.maneuverNextAllowed) return false;
            if (st.losBlocked || st.losRepositionActive || st.hiding) return false;
            int[] w = ManeuverWeights(st.shipClass);
            int total = 0;
            for (int i = 0; i < w.Length; i++) total += w[i];
            if (total <= 0) return false;
            double roll = (st.random == null) ? 1.0 : st.random.NextDouble();
            if (roll >= (1.0 / 3.0)) return false;
            // Weighted pick among the available maneuvers.
            double pick = (st.random == null) ? 0.0 : st.random.NextDouble() * total;
            int idx = 0;
            double acc = 0.0;
            for (int i = 0; i < w.Length; i++)
            {
                acc += w[i];
                if (pick <= acc) { idx = i; break; }
                idx = i;
            }
            ManeuverKind kind = ManeuverKind.None;
            switch (idx)
            {
                case 0: kind = ManeuverKind.BoostPass; break;
                case 1: kind = ManeuverKind.ColdOrbit; break;
                case 2: kind = ManeuverKind.VerticalLoop; break;
                case 3: kind = ManeuverKind.DriftTurn; break;
                case 4: kind = ManeuverKind.LateralSlide; break;
                case 5: kind = ManeuverKind.Corkscrew; break;
            }
            if (kind == ManeuverKind.None) return false;
            // Durations (§4.2-§4.7). Two-phase maneuvers split their
            // total into phase 1 + phase 2.
            float dur = 3f;
            float phase1 = 0f;
            AgilityClass ac = ClassFor(st.shipClass);
            switch (kind)
            {
                case ManeuverKind.BoostPass:
                    phase1 = EnemyAIBehavior.RandUniform(st.random, 3f, 4f);
                    dur = phase1 + EnemyAIBehavior.RandUniform(st.random, 2f, 3f);
                    break;
                case ManeuverKind.ColdOrbit:
                    dur = EnemyAIBehavior.RandUniform(st.random, 4f, 6f);
                    break;
                case ManeuverKind.VerticalLoop:
                    // v0.2.4: a real arc — longer and steeper (the dive
                    // bombs were too quick and too steep in 0.2.1, then
                    // too gentle in 0.2.2 to read as an arc). Total
                    // <= 7 s (the hittability bound). Phase 1 climbs at
                    // 30 deg (D'deridex 18 deg); phase 2 dives back.
                    // The ship keeps base speed through the arc (see
                    // Patch_SpeedCap: VerticalLoop is exempt from the
                    // slow-turn reduction — slowing down fights the
                    // climb).
                    phase1 = EnemyAIBehavior.RandUniform(st.random, 3.5f, 4f);
                    dur = phase1 + EnemyAIBehavior.RandUniform(st.random, 2.5f, 3f);
                    break;
                case ManeuverKind.DriftTurn:
                    dur = EnemyAIBehavior.RandUniform(st.random, 2f, 3f);
                    break;
                case ManeuverKind.LateralSlide:
                    dur = 2f;
                    break;
                case ManeuverKind.Corkscrew:
                    dur = EnemyAIBehavior.RandUniform(st.random, 3f, 5f);
                    break;
            }
            st.maneuver = kind;
            st.maneuverPhase = 0;
            st.maneuverStartTime = now;
            st.maneuverEndTime = now + dur;
            st.maneuverPhaseEndTime = (phase1 > 0f) ? now + phase1 : now + dur;
            st.maneuverLastTick = now;
            st.maneuverAngle = EnemyAIBehavior.RandUniform(st.random, 0f, 360f);
            // Orbit direction (clockwise / counter-clockwise) and
            // drift vertical component, randomized per maneuver.
            st.maneuverDirection = (st.random != null && st.random.NextDouble() < 0.5) ? -1f : 1f;
            st.maneuverVertical = EnemyAIBehavior.RandUniform(st.random, -300f, 300f);
            // Anchor: the target's position at maneuver start (a
            // fallback if the target is lost mid-maneuver).
            try
            {
                if (bb.Target != null && bb.Target.ALPAOOKFIEE != null)
                    st.maneuverAnchor = bb.Target.ALPAOOKFIEE.Position;
            }
            catch { }
            EnemyAIBehavior.Maneuvers++;
            EnemyAIPlugin.Write("MANEUVER name=" + st.name
                + " man=" + ManeuverName(kind)
                + " phase=0 dur=" + EnemyAIDiag.N(dur, "F1") + " start");
            // v0.2.4 - ARC line: the arc's shape, so the flight can
            // confirm the verticality from the log (climb angle for a
            // loop, bob amplitude and orbit rate for a cold orbit).
            if (kind == ManeuverKind.VerticalLoop)
            {
                float climbDeg = (st.shipClass == ShipClass.RomulanDeridex) ? 18f : 30f;
                EnemyAIPlugin.Write("ARC name=" + st.name
                    + " man=VerticalLoop climbDeg=" + EnemyAIDiag.N(climbDeg, "F0")
                    + " phase1=" + EnemyAIDiag.N(phase1, "F1")
                    + " dur=" + EnemyAIDiag.N(dur, "F1"));
            }
            else if (kind == ManeuverKind.ColdOrbit)
            {
                EnemyAIPlugin.Write("ARC name=" + st.name
                    + " man=ColdOrbit bob=300 rate=25"
                    + " dur=" + EnemyAIDiag.N(dur, "F1"));
            }
            // Corkscrew triggers a roll at the §21 chance (1 in 4).
            if (kind == ManeuverKind.Corkscrew)
                EnemyAIRolls.TryStartRoll(ship, st, "maneuver");
            return true;
        }

        // End a maneuver (§4.1, §6.1): log the end, set the
        // separation (maneuver end + 6-10 s), reset the juke so the
        // next nav tick picks a fresh plain juke leg.
        internal static void EndManeuver(AgentShip ship, BehaviorState st, string reason)
        {
            if (st == null || st.maneuver == ManeuverKind.None) return;
            float dur = Time.time - st.maneuverStartTime;
            if (dur < 0f) dur = 0f;
            EnemyAIPlugin.Write("MANEUVER name=" + st.name
                + " man=" + ManeuverName(st.maneuver)
                + " phase=" + st.maneuverPhase
                + " dur=" + EnemyAIDiag.N(dur, "F1")
                + " end=" + reason);
            st.maneuver = ManeuverKind.None;
            st.maneuverPhase = 0;
            st.maneuverNextAllowed = Time.time + EnemyAIBehavior.RandUniform(st.random, 6f, 10f);
            st.jukeOffset = Vector3.zero;
            st.jukeNextRoll = Time.time;
        }

        // Per-tick / 1 Hz maneuver maintenance: end an active
        // maneuver when its time expires, or immediately when the
        // ship disengages or cloaks (interrupted). Called from the
        // nav postfix and from the Backstop.
        internal static void UpdateManeuver(AgentShip ship, BehaviorState st, MNIJEDINGOI bb)
        {
            if (st == null || st.maneuver == ManeuverKind.None) return;
            float now = Time.time;
            if (bb != null && EnemyAIBehavior.IsDisengaging(bb))
            {
                EndManeuver(ship, st, "interrupted-disengage");
                return;
            }
            if (ship != null && EnemyAIBehavior.IsCloaked(ship))
            {
                EndManeuver(ship, st, "interrupted-cloak");
                return;
            }
            if (now >= st.maneuverEndTime)
            {
                EndManeuver(ship, st, "completed");
                return;
            }
            // Two-phase advance (BoostPass, VerticalLoop).
            if ((st.maneuver == ManeuverKind.BoostPass || st.maneuver == ManeuverKind.VerticalLoop)
                && st.maneuverPhase == 0 && now >= st.maneuverPhaseEndTime)
            {
                st.maneuverPhase = 1;
            }
        }

        // Compute the maneuver's marker position for this tick (§4).
        // Returns false if no maneuver is active (the caller uses the
        // normal placement). The returned position does NOT include
        // the height bias; the caller adds it, per §7. The Corkscrew
        // is a juke variant: it returns the normal placement plus a
        // rotating offset, so it needs the placed marker.
        internal static bool ManeuverMarker(AgentShip ship, BehaviorState st, MNIJEDINGOI bb,
            Vector3d placed, out Vector3d marker)
        {
            marker = placed;
            if (ship == null || st == null || bb == null) return false;
            if (st.maneuver == ManeuverKind.None) return false;
            // Target-relative maneuvers need a live target; if it is
            // gone, end the maneuver and fall back to normal.
            Vector3d targetPos = st.maneuverAnchor;
            bool haveTarget = false;
            try
            {
                if (bb.Target != null && bb.Target.ALPAOOKFIEE != null)
                {
                    targetPos = bb.Target.ALPAOOKFIEE.Position;
                    haveTarget = true;
                }
            }
            catch { }
            if (!haveTarget && st.maneuver != ManeuverKind.Corkscrew)
            {
                EndManeuver(ship, st, "interrupted-no-target");
                return false;
            }
            Vector3d shipPos = Vector3d.zero;
            try { shipPos = ship.ALPAOOKFIEE.Position; } catch { }
            float now = Time.time;
            float dt = now - st.maneuverLastTick;
            if (dt < 0f) dt = 0f;
            if (dt > 1f) dt = 1f;
            st.maneuverLastTick = now;
            AgilityClass ac = ClassFor(st.shipClass);
            switch (st.maneuver)
            {
                case ManeuverKind.BoostPass:
                    {
                        Vector3d dir = targetPos - shipPos;
                        double len = dir.magnitude;
                        if (len < 1.0) return false;
                        dir = dir / len;
                        if (st.maneuverPhase == 0)
                        {
                            // Phase 1: overshoot 2500 m beyond the
                            // target (D'deridex: 2000 m), climbing
                            // or diving by the maneuver's vertical
                            // component (v0.2.2: the pass is 3D, not
                            // flat).
                            double dist = (st.shipClass == ShipClass.RomulanDeridex) ? 2000.0 : 2500.0;
                            marker = targetPos + dir * dist + new Vector3d(0.0, st.maneuverVertical, 0.0);
                        }
                        else
                        {
                            // Phase 2: flip back, 1500 m toward the
                            // target, coming back down/up by half the
                            // vertical component.
                            marker = shipPos + dir * 1500.0 - new Vector3d(0.0, st.maneuverVertical * 0.5, 0.0);
                        }
                        return true;
                    }
                case ManeuverKind.ColdOrbit:
                    {
                        // Lateral offset rotating around the target
                        // at 25 deg/s, radius by class. v0.2.4: the
                        // orbit is a big slow arc, not a bob — it
                        // swings up/down (+/-300 m, twice per orbit)
                        // around the maneuver's vertical component, so
                        // the ship climbs and dives at near-max rate
                        // for the whole maneuver instead of catching
                        // the marker and levelling out.
                        st.maneuverAngle += 25f * st.maneuverDirection * dt;
                        double rad = st.maneuverAngle * (System.Math.PI / 180.0);
                        float radius = OrbitRadius(ac);
                        Vector3d offset = new Vector3d(
                            System.Math.Cos(rad) * radius,
                            System.Math.Sin(rad * 2.0) * 300.0 + st.maneuverVertical * 0.5,
                            System.Math.Sin(rad) * radius);
                        marker = targetPos + offset;
                        return true;
                    }
                case ManeuverKind.VerticalLoop:
                    {
                        if (st.maneuverPhase == 0)
                        {
                            // Phase 1: climb. v0.2.4: demanded pitch
                            // 30 deg (was 20 deg; D'deridex shallow:
                            // 18 deg, was 12 deg) - a firm, visible
                            // climb, not a snap and not a gentle hill.
                            // H = horizontal distance x tan(pitch). The
                            // horizontal distance is floored at 500 m so
                            // a close target does not collapse the climb
                            // into a vertical wall.
                            double pitchDeg = (st.shipClass == ShipClass.RomulanDeridex) ? 18.0 : 30.0;
                            Vector3d toT = targetPos - shipPos;
                            double horiz = System.Math.Sqrt(toT.x * toT.x + toT.z * toT.z);
                            if (horiz < 500.0) horiz = 500.0;
                            double h = horiz * System.Math.Tan(pitchDeg * (System.Math.PI / 180.0));
                            marker = new Vector3d(targetPos.x, targetPos.y + h, targetPos.z);
                        }
                        else
                        {
                            // Phase 2: come down on the far side,
                            // 800 m past, 200 m below the target
                            // (was 400 m below - a 26.5 deg dive;
                            // now a 14 deg dive).
                            Vector3d dir = targetPos - shipPos;
                            double len = dir.magnitude;
                            if (len < 1.0) return false;
                            dir = dir / len;
                            marker = targetPos + dir * 800.0 - new Vector3d(0.0, 200.0, 0.0);
                        }
                        return true;
                    }
                case ManeuverKind.DriftTurn:
                    {
                        // Marker behind the ship (away from the
                        // target), 1500 m, plus a vertical component.
                        Vector3d away = shipPos - targetPos;
                        double len = away.magnitude;
                        if (len < 1.0) return false;
                        away = away / len;
                        marker = shipPos + away * 1500.0 + new Vector3d(0.0, st.maneuverVertical, 0.0);
                        return true;
                    }
                case ManeuverKind.LateralSlide:
                    {
                        // v0.2.4: ONE smooth out-and-back over the
                        // maneuver, not a square wave. The old code
                        // alternated the marker between the target and
                        // a +/-400 m lateral offset every 0.75 s — the
                        // marker could never track a 0.75 s square wave,
                        // so the ship jittered between two headings.
                        // Now the lateral offset is a sine that starts
                        // at 0, peaks at mid-maneuver, and returns to 0
                        // at the end: the slide starts and ends at the
                        // target, with no snap at either end. The
                        // lateral leg also carries a vertical component
                        // (the maneuver's vertical), so the ship slides
                        // sideways AND up/down.
                        float elapsed = now - st.maneuverStartTime;
                        float total = st.maneuverEndTime - st.maneuverStartTime;
                        if (total <= 0f) total = 2f;
                        if (elapsed < 0f) elapsed = 0f;
                        if (elapsed > total) elapsed = total;
                        double slide = System.Math.Sin(System.Math.PI * (double)elapsed / (double)total);
                        Vector3d toT = targetPos - shipPos;
                        double len = toT.magnitude;
                        if (len < 1.0) return false;
                        Vector3 toTf = new Vector3((float)toT.x, (float)toT.y, (float)toT.z);
                        Vector3 lateral = Vector3.Cross(toTf.normalized, Vector3.up);
                        if (lateral.sqrMagnitude < 0.01f) lateral = Vector3.right;
                        lateral.Normalize();
                        lateral = lateral * st.maneuverDirection;
                        marker = targetPos + new Vector3d(lateral.x * 400.0 * slide,
                            lateral.y * 400.0 * slide + st.maneuverVertical * slide, lateral.z * 400.0 * slide);
                        return true;
                    }
                case ManeuverKind.Corkscrew:
                    {
                        // Rotating juke offset at 90 deg/s around the
                        // DesiredFacing axis, magnitude = the type's
                        // juke magnitude. The placement is the base.
                        st.maneuverAngle += 90f * dt;
                        Vector3 forward = Vector3.zero;
                        try { forward = bb.DesiredFacing; } catch { }
                        if (forward.sqrMagnitude < 0.01f)
                        {
                            try { forward = ship.transform.forward; } catch { forward = Vector3.forward; }
                        }
                        forward.Normalize();
                        Vector3 right = Vector3.Cross(forward, Vector3.up);
                        if (right.sqrMagnitude < 0.01f) right = Vector3.Cross(forward, Vector3.right);
                        right.Normalize();
                        Vector3 up2 = Vector3.Cross(right, forward);
                        up2.Normalize();
                        float mag = (st.parameters.jukeMin + st.parameters.jukeMax) * 0.5f;
                        if (mag <= 0f) mag = 300f;
                        double rad = st.maneuverAngle * (System.Math.PI / 180.0);
                        float c = (float)System.Math.Cos(rad);
                        float s = (float)System.Math.Sin(rad);
                        Vector3 off = (right * c + up2 * s) * mag;
                        marker = new Vector3d(placed.x + off.x, placed.y + off.y, placed.z + off.z);
                        return true;
                    }
                default:
                    return false;
            }
        }
    }

    // ---- rolls (§21) ----
    internal static class EnemyAIRolls
    {
        // Trigger a roll (§21.3): v0.2.3 — 1 in ~7 on a juke re-roll
        // (was 1 in 4), 1 in 4 on a Corkscrew start, 1 in 2 on
        // disengage start. All factions, including Klingons. Fire
        // continues while rolling (§21.4). VerticalLoop has NO roll
        // trigger at start (confirmed at resume); the "dive bomb
        // rolls" are juke rolls that started just before a loop and
        // overlap it, so cutting the juke chance cuts them.
        internal static bool TryStartRoll(AgentShip ship, BehaviorState st, string trigger)
        {
            if (ship == null || st == null) return false;
            if (st.rolling) return false;
            if (EnemyAIBehavior.IsCloaked(ship)) return false;
            double chance = 0.25;
            if (trigger == "juke") chance = 0.15;
            if (trigger == "breakaway") chance = 0.5;
            double roll = (st.random == null) ? 1.0 : st.random.NextDouble();
            if (roll >= chance) return false;
            st.rolling = true;
            st.rollStartTime = Time.time;
            // v0.2.3: 4 s (was 3 s in 0.2.2, 2 s in 0.2.1). A 360 deg
            // roll over 4 s is 90 deg/s average, 135 deg/s peak
            // (smoothstep) — slower rotation around the ship's axis,
            // as Cleo asked. No ship rolls faster than that.
            st.rollDuration = 4f;
            st.rollDirection = (st.random != null && st.random.NextDouble() < 0.5) ? -1f : 1f;
            st.rollPrevAngle = 0f;
            EnemyAIBehavior.Rolls++;
            EnemyAIPlugin.Write("ROLL name=" + st.name
                + " trigger=" + trigger
                + " dir=" + EnemyAIDiag.N(st.rollDirection, "F0")
                + " dur=" + EnemyAIDiag.N(st.rollDuration, "F1"));
            return true;
        }

        // Compose the roll onto the bank (§21.2). Called from the
        // GBMEGELKPBI postfix, after the original method set the
        // body rotation (bank). v0.2.2 FIX (the 720 deg/s spin):
        // the angle is a function of wall-clock time (smoothstep
        // over the 3 s duration), but it is an ABSOLUTE angle, so it
        // must be applied as a per-tick DELTA (angle - previous
        // angle), not re-applied whole every tick. The old code
        // multiplied the rotation by the full absolute angle on
        // every tick (~25/s), so the angle accumulated to ~9000 deg
        // over 2 s (~4500 deg/s) while GBMEGELKPBI only SLEEPs the
        // body rotation toward the bank target (it never resets it).
        // Now: each tick applies only the delta since the last tick,
        // and on completion the final delta to 360 deg (= identity)
        // is applied, so the rotation returns to bank-only with no
        // snap. Peak rate is 135 deg/s (smoothstep over 4 s, v0.2.3).
        internal static void ApplyRoll(AgentShip ship, BehaviorState st)
        {
            if (ship == null || st == null) return;
            if (!st.rolling) return;
            float elapsed = Time.time - st.rollStartTime;
            if (elapsed < 0f) elapsed = 0f;
            float t = elapsed / st.rollDuration;
            if (t > 1f) t = 1f;
            float smooth = t * t * (3f - 2f * t);
            float angle = 360f * st.rollDirection * smooth;
            float delta = angle - st.rollPrevAngle;
            st.rollPrevAngle = angle;
            if (elapsed >= st.rollDuration)
            {
                st.rolling = false;
                st.rollPrevAngle = 0f;
            }
            GameObject body = null;
            try { body = ship.AJHKBDCEKPH; } catch { }
            if (body == null) return;
            try
            {
                body.transform.rotation = body.transform.rotation
                    * Quaternion.AngleAxis(delta, Vector3.forward);
            }
            catch { }
        }
    }

    // ---- cruise attitude, v0.2.3 item 2 (visual-only) ----
    // Cleo (26 Nov): "it's not like I want them to go up and down
    // randomly more, I want their orientation in general not to
    // necessarily be on a flat plane." So this is ORIENTATION, not
    // more vertical position movement. The mechanism (PROVEN from the
    // decompile, AI/AgentShip.cs):
    // - The SectorBody is ALWAYS upright: HICMEIBEAKI (:2680) sets the
    //   nose with LookRotation(desiredFacing, Vector3.up), so the
    //   SectorBody roll is always 0 and the SAMPLE roll is always 0.
    // - The nose pitch follows DesiredFacing (the direction to the nav
    //   marker). Real pitch therefore requires climb/dive — vertical
    //   movement — which Cleo ruled out.
    // - The only roll that exists in the game is the BANK, visual-only
    //   on the body transform: GBMEGELKPBI (:2646) computes
    //   bank = clamp(headingDeltaDeg / 0.3, -1, 1) x _maxBankAngle
    //   (headingDelta in DEGREES per bank-task call; 0.3 deg/call
    //   saturates it, i.e. a ~7.5 deg/s yaw turn banks fully),
    //   smoothed with _bankSmoothTime, applied as a roll on
    //   _body.transform.rotation only. It does not affect the
    //   SectorBody or the velocity.
    // So the only way to make the ships LOOK pitched/banked while
    // flying — without adding vertical position movement — is to
    // compose a gentle pitch/bank on the visual body transform, the
    // same layer as the roll (§21). A per-ship sine-wave bank
    // (+/-amp) and pitch (+/-amp) with a slow period, so the ships
    // look tilted while flying. Visual-only: it does not change the
    // flight path, the velocity, or hittability.
    //
    // Application (deadbeat): GBMEGELKPBI SLEEPs the body rotation
    // toward the bank target (factor t per call, never resets it), so
    // a plain delta would be eroded ~4-8% per call and the attitude
    // would fade to ~1/3 of the desired angle. Instead, each tick we
    // predict the eroded offset from the frame-count Slerp factor
    // (the same t GBMEGELKPBI uses: frameCount delta x
    // fixedDeltaTime, mirrored here via cruiseLastFrame) and apply
    // exactly the delta that restores the desired angle. No
    // reflection is needed. The SAMPLE line logs bodyPitch/bodyRoll
    // (the visual body angles) so the flight measures it.
    internal static class EnemyAIAttitude
    {
        // Per-spawn init: per-ship sine phases from the spawn RNG;
        // amps/periods by agility class, per-faction smoothing
        // (Fed/Romulan slowest and gentlest, Klingon/Pirate faster
        // and larger — Cleo: smooth arcs for Fed/Romulan, choppier
        // Klingons, within the caps).
        internal static void InitCruise(BehaviorState st)
        {
            if (st == null) return;
            float bankAmp = 14f, pitchAmp = 7f;
            AgilityClass ac = EnemyAIAgility.ClassFor(st.shipClass);
            if (ac == AgilityClass.Fighter) { bankAmp = 18f; pitchAmp = 9f; }
            else if (ac == AgilityClass.Capital) { bankAmp = 10f; pitchAmp = 5f; }
            float periodMul = 1f, ampMul = 1f;
            switch (st.shipClass)
            {
                case ShipClass.KlingonD5:
                case ShipClass.KlingonBird:
                case ShipClass.KlingonWarbird:
                case ShipClass.KlingonFlagship:
                case ShipClass.Pirate:
                    periodMul = 0.8f; ampMul = 1.2f;
                    break;
                case ShipClass.RomulanDeridex:
                case ShipClass.RomulanScoutSniper:
                case ShipClass.RomulanScoutMineLayer:
                case ShipClass.RomulanMedium:
                case ShipClass.Federation:
                    periodMul = 1.25f; ampMul = 1f;
                    break;
                default:
                    periodMul = 1f; ampMul = 1f;
                    break;
            }
            System.Random r = st.random;
            double ph1 = (r == null) ? 0.0 : r.NextDouble() * System.Math.PI * 2.0;
            double ph2 = (r == null) ? 0.0 : r.NextDouble() * System.Math.PI * 2.0;
            double per1 = (r == null) ? 16.0 : 14.0 + r.NextDouble() * 6.0;
            double per2 = (r == null) ? 22.0 : 18.0 + r.NextDouble() * 8.0;
            st.cruiseBankPhase = (float)ph1;
            st.cruisePitchPhase = (float)ph2;
            st.cruiseBankAmp = bankAmp * ampMul;
            st.cruisePitchAmp = pitchAmp * ampMul;
            st.cruiseBankPeriod = (float)(per1 * periodMul);
            st.cruisePitchPeriod = (float)(per2 * periodMul);
            st.cruiseBankPrev = 0f;
            st.cruisePitchPrev = 0f;
            st.cruiseLastFrame = Time.frameCount;
        }

        // Compose the cruise attitude onto the body transform. Called
        // from the GBMEGELKPBI postfix, after ApplyRoll. Runs every
        // bank-task tick (~25/s per ship), whether or not a roll is
        // active. Lazy-inits if a state predates v0.2.3.
        internal static void ApplyCruise(AgentShip ship, BehaviorState st)
        {
            if (ship == null || st == null) return;
            if (st.cruiseBankAmp <= 0f && st.cruisePitchAmp <= 0f) InitCruise(st);
            if (st.cruiseBankAmp <= 0f && st.cruisePitchAmp <= 0f) return;
            if (st.cruiseBankPeriod <= 0f) st.cruiseBankPeriod = 16f;
            if (st.cruisePitchPeriod <= 0f) st.cruisePitchPeriod = 22f;
            float now = Time.time;
            float bank = st.cruiseBankAmp * Mathf.Sin(2f * Mathf.PI * now / st.cruiseBankPeriod + st.cruiseBankPhase);
            float pitch = st.cruisePitchAmp * Mathf.Sin(2f * Mathf.PI * now / st.cruisePitchPeriod + st.cruisePitchPhase);
            float t = (float)(Time.frameCount - st.cruiseLastFrame) * Time.fixedDeltaTime;
            if (t < 0f) t = 0f;
            if (t > 1f) t = 1f;
            st.cruiseLastFrame = Time.frameCount;
            float bankPred = (1f - t) * st.cruiseBankPrev;
            float pitchPred = (1f - t) * st.cruisePitchPrev;
            float dBank = bank - bankPred;
            float dPitch = pitch - pitchPred;
            st.cruiseBankPrev = bank;
            st.cruisePitchPrev = pitch;
            GameObject body = null;
            try { body = ship.AJHKBDCEKPH; } catch { }
            if (body == null) return;
            try
            {
                if (dBank != 0f)
                    body.transform.rotation = body.transform.rotation * Quaternion.AngleAxis(dBank, Vector3.forward);
                if (dPitch != 0f)
                    body.transform.rotation = body.transform.rotation * Quaternion.AngleAxis(dPitch, Vector3.right);
            }
            catch { }
        }
    }

    // ---- LOS + hide (§20) ----
    internal static class EnemyAILOS
    {
        // A blocker: a sphere in system space (1 system unit = 1 m).
        internal struct Blocker
        {
            public Vector3d centre;
            public double radius;
            public string name;
        }

        // Cloud modifier values, logged once per cloud name so the
        // flight shows whether any cloud's asset data actually
        // encodes obscuring (SensorRangeModifier < 1). All clouds
        // block (the §20.2 fallback), so this is informational.
        private static readonly HashSet<string> s_cloudsLogged = new HashSet<string>();

        // Collect blockers from NavMapManager.BodyInfos (+
        // InactiveBodyInfos, §20.2 fallback 1). Asteroids and
        // stations are single spheres (centre = live position,
        // radius = Body.OOCLPMNONMG, the mesh radius). Anomaly clouds
        // contribute their AnomalyCloudVolume bounding spheres
        // (local centres transformed to system space around the
        // Body's live position). Ships are never blockers (§20.2):
        // the type filter excludes AgentShip and any unknown body
        // type, and the identity check excludes the firing ship, the
        // target, and the player's ship.
        internal static List<Blocker> CollectBlockers(AgentShip ship, HOLJLCLENCA target, HOLJLCLENCA player)
        {
            List<Blocker> outList = new List<Blocker>();
            try
            {
                NavMapManager nav = NavMapManager.IEFBKOMBFGO;
                if (nav == null) return outList;
                SystemTransform shipT = null;
                SystemTransform targetT = null;
                SystemTransform playerT = null;
                try { if (ship != null) shipT = ship.ALPAOOKFIEE; } catch { }
                try { if (target != null) targetT = target.ALPAOOKFIEE; } catch { }
                try { if (player != null) playerT = player.ALPAOOKFIEE; } catch { }
                CollectFromList(nav.BodyInfos, shipT, targetT, playerT, outList);
                CollectFromList(nav.InactiveBodyInfos, shipT, targetT, playerT, outList);
            }
            catch (Exception e)
            {
                EnemyAIPlugin.Write("LOS error: collect-failed (" + e.Message + ")");
            }
            return outList;
        }

        private static void CollectFromList(List<NavMapManager.AODPKCPPJDO> list,
            SystemTransform shipT, SystemTransform targetT, SystemTransform playerT,
            List<Blocker> outList)
        {
            if (list == null) return;
            for (int i = 0; i < list.Count; i++)
            {
                NavMapManager.AODPKCPPJDO entry = list[i];
                if (entry == null) continue;
                SectorBody body = entry.Body;
                SystemTransform tr = entry.Transform;
                if (body == null || tr == null) continue;
                // Identity: never the firing ship, the target, or the player.
                if (shipT != null && (object)tr == (object)shipT) continue;
                if (targetT != null && (object)tr == (object)targetT) continue;
                if (playerT != null && (object)tr == (object)playerT) continue;
                string name = "?";
                try { name = body.AKDKEDEMFDJ; } catch { }
                if (name == null) name = "?";
                // Anomaly cloud: bounding spheres.
                AnomalyCloudBody cloud = body as AnomalyCloudBody;
                if (cloud != null)
                {
                    CollectCloud(cloud, tr, name, outList);
                    continue;
                }
                // Asteroid.
                if (body is BaseAsteroid)
                {
                    double r = 0.0;
                    try { r = body.OOCLPMNONMG; } catch { }
                    if (r <= 0.0) continue;
                    Blocker b = new Blocker();
                    b.centre = tr.Position;
                    b.radius = r;
                    b.name = name;
                    outList.Add(b);
                    continue;
                }
                // Ships (and anything else unknown) never block.
                if (body is AgentShip) continue;
                // Station: name-based (the station body type has no
                // distinctive class in the decompile; the prefabs are
                // "Ship - SpaceStation NN").
                if (name.IndexOf("SpaceStation", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    double r = 0.0;
                    try { r = body.OOCLPMNONMG; } catch { }
                    if (r <= 0.0) continue;
                    Blocker b = new Blocker();
                    b.centre = tr.Position;
                    b.radius = r;
                    b.name = name;
                    outList.Add(b);
                    continue;
                }
                // Unknown body type: do not block (fail-open).
            }
        }

        private static void CollectCloud(AnomalyCloudBody cloud, SystemTransform tr, string name,
            List<Blocker> outList)
        {
            // Log the cloud's effect modifiers once (informational:
            // whether the asset data encodes obscuring at all).
            try
            {
                if (!s_cloudsLogged.Contains(name))
                {
                    s_cloudsLogged.Add(name);
                    string mods = "?";
                    try
                    {
                        StatusEffectData fx = cloud.DNHHGODCNFO;
                        if (fx != null)
                        {
                            mods = "sensor=" + EnemyAIDiag.N(fx.SensorRangeModifier, "F2")
                                + " scan=" + EnemyAIDiag.N(fx.ScanRangeModifier, "F2");
                        }
                        else mods = "fx=null";
                    }
                    catch { mods = "?"; }
                    EnemyAIPlugin.Write("CLOUD name=" + name + " " + mods + " blocks=1(fallback-all-clouds)");
                }
            }
            catch { }
            // Bounding spheres, transformed to system space around
            // the Body's live position. The sphere centres are in the
            // cloud's local space (Unity units); the offset from the
            // Body's position is the rotated, scaled local centre
            // converted to system units (x UnitToMeterScale).
            Vector3d bodyPos = tr.Position;
            double meshR = 0.0;
            try { meshR = cloud.OOCLPMNONMG; } catch { }
            AnomalyCloudVolume volume = null;
            try
            {
                GameObject go = cloud.CLOMDHJOHMK;
                if (go != null)
                {
                    volume = go.GetComponent<AnomalyCloudVolume>();
                    if (volume == null) volume = go.GetComponentInChildren<AnomalyCloudVolume>();
                }
            }
            catch { volume = null; }
            if (volume == null)
            {
                // Fallback: a single sphere from the mesh radius.
                if (meshR <= 0.0) return;
                Blocker b = new Blocker();
                b.centre = bodyPos;
                b.radius = meshR;
                b.name = name;
                outList.Add(b);
                return;
            }
            try
            {
                int count = volume.FIEBOAHDGJB;
                if (count <= 0)
                {
                    if (meshR <= 0.0) return;
                    Blocker b = new Blocker();
                    b.centre = bodyPos;
                    b.radius = meshR;
                    b.name = name;
                    outList.Add(b);
                    return;
                }
                Transform vt = volume.transform;
                Quaternion vrot = (vt != null) ? vt.rotation : Quaternion.identity;
                float vscale = 1f;
                try { if (vt != null) vscale = vt.lossyScale.x; } catch { }
                if (vscale <= 0f) vscale = 1f;
                // Iterate 0 .. count-1. GetBoundingSphere's bounds
                // check allows index == Length, so never iterate to
                // Length inclusive (§20.2).
                for (int s = 0; s < count; s++)
                {
                    CloudBoundingSphere sphere = volume.GetBoundingSphere(s);
                    if (sphere == null) continue;
                    float sr = sphere.Radius;
                    if (sr <= 0f) continue;
                    Vector3 local = sphere.Center;
                    Vector3 rotated = vrot * (local * vscale);
                    Vector3d offset = new Vector3d(
                        (double)rotated.x * SimulationSpace.UnitToMeterScale,
                        (double)rotated.y * SimulationSpace.UnitToMeterScale,
                        (double)rotated.z * SimulationSpace.UnitToMeterScale);
                    Blocker b = new Blocker();
                    b.centre = bodyPos + offset;
                    b.radius = (double)sr * (double)vscale * SimulationSpace.UnitToMeterScale;
                    b.name = name;
                    outList.Add(b);
                }
            }
            catch (Exception e)
            {
                EnemyAIPlugin.Write("LOS error: cloud-spheres-failed name=" + name + " (" + e.Message + ")");
                if (meshR > 0.0)
                {
                    Blocker b = new Blocker();
                    b.centre = bodyPos;
                    b.radius = meshR;
                    b.name = name;
                    outList.Add(b);
                }
            }
        }

        // Segment-vs-sphere test (§20.3). Returns true if the segment
        // from->to is blocked, and the nearest blocking blocker (the
        // one whose centre is closest to the segment). Endpoint rules:
        // a blocker containing the firing ship does not block; a
        // blocker containing the target DOES block; a blocker beyond
        // either endpoint (closest-approach parameter outside (0,1))
        // does not count.
        internal static bool SegmentBlocked(Vector3d from, Vector3d to, List<Blocker> blockers,
            out Blocker blocker)
        {
            blocker = new Blocker();
            if (blockers == null || blockers.Count == 0) return false;
            Vector3d ab = to - from;
            double abLenSq = ab.x * ab.x + ab.y * ab.y + ab.z * ab.z;
            if (abLenSq <= 0.0) return false;
            bool found = false;
            double bestDist = double.MaxValue;
            for (int i = 0; i < blockers.Count; i++)
            {
                Blocker b = blockers[i];
                if (b.radius <= 0.0) continue;
                Vector3d ac = b.centre - from;
                double distFrom = System.Math.Sqrt(ac.x * ac.x + ac.y * ac.y + ac.z * ac.z);
                if (distFrom < b.radius) continue; // contains the firing ship: not LOS
                Vector3d bc = b.centre - to;
                double distTo = System.Math.Sqrt(bc.x * bc.x + bc.y * bc.y + bc.z * bc.z);
                if (distTo < b.radius)
                {
                    // Contains the target: blocked (the target is obscured).
                    if (distTo < bestDist) { bestDist = distTo; blocker = b; found = true; }
                    continue;
                }
                double t = (ac.x * ab.x + ac.y * ab.y + ac.z * ab.z) / abLenSq;
                if (t <= 0.0 || t >= 1.0) continue; // beyond an endpoint
                Vector3d closest = from + ab * t;
                Vector3d diff = b.centre - closest;
                double dist = System.Math.Sqrt(diff.x * diff.x + diff.y * diff.y + diff.z * diff.z);
                if (dist < b.radius && dist < bestDist)
                {
                    bestDist = dist;
                    blocker = b;
                    found = true;
                }
            }
            return found;
        }

        // The 1 Hz LOS evaluation (§20.3), called from the Backstop.
        // Only for ships that are Engaging/Firing, not cloaked, not
        // disengaging. On a state change, logs the LOS line. When
        // blocked, ensures a reposition is active (sampling a new one
        // when the hold expires); after 10 s without LOS, gives up
        // and lets the pattern move the ship.
        internal static void EvaluateLOS(AgentShip ship, BehaviorState st, MNIJEDINGOI bb)
        {
            if (ship == null || st == null || bb == null) return;
            if (!EnemyAIBehavior.IsEngaging(ship)) return;
            if (EnemyAIBehavior.IsCloaked(ship)) return;
            if (EnemyAIBehavior.IsDisengaging(bb)) return;
            HOLJLCLENCA target = null;
            try { target = bb.Target; } catch { }
            if (target == null) return;
            Vector3d from = Vector3d.zero;
            Vector3d to = Vector3d.zero;
            try
            {
                from = ship.ALPAOOKFIEE.Position;
                to = target.ALPAOOKFIEE.Position;
            }
            catch { return; }
            float now = Time.time;
            List<Blocker> blockers = CollectBlockers(ship, target, bb.PlayerShip);
            Blocker blocker = new Blocker();
            bool blocked = SegmentBlocked(from, to, blockers, out blocker);
            if (blocked != st.losBlocked)
            {
                st.losBlocked = blocked;
                if (blocked)
                {
                    st.losBlockerName = (blocker.name == null) ? "?" : blocker.name;
                    st.losBlockerCentre = blocker.centre;
                    st.losBlockerRadius = blocker.radius;
                    st.losBlockedSince = now;
                    st.losSuppressLogged = false;
                    double dist = (blocker.centre - from).magnitude;
                    string line = "LOS name=" + st.name
                        + " target=" + EnemyAIBehavior.ShipName(target)
                        + " blocked=1 blocker=" + st.losBlockerName
                        + " blockerDist=" + EnemyAIDiag.N((float)dist, "F0")
                        + " blockerRadius=" + EnemyAIDiag.N((float)st.losBlockerRadius, "F0");
                    // Pirate 50/50, rolled once per blocked episode (§20.5).
                    if (st.shipClass == ShipClass.Pirate)
                    {
                        st.pirateHideChoice = (st.random != null && st.random.NextDouble() < 0.5);
                        line += " pirateChoice=" + (st.pirateHideChoice ? "hide" : "reposition");
                    }
                    EnemyAIPlugin.Write(line);
                }
                else
                {
                    st.losBlockerName = "?";
                    st.losBlockerCentre = Vector3d.zero;
                    st.losBlockerRadius = 0.0;
                    ReleaseReposition(st);
                    EnemyAIPlugin.Write("LOS name=" + st.name
                        + " target=" + EnemyAIBehavior.ShipName(target)
                        + " blocked=0 blocker=? blockerDist=?");
                }
            }
            if (!blocked) return;
            // Blocked: ensure a reposition is active.
            if (st.losRepositionActive && now < st.losRepositionUntil) return;
            if (now - st.losBlockedSince > 10f)
            {
                // Give up after 10 s: drop the offset, let the
                // pattern move the ship; do not re-sample for 5 s.
                if (st.losRepositionActive)
                {
                    ReleaseReposition(st);
                    EnemyAIPlugin.Write("REPOSITION name=" + st.name
                        + " offset=(0,0,0) blocker=" + st.losBlockerName + " reason=give-up");
                }
                st.losGiveUpUntil = now + 5f;
                return;
            }
            if (now < st.losGiveUpUntil) return;
            SampleReposition(ship, st, bb, blocker, blockers);
        }

        // Sample a reposition destination (§20.4): 10 candidates at
        // blockerRadius + 200 m from the ship's current position (8
        // around the LOS axis, up, down), tried in a randomized
        // order; the first with a clear segment to the target wins.
        // If none is clear, take the candidate with the largest
        // minimum clearance and a shorter (2 s) hold.
        internal static void SampleReposition(AgentShip ship, BehaviorState st, MNIJEDINGOI bb,
            Blocker blocker, List<Blocker> blockers)
        {
            if (ship == null || st == null || bb == null) return;
            HOLJLCLENCA target = null;
            try { target = bb.Target; } catch { }
            if (target == null) return;
            Vector3d from = Vector3d.zero;
            Vector3d to = Vector3d.zero;
            try
            {
                from = ship.ALPAOOKFIEE.Position;
                to = target.ALPAOOKFIEE.Position;
            }
            catch { return; }
            Vector3d dir = to - from;
            double len = dir.magnitude;
            if (len < 1.0) return;
            dir = dir / len;
            // Basis perpendicular to the LOS direction.
            Vector3 dirF = new Vector3((float)dir.x, (float)dir.y, (float)dir.z);
            Vector3 right = Vector3.Cross(dirF, Vector3.up);
            if (right.sqrMagnitude < 0.01f) right = Vector3.Cross(dirF, Vector3.right);
            right.Normalize();
            Vector3 up2 = Vector3.Cross(right, dirF);
            up2.Normalize();
            // v0.2.2: clamp the reposition distance. The blocker
            // radius can be enormous for a cloud (the anomaly's
            // bounding sphere), and a candidate 20+ km from the ship
            // is not a useful firing-lane move. Never place a
            // reposition marker more than 5 km from the ship.
            double dist = blocker.radius + 200.0;
            if (dist > 5000.0) dist = 5000.0;
            if (dist < 200.0) dist = 200.0;
            Vector3d[] candidates = new Vector3d[10];
            for (int k = 0; k < 8; k++)
            {
                double a = k * (System.Math.PI / 4.0);
                Vector3 offv = (right * (float)System.Math.Cos(a) + up2 * (float)System.Math.Sin(a)) * (float)dist;
                candidates[k] = new Vector3d(from.x + offv.x, from.y + offv.y, from.z + offv.z);
            }
            candidates[8] = new Vector3d(from.x, from.y + dist, from.z);
            candidates[9] = new Vector3d(from.x, from.y - dist, from.z);
            // Randomized order (Fisher-Yates with the ship's RNG).
            if (st.random != null)
            {
                for (int i = candidates.Length - 1; i > 0; i--)
                {
                    int j = st.random.Next(i + 1);
                    Vector3d tmp = candidates[i];
                    candidates[i] = candidates[j];
                    candidates[j] = tmp;
                }
            }
            // v0.2.2 FIX (the origin-marker bug): bestClear starts at
            // double.MinValue, not -1.0. When the target is inside a
            // cloud, EVERY candidate is "blocked" (target-inside rule)
            // and EVERY clearance is negative, so with a -1.0 start
            // no candidate ever set `best`, it stayed Vector3d.zero,
            // and the fallback marker went to the WORLD ORIGIN
            // (0,0,0) - ~2 billion m from the fight (the log showed
            // offsets of 584,588,000 / 2,077,552,000 = -shipPos).
            // Now the first candidate always sets best, so the
            // fallback is the candidate with the largest clearance,
            // never the origin.
            Vector3d best = Vector3d.zero;
            double bestClear = double.MinValue;
            Vector3d chosen = Vector3d.zero;
            bool haveClear = false;
            for (int i = 0; i < candidates.Length; i++)
            {
                Vector3d cand = candidates[i];
                Blocker hit = new Blocker();
                bool blocked = SegmentBlocked(cand, to, blockers, out hit);
                if (!blocked)
                {
                    chosen = cand;
                    haveClear = true;
                    break;
                }
                // Track the largest minimum clearance for the fallback.
                double clear = Clearance(cand, to, blockers);
                if (clear > bestClear) { bestClear = clear; best = cand; }
            }
            float now = Time.time;
            if (!haveClear)
            {
                chosen = best;
                st.losRepositionUntil = now + 2f;
            }
            else
            {
                st.losRepositionUntil = now + 5f;
            }
            st.losRepositionTarget = chosen;
            st.losRepositionActive = true;
            Vector3d off = chosen - from;
            EnemyAIPlugin.Write("REPOSITION name=" + st.name
                + " offset=(" + EnemyAIDiag.N((float)off.x, "F0") + "," + EnemyAIDiag.N((float)off.y, "F0") + "," + EnemyAIDiag.N((float)off.z, "F0") + ")"
                + " blocker=" + st.losBlockerName
                + " reason=" + (haveClear ? "blocked" : "blocked-best-effort"));
        }

        // Minimum clearance of the segment cand->to past any blocker
        // centre (the fallback metric in SampleReposition).
        private static double Clearance(Vector3d from, Vector3d to, List<Blocker> blockers)
        {
            if (blockers == null || blockers.Count == 0) return double.MaxValue;
            Vector3d ab = to - from;
            double abLenSq = ab.x * ab.x + ab.y * ab.y + ab.z * ab.z;
            if (abLenSq <= 0.0) return 0.0;
            double minClear = double.MaxValue;
            for (int i = 0; i < blockers.Count; i++)
            {
                Blocker b = blockers[i];
                Vector3d ac = b.centre - from;
                double t = (ac.x * ab.x + ac.y * ab.y + ac.z * ab.z) / abLenSq;
                if (t < 0.0) t = 0.0;
                if (t > 1.0) t = 1.0;
                Vector3d closest = from + ab * t;
                Vector3d diff = b.centre - closest;
                double dist = System.Math.Sqrt(diff.x * diff.x + diff.y * diff.y + diff.z * diff.z);
                double clear = dist - b.radius;
                if (clear < minClear) minClear = clear;
            }
            return minClear;
        }

        internal static void ReleaseReposition(BehaviorState st)
        {
            if (st == null) return;
            st.losRepositionActive = false;
            st.losRepositionTarget = Vector3d.zero;
        }

        // ---- hide (§20.5) ----
        internal static bool CanHide(ShipClass cls)
        {
            return cls == ShipClass.RomulanDeridex
                || cls == ShipClass.RomulanScoutSniper
                || cls == ShipClass.RomulanScoutMineLayer
                || cls == ShipClass.RomulanMedium
                || cls == ShipClass.Pirate;
        }

        // The 1 Hz hide evaluation (§20.5), called from the Backstop
        // after EvaluateLOS. Romulans and Pirates only; Klingons and
        // friendlies never hide (§20.6, §20.7).
        internal static void EvaluateHide(AgentShip ship, BehaviorState st, MNIJEDINGOI bb)
        {
            if (ship == null || st == null || bb == null) return;
            if (!CanHide(st.shipClass)) return;
            if (EnemyAIBehavior.IsDisengaging(bb) || EnemyAIBehavior.IsCloaked(ship))
            {
                if (st.hiding) ReleaseHide(ship, st, bb, "disengage-cloak");
                return;
            }
            float now = Time.time;
            if (st.hiding)
            {
                // Exit conditions (§20.5).
                float shields = EnemyAIBehavior.ShieldFrac(ship);
                if (!float.IsNaN(shields) && shields > 0.70f)
                {
                    ReleaseHide(ship, st, bb, "shields-recovered");
                    return;
                }
                if (now >= st.hideExitAt)
                {
                    ReleaseHide(ship, st, bb, "timeout");
                    return;
                }
                if (HideAttackerGone(ship, st, bb))
                {
                    ReleaseHide(ship, st, bb, "attacker-gone");
                    return;
                }
                return; // still hiding
            }
            // Not hiding: check the trigger (shields below 50% + an
            // attacker with clear LOS to this ship).
            float shields2 = EnemyAIBehavior.ShieldFrac(ship);
            if (float.IsNaN(shields2) || shields2 >= 0.50f) return;
            List<Blocker> blockers = CollectBlockers(ship, bb.Target, bb.PlayerShip);
            HOLJLCLENCA attacker = FindExposedAttacker(ship, st, bb, blockers);
            if (attacker == null) return;
            // Pirate 50/50: if this pirate's own LOS is blocked and
            // it rolled "reposition" for this episode, it does not hide.
            if (st.shipClass == ShipClass.Pirate && st.losBlocked && !st.pirateHideChoice) return;
            Vector3d point = Vector3d.zero;
            string blockerName = "?";
            if (!FindHidingPoint(ship, attacker, blockers, out point, out blockerName)) return;
            // Enter hide. The hide overrides any reposition and ends
            // any active maneuver (the maneuver's timer would expire
            // during a hide anyway).
            ReleaseReposition(st);
            EnemyAIAgility.EndManeuver(ship, st, "interrupted-hide");
            st.hiding = true;
            st.hidePoint = point;
            st.hideBlockerName = blockerName;
            st.hideExitAt = now + 15f;
            st.hideAttacker = attacker as AgentShip;
            st.hideAttackerIsPlayer = false;
            try
            {
                if (bb.PlayerShip != null && (object)attacker == (object)bb.PlayerShip)
                    st.hideAttackerIsPlayer = true;
            }
            catch { }
            EnemyAIPlugin.Write("HIDE name=" + st.name
                + " blocker=" + blockerName
                + " shields=" + EnemyAIDiag.N(shields2, "F2")
                + " why=shields-low entered=1 exited=0");
        }

        // Has the attacker that triggered the hide gone? Destroyed,
        // stopped targeting this ship (AI attackers), or left the
        // fight (> 15000 m). A rock blocking the attacker's LOS is
        // the hide WORKING, not a reason to exit.
        private static bool HideAttackerGone(AgentShip ship, BehaviorState st, MNIJEDINGOI bb)
        {
            try
            {
                if (st.hideAttackerIsPlayer)
                {
                    if (bb.PlayerShip == null) return true;
                    Vector3d pp = Vector3d.zero;
                    Vector3d sp = Vector3d.zero;
                    try
                    {
                        pp = bb.PlayerShip.ALPAOOKFIEE.Position;
                        sp = ship.ALPAOOKFIEE.Position;
                    }
                    catch { return false; }
                    double d = (pp - sp).magnitude;
                    return d > 15000.0;
                }
                AgentShip attacker = st.hideAttacker;
                if (attacker == null) return true;
                try
                {
                    if (attacker.gameObject == null) return true;
                }
                catch { return true; }
                Vector3d ap = Vector3d.zero;
                Vector3d sp2 = Vector3d.zero;
                try
                {
                    ap = attacker.ALPAOOKFIEE.Position;
                    sp2 = ship.ALPAOOKFIEE.Position;
                }
                catch { return false; }
                double dist = (ap - sp2).magnitude;
                if (dist > 15000.0) return true;
                // Still targeting this ship?
                try
                {
                    MNIJEDINGOI abb = attacker.NMJIEDJOOCJ;
                    if (abb != null && abb.Target != null)
                    {
                        bool same = false;
                        try { same = (object)abb.Target == (object)(HOLJLCLENCA)ship; } catch { }
                        // Compare by SystemTransform identity: the
                        // attacker's target transform vs this ship's.
                        if (!same)
                        {
                            try
                            {
                                SystemTransform at = abb.Target.ALPAOOKFIEE;
                                SystemTransform st2 = ship.ALPAOOKFIEE;
                                same = (at != null && st2 != null && (object)at == (object)st2);
                            }
                            catch { }
                        }
                        if (!same) return true;
                    }
                }
                catch { }
                return false;
            }
            catch { return false; }
        }

        // Find an attacker with clear LOS to this ship (§20.5): the
        // player's ship (checked directly - the §3 registry only
        // tracks AI ships) and the AI ships in the attacker registry
        // that target this ship. Returns the nearest exposed attacker,
        // or null.
        internal static HOLJLCLENCA FindExposedAttacker(AgentShip ship, BehaviorState st, MNIJEDINGOI bb,
            List<Blocker> blockers)
        {
            if (ship == null || bb == null) return null;
            Vector3d shipPos = Vector3d.zero;
            try { shipPos = ship.ALPAOOKFIEE.Position; } catch { return null; }
            HOLJLCLENCA best = null;
            double bestDist = double.MaxValue;
            // The player.
            try
            {
                if (bb.PlayerShip != null && bb.PlayerShip.ALPAOOKFIEE != null)
                {
                    Vector3d pp = bb.PlayerShip.ALPAOOKFIEE.Position;
                    Blocker hit = new Blocker();
                    if (!SegmentBlocked(pp, shipPos, blockers, out hit))
                    {
                        double d = (pp - shipPos).magnitude;
                        if (d < bestDist) { bestDist = d; best = bb.PlayerShip; }
                    }
                }
            }
            catch { }
            // AI attackers from the §3 registry.
            try
            {
                HashSet<AgentShip> attackers = null;
                if (EnemyAIBehavior.Registry.TryGetValue((HOLJLCLENCA)ship, out attackers) && attackers != null)
                {
                    foreach (AgentShip a in attackers)
                    {
                        if (a == null) continue;
                        Vector3d ap = Vector3d.zero;
                        try { ap = a.ALPAOOKFIEE.Position; } catch { continue; }
                        Blocker hit = new Blocker();
                        if (SegmentBlocked(ap, shipPos, blockers, out hit)) continue;
                        double d = (ap - shipPos).magnitude;
                        if (d < bestDist) { bestDist = d; best = (HOLJLCLENCA)a; }
                    }
                }
            }
            catch { }
            return best;
        }

        // Pick a hiding spot (§20.5): among blockers within 5000 m,
        // the hiding point on the far side from the attacker,
        // verified blocked from the attacker. Nearest wins.
        internal static bool FindHidingPoint(AgentShip ship, HOLJLCLENCA attacker, List<Blocker> blockers,
            out Vector3d point, out string blockerName)
        {
            point = Vector3d.zero;
            blockerName = "?";
            if (ship == null || attacker == null || blockers == null) return false;
            Vector3d shipPos = Vector3d.zero;
            Vector3d attackerPos = Vector3d.zero;
            try
            {
                shipPos = ship.ALPAOOKFIEE.Position;
                attackerPos = attacker.ALPAOOKFIEE.Position;
            }
            catch { return false; }
            bool found = false;
            double bestDist = double.MaxValue;
            for (int i = 0; i < blockers.Count; i++)
            {
                Blocker b = blockers[i];
                if (b.radius <= 0.0) continue;
                double toBlocker = (b.centre - shipPos).magnitude;
                if (toBlocker > 5000.0) continue;
                Vector3d away = b.centre - attackerPos;
                double len = away.magnitude;
                if (len < 1.0) continue;
                away = away / len;
                Vector3d hidingPoint = b.centre + away * (b.radius + 200.0);
                Blocker hit = new Blocker();
                if (!SegmentBlocked(attackerPos, hidingPoint, blockers, out hit)) continue;
                double d = (hidingPoint - shipPos).magnitude;
                if (d < bestDist)
                {
                    bestDist = d;
                    point = hidingPoint;
                    blockerName = (b.name == null) ? "?" : b.name;
                    found = true;
                }
            }
            return found;
        }

        // Release a hide (§20.5 exit). On exit, a §20.4 reposition is
        // set immediately (pop out to a clear firing lane) if this
        // ship's own LOS is still blocked.
        internal static void ReleaseHide(AgentShip ship, BehaviorState st, MNIJEDINGOI bb, string reason)
        {
            if (st == null || !st.hiding) return;
            float shields = EnemyAIBehavior.ShieldFrac(ship);
            EnemyAIPlugin.Write("HIDE name=" + st.name
                + " blocker=" + st.hideBlockerName
                + " shields=" + EnemyAIDiag.N(shields, "F2")
                + " why=" + reason + " entered=0 exited=1");
            st.hiding = false;
            st.hidePoint = Vector3d.zero;
            st.hideBlockerName = "?";
            st.hideAttacker = null;
            st.hideAttackerIsPlayer = false;
            if (st.losBlocked && ship != null && bb != null)
            {
                try
                {
                    Blocker b = new Blocker();
                    b.centre = st.losBlockerCentre;
                    b.radius = st.losBlockerRadius;
                    b.name = st.losBlockerName;
                    List<Blocker> blockers = CollectBlockers(ship, bb.Target, bb.PlayerShip);
                    SampleReposition(ship, st, bb, b, blockers);
                }
                catch { }
            }
        }
    }

    // ---- Harmony patches (Build 2 hooks) ----

    [HarmonyPatch(typeof(AgentShip), "FireWeaponGroup")]
    internal static class Patch_FireSuppress
    {
        // LOS fire suppression (§20.4): the single choke point every
        // direct-fire weapon group goes through. Returning false skips
        // the shot. Mines are exempt (they are dropped, not aimed).
        // Fail-open: any error, or a ship the DLL does not manage,
        // lets the shot fire.
        static bool Prefix(AgentShip __instance, object[] __args)
        {
            long __prof = global::Flight3D.RollPatch.Prof.Start();
            try { return Run(__instance, __args); }
            finally { global::Flight3D.RollPatch.Prof.Stop("enemy AI: fire/LOS", __prof); }
        }

        private static bool Run(AgentShip __instance, object[] __args)
        {
            try
            {
                if (__instance == null) return true;
                BehaviorState st = EnemyAIBehavior.GetState(__instance);
                if (st == null) return true;
                if (!EnemyAIBehavior.GateOpen()) return true;
                if (!st.losBlocked) return true;
                // Mine exception (§20.4): the weapon group's type.
                try
                {
                    if (__args != null && __args.Length >= 1)
                    {
                        int group = Convert.ToInt32(__args[0]);
                        var groups = __instance.BOKKOEPBHKF;
                        if (groups != null && group >= 0 && group < groups.Length && groups[group] != null)
                        {
                            object role = Refl.Get(groups[group], "FCBJFOCMKEA");
                            if (role != null && role.ToString() == "Mine") return true;
                        }
                    }
                }
                catch { }
                EnemyAIBehavior.LosSuppressed++;
                if (!st.losSuppressLogged)
                {
                    st.losSuppressLogged = true;
                    HOLJLCLENCA target = null;
                    try { if (__args != null && __args.Length >= 2) target = __args[1] as HOLJLCLENCA; } catch { }
                    EnemyAIPlugin.Write("LOSSUPPRESS name=" + st.name
                        + " target=" + EnemyAIBehavior.ShipName(target)
                        + " blocker=" + st.losBlockerName);
                }
                return false;
            }
            catch (Exception e)
            {
                EnemyAIPlugin.Write("FIRE error: " + e.Message);
                return true;
            }
        }
    }

    [HarmonyPatch(typeof(AgentShip), "GBMEGELKPBI")]
    internal static class Patch_RollCompose
    {
        // Barrel roll (§21.2): compose the roll onto the bank, after
        // the original method set the body rotation. AI ships only
        // (a BehaviorState entry); the gate must be open. When the
        // toggle is off, no ship rolls.
        static void Postfix(AgentShip __instance)
        {
            long __prof = global::Flight3D.RollPatch.Prof.Start();
            try { Run(__instance); }
            finally { global::Flight3D.RollPatch.Prof.Stop("enemy AI: roll/attitude", __prof); }
        }

        private static void Run(AgentShip __instance)
        {
            try
            {
                if (__instance == null) return;
                BehaviorState st = EnemyAIBehavior.GetState(__instance);
                if (st == null) return;
                if (!EnemyAIBehavior.GateOpen()) return;
                // v0.2.2 roll (only while rolling) + v0.2.3 cruise
                // attitude (always, visual-only). Both compose onto
                // the bank in this postfix; the roll is the fast
                // flourish, the cruise is the slow tilt. The cruise
                // runs even when not rolling.
                if (st.rolling) EnemyAIRolls.ApplyRoll(__instance, st);
                EnemyAIAttitude.ApplyCruise(__instance, st);
            }
            catch (Exception e)
            {
                EnemyAIPlugin.Write("ROLL error: " + e.Message);
            }
        }
    }

    // Option B bracket (merge plan section 4.2, NEW CODE - no
    // prefix existed in EnemyAI 0.2.6): Revival's flying prefix on
    // AgentShip.MHHGGHHKMKN scales the blackboard's DesiredSpeed
    // (bb.EMFCFEPAGHL) for the one call, and its postfix restores
    // it. Our SpeedCap postfix must read the move node's share
    // unscaled and write our share last, so the bracket is:
    //   save (First, 800): runs before Revival's prefix, saves the
    //     pristine share to per-ship state.
    //   restore (300): runs after Revival's prefix (400) and before
    //     the original, puts the pristine share back so the original
    //     sees our value unscaled.
    //   postfix (Last, 0, on Patch_SpeedCap): runs last, after
    //     ScienceEffects (High) and Revival (400), writes our share.
    //     (Postfixes run from the highest priority down, as prefixes do.)
    // Toggle OFF: all three return on !GateOpen(), pure Revival.
    // AgentShip only: EnemyAI 0.2.6 has no BorgCube MHHGGHHKMKN
    // patch, and Borg cubes are excluded from the tradeoff anyway.
    [HarmonyPatch(typeof(AgentShip), "MHHGGHHKMKN")]
    internal static class Patch_SpeedCap_SavePristine
    {
        // NOTE (29 Nov 2026, merged flight): [HarmonyPriority] on the
        // CLASS is silently dropped by Harmony 2.9.0 — Merge(master,
        // detail) skips the priority field when the patch method has
        // none (detail -1), so all three bracket patches landed at
        // the 400 default and the bracket read MISMATCH. The attribute
        // MUST sit on the patch method itself.
        [HarmonyPriority(Priority.First)]
        static void Prefix(AgentShip __instance)
        {
            try
            {
                if (__instance == null) return;
                BehaviorState st = EnemyAIBehavior.GetState(__instance);
                if (st == null) return;
                if (!EnemyAIBehavior.GateOpen()) return;
                MNIJEDINGOI bb = null;
                try { bb = __instance.NMJIEDJOOCJ; } catch { }
                if (bb == null) return;
                st.speedPristine = bb.EMFCFEPAGHL;
                st.speedPristineValid = true;
            }
            catch { }
        }
    }

    [HarmonyPatch(typeof(AgentShip), "MHHGGHHKMKN")]
    internal static class Patch_SpeedCap_RestorePristine
    {
        // NOTE (29 Nov 2026): see SavePristine — class-level
        // [HarmonyPriority] is dropped by Harmony 2.9.0, so the
        // attribute sits on the method.
        [HarmonyPriority(300)]
        static void Prefix(AgentShip __instance)
        {
            try
            {
                if (__instance == null) return;
                BehaviorState st = EnemyAIBehavior.GetState(__instance);
                if (st == null || !st.speedPristineValid) return;
                if (!EnemyAIBehavior.GateOpen()) return;
                MNIJEDINGOI bb = null;
                try { bb = __instance.NMJIEDJOOCJ; } catch { }
                if (bb == null) return;
                bb.EMFCFEPAGHL = st.speedPristine;
            }
            catch { }
        }
    }

    [HarmonyPatch(typeof(AgentShip), "MHHGGHHKMKN")]
    internal static class Patch_SpeedCap
    {
        // Hard speed cap (Cleo, 26 Nov 2026) + speed/turn tradeoff
        // (v0.2.2). This postfix runs on every BatchFixedUpdate for
        // the ship (~25 Hz round-robin), AFTER the move node set the
        // speed share for this BT tick, so a share written here holds
        // until the next BT tick (~0.3-0.5 s) re-asserts the pattern's
        // value - the DLL's value dominates, and the 1 Hz SAMPLE
        // (speedShare) proves which one wins.
        //
        // The cap (v0.2.2, CORRECTED): v0.2.1 compared a velocity in
        // m/s (~30) against 5000, so it never fired. The real
        // per-ship limit is 3 x ship._maxSpeed x 0.2 m/s (velocity =
        // share x _maxSpeed x fixedDeltaTime x UnitToMeterScale, so
        // share 3 gives 3 x _maxSpeed x 0.2 m/s: 30 m/s for
        // _maxSpeed 50, 36 m/s for 60). The cap is now that value,
        // read from the ship. It is a safety net: it should still
        // never fire in normal combat, but now it WOULD fire if a
        // maneuver ever pushed a ship past its real limit. Kept (not
        // removed) because the DLL now writes the speed share. Only
        // applies while a maneuver is active, so the game's own
        // impulse/warp travel and the disengage (which uses higher
        // shares legitimately) are never touched.
        //
        // The speed/turn tradeoff (v0.2.2, Cleo: each ship has its
        // own engineer delegating power): when the ship needs a big
        // nose swing (nose angle to DesiredFacing > 30 deg, or during
        // a hard maneuver), the share is REDUCED (slower = tighter /
        // faster turn, the way a real ship bleeds speed into a turn).
        // When retreating/disengaging and the share is below 3.0, it
        // is RAISED to 3.0 (the pattern's reset max, never above the
        // pattern's own max share). Travel speeds (share > 10) are
        // never touched. The base share (the move node's value) is
        // tracked so the reduction is always applied to the base, and
        // never ratchets down. Logged as a SPEED line on mode change.
        // NOTE (29 Nov 2026): see SavePristine — class-level
        // [HarmonyPriority] is dropped by Harmony 2.9.0, so the
        // attribute sits on the method.
        // Priority.LAST, not First: Harmony runs postfixes, like
        // prefixes, from the highest priority down (checked with
        // postfixes at 400 / 600 / 800: they ran 800, 600, 400). At
        // First this ran BEFORE ScienceEffects (High) and Revival's
        // Move_Postfix (400), and Revival's then wrote the tree's
        // DesiredSpeed back over the share written here whenever its
        // prefix had scaled it. At Last this one writes last.
        [HarmonyPriority(Priority.Last)]
        static void Postfix(AgentShip __instance)
        {
            long __prof = global::Flight3D.RollPatch.Prof.Start();
            try { Run(__instance); }
            finally { global::Flight3D.RollPatch.Prof.Stop("enemy AI: speed", __prof); }
        }

        private static void Run(AgentShip __instance)
        {
            try
            {
                if (__instance == null) return;
                BehaviorState st = EnemyAIBehavior.GetState(__instance);
                if (st == null) return;
                if (!EnemyAIBehavior.GateOpen()) return;
                MNIJEDINGOI bb = null;
                try { bb = __instance.NMJIEDJOOCJ; } catch { }
                // ---- speed/turn tradeoff (writes the share) ----
                if (bb != null && st.shipClass != ShipClass.Borg && st.shipClass != ShipClass.Unknown)
                {
                    try
                    {
                        double share = bb.EMFCFEPAGHL;
                        // Travel speeds (impulse/warp, share 1000+)
                        // are never touched.
                        if (share > 0.0 && share <= 10.0)
                        {
                            // Track the move node's base share: when
                            // it changes, the pattern moved to a new
                            // phase. The reduction is always applied
                            // to the base, never to an already-reduced
                            // value (no ratchet).
                            if (System.Math.Abs(share - st.speedWritten) > 0.001)
                                st.speedBase = share;
                            double desired = st.speedBase;
                            string mode = "normal";
                            bool disengaging = EnemyAIBehavior.IsDisengaging(bb);
                            if (disengaging)
                            {
                                // Running away: raise to the pattern's
                                // reset max (3.0) if below it; never
                                // lower a share that is already higher.
                                if (st.speedBase < 3.0) { desired = 3.0; mode = "retreat-boost"; }
                            }
                            else if (EnemyAIBehavior.IsEngaging(__instance))
                            {
                                // Big nose swing: slow down to turn.
                                // A hard maneuver always counts as a
                                // big swing, even if the nose angle
                                // has not opened up yet. Hysteresis:
                                // enter at 30 deg, exit at 20 deg,
                                // so the mode does not flip-flop when
                                // the angle hovers at the threshold.
                                // v0.2.4: VerticalLoop is NOT a hard
                                // maneuver here — the ship keeps base
                                // speed through the arc (slowing down
                                // fights the climb; the arc needs the
                                // speed). It stays a hard maneuver for
                                // hittability accounting.
                                bool hardManeuver = st.maneuver == ManeuverKind.DriftTurn
                                    || st.maneuver == ManeuverKind.Corkscrew
                                    || st.maneuver == ManeuverKind.BoostPass;
                                bool wantSlow = st.noseAngleDeg > 30f || hardManeuver;
                                bool keepSlow = st.speedMode == "slow-turn"
                                    && (st.noseAngleDeg > 20f || hardManeuver);
                                if (wantSlow || keepSlow)
                                {
                                    desired = st.speedBase * 0.6;
                                    if (desired < 0.3) desired = 0.3;
                                    mode = "slow-turn";
                                }
                            }
                            // v0.2.4: the speed ramps through the same
                            // motion transition instead of stepping (a
                            // 2x share step in one tick reads as a surge
                            // / lurch — the 0.2.3 flight's speedShare
                            // steps were up to 2.0 in one SAMPLE). When
                            // the desired share equals the read share
                            // the ship already has it, so snap; otherwise
                            // move the applied share toward desired by
                            // the motion factor each tick.
                            float nowS = Time.time;
                            // After a long gap (warp/travel, where this
                            // block is skipped) restart the ramp from
                            // the current share, not a stale value.
                            if (st.speedApplied < 0.0 || nowS - st.speedLastTick > 2f) st.speedApplied = share;
                            if (System.Math.Abs(desired - share) <= 0.001)
                            {
                                st.speedApplied = share;
                            }
                            else
                            {
                                float dtS = nowS - st.speedLastTick;
                                float fS = EnemyAIBehavior.MotionFactor(st, dtS);
                                st.speedApplied = st.speedApplied + (desired - st.speedApplied) * (double)fS;
                            }
                            st.speedLastTick = nowS;
                            if (System.Math.Abs(st.speedApplied - share) > 0.001)
                            {
                                bb.EMFCFEPAGHL = st.speedApplied;
                                st.speedWritten = st.speedApplied;
                            }
                            // Log on mode change (not every tick).
                            if (mode != st.speedMode)
                            {
                                st.speedMode = mode;
                                EnemyAIPlugin.Write("SPEED name=" + st.name
                                    + " mode=" + mode
                                    + " share=" + EnemyAIDiag.N((float)desired, "F2")
                                    + " base=" + EnemyAIDiag.N((float)st.speedBase, "F2")
                                    + " nose=" + EnemyAIDiag.N(st.noseAngleDeg, "F0"));
                            }
                        }
                    }
                    catch { }
                }
                // ---- corrected per-ship speed cap (maneuvers only) ----
                if (st.maneuver == ManeuverKind.None) return;
                object stepObj = Refl.Get(__instance, "MADNEIGNKCB");
                if (stepObj == null) return;
                double step = Convert.ToDouble(stepObj);
                double vel = step * SimulationSpace.UnitToMeterScale;
                // Real per-ship limit: 3 x _maxSpeed x 0.2 m/s.
                double maxSpeed = 50.0;
                try
                {
                    object msObj = Refl.Get(__instance, "_maxSpeed");
                    if (msObj != null) maxSpeed = Convert.ToDouble(msObj);
                }
                catch { }
                if (maxSpeed <= 0.0) maxSpeed = 50.0;
                double cap = 3.0 * maxSpeed * 0.2;
                if (vel <= cap) return;
                double clampedStep = cap / SimulationSpace.UnitToMeterScale;
                FieldInfo stepField = Refl.Field(typeof(AgentShip), "MADNEIGNKCB");
                if (stepField == null) return;
                stepField.SetValue(__instance, clampedStep);
                // Recompute the velocity from the clamped step, the
                // same way MHHGGHHKMKN does (DesiredFacing when in
                // the attic, else the body's forward).
                try
                {
                    Vector3 dir = Vector3.zero;
                    bool inAttic = false;
                    try { inAttic = __instance.ALPAOOKFIEE.InAttic; } catch { }
                    if (inAttic && bb != null) dir = bb.DesiredFacing;
                    else
                    {
                        try { dir = __instance.ALPAOOKFIEE.Forward; } catch { }
                    }
                    if (dir.sqrMagnitude < 0.01f && bb != null) dir = bb.DesiredFacing;
                    if (dir.sqrMagnitude < 0.01f) return;
                    dir.Normalize();
                    Vector3d velVec = new Vector3d(
                        (double)dir.x * clampedStep * SimulationSpace.UnitToMeterScale,
                        (double)dir.y * clampedStep * SimulationSpace.UnitToMeterScale,
                        (double)dir.z * clampedStep * SimulationSpace.UnitToMeterScale);
                    FieldInfo velField = Refl.Field(typeof(AgentShip), "KEIEAFFMBPF");
                    if (velField != null) velField.SetValue(__instance, velVec);
                }
                catch { }
                EnemyAIPlugin.Write("SPEEDCAP name=" + st.name
                    + " vel=" + EnemyAIDiag.N((float)vel, "F0") + " clamped=" + EnemyAIDiag.N((float)cap, "F0"));
            }
            catch (Exception e)
            {
                EnemyAIPlugin.Write("SPEEDCAP error: " + e.Message);
            }
        }
    }
}
