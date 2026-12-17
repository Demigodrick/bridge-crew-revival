// EnemyAIBehavior - was EnemyAI.dll v0.2.6 (rocky.stbc.enemyai).
// Enemy AI behaviour: gate/spawn/cloning, pattern selector, height, juke, retreat, LOS/hide, rolls, agility.
// Gated by the F3D toggle (Flight3D.Enabled). Toggle off = vanilla, except the hotkey + ROLL rows (section 9).
// Merged into StbcRevival.dll (Revival 0.8.5); namespace and file name unchanged.
// EnemyAIBehavior - Build 1 core behaviour (v0.2.0) + Build 2 (v0.2.1).
//
// Implements behavior-design.md sections 0-15 (FINAL, 26 Nov 2026):
//   stage 1 gate/spawn/cloning (§0.5, §11, §12) + Klingon suppression (§5)
//   stage 2 weighted-random pattern selector + run caps (§1)
//   stage 3 height band (§2)
//   stage 4 attacker cap + stickiness + role rule (§3, §9)
//   stage 5 juke (§8)
//   stage 6 retreat tuning - probabilistic roll (§4, §6, §7)
//
// Build 2 (v0.2.1, in EnemyAIBuild2.cs, wired in here): LOS + hide
// (§20), rolls (§21), agility (agility-design.md). The phaser arc
// (§22) is NOT built (parked until the TAC UI is complete).
//
// Separate DLL from RollPatch. Never touches RollPatch code, its DLL,
// or its staging. Own Harmony instance (the plugin's PatchAll picks
// up every patch class in this assembly).
//
// Conventions, proven from the decompile (C:\STBCREV\decompile\full\):
//   - EPMNKCFGGAG is not sealed; its params ctor takes the child list;
//     the running-child index DJKOECIDLBI maps onto AttackPatterns[idx].
//     The custom selector derives from it and keeps that index in sync
//     (via reflection) so the diag's PATTERN lines keep working.
//   - The Selector is only ticked at re-selection time (after a pattern
//     ends, or on first selection); it is NOT ticked while a pattern
//     runs, so the custom selector only needs to pick on tick.
//   - DisengageThresholdOverride is NOT wiped by blackboard Reset(),
//     so the prefix-set 0.25 persists through the tree rebuild.
//     DisableDisengage IS wiped by Reset(), so Klingon suppression
//     must be called in the JFBMOICFCEL postfix, after the rebuild.
//   - AttackPattern._timeout is a private float on each CONCRETE
//     pattern class (Strafe, Orbit, ...), set on the per-ship clone
//     before the tree build; the subtree is built from the clone.
//   - DisengagePattern fields are protected floats; set on the clone.
//   - Cloak state (any of cloaking/decloaking/cloaked) is the public
//     TargetInfoComponent.HMFPKPKJJOL (OR of the three cloak flags).
//   - The stock target-setter is KHPMPDKIJPG.JKFFDOOAODJ (private);
//     this file replicates its non-convoy branch (weapon targets for
//     non-Secondary groups, bb.Target, bb.CurrentTargetType).
//
// Deviations from the design (all deliberate, all noted in the build
// report):
//   - Height (§2.2): the slot-table resolution is implemented, but the
//     LKL and Destination slots are treated as unresolvable (leave the
//     marker alone). They are mission-destination / player-Aegis slots
//     that never occur in attack-pattern placements, and resolving them
//     needs types (USSAegisCrew, CommandManager) that are not worth
//     the compile-time coupling for a fail-safe path. The design's own
//     fail-safe is "leave the marker alone", so this is the safe side.
//   - Height (§2.2): the bias is NOT applied while the ship is
//     disengaging. The retreat marker's height is the disengage clone's
//     _disengageHeight, a deliberately-set value; adding the attack
//     height bias to it would corrupt the retreat height. The juke
//     gate already excludes disengaging; the bias exclusion matches it.
//   - Spawn (§0.2): OnDisable removes the ship from the attacker
//     registry but KEEPS the BehaviorState (clones, RNG, weights) so a
//     pooled respawn re-tunes in place per §12.3 instead of re-cloning.
//     The per-spawn fields are reset in the JFBMOICFCEL prefix.
//   - Gate (§11): the JFBMOICFCEL prefix calls EnemyAIRoomGate.Arm()
//     before reading the gate, so the first ship spawned in a mission
//     gets the setup. (The diag arms the gate in its JFBMOICFCEL
//     postfix, which runs after the prefix; without arming here the
//     first spawn would see the gate closed.) Arm() only sets a bool
//     and never touches Photon, so it is safe to call early.
//   - BEHAVIOR line: written even when the gate is closed (after the
//     freighter skip), recording gate=closed and the setup-not-applied
//     values, so the control flight proves the gate blocked the setup.
//     The HEIGHT line is only written when the setup applied.

using System;
using System.Collections.Generic;
using System.Reflection;
using AI;
using HarmonyLib;
using Sector;
using UnityEngine;

namespace EnemyAI
{
    // Ship class, from the classifier (§0.2, §5.2, §6, §7.2, §9.1).
    internal enum ShipClass
    {
        KlingonD5,
        KlingonBird,
        KlingonWarbird,
        KlingonFlagship,
        RomulanDeridex,
        RomulanScoutSniper,
        RomulanScoutMineLayer,
        RomulanMedium,
        Pirate,
        Federation,
        Science,
        Borg,
        Unknown
    }

    // Per-type parameter band, copied from Appendix A at spawn.
    // Read-only after spawn (the height bias is re-randomized per
    // spawn into BehaviorState, not here).
    internal struct ShipParams
    {
        public float runCap;            // cloned _timeout, seconds (0 = stock, no cap: Borg)
        public float cooldownMin;       // per-pattern cooldown band, seconds
        public float cooldownMax;
        public float heightMin;         // height bias band, metres
        public float heightMax;
        public float jukeMin;           // juke magnitude band, metres
        public float jukeMax;
        public float retreatHeightMin;  // retreat height magnitude band, metres (0 = stock, no clone for height)
        public float retreatHeightMax;
        public float retreatRecharge;   // cloned _disengageShieldRechargedValue (-1 = stock)
        public bool canRetreat;         // unified probabilistic retreat applies
        public bool suppressDisengage;  // Klingons: never retreat

        internal static ShipParams ForClass(ShipClass cls)
        {
            ShipParams p = new ShipParams();
            p.retreatRecharge = -1f;
            p.canRetreat = true;
            p.suppressDisengage = false;
            switch (cls)
            {
                case ShipClass.KlingonD5:
                    p.runCap = 15f; p.cooldownMin = 8f; p.cooldownMax = 12f;
                    p.heightMin = -170f; p.heightMax = 50f;
                    p.jukeMin = 400f; p.jukeMax = 500f;
                    p.canRetreat = false; p.suppressDisengage = true;
                    break;
                case ShipClass.KlingonBird:
                    p.runCap = 15f; p.cooldownMin = 8f; p.cooldownMax = 12f;
                    p.heightMin = -170f; p.heightMax = 50f;
                    p.jukeMin = 400f; p.jukeMax = 500f;
                    p.canRetreat = false; p.suppressDisengage = true;
                    break;
                case ShipClass.KlingonWarbird:
                    p.runCap = 25f; p.cooldownMin = 15f; p.cooldownMax = 20f;
                    p.heightMin = -100f; p.heightMax = 100f;
                    p.jukeMin = 200f; p.jukeMax = 200f;
                    p.canRetreat = false; p.suppressDisengage = true;
                    break;
                case ShipClass.KlingonFlagship:
                    p.runCap = 25f; p.cooldownMin = 15f; p.cooldownMax = 20f;
                    p.heightMin = -100f; p.heightMax = 100f;
                    p.jukeMin = 200f; p.jukeMax = 200f;
                    p.canRetreat = false; p.suppressDisengage = true;
                    break;
                case ShipClass.RomulanDeridex:
                    p.runCap = 20f; p.cooldownMin = 10f; p.cooldownMax = 15f;
                    p.heightMin = -50f; p.heightMax = 250f;
                    p.jukeMin = 300f; p.jukeMax = 400f;
                    p.retreatHeightMin = 1000f; p.retreatHeightMax = 1500f;
                    p.retreatRecharge = 0.60f; // Full (non-cloak) only; cloak variant keeps stock (see CloneDisengage)
                    break;
                case ShipClass.RomulanScoutSniper:
                    p.runCap = 20f; p.cooldownMin = 10f; p.cooldownMax = 15f;
                    p.heightMin = -50f; p.heightMax = 200f;
                    p.jukeMin = 300f; p.jukeMax = 300f;
                    p.retreatHeightMin = 800f; p.retreatHeightMax = 1200f;
                    break;
                case ShipClass.RomulanScoutMineLayer:
                    p.runCap = 20f; p.cooldownMin = 10f; p.cooldownMax = 15f;
                    p.heightMin = -50f; p.heightMax = 200f;
                    p.jukeMin = 300f; p.jukeMax = 300f;
                    p.retreatHeightMin = 800f; p.retreatHeightMax = 1200f;
                    break;
                case ShipClass.RomulanMedium:
                    p.runCap = 20f; p.cooldownMin = 10f; p.cooldownMax = 15f;
                    p.heightMin = -50f; p.heightMax = 200f;
                    p.jukeMin = 300f; p.jukeMax = 300f;
                    p.retreatHeightMin = 800f; p.retreatHeightMax = 1200f;
                    break;
                case ShipClass.Pirate:
                    p.runCap = 20f; p.cooldownMin = 10f; p.cooldownMax = 15f;
                    p.heightMin = -150f; p.heightMax = 150f;
                    p.jukeMin = 300f; p.jukeMax = 400f;
                    p.retreatHeightMin = 800f; p.retreatHeightMax = 1200f;
                    p.retreatRecharge = 0.60f;
                    break;
                case ShipClass.Federation:
                    p.runCap = 20f; p.cooldownMin = 10f; p.cooldownMax = 15f;
                    p.heightMin = -50f; p.heightMax = 150f;
                    p.jukeMin = 300f; p.jukeMax = 400f;
                    p.retreatHeightMin = 800f; p.retreatHeightMax = 800f; // fixed magnitude, sign randomized
                    break;
                case ShipClass.Science:
                    p.runCap = 20f; p.cooldownMin = 10f; p.cooldownMax = 15f;
                    p.heightMin = -100f; p.heightMax = 100f;
                    p.jukeMin = 300f; p.jukeMax = 300f;
                    // retreat height stock (800): no disengage clone for height, no recharge change
                    break;
                case ShipClass.Borg:
                    p.runCap = 0f; p.cooldownMin = 0f; p.cooldownMax = 0f;
                    p.heightMin = 0f; p.heightMax = 0f;
                    p.jukeMin = 0f; p.jukeMax = 0f;
                    p.canRetreat = false;
                    break;
                default: // Unknown: gate + cap only, no per-type tuning
                    p.runCap = 0f; p.cooldownMin = 0f; p.cooldownMax = 0f;
                    p.heightMin = 0f; p.heightMax = 0f;
                    p.jukeMin = 0f; p.jukeMax = 0f;
                    p.canRetreat = false;
                    break;
            }
            return p;
        }

        // A DisengagePattern clone is needed only where a field
        // actually changes (retreat height or recharge), §12.1.
        internal bool NeedsDisengageClone()
        {
            return retreatHeightMax > 0f || retreatRecharge >= 0f;
        }
    }

    // Per-ship behaviour state (§0.2). Created in the JFBMOICFCEL
    // prefix; per-spawn values are reset there on each spawn, while
    // per-instance values (clones, RNG, weights) persist across
    // pooled respawns (§12.3). Build 2 fields (LOS §20, hide §20.5,
    // rolls §21, agility) are below.
    internal sealed class BehaviorState
    {
        public AgentShip ship;
        public string name = "?";
        public ShipClass shipClass = ShipClass.Unknown;
        public ShipParams parameters;
        public float hullMax;
        public float heightBias;
        public Vector3 jukeOffset = Vector3.zero;
        public float jukeNextRoll;
        public bool shieldRollDone;
        public bool hullRollDone;
        public bool shieldWantsRetreat;
        public bool hullWantsRetreat;
        public bool overrideForced;
        public bool dllSuppressionActive;
        public bool flagWasSetBeforeDll;
        public Dictionary<string, float> patternCooldownUntil = new Dictionary<string, float>();
        public DisengagePattern cloneDisengage;
        public Dictionary<string, AttackPattern> clonePatterns;
        public string[] patternNames;
        public float[] weights;
        public EPMNKCFGGAG selector;
        public HOLJLCLENCA registryTarget;
        public System.Random random;
        // Backstop / logging bookkeeping.
        public float lastBackstop = -10f;
        public float lastCapLog = -10f;
        public string lastPatternName = "?";
        public float patternRunStart = -1f;
        public bool stuckLogged;
        // Build 2 - LOS (§20.3, §20.4).
        public bool losBlocked;
        public string losBlockerName = "?";
        public Vector3d losBlockerCentre = Vector3d.zero;
        public double losBlockerRadius;
        public float losBlockedSince = -10f;
        public Vector3d losRepositionTarget = Vector3d.zero;
        public bool losRepositionActive;
        public float losRepositionUntil = -10f;
        public float losGiveUpUntil = -10f;
        public bool losSuppressLogged;
        public bool pirateHideChoice;
        // Build 2 - hide (§20.5).
        public bool hiding;
        public Vector3d hidePoint = Vector3d.zero;
        public string hideBlockerName = "?";
        public float hideExitAt = -10f;
        public AgentShip hideAttacker;
        public bool hideAttackerIsPlayer;
        // Build 2 - rolls (§21.2).
        public bool rolling;
        public float rollStartTime;
        public float rollDuration = 2f;
        public float rollDirection = 1f;
        public int prevDisengageBits = -1;
        // Build 2 - agility (agility-design §3, §4, §5, §8.1).
        public ManeuverKind maneuver = ManeuverKind.None;
        public int maneuverPhase;
        public float maneuverStartTime = -10f;
        public float maneuverEndTime = -10f;
        public float maneuverPhaseEndTime = -10f;
        public float maneuverNextAllowed = -10f;
        public Vector3d maneuverAnchor = Vector3d.zero;
        public float maneuverAngle;
        public float maneuverLastTick = -10f;
        public float maneuverDirection = 1f;
        public float maneuverVertical;
        public float turnRateMultiplier = 1f;
        public string steeringPath = "?";
        public float spawnPitch;
        public float spawnRoll;
        public float spawnYaw;
        public bool agilityTuned;
        public float agilityTau;
        public float agilitySmoothOld;
        public float agilitySmoothNew;
        // v0.2.2 - roll delta (§21.2 fix: the absolute angle is applied
        // as a per-tick delta, not re-applied whole every tick).
        public float rollPrevAngle;
        // v0.2.3 - cruise attitude (item 2, visual-only on the body
        // transform). Per-ship sine-wave bank/pitch so the ships look
        // pitched/banked while flying, without more vertical position
        // movement. cruiseBankPrev/cruisePitchPrev are the angles
        // currently composed; cruiseLastFrame mirrors HENINNKAIIF so
        // the deadbeat correction uses the same Slerp factor t as
        // GBMEGELKPBI. Amps/periods/phases are set at spawn by
        // EnemyAIAttitude.InitCruise.
        public float cruiseBankPrev;
        public float cruisePitchPrev;
        public int cruiseLastFrame;
        public float cruiseBankPhase;
        public float cruisePitchPhase;
        public float cruiseBankAmp;
        public float cruisePitchAmp;
        public float cruiseBankPeriod = 16f;
        public float cruisePitchPeriod = 22f;
        // v0.2.3 - keep-clear (item 1): friendlies vs the player ship.
        public int keepClearCount;
        public float keepClearLastLog = -10f;
        // v0.2.4 - one motion transition (the juke offset is a pure
        // target now; the separate fj lerp is gone — it cascaded with
        // the marker lerp, two filters fighting). The single transition
        // (MotionStep) smooths the result.
        public float heightNextRoll = -10f;
        // v0.2.2 - lookahead / smoothed marker (the marker the ship
        // steers to; converges to the destination, so arrival works).
        public Vector3d markerSmoothed = Vector3d.zero;
        public bool markerSmoothedValid;
        // v0.2.4 - motion-transition clocks. markerLastTick feeds the
        // dt-based motion factor for the marker; speedLastTick the
        // same for the speed-share ramp. speedApplied is the last
        // share actually written (the ramp state).
        public float markerLastTick = -10f;
        public float speedLastTick = -10f;
        public double speedApplied = -1.0;
        // v0.2.2 - 0.25 s decision throttle (Cleo: no per-frame pathing).
        public float lastNavDecision = -10f;
        // v0.2.2 - nose angle to DesiredFacing (deg), for the
        // speed/turn tradeoff; written by the nav postfix.
        public float noseAngleDeg;
        // v0.2.2 - speed/turn tradeoff bookkeeping. speedBase is the
        // move node's share (tracked so the reduction never ratchets);
        // speedWritten is the last share the DLL wrote (now the last
        // APPLIED ramp value — a mid-ramp read cannot corrupt the base).
        public double speedBase = -1.0;
        public double speedWritten = -1.0;
        public string speedMode = "?";
        // Merge (v0.2.6) - Option B bracket (plan section 4.2):
        // speedPristine is the move node's share before Revival's
        // flying prefix scales it, saved by the First-priority
        // prefix on MHHGGHHKMKN; the 300-priority prefix restores
        // it so the original sees our value unscaled.
        // speedPristineValid says a save happened this tick.
        public double speedPristine = -1.0;
        public bool speedPristineValid;
        // v0.2.2 - per-retreat 3D offset (chosen once per disengage).
        public Vector3d retreatOffset = Vector3d.zero;
        public bool retreatOffsetValid;
        // v0.2.2 - ship velocity from position deltas (lookahead
        // feed-forward); updated in the nav postfix.
        public Vector3d prevShipPos = Vector3d.zero;
        public float prevShipPosTime = -10f;
        public Vector3 shipVel = Vector3.zero;
    }

    internal static class EnemyAIBehavior
    {
        // Per-ship store, keyed by AgentShip instance (same pattern
        // as the diag's KnownSelectors). Kept across pooled respawns
        // so clones/RNG persist; per-spawn fields reset in the prefix.
        internal static readonly Dictionary<AgentShip, BehaviorState> States =
            new Dictionary<AgentShip, BehaviorState>();

        // Attacker registry: target -> ships actively engaging it.
        // Updated in the KHPMPDKIJPG postfix, pruned in the 1 Hz
        // backstop. The cap counts this registry (§3.2).
        internal static readonly Dictionary<HOLJLCLENCA, HashSet<AgentShip>> Registry =
            new Dictionary<HOLJLCLENCA, HashSet<AgentShip>>();

        // Heartbeat counters (since the last heartbeat, §15).
        internal static int CapRejects;
        internal static int RoleRejects;
        internal static int Jukes;
        internal static int StuckCount;
        internal static int RetreatRolls;
        internal static int Retreats;
        // Rolls is Build 2 (§21); Maneuvers is Build 2 (agility §8);
        // LosSuppressed is Build 2 (§20.10).
        internal static int Rolls;
        internal static int Maneuvers;
        internal static int LosSuppressed;

        internal static BehaviorState GetState(AgentShip ship)
        {
            if (ship == null) return null;
            BehaviorState st;
            return States.TryGetValue(ship, out st) ? st : null;
        }

        // The gate, every patch's first check (§11): the BepInEx
        // master switch AND F3D + host. No behaviour patch ever reads
        // Photon state directly; this is the only gate.
        internal static bool GateOpen()
        {
            try
            {
                if (!EnemyAIPlugin.BehaviorEnabled()) return false;
            }
            catch { }
            try { return EnemyAIRoomGate.BehaviorAllowed(); }
            catch { return false; }
        }

        internal static float RandUniform(System.Random r, float min, float max)
        {
            if (r == null) return min;
            if (max <= min) return min;
            return min + (float)r.NextDouble() * (max - min);
        }

        // ---- classifier (§0.2, §5.2, §7.2, §9.1) ----
        // Substring, case-sensitive, on gameObject.name (which
        // carries a trailing '_' in flight 1). Specific before
        // general: "Romulan Warbird" before bare "Warbird".
        internal static ShipClass Classify(string name, AgentShip ship, float hullMax)
        {
            if (name == null) name = "?";
            if (name.Contains("D5 Cruiser")) return ShipClass.KlingonD5;
            if (name.Contains("Bird of Prey")) return ShipClass.KlingonBird;
            if (name.Contains("Klingon Flagship")) return ShipClass.KlingonFlagship;
            if (name.Contains("Romulan Warbird") || name.Contains("Romulan DDeridex") || name.Contains("D'Deridex"))
                return ShipClass.RomulanDeridex;
            if (name.Contains("Warbird")) return ShipClass.KlingonWarbird;
            if (name.Contains("Romulan Scout")) return ClassifyScout(ship);
            if (name.Contains("Romulan Medium") || name.Contains("Aquila")) return ShipClass.RomulanMedium;
            if (name.Contains("PIRATE 1") || name.Contains("PIRATE 2") || name.Contains("PIRATE CAPTAIN"))
                return ShipClass.Pirate;
            if (name.Contains("USS ") || name.Contains("Raleigh") || name.Contains("Huxley") || name.Contains("Suribachi"))
                return ShipClass.Federation;
            if (name.Contains("Science")) return ShipClass.Science;
            if (name.Contains("Borg")) return ShipClass.Borg;
            return ShipClass.Unknown;
        }

        // Scout Sniper vs Mine Layer, by the actual pattern list
        // (§1.5): a LayMines pattern means Mine Layer, a Snipe
        // pattern means Sniper. Default Sniper.
        internal static ShipClass ClassifyScout(AgentShip ship)
        {
            try
            {
                var list = ship.AttackPatterns;
                if (list != null)
                {
                    foreach (var p in list)
                    {
                        if (p == null) continue;
                        string t = p.GetType().Name;
                        if (t == "LayMines") return ShipClass.RomulanScoutMineLayer;
                    }
                    foreach (var p in list)
                    {
                        if (p == null) continue;
                        if (p.GetType().Name == "SnipeSubSystem") return ShipClass.RomulanScoutSniper;
                    }
                }
            }
            catch { }
            return ShipClass.RomulanScoutSniper;
        }

        // Role rule, live (§9.1): big if the name contains Warbird /
        // Klingon Flagship or hull max >= 300 (Warbird 400, Flagship
        // 600, D'deridex 350, escorts 300, Pirate CAPT 300).
        internal static bool IsBig(AgentShip ship, string name, float hullMax)
        {
            if (name != null && (name.Contains("Warbird") || name.Contains("Klingon Flagship"))) return true;
            return hullMax >= 300f;
        }

        // A target is a fighter if its name contains Bird of Prey /
        // Romulan Scout / Science (§9.1).
        internal static bool IsFighterName(string name)
        {
            if (name == null) return false;
            return name.Contains("Bird of Prey") || name.Contains("Romulan Scout") || name.Contains("Science");
        }

        internal static string RoleText(AgentShip ship, string name, float hullMax)
        {
            if (IsBig(ship, name, hullMax)) return "big";
            if (IsFighterName(name)) return "fighter";
            return "standard";
        }

        // ---- weights (§1.5, list matching) ----
        // Keyed to the pattern CLASS names in the ship's actual list.
        // If the list matches no row, weights are equal across the
        // listed patterns. Single-pattern lists get weight 1.0.
        internal static float[] ComputeWeights(ShipClass cls, List<AttackPattern> patterns)
        {
            if (patterns == null || patterns.Count == 0) return new float[0];
            int n = patterns.Count;
            float[] w = new float[n];
            for (int i = 0; i < n; i++) w[i] = 1f;
            if (n == 1) { w[0] = 1f; return w; }
            Dictionary<string, float> row = WeightRow(cls, patterns);
            if (row == null) return w; // equal weights
            bool allMapped = true;
            for (int i = 0; i < n; i++)
            {
                if (patterns[i] == null) { allMapped = false; break; }
                if (!row.ContainsKey(patterns[i].GetType().Name)) { allMapped = false; break; }
            }
            if (!allMapped) return w; // list matches no row: equal weights
            float total = 0f;
            for (int i = 0; i < n; i++)
            {
                w[i] = row[patterns[i].GetType().Name];
                total += w[i];
            }
            if (total <= 0f) return w;
            for (int i = 0; i < n; i++) w[i] /= total;
            return w;
        }

        internal static Dictionary<string, float> WeightRow(ShipClass cls, List<AttackPattern> patterns)
        {
            Dictionary<string, float> row;
            switch (cls)
            {
                case ShipClass.KlingonD5:
                case ShipClass.KlingonBird:
                case ShipClass.Federation:
                case ShipClass.RomulanMedium:
                    row = new Dictionary<string, float>();
                    row["Strafe"] = 0.6f; row["Orbit"] = 0.4f;
                    return row;
                case ShipClass.KlingonWarbird:
                    row = new Dictionary<string, float>();
                    row["Strafe"] = 0.5f;
                    return row;
                case ShipClass.KlingonFlagship:
                    row = new Dictionary<string, float>();
                    row["FlagshipStrafe"] = 1f;
                    return row;
                case ShipClass.RomulanDeridex:
                    return DeridexWeightRow(patterns);
                case ShipClass.RomulanScoutSniper:
                    row = new Dictionary<string, float>();
                    row["SnipeSubSystem"] = 0.5f; row["Orbit"] = 0.5f;
                    return row;
                case ShipClass.RomulanScoutMineLayer:
                    row = new Dictionary<string, float>();
                    row["LayMines"] = 0.35f; row["DecloakDriveBy"] = 0.25f;
                    row["StrafeCloak"] = 0.2f; row["Strafe"] = 0.2f;
                    return row;
                case ShipClass.Pirate:
                case ShipClass.Science:
                    row = new Dictionary<string, float>();
                    row["Strafe"] = 1f; row["Ram"] = 1f;
                    return row;
                case ShipClass.Borg:
                    row = new Dictionary<string, float>();
                    row["BorgOrbit"] = 0.5f; row["BorgStrike"] = 0.5f;
                    return row;
                default:
                    return null;
            }
        }

        // D'deridex variant by the actual list (§1.5): a StrafeCloak
        // pattern means Full; Orbit + FlagshipStrafe means Base;
        // a plain Strafe means CloakFlee.
        internal static Dictionary<string, float> DeridexWeightRow(List<AttackPattern> patterns)
        {
            bool hasStrafeCloak = false, hasOrbit = false, hasFlagship = false, hasStrafe = false;
            if (patterns != null)
            {
                foreach (var p in patterns)
                {
                    if (p == null) continue;
                    string t = p.GetType().Name;
                    if (t == "StrafeCloak") hasStrafeCloak = true;
                    else if (t == "Orbit") hasOrbit = true;
                    else if (t == "FlagshipStrafe") hasFlagship = true;
                    else if (t == "Strafe") hasStrafe = true;
                }
            }
            Dictionary<string, float> row = new Dictionary<string, float>();
            if (hasStrafeCloak)
            {
                row["DecloakDriveBy"] = 0.35f; row["StrafeCloak"] = 0.25f;
                row["Orbit"] = 0.2f; row["FlagshipStrafe"] = 0.2f;
            }
            else if (hasOrbit && hasFlagship)
            {
                row["DecloakDriveBy"] = 0.4f; row["Orbit"] = 0.3f; row["FlagshipStrafe"] = 0.3f;
            }
            else if (hasStrafe)
            {
                row["DecloakDriveBy"] = 0.5f; row["Strafe"] = 0.5f;
            }
            else return null;
            return row;
        }

        // ---- spawn setup (§0.3, §12.2) ----
        // Called from the JFBMOICFCEL prefix, BEFORE the tree build.
        // Freighter skip first, then the gate check, then classify /
        // clone / override / randomize / create state.
        internal static void SetupSpawn(AgentShip ship)
        {
            if (ship == null || ship.gameObject == null) return;
            string name = ship.gameObject.name;
            if (name == null) name = "?";
            // Freighter skip FIRST, before the gate check (§0.5).
            if (name.Contains("Freighter")) return;
            // Arm the gate: the diag arms it in its JFBMOICFCEL
            // postfix, which runs after this prefix; without arming
            // here the first ship spawned would see the gate closed.
            // Arm() only sets a bool and never touches Photon.
            try { EnemyAIRoomGate.Arm(); } catch { }
            float hullMax = Refl.GetFloat(ship, "_maxHitPoints");
            ShipClass cls = Classify(name, ship, hullMax);
            ShipParams p = ShipParams.ForClass(cls);
            bool gateOpen = GateOpen();
            if (!gateOpen)
            {
                // Record the gated spawn (BEHAVIOR line with
                // gate=closed) but create no state and no clones.
                EnemyAIPlugin.Write("BEHAVIOR name=" + name
                    + " class=" + cls
                    + " f3d=" + EnemyAIRoomGate.ReadF3DText()
                    + " gate=closed"
                    + " suppressDisengage=0 override=-1 cloneDisengage=0 clonePatterns=0"
                    + " heightBias=0 role=" + RoleText(ship, name, hullMax)
                    + " los=" + (EnemyAILOS.CanHide(cls) ? "hide" : "reposition"));
                return;
            }
            BehaviorState st = GetState(ship);
            if (st == null)
            {
                st = new BehaviorState();
                st.random = new System.Random(ship.GetInstanceID());
                States[ship] = st;
            }
            st.ship = ship;
            st.name = name;
            st.shipClass = cls;
            st.parameters = p;
            st.hullMax = hullMax;
            // Reset per-spawn values; per-instance values (clones,
            // RNG, weights) persist across pooled respawns (§0.2).
            st.shieldRollDone = false; st.hullRollDone = false;
            st.shieldWantsRetreat = false; st.hullWantsRetreat = false;
            st.overrideForced = false;
            st.dllSuppressionActive = false; st.flagWasSetBeforeDll = false;
            st.patternCooldownUntil.Clear();
            st.registryTarget = null;
            st.lastBackstop = -10f;
            st.lastPatternName = "?"; st.patternRunStart = -1f; st.stuckLogged = false;
            st.lastCapLog = -10f;
            st.heightBias = RandUniform(st.random, p.heightMin, p.heightMax);
            st.jukeOffset = Vector3.zero;
            st.jukeNextRoll = Time.time + RandUniform(st.random, 2f, 5f);
            // Build 2 per-spawn resets (LOS §20, hide §20.5, rolls
            // §21, agility §4/§5). Clones/RNG/weights persist.
            st.losBlocked = false; st.losBlockerName = "?";
            st.losBlockerCentre = Vector3d.zero; st.losBlockerRadius = 0.0;
            st.losBlockedSince = -10f;
            st.losRepositionActive = false; st.losRepositionTarget = Vector3d.zero;
            st.losRepositionUntil = -10f; st.losGiveUpUntil = -10f;
            st.losSuppressLogged = false;
            st.pirateHideChoice = false;
            st.hiding = false; st.hidePoint = Vector3d.zero;
            st.hideBlockerName = "?"; st.hideExitAt = -10f;
            st.hideAttacker = null; st.hideAttackerIsPlayer = false;
            st.rolling = false; st.rollStartTime = 0f; st.rollDirection = 1f;
            st.rollPrevAngle = 0f;
            // v0.2.3 - cruise attitude init (item 2) and keep-clear
            // bookkeeping (item 1). The cruise phases/amps/periods
            // come from the spawn RNG and the ship class/faction.
            EnemyAIAttitude.InitCruise(st);
            st.cruiseBankPrev = 0f; st.cruisePitchPrev = 0f;
            st.cruiseLastFrame = Time.frameCount;
            st.keepClearCount = 0; st.keepClearLastLog = -10f;
            st.prevDisengageBits = -1;
            // v0.2.2 per-spawn resets.
            st.heightNextRoll = Time.time + RandUniform(st.random, 20f, 30f);
            st.markerSmoothed = Vector3d.zero; st.markerSmoothedValid = false;
            st.lastNavDecision = -10f;
            st.markerLastTick = -10f; st.speedLastTick = -10f; st.speedApplied = -1.0;
            st.noseAngleDeg = 0f;
            st.speedBase = -1.0; st.speedWritten = -1.0; st.speedMode = "normal";
            st.speedPristine = -1.0; st.speedPristineValid = false;
            st.retreatOffset = Vector3d.zero; st.retreatOffsetValid = false;
            st.prevShipPos = Vector3d.zero; st.prevShipPosTime = -10f;
            st.shipVel = Vector3.zero;
            st.maneuver = ManeuverKind.None; st.maneuverPhase = 0;
            st.maneuverEndTime = -10f; st.maneuverNextAllowed = -10f;
            st.maneuverAnchor = Vector3d.zero; st.maneuverAngle = 0f;
            st.maneuverLastTick = -10f;
            st.turnRateMultiplier = 1f; st.steeringPath = "?";
            st.spawnPitch = 0f; st.spawnRoll = 0f; st.spawnYaw = 0f;
            st.agilityTuned = false; st.agilityTau = 0f;
            st.agilitySmoothOld = 0f; st.agilitySmoothNew = 0f;
            // Agility (§7 order): turn-rate tune, then spawn
            // orientation, both in this prefix so the base call
            // captures the randomized rotation (:1112). The AGILITY
            // line carries both.
            EnemyAIAgility.TuneNose(ship, st);
            EnemyAIAgility.RandomizeSpawnOrientation(ship, st);
            EnemyAIAgility.LogAgility(st);
            // Pattern names (originals, before cloning) and weights,
            // from the ship's actual AttackPatterns list at spawn.
            st.patternNames = OriginalPatternNames(ship.AttackPatterns);
            st.weights = ComputeWeights(cls, ship.AttackPatterns);
            // Clones (§12): patterns always (run cap), disengage
            // only where a field changes. Borg: stock, no clones.
            // Unknown: gate + cap only, no per-type tuning.
            bool disClone = false;
            bool patClone = false;
            int patCloneCount = 0;
            if (cls != ShipClass.Borg && cls != ShipClass.Unknown)
            {
                disClone = CloneDisengage(ship, st, cls, p);
                patCloneCount = ClonePatterns(ship, st, cls, p);
                patClone = patCloneCount > 0;
            }
            // Threshold override 0.25 for every ship that can retreat
            // (§4.2/§4.3). Klingons get no override (suppressed);
            // Borg and Unknown get none. Reset() does not wipe it.
            bool canRetreat = p.canRetreat;
            MNIJEDINGOI bb = null;
            try { bb = ship.NMJIEDJOOCJ; } catch { }
            if (canRetreat && bb != null)
            {
                try { bb.DisengageThresholdOverride = 0.25f; } catch { }
            }
            EnemyAIPlugin.Write("BEHAVIOR name=" + name
                + " class=" + cls
                + " f3d=" + EnemyAIRoomGate.ReadF3DText()
                + " gate=open"
                + " suppressDisengage=" + (p.suppressDisengage ? 1 : 0)
                + " override=" + (canRetreat ? "0.25" : "-1")
                + " cloneDisengage=" + (disClone ? 1 : 0)
                + " clonePatterns=" + patCloneCount
                + " heightBias=" + EnemyAIDiag.N(st.heightBias, "F0")
                + " role=" + RoleText(ship, name, hullMax)
                + " los=" + (EnemyAILOS.CanHide(cls) ? "hide" : "reposition"));
            EnemyAIPlugin.Write("HEIGHT name=" + name
                + " bias=" + EnemyAIDiag.N(st.heightBias, "F0")
                + " band=[" + EnemyAIDiag.N(p.heightMin, "F0") + "," + EnemyAIDiag.N(p.heightMax, "F0") + "]");
        }

        internal static string[] OriginalPatternNames(List<AttackPattern> list)
        {
            if (list == null) return new string[0];
            string[] names = new string[list.Count];
            for (int i = 0; i < list.Count; i++)
                names[i] = (list[i] == null) ? ("idx" + i) : list[i].name;
            return names;
        }

        // Clone the DisengagePattern where a field changes (§12.1,
        // §4.3): retreat height (sign/magnitude) and, for the Full
        // D'deridex and pirates, the shield recharge. If the field
        // already points at a DLL clone, re-tune it in place.
        // Returns true if the ship now has a disengage clone.
        internal static bool CloneDisengage(AgentShip ship, BehaviorState st, ShipClass cls, ShipParams p)
        {
            if (!p.NeedsDisengageClone()) return false;
            DisengagePattern orig = null;
            try { orig = ship.DisengagePattern; } catch { }
            if (orig == null) return false;
            DisengagePattern clone = null;
            bool made = false;
            if (st.cloneDisengage != null && ship.DisengagePattern == st.cloneDisengage)
            {
                clone = st.cloneDisengage;
            }
            else
            {
                try { clone = ScriptableObject.Instantiate(orig) as DisengagePattern; }
                catch (Exception e)
                {
                    EnemyAIPlugin.Write("CLONE error: name=" + st.name + " asset=DisengagePattern origId=" + orig.GetInstanceID() + " fields=instantiate-failed (" + e.Message + ")");
                    return false;
                }
                if (clone == null)
                {
                    EnemyAIPlugin.Write("CLONE error: name=" + st.name + " asset=DisengagePattern origId=" + orig.GetInstanceID() + " fields=instantiate-null");
                    return false;
                }
                // Keep the clone's name identical to the original's
                // (Instantiate appends "(Clone)"): the SPAWN/PATTERN
                // lines show pattern names, and they must stay clean.
                try { clone.name = orig.name; } catch { }
                try { ship.DisengagePattern = clone; } catch { return false; }
                st.cloneDisengage = clone;
                made = true;
            }
            // Tune the clone. Retreat height: sign randomized per
            // spawn, magnitude uniform in the type's band.
            float sign = (st.random != null && st.random.NextDouble() < 0.5) ? -1f : 1f;
            float height = sign * RandUniform(st.random, p.retreatHeightMin, p.retreatHeightMax);
            string fields = "";
            if (p.retreatHeightMax > 0f)
            {
                SetDisengageField(clone, "_disengageHeight", height);
                fields += "height=" + EnemyAIDiag.N(height, "F0");
            }
            // Recharge: pirates 0.60; D'deridex Full (non-cloak)
            // 0.60. The cloak variant keeps its stock recharge.
            float recharge = p.retreatRecharge;
            if (cls == ShipClass.RomulanDeridex && recharge >= 0f)
            {
                string aname = orig.name;
                if (aname != null && aname.Contains("Cloak")) recharge = -1f;
            }
            if (recharge >= 0f)
            {
                SetDisengageField(clone, "_disengageShieldRechargedValue", recharge);
                if (fields.Length > 0) fields += ",";
                fields += "recharge=" + EnemyAIDiag.N(recharge, "F2");
            }
            if (made)
            {
                EnemyAIPlugin.Write("CLONE name=" + st.name
                    + " asset=DisengagePattern origId=" + orig.GetInstanceID()
                    + " cloneId=" + clone.GetInstanceID()
                    + " fields=" + fields);
            }
            return true;
        }

        // Clone each AttackPattern and set the clone's _timeout to
        // the run cap (§1.2, §12.1). Always, because the run cap
        // sets _timeout on every pattern. Ram has no _timeout field;
        // the reflection set silently skips it. Returns the number
        // of pattern clones made or re-tuned.
        internal static int ClonePatterns(AgentShip ship, BehaviorState st, ShipClass cls, ShipParams p)
        {
            if (p.runCap <= 0f) return 0;
            List<AttackPattern> list = null;
            try { list = ship.AttackPatterns; } catch { }
            if (list == null || list.Count == 0) return 0;
            int count = 0;
            for (int i = 0; i < list.Count; i++)
            {
                AttackPattern orig = list[i];
                if (orig == null) continue;
                AttackPattern clone = null;
                bool made = false;
                string key = (st.patternNames != null && i < st.patternNames.Length) ? st.patternNames[i] : ("idx" + i);
                AttackPattern existing = null;
                if (st.clonePatterns != null && st.clonePatterns.TryGetValue(key, out existing)
                    && existing != null && list[i] == existing)
                {
                    clone = existing;
                }
                else
                {
                    try { clone = ScriptableObject.Instantiate(orig) as AttackPattern; }
                    catch (Exception e)
                    {
                        EnemyAIPlugin.Write("CLONE error: name=" + st.name + " asset=AttackPattern origId=" + orig.GetInstanceID() + " fields=instantiate-failed (" + e.Message + ")");
                        continue;
                    }
                    if (clone == null)
                    {
                        EnemyAIPlugin.Write("CLONE error: name=" + st.name + " asset=AttackPattern origId=" + orig.GetInstanceID() + " fields=instantiate-null");
                        continue;
                    }
                    // Keep the clone's name identical to the
                    // original's (Instantiate appends "(Clone)"):
                    // the PATTERN lines show pattern names, and they
                    // must stay clean.
                    try { clone.name = orig.name; } catch { }
                    try { list[i] = clone; } catch { continue; }
                    if (st.clonePatterns == null) st.clonePatterns = new Dictionary<string, AttackPattern>();
                    st.clonePatterns[key] = clone;
                    made = true;
                }
                SetPatternTimeout(clone, p.runCap);
                if (made)
                {
                    EnemyAIPlugin.Write("CLONE name=" + st.name
                        + " asset=AttackPattern origId=" + orig.GetInstanceID()
                        + " cloneId=" + clone.GetInstanceID()
                        + " fields=_timeout=" + EnemyAIDiag.N(p.runCap, "F0"));
                }
                count++;
            }
            return count;
        }

        // Set a DisengagePattern clone's protected float field.
        // Cached lookup (Refl.Field, v0.2.5): the same AccessTools
        // call, resolved once per (type, name). The catch guards an
        // optional write - a missing field leaves the stock value
        // on the clone, which still works.
        internal static void SetDisengageField(DisengagePattern dp, string field, float value)
        {
            try
            {
                FieldInfo f = Refl.Field(typeof(DisengagePattern), field);
                if (f != null) f.SetValue(dp, value);
            }
            catch { }
        }

        // Set a pattern clone's _timeout (private float on the
        // CONCRETE pattern class). Ram has no _timeout; the lookup
        // returns null and the set is skipped silently. Cached
        // lookup (Refl.Field, v0.2.5): the same AccessTools call,
        // resolved once per (runtime type, name). The catch guards
        // an optional write - a missing field leaves the stock
        // value on the clone, which still works.
        internal static void SetPatternTimeout(AttackPattern pattern, float cap)
        {
            try
            {
                FieldInfo f = Refl.Field(pattern.GetType(), "_timeout");
                if (f != null) f.SetValue(pattern, cap);
            }
            catch { }
        }

        // ---- fractions and cloak/disengage reads ----
        internal static float ShieldFrac(AgentShip ship)
        {
            try
            {
                var ti = ship.GetTargetInfo();
                if (ti == null) return float.NaN;
                float max = ti.ENKDCAEBMIH;
                if (max <= 0f) return float.NaN;
                return ti.ICOKADECALG / max;
            }
            catch { return float.NaN; }
        }

        internal static float HullFrac(AgentShip ship)
        {
            try
            {
                var ti = ship.GetTargetInfo();
                if (ti == null) return float.NaN;
                float max = ti.EHMGJDHIMCJ;
                if (max <= 0f) return float.NaN;
                return ti.GBNCJMFFIDI / max;
            }
            catch { return float.NaN; }
        }

        // Cloaked / cloaking / decloaking, unified public flag:
        // TargetInfoComponent.HMFPKPKJJOL is the OR of the three
        // cloak flags (BCKCKANIHAA || BJLAAKDNBMO || DKFAAPODKEI).
        internal static bool IsCloaked(AgentShip ship)
        {
            try
            {
                var ti = ship.GetTargetInfo();
                if (ti == null) return false;
                return ti.HMFPKPKJJOL;
            }
            catch { return false; }
        }

        internal static bool IsDisengaging(MNIJEDINGOI bb)
        {
            if (bb == null) return false;
            return EnemyAIDiag.ScratchFlag(bb, "isDisengaging") != 0
                || EnemyAIDiag.ScratchFlag(bb, "hasDisengageStarted") != 0
                || EnemyAIDiag.ScratchFlag(bb, "isReturningFromDisengage") != 0;
        }

        internal static string ShipName(HOLJLCLENCA t)
        {
            return EnemyAIDiag.ShipName(t);
        }

        // ---- retreat roll (§4.2) ----
        // Probability per trigger episode, rolled ONCE per episode:
        // 1/8 at 25% shields, 1/2 at 50% hull. Called per main-tree
        // tick from the KHPMPDKIJPG postfix and as a 1 Hz backstop.
        // Klingons (suppressed), Borg and Unknown return immediately.
        internal static void EvaluateRetreatRoll(AgentShip ship, BehaviorState st, MNIJEDINGOI bb)
        {
            if (ship == null || st == null || bb == null) return;
            if (!st.parameters.canRetreat) return;
            // Already disengaging: restore a forced override if one
            // is pending, then let stock run so the end conditions
            // fire. Never suppress while a disengage is running.
            if (IsDisengaging(bb))
            {
                if (st.overrideForced)
                {
                    try { bb.DisengageThresholdOverride = 0.25f; } catch { }
                    st.overrideForced = false;
                }
                return;
            }
            float shields = ShieldFrac(ship);
            float hull = HullFrac(ship);
            // Reset above the reset levels (5 points above the
            // trigger levels: hysteresis against flicker).
            if (!float.IsNaN(shields) && shields > 0.30f)
            {
                st.shieldRollDone = false; st.shieldWantsRetreat = false;
                ClearSuppression(ship, st, bb);
            }
            if (!float.IsNaN(hull) && hull > 0.55f)
            {
                st.hullRollDone = false; st.hullWantsRetreat = false;
                ClearSuppression(ship, st, bb);
            }
            // Shield episode: roll 1/8 once, when first crossing 25%.
            if (!float.IsNaN(shields) && shields <= 0.25f && !st.shieldRollDone)
            {
                st.shieldRollDone = true;
                double roll = (st.random == null) ? 1.0 : st.random.NextDouble();
                bool success = roll < (1.0 / 8.0);
                if (success) st.shieldWantsRetreat = true;
                RetreatRolls++;
                if (success) Retreats++;
                EnemyAIPlugin.Write("RETREATROLL name=" + st.name
                    + " episode=shield shields=" + EnemyAIDiag.N(shields, "F2")
                    + " hull=" + EnemyAIDiag.N(hull, "F2")
                    + " rolled=" + EnemyAIDiag.N((float)roll, "F3")
                    + " outcome=" + (success ? "retreat" : "stay"));
            }
            // Hull episode: roll 1/2 once, when first crossing 50%.
            if (!float.IsNaN(hull) && hull <= 0.50f && !st.hullRollDone)
            {
                st.hullRollDone = true;
                double roll = (st.random == null) ? 1.0 : st.random.NextDouble();
                bool success = roll < 0.5;
                if (success) st.hullWantsRetreat = true;
                RetreatRolls++;
                if (success) Retreats++;
                EnemyAIPlugin.Write("RETREATROLL name=" + st.name
                    + " episode=hull shields=" + EnemyAIDiag.N(shields, "F2")
                    + " hull=" + EnemyAIDiag.N(hull, "F2")
                    + " rolled=" + EnemyAIDiag.N((float)roll, "F3")
                    + " outcome=" + (success ? "retreat" : "stay"));
            }
            // Decide. Shield-wants: the stock trigger fires on its
            // own (override 0.25). Hull-wants with shields above
            // 0.25: force the trigger with override 1.0.
            if (st.shieldWantsRetreat) return;
            if (st.hullWantsRetreat)
            {
                if (!float.IsNaN(shields) && shields > 0.25f)
                {
                    try { bb.DisengageThresholdOverride = 1.0f; } catch { }
                    st.overrideForced = true;
                }
                return;
            }
            // Suppress: a trigger condition is met but no episode
            // wants a retreat (a roll already failed this episode).
            bool triggerMet = (!float.IsNaN(shields) && shields <= 0.25f)
                || (!float.IsNaN(hull) && hull <= 0.50f);
            if (!triggerMet) return;
            if (!st.dllSuppressionActive)
            {
                if (bb.DisableDisengage)
                {
                    // A mission already set the flag; the DLL does
                    // not claim ownership and never clears it.
                    st.flagWasSetBeforeDll = true;
                }
                else
                {
                    st.flagWasSetBeforeDll = false;
                    st.dllSuppressionActive = true;
                    try { bb.DisableDisengage = true; } catch { }
                }
            }
            else
            {
                // Already suppressing (own it); re-assert every tick.
                try { bb.DisableDisengage = true; } catch { }
            }
        }

        // Clear only a suppression the DLL owns, via the public
        // EnableDisengage(false) so the cooldown timer TimeSince[9]
        // is NOT reset (§4.2 step 7).
        internal static void ClearSuppression(AgentShip ship, BehaviorState st, MNIJEDINGOI bb)
        {
            if (st == null || !st.dllSuppressionActive || st.flagWasSetBeforeDll) return;
            try { ship.EnableDisengage(false); }
            catch
            {
                try { bb.DisableDisengage = false; } catch { }
            }
            st.dllSuppressionActive = false;
        }

        // ---- attacker registry (§3.2) ----
        internal static int RegistryCount(HOLJLCLENCA target, AgentShip exclude)
        {
            if (target == null) return 0;
            HashSet<AgentShip> set;
            if (!Registry.TryGetValue(target, out set) || set == null) return 0;
            int n = set.Count;
            if (exclude != null && set.Contains(exclude)) n--;
            return n;
        }

        internal static void RegistrySet(AgentShip ship, BehaviorState st, HOLJLCLENCA target, bool engaging)
        {
            try
            {
                HOLJLCLENCA old = st.registryTarget;
                if (old != null && old != target)
                {
                    HashSet<AgentShip> s;
                    if (Registry.TryGetValue(old, out s) && s != null) s.Remove(ship);
                    st.registryTarget = null;
                }
                if (target != null && engaging)
                {
                    HashSet<AgentShip> s;
                    if (!Registry.TryGetValue(target, out s) || s == null)
                    {
                        s = new HashSet<AgentShip>();
                        Registry[target] = s;
                    }
                    s.Add(ship);
                    st.registryTarget = target;
                }
                else if (target == null || !engaging)
                {
                    if (old != null)
                    {
                        HashSet<AgentShip> s;
                        if (Registry.TryGetValue(old, out s) && s != null) s.Remove(ship);
                    }
                    st.registryTarget = null;
                }
            }
            catch { }
        }

        internal static void RegistryRemove(AgentShip ship)
        {
            try
            {
                foreach (var set in Registry.Values) set.Remove(ship);
            }
            catch { }
        }

        internal static bool IsEngaging(AgentShip ship)
        {
            try
            {
                var ti = ship.GetTargetInfo();
                if (ti == null) return false;
                string s = ti.MFMBDCBJMPE.ToString();
                return s == "Engaging" || s == "Firing";
            }
            catch { return false; }
        }

        // ---- target walk: role -> stickiness -> cap (§3.3, §9) ----
        // Returns the target the ship should have (the stock pick if
        // it passes, a redirect if it does not, the stock pick again
        // on the fail-safe). Sets bb.Target / weapon targets /
        // CurrentTargetType when redirecting, replicating the stock
        // node's JKFFDOOAODJ non-convoy branch.
        internal static HOLJLCLENCA WalkTargets(AgentShip ship, BehaviorState st, MNIJEDINGOI bb)
        {
            HOLJLCLENCA stockPick = null;
            try { stockPick = bb.Target; } catch { }
            if (stockPick == null) return null;
            string shipName = st.name;
            bool big = IsBig(ship, shipName, st.hullMax);
            // Ranked candidates: Attack objectives nearest first,
            // then agro keys by agro descending (§3.3 step 1).
            List<HOLJLCLENCA> candidates = RankedCandidates(bb, ship);
            if (candidates == null || candidates.Count == 0) return stockPick;
            // Ensure the stock pick is a candidate (a mission-set
            // target may be in neither list); it is the incumbent.
            if (!candidates.Contains(stockPick)) candidates.Add(stockPick);
            float currentAgro = AgroOf(bb, stockPick);
            double currentDistSq = DistSq(ship, stockPick);
            bool stockIsObjective = IsObjective(bb, stockPick);
            bool stockCapRejected = false;
            for (int ci = 0; ci < candidates.Count; ci++)
            {
                HOLJLCLENCA cand = candidates[ci];
                if (cand == null) continue;
                string candName = ShipName(cand);
                double candDistSq = DistSq(ship, cand);
                // 1. Role: a big ship does not target a fighter more
                //    than 5000 m away (§9.1).
                if (big && IsFighterName(candName) && candDistSq > 5000.0 * 5000.0)
                {
                    RoleRejects++;
                    EnemyAIPlugin.Write("ROLE name=" + st.name
                        + " rejected=" + candName
                        + " dist=" + EnemyAIDiag.N((float)System.Math.Sqrt(candDistSq), "F0")
                        + " reason=big-ship-far-fighter");
                    if (cand == stockPick) { /* stock pick role-rejected; keep walking */ }
                    continue;
                }
                // 2. Stickiness (challengers only; the incumbent
                //    does not need to beat itself). Discounted agro
                //    must beat the current target's by the stock
                //    delta (30, or 100 to pull off an objective).
                if (cand != stockPick)
                {
                    float candAgro = AgroOf(bb, cand);
                    double discount = (candDistSq > currentDistSq) ? 0.7 : 1.0;
                    float delta = stockIsObjective ? 100f : 30f;
                    // An Attack objective is the stock preference
                    // when the current target is not one; let it pass
                    // stickiness on that ground.
                    bool objectivePreference = IsObjective(bb, cand) && !stockIsObjective;
                    if (!objectivePreference && candAgro * discount <= currentAgro + delta)
                        continue;
                }
                // 3. Cap: 3 on the player ship, 2 on any other (§3.2).
                int cap = (bb.PlayerShip != null && (object)cand == (object)bb.PlayerShip) ? 3 : 2;
                int count = RegistryCount(cand, ship);
                if (count >= cap)
                {
                    if (cand == stockPick) stockCapRejected = true;
                    continue;
                }
                // First candidate that passes all three.
                if (cand == stockPick)
                {
                    // Incumbent kept (under cap, role OK).
                    return stockPick;
                }
                // Redirect to this candidate. If the stock pick was
                // cap-rejected, this is the cap redirect: log it.
                if (stockCapRejected)
                {
                    CapRejects++;
                    float now = Time.time;
                    if (now - st.lastCapLog >= 5f)
                    {
                        st.lastCapLog = now;
                        int scap = (bb.PlayerShip != null && (object)stockPick == (object)bb.PlayerShip) ? 3 : 2;
                        EnemyAIPlugin.Write("CAP name=" + st.name
                            + " rejected=" + ShipName(stockPick)
                            + " count=" + RegistryCount(stockPick, ship)
                            + " cap=" + scap
                            + " redirected=" + ShipName(cand));
                    }
                }
                SetTarget(ship, bb, cand);
                return cand;
            }
            // Fail-safe (§3.3 step 4): no candidate passed all
            // three; keep the stock pick unchanged. A ship must
            // never be left targetless by the filters. Only a
            // cap-rejected stock pick is logged here (redirected
            // nowhere); a role-rejected one was already logged by
            // its ROLE line.
            if (stockCapRejected)
            {
                CapRejects++;
                float now = Time.time;
                if (now - st.lastCapLog >= 5f)
                {
                    st.lastCapLog = now;
                    int cap = (bb.PlayerShip != null && (object)stockPick == (object)bb.PlayerShip) ? 3 : 2;
                    EnemyAIPlugin.Write("CAP name=" + st.name
                        + " rejected=" + ShipName(stockPick)
                        + " count=" + RegistryCount(stockPick, ship)
                        + " cap=" + cap
                        + " redirected=none(fail-safe)");
                }
            }
            return stockPick;
        }

        // The lists and the two orderings are kept and used again (17 Dec 2026): this runs for every ship on every
        // decision tick, and three new lists and two new delegates each time were 13-15 KB of garbage a frame in
        // a large battle. Its one caller (WalkTargets) uses the result at once, before the next call.
        private static readonly List<HOLJLCLENCA> s_rankOut = new List<HOLJLCLENCA>();
        private static readonly List<HOLJLCLENCA> s_rankObjs = new List<HOLJLCLENCA>();
        private static readonly List<HOLJLCLENCA> s_rankKeys = new List<HOLJLCLENCA>();
        private static AgentShip s_rankShip;
        private static MNIJEDINGOI s_rankBb;
        private static readonly Comparison<HOLJLCLENCA> s_nearestFirst = delegate (HOLJLCLENCA a, HOLJLCLENCA b)
        {
            double da = DistSq(s_rankShip, a), db = DistSq(s_rankShip, b);
            return da.CompareTo(db);
        };
        private static readonly Comparison<HOLJLCLENCA> s_mostAgroFirst = delegate (HOLJLCLENCA a, HOLJLCLENCA b)
        {
            float fa = AgroOf(s_rankBb, a), fb = AgroOf(s_rankBb, b);
            return fb.CompareTo(fa);
        };

        internal static List<HOLJLCLENCA> RankedCandidates(MNIJEDINGOI bb, AgentShip ship)
        {
            var outList = s_rankOut;
            outList.Clear();
            s_rankShip = ship;
            s_rankBb = bb;
            try
            {
                // Attack objectives, nearest first.
                if (bb.Objectives != null && bb.Objectives.Count > 0)
                {
                    var objs = s_rankObjs;
                    objs.Clear();
                    for (int i = 0; i < bb.Objectives.Count; i++)
                    {
                        var o = bb.Objectives[i];
                        if (o == null) continue;
                        // Attack objectives only (ObjectivesTypes
                        // parallels Objectives; Attack = the stock
                        // node's pick). If the types list is absent
                        // or short, take the objective anyway.
                        bool isAttack = true;
                        try
                        {
                            if (bb.ObjectivesTypes != null && i < bb.ObjectivesTypes.Count)
                                isAttack = bb.ObjectivesTypes[i] == CPLIILIDJKG.Attack;
                        }
                        catch { }
                        if (!isAttack) continue;
                        if (!o.PPCACELIBNF) continue;
                        try { if (o.GetTargetInfo() != null && o.GetTargetInfo().HMFPKPKJJOL) continue; } catch { }
                        objs.Add(o);
                    }
                    objs.Sort(s_nearestFirst);
                    foreach (var o in objs) outList.Add(o);
                }
                // Agro keys, by agro descending.
                if (bb.AgroList != null && bb.AgroList.Count > 0)
                {
                    var keys = s_rankKeys;
                    keys.Clear();
                    foreach (var key in bb.AgroList.Keys) keys.Add(key);
                    keys.Sort(s_mostAgroFirst);
                    foreach (var k in keys)
                    {
                        if (k == null) continue;
                        if (outList.Contains(k)) continue;
                        if (!k.PPCACELIBNF) continue;
                        try { if (k.GetTargetInfo() != null && k.GetTargetInfo().HMFPKPKJJOL) continue; } catch { }
                        outList.Add(k);
                    }
                }
            }
            catch { }
            s_rankShip = null;
            s_rankBb = null;
            return outList;
        }

        internal static float AgroOf(MNIJEDINGOI bb, HOLJLCLENCA target)
        {
            if (bb == null || target == null) return 0f;
            try { return bb.GetAgroFromKey(target, false); }
            catch { return 0f; }
        }

        internal static bool IsObjective(MNIJEDINGOI bb, HOLJLCLENCA target)
        {
            if (bb == null || target == null || bb.Objectives == null) return false;
            try { return bb.Objectives.Contains(target); } catch { return false; }
        }

        internal static double DistSq(AgentShip ship, HOLJLCLENCA target)
        {
            try
            {
                if (ship == null || target == null) return double.MaxValue;
                var a = ship.ALPAOOKFIEE;
                var b = target.ALPAOOKFIEE;
                if (a == null || b == null) return double.MaxValue;
                return (b.Position - a.Position).sqrMagnitude;
            }
            catch { return double.MaxValue; }
        }

        // Set the ship's target the way the stock node does
        // (JKFFDOOAODJ non-convoy branch): weapon targets for
        // non-Secondary groups, bb.Target, bb.CurrentTargetType.
        internal static void SetTarget(AgentShip ship, MNIJEDINGOI bb, HOLJLCLENCA target)
        {
            try
            {
                var groups = ship.BOKKOEPBHKF;
                if (groups != null)
                {
                    for (int i = 0; i < groups.Length; i++)
                    {
                        if (groups[i] == null) continue;
                        object role = null;
                        try { role = Refl.Get(groups[i], "FCBJFOCMKEA"); } catch { }
                        if (role != null && role.ToString() == "Secondary") continue;
                        try { ship.SetWeaponTarget(i, target); } catch { }
                    }
                }
            }
            catch { }
            try
            {
                bb.Target = target;
                if (target == null) bb.CurrentTargetType = GGPKCJEKCIJ.None;
                else if (bb.PlayerShip != null && target.ALPAOOKFIEE == bb.PlayerShip.ALPAOOKFIEE) bb.CurrentTargetType = GGPKCJEKCIJ.Player;
                else if (IsObjective(bb, target)) bb.CurrentTargetType = GGPKCJEKCIJ.Objective;
                else bb.CurrentTargetType = GGPKCJEKCIJ.Agro;
            }
            catch { }
        }

        // ---- height + juke (§2, §8) ----
        // Resolve the reference transform's Y for the nav node's
        // slot, using the same slot table the node's override uses
        // (§2.2). Returns false if the slot is unresolvable (NONE /
        // Nav / AvoidanceTarget / SecondaryTarget, or a null
        // reference) or if the slot is LKL / Destination, which are
        // mission-destination / player-Aegis slots that never occur
        // in attack-pattern placements; the marker is then left
        // alone (the design's fail-safe).
        internal static bool TryResolveReferenceY(MNIJEDINGOI bb, GINLNFBFJEB node, out double refY)
        {
            refY = 0.0;
            try
            {
                object slotObj = Refl.Get(node, "OJBOIAJENEP");
                if (slotObj == null) return false;
                GBEFAHLEGIO slot = (GBEFAHLEGIO)slotObj;
                SystemTransform t = null;
                switch (slot)
                {
                    case GBEFAHLEGIO.Target:
                        if (bb.Target != null) t = bb.Target.ALPAOOKFIEE;
                        break;
                    case GBEFAHLEGIO.TempObject:
                        if (bb.TempObject != null) t = bb.TempObject.ALPAOOKFIEE;
                        break;
                    case GBEFAHLEGIO.Self:
                    case GBEFAHLEGIO.EvadeTarget:
                        if (bb.Owner != null && bb.Owner.AHMPFHDGMKJ != null) t = bb.Owner.AHMPFHDGMKJ.ALPAOOKFIEE;
                        break;
                    case GBEFAHLEGIO.OrbitTarget:
                        if (bb.Target != null) t = bb.Target.ALPAOOKFIEE;
                        break;
                    case GBEFAHLEGIO.ImpulseDestination:
                        if (bb.ImpulseDestination != null) t = bb.ImpulseDestination.ALPAOOKFIEE;
                        break;
                    case GBEFAHLEGIO.Tether:
                        if (bb.TetherBody != null) t = bb.TetherBody.ALPAOOKFIEE;
                        break;
                    case GBEFAHLEGIO.CurrentPatrolPoint:
                        if (bb.PatrolPoints != null && bb.CurrentPatrolPointIndex >= 0 && bb.CurrentPatrolPointIndex < bb.PatrolPoints.Count)
                            t = bb.PatrolPoints[bb.CurrentPatrolPointIndex];
                        break;
                    default:
                        return false;
                }
                if (t == null) return false;
                refY = t.Position.y;
                return true;
            }
            catch { return false; }
        }

        // Juke gate (§8.1): only while Engaging/Firing, NOT
        // disengaging, NOT cloaked/cloaking/decloaking.
        internal static bool JukeGate(AgentShip ship, BehaviorState st, MNIJEDINGOI bb)
        {
            if (ship == null || st == null || bb == null) return false;
            if (st.parameters.jukeMax <= 0f) return false;
            if (IsDisengaging(bb)) return false;
            if (IsCloaked(ship)) return false;
            return IsEngaging(ship);
        }

        // v0.2.3 item 1 — keep-clear: friendlies (Federation) steer
        // clear of the player ship. Evidence (v0.2.1 log, 1,202
        // friendly SAMPLEs): friendlies sit at the player's height
        // (median |y-playY| 2 m, all < 100), so vertical separation
        // cannot save them, and no keep-clear rule exists in code — a
        // friendly's marker can sit on top of the player. If the
        // smoothed marker is within KeepClearMin of the player ship,
        // push it radially away to KeepClearMin. Marker-only (no
        // teleport); the ship steers around the player. Federation
        // only — enemies are supposed to close with the player.
        // Called on the main decision path and the retreat path, just
        // before the marker is assigned. Logging is throttled
        // (KEEPCLEAR, once per 10 s per ship) so a long close
        // approach does not spam the log.
        internal const double KeepClearMin = 500.0;

        internal static void ApplyKeepClear(AgentShip ship, BehaviorState st, MNIJEDINGOI bb)
        {
            if (ship == null || st == null || bb == null) return;
            if (!st.markerSmoothedValid) return;
            try
            {
                if (EnemyAIDiag.TeamOf(ship) != "Federation") return;
                if (bb.PlayerShip == null || bb.PlayerShip.ALPAOOKFIEE == null) return;
                Vector3d pp = bb.PlayerShip.ALPAOOKFIEE.Position;
                Vector3d d = st.markerSmoothed - pp;
                double dist = d.magnitude;
                if (dist >= KeepClearMin) return;
                Vector3d pushed;
                if (dist > 1.0)
                    pushed = pp + d * (KeepClearMin / dist);
                else
                    pushed = pp + new Vector3d(KeepClearMin, 0.0, 0.0);
                st.markerSmoothed = pushed;
                st.keepClearCount++;
                float now = Time.time;
                if (now - st.keepClearLastLog >= 10f)
                {
                    st.keepClearLastLog = now;
                    EnemyAIPlugin.Write("KEEPCLEAR name=" + st.name
                        + " dist=" + EnemyAIDiag.N((float)dist, "F0")
                        + " pushed=" + EnemyAIDiag.N((float)KeepClearMin, "F0")
                        + " count=" + st.keepClearCount);
                }
            }
            catch { }
        }

        // v0.2.2 - per-faction smoothing (Cleo: Federation and
        // Romulans fly smooth arcs; Klingons can be more erratic,
        // still within the sane turn/roll caps). The factor is the
        // per-decision-tick lerp toward a new juke/marker target:
        // smaller = slower, smoother arcs.
        // v0.2.4 - ONE motion transition (Cleo: smooth it over a second
        // or two; parent: the smoothing, the arcs, the rolls, and the
        // patterns read as one coherent motion system, not separate
        // effects firing on their own timing). A single per-ship time
        // constant, by agility class, drives the marker, the speed
        // share, and (through the smoothed marker) the bank. One factor,
        // dt-based so it is independent of the decision-tick rate:
        // f = 1 - exp(-dt/tau). Fighter 1.2 s, Medium 1.5 s, Capital
        // 1.8 s. (The old per-faction factors, 0.35-0.6 per 0.25 s tick,
        // tau 0.27-0.58 s, are gone — that fast a convergence is what
        // made every juke and maneuver start snap.)
        internal static float MotionTauFor(ShipClass cls)
        {
            AgilityClass ac = EnemyAIAgility.ClassFor(cls);
            if (ac == AgilityClass.Fighter) return 1.2f;
            if (ac == AgilityClass.Capital) return 1.8f;
            return 1.5f;
        }

        internal static float MotionFactor(BehaviorState st, float dt)
        {
            if (st == null) return 0.15f;
            if (dt < 0.02f) dt = 0.02f;
            if (dt > 1.0f) dt = 1.0f;
            float tau = MotionTauFor(st.shipClass);
            double f = 1.0 - System.Math.Exp(-(double)dt / (double)tau);
            if (f < 0.0) f = 0.0;
            if (f > 1.0) f = 1.0;
            return (float)f;
        }

        // v0.2.4 - the single marker transition. Moves markerSmoothed
        // toward the target by the motion factor. Snaps on first
        // placement (never glides from the world origin — the 0.2.2
        // bug). EVERY marker writer goes through here: the main path,
        // the retreat, the reposition, and the hide. A pattern change
        // carries the whole motion with it: the target changes, the
        // transition carries the marker (and through it the bank and
        // the nose) through the same blend — nothing restarts.
        internal static Vector3d MotionStep(BehaviorState st, Vector3d target, float now)
        {
            if (st == null) return target;
            if (!st.markerSmoothedValid)
            {
                st.markerSmoothed = target;
                st.markerSmoothedValid = true;
                st.markerLastTick = now;
                return st.markerSmoothed;
            }
            float dt = now - st.markerLastTick;
            float f = MotionFactor(st, dt);
            st.markerSmoothed = st.markerSmoothed + (target - st.markerSmoothed) * (double)f;
            st.markerLastTick = now;
            return st.markerSmoothed;
        }

        // v0.2.4 - orbit tilt (the big sweeping arc). When the running
        // pattern is an Orbit pattern, the marker's height follows the
        // ship's horizontal angle around its target: up on one side of
        // the orbit, down on the other, one full sine per orbit. The
        // orbit IS the arc — one continuous motion over the 30-70 s
        // orbit, not a separate bob. The angle is horizontal-only, so
        // climbing never changes it (no feedback loop). The height bias
        // is the arc's centre; the arc sweeps around it. Falls back to
        // 0 with no target or a non-Orbit pattern, and fades through
        // the transition when the pattern changes.
        internal static double OrbitArcY(AgentShip ship, BehaviorState st, MNIJEDINGOI bb)
        {
            if (ship == null || st == null || bb == null) return 0.0;
            string pattern = RunningPatternName(st);
            if (pattern == null || pattern.IndexOf("Orbit") < 0) return 0.0;
            Vector3d shipPos = Vector3d.zero;
            Vector3d targetPos = Vector3d.zero;
            try { shipPos = ship.ALPAOOKFIEE.Position; } catch { return 0.0; }
            try
            {
                if (bb.Target == null || bb.Target.ALPAOOKFIEE == null) return 0.0;
                targetPos = bb.Target.ALPAOOKFIEE.Position;
            }
            catch { return 0.0; }
            double dx = shipPos.x - targetPos.x;
            double dz = shipPos.z - targetPos.z;
            if (dx * dx + dz * dz < 1.0) return 0.0;
            double angle = System.Math.Atan2(dx, dz);
            AgilityClass ac = EnemyAIAgility.ClassFor(st.shipClass);
            double amp = 250.0;
            if (ac == AgilityClass.Fighter) amp = 200.0;
            else if (ac == AgilityClass.Capital) amp = 300.0;
            return amp * System.Math.Sin(angle);
        }

        // v0.2.2 - juke re-roll interval by faction. Federation and
        // Romulans hold a leg longer (gentler arcs); Klingons re-roll
        // more often (choppier).
        internal static float JukeIntervalFor(ShipClass cls, System.Random rnd)
        {
            if (cls == ShipClass.Federation || cls == ShipClass.RomulanDeridex
                || cls == ShipClass.RomulanScoutSniper || cls == ShipClass.RomulanScoutMineLayer
                || cls == ShipClass.RomulanMedium) return RandUniform(rnd, 4f, 6f);
            if (cls == ShipClass.KlingonD5 || cls == ShipClass.KlingonBird
                || cls == ShipClass.KlingonWarbird || cls == ShipClass.KlingonFlagship) return RandUniform(rnd, 2f, 4f);
            return RandUniform(rnd, 2f, 5f);
        }

        // A random offset in the plane perpendicular to DesiredFacing
        // (§8.1 step 3): random direction in the plane, magnitude
        // uniform in the type's band. Keeps the range to the target
        // roughly constant (no forward/backward component).
        internal static Vector3 RollJukeOffset(AgentShip ship, BehaviorState st, MNIJEDINGOI bb)
        {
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
            double angle = (st.random == null) ? 0.0 : st.random.NextDouble() * System.Math.PI * 2.0;
            float mag = RandUniform(st.random, st.parameters.jukeMin, st.parameters.jukeMax);
            float c = (float)System.Math.Cos(angle);
            float s = (float)System.Math.Sin(angle);
            Vector3 off = (right * c + up2 * s) * mag;
            // v0.2.2: guarantee a real vertical component (up/down,
            // not just sideways) so jukes move the ship off its plane.
            // If the random direction is mostly horizontal, add a
            // vertical kick of 30-60% of the magnitude.
            if (System.Math.Abs((double)off.y) < 0.3 * (double)mag)
            {
                float kick = RandUniform(st.random, 0.3f, 0.6f) * mag;
                if (st.random != null && st.random.NextDouble() < 0.5) kick = -kick;
                off.y += kick;
            }
            return off;
        }

        internal static void LogJuke(AgentShip ship, BehaviorState st)
        {
            Jukes++;
            float nextIn = 0f;
            try { nextIn = st.jukeNextRoll - Time.time; } catch { }
            EnemyAIPlugin.Write("JUKE name=" + st.name
                + " offset=(" + EnemyAIDiag.N(st.jukeOffset.x, "F0") + "," + EnemyAIDiag.N(st.jukeOffset.y, "F0") + "," + EnemyAIDiag.N(st.jukeOffset.z, "F0") + ")"
                + " nextRollIn=" + EnemyAIDiag.N(nextIn, "F1"));
        }

        // Running pattern name, mirroring the diag's RunningPattern
        // but from the behaviour state's selector (§15 STUCK).
        internal static string RunningPatternName(BehaviorState st)
        {
            try
            {
                if (st == null || st.selector == null || st.ship == null) return "?";
                object v = Refl.Get(st.selector, "DJKOECIDLBI");
                if (v == null) return "?";
                int idx = Convert.ToInt32(v);
                if (idx < 0) return "none";
                var list = st.ship.AttackPatterns;
                if (list == null || idx >= list.Count) return "idx" + idx;
                return list[idx].name;
            }
            catch { return "?"; }
        }

        // ---- 1 Hz backstop (§4.2, §3.2, §15) ----
        // Runs per ship at most once per second from the
        // BatchFixedUpdate postfix: retreat-roll re-evaluation,
        // registry pruning, STUCK detection.
        internal static void Backstop(AgentShip ship, BehaviorState st)
        {
            if (ship == null || st == null) return;
            float now = Time.time;
            if (now - st.lastBackstop < 1f) return;
            st.lastBackstop = now;
            MNIJEDINGOI bb = null;
            try { bb = ship.NMJIEDJOOCJ; } catch { }
            if (bb == null) return;
            // Retreat-roll backstop.
            EvaluateRetreatRoll(ship, st, bb);
            // Build 2: maneuver maintenance (ends an expired
            // maneuver, or one interrupted by a disengage/cloak).
            EnemyAIAgility.UpdateManeuver(ship, st, bb);
            // Build 2: LOS evaluation + hide evaluation (1 Hz, §20.3,
            // §20.5). LOS first: it sets the blocked state the hide
            // trigger reads for the pirate 50/50.
            EnemyAILOS.EvaluateLOS(ship, st, bb);
            EnemyAILOS.EvaluateHide(ship, st, bb);
            // Build 2: breakaway roll (§21.3) - on hasDisengageStarted
            // 0 -> 1, roll 1 in 2. The bits are the same flags the
            // diag's DISENGAGE line reads; this rides the 1 Hz
            // Backstop (same cadence as the diag sample loop).
            try
            {
                int started = EnemyAIDiag.ScratchFlag(bb, "hasDisengageStarted");
                int diseng = EnemyAIDiag.ScratchFlag(bb, "isDisengaging");
                int returning = EnemyAIDiag.ScratchFlag(bb, "isReturningFromDisengage");
                int bits = (started << 2) | (diseng << 1) | returning;
                if (st.prevDisengageBits >= 0)
                {
                    int prevStarted = (st.prevDisengageBits >> 2) & 1;
                    if (prevStarted == 0 && started != 0)
                    {
                        EnemyAIRolls.TryStartRoll(ship, st, "breakaway");
                    }
                }
                st.prevDisengageBits = bits;
            }
            catch { }
            // Registry prune: drop this ship if it is no longer
            // actively engaging on its counted target.
            try
            {
                if (st.registryTarget != null)
                {
                    bool engaging = IsEngaging(ship) && !IsCloaked(ship) && bb.Target == st.registryTarget;
                    if (!engaging)
                    {
                        HashSet<AgentShip> s;
                        if (Registry.TryGetValue(st.registryTarget, out s) && s != null) s.Remove(ship);
                        st.registryTarget = null;
                    }
                }
            }
            catch { }
            // STUCK: a pattern running > 3x its run cap (§15).
            try
            {
                string pattern = RunningPatternName(st);
                if (pattern == null || pattern == "?" || pattern == "none") return;
                float cap = st.parameters.runCap;
                // Ram has no _timeout; its run is bounded by its
                // 20 s approach timeout (§1.2).
                try
                {
                    if (st.ship != null && st.ship.AttackPatterns != null)
                    {
                        foreach (var p in st.ship.AttackPatterns)
                        {
                            if (p != null && p.name == pattern && p.GetType().Name == "Ram") { cap = 20f; break; }
                        }
                    }
                }
                catch { }
                if (cap <= 0f) return;
                if (pattern != st.lastPatternName)
                {
                    st.lastPatternName = pattern;
                    st.patternRunStart = now;
                    st.stuckLogged = false;
                }
                else if (!st.stuckLogged && st.patternRunStart >= 0f && (now - st.patternRunStart) > 3f * cap)
                {
                    st.stuckLogged = true;
                    StuckCount++;
                    EnemyAIPlugin.Write("STUCK name=" + st.name
                        + " pattern=" + pattern
                        + " runFor=" + EnemyAIDiag.N(now - st.patternRunStart, "F0")
                        + " cap=" + EnemyAIDiag.N(cap, "F0"));
                }
            }
            catch { }
        }

        // Heartbeat counter summary (§15, §20.10, agility §8.2).
        // Resets the counters. losBlocked / hides / agility are
        // counted live from the per-ship states at heartbeat time.
        internal static string HeartbeatCounters()
        {
            int losBlocked = 0;
            int hides = 0;
            int tuned = 0;
            int total = 0;
            try
            {
                foreach (BehaviorState state in States.Values)
                {
                    if (state == null) continue;
                    total++;
                    if (state.losBlocked) losBlocked++;
                    if (state.hiding) hides++;
                    if (state.agilityTuned) tuned++;
                }
            }
            catch { }
            string s = "behav="
                + " capRejects=" + CapRejects
                + " roleRejects=" + RoleRejects
                + " jukes=" + Jukes
                + " stuck=" + StuckCount
                + " retreatRolls=" + RetreatRolls
                + " retreats=" + Retreats
                + " rolls=" + Rolls
                + " maneuvers=" + Maneuvers
                + " losBlocked=" + losBlocked
                + " hides=" + hides
                + " losSuppressed=" + LosSuppressed
                + " agility=" + tuned + "/" + total;
            CapRejects = 0; RoleRejects = 0; Jukes = 0; StuckCount = 0;
            RetreatRolls = 0; Retreats = 0; Rolls = 0;
            Maneuvers = 0; LosSuppressed = 0;
            return s;
        }
    }

    // Custom attack selector (§1.2). Derives from EPMNKCFGGAG so it
    // inherits the running-child index DJKOECIDLBI and the tick
    // machinery; the index keeps mapping onto AttackPatterns[idx]
    // so the diag's PATTERN lines keep working. The selection runs
    // only when the selector is ticked, which is exactly at
    // re-selection time (after a pattern ends, or on first
    // selection): weighted-random among cooldown-eligible patterns;
    // if none is eligible, the soonest-expiring one; a pattern that
    // just ended gets a cooldown in its type's band. When the gate
    // is closed it behaves exactly like the stock selector.
    internal sealed class WeightedSelector : EPMNKCFGGAG
    {
        internal BehaviorState state;
        internal GGCBOJKCOMJ[] children;
        private int runningIndex = -1;
        private static FieldInfo s_runningIndexField;

        internal WeightedSelector(GGCBOJKCOMJ[] kids, BehaviorState st)
            : base(kids)
        {
            children = kids;
            state = st;
            if (s_runningIndexField == null)
            {
                try { s_runningIndexField = AccessTools.Field(typeof(EPMNKCFGGAG), "DJKOECIDLBI"); }
                catch { s_runningIndexField = null; }
            }
        }

        // Keep the base's running-child index in sync so the diag
        // reads the picked pattern (RunningPattern maps the index
        // onto AttackPatterns[idx].name).
        internal void SetRunningIndex(int idx)
        {
            runningIndex = idx;
            try { if (s_runningIndexField != null) s_runningIndexField.SetValue(this, idx); }
            catch { }
        }

        protected override LECHLIEBBEM IKLNPCHBLCA(MNIJEDINGOI bb, LECHLIEBBEM status)
        {
            if (state == null || !EnemyAIBehavior.GateOpen())
                return base.IKLNPCHBLCA(bb, status);
            try
            {
                // A child finished with Success: record its
                // cooldown, reset, return Success (mirror base).
                if (status == LECHLIEBBEM.Success)
                {
                    int finished = runningIndex;
                    if (finished >= 0 && finished < children.Length) RecordCooldown(finished);
                    SetRunningIndex(-1);
                    return LECHLIEBBEM.Success;
                }
                // A child finished with Fail (or another non-NONE
                // status): record its cooldown, reset, re-select.
                if (status != LECHLIEBBEM.NONE)
                {
                    int finished = runningIndex;
                    if (finished >= 0 && finished < children.Length) RecordCooldown(finished);
                    SetRunningIndex(-1);
                }
                // Defensive resume: if a child is still running and
                // the tree re-ticks the selector, resume it. (The
                // stock tree normally resumes the running child via
                // the stack, so this path is not normally taken.)
                if (runningIndex >= 0 && runningIndex < children.Length)
                {
                    var child = children[runningIndex];
                    if (child != null)
                    {
                        LECHLIEBBEM r = child.ProcessUpdate(bb, LECHLIEBBEM.NONE, false);
                        if (r == LECHLIEBBEM.Running) return LECHLIEBBEM.Running;
                        RecordCooldown(runningIndex);
                        SetRunningIndex(-1);
                        if (r == LECHLIEBBEM.Success) return LECHLIEBBEM.Success;
                    }
                    else SetRunningIndex(-1);
                }
                // Re-select.
                return SelectAndTick(bb);
            }
            catch (Exception e)
            {
                EnemyAIPlugin.Write("SELECTOR error: " + e.Message);
                try { return base.IKLNPCHBLCA(bb, status); }
                catch { return LECHLIEBBEM.Fail; }
            }
        }

        internal LECHLIEBBEM SelectAndTick(MNIJEDINGOI bb)
        {
            var tried = new HashSet<int>();
            while (tried.Count < children.Length)
            {
                int pick = PickNext(tried);
                if (pick < 0) break;
                tried.Add(pick);
                if (children[pick] == null) continue;
                SetRunningIndex(pick);
                LECHLIEBBEM r = children[pick].ProcessUpdate(bb, LECHLIEBBEM.NONE, false);
                if (r == LECHLIEBBEM.Running) return LECHLIEBBEM.Running;
                RecordCooldown(pick);
                SetRunningIndex(-1);
                if (r == LECHLIEBBEM.Success) return LECHLIEBBEM.Success;
                // Fail: try another eligible child.
            }
            SetRunningIndex(-1);
            return LECHLIEBBEM.Fail;
        }

        internal int PickNext(HashSet<int> exclude)
        {
            if (children == null || children.Length == 0 || state == null) return -1;
            float now = Time.time;
            var eligible = new List<int>();
            float soonest = float.MaxValue;
            int soonestIdx = -1;
            for (int i = 0; i < children.Length; i++)
            {
                if (exclude != null && exclude.Contains(i)) continue;
                if (children[i] == null) continue;
                float until = CooldownUntil(i);
                if (until <= now) eligible.Add(i);
                if (until < soonest) { soonest = until; soonestIdx = i; }
            }
            if (eligible.Count == 0) return soonestIdx;
            float total = 0f;
            foreach (int i in eligible) total += Weight(i);
            if (total <= 0f) return eligible[0];
            double roll = (state.random == null) ? 0.0 : state.random.NextDouble() * total;
            float acc = 0f;
            foreach (int i in eligible)
            {
                acc += Weight(i);
                if (roll <= acc) return i;
            }
            return eligible[eligible.Count - 1];
        }

        internal float Weight(int idx)
        {
            if (state == null || state.weights == null || idx < 0 || idx >= state.weights.Length) return 1f;
            return state.weights[idx];
        }

        internal float CooldownUntil(int idx)
        {
            if (state == null || state.patternCooldownUntil == null) return 0f;
            string key = PatternKey(idx);
            float v;
            return state.patternCooldownUntil.TryGetValue(key, out v) ? v : 0f;
        }

        internal string PatternKey(int idx)
        {
            if (state != null && state.patternNames != null && idx >= 0 && idx < state.patternNames.Length && state.patternNames[idx] != null)
                return state.patternNames[idx];
            return "idx" + idx;
        }

        // A pattern that just ended a run gets a cooldown in its
        // type's band (§1.4). Borg: 0 (no cooldown). D'deridex
        // DecloakDriveBy: 10 s fixed.
        internal void RecordCooldown(int idx)
        {
            if (state == null) return;
            if (state.shipClass == ShipClass.Borg) return;
            float cd;
            string clsName = "";
            try
            {
                if (state.ship != null && state.ship.AttackPatterns != null && idx >= 0 && idx < state.ship.AttackPatterns.Count && state.ship.AttackPatterns[idx] != null)
                    clsName = state.ship.AttackPatterns[idx].GetType().Name;
            }
            catch { }
            if (state.shipClass == ShipClass.RomulanDeridex && clsName == "DecloakDriveBy")
                cd = 10f;
            else
                cd = EnemyAIBehavior.RandUniform(state.random, state.parameters.cooldownMin, state.parameters.cooldownMax);
            if (state.patternCooldownUntil == null) state.patternCooldownUntil = new Dictionary<string, float>();
            state.patternCooldownUntil[PatternKey(idx)] = Time.time + cd;
        }
    }

    // ---- Harmony patches (behaviour) ----

    [HarmonyPatch(typeof(AgentShip), "JFBMOICFCEL")]
    internal static class Patch_BehaviorSpawnPrefix
    {
        // Prefix: freighter skip, gate, classify, clone + assign,
        // threshold override, height bias + juke seed, BehaviorState.
        // Runs BEFORE the tree build, so the clones land before
        // ODPJCPMEHGP rebuilds the trees (§12.2).
        static void Prefix(AgentShip __instance)
        {
            // A ship is spawning: a mission is running and Photon is up, so
            // the room gate may be read. It used to be armed only by the
            // diag's POSTFIX on this same method, after this prefix: the
            // first AI ship of a session was set up with the gate still
            // closed and never got the 3D behaviour.
            EnemyAIRoomGate.Arm();
            try { EnemyAIBehavior.SetupSpawn(__instance); }
            catch (Exception e) { EnemyAIPlugin.Write("BEHAVIOR error: " + e.Message); }
        }
    }

    [HarmonyPatch(typeof(AgentShip), "JFBMOICFCEL")]
    internal static class Patch_BehaviorSpawnPostfix
    {
        // Postfix: DisableDisengage() for Klingons only, AFTER the
        // base call rebuilt the trees (Reset() wipes the flag if it
        // is set in the prefix, §5.2). Gate closed: skip the call.
        static void Postfix(AgentShip __instance)
        {
            try
            {
                if (__instance == null) return;
                BehaviorState st = EnemyAIBehavior.GetState(__instance);
                if (st == null) return;
                if (!EnemyAIBehavior.GateOpen()) return;
                if (st.parameters.suppressDisengage)
                {
                    try { __instance.DisableDisengage(); } catch { }
                }
            }
            catch (Exception e) { EnemyAIPlugin.Write("BEHAVIOR error: " + e.Message); }
        }
    }

    [HarmonyPatch(typeof(AgentShip), "OnDisable")]
    internal static class Patch_BehaviorDespawn
    {
        // Prune: drop the ship from the attacker registry. The
        // BehaviorState itself is KEPT so a pooled respawn re-tunes
        // its clones in place (§12.3); per-spawn fields reset in the
        // JFBMOICFCEL prefix. Gate-independent.
        static void Postfix(AgentShip __instance)
        {
            try
            {
                if (__instance == null) return;
                EnemyAIBehavior.RegistryRemove(__instance);
            }
            catch (Exception e) { EnemyAIPlugin.Write("BEHAVIOR error: " + e.Message); }
        }
    }

    [HarmonyPatch(typeof(AgentShip), "MLJDADGCJPH")]
    internal static class Patch_BehaviorAttackSelector
    {
        // Replace the stock attack Selector with the custom
        // weighted-random selector (§1.2). Unknown ships keep the
        // stock selector (gate + cap only). The diag's cache is
        // updated here too, so it points at the custom selector
        // regardless of postfix order.
        static void Postfix(AgentShip __instance, ref GGCBOJKCOMJ __result)
        {
            try
            {
                if (__instance == null || __result == null) return;
                if (!EnemyAIBehavior.GateOpen()) return;
                BehaviorState st = EnemyAIBehavior.GetState(__instance);
                if (st == null) return;
                if (st.shipClass == ShipClass.Unknown) return;
                var stock = __result as EPMNKCFGGAG;
                if (stock == null) return;
                object arrObj = Refl.Get(stock, "JEGNDMPCDEG");
                var kids = arrObj as GGCBOJKCOMJ[];
                if (kids == null || kids.Length == 0) return;
                var custom = new WeightedSelector(kids, st);
                __result = custom;
                st.selector = custom;
                EnemyAIDiag.KnownSelectors[__instance] = custom;
                var dst = EnemyAIDiag.GetState(__instance);
                if (dst != null && dst.AttackSelector == null)
                {
                    dst.AttackSelector = custom;
                    EnemyAIDiag.LogSelectorCapture(dst, "behavior-postfix");
                }
            }
            catch (Exception e) { EnemyAIPlugin.Write("SELECTOR error: " + e.Message); }
        }
    }

    [HarmonyPatch(typeof(KHPMPDKIJPG), "IKLNPCHBLCA")]
    internal static class Patch_BehaviorTarget
    {
        // Target-selection node: retreat-roll evaluation (§4.2) then
        // the candidate walk - role, stickiness, cap (§3.3, §9).
        // __args[0] is the blackboard, taken by position.
        static void Postfix(MNIJEDINGOI __0, KHPMPDKIJPG __instance)
        {
            long __prof = global::Flight3D.RollPatch.Prof.Start();
            try { Run(__0, __instance); }
            finally { global::Flight3D.RollPatch.Prof.Stop("enemy AI: target", __prof); }
        }

        private static void Run(MNIJEDINGOI __0, KHPMPDKIJPG __instance)
        {
            try
            {
                var bb = __0; // the blackboard, by position: no argument array built per call
                if (bb == null) return;
                var ship = bb.Owner as AgentShip;
                if (ship == null) return;
                BehaviorState st = EnemyAIBehavior.GetState(ship);
                if (st == null) return;
                if (!EnemyAIBehavior.GateOpen()) return;
                // Retreat roll first (per main-tree tick).
                EnemyAIBehavior.EvaluateRetreatRoll(ship, st, bb);
                // Convoy-guard node: the stock node sets targets on
                // the convoy guards; leave the stock pick.
                bool convoy = false;
                try
                {
                    object v = Refl.Get(__instance, "ONPFHLNBKOB");
                    if (v != null) convoy = Convert.ToBoolean(v);
                }
                catch { }
                if (convoy) return;
                // Candidate walk; updates the registry on the final target.
                HOLJLCLENCA finalTarget = EnemyAIBehavior.WalkTargets(ship, st, bb);
                bool engaging = EnemyAIBehavior.IsEngaging(ship) && !EnemyAIBehavior.IsCloaked(ship);
                EnemyAIBehavior.RegistrySet(ship, st, finalTarget, engaging);
            }
            catch (Exception e) { EnemyAIPlugin.Write("TARGET error: " + e.Message); }
        }
    }

    [HarmonyPatch(typeof(GINLNFBFJEB), "IKLNPCHBLCA")]
    internal static class Patch_BehaviorNav
    {
        // Nav-marker placement: height band (§2) + juke offset (§8).
        // v0.2.2: the node re-places the marker fresh every tick, but
        // the ship steers to a SMOOTHED marker (lookahead), not the raw
        // destination. DECISIONS (juke re-roll, maneuver selection,
        // height re-roll, lookahead update) run at most every 0.25 s
        // (Cleo: no per-frame pathing); the cheap per-call work
        // (applying the already-computed smoothed marker) runs every
        // nav tick. The BT node itself evaluates on the tree tick
        // (~0.3-0.5 s), so the effective decision cadence is ~2-4 Hz.
        static void Postfix(MNIJEDINGOI __0, GINLNFBFJEB __instance, LECHLIEBBEM __result)
        {
            long __prof = global::Flight3D.RollPatch.Prof.Start();
            try { Run(__0, __instance, __result); }
            finally { global::Flight3D.RollPatch.Prof.Stop("enemy AI: nav", __prof); }
        }

        private static void Run(MNIJEDINGOI __0, GINLNFBFJEB __instance, LECHLIEBBEM __result)
        {
            try
            {
                var bb = __0; // the blackboard, by position: no argument array built per call
                if (bb == null) return;
                var ship = bb.Owner as AgentShip;
                if (ship == null) return;
                BehaviorState st = EnemyAIBehavior.GetState(ship);
                if (st == null) return;
                if (!EnemyAIBehavior.GateOpen()) return;
                // The node placed nothing (unresolvable slot):
                // leave the marker alone.
                if (__result == LECHLIEBBEM.Fail) return;
                if (bb.NavMarker == null || bb.NavMarker.ALPAOOKFIEE == null) return;
                float now = Time.time;
                // v0.2.2: ship velocity (position deltas across nav
                // ticks) for the lookahead feed-forward, and the nose
                // angle to DesiredFacing for the speed/turn tradeoff.
                // Both are stored on the state for the MHHGGHHKMKN
                // postfix to read. Guarded against floating-origin
                // jumps (a >500 m step in one tick is not velocity).
                try
                {
                    Vector3d pos = ship.ALPAOOKFIEE.Position;
                    if (st.prevShipPosTime > 0f && now > st.prevShipPosTime)
                    {
                        float dt = now - st.prevShipPosTime;
                        if (dt > 0.001f && dt < 2f)
                        {
                            Vector3d d = pos - st.prevShipPos;
                            if (d.magnitude < 500.0)
                                st.shipVel = new Vector3((float)(d.x / dt), (float)(d.y / dt), (float)(d.z / dt));
                        }
                    }
                    st.prevShipPos = pos; st.prevShipPosTime = now;
                    Vector3 fwd = Vector3.zero;
                    Vector3 desired = Vector3.zero;
                    try { fwd = ship.transform.forward; } catch { }
                    try { desired = bb.DesiredFacing; } catch { }
                    if (fwd.sqrMagnitude > 0.01f && desired.sqrMagnitude > 0.01f)
                        st.noseAngleDeg = Vector3.Angle(fwd, desired);
                }
                catch { }
                // Build 2: maneuver maintenance (ends an expired
                // maneuver, or one interrupted by a disengage/cloak).
                EnemyAIAgility.UpdateManeuver(ship, st, bb);
                // Disengaging (v0.2.2): 3D retreat. The retreat
                // marker's height is the disengage clone's
                // _disengageHeight; the attack height bias is NOT
                // applied. Instead a per-retreat randomized 3D offset
                // (up/down, sideways, away) is added to the placed
                // marker, chosen once per retreat, so the ship breaks
                // the plane while running.
                if (EnemyAIBehavior.IsDisengaging(bb))
                {
                    if (!st.retreatOffsetValid)
                    {
                        Vector3d shipPos = Vector3d.zero;
                        Vector3d targetPos = Vector3d.zero;
                        bool haveTarget = false;
                        try { shipPos = ship.ALPAOOKFIEE.Position; } catch { }
                        try
                        {
                            if (bb.Target != null && bb.Target.ALPAOOKFIEE != null)
                            { targetPos = bb.Target.ALPAOOKFIEE.Position; haveTarget = true; }
                        }
                        catch { }
                        Vector3 away = Vector3.forward;
                        if (haveTarget)
                        {
                            Vector3d a = shipPos - targetPos;
                            if (a.magnitude > 1.0)
                            {
                                away = new Vector3((float)a.x, 0f, (float)a.z);
                                if (away.sqrMagnitude < 0.01f) away = new Vector3((float)a.x, (float)a.y, (float)a.z);
                                away.Normalize();
                            }
                        }
                        Vector3 lateral = Vector3.Cross(away, Vector3.up);
                        if (lateral.sqrMagnitude < 0.01f) lateral = Vector3.right;
                        lateral.Normalize();
                        float v = EnemyAIBehavior.RandUniform(st.random, 2000f, 4000f);
                        if (st.random != null && st.random.NextDouble() < 0.5) v = -v;
                        float lat = EnemyAIBehavior.RandUniform(st.random, 2000f, 4000f);
                        if (st.random != null && st.random.NextDouble() < 0.5) lat = -lat;
                        float fwd = EnemyAIBehavior.RandUniform(st.random, 0f, 2000f);
                        st.retreatOffset = new Vector3d(
                            lateral.x * lat + away.x * fwd, v, lateral.z * lat + away.z * fwd);
                        st.retreatOffsetValid = true;
                        string dirWord = (v >= 0f ? "up" : "down") + "/" + (lat >= 0f ? "right" : "left");
                        EnemyAIPlugin.Write("RETREAT name=" + st.name + " dir=" + dirWord
                            + " vert=" + EnemyAIDiag.N(v, "F0") + " lat=" + EnemyAIDiag.N(lat, "F0")
                            + " fwd=" + EnemyAIDiag.N(fwd, "F0"));
                    }
                    var markerR = bb.NavMarker.ALPAOOKFIEE;
                    Vector3d placedR = markerR.Position;
                    Vector3d destR = new Vector3d(placedR.x + st.retreatOffset.x,
                        placedR.y + st.retreatOffset.y, placedR.z + st.retreatOffset.z);
                    // v0.2.4: the retreat glides through the same
                    // motion transition (it was already smoothed; now
                    // it uses the one factor, so a retreat is a big
                    // smooth arc, not a snap).
                    EnemyAIBehavior.MotionStep(st, destR, now);
                    // v0.2.3 item 1 — keep-clear (friendlies vs player).
                    EnemyAIBehavior.ApplyKeepClear(ship, st, bb);
                    markerR.MKAFGCKHIMA(st.markerSmoothed, markerR.Rotation);
                    try { SimulationSpace.SystemTransformMoved(markerR); } catch { }
                    return;
                }
                // Not disengaging: clear the per-retreat offset so the
                // next retreat picks a fresh direction.
                st.retreatOffsetValid = false;
                if (st.shipClass == ShipClass.Unknown || st.shipClass == ShipClass.Borg) return;
                double refY;
                if (!EnemyAIBehavior.TryResolveReferenceY(bb, __instance, out refY)) return;
                var marker = bb.NavMarker.ALPAOOKFIEE;
                Vector3d placed = marker.Position;
                double assetHeight = placed.y - refY;
                // HIDE (§20.5, highest priority): override the marker
                // to the hiding point, entirely (no height bias, no
                // juke - the point is the destination).
                if (st.hiding)
                {
                    // v0.2.4: the hide glides through the same motion
                    // transition instead of teleporting the marker.
                    EnemyAIBehavior.MotionStep(st, st.hidePoint, now);
                    marker.MKAFGCKHIMA(st.markerSmoothed, marker.Rotation);
                    try { SimulationSpace.SystemTransformMoved(marker); } catch { }
                    return;
                }
                // REPOSITION (§20.4): the verified-clear destination,
                // with the height bias on top (replaces the juke and
                // pauses any maneuver - the maneuver resumes if time
                // remains when the reposition ends).
                if (st.losRepositionActive)
                {
                    Vector3d dest = st.losRepositionTarget;
                    Vector3d repoPos = new Vector3d(dest.x, dest.y + st.heightBias, dest.z);
                    // v0.2.4: the reposition glides through the same
                    // motion transition instead of teleporting the
                    // marker up to 5 km in one tick (the 0.2.3 flight's
                    // biggest snap). The reposition stays active, so
                    // the marker keeps converging while it lasts, and
                    // glides back when it ends. LOS code unchanged.
                    EnemyAIBehavior.MotionStep(st, repoPos, now);
                    marker.MKAFGCKHIMA(st.markerSmoothed, marker.Rotation);
                    try { SimulationSpace.SystemTransformMoved(marker); } catch { }
                    return;
                }
                // Decision throttle (0.25 s): on a non-decision tick,
                // just re-apply the already-computed smoothed marker.
                bool doDecision = (now - st.lastNavDecision >= 0.25f) || !st.markerSmoothedValid;
                if (!doDecision)
                {
                    marker.MKAFGCKHIMA(st.markerSmoothed, marker.Rotation);
                    try { SimulationSpace.SystemTransformMoved(marker); } catch { }
                    return;
                }
                st.lastNavDecision = now;
                // Height band (v0.2.2): re-roll the bias across its
                // FULL range every 20-30 s, so the ship climbs/dives
                // across the band instead of sitting at one height.
                // The marker smoothing makes the transition gradual.
                if (now >= st.heightNextRoll)
                {
                    st.heightBias = EnemyAIBehavior.RandUniform(st.random,
                        st.parameters.heightMin, st.parameters.heightMax);
                    st.heightNextRoll = now + EnemyAIBehavior.RandUniform(st.random, 20f, 30f);
                    EnemyAIPlugin.Write("HEIGHT name=" + st.name
                        + " bias=" + EnemyAIDiag.N(st.heightBias, "F0")
                        + " band=[" + EnemyAIDiag.N(st.parameters.heightMin, "F0")
                        + "," + EnemyAIDiag.N(st.parameters.heightMax, "F0") + "]");
                }
                // MANEUVER (agility §4.1): the maneuver's marker,
                // with the height bias on top (replaces the juke).
                Vector3d dest2 = Vector3d.zero;
                Vector3d manPos = Vector3d.zero;
                if (EnemyAIAgility.ManeuverMarker(ship, st, bb, placed, out manPos))
                {
                    dest2 = new Vector3d(manPos.x, manPos.y + st.heightBias, manPos.z);
                }
                else
                {
                    // v0.2.4: the height bias is the orbit arc's centre
                    // (see OrbitArcY); the arc sweeps around it.
                    double newY = refY + assetHeight + st.heightBias
                        + EnemyAIBehavior.OrbitArcY(ship, st, bb);
                    // Juke: the re-rolled offset is the TARGET, applied
                    // directly — the single motion transition smooths
                    // the result (v0.2.4: the separate fj lerp is gone;
                    // it cascaded with the marker lerp, two filters
                    // fighting, so a re-roll produced two timings).
                    Vector3 juke = Vector3.zero;
                    if (EnemyAIBehavior.JukeGate(ship, st, bb))
                    {
                        if (now >= st.jukeNextRoll)
                        {
                            // A re-roll is also the maneuver trigger
                            // (1 in 3, agility §4.1) and the juke-roll
                            // trigger (1 in 4, §21.3). A maneuver
                            // replaces the plain juke for its duration;
                            // its marker applies from the next nav tick.
                            if (!EnemyAIAgility.TryStartManeuver(ship, st, bb))
                            {
                                st.jukeOffset = EnemyAIBehavior.RollJukeOffset(ship, st, bb);
                                st.jukeNextRoll = now + EnemyAIBehavior.JukeIntervalFor(st.shipClass, st.random);
                                EnemyAIBehavior.LogJuke(ship, st);
                                EnemyAIRolls.TryStartRoll(ship, st, "juke");
                            }
                            else
                            {
                                st.jukeOffset = Vector3.zero;
                            }
                        }
                        juke = st.jukeOffset;
                    }
                    dest2 = new Vector3d(placed.x + juke.x, newY + juke.y, placed.z + juke.z);
                }
                // Lookahead (v0.2.2, Cleo: think a couple points
                // ahead): the marker the ship steers to is a point on
                // the path toward the destination, blended 25% toward
                // where the ship is already heading (position +
                // velocity x 1.5 s), and smoothed toward that target
                // through the one motion transition (v0.2.4). The
                // smoothed marker converges to the destination when it
                // stops moving, so pattern arrival still works.
                Vector3d shipPosL = Vector3d.zero;
                try { shipPosL = ship.ALPAOOKFIEE.Position; } catch { }
                Vector3d lookPoint = new Vector3d(
                    shipPosL.x + st.shipVel.x * 1.5,
                    shipPosL.y + st.shipVel.y * 1.5,
                    shipPosL.z + st.shipVel.z * 1.5);
                Vector3d targetPoint = dest2 + (lookPoint - dest2) * 0.25;
                EnemyAIBehavior.MotionStep(st, targetPoint, now);
                // v0.2.3 item 1 — keep-clear (friendlies vs player).
                EnemyAIBehavior.ApplyKeepClear(ship, st, bb);
                marker.MKAFGCKHIMA(st.markerSmoothed, marker.Rotation);
                try { SimulationSpace.SystemTransformMoved(marker); } catch { }
            }
            catch (Exception e) { EnemyAIPlugin.Write("NAV error: " + e.Message); }
        }
    }

    [HarmonyPatch(typeof(AgentShip), "BatchFixedUpdate")]
    internal static class Patch_BehaviorBackstop
    {
        // 1 Hz per-ship backstop (§4.2, §3.2, §15): retreat-roll
        // re-evaluation, registry pruning, STUCK detection.
        static void Postfix(AgentShip __instance)
        {
            try
            {
                if (__instance == null) return;
                BehaviorState st = EnemyAIBehavior.GetState(__instance);
                if (st == null) return;
                if (!EnemyAIBehavior.GateOpen()) return;
                long __prof = global::Flight3D.RollPatch.Prof.Start();
                EnemyAIBehavior.Backstop(__instance, st);
                global::Flight3D.RollPatch.Prof.Stop("enemy AI: backstop", __prof);
            }
            catch (Exception e) { EnemyAIPlugin.Write("BACKSTOP error: " + e.Message); }
        }
    }
}
