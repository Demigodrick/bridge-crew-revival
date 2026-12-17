// EnemyAIDiag - was EnemyAI.dll v0.2.6 (rocky.stbc.enemyai).
// Enemy AI diagnostics: logging-only samples of pitch/roll/height, nav placement, pattern captures.
// Gated by the F3D toggle (Flight3D.Enabled). Toggle off = vanilla, except the hotkey + ROLL rows (section 9).
// Merged into StbcRevival.dll (Revival 0.8.5); namespace and file name unchanged.
// EnemyAIDiag - Phase 0 live diagnostics (LOGGING ONLY).
//
// What this measures, and why (30% plan, 24 Nov 2026):
//   - World A: does an enemy ship's pitch leave 0 while it chases
//     a 3D nav marker? (sample: pitch/roll/y vs nav marker height)
//   - Height baseline: what heights do the stock trees actually pass
//     to SetNavRelativeToSlot? (nav placement record + sample navH)
//   - Pattern baseline: which attack pattern runs, how often does
//     the stock selector switch? (running-pattern read + transitions)
//   - Attacker baseline: how many ships sit on each target right
//     now? (attacker registry, fed by the target-selection node)
//   - Disengage baseline: thresholds, end reasons, cloak-variant
//     timing (asset values at spawn + Scratch-flag transitions)
//   - Asset answers: per-ship DisengagePattern values + instance
//     IDs (do ships share one asset?), Strafe/Orbit height fields,
//     cloak component presence.
//
// Every patch below is a Harmony POSTFIX that only reads state and
// writes log lines. Nothing here mutates game state, swaps targets,
// or changes a pattern, a speed, or a shield value. The behavior
// code comes later, after this flight's data makes the design sure.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using AI;
using HarmonyLib;
using Sector;
using UnityEngine;

namespace EnemyAI
{
    internal static class EnemyAIDiag
    {
        // Per-ship diag state, keyed by the ship. Ships are pooled:
        // register on OnBodyEnabled (JFBMOICFCEL), unregister on
        // OnDisable. A re-spawned ship gets a fresh state.
        internal sealed class ShipState
        {
            public AgentShip Ship;
            public string Name;
            public string Team;
            public EPMNKCFGGAG AttackSelector;
            public float SpawnTime;
            public float LastSampleTime = -10f;
            public HOLJLCLENCA LastTarget;
            public string LastPatternName = "?";
            public string LastStatus = "?";
            public int LastDisengageBits = -1;
            public float LastNavHeight;
            public string LastNavSlot = "?";
            public float LastNavDist;
            public bool SawNonzeroHeight;
            public bool SelectorLogged;
        }

        // Attack Selector cache, keyed by ship. The attack subtree
        // is built (MLJDADGCJPH) BEFORE the spawn hook registers the
        // ship - flight 1 proved it: the capture postfix ran with no
        // state yet, so the capture was dropped and pattern stayed
        // "?" for the whole flight. The postfix now caches the
        // selector here; the spawn hook and the sample loop pick it
        // up from the cache. The cache persists across pooling: the
        // tree is rebuilt on every spawn (AgentShip.ODPJCPMEHGP),
        // so the postfix refreshes the entry; a pooled ship keeps
        // its cached selector until then. Never cleared on despawn.
        internal static readonly Dictionary<AgentShip, EPMNKCFGGAG> KnownSelectors =
            new Dictionary<AgentShip, EPMNKCFGGAG>();

        // Log a selector capture exactly once per ship-state, so
        // the next flight proves the lazy capture works and shows
        // which path delivered it (postfix / spawn-cache /
        // sample-lazy). Guarded by SelectorLogged + DiagActive.
        internal static void LogSelectorCapture(ShipState st, string source)
        {
            try
            {
                if (st == null || st.SelectorLogged) return;
                st.SelectorLogged = true;
                if (!EnemyAIPlugin.DiagActive()) return;
                int n = -1;
                try { if (st.Ship != null && st.Ship.AttackPatterns != null) n = st.Ship.AttackPatterns.Count; } catch { n = -1; }
                EnemyAIPlugin.Write("PATTERNCAP name=" + st.Name + " source=" + source
                    + " patterns=" + n + " selector=" + (st.AttackSelector == null ? "null" : "ok"));
            }
            catch { }
        }

        internal static readonly Dictionary<AgentShip, ShipState> Ships =
            new Dictionary<AgentShip, ShipState>();

        // Who is attacking what, right now. Maintained by the
        // target-selection postfix + the despawn hook. Counts are
        // read by the 1 Hz sample (attackersOnTarget).
        internal static readonly Dictionary<HOLJLCLENCA, HashSet<AgentShip>> Attackers =
            new Dictionary<HOLJLCLENCA, HashSet<AgentShip>>();

        internal static float LastHeartbeat = -60f;

        // ---- small helpers ----

        internal static string N(float v, string fmt)
        {
            if (float.IsNaN(v) || float.IsInfinity(v)) return "?";
            return v.ToString(fmt, CultureInfo.InvariantCulture);
        }

        internal static string N(double v, string fmt)
        {
            if (double.IsNaN(v) || double.IsInfinity(v)) return "?";
            return v.ToString(fmt, CultureInfo.InvariantCulture);
        }

        internal static float NormAngle(float a)
        {
            while (a > 180f) a -= 360f;
            while (a < -180f) a += 360f;
            return a;
        }

        private static readonly Dictionary<int, string> s_names = new Dictionary<int, string>();

        internal static string ShipName(HOLJLCLENCA t)
        {
            if (t == null) return "null";
            try
            {
                var c = t as Component;
                if (c != null && c.gameObject != null)
                {
                    // Kept per object: reading a Unity object's name makes a new string each time, and the
                    // target walk asks for every candidate's on every decision tick (25 KB of garbage a frame
                    // in a 57-ship battle, 17 Dec 2026). A ship's name does not change while it lives.
                    int id = c.GetInstanceID();
                    string kept;
                    if (s_names.TryGetValue(id, out kept)) return kept;
                    if (s_names.Count > 4000) s_names.Clear();
                    kept = c.gameObject.name;
                    s_names[id] = kept;
                    return kept;
                }
            }
            catch { }
            try { return t.ToString(); } catch { return "?"; }
        }

        internal static string TeamOf(AgentShip ship)
        {
            try
            {
                var ti = ship.GetTargetInfo();
                if (ti == null) return "?";
                return ti.DGGJOECIFAF.ToString();
            }
            catch { return "?"; }
        }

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

        internal static int ScratchFlag(MNIJEDINGOI bb, string key)
        {
            try
            {
                if (bb == null || bb.Scratch == null) return 0;
                int v;
                return bb.Scratch.TryGetValue(key, out v) ? v : 0;
            }
            catch { return 0; }
        }

        // Running attack pattern, via the captured attack Selector.
        // Selector children are built in AttackPatterns order, so the
        // running-child index IS the AttackPatterns index.
        internal static string RunningPattern(ShipState st)
        {
            try
            {
                if (st.AttackSelector == null) return "?";
                object v = Refl.Get(st.AttackSelector, "DJKOECIDLBI");
                if (v == null) return "?";
                int idx = Convert.ToInt32(v);
                if (idx < 0) return "none";
                var list = st.Ship.AttackPatterns;
                if (list == null || idx >= list.Count) return "idx" + idx;
                return list[idx].name;
            }
            catch { return "?"; }
        }

        internal static string CloakState(AgentShip ship)
        {
            try
            {
                object comp = Refl.Get(ship, "DGPAOEAFNBM");
                if (comp == null) return "none";
                // Phase 1 fix (flight 1: cloak=? everywhere):
                // IsCloakingComplete is a METHOD on ShipFX
                // (ShipFX.cs:3043, public bool), not a property or
                // field, so GetPropOrField could never read it.
                // Invoke it as a method; fall back to the
                // property/field read for robustness.
                object done = Refl.Invoke(comp, "IsCloakingComplete");
                if (done == null) done = Refl.GetPropOrField(comp, "IsCloakingComplete");
                if (done == null) return "?";
                return Convert.ToBoolean(done) ? "done" : "cloaking";
            }
            catch { return "?"; }
        }

        internal static int AttackerCount(HOLJLCLENCA target)
        {
            if (target == null) return 0;
            try
            {
                HashSet<AgentShip> set;
                return Attackers.TryGetValue(target, out set) ? set.Count : 0;
            }
            catch { return 0; }
        }

        internal static void TrackTarget(AgentShip ship, HOLJLCLENCA oldT, HOLJLCLENCA newT)
        {
            try
            {
                if (oldT != null)
                {
                    HashSet<AgentShip> set;
                    if (Attackers.TryGetValue(oldT, out set)) set.Remove(ship);
                }
                if (newT != null)
                {
                    HashSet<AgentShip> set;
                    if (!Attackers.TryGetValue(newT, out set))
                    {
                        set = new HashSet<AgentShip>();
                        Attackers[newT] = set;
                    }
                    set.Add(ship);
                }
            }
            catch { }
        }

        internal static void UntrackShip(AgentShip ship)
        {
            try
            {
                foreach (var set in Attackers.Values) set.Remove(ship);
            }
            catch { }
        }

        internal static ShipState GetState(AgentShip ship)
        {
            if (ship == null) return null;
            ShipState st;
            return Ships.TryGetValue(ship, out st) ? st : null;
        }

        internal static void HeartbeatMaybe()
        {
            float now = Time.time;
            if (now - LastHeartbeat < 60f) return;
            LastHeartbeat = now;
            try
            {
                var byStatus = new Dictionary<string, int>();
                foreach (var st in Ships.Values)
                {
                    int c;
                    byStatus.TryGetValue(st.LastStatus, out c);
                    byStatus[st.LastStatus] = c + 1;
                }
                string parts = "";
                foreach (var kv in byStatus)
                    parts += kv.Key + ":" + kv.Value + " ";
                EnemyAIPlugin.Write("HEARTBEAT t=" + N(now, "F0")
                    + " ships=" + Ships.Count
                    + " [" + parts.Trim() + "]"
                    + " f3d=" + EnemyAIRoomGate.ReadF3DText()
                    + " host=" + EnemyAIRoomGate.IsHostOrSolo()
                    + " " + EnemyAIBehavior.HeartbeatCounters());
            }
            catch (Exception e)
            {
                EnemyAIPlugin.Write("HEARTBEAT error: " + e.Message);
            }
        }
    }

    // Reflection that never throws: a missing field/property yields
    // null (logged as "?"), never a crash. Field names come from the
    // decompile (C:\STBCREV\decompile\full\) - if a name is wrong the
    // first flight's SPAWN lines show "?" and the plan names the fix.
    internal static class Refl
    {
        // v0.2.5: cache FieldInfo/PropertyInfo/MethodInfo keyed by
        // (runtime type, member name). AccessTools.Field/Property
        // and Type.GetMethod walk the type hierarchy on every call;
        // the hot paths (Patch_SpeedCap, per-ship samples) called
        // them every tick. The cache is built from the exact lookup
        // the code already did, keyed by the runtime type, so a
        // missing member still resolves to null exactly as before
        // (misses are cached too) and a renamed member can never
        // serve a stale entry: the key IS the name. Types never
        // change at runtime in this session. Lock-guarded: patches
        // all run on the Unity main thread, but cheap insurance.
        private static readonly object s_cacheLock = new object();
        private static readonly Dictionary<Type, Dictionary<string, FieldInfo>> s_fieldCache =
            new Dictionary<Type, Dictionary<string, FieldInfo>>();
        private static readonly Dictionary<Type, Dictionary<string, PropertyInfo>> s_propCache =
            new Dictionary<Type, Dictionary<string, PropertyInfo>>();
        private static readonly Dictionary<Type, Dictionary<string, MethodInfo>> s_methodCache =
            new Dictionary<Type, Dictionary<string, MethodInfo>>();

        // Cached field lookup for a known type (Patch_SpeedCap /
        // TuneNose write paths). Same AccessTools.Field call as
        // before, resolved once per (type, name).
        internal static FieldInfo Field(Type type, string name)
        {
            if (type == null) return null;
            lock (s_cacheLock)
            {
                Dictionary<string, FieldInfo> byName;
                if (!s_fieldCache.TryGetValue(type, out byName))
                {
                    byName = new Dictionary<string, FieldInfo>();
                    s_fieldCache[type] = byName;
                }
                FieldInfo f;
                if (!byName.TryGetValue(name, out f))
                {
                    f = AccessTools.Field(type, name);
                    byName[name] = f;
                }
                return f;
            }
        }

        private static PropertyInfo CachedProperty(Type type, string name)
        {
            if (type == null) return null;
            lock (s_cacheLock)
            {
                Dictionary<string, PropertyInfo> byName;
                if (!s_propCache.TryGetValue(type, out byName))
                {
                    byName = new Dictionary<string, PropertyInfo>();
                    s_propCache[type] = byName;
                }
                PropertyInfo p;
                if (!byName.TryGetValue(name, out p))
                {
                    p = AccessTools.Property(type, name);
                    byName[name] = p;
                }
                return p;
            }
        }

        private static MethodInfo CachedMethod(Type type, string name)
        {
            if (type == null) return null;
            lock (s_cacheLock)
            {
                Dictionary<string, MethodInfo> byName;
                if (!s_methodCache.TryGetValue(type, out byName))
                {
                    byName = new Dictionary<string, MethodInfo>();
                    s_methodCache[type] = byName;
                }
                MethodInfo m;
                if (!byName.TryGetValue(name, out m))
                {
                    m = type.GetMethod(name,
                        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance,
                        null, Type.EmptyTypes, null);
                    byName[name] = m;
                }
                return m;
            }
        }

        internal static object Get(object obj, string name)
        {
            if (obj == null) return null;
            try
            {
                FieldInfo f = Field(obj.GetType(), name);
                return f == null ? null : f.GetValue(obj);
            }
            catch { return null; }
        }

        internal static object GetPropOrField(object obj, string name)
        {
            if (obj == null) return null;
            try
            {
                PropertyInfo p = CachedProperty(obj.GetType(), name);
                if (p != null) return p.GetValue(obj, null);
            }
            catch { }
            return Get(obj, name);
        }

        // Invoke a parameterless method by name, never throwing.
        // Needed when the thing being read is a method, not a
        // property/field (ShipFX.IsCloakingComplete).
        internal static object Invoke(object obj, string name)
        {
            if (obj == null) return null;
            try
            {
                MethodInfo m = CachedMethod(obj.GetType(), name);
                if (m == null) return null;
                return m.Invoke(obj, null);
            }
            catch { return null; }
        }

        internal static float GetFloat(object obj, string name)
        {
            object v = Get(obj, name);
            if (v == null) return float.NaN;
            try { return Convert.ToSingle(v); } catch { return float.NaN; }
        }
    }

    // ---- patches (all postfixes, logging only) ----

    [HarmonyPatch(typeof(AgentShip), "JFBMOICFCEL")]
    internal static class Patch_Spawn
    {
        // OnBodyEnabled: register the ship and log its baseline -
        // asset values, pattern list, cloak presence. This is the
        // line that answers "do ships share one DisengagePattern
        // asset?" (instance ID) and "what are the stock heights?"
        static void Postfix(AgentShip __instance)
        {
            try
            {
                var ship = __instance;
                if (ship == null) return;
                var st = new EnemyAIDiag.ShipState
                {
                    Ship = ship,
                    SpawnTime = Time.time,
                    Name = ship.gameObject != null ? ship.gameObject.name : "?",
                };
                st.Team = EnemyAIDiag.TeamOf(ship);
                EnemyAIDiag.Ships[ship] = st;

                // Lazy pattern capture (Phase 1 fix): the attack
                // subtree is built before this hook runs, so the
                // capture postfix cached the selector keyed by the
                // ship. Pick it up here.
                EPMNKCFGGAG cachedSel;
                if (EnemyAIDiag.KnownSelectors.TryGetValue(ship, out cachedSel) && cachedSel != null)
                {
                    st.AttackSelector = cachedSel;
                    EnemyAIDiag.LogSelectorCapture(st, "spawn-cache");
                }

                // A ship exists: a mission is running and Photon is
                // up, so the room gate may now be read (see
                // EnemyAIRoomGate header - never before this point).
                EnemyAIRoomGate.Arm();

                if (!EnemyAIPlugin.DiagActive()) return;

                string patterns = "";
                try
                {
                    var list = ship.AttackPatterns;
                    if (list != null)
                    {
                        foreach (var p in list)
                        {
                            string type = p == null ? "?" : p.GetType().Name;
                            string extra = "";
                            if (type == "Strafe")
                            {
                                extra = ":h" + EnemyAIDiag.N(Refl.GetFloat(p, "_approachHeight"), "F0")
                                    + "/" + EnemyAIDiag.N(Refl.GetFloat(p, "_strafeHeight"), "F0")
                                    + "/" + EnemyAIDiag.N(Refl.GetFloat(p, "_resetHeight"), "F0")
                                    + " dist" + EnemyAIDiag.N(Refl.GetFloat(p, "_approachDistance"), "F0")
                                    + "/" + EnemyAIDiag.N(Refl.GetFloat(p, "_strafeFlybyDistance"), "F0");
                            }
                            else if (type == "Orbit")
                            {
                                extra = ":r" + EnemyAIDiag.N(Refl.GetFloat(p, "_orbitRadius"), "F0")
                                    + " dur" + EnemyAIDiag.N(Refl.GetFloat(p, "_orbitDuration"), "F0");
                            }
                            patterns += "[" + (p == null ? "?" : p.name) + ":" + type + extra + "]";
                        }
                    }
                }
                catch { patterns = "[?]"; }

                string dis = "?";
                try
                {
                    var dp = ship.DisengagePattern;
                    if (dp == null) dis = "null";
                    else
                    {
                        dis = dp.GetType().Name + "#" + dp.GetInstanceID()
                            + " timeout=" + EnemyAIDiag.N(dp.Timeout, "F1")
                            + " coolDown=" + EnemyAIDiag.N(dp.CoolDown, "F1")
                            + " shield=" + EnemyAIDiag.N(dp.ShieldValue, "F2")
                            + " recharge=" + EnemyAIDiag.N(Refl.GetFloat(dp, "_disengageShieldRechargedValue"), "F2")
                            + " height=" + EnemyAIDiag.N(Refl.GetFloat(dp, "_disengageHeight"), "F0")
                            + " retDist=" + EnemyAIDiag.N(Refl.GetFloat(dp, "_disengageReturnDistance"), "F0")
                            + " disTimeout=" + EnemyAIDiag.N(Refl.GetFloat(dp, "_disengageTimeout"), "F1");
                    }
                }
                catch { dis = "?"; }

                float shieldMax = float.NaN;
                float hullMax = Refl.GetFloat(ship, "_maxHitPoints");
                try
                {
                    var ti = ship.GetTargetInfo();
                    if (ti != null) shieldMax = ti.ENKDCAEBMIH;
                }
                catch { }

                EnemyAIPlugin.Write("SPAWN name=" + st.Name
                    + " team=" + st.Team
                    + " hullMax=" + EnemyAIDiag.N(hullMax, "F0")
                    + " shieldMax=" + EnemyAIDiag.N(shieldMax, "F0")
                    + " maxSpeed=" + EnemyAIDiag.N(ship.LNFANJFIALC, "F0")
                    + " disengage=" + dis
                    + " patterns=" + patterns
                    + " cloak=" + EnemyAIDiag.CloakState(ship));
            }
            catch (Exception e)
            {
                EnemyAIPlugin.Write("SPAWN error: " + e.Message);
            }
        }
    }

    [HarmonyPatch(typeof(AgentShip), "OnDisable")]
    internal static class Patch_Despawn
    {
        // Ships are pooled: OnDisable is the despawn hook.
        static void Postfix(AgentShip __instance)
        {
            try
            {
                var ship = __instance;
                if (ship == null) return;
                var st = EnemyAIDiag.GetState(ship);
                EnemyAIDiag.UntrackShip(ship);
                EnemyAIDiag.Ships.Remove(ship);
                if (st == null || !EnemyAIPlugin.DiagActive()) return;
                EnemyAIPlugin.Write("DESPAWN name=" + st.Name
                    + " lived=" + EnemyAIDiag.N(Time.time - st.SpawnTime, "F0") + "s");
            }
            catch (Exception e)
            {
                EnemyAIPlugin.Write("DESPAWN error: " + e.Message);
            }
        }
    }

    [HarmonyPatch(typeof(AgentShip), "MLJDADGCJPH")]
    internal static class Patch_CaptureAttackSelector
    {
        // CreateAttackSubtree: capture the returned attack Selector so
        // the 1 Hz sample can read which pattern is running (its
        // running-child index maps onto AttackPatterns order).
        // Phase 1 fix (flight 1: pattern=? everywhere, 0 PATTERN
        // lines): this postfix runs when the tree is built, which is
        // BEFORE the spawn hook registers the ship - so GetState()
        // returns null and a direct handoff is impossible. Cache
        // the selector keyed by the ship instead; the spawn hook
        // and the sample loop pick it up from the cache.
        static void Postfix(AgentShip __instance, GGCBOJKCOMJ __result)
        {
            try
            {
                var sel = __result as EPMNKCFGGAG;
                if (sel == null) return;
                EnemyAIDiag.KnownSelectors[__instance] = sel;
                var st = EnemyAIDiag.GetState(__instance);
                if (st != null && st.AttackSelector == null)
                {
                    st.AttackSelector = sel;
                    EnemyAIDiag.LogSelectorCapture(st, "postfix");
                }
            }
            catch { }
        }
    }

    [HarmonyPatch(typeof(AgentShip), "BatchFixedUpdate")]
    internal static class Patch_Sample
    {
        // 1 Hz per-ship sample + pattern/disengage transitions +
        // 60 s heartbeat. This is the World A line: pitch/roll/y
        // against the nav marker's height and the vertical gap.
        static void Postfix(AgentShip __instance)
        {
            long __prof = global::Flight3D.RollPatch.Prof.Start();
            try { Run(__instance); }
            finally { global::Flight3D.RollPatch.Prof.Stop("enemy AI: diag sample", __prof); }
        }

        private static void Run(AgentShip __instance)
        {
            try
            {
                var ship = __instance;
                if (ship == null) return;
                var st = EnemyAIDiag.GetState(ship);
                if (st == null) return;
                // Bracket-order verdict, deferred: the startup check
                // can never see ScienceEffects (ApplyDeferred runs
                // after Register), so the full check runs once here,
                // on the first AI ship sample of the session — a
                // mission is running and all patches are applied.
                EnemyAIPlugin.CheckBracketOnce();
                if (!EnemyAIPlugin.DiagActive()) return;

                // Lazy pattern capture (Phase 1 fix): if the selector
                // still isn't attached (the subtree was built before
                // the spawn hook ran), pick it up from the cache the
                // capture postfix filled. Runs until captured, then
                // never again. Logs once (PATTERNCAP) so the next
                // flight proves the capture works.
                if (st.AttackSelector == null)
                {
                    EPMNKCFGGAG sel;
                    if (EnemyAIDiag.KnownSelectors.TryGetValue(ship, out sel) && sel != null)
                    {
                        st.AttackSelector = sel;
                        EnemyAIDiag.LogSelectorCapture(st, "sample-lazy");
                    }
                }

                float now = Time.time;
                if (now - st.LastSampleTime < 1f) return;
                st.LastSampleTime = now;

                MNIJEDINGOI bb = null;
                try { bb = ship.NMJIEDJOOCJ; } catch { }
                if (bb == null) return;

                Vector3 eul = ship.transform.rotation.eulerAngles;
                float pitch = EnemyAIDiag.NormAngle(eul.x);
                float roll = EnemyAIDiag.NormAngle(eul.z);
                float y = ship.transform.position.y;

                // v0.2.3: the visual body attitude (bank + roll +
                // cruise), which is what the player actually sees.
                // The SectorBody roll above is always 0 (HICMEIBEAKI
                // uses LookRotation with Vector3.up), so the body
                // angles are the only way the log can measure the
                // cruise attitude (item 2) and the bank.
                float bodyPitch = float.NaN, bodyRoll = float.NaN;
                try
                {
                    GameObject body = ship.AJHKBDCEKPH;
                    if (body != null)
                    {
                        Vector3 beul = body.transform.rotation.eulerAngles;
                        bodyPitch = EnemyAIDiag.NormAngle(beul.x);
                        bodyRoll = EnemyAIDiag.NormAngle(beul.z);
                    }
                }
                catch { }

                double navY = double.NaN;
                double playY = double.NaN;
                try { if (bb.NavMarker != null && bb.NavMarker.ALPAOOKFIEE != null) navY = bb.NavMarker.ALPAOOKFIEE.Position.y; } catch { }
                try { if (bb.PlayerShip != null && bb.PlayerShip.ALPAOOKFIEE != null) playY = bb.PlayerShip.ALPAOOKFIEE.Position.y; } catch { }

                string targetName = EnemyAIDiag.ShipName(bb.Target);
                float tgtDist = -1f;
                try
                {
                    var tc = bb.Target as Component;
                    if (tc != null)
                        tgtDist = Vector3.Distance(ship.transform.position, tc.gameObject.transform.position);
                }
                catch { }

                string status = "?";
                try { status = ship.GetTargetInfo().MFMBDCBJMPE.ToString(); } catch { }

                string pattern = EnemyAIDiag.RunningPattern(st);
                int started = EnemyAIDiag.ScratchFlag(bb, "hasDisengageStarted");
                int diseng = EnemyAIDiag.ScratchFlag(bb, "isDisengaging");
                int returning = EnemyAIDiag.ScratchFlag(bb, "isReturningFromDisengage");
                int bits = (started << 2) | (diseng << 1) | returning;

                float ts8 = float.NaN, ts9 = float.NaN;
                try
                {
                    if (bb.TimeSince != null && bb.TimeSince.Length > 9)
                    {
                        ts8 = bb.TimeSince[8];
                        ts9 = bb.TimeSince[9];
                    }
                }
                catch { }

                // Transitions (event lines, not every sample).
                if (pattern != st.LastPatternName)
                {
                    EnemyAIPlugin.Write("PATTERN name=" + st.Name
                        + " old=" + st.LastPatternName + " new=" + pattern
                        + " target=" + targetName + " status=" + status);
                    st.LastPatternName = pattern;
                }
                if (st.LastDisengageBits >= 0 && bits != st.LastDisengageBits)
                {
                    EnemyAIPlugin.Write("DISENGAGE name=" + st.Name
                        + " old=" + DisBits(st.LastDisengageBits)
                        + " new=" + DisBits(bits)
                        + " shield=" + EnemyAIDiag.N(EnemyAIDiag.ShieldFrac(ship), "F2")
                        + " status=" + status);
                }
                st.LastDisengageBits = bits;
                st.LastStatus = status;

                EnemyAIPlugin.Write("SAMPLE t=" + EnemyAIDiag.N(now, "F0")
                    + " name=" + st.Name
                    + " pitch=" + EnemyAIDiag.N(pitch, "F1")
                    + " roll=" + EnemyAIDiag.N(roll, "F1")
                    + " bodyPitch=" + EnemyAIDiag.N(bodyPitch, "F1")
                    + " bodyRoll=" + EnemyAIDiag.N(bodyRoll, "F1")
                    + " y=" + EnemyAIDiag.N(y, "F0")
                    + " faceY=" + EnemyAIDiag.N(bb.DesiredFacing.y, "F2")
                    + " navY=" + EnemyAIDiag.N(navY, "F0")
                    + " navGapY=" + EnemyAIDiag.N(navY - (double)y, "F0")
                    + " playY=" + EnemyAIDiag.N(playY, "F0")
                    + " navH=" + EnemyAIDiag.N(st.LastNavHeight, "F0")
                    + " navSlot=" + st.LastNavSlot
                    + " target=" + targetName
                    + " tgtDist=" + EnemyAIDiag.N(tgtDist, "F0")
                    + " status=" + status
                    + " shield=" + EnemyAIDiag.N(EnemyAIDiag.ShieldFrac(ship), "F2")
                    + " speedShare=" + EnemyAIDiag.N((float)bb.EMFCFEPAGHL, "F2")
                    + " pattern=" + pattern
                    + " diseng=" + diseng + " returning=" + returning + " started=" + started
                    + " disableDis=" + (bb.DisableDisengage ? 1 : 0)
                    + " override=" + EnemyAIDiag.N(bb.DisengageThresholdOverride, "F2")
                    + " ts8=" + EnemyAIDiag.N(ts8, "F1")
                    + " ts9=" + EnemyAIDiag.N(ts9, "F1")
                    + " cloak=" + EnemyAIDiag.CloakState(ship)
                    + " attackers=" + EnemyAIDiag.AttackerCount(bb.Target));

                EnemyAIDiag.HeartbeatMaybe();
            }
            catch (Exception e)
            {
                EnemyAIPlugin.Write("SAMPLE error: " + e.Message);
            }
        }

        static string DisBits(int bits)
        {
            return "started=" + ((bits >> 2) & 1)
                + "/diseng=" + ((bits >> 1) & 1)
                + "/returning=" + (bits & 1);
        }
    }

    [HarmonyPatch(typeof(KHPMPDKIJPG), "IKLNPCHBLCA")]
    internal static class Patch_TargetChange
    {
        // Target-selection node: log every target change with the
        // aggro value and the attacker count on the new target. This
        // is the baseline the attacker-cap design needs (how many
        // ships pile onto one target stock, and how sticky the stock
        // rule already is). __args[0] is the blackboard - taken by
        // position, not by parameter name, so an obfuscated rename
        // cannot break the injection.
        static void Postfix(MNIJEDINGOI __0, KHPMPDKIJPG __instance)
        {
            try
            {
                var bb = __0; // the blackboard, by position: no argument array built per call
                if (bb == null) return;
                var ship = bb.Owner as AgentShip;
                if (ship == null) return;
                var st = EnemyAIDiag.GetState(ship);
                if (st == null || !EnemyAIPlugin.DiagActive()) return;

                HOLJLCLENCA target = bb.Target;
                if (target == st.LastTarget) return;

                string oldName = EnemyAIDiag.ShipName(st.LastTarget);
                string newName = EnemyAIDiag.ShipName(target);
                EnemyAIDiag.TrackTarget(ship, st.LastTarget, target);
                st.LastTarget = target;

                float dist = -1f;
                try
                {
                    var tc = target as Component;
                    if (tc != null)
                        dist = Vector3.Distance(ship.transform.position, tc.gameObject.transform.position);
                }
                catch { }

                float agro = float.NaN;
                try
                {
                    if (target != null && bb.AgroList != null)
                    {
                        float a;
                        if (bb.AgroList.TryGetValue(target, out a)) agro = a;
                    }
                }
                catch { }

                EnemyAIPlugin.Write("TARGET name=" + st.Name
                    + " old=" + oldName + " new=" + newName
                    + " newDist=" + EnemyAIDiag.N(dist, "F0")
                    + " attackersOnNew=" + EnemyAIDiag.AttackerCount(target)
                    + " agro=" + EnemyAIDiag.N(agro, "F1"));
            }
            catch (Exception e)
            {
                EnemyAIPlugin.Write("TARGET error: " + e.Message);
            }
        }
    }

    [HarmonyPatch(typeof(GINLNFBFJEB), "IKLNPCHBLCA")]
    internal static class Patch_NavPlacement
    {
        // SetNavRelativeToSlot node: record the last placement
        // (slot/angle/distance/height) into ship state - no log line
        // per placement (it fires far too often). The 1 Hz sample
        // carries the last height. ONE exception: the first time a
        // nonzero height is ever seen for a ship, log it - that is a
        // finding, because every main-tree call passes 0.0.
        static void Postfix(MNIJEDINGOI __0, GINLNFBFJEB __instance)
        {
            try
            {
                var bb = __0; // the blackboard, by position: no argument array built per call
                if (bb == null) return;
                var ship = bb.Owner as AgentShip;
                if (ship == null) return;
                var st = EnemyAIDiag.GetState(ship);
                if (st == null || !EnemyAIPlugin.DiagActive()) return;

                object slot = Refl.Get(__instance, "OJBOIAJENEP");
                object angle = Refl.Get(__instance, "LBGCOIODFID");
                object dist = Refl.Get(__instance, "CGNACGAEMFN");
                object height = Refl.Get(__instance, "JAIOLGONGAM");

                st.LastNavSlot = slot == null ? "?" : slot.ToString();
                if (dist != null)
                {
                    try { st.LastNavDist = Convert.ToSingle(dist); } catch { }
                }
                if (height != null)
                {
                    try { st.LastNavHeight = Convert.ToSingle(height); } catch { }
                }

                if (!st.SawNonzeroHeight && st.LastNavHeight != 0f)
                {
                    st.SawNonzeroHeight = true;
                    EnemyAIPlugin.Write("NAVHEIGHT name=" + st.Name
                        + " FIRST NONZERO height=" + EnemyAIDiag.N(st.LastNavHeight, "F0")
                        + " slot=" + st.LastNavSlot
                        + " angle=" + (angle == null ? "?" : angle.ToString())
                        + " dist=" + EnemyAIDiag.N(st.LastNavDist, "F0"));
                }
            }
            catch (Exception e)
            {
                EnemyAIPlugin.Write("NAVHEIGHT error: " + e.Message);
            }
        }
    }
}
