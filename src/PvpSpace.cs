using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Sector.Spacecraft;
using UnityEngine;
using ImpulseManager = Sector.Spacecraft.POLCIGDAIKK;
using ImpulsePhase = Sector.Spacecraft.POLCIGDAIKK.DPANMALGKFB;
using PooledReader = SVR.Network.PLPKPDFOLDL;

namespace StbcRevival
{
    /// <summary>
    /// PvP test: each crew's own space, and impulse for both ships. The game keeps one player ship's surroundings
    /// precise by centring every game's space on it (SimulationSpace's floating origin), and only the host
    /// decides where that centre is: every game follows it, every ship's position is sent as an offset from it,
    /// tagged with its shift number, and a game drops what was sent from another centre. Impulse travel is the
    /// same: the host flies its own player ship along the course, sends where it is, and every game at impulse
    /// copies that onto its own player ship; the end-of-impulse handshake waits for every player, then
    /// re-centres everyone on the host's ship. With two player ships, the crew of the ship the host isn't on
    /// was put on the host's ship's course, and could never travel apart from it. Here:
    ///   - Separate space: the games of the ship the host isn't on keep their own centre, on their own ship
    ///     (they shift it themselves and ignore the host's), and their shift numbers carry their player number.
    ///     Every game that keeps a centre publishes it ("ORG" player property, by shift number), and a position
    ///     sent from another centre (a ship's state, NetworkSectorBody; a body's place, SystemTransform) is
    ///     moved by the difference between the centres on arrival instead of being dropped. A centre is published
    ///     the moment it changes, ahead of the positions sent from it.
    ///   - Impulse: the host also flies the other ship along its course (its engines' UpdateImpulse), and sends
    ///     that ship's crew where it is (event 155), which their games follow as they'd follow the host's ship.
    ///     The end-of-impulse handshake is per ship (the other ship's sync points are named for it, and the host
    ///     counts only that ship's players for them, its own only its own); that crew re-centres on its own ship,
    ///     and the host ends the other ship's impulse when its crew is done (at once if it has none).
    ///   - The host's own impulse: its centre then moves every physics step, and the game marks every ship's state
    ///     as not to be used. The host sends them from its last published centre instead, so the other crew
    ///     still gets its own ship and everything around it.
    /// Only while the PvP test runs with both ships bound; [Debug] PvpSeparateSpace turns it off.
    /// </summary>
    internal static class PvpSpace
    {
        private const int ActorShift = 20, RawMask = (1 << ActorShift) - 1;
        private const string OriginKey = "ORG";
        private const byte TrackEvent = 155;
        private const float TrackEvery = 0.05f;
        private static readonly string[] ImpulsePoints = { "Impulse Cooldown", "Impulse Resync" };

        private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;

        // SimulationSpace's own (private) parts.
        private static FieldInfo spaceInstance, playerShip, playerShipTransform, masterStates, masterImpulsePosition, shiftPending, impulseResync, bodyPlace;
        private static MethodInfo floatingOrigin, impulseOverride, setCooldownSynced, getCooldownSynced, checkShift, resync, recordState, resetTracking;
        private static double unitToMeter = 1, unitToSkybox = 1;

        // SyncPointManager's.
        private static MethodInfo hash;
        private static FieldInfo syncPoints;
        private static readonly Dictionary<uint, string> pointShip = new Dictionary<uint, string>(); // sync point hash → ship ("" = the host's)
        private static uint reachedHash; // the sync point a player just reached (for AllPlayersSynced)
        private static bool ownResync;  // the re-centre we call ourselves (not the host's for its ship)
        private static bool resyncedThisImpulse;

        internal static void Patch(Harmony harmony)
        {
            var space = typeof(SimulationSpace);
            spaceInstance = AccessTools.Field(space, "JKOEGLOEGKD");
            playerShip = AccessTools.Field(space, "PFHOOFGPFMM");
            playerShipTransform = AccessTools.Field(space, "GOMEHHDMBGH");
            masterStates = AccessTools.Field(space, "ENKPDCIALPO");
            masterImpulsePosition = AccessTools.Field(space, "GCBHEHCMONM");
            floatingOrigin = AccessTools.Method(space, "get_FloatingOrigin");
            shiftCounter = AccessTools.Field(space, "MKHNNJBFKPH");   // _shiftId
            pendingShiftId = AccessTools.Field(space, "CPEGBLPAMIF"); // _pendingShiftId
            shiftPending = AccessTools.Field(space, "MLBLCKEHELL");   // _shiftPending
            impulseResync = AccessTools.Field(space, "COADJAPOGIA");  // _impulseResync
            resetTracking = AccessTools.Method(typeof(SystemTransform), "FHBKPLPEONI"); // ResetTrackingStart
            bodyPlace = AccessTools.Field(typeof(NetworkSectorBody), "IPCPBJPLHAC");    // _systemTransform
            impulseOverride = AccessTools.Method(space, "get_ImpulseOverride");
            setCooldownSynced = AccessTools.Method(space, "KPKBCKPCLDG"); // set_ImpulseCooldownSynced
            getCooldownSynced = AccessTools.Method(space, "get_ImpulseCooldownSynced");
            checkShift = AccessTools.Method(space, "EEAIEGFANPN"); // CheckOriginShift
            resync = AccessTools.Method(space, "Multicast_ResyncFloatingOrigin");
            recordState = masterStates == null ? null : AccessTools.Method(masterStates.FieldType, "RecordState");
            unitToMeter = AccessTools.Field(space, "UnitToMeterScale")?.GetValue(null) is double m ? m : 1;
            unitToSkybox = AccessTools.Field(space, "UnitToSkyboxScale")?.GetValue(null) is double s ? s : 1;
            hash = AccessTools.Method(typeof(SyncPointManager), "PNPLACHMLIP", new[] { typeof(string) });
            syncPoints = AccessTools.Field(typeof(SyncPointManager), "KHOCLLMDFFF");

            var hooks = new[]
            {
                new Hook(AccessTools.Method(space, "NetworkDeserialize"), nameof(SpaceReceive_Prefix), null),
                new Hook(AccessTools.Method(space, "FixedUpdate"), null, nameof(SpaceFixedUpdate_Postfix)),
                new Hook(resync, nameof(Resync_Prefix), null),
                new Hook(AccessTools.Method(typeof(SystemTransform), "Deserialize"), nameof(PlaceReceive_Prefix), nameof(PlaceReceive_Postfix)),
                new Hook(AccessTools.Method(typeof(SyncPointManager), "SyncWithOtherPlayers"), nameof(Sync_Prefix), nameof(Sync_Postfix)),
                new Hook(AccessTools.Method(typeof(SyncPointManager), "ClearSyncPoint"), nameof(ClearSync_Prefix), null),
                new Hook(AccessTools.Method(typeof(SyncPointManager), "PlayerReachedSyncPointRPC"), nameof(Reached_Prefix), nameof(Reached_Postfix)),
                new Hook(AccessTools.Method(typeof(SyncPointManager), "COHPFJGKNCF"), nameof(AllSynced_Prefix), null), // AllPlayersSynced
                new Hook(AccessTools.Method(typeof(SyncPointManager), "BatchUpdate"), nameof(Kick_Prefix), null),
            };
            if (hooks.Any(h => h.Method == null) || new object[] { shiftCounter, pendingShiftId, spaceInstance, playerShip, playerShipTransform, masterStates, masterImpulsePosition,
                    floatingOrigin, impulseOverride, setCooldownSynced, getCooldownSynced, checkShift, recordState, hash, syncPoints,
                    shiftPending, impulseResync, resetTracking, bodyPlace, StateType, StateShift, StatePosition, StateFlags }.Any(x => x == null))
            {
                Plugin.Log.LogWarning("PvP: the game's space and impulse parts weren't all found; both crews share the host's space, and only the host's ship can use impulse");
                return;
            }
            foreach (var hook in hooks)
                harmony.Patch(hook.Method, prefix: hook.Prefix == null ? null : new HarmonyMethod(typeof(PvpSpace), hook.Prefix),
                    postfix: hook.Postfix == null ? null : new HarmonyMethod(typeof(PvpSpace), hook.Postfix));
            // A ship's state: NetworkSectorBody.ApplyState (PMLPAFENGBE) on arrival and FillState (GIKDAPCKDLD) on
            // the way out, and the kinds of body that have their own.
            int states = 0;
            foreach (var type in typeof(NetworkSectorBody).Assembly.GetTypes().Where(t => typeof(NetworkSectorBody).IsAssignableFrom(t)))
            {
                var apply = type.GetMethod("PMLPAFENGBE", All | BindingFlags.DeclaredOnly);
                if (apply != null && !apply.IsAbstract && apply.GetParameters().Length == 1 && apply.GetParameters()[0].ParameterType == StateType)
                {
                    harmony.Patch(apply, transpiler: new HarmonyMethod(typeof(PvpSpace), nameof(State_Transpiler)));
                    states++;
                }
                var fill = type.GetMethod("GIKDAPCKDLD", All | BindingFlags.DeclaredOnly);
                if (fill != null && !fill.IsAbstract && fill.GetParameters().Length == 1 && fill.GetParameters()[0].ParameterType == StateType.MakeByRefType())
                    harmony.Patch(fill, transpiler: new HarmonyMethod(typeof(PvpSpace), nameof(Fill_Transpiler)));
            }
            var combat = typeof(Sector.BaseCombatManager);
            foreach (var effect in new[]
            {
                new[] { "Multicast_ExplosionResults", nameof(Effect3_Prefix) }, new[] { "Multicast_ExplosionImpactVisual", nameof(Effect2_Prefix) },
                new[] { "Multicast_PayloadImpact", nameof(Effect2_Prefix) }, new[] { "Multicast_ExplosionSourceVisual", nameof(Effect2_Prefix) },
                new[] { "Multicast_PhaserAttackResults", nameof(Phaser_Prefix) },
            })
            {
                var method = AccessTools.Method(combat, effect[0]);
                if (method != null) harmony.Patch(method, prefix: new HarmonyMethod(typeof(PvpSpace), effect[1]));
                else Plugin.Log.LogWarning($"PvP: {effect[0]} not found; its effects are drawn in the host's place on the other crew's games");
            }
            var impulseUpdate = AccessTools.Method(typeof(ImpulseManager), "Update");
            if (impulseUpdate != null)
                harmony.Patch(impulseUpdate, prefix: new HarmonyMethod(typeof(PvpSpace), nameof(Impulse_Prefix)),
                    finalizer: new HarmonyMethod(typeof(PvpSpace), nameof(Impulse_Finalizer)));
            foreach (var name in ImpulsePoints)
                foreach (var ship in new[] { "", "A", "B" })
                    pointShip[Hash(ship == "" ? name : name + " " + ship)] = ship;
            NDIOGIGMPBH.OnEventCall += OnEvent;
            Plugin.Log.LogInfo($"PvP: separate space for each crew ready ({states} kinds of ship state)");
        }

        private sealed class Hook
        {
            public readonly MethodBase Method;
            public readonly string Prefix, Postfix;
            public Hook(MethodBase method, string prefix, string postfix) { Method = method; Prefix = prefix; Postfix = postfix; }
        }

        // ---- Who's where --------------------------------------------------------------------------

        private static bool Enabled => Plugin.PvpSeparateSpace.Value && PvpPrototype.Active && PvpPrototype.Bound != null;

        /// <summary>The ship the host is on ("A", "B"), or null.</summary>
        private static string HostShip
        {
            get
            {
                var master = typeof(NDIOGIGMPBH).GetMethod("get_masterClient", BindingFlags.Public | BindingFlags.Static)?.Invoke(null, null);
                return master == null ? null : PvpShips.Of(master);
            }
        }

        private static bool IsMaster => typeof(NDIOGIGMPBH).GetMethod("get_isMasterClient", BindingFlags.Public | BindingFlags.Static)?.Invoke(null, null) is true;

        private static int separateFrame = -1;
        private static bool separate;

        /// <summary>This game keeps its own space: it's on the ship the host isn't on (once a frame).</summary>
        private static bool Separate
        {
            get
            {
                if (separateFrame != Time.frameCount)
                {
                    separateFrame = Time.frameCount;
                    try { separate = Enabled && !IsMaster && HostShip is string host && PvpShips.Mine != host; }
                    catch { separate = false; }
                }
                return separate;
            }
        }

        private static int MyActor => PvpShips.Actor(PvpShips.Me);

        private static object Space => spaceInstance.GetValue(null);
        private static Vector3d Origin => (Vector3d)floatingOrigin.Invoke(null, null);
        private static bool ImpulseOverride => impulseOverride.Invoke(null, null) is true;

        // ---- Shift numbers and centres ---------------------------------------------------------------

        // A game with its own space numbers its shifts with its player number above the game's own count: its
        // shift counter (SimulationSpace._shiftId) is set so once it's separate, and the game counts on from it.
        private static FieldInfo shiftCounter, pendingShiftId;

        private static void NumberOwnShifts(SimulationSpace space)
        {
            int own = (int)shiftCounter.GetValue(space);
            if (own >> ActorShift != MyActor) shiftCounter.SetValue(space, (MyActor << ActorShift) | (own & RawMask));
        }

        // Centres published by every game that keeps one, by shift number: the host's (plain numbers) and those
        // of games with their own space (their player number in them).
        private static readonly Dictionary<int, Vector3d> origins = new Dictionary<int, Vector3d>();
        private static string published;

        // The centre we last published: what the host's positions are sent from while it's at impulse.
        private static bool hasPublished;
        private static int publishedId;
        private static Vector3d publishedOrigin;

        private static readonly MethodInfo MasterClient = typeof(NDIOGIGMPBH).GetMethod("get_masterClient", BindingFlags.Public | BindingFlags.Static);

        // A centre that isn't known is looked for once more in what the players publish (it's sent ahead of the
        // positions that use it, and may have come in since we last looked), once a frame for each number.
        private static int missFrame = -1, missId;

        private static bool TryOrigin(int shiftId, out Vector3d origin)
        {
            if (origins.TryGetValue(shiftId, out origin)) return true;
            if (missFrame == Time.frameCount && missId == shiftId) return false;
            missFrame = Time.frameCount;
            missId = shiftId;
            ReadOrigins();
            return origins.TryGetValue(shiftId, out origin);
        }

        // How far a position sent from that centre must move to be in ours, in our space's units; false if that
        // centre isn't known (yet).
        private static bool TryMove(int shiftId, double scale, out Vector3 move)
        {
            move = Vector3.zero;
            if (!TryOrigin(shiftId, out var theirs)) return false;
            var delta = theirs - Origin;
            move = new Vector3((float)(delta.x / scale), (float)(delta.y / scale), (float)(delta.z / scale));
            return true;
        }

        internal static void Update()
        {
            if (!Enabled)
            {
                if (origins.Count > 0) origins.Clear();
                // Off the bridge: this match's centres are let go, here and in what we publish. Kept, they went with us
                // into the next match (the property stays with the player, from room to room), where their numbers
                // could be the new host's.
                if (recent.Count > 0 || published != null || hasPublished)
                {
                    recent.Clear();
                    toldOrigins.Clear();
                    readValues.Clear();
                    lastPhase.Clear();
                    hasHostCentre = false;
                    hasPublished = false;
                    if (!string.IsNullOrEmpty(published)) PhotonProps.Set(PvpShips.Me, OriginKey, "");
                    published = null;
                }
                return;
            }
            float now = Time.realtimeSinceStartup;
            var space = Space as SimulationSpace;
            if (space != null)
            {
                if (Separate) NumberOwnShifts(space);
                PublishIfNew(space);
            }
            ReadOrigins();
            if (now >= nextTold)
            {
                // What arrived from another centre in the last half minute: moved into ours, or dropped for want of it.
                nextTold = now + 30f;
                if (moved > 0 || unknown > 0)
                    Plugin.Log.LogInfo($"PvP: [space] ship positions from another centre: {moved} moved into ours, {unknown} dropped (centre not known); "
                                       + $"our centre is number {SimulationSpace.NNOJBJMFJPJ}, {origins.Count} known");
                moved = unknown = 0;
            }
            if (IsMaster && now >= nextTrack)
            {
                nextTrack = now + TrackEvery;
                SendTracks();
            }
        }

        private static readonly List<KeyValuePair<int, string>> recent = new List<KeyValuePair<int, string>>();

        // Our centre and its number agree and will stay: no shift is waiting (the number changes when a shift is
        // called for, the centre when it's applied, a physics step later on a game with its own space), and we
        // aren't at impulse before the re-centre (the game then moves the centre onto the ship every step).
        private static bool Settled(SimulationSpace space) =>
            !(shiftPending.GetValue(space) is true) && (!ImpulseOverride || impulseResync.GetValue(space) is true);

        // Published the moment it changes (from the physics step that applied the shift, and each frame): the
        // positions sent from the new centre go out after it, so a game never has one without the other. It used
        // to go out up to a quarter of a second late, and everything sent meanwhile was dropped on arrival.
        private static void PublishIfNew(SimulationSpace space)
        {
            if (!(Separate || IsMaster) || !Settled(space)) return;
            int id = SimulationSpace.NNOJBJMFJPJ;
            if (Separate && id >> ActorShift != MyActor) return; // not numbered as ours yet
            var origin = Origin;
            if (hasPublished && id == publishedId && origin.x == publishedOrigin.x && origin.y == publishedOrigin.y && origin.z == publishedOrigin.z) return;
            hasPublished = true;
            publishedId = id;
            publishedOrigin = origin;
            // A few back, one for each number: the numbers start again after an impulse, and the centre a number
            // had before must not outlive it.
            recent.RemoveAll(e => e.Key == id);
            recent.Add(new KeyValuePair<int, string>(id, string.Format(CultureInfo.InvariantCulture, "{0},{1:R},{2:R},{3:R}", id, origin.x, origin.y, origin.z)));
            if (recent.Count > 4) recent.RemoveAt(0);
            published = string.Join(";", recent.Select(e => e.Value).ToArray());
            PhotonProps.Set(PvpShips.Me, OriginKey, published);
            origins[id] = origin;
        }

        // Only a centre its publisher can own is taken: plain numbers from the host, a player's own number from a game
        // with its own space. The game makes whichever captain launches the host, so the host changes from match to
        // match, and an earlier host's plain-numbered centres (still in their player property) overrode the new host's
        // with the same number: the other ship's crew saw everything the host simulates in the wrong place.
        private static readonly HashSet<string> toldOrigins = new HashSet<string>();
        private static readonly Dictionary<int, string> readValues = new Dictionary<int, string>(); // by player: what was last read
        private static int readMaster = -1;

        // What a player publishes is all there is for the numbers that player owns: read when it changes, and
        // the centres that player published before are dropped (the numbers start again after every impulse, and
        // a kept one was used for the new centre's positions: everything from that game snapped far away).
        private static void ReadOrigins()
        {
            object master = MasterClient?.Invoke(null, null);
            int masterActor = master == null ? -1 : PvpShips.Actor(master);
            if (masterActor != readMaster)
            {
                readMaster = masterActor;
                readValues.Clear();
                origins.Clear();
                hasHostCentre = false;
                if (hasPublished && (Separate || IsMaster)) origins[publishedId] = publishedOrigin;
            }
            int me = MyActor;
            foreach (var player in PvpShips.AllPlayers)
            {
                int actor = PvpShips.Actor(player);
                if (actor == me) continue; // ours are kept as we publish them
                string value = PvpShips.Props(player)?[OriginKey] as string ?? "";
                if (readValues.TryGetValue(actor, out var last) && last == value) continue;
                readValues[actor] = value;
                bool host = actor == masterActor;
                foreach (int old in origins.Keys.Where(k => k >> ActorShift == actor || (host && k >> ActorShift == 0)).ToArray()) origins.Remove(old);
                if (value.Length == 0) continue;
                int taken = 0, refused = 0;
                foreach (var entry in value.Split(';'))
                {
                    var parts = entry.Split(',');
                    if (parts.Length == 4 && int.TryParse(parts[0], out int id)
                        && double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double x)
                        && double.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out double y)
                        && double.TryParse(parts[3], NumberStyles.Float, CultureInfo.InvariantCulture, out double z))
                    {
                        int owner = id >> ActorShift;
                        if (owner == actor || (owner == 0 && host))
                        {
                            origins[id] = new Vector3d(x, y, z);
                            taken++;
                            if (host) { hostCentre = origins[id]; hasHostCentre = true; } // the last listed is its newest
                        }
                        else refused++;
                    }
                }
                if (toldOrigins.Add($"{actor}:{taken > 0}:{refused > 0}:{host}"))
                    Plugin.Log.LogInfo($"PvP: [space] player {actor}{(host ? " (the host)" : "")} publishes {taken} centre(s) of its own"
                                       + (refused > 0 ? $", and {refused} that aren't its own (left from an earlier match): not used" : ""));
            }
        }

        // ---- Positions from another centre -------------------------------------------------------------

        // A ship's state (an offset from the sender's centre, in the units of the layer the sender has the ship in:
        // our space's, or its skybox's for a ship far from it): into our centre's terms.
        // (NetworkSectorBody's State is private: boxed, and its fields by reflection.)
        private static readonly Type StateType = AccessTools.Inner(typeof(NetworkSectorBody), "JLDAPIFNCII");
        private static readonly FieldInfo StateShift = StateType == null ? null : AccessTools.Field(StateType, "ShiftId");
        private static readonly FieldInfo StatePosition = StateType == null ? null : AccessTools.Field(StateType, "Position");
        private static readonly FieldInfo StateFlags = StateType == null ? null : AccessTools.Field(StateType, "Flags");

        // ApplyState takes the state by value, and a prefix can't change a by-value argument through __args (the
        // patcher only writes by-reference ones back; the first version here did that, and nothing it moved ever
        // reached the game: every ship state from the other centre was dropped). The state is passed through
        // Translate at the top of the method instead.
        private static IEnumerable<CodeInstruction> State_Transpiler(IEnumerable<CodeInstruction> instructions, ILGenerator generator)
        {
            // if (Translating) state = (State)Translate((object)state);
            var skip = generator.DefineLabel();
            yield return new CodeInstruction(OpCodes.Call, AccessTools.PropertyGetter(typeof(PvpSpace), nameof(Translating)));
            yield return new CodeInstruction(OpCodes.Brfalse, skip);
            yield return new CodeInstruction(OpCodes.Ldarg_1);
            yield return new CodeInstruction(OpCodes.Box, StateType);
            yield return new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(PvpSpace), nameof(Translate)));
            yield return new CodeInstruction(OpCodes.Unbox_Any, StateType);
            yield return new CodeInstruction(OpCodes.Starg_S, (byte)1);
            bool first = true;
            foreach (var instruction in instructions)
            {
                if (first) instruction.labels.Add(skip);
                first = false;
                yield return instruction;
            }
        }

        private static int translatingFrame = -1;
        private static bool translating;

        // Positions may need moving between centres: the PvP test with both ships (once a frame).
        private static bool Translating
        {
            get
            {
                if (translatingFrame != Time.frameCount)
                {
                    translatingFrame = Time.frameCount;
                    try { translating = Enabled; }
                    catch { translating = false; }
                }
                return translating;
            }
        }

        private static int moved, unknown;
        private static float nextTold;

        private static object Translate(object state)
        {
            try
            {
                int shift = (int)StateShift.GetValue(state);
                int ours = SimulationSpace.NNOJBJMFJPJ;
                if (shift == ours) return state;
                // The sender's skybox is over 45,000 units from its ship: just where the other ship is, once the
                // two are apart. Those states were left alone, and so dropped.
                bool skybox = ((byte)StateFlags.GetValue(state) & 8) != 0;
                if (!TryMove(shift, skybox ? unitToSkybox : unitToMeter, out var move)) { unknown++; return state; }
                StatePosition.SetValue(state, (Vector3)StatePosition.GetValue(state) + move);
                StateShift.SetValue(state, ours);
                moved++;
            }
            catch (Exception e)
            {
                if (toldOrigins.Add("translate:" + e.GetType().Name)) Plugin.Log.LogWarning("PvP: [space] a ship's position from the other centre: " + e);
            }
            return state;
        }

        // The host at impulse: its centre moves onto its ship every physics step, only the bodies near its course
        // are kept in step with it, and the game sends every state marked as not to be used (no flag 16). The
        // other crew, who aren't at impulse, then got nothing: their own ship and everything near it stopped. Each
        // state goes out instead as an offset from the centre we last published, worked out from where the body
        // really is, and marked as usable. (The host's own crew is at impulse with it and still drops them.)
        private static IEnumerable<CodeInstruction> Fill_Transpiler(IEnumerable<CodeInstruction> instructions, ILGenerator generator)
        {
            var refill = AccessTools.Method(typeof(PvpSpace), nameof(Refill));
            var atImpulse = AccessTools.PropertyGetter(typeof(PvpSpace), nameof(HostAtImpulse));
            foreach (var instruction in instructions)
            {
                if (instruction.opcode != OpCodes.Ret) { yield return instruction; continue; }
                // if (HostAtImpulse) *state = (State)Refill(this, (object)*state), ahead of each return.
                var skip = generator.DefineLabel();
                var first = new CodeInstruction(OpCodes.Call, atImpulse);
                first.labels.AddRange(instruction.labels);
                instruction.labels.Clear();
                instruction.labels.Add(skip);
                yield return first;
                yield return new CodeInstruction(OpCodes.Brfalse, skip);
                yield return new CodeInstruction(OpCodes.Ldarg_1);
                yield return new CodeInstruction(OpCodes.Ldarg_0);
                yield return new CodeInstruction(OpCodes.Ldarg_1);
                yield return new CodeInstruction(OpCodes.Ldobj, StateType);
                yield return new CodeInstruction(OpCodes.Box, StateType);
                yield return new CodeInstruction(OpCodes.Call, refill);
                yield return new CodeInstruction(OpCodes.Unbox_Any, StateType);
                yield return new CodeInstruction(OpCodes.Stobj, StateType);
                yield return instruction;
            }
        }

        private static int hostImpulseFrame = -1;
        private static bool hostImpulse;

        // This game is the host, at impulse, with a centre published to send from (once a frame).
        private static bool HostAtImpulse
        {
            get
            {
                if (hostImpulseFrame != Time.frameCount)
                {
                    hostImpulseFrame = Time.frameCount;
                    try { hostImpulse = hasPublished && Enabled && IsMaster && ImpulseOverride; }
                    catch { hostImpulse = false; }
                }
                return hostImpulse;
            }
        }

        private static object Refill(NetworkSectorBody body, object state)
        {
            try
            {
                byte flags = (byte)StateFlags.GetValue(state);
                if ((flags & 1) != 0) return state; // nothing to send
                var at = bodyPlace.GetValue(body) as SystemTransform;
                if (at == null || !(at.InSimulation || at.InSkybox)) return state;
                double scale = (flags & 8) != 0 ? unitToSkybox : unitToMeter;
                var offset = at.Position - publishedOrigin;
                StatePosition.SetValue(state, new Vector3((float)(offset.x / scale), (float)(offset.y / scale), (float)(offset.z / scale)));
                StateShift.SetValue(state, publishedId);
                StateFlags.SetValue(state, (byte)(flags | 16));
            }
            catch (Exception e)
            {
                if (toldOrigins.Add("refill:" + e.GetType().Name)) Plugin.Log.LogWarning("PvP: [space] a ship's position sent at impulse: " + e);
            }
            return state;
        }

        private static readonly AccessTools.FieldRef<SystemTransform, int> PlaceShift = AccessTools.FieldRefAccess<SystemTransform, int>("_shiftId");
        private static readonly AccessTools.FieldRef<SystemTransform, Vector3> Tracking = AccessTools.FieldRefAccess<SystemTransform, Vector3>("_trackingStartPosition");
        private static readonly AccessTools.FieldRef<SystemTransform, Vector3> NewTracking = AccessTools.FieldRefAccess<SystemTransform, Vector3>("_newTrackingStartPosition");
        private static readonly AccessTools.FieldRef<SystemTransform, bool> TrackingInSkybox = AccessTools.FieldRefAccess<SystemTransform, bool>("_trackingInSkybox");
        private static readonly AccessTools.FieldRef<SystemTransform, bool> ChangePending = AccessTools.FieldRefAccess<SystemTransform, bool>("_changeToApply");
        private static readonly AccessTools.FieldRef<SystemTransform, float> LastSync = AccessTools.FieldRefAccess<SystemTransform, float>("_lastSyncTime");

        private struct PlaceState
        {
            public bool Moved, Refused;
            public int OwnShift;
            public int TheirShift;
        }

        // A body's place (SystemTransform.Deserialize): its position is in the system's own terms, which needs
        // nothing, but the game only takes it with the same shift number, and its tracking start is an offset
        // from the sender's centre. Peeked at, taken as if it were ours, and the tracking start moved after.
        // On a game with its own space a body keeps number 0 until our first shift, which is also the host's first
        // number: the same number then, but not the same centre.
        private static void PlaceReceive_Prefix(SystemTransform __instance, PooledReader __0, out PlaceState __state)
        {
            __state = default(PlaceState);
            if (!Enabled || __0 == null) return;
            uint at = __0.LLPAKGEPJJP; // Pos
            byte flags = 0;
            int shift = 0;
            bool read = __0.ReadByte(ref flags) && (flags & 1) == 0 && __0.ReadInt(ref shift);
            __0.Seek(at);
            if (!read) return;
            int own = PlaceShift(__instance);
            bool sameNumber = shift == own;
            if (sameNumber && !(Separate && shift >> ActorShift != MyActor)) return;
            if (!TryOrigin(shift, out _))
            {
                if (!sameNumber) return; // dropped by the game
                __state = new PlaceState { Refused = true, OwnShift = own }; // from a centre we don't know: not as ours
                PlaceShift(__instance) = own ^ 0x40000000;
                return;
            }
            __state = new PlaceState { Moved = true, OwnShift = own, TheirShift = shift };
            PlaceShift(__instance) = shift;
        }

        private static void PlaceReceive_Postfix(SystemTransform __instance, float __1, PlaceState __state)
        {
            if (__state.Refused) { PlaceShift(__instance) = __state.OwnShift; return; }
            if (!__state.Moved) return;
            PlaceShift(__instance) = __state.OwnShift;
            if (LastSync(__instance) != __1) return; // not taken (old, or not placed yet)
            if (!TryMove(__state.TheirShift, TrackingInSkybox(__instance) ? unitToSkybox : unitToMeter, out var move)) return;
            NewTracking(__instance) += move;
            if (!ChangePending(__instance)) Tracking(__instance) = NewTracking(__instance);
        }

        // Hits and explosions (BaseCombatManager's messages from the host): where they happened is sent as a plain
        // position from the host's centre, with no shift number. On a game with its own space they were drawn that
        // far from our centre instead: off the ship that was hit. Moved from the host's newest centre into ours.
        private static bool hasHostCentre;
        private static Vector3d hostCentre;

        private static void FromHost(ref Vector3 position)
        {
            if (!Separate || !hasHostCentre) return;
            var delta = hostCentre - Origin;
            position += new Vector3((float)(delta.x / unitToMeter), (float)(delta.y / unitToMeter), (float)(delta.z / unitToMeter));
        }

        private static void Effect3_Prefix(ref Vector3 __3) => FromHost(ref __3); // Multicast_ExplosionResults
        private static void Effect2_Prefix(ref Vector3 __2) => FromHost(ref __2); // ExplosionImpactVisual, PayloadImpact, ExplosionSourceVisual
        private static void Phaser_Prefix(ref Vector3 __1, ref Vector3 __2) { FromHost(ref __1); FromHost(ref __2); } // from, to

        // ---- Our own centre ----------------------------------------------------------------------------

        // The host's centre and its ship's course: not ours. Read through (the object's data goes on after it).
        private static bool SpaceReceive_Prefix(PooledReader __0, ref bool __result)
        {
            if (!Separate) return true;
            bool any = false;
            __0.ReadBool(ref any);
            if (any)
            {
                int shift = 0;
                double d = 0;
                float f = 0;
                __0.ReadInt(ref shift);
                for (int i = 0; i < 6; i++) __0.ReadDouble(ref d);
                for (int i = 0; i < 4; i++) __0.ReadFloat(ref f);
            }
            __result = !__0.OKCBBENHIBC; // HasError
            return false;
        }

        // Shifting our centre as the host shifts its own: when our ship is far enough from it (applied the next
        // fixed update, as the host's are).
        private static void SpaceFixedUpdate_Postfix(SimulationSpace __instance)
        {
            if (!Enabled) return;
            bool separate = Separate;
            if (separate) NumberOwnShifts(__instance);
            PublishIfNew(__instance); // before the next shift is called for: the number and the centre still agree
            if (separate && !ImpulseOverride) checkShift.Invoke(__instance, null);
            if (IsMaster) FlyOtherShips(__instance);
        }

        // The host re-centres everyone on its ship after its impulse: not us.
        private static bool Resync_Prefix() => !Separate || ownResync;

        // ---- Impulse: the end-of-impulse handshake, per ship ------------------------------------------

        private static uint Hash(string name)
        {
            var manager = SyncPointManager.IEFBKOMBFGO;
            if (manager != null) return (uint)hash.Invoke(manager, new object[] { name });
            // Before there's a manager: the same hash, worked out on a throwaway one.
            var temp = (SyncPointManager)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(SyncPointManager));
            return (uint)hash.Invoke(temp, new object[] { name });
        }

        // Our ship's impulse sync points are named for it.
        private static void Sync_Prefix(ref string __0)
        {
            if (Separate && ImpulsePoints.Contains(__0)) __0 = __0 + " " + PvpShips.Mine;
        }

        private static void ClearSync_Prefix(ref string __0)
        {
            if (!Separate || !ImpulsePoints.Contains(__0)) return;
            __0 = __0 + " " + PvpShips.Mine;
            resyncedThisImpulse = false;
        }

        // Our crew is through the impulse: re-centre on our own ship, as the host does everyone on its own.
        private static void Sync_Postfix(string __0, bool __result)
        {
            if (!Separate || !__result || resyncedThisImpulse || __0 != ImpulsePoints[0] + " " + PvpShips.Mine) return;
            resyncedThisImpulse = true;
            var space = Space;
            var here = space == null ? null : playerShipTransform.GetValue(space) as SystemTransform;
            if (here == null) return;
            ownResync = true;
            try
            {
                resync.Invoke(space, new object[] { here.Position });
                pendingShiftId.SetValue(space, MyActor << ActorShift); // the game's re-centre starts the count again at 0: ours
            }
            finally { ownResync = false; }
            Plugin.Log.LogInfo("PvP: impulse over, this crew's space re-centred on its own ship");
        }

        private static void Reached_Prefix(int __1) => reachedHash = (uint)__1;

        private static void Reached_Postfix() => reachedHash = 0;

        // Who an impulse sync point waits for: the host's ship's players for its own (plain names), that
        // ship's for a ship's named one.
        private static bool AllSynced_Prefix(object __0, ref bool __result)
        {
            if (!Enabled) return true;
            // Asked outside a player's report too (a player disconnecting: SyncPointManager.OnPlayerDisconnected),
            // with no hash at hand: the point's own, from the list.
            uint hash = reachedHash != 0 ? reachedHash : HashOf(__0);
            if (!pointShip.TryGetValue(hash, out var ship)) return true;
            ship = ship == "" ? HostShip : ship;
            var synced = Traverse.Create(__0).Field("PlayersSynced").GetValue<IList>();
            __result = PvpShips.AllPlayers.Where(p => PvpShips.Of(p) == ship).All(p => synced != null && synced.Contains(p));
            return false;
        }

        private static uint HashOf(object point)
        {
            var manager = SyncPointManager.IEFBKOMBFGO;
            if (point == null || manager == null || !(syncPoints.GetValue(manager) is IDictionary points)) return 0;
            foreach (DictionaryEntry entry in points)
                if (ReferenceEquals(entry.Value, point)) return (uint)entry.Key;
            return 0;
        }

        // A sync point not reached by everyone within the time-out (120 s) has the host kick every player in the room
        // who isn't on its list (SyncPointManager.BatchUpdate). A ship's own impulse point is only ever reached by
        // that ship's crew, so one slow or dropped player had the whole other crew kicked. The other ship's players
        // are noted as dealt with on each ship's point, so only the crew it waits for can be kicked.
        private static void Kick_Prefix(SyncPointManager __instance)
        {
            if (!Enabled || !IsMaster || !(syncPoints.GetValue(__instance) is IDictionary points)) return;
            foreach (var pair in pointShip)
            {
                if (!points.Contains(pair.Key)) continue;
                var point = points[pair.Key];
                var kicked = point == null ? null : Traverse.Create(point).Field("PlayersKicked").GetValue<IList>();
                if (kicked == null) continue;
                string ship = pair.Value == "" ? HostShip : pair.Value;
                foreach (var player in PvpShips.AllPlayers)
                    if (PvpShips.Of(player) != ship && !kicked.Contains(player)) kicked.Add(player);
            }
        }

        // The host ends the other ship's impulse when its crew is through (as it waits for its own crew for its own).
        private static readonly AccessTools.FieldRef<ImpulseManager, BaseSpacecraft> ImpulseShip =
            AccessTools.FieldRefAccess<ImpulseManager, BaseSpacecraft>("JCIEFGHGMMP");

        private static void Impulse_Prefix(ImpulseManager __instance, out bool? __state)
        {
            __state = null;
            if (!Enabled || !IsMaster) return;
            var ship = ImpulseShip(__instance) as PlayerSpacecraft;
            var space = Space;
            if (ship == null || space == null || ReferenceEquals(ship, playerShip.GetValue(space))) return;
            string letter = PvpPrototype.ShipOf("A") == ship ? "A" : PvpPrototype.ShipOf("B") == ship ? "B" : null;
            if (letter == null) return;
            __state = getCooldownSynced.Invoke(null, null) is true;
            setCooldownSynced.Invoke(null, new object[] { CrewThrough(letter) });
        }

        private static Exception Impulse_Finalizer(bool? __state, Exception __exception)
        {
            if (__state.HasValue) setCooldownSynced.Invoke(null, new object[] { __state.Value });
            return __exception;
        }

        private static bool CrewThrough(string letter)
        {
            if (!PvpShips.AllPlayers.Any(p => PvpShips.Of(p) == letter)) return true; // no players aboard: nothing to wait for
            var manager = SyncPointManager.IEFBKOMBFGO;
            if (manager == null || !(syncPoints.GetValue(manager) is IDictionary points)) return false;
            var point = points[Hash(ImpulsePoints[1] + " " + letter)];
            return point != null && Traverse.Create(point).Field("Synced").GetValue<bool>();
        }

        // ---- Impulse: the host flies the other ship, and tells its crew where it is ---------------------

        private static float nextTrack;

        // The other ship's engines and impulse manager (each player ship's), or nulls.
        private sealed class OtherShip
        {
            public string Letter;
            public PlayerSpacecraft Ship;
            public object Engines;
            public ImpulseManager Impulse;
        }

        private static IEnumerable<OtherShip> OtherShips(object space)
        {
            foreach (var letter in new[] { "A", "B" })
            {
                var ship = PvpPrototype.ShipOf(letter);
                if (ship == null || ReferenceEquals(ship, playerShip.GetValue(space))) continue;
                var engines = Traverse.Create(ship).Property("GCOAODPDBEI").GetValue();
                var impulse = engines == null ? null : Traverse.Create(engines).Property("POLCIGDAIKK").GetValue<ImpulseManager>();
                if (impulse != null) yield return new OtherShip { Letter = letter, Ship = ship, Engines = engines, Impulse = impulse };
            }
        }

        private static readonly Dictionary<string, ImpulsePhase> lastPhase = new Dictionary<string, ImpulsePhase>();

        // Each physics step: the other ship along its course, as SimulationSpace.FixedUpdate does the host's.
        private static void FlyOtherShips(SimulationSpace space)
        {
            foreach (var other in OtherShips(space))
            {
                var phase = other.Impulse.KANLFOJDHPL; // CurrentPhase
                if (phase != ImpulsePhase.Deactivated && phase != ImpulsePhase.Cooldown)
                {
                    Traverse.Create(other.Engines).Method("UpdateImpulse").GetValue();
                    // The game's impulse step puts the ship it moves at the centre of space (its body at zero, tracked
                    // from zero): right for the ship space is centred on, not for this one. Its body stayed there
                    // after the impulse, beside the host's ship, on every game, while maps and range checks had it
                    // where it really was. Back to where it is from our centre, and into the right layer for it.
                    var at = other.Ship.ALPAOOKFIEE; // systemTransform
                    if (at != null)
                    {
                        resetTracking.Invoke(at, new object[] { false });
                        SimulationSpace.SystemTransformMoved(at);
                    }
                }
                // Its impulse over: its sync points are cleared here as the game clears the host's ship's own. Left,
                // they still read "everyone's through" at its next impulse, which the host then ended without
                // waiting for its crew.
                lastPhase.TryGetValue(other.Letter, out var before);
                if (phase == ImpulsePhase.Deactivated && before != ImpulsePhase.Deactivated)
                {
                    var manager = SyncPointManager.IEFBKOMBFGO;
                    if (manager != null)
                        foreach (var name in ImpulsePoints) manager.ClearSyncPoint(name + " " + other.Letter);
                }
                lastPhase[other.Letter] = phase;
            }
        }

        // Where it is, to its crew, while it's at impulse.
        private static void SendTracks()
        {
            var space = Space;
            if (space == null) return;
            foreach (var other in OtherShips(space))
            {
                string letter = other.Letter;
                var ship = other.Ship;
                if (other.Impulse.KANLFOJDHPL == ImpulsePhase.Deactivated) continue;
                var crew = PvpShips.AllPlayers.Where(p => PvpShips.Of(p) == letter).Select(PvpShips.Actor).Where(a => a != MyActor).ToArray();
                if (crew.Length == 0) continue;
                var at = ship.ALPAOOKFIEE; // systemTransform
                var rot = at.Rotation;
                NDIOGIGMPBH.RaiseEvent(TrackEvent, new object[] { letter, at.Position.x, at.Position.y, at.Position.z, rot.x, rot.y, rot.z, rot.w },
                    false, new CGJCFMCOBMJ { TargetActors = crew });
            }
        }

        private static readonly Type ShipStateType = AccessTools.Inner(typeof(SimulationSpace), "CBAACGKKEDM");
        private static readonly MethodInfo TimeInSeconds = AccessTools.Method(AccessTools.TypeByName("SVR.Network.GFFJGHDGIFB"), "TimeInSeconds"); // NetworkTime

        private static double NetworkTime() => TimeInSeconds?.Invoke(null, null) is double t ? t : Time.realtimeSinceStartup;

        // Our ship's course, from the host: followed as the game follows the host's ship's.
        private static void OnEvent(byte code, object content, int sender)
        {
            if (code != TrackEvent || !Separate || !(content is object[] track) || track.Length != 8 || !(track[0] is string letter) || letter != PvpShips.Mine) return;
            var space = Space;
            if (space == null) return;
            try
            {
                var position = new Vector3d((double)track[1], (double)track[2], (double)track[3]);
                var rotation = new Quaternion((float)track[4], (float)track[5], (float)track[6], (float)track[7]);
                var state = Activator.CreateInstance(ShipStateType, NetworkTime() + 0.01); // ShipState, as SimulationSpace records the host's
                AccessTools.Field(ShipStateType, "Pos").SetValue(state, position);
                AccessTools.Field(ShipStateType, "Rot").SetValue(state, rotation);
                recordState.Invoke(masterStates.GetValue(space), new object[] { state });
                var ship = playerShip.GetValue(space) as PlayerSpacecraft;
                var engines = ship == null ? null : Traverse.Create(ship).Property("GCOAODPDBEI").GetValue();
                var impulse = engines == null ? null : Traverse.Create(engines).Property("POLCIGDAIKK").GetValue<ImpulseManager>();
                if (impulse != null && impulse.HHBBMNCINCA) masterImpulsePosition.SetValue(space, position); // IsOperating
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("PvP: our ship's impulse course: " + e.Message);
            }
        }
    }
}
