using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Sector;
using Sector.Spacecraft;
using StbcRevival.Missions;
using UnityEngine;
using Team = Sector.DGGJOECIFAF;
using Category = Sector.HHHDDNLEDBN;

namespace StbcRevival
{
    /// <summary>
    /// Player vs player, phase 1 (the PvP test mission): two player ships in one sector, each player's game on
    /// its own. The game assumes one player ship; these patches keep a second one from taking over:
    ///   - Binding: every machine announces a newly spawned player ship (SectorSpawnManager.CJDNEDMKCJJ sends
    ///     "player ship spawned", INPOODEDFLG) and some fifteen systems (bridge, consoles, camera, nav map...)
    ///     take the last one announced as theirs. The second ship ("PvP B") is announced as an ordinary ship
    ///     instead, unless you're on it (PvpShips: the first player to join after the host), when it's announced after the first.
    ///   - The other ship's own crew logic (USSAegisCrew, which acts through the bridge's consoles, so on your
    ///     ship) is switched off, as are its replies to ship-wide events (subsystem messages, mission warps,
    ///     probe launches) and its throttle's hold on the helm's slider.
    ///   - Teams: hostility is "not Federation", so the second ship is Klingon; players on it see the teams
    ///     swapped (their own ship Federation, the first one Klingon). The host's simulation sees the real
    ///     teams (the host is on the first ship), and the teams sent to other players are always the real ones.
    ///   - The targeting panel's category: another player ship is an enemy, yours is yours.
    ///   - Map icons: both player ships are targetable by every station (the mission sets it, for the other
    ///     crew's maps), but your own ship's icon still can't be selected on yours.
    ///   - "Is it a player ship?" checks that mean "is it my ship" (the map's own-ship icon, which can't be
    ///     selected; the viewscreen's target display; the engine and warp core's player-only sounds, such as
    ///     the impulse loop, played to the whole bridge) are true only for your own ship (PlayerShipChecks).
    ///   - One-per-game parts of a player ship (PlayerSpacecraftSoundManager, which music and crew sounds go
    ///     through, and the like) take over when a ship is made (Awake): the other ship's are handed back to
    ///     yours, so they don't go silent when it's destroyed.
    ///   - The tactical target panel shows shields and hull only for AI ships: also for the other player ship.
    ///   - A destroyed player ship doesn't explode (only AI ships do, AgentShip.OnHideShip): the other one does
    ///     here, with its ShipFX's explosion, and disappears.
    /// Only while the PvP test mission runs.
    /// </summary>
    internal static class PvpPrototype
    {
        internal const string ShipBName = "PvP B";

        /// <summary>The player ship this game is on, or null outside the PvP test.</summary>
        internal static PlayerSpacecraft Bound { get; private set; }

        private static TargetInfoComponent boundInfo;
        private static bool serializing;
        private static int activeFrame = -1;
        private static bool active;
        private static readonly Dictionary<TargetableComponent, PlayerSpacecraft> shipOf = new Dictionary<TargetableComponent, PlayerSpacecraft>();
        private static readonly HashSet<PlayerSpacecraft> others = new HashSet<PlayerSpacecraft>();
        private static readonly HashSet<PlayerSpacecraft> exploded = new HashSet<PlayerSpacecraft>();
        private const BindingFlags Statics = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        private static readonly AccessTools.FieldRef<TargetInfoComponent, Team> TeamField =
            AccessTools.FieldRefAccess<TargetInfoComponent, Team>("<BEJOMHEMMLD>k__BackingField"); // behind get_TeamID

        // The ship's replies to ship-wide events: subsystem damaged / destroyed / repaired / at minimum or
        // maximum power (bridge messages), probe launch, warp-effect end, mission warp.
        private static readonly string[] ShipEventHandlers =
        {
            "HCCIGJCMAKL", "BOAPPLHKHFP", "OPMBGEHIDBD", "NEBNOAFFOJP", "NDBKDBOMAJB", "NEPBADGDJBJ", "AEIHFBMCKMD", "GCLCHPJHNNK",
        };

        /// <summary>The PvP test mission is running (or about to): checked once a frame.</summary>
        internal static bool Active
        {
            get
            {
                if (activeFrame != Time.frameCount)
                {
                    activeFrame = Time.frameCount;
                    try { active = RevivalMissions.Selected == typeof(PvpTestSequence); }
                    catch { active = false; }
                }
                return active;
            }
        }

        private static bool OnShipB => PvpShips.Mine == "B";

        internal static Team RawTeam(TargetInfoComponent info) => TeamField(info);

        internal static void Patch(Harmony harmony)
        {
            var announce = AccessTools.Method(typeof(SectorSpawnManager), "CJDNEDMKCJJ", new[] { typeof(SectorBody) });
            if (announce == null)
            {
                Plugin.Log.LogWarning("PvP: SectorSpawnManager's ship announcement wasn't found; PvP test off");
                return;
            }
            harmony.Patch(announce, prefix: new HarmonyMethod(typeof(PvpPrototype), nameof(Announce_Prefix)));
            foreach (var name in ShipEventHandlers)
            {
                var handler = AccessTools.Method(typeof(PlayerSpacecraft), name);
                if (handler == null) Plugin.Log.LogWarning($"PvP: PlayerSpacecraft.{name} not found");
                else harmony.Patch(handler, prefix: new HarmonyMethod(typeof(PvpPrototype), nameof(OwnShipOnly_Prefix)));
            }
            var throttle = AccessTools.Method(typeof(PlayerSpacecraft), "Multicast_SetThrottleAndPower");
            if (throttle != null)
                harmony.Patch(throttle, prefix: new HarmonyMethod(typeof(PvpPrototype), nameof(Throttle_Prefix)),
                    postfix: new HarmonyMethod(typeof(PvpPrototype), nameof(Throttle_Postfix)));
            var team = AccessTools.PropertyGetter(typeof(TargetInfoComponent), "DGGJOECIFAF");
            var serialize = AccessTools.Method(typeof(TargetInfoComponent), "OnPhotonSerializeView");
            if (team != null && serialize != null)
            {
                harmony.Patch(team, postfix: new HarmonyMethod(typeof(PvpPrototype), nameof(Team_Postfix)));
                harmony.Patch(serialize, prefix: new HarmonyMethod(typeof(PvpPrototype), nameof(Serialize_Prefix)),
                    finalizer: new HarmonyMethod(typeof(PvpPrototype), nameof(Serialize_Finalizer)));
            }
            var category = AccessTools.Method(typeof(TargetableComponent), "GetCategory");
            if (category != null) harmony.Patch(category, postfix: new HarmonyMethod(typeof(PvpPrototype), nameof(Category_Postfix)));
            var selectable = AccessTools.Method(typeof(MapIcon), "ACAGOGEPCCE");
            if (selectable != null) harmony.Patch(selectable, postfix: new HarmonyMethod(typeof(PvpPrototype), nameof(Selectable_Postfix)));
            var cameras = AccessTools.GetDeclaredMethods(typeof(CameraManager)).FirstOrDefault(m => m.Name == "ILKCJBGLJPI");
            if (cameras == null) Plugin.Log.LogWarning("PvP: CameraManager.ILKCJBGLJPI not found; a second bound ship's viewscreen draws over the first's");
            else harmony.Patch(cameras, prefix: new HarmonyMethod(typeof(PvpPrototype), nameof(Cameras_Prefix)),
                postfix: new HarmonyMethod(typeof(PvpPrototype), nameof(Cameras_Postfix)));
            var heading = AccessTools.Method(typeof(NavMapIcon), "GICLGFHINDB");
            if (heading == null) Plugin.Log.LogWarning("PvP: NavMapIcon.GICLGFHINDB not found; the other ship's map icon turns with yours");
            else harmony.Patch(heading, postfix: new HarmonyMethod(typeof(PvpPrototype), nameof(Heading_Postfix)));
            PatchPlayerShipChecks(harmony);
            PvpConsoles.Patch(harmony);
            PvpRoles.Patch(harmony);
            PvpRelay.Patch(harmony);
            PvpSpace.Patch(harmony);
            // Each on its own: one failing (a game name not found) must not stop the rest, the menu's PVP among them.
            foreach (var part in new KeyValuePair<string, Action<Harmony>>[]
            {
                new KeyValuePair<string, Action<Harmony>>("load chain log", PvpSpawnDiag.Patch),
                new KeyValuePair<string, Action<Harmony>>("bridge views", PvpBridgeViews.Patch),
                new KeyValuePair<string, Action<Harmony>>("local bridge", PvpLocalBridge.Patch),
                new KeyValuePair<string, Action<Harmony>>("transporter and hacking", PvpDistributed.Patch),
                new KeyValuePair<string, Action<Harmony>>("sounds", PvpSounds.Patch),
                new KeyValuePair<string, Action<Harmony>>("console state", PvpConsoleState.Patch),
                new KeyValuePair<string, Action<Harmony>>("crew menus", PvpCrewMenu.Patch),
                new KeyValuePair<string, Action<Harmony>>("warp map", PvpWarpMap.Patch),
                new KeyValuePair<string, Action<Harmony>>("network IDs", PvpViewIds.Patch),
                new KeyValuePair<string, Action<Harmony>>("one-ship rules", PvpOneShip.Patch),
                new KeyValuePair<string, Action<Harmony>>("ship B's crew bots", PvpCrewBots.Patch),
            })
            {
                try { part.Value(harmony); }
                catch (Exception e) { Plugin.Log.LogError($"PvP: {part.Key} couldn't be set up: {e}"); }
            }
            PvpLobby.Patch(harmony);
            PvpShipChoice.Patch(harmony);
            var consoleAI = AccessTools.Method(typeof(AI.USSAegisCrew), "IsConsoleAI");
            var crewVoice = AccessTools.Method(typeof(AI.USSAegisCrew), "CrewbotPlayVO");
            if (crewVoice == null) Plugin.Log.LogWarning("PvP: USSAegisCrew.CrewbotPlayVO not found; the other ship's crew calls out its status on your bridge");
            else harmony.Patch(crewVoice, prefix: new HarmonyMethod(typeof(PvpPrototype), nameof(CrewVoice_Prefix)));
            if (consoleAI == null) Plugin.Log.LogWarning("PvP: USSAegisCrew.IsConsoleAI not found");
            else harmony.Patch(consoleAI, postfix: new HarmonyMethod(typeof(PvpPrototype), nameof(ConsoleAI_Postfix)));
            foreach (var name in new[] { "OPGMKEGJFIP", "FBNPCAFBGCH" }) // the target's details: TNG / Aegis, original series
            {
                var panel = AccessTools.Method(typeof(TacticalTargetUI), name);
                if (panel == null) Plugin.Log.LogWarning($"PvP: TacticalTargetUI.{name} not found");
                else harmony.Patch(panel, postfix: new HarmonyMethod(typeof(PvpPrototype), nameof(TargetPanel_Postfix)));
            }
        }

        // A player ship spawned: the first ship always binds (as the game does); the second binds only for
        // players on it, and for everyone else is announced as an ordinary ship (next frame's end, as the game's).
        private static bool Announce_Prefix(SectorSpawnManager __instance, SectorBody __0)
        {
            if (!(__0 is PlayerSpacecraft ship)) return true;
            if (!Active)
            {
                if (PvpLobby.InPvpRoom)
                    Plugin.Log.LogInfo($"PvP: [load] player ship '{ship.ALPAOOKFIEE?.BaseName ?? ship.name}' arrived, but the PvP test is off here (room mission '{RevivalBriefing.RoomSelection() ?? "none"}'): the game's own handling");
                return true;
            }
            string name = ship.ALPAOOKFIEE?.BaseName ?? "";
            bool shipB = name.StartsWith(ShipBName, StringComparison.Ordinal);
            if (!shipB || OnShipB)
            {
                Bind(ship);
                Plugin.Log.LogInfo($"PvP: on {(shipB ? ShipBName : "the first player ship")} ('{name}')");
                return true;
            }
            Plugin.Log.LogInfo($"PvP: '{name}' is the other player's ship");
            Detach(ship);
            __instance.StartCoroutine(AnnounceAsBody(ship));
            return false;
        }

        private static IEnumerator AnnounceAsBody(SectorBody body)
        {
            yield return new WaitForEndOfFrame();
            if (body == null) yield break;
            CIFDOFLFGEA.Send(new JJKIHDENJCK(body));
            if (body is PlayerSpacecraft other && Letter(other) == "B") PvpConsoles.BindCopies(other);
            HandBackSingletons(body as PlayerSpacecraft);
            yield return null; // and once more after Start
            HandBackSingletons(body as PlayerSpacecraft);
        }

        // The other ship's components that made themselves the game's one instance (a static of their own type,
        // set in Awake): that instance is your ship's again.
        private static void HandBackSingletons(PlayerSpacecraft other)
        {
            if (other == null || Bound == null || other == Bound) return;
            var handed = new List<string>();
            foreach (var part in other.GetComponentsInChildren<MonoBehaviour>(true))
            {
                if (part == null) continue;
                var own = Bound.GetComponentInChildren(part.GetType(), true);
                if (own == null) continue;
                for (var type = part.GetType(); type != null && type != typeof(MonoBehaviour); type = type.BaseType)
                {
                    foreach (var property in type.GetProperties(Statics))
                    {
                        try
                        {
                            if (!property.PropertyType.IsInstanceOfType(part) || property.GetIndexParameters().Length > 0) continue;
                            var setter = property.GetSetMethod(true);
                            if (setter == null || !ReferenceEquals(property.GetValue(null, null), part)) continue;
                            setter.Invoke(null, new object[] { own });
                            handed.Add(property.DeclaringType.Name);
                        }
                        catch (Exception) { } // a getter that can't run now: not a singleton we need
                    }
                    foreach (var field in type.GetFields(Statics))
                    {
                        if (field.IsLiteral || field.IsInitOnly || !field.FieldType.IsInstanceOfType(part) || !ReferenceEquals(field.GetValue(null), part)) continue;
                        field.SetValue(null, own);
                        handed.Add(field.DeclaringType.Name);
                    }
                }
            }
            if (handed.Count > 0) Plugin.Log.LogInfo($"PvP: handed back to your ship: {string.Join(", ", handed.ToArray())}");
        }

        private static void Bind(PlayerSpacecraft ship)
        {
            if (Bound != null && Bound != ship && Letter(Bound) != Letter(ship) && Letter(ship) == PvpShips.Mine) PvpRebind.Rebound(Bound, ship);
            if (Bound != null && Bound != ship) Detach(Bound);
            Bound = ship;
            others.Remove(ship);
            boundInfo = ship.GetTargetInfo() as TargetInfoComponent;
            shipOf.Clear();
            var crew = ship.GetComponent<AI.USSAegisCrew>();
            if (crew != null) crew.enabled = true;
        }

        private static bool wasOnBridge;

        // Leaving the bridge (for the briefing room, the main menu, anywhere): every reference to its ships, their
        // parts, consoles and crews let go. A destroyed Unity object still referenced keeps everything its fields
        // reach, so these would keep the last PvP mission's whole object graph alive (the PvP test stays on in a PvP
        // room's briefing room, so the clean-up when it's off never ran).
        private static void ForgetBridgeOnLeaving()
        {
            var manager = GamePhaseManager.IEFBKOMBFGO;
            bool onBridge = manager != null && manager.GetCurrentGamePhase() == typeof(GamePhase_Bridge);
            if (onBridge == wasOnBridge) return;
            wasOnBridge = onBridge;
            if (onBridge) { if (leavingHold) LetGoAfterLeaving(); return; }
            VoiceCommands.ForgetMaps(); // any mission, not only PvP
            // The other ship's players stay hidden while the bridge is still on screen: shown here, at the moment the
            // match ended, they appeared in your crew's seats for the last seconds before the lobby loaded (the losing
            // crew "beamed" onto the winner's bridge). They're let go once the lobby has loaded (HoldWhileLeaving).
            if (hiddenAvatars.Count > 0)
            {
                leavingHold = true;
                leavingSawLoad = false;
                leavingUntil = Time.unscaledTime + 20f;
            }
            Bound = null;
            boundInfo = null;
            shipOf.Clear();
            others.Clear();
            exploded.Clear();
            PvpScope.Forget();
            PvpRebind.Forget();
            PvpCrewMenu.Forget();
            PvpRouting.Forget();
            PvpDistributed.Forget();
            PvpConsoles.Forget();
            seatOf.Clear();
            toldShowing.Clear();
            Plugin.Log.LogInfo("PvP: off the bridge; its ships, consoles and crews let go");
        }

        private static bool leavingHold, leavingSawLoad;
        private static float leavingUntil;

        // After leaving the bridge: the bodies hidden there are held hidden (as they are, HoldHidden) until the next
        // level has loaded, when they've gone with the bridge; 20 seconds at most.
        private static void HoldWhileLeaving()
        {
            if (!leavingHold) return;
            bool loading = GameState.Loading();
            if (loading) leavingSawLoad = true;
            if ((leavingSawLoad && !loading) || Time.unscaledTime > leavingUntil) LetGoAfterLeaving();
        }

        // Whatever of them is still there is switched back on (a body the game kept for the lobby), and the rest forgotten.
        private static void LetGoAfterLeaving()
        {
            leavingHold = false;
            foreach (var renderer in heldRenderers) if (renderer != null) renderer.enabled = true;
            foreach (var canvas in heldCanvases) if (canvas != null) canvas.enabled = true;
            foreach (var held in heldColliders.Values)
                foreach (var collider in held) if (collider != null) collider.enabled = true;
            hiddenAvatars.Clear();
            heldColliders.Clear();
            StopHolding();
        }

        // Its crew logic off (OnDisable drops its event listeners and its updates).
        private static void Detach(PlayerSpacecraft ship)
        {
            var crew = ship.GetComponent<AI.USSAegisCrew>();
            if (crew != null) crew.enabled = false;
            others.Add(ship);
        }

        /// <summary>Each frame: the other ship explodes when its hull is gone.</summary>
        internal static void Update()
        {
            PvpRoles.Update();
            PvpRelay.Update();
            PvpLobby.Update();
            PvpShipChoice.Update();
            PvpLoadDiag.Update();
            PvpSeatDiag.Update();
            PvpRouteDiag.Update();
            PvpRebind.Update();
            ForgetBridgeOnLeaving();
            HoldWhileLeaving();
            if (!Active)
            {
                if (leavingHold) LetGoAfterLeaving();
                if (others.Count > 0 || exploded.Count > 0)
                {
                    others.Clear();
                    exploded.Clear();
                }
                if (hiddenAvatars.Count > 0) ShowAllAvatars();
                PvpScope.Reset();
                if (playerShipUnwatched) WatchPlayerShip(true);
                return;
            }
            PvpShips.Update();
            PvpConsoles.Update();
            PvpDistributed.Update();
            if (Time.unscaledTime >= nextAvatarCheck)
            {
                nextAvatarCheck = Time.unscaledTime + 0.5f;
                HideOtherShipsAvatars();
            }
            WatchHidden();
            DrawnBodiesReport();
            foreach (var ship in others)
            {
                if (ship == null || exploded.Contains(ship)) continue;
                var info = ship.GetTargetInfo();
                if (info == null || info.GBNCJMFFIDI > 0f) continue;
                exploded.Add(ship);
                bodiesReportAt = Time.unscaledTime + 3f;
                var crew = ship.GetComponent<AI.USSAegisCrew>();
                if (crew != null) crew.enabled = false;
                Explode(ship);
            }
            if (Time.unscaledTime >= nextCrewCheck)
            {
                nextCrewCheck = Time.unscaledTime + 1f;
                CrewTheOtherShip();
            }
        }

        // The game's player-ship watch (MissionManager.MonitorPlayerHealth, on from its Awake): off for the PvP test
        // (PvpTest), back on after it.
        private static bool playerShipUnwatched;
        private static readonly MethodInfo monitorPlayerHealth = AccessTools.Method(typeof(Mission.MissionManager), "set_MonitorPlayerHealth");

        internal static void WatchPlayerShip(bool watch)
        {
            var manager = UnityEngine.Object.FindObjectOfType<Mission.MissionManager>();
            playerShipUnwatched = !watch;
            if (manager == null || monitorPlayerHealth == null)
            {
                Plugin.Log.LogWarning("PvP: MissionManager.MonitorPlayerHealth not found; ship A's loss halts the PvP test and fails the mission");
                return;
            }
            monitorPlayerHealth.Invoke(manager, new object[] { watch });
            Plugin.Log.LogInfo($"PvP: the game's player-ship-lost failure {(watch ? "back on" : "off (either ship's loss ends the PvP test)")}");
        }

        private static float nextCrewCheck;
        private static readonly string[] CrewConsoleCaches = { "LMFOFJEALLE", "GELDBDOEIBN", "IJFDAJGLKLF", "BMOOIDNEGJD" };

        /// <summary>The player ship with that letter, while the PvP test runs.</summary>
        internal static PlayerSpacecraft ShipOf(string letter)
        {
            if (Bound != null && Letter(Bound) == letter) return Bound;
            return others.FirstOrDefault(s => s != null && Letter(s) == letter);
        }

        // The AI crew runs on the master client (the game's crew logic checks it). There the other ship's crew is
        // switched on with that ship's view on (PvpScope), its console caches cleared so it finds that ship's.
        private static void CrewTheOtherShip()
        {
            if (!PvpScope.Ready || !(Patches.PhotonNetworkType?.GetMethod("get_isMasterClient", BindingFlags.Public | BindingFlags.Static)?.Invoke(null, null) is bool master) || !master) return;
            if (Bound != null && Letter(Bound) == PvpShips.Mine) SetUpCrew(Bound.GetComponent<AI.USSAegisCrew>(), Letter(Bound));
            foreach (var ship in others)
            {
                if (ship == null || exploded.Contains(ship)) continue;
                var crew = ship.GetComponent<AI.USSAegisCrew>();
                if (crew == null || crew.enabled) continue;
                var letter = Letter(ship);
                if (PvpConsoles.Twin(Bridge.AGAFPEFMEGB) == null) continue; // the other set isn't loaded yet
                PvpScope.Run(letter, () =>
                {
                    foreach (var name in CrewConsoleCaches) AccessTools.Field(typeof(AI.USSAegisCrew), name)?.SetValue(crew, null);
                    SetUpCrew(crew, letter);
                    crew.enabled = true;
                });
                Plugin.Log.LogInfo($"PvP: ship {letter}'s AI crew on ({ship.ALPAOOKFIEE?.BaseName ?? ship.name})");
            }
        }

        // A crew sets itself up (GEFJIDCHAGC: its stations' blackboards and schedulers) when its ship drops out
        // of warp or the mission clears the crew. A PvP ship spawned in place never did: the captain's tactical
        // menu read its missing blackboard (CurrentTacticalTarget threw) and its tactical officer never fired.
        // Run with that ship's view on, as it reads the bridge's consoles and the crew order board, and only once
        // all three stations have their crew bot seated (it reaches for their hands). Done when its ready flag
        // (OEACLEGCMNJ, the setup's last step) is set. Ship B only: ship A, the game's own, gets set up by the
        // game (set up here first, its crew never raised shields or fought).
        private static void SetUpCrew(AI.USSAegisCrew crew, string letter)
        {
            if (letter != "B" || crew == null || crewSetUp == null || crewReady == null || (bool)crewReady.GetValue(crew)) return;
            bool ownBots = PvpCrewBots.ShipBHasBots();
            foreach (ConsoleBase console in new ConsoleBase[] { Bridge.KHFJCHHMFHN, Bridge.AGAFPEFMEGB, Bridge.LJFGEPOKONO })
                if (console == null || console.LPMMGGIAOCL == null || console.LPMMGGIAOCL.PawnObject == null
                    || (ownBots && !PvpCrewBots.IsShipBBot(console.LPMMGGIAOCL))) return; // its own bots seated (they're set up with it)
            try
            {
                crewSetUp.Invoke(crew, null);
                Plugin.Log.LogInfo($"PvP: ship {letter}'s AI crew set up");
            }
            catch (TargetInvocationException e)
            {
                if (crewSetUpFailed.Add(letter)) Plugin.Log.LogWarning($"PvP: ship {letter}'s AI crew setup failed (retrying): {e.InnerException}");
            }
        }

        private static readonly HashSet<string> crewSetUpFailed = new HashSet<string>();
        private static readonly MethodInfo crewSetUp = AccessTools.Method(typeof(AI.USSAegisCrew), "GEFJIDCHAGC");
        private static readonly FieldInfo crewReady = AccessTools.Field(typeof(AI.USSAegisCrew), "OEACLEGCMNJ");

        // The AI crew's consoles, by station (Captain has none: the AI never captains).
        private static readonly Dictionary<FLCHMJJDKDL, FieldInfo> crewConsoles = new Dictionary<FLCHMJJDKDL, FieldInfo>
        {
            [FLCHMJJDKDL.Tactical] = AccessTools.Field(typeof(AI.USSAegisCrew), "GELDBDOEIBN"),
            [FLCHMJJDKDL.Helm] = AccessTools.Field(typeof(AI.USSAegisCrew), "IJFDAJGLKLF"),
            [FLCHMJJDKDL.Engineering] = AccessTools.Field(typeof(AI.USSAegisCrew), "LMFOFJEALLE"),
        };

        /// <summary>"A" or "B": which of the two player ships this is.</summary>
        internal static string Letter(PlayerSpacecraft ship) =>
            (ship?.ALPAOOKFIEE?.BaseName ?? "").StartsWith(ShipBName, StringComparison.Ordinal) ? "B" : "A";

        // Stations are shared: one console per station on every game's bridge, holding whichever player chose
        // it, whatever their ship. For a ship's AI crew, a station held by a player on the other ship is empty,
        // so its bot works it (IsConsoleAI: no player, or a bot, and a bot assigned).
        private static void ConsoleAI_Postfix(AI.USSAegisCrew __instance, FLCHMJJDKDL __0, ref bool __result)
        {
            if (__result || !Active || !crewConsoles.TryGetValue(__0, out var field) || field == null) return;
            if (!(field.GetValue(__instance) is ConsoleBase console) || console.BJLCFFKCFFN == null || console.LPMMGGIAOCL == null) return;
            var player = console.FKKJLMLCKJI;
            if (player == null || player.AOMGCCGDJJC) return;
            var crewShip = __instance.GetComponent<PlayerSpacecraft>();
            if (PvpShips.Of(PvpShips.Player(player.NJNHJKEPFAK)) != Letter(crewShip)) __result = true;
        }

        private static readonly HashSet<NovaPlayerInfo> hiddenAvatars = new HashSet<NovaPlayerInfo>();
        private static float nextAvatarCheck;

        // Every game has one bridge, where every player in the room is seated at their station: players on the
        // other ship aren't drawn on yours (NJNHJKEPFAK: their actor number; AOLEJMABHPE: you; AOMGCCGDJJC: a bot).
        private static void HideOtherShipsAvatars()
        {
            // While on the bridge, whether or not your ship is still there: once it was destroyed this stopped, and
            // its crew saw the other ship's players in their seats until the match ended.
            if (Bound == null && !wasOnBridge) return;
            string mine = PvpShips.Mine;
            foreach (var player in Tracked.All<NovaPlayerInfo>())
            {
                if (player == null) continue;
                bool other;
                if (player.AOMGCCGDJJC)
                {
                    // A crew bot of the other ship's own (PvpCrewBots): hidden as its players are.
                    if (!PvpCrewBots.ShipBHasBots() || !(player.Station is NovaStation botStation)) continue;
                    other = PvpConsoles.IsCopy(botStation, true) != (mine == "B");
                    if (other) SetAvatarVisible(player, false);
                    if (other == hiddenAvatars.Contains(player)) continue;
                    if (!other) SetAvatarVisible(player, true);
                    if (other) hiddenAvatars.Add(player); else hiddenAvatars.Remove(player);
                    continue;
                }
                if (player.AOLEJMABHPE) { LogSeat(player, false); continue; } // you: only where you sit
                other = PvpShips.Of(PvpShips.Player(player.NJNHJKEPFAK)) != mine;
                LogSeat(player, other);
                if (other) SetAvatarVisible(player, false); // every time: the game may switch renderers back on
                if (other == hiddenAvatars.Contains(player)) continue;
                if (!other) SetAvatarVisible(player, true);
                if (other) hiddenAvatars.Add(player);
                else hiddenAvatars.Remove(player);
                Plugin.Log.LogInfo($"PvP: {player.FAJABLKBGHN} (actor {player.NJNHJKEPFAK}) is {(other ? "on the other ship: hidden" : "on your ship: shown")}");
            }
        }

        // Hidden players are checked twice a second, and something in the game switches their bodies back on in
        // between: players reported the destroyed ship's crew sitting in their own crew's seats from the explosion
        // to the end of the match, with nothing in the log (the once-a-match "drawn again" line had been used at the
        // start). So the hiding is also held right before every camera draws: whatever switched a hidden player's
        // renderers on during the frame, they're off again before anything is rendered.
        private static Camera.CameraCallback holdHidden;
        private static readonly List<Renderer> heldRenderers = new List<Renderer>();
        private static readonly List<Canvas> heldCanvases = new List<Canvas>();
        private static readonly List<UnityEngine.Object> heldPawns = new List<UnityEngine.Object>();
        private static int heldFrame = -1, backOnThisPeriod, backOnFrames;
        private static float nextBackOnReport;
        private static string backOnExample;

        private static void WatchHidden()
        {
            if (hiddenAvatars.Count > 0 && holdHidden == null)
            {
                holdHidden = HoldHidden;
                Camera.onPreCull += holdHidden;
            }
            else if (hiddenAvatars.Count == 0 && holdHidden != null) StopHolding();
            if (Time.unscaledTime < nextBackOnReport) return;
            nextBackOnReport = Time.unscaledTime + 30f;
            if (backOnThisPeriod > 0)
                Plugin.Log.LogInfo($"PvP: [seat] the other ship's players were switched back on {backOnThisPeriod} time(s) in {backOnFrames} frame(s) in the last 30 s (such as {backOnExample}): hidden again before each was drawn");
            backOnThisPeriod = backOnFrames = 0;
        }

        private static void StopHolding()
        {
            if (holdHidden != null) Camera.onPreCull -= holdHidden;
            holdHidden = null;
            heldRenderers.Clear();
            heldCanvases.Clear();
            heldPawns.Clear();
        }

        private static void HoldHidden(Camera camera)
        {
            if (heldFrame == Time.frameCount) return; // once a frame, before the first camera
            heldFrame = Time.frameCount;
            try
            {
                // The same bodies as last frame? (A player's body is made anew when they change seat.)
                int i = 0;
                bool same = true;
                foreach (var player in hiddenAvatars)
                {
                    if (player == null) continue;
                    foreach (var pawn in new UnityEngine.Object[] { player.VisualPawnObject, player.PawnObject })
                    {
                        if (i >= heldPawns.Count || !ReferenceEquals(heldPawns[i], pawn)) same = false;
                        i++;
                    }
                }
                if (!leavingHold && (!same || i != heldPawns.Count || Time.frameCount % 30 == 0)) // leaving: the bridge's bodies, as they were
                {
                    heldPawns.Clear();
                    heldRenderers.Clear();
                    heldCanvases.Clear();
                    foreach (var player in hiddenAvatars)
                    {
                        if (player == null) continue;
                        foreach (var pawn in new[] { player.VisualPawnObject, player.PawnObject })
                        {
                            heldPawns.Add(pawn);
                            if (pawn == null) continue;
                            heldRenderers.AddRange(pawn.GetComponentsInChildren<Renderer>(true));
                            heldCanvases.AddRange(pawn.GetComponentsInChildren<Canvas>(true));
                        }
                    }
                }
                int back = 0;
                foreach (var renderer in heldRenderers)
                    if (renderer != null && renderer.enabled)
                    {
                        renderer.enabled = false;
                        if (back++ == 0) backOnExample = renderer.name;
                    }
                foreach (var canvas in heldCanvases)
                    if (canvas != null && canvas.enabled) canvas.enabled = false;
                if (back > 0) { backOnThisPeriod += back; backOnFrames++; }
            }
            catch (Exception e)
            {
                if (toldShowing.Add(-1)) Plugin.Log.LogWarning("PvP: [seat] holding the other ship's players hidden: " + e.Message);
            }
        }

        // Three seconds after another ship blows up: every body still being drawn on this bridge, and whose it is. If
        // the destroyed ship's crew is seen after this change, this line names what is drawn (a player's body that
        // isn't among the ones we hide, or something else entirely).
        private static float bodiesReportAt = -1f;

        private static void DrawnBodiesReport()
        {
            if (bodiesReportAt < 0f || Time.unscaledTime < bodiesReportAt) return;
            bodiesReportAt = -1f;
            try
            {
                var owners = new Dictionary<Transform, string>();
                foreach (var player in Tracked.All<NovaPlayerInfo>())
                {
                    if (player == null) continue;
                    string who = $"{(player.AOMGCCGDJJC ? "bot " : "")}{player.FAJABLKBGHN} (ship {(player.AOMGCCGDJJC ? "?" : PvpShips.Of(PvpShips.Player(player.NJNHJKEPFAK)))}{(hiddenAvatars.Contains(player) ? ", hidden" : "")})";
                    foreach (var pawn in new[] { player.VisualPawnObject, player.PawnObject })
                        if (pawn != null) owners[pawn.transform] = who;
                }
                var drawn = new Dictionary<string, int>();
                foreach (var body in UnityEngine.Object.FindObjectsOfType<SkinnedMeshRenderer>())
                {
                    if (body == null || !body.enabled || !body.gameObject.activeInHierarchy) continue;
                    string owner = null;
                    for (var t = body.transform; t != null && owner == null; t = t.parent) owners.TryGetValue(t, out owner);
                    string key = owner ?? "nobody's: " + body.transform.root.name;
                    drawn[key] = drawn.TryGetValue(key, out int n) ? n + 1 : 1;
                }
                Plugin.Log.LogInfo("PvP: [seat] bodies drawn 3 s after a ship blew up (we crew ship " + PvpShips.Mine + "): "
                                   + (drawn.Count == 0 ? "none" : string.Join("; ", drawn.Select(d => $"{d.Key}: {d.Value} part(s)").ToArray())));
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("PvP: [seat] bodies drawn after a ship blew up: " + e.Message);
            }
        }

        private static readonly Dictionary<int, string> seatOf = new Dictionary<int, string>();
        private static readonly HashSet<int> toldShowing = new HashSet<int>();

        // Where each player sits (a ship A station or ship B's copy of it: both stand in the same place on the one
        // bridge, so an other-ship player not hidden sits in your crewmate's chair), logged when it changes; and,
        // once per player, an other-ship player whose body was drawn again (renderers back on) before this check
        // hid it. A ship B captain was seen on ship A's bridge, unable to work their own ship.
        private static void LogSeat(NovaPlayerInfo player, bool other)
        {
            int actor = player.NJNHJKEPFAK;
            var station = player.Station as NovaStation;
            string seat = station == null ? "no seat" : $"{station.name} ({(PvpConsoles.IsCopy(station) ? "ship B's" : "ship A's")}), console {(station.GHJLPNMIOAJ == null ? "none" : station.GHJLPNMIOAJ.name)}";
            if (!seatOf.TryGetValue(actor, out var was) || was != seat)
            {
                seatOf[actor] = seat;
                Plugin.Log.LogInfo($"PvP: [seat] {player.FAJABLKBGHN} (actor {actor}, crews ship {PvpShips.Of(PvpShips.Player(actor))}{(other ? ", the other ship" : "")}) sits at {seat}");
            }
            if (!other || toldShowing.Contains(actor)) return;
            var drawn = new List<string>();
            foreach (var pawn in new[] { player.VisualPawnObject, player.PawnObject })
                if (pawn != null)
                    foreach (var renderer in pawn.GetComponentsInChildren<Renderer>(true))
                        if (renderer.enabled) drawn.Add(renderer.name);
            if (drawn.Count == 0 || !hiddenAvatars.Contains(player)) return;
            toldShowing.Add(actor);
            Plugin.Log.LogWarning($"PvP: [seat] {player.FAJABLKBGHN} (the other ship) was being drawn again: {drawn.Count} renderers back on ({string.Join(", ", drawn.Take(8).ToArray())}); hidden again");
        }

        private static void ShowAllAvatars()
        {
            StopHolding(); // first: nothing switches them off again
            foreach (var player in hiddenAvatars)
                if (player != null) SetAvatarVisible(player, true);
            hiddenAvatars.Clear();
            heldColliders.Clear(); // those of players who have gone
        }

        // A hidden player's or bot's colliders, switched off with it and back on when it's shown. The captain's crew
        // menu in VR opens for the crew bot being looked at, the nearest one the view's ray hits
        // (LookAtSelection), and closes when another is: the other ship's bot for the same station sits unseen in
        // the same chair as yours, so the look went from one to the other and the menu closed before a station
        // could be picked. (The mouse's own boxes, "…_NonVRCrewBotCollider", are left as they are.)
        private static readonly Dictionary<NovaPlayerInfo, List<Collider>> heldColliders = new Dictionary<NovaPlayerInfo, List<Collider>>();

        private static void SetAvatarVisible(NovaPlayerInfo player, bool visible)
        {
            foreach (var pawn in new[] { player.VisualPawnObject, player.PawnObject })
                if (pawn != null)
                {
                    foreach (var renderer in pawn.GetComponentsInChildren<Renderer>(true)) renderer.enabled = visible;
                    foreach (var canvas in pawn.GetComponentsInChildren<Canvas>(true)) canvas.enabled = visible; // the name tag over their head
                    if (visible) continue;
                    foreach (var collider in pawn.GetComponentsInChildren<Collider>(true))
                    {
                        if (!collider.enabled || collider.name.EndsWith("NonVRCrewBotCollider", StringComparison.Ordinal)) continue;
                        collider.enabled = false;
                        if (!heldColliders.TryGetValue(player, out var held)) heldColliders[player] = held = new List<Collider>();
                        held.Add(collider);
                        if (toldShowing.Add(-2)) Plugin.Log.LogInfo("PvP: [seat] the other ship's players and bots can't be looked at or touched on your bridge either (their colliders are off while hidden)");
                    }
                }
            if (!visible || !heldColliders.TryGetValue(player, out var back)) return;
            foreach (var collider in back)
                if (collider != null) collider.enabled = true;
            heldColliders.Remove(player);
        }

        // As an AI ship's (AgentShip.OnHideShip, ShipFX.OnExplodingAction): its explosion where it was, then
        // nothing of it left to see or hit.
        private static void Explode(PlayerSpacecraft ship)
        {
            var fx = ship.GetComponentInChildren<ShipFX>(true);
            var model = fx == null ? null : AccessTools.Field(typeof(ShipFX), "_explosionModel").GetValue(fx) as GameObject;
            string source = "its own";
            if (model == null)
            {
                // The player ship's prefab may have none (the game never blows it up from outside).
                var stand = Resources.Load<GameObject>("Sector/Ships/Ship - D5 Cruiser");
                var standFx = stand == null ? null : stand.GetComponentInChildren<ShipFX>(true);
                model = standFx == null ? null : AccessTools.Field(typeof(ShipFX), "_explosionModel").GetValue(standFx) as GameObject;
                source = "a D5's";
            }
            // Where the ship is seen: the middle of its visible model (its transform may be elsewhere, in the
            // simulation's own space), facing the way its biggest piece does.
            var visible = ship.GetComponentsInChildren<Renderer>(false).Where(r => r.enabled && !(r is ParticleSystemRenderer)).ToArray();
            Vector3 position;
            Quaternion rotation;
            if (visible.Length > 0)
            {
                var bounds = visible[0].bounds;
                foreach (var r in visible) bounds.Encapsulate(r.bounds);
                position = bounds.center;
                rotation = visible.OrderByDescending(r => r.bounds.size.sqrMagnitude).First().transform.rotation;
            }
            else
            {
                var at = fx != null ? fx.transform : ship.transform;
                position = at.position;
                rotation = at.rotation;
            }
            foreach (var renderer in ship.GetComponentsInChildren<Renderer>(true)) renderer.enabled = false;
            foreach (var collider in ship.GetComponentsInChildren<Collider>(true)) collider.enabled = false;
            DropContact(ship);
            Died(ship);
            if (model == null)
            {
                Plugin.Log.LogInfo($"PvP: {ship.name} destroyed, no explosion found");
                return;
            }
            var boom = (GameObject)UnityEngine.Object.Instantiate(model, position, rotation);
            var space = SimulationSpace.BALGCFOKIPN;
            if (space != null) boom.transform.SetParent(space, true); // moves with the floating origin, as AI ships' do
            var debris = boom.GetComponent<ExplodedShipFX>();
            if (debris != null) debris.enabled = true;
            var camera = Camera.main;
            Plugin.Log.LogInfo($"PvP: {ship.ALPAOOKFIEE?.BaseName ?? ship.name} exploded ({source} explosion, ship FX {(fx != null ? "found" : "none")}) at {position}"
                + $" from {visible.Length} visible parts, {(camera != null ? Vector3.Distance(camera.transform.position, position).ToString("F0") : "?")} from the main camera,"
                + $" in {(space != null ? space.name : "the scene root")}");
        }

        // Off the sensors, as a removed body (SectorMap.LIPOCCLEEGM: out of its system's detectables and
        // targetables, so off every map, with the game's "lost contact").
        private static void DropContact(PlayerSpacecraft ship)
        {
            try
            {
                var map = UnityEngine.Object.FindObjectOfType<SectorMap>();
                var drop = AccessTools.Method(typeof(SectorMap), "LIPOCCLEEGM", new[] { typeof(SectorBody) });
                if (map == null || drop == null)
                {
                    Plugin.Log.LogWarning("PvP: the sector map wasn't found; the destroyed ship stays on the maps");
                    return;
                }
                drop.Invoke(map, new object[] { ship });
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("PvP: couldn't take the destroyed ship off the maps: " + (e.InnerException ?? e).Message);
            }
        }

        // What an AI ship's death sends (AgentShip.Die), which a player ship's never does (it ends the mission
        // instead): the nav maps drop their icon for it (NavMapManager.RemoveBody, only on this or an unspawn),
        // and the helm's and captain's target reticles let go of it. Off the nav map too, should a rebuild
        // after a warp list it again.
        private static readonly MethodInfo ShowOnNavMap = AccessTools.Method(typeof(SectorBody), "PMPGNBBGOLI"); // SetShowOnNavMap

        private static void Died(PlayerSpacecraft ship)
        {
            try
            {
                ShowOnNavMap?.Invoke(ship, new object[] { false });
                CIFDOFLFGEA.Send(new Sector.EEKAKKNBAIH(ship)); // BodyDiedEvent
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("PvP: couldn't tell the maps the ship has gone: " + e.Message);
            }
        }

        private static bool IsOther(PlayerSpacecraft ship) => Active && Bound != null && ship != Bound;

        /// <summary>The player ship this PC's crew is on (outside PvP, any player ship): its own sounds play on our bridge.</summary>
        internal static bool IsOwn(PlayerSpacecraft ship) => ship != null && !IsOther(ship);

        private static bool OwnShipOnly_Prefix(PlayerSpacecraft __instance) => !IsOther(__instance);

        // The other ship's AI crew (run on the master, PvpScope) called out its shields and systems aloud on your
        // bridge, its console messages already kept off. Its voice lines are played networked, to every game,
        // naming no ship: for now they're dropped at the source, so that ship's players don't hear them either.
        // The other ship's crew isn't heard on your bridge; its players hear it (PvpRelay).
        private static bool CrewVoice_Prefix(AI.USSAegisCrew __instance, string __0, object __1, float __2)
        {
            var ship = __instance.GetComponent<PlayerSpacecraft>();
            if (!IsOther(ship)) return true;
            PvpRelay.Voice(Letter(ship), __0, __1, __2);
            return false;
        }

        // Multicast_SetThrottleAndPower also moves the helm's throttle slider: not for the other ship.
        private static void Throttle_Prefix(PlayerSpacecraft __instance, out float __state)
        {
            __state = -1f;
            if (IsOther(__instance) && Bridge.AGAFPEFMEGB != null) __state = Bridge.AGAFPEFMEGB.KJLEFDENMNI.OJKPBPCBPMA;
        }

        private static void Throttle_Postfix(float __state)
        {
            if (__state >= 0f && Bridge.AGAFPEFMEGB != null) Bridge.AGAFPEFMEGB.KJLEFDENMNI.OJKPBPCBPMA = __state;
        }

        // On the second ship, its team and the Federation swap places (never while being sent).
        private static void Team_Postfix(ref Team __result)
        {
            if (serializing || boundInfo == null || !Active) return;
            var own = TeamField(boundInfo);
            if (own == Team.Federation) return;
            if (__result == own) __result = Team.Federation;
            else if (__result == Team.Federation) __result = own;
        }

        private static void Serialize_Prefix() => serializing = true;

        private static Exception Serialize_Finalizer(Exception __exception)
        {
            serializing = false;
            return __exception;
        }

        // Types whose "is PlayerSpacecraft" checks mean "is it the ship I'm on".
        private static readonly string[] PlayerShipChecks =
        {
            "MapIcon", "NavMapIcon", "UI.ViewscreenTargetingDisplay",
            "Sector.Spacecraft.Subsystems.SimpleEngineClient", "Sector.Spacecraft.Subsystems.SimpleWarpCoreClient",
        };

        private static readonly MethodInfo OwnShipOrNullMethod = AccessTools.Method(typeof(PvpPrototype), nameof(OwnShipOrNull));

        // Every method of those types with such a check: its "isinst PlayerSpacecraft" becomes OwnShipOrNull.
        private static void PatchPlayerShipChecks(Harmony harmony)
        {
            var transpiler = new HarmonyMethod(typeof(PvpPrototype), nameof(PlayerShipCheck_Transpiler));
            int patched = 0;
            foreach (var name in PlayerShipChecks)
            {
                var type = AccessTools.TypeByName(name);
                if (type == null)
                {
                    Plugin.Log.LogWarning($"PvP: {name} not found");
                    continue;
                }
                foreach (var method in AccessTools.GetDeclaredMethods(type))
                {
                    if (method.IsAbstract || method.ContainsGenericParameters || !ChecksPlayerShip(method)) continue;
                    try
                    {
                        harmony.Patch(method, transpiler: transpiler);
                        patched++;
                    }
                    catch (Exception e)
                    {
                        Plugin.Log.LogWarning($"PvP: {name}.{method.Name}: {e.Message}");
                    }
                }
            }
            Plugin.Log.LogInfo($"PvP: {patched} player-ship checks now mean your own ship");
        }

        private static bool ChecksPlayerShip(MethodBase method)
        {
            try
            {
                return PatchProcessor.ReadMethodBody(method).Any(op => op.Key == OpCodes.Isinst && (op.Value as Type) == typeof(PlayerSpacecraft));
            }
            catch
            {
                return false;
            }
        }

        private static IEnumerable<CodeInstruction> PlayerShipCheck_Transpiler(IEnumerable<CodeInstruction> code)
        {
            foreach (var instruction in code)
            {
                if (instruction.opcode == OpCodes.Isinst && (instruction.operand as Type) == typeof(PlayerSpacecraft))
                {
                    instruction.opcode = OpCodes.Call;
                    instruction.operand = OwnShipOrNullMethod;
                }
                yield return instruction;
            }
        }

        /// <summary>"as PlayerSpacecraft", except that in the PvP test another player's ship isn't one.</summary>
        public static PlayerSpacecraft OwnShipOrNull(object body)
        {
            var ship = body as PlayerSpacecraft;
            return ship != null && IsOther(ship) ? null : ship;
        }

        // Both player ships are targetable by every station (for the other crew's maps): not your own on yours.
        private static void Selectable_Postfix(MapIcon __instance, ref bool __result)
        {
            if (__result && Active && Bound != null && __instance.AJHKBDCEKPH == Bound) __result = false;
        }

        // A game on ship B binds ship A first (it spawns first), then its own: the camera manager wires each
        // announced ship's viewscreen camera rig in and adds two 3D-skybox copies of its cameras, and never
        // unwires the last. Before it takes the new ship: the old ship's rig off, its copies gone.
        private static void Cameras_Prefix(CameraManager __instance, object __0, out OrientExternalCamera __state)
        {
            __state = null;
            if (!Active) return;
            var traverse = Traverse.Create(__instance);
            var old = traverse.Field("PFHOOFGPFMM").GetValue<PlayerSpacecraft>();
            var next = Traverse.Create(__0).Field("playerShip").GetValue<PlayerSpacecraft>();
            if (old == null || next == null || old == next) return;
            var rig = traverse.Property("MGBMPOJIOEI").GetValue<GameObject>();
            var skyRig = traverse.Property("CCCAMMNGFLI").GetValue<GameObject>();
            var overlays = traverse.Property("GGICPOGHJLO").GetValue<Camera>();
            var skyOverlays = traverse.Property("ABHIJPHHDNG").GetValue<Camera>();
            __state = rig != null ? rig.GetComponent<OrientExternalCamera>() : null;
            if (rig != null) rig.SetActive(false);
            if (overlays != null) overlays.enabled = false;
            // The sky copy's occlusion proxy hangs off a root of its own (DetachOcclusionProxy): left behind, it
            // keeps masking the skybox where ship A's viewscreen faced, and the last frame shows through there.
            var skyProxy = skyRig != null ? proxyRoot.GetValue(skyRig.GetComponent<OrientExternalCamera>()) as Transform : null;
            if (skyProxy != null) UnityEngine.Object.Destroy(skyProxy.gameObject);
            if (skyRig != null) UnityEngine.Object.Destroy(skyRig);
            if (skyOverlays != null) UnityEngine.Object.Destroy(skyOverlays.gameObject);
            Plugin.Log.LogInfo($"PvP: {old.ALPAOOKFIEE?.BaseName ?? old.name}'s viewscreen cameras off for {next.ALPAOOKFIEE?.BaseName ?? next.name}'s");
        }

        // A rig is set up for your seat when you sit down (OrientExternalCamera.ODAGBFEIGPE): its pivot turned
        // to your station's view, and its bridge-shaped occlusion proxy drawn first, depth only. The new ship's
        // rig (and its sky copy) came after that, so its proxy showed as a ghost bridge over the viewscreen and
        // it looked out the wrong way: set them up as the old rig was, for the same player and view.
        private static void Cameras_Postfix(CameraManager __instance, OrientExternalCamera __state)
        {
            if (__state == null || seatRig == null) return;
            var player = seatPlayer.GetValue(__state) as PlayerInfo ?? NovaPlayerManager.IEFBKOMBFGO?.AJPNCBOKCLC;
            if (player == null) return;
            var traverse = Traverse.Create(__instance);
            foreach (var rig in new[] { traverse.Property("MGBMPOJIOEI").GetValue<GameObject>(), traverse.Property("CCCAMMNGFLI").GetValue<GameObject>() })
            {
                var orient = rig != null ? rig.GetComponent<OrientExternalCamera>() : null;
                if (orient == null || orient == __state) continue;
                viewMode.SetValue(orient, viewMode.GetValue(__state));
                seatRig.Invoke(orient, new object[] { player });
            }
            Plugin.Log.LogInfo($"PvP: viewscreen cameras set up for {player.name}'s seat");
        }

        private static readonly MethodInfo seatRig = AccessTools.Method(typeof(OrientExternalCamera), "ODAGBFEIGPE");
        private static readonly FieldInfo seatPlayer = AccessTools.Field(typeof(OrientExternalCamera), "HAMOMEFCFNB");
        private static readonly FieldInfo viewMode = AccessTools.Field(typeof(OrientExternalCamera), "EBDIIHHOPLO");
        private static readonly FieldInfo proxyRoot = AccessTools.Field(typeof(OrientExternalCamera), "IOEPFJFAPMG");

        // The nav map turns an icon by its ship's heading unless it's a player ship (yours sits under the map's
        // own rotation, which is your heading): the other player ship turns by its own, as an AI ship does.
        private static void Heading_Postfix(MapIcon __instance, ref bool __result)
        {
            if (!__result && __instance.AJHKBDCEKPH is PlayerSpacecraft ship && IsOther(ship)) __result = true;
        }

        // The target panel's shields and hull, as for an AI ship: the ship's target info (shield points of the
        // shield bubble, hull points), not the shield subsystem's own health (the system, not the bubble).
        private static void TargetPanel_Postfix(TacticalTargetUI __instance)
        {
            if (!Active || Bound == null || !(__instance._selectedTarget?.AHMPFHDGMKJ is PlayerSpacecraft ship) || !IsOther(ship)) return;
            if (!(ship.GetTargetInfo() is TargetInfoComponent info)) return;
            float shield = info.ENKDCAEBMIH <= 0f ? 0f : info.ICOKADECALG / info.ENKDCAEBMIH;
            float hull = info.EHMGJDHIMCJ <= 0f ? 0f : info.GBNCJMFFIDI / info.EHMGJDHIMCJ;
            PanelShows = $"shields {shield * 100f:F0}%, hull {hull * 100f:F0}%";
            bool original = (bool)AccessTools.Field(typeof(TacticalTargetUI), "_originalBridgeMode").GetValue(__instance);
            if (original) SetPanelText(__instance, "_tosTargetShieldDisplay", null, shield);
            else SetPanelText(__instance, "_shieldValueText", "_shieldValueTextTNG", shield);
            SetPanelText(__instance, "_hullValueText", "_hullValueTextTNG", hull);
        }

        /// <summary>What the target panel last showed for the other ship, for the PvP test's log.</summary>
        internal static string PanelShows { get; private set; } = "nothing yet";

        private static MethodInfo setText;

        // KHDFGIINMKJ.SetText(TextMeshProUGUI, string, TextMeshPro): the panel's text, Aegis or TNG.
        private static void SetPanelText(TacticalTargetUI panel, string field, string tngField, float fraction)
        {
            if (setText == null)
                setText = AccessTools.GetDeclaredMethods(AccessTools.TypeByName("KHDFGIINMKJ"))
                    .FirstOrDefault(m => m.Name == "SetText" && m.GetParameters().Length == 3 && m.GetParameters()[1].ParameterType == typeof(string));
            var text = AccessTools.Field(typeof(TacticalTargetUI), field)?.GetValue(panel);
            var tng = tngField == null ? null : AccessTools.Field(typeof(TacticalTargetUI), tngField)?.GetValue(panel);
            if (setText == null || (text == null && tng == null)) return;
            float percent = fraction * 100f;
            if (percent > 0f && percent < 1f) percent = 1f;
            setText.Invoke(null, new[] { text, $"{percent:F0} %", tng });
        }

        private static void Category_Postfix(TargetableComponent __instance, ref Category __result)
        {
            if (!Active || Bound == null) return;
            if (!shipOf.TryGetValue(__instance, out var ship))
                shipOf[__instance] = ship = __instance.GetComponentInParent<PlayerSpacecraft>();
            if (ship != null) __result = ship == Bound ? Category.Self : Category.Enemy;
        }
    }
}
