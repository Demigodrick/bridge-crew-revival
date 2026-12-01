// BriefingCards - was RollPatch.dll v0.2.233 (rocky.stbc.flight3d.roll).
// Briefing cards: station instruction PNGs on the briefing table.
// Gated by the F3D toggle (Flight3D.Enabled). Toggle off = vanilla, except the hotkey + ROLL rows (section 9).
// Merged into StbcRevival.dll (Revival 0.8.5); namespace and file name unchanged.
// BriefingCards — the briefing-room instruction cards (v0.2.210, v0.2.211 gate + flicker fix, v0.2.212 blocker diagnostic).
// Cleo's cards (helm-instruction.png, tactical-instruction.png,
// 2048x512, 4:1) perch on the top edge of the briefing table,
// resting on the silver metal lip, facing the player who sits in
// the correct seat. 8 copies: 2 stations (helm, tactical) x 4
// seat positions around the table. Each card is a flat plane with
// an unlit shader and alpha transparency. Only the card matching
// 3D MOVEMENT on AND the local player station AND seat is
// visible; the other seven stay hidden. They never overlap (one
// visible per client).
//
// Station comes from NovaRoleManager (FLCHMJJDKDL: Captain=0,
// Engineering=1, Helm=2, Tactical=3): the local player is helm
// when the player id assigned to Helm (CBBCCGMALMP.KLNDGCGHADM,
// public int) equals GetLocalPlayerID(). Compared by id value,
// never by PlayerInfo reference (the 210 log proves references
// flip). Both managers expose their singleton as IEFBKOMBFGO.
// v0.2.213: the array is NOT enough. NovaRoleManager clears the
// whole role array on every GamePhase_BriefingRoom entry (three
// listeners) and only refills it by role picks + master sync, so in
// a public lobby it can hold no entry for the local player (the
// 212 log: role=-, seat=hotkey, 3D MOVEMENT on, no card). The
// fallback is the local player's own pick, recorded by a postfix
// on NovaRoleManager.AssignPlayerRole (the single choke point: it
// always acts for the local player). The pick is used only while
// the array slot for that role is empty; if it holds someone else
// the pick is stale and must not resolve. Seat comes from the game's own check (ConsoleBase.
// IsValidForHotKeyInput on the console), with a Camera.main
// proximity fallback (nearest console within 2.5 m) if no console
// claims the player. Positions are computed from the table
// geometry (centre = average of the console positions) and logged,
// so Cleo can dial them in after the first flight.
using System;
using System.Collections.Generic;
using HarmonyLib;
using UnityEngine;

namespace Flight3D.RollPatch
{
    internal static class BriefingCards
    {
        // Card size: 4:1 ratio (2048x512 PNGs). Cleo dials in.
        private const float CardWidthM = 1.2f;
        private const float CardHeightM = 0.3f;
        // v0.2.216: the card sits this far BACK from the console
        // ring, onto the lip at the top edge of the table (the
        // green line Cleo drew). The 215 card sat 0.15 m beyond
        // the console, right in the seated player's face.
        // v0.2.217: back a little more (0.30 -> 0.45) - Cleo
        // 28 Nov ~01:59 EST, the 216 cards were still too close.
        // Card centre sits this far above the lip.
        private const float LipBackM = 0.45f;
        // v0.2.217: up a bit (0.22 -> 0.30) - Cleo 28 Nov
        // ~01:59 EST, the 216 cards sat too low on the lip.
        private const float CardLiftM = 0.30f;
        // v0.2.217: shift the card this far to the seated
        // player's RIGHT - Cleo 28 Nov ~01:59 EST, the 216
        // cards sat a little left of their station. Right is
        // the player's right while facing the table centre:
        // (-outDir.z, 0, outDir.x).
        private const float RightShiftM = 0.10f;
        // v0.2.218: rotate the card this far COUNTERCLOCKWISE
        // towards the seated player, about the card's own
        // vertical (Y) axis. Cleo 28 Nov ~02:22 EST: the 217
        // cards sit on the lip and read correctly, but are off
        // at an angle. 20 deg is Cleo's GUESS, he is not sure
        // it is 20 - this is the dial-in number, a one-line
        // change, and the anchor lines log it so the flight
        // can confirm whether 20 is right or needs adjusting.
        // Positive = counterclockwise seen from above, which
        // swings the card's right edge toward the player.
        private const float CardYawDeg = -25f;
        // The two cards at one seat are offset this far in depth so
        // they can never z-fight (only one is ever visible).
        private const float CardDepthGapM = 0.01f;
        // Camera-proximity seat fallback radius.
        private const float SeatProximityM = 2.5f;

        // The height the cards sit at (set with their positions), and the
        // gap between the two when both are shown.
        private static float _cardY;
        private static bool _cardYSet;
        private const float BothGapM = 0.02f;
        // The tutorial as one card, 2 x 2 (1 Dec 2026): Welcome and "Helm and Tactical, Upgraded" on top, Helm Specifics
        // and Tactical Specifics under them, cut from Cleo's two strips (each three 672 px panels, 14 px apart) into one
        // texture, and shown this wide (its height from the texture: about 0.91 m), bottom edge where the strips' was.
        private const float ComboWidthM = 1.2f;
        private const int PanelW = 672, PanelGap = 14;
        private static readonly int[] PanelX = { 2, 688, 1374 };

        // The cards are up for this stretch of 3D MOVEMENT being on (the one time they show).
        private static bool _tutorialThisTime;
        // The 2x2 tutorial goes after TutorialSeconds, or as soon as the game type (or the Revival mission) changes:
        // whoever is reading has had their minute, or the crew has moved on to choosing a mission.
        private const float TutorialSeconds = 60f;
        private static float _tutorialShownAt;
        private static string _tutorialMode;
        private static bool _tutorialEnded;

        private static bool TutorialSeen()
        {
            try { return StbcRevival.MergedConfig.Flight3DTutorialSeen != null && StbcRevival.MergedConfig.Flight3DTutorialSeen.Value; }
            catch { return false; }
        }

        private static void MarkTutorialSeen()
        {
            try
            {
                if (StbcRevival.MergedConfig.Flight3DTutorialSeen != null) StbcRevival.MergedConfig.Flight3DTutorialSeen.Value = true;
                RollPatch.LogLine("BRIEFING CARDS: shown for the first time; recorded ([Flight3D] TutorialSeen = true), not shown again.");
            }
            catch (Exception e) { RollPatch.LogLine("BRIEFING CARDS: could not record that the cards were shown (" + e.Message + "); they may show again."); }
        }

        private class CardSet
        {
            public ConsoleBriefingRoom console;
            public GameObject helm;
            public GameObject tactical;
            public int seatIndex;
            // v0.2.212: last blocking reason logged for this seat.
            public string lastBlocked;
        }

        private static readonly Dictionary<ConsoleBriefingRoom, CardSet> _sets =
            new Dictionary<ConsoleBriefingRoom, CardSet>();
        private static Texture2D _helmTex;
        private static Texture2D _tacTex;
        private static Texture2D _comboTex;
        private static bool _texTried;
        private static Vector3 _tableCentre;
        private static bool _centreSet;
        private static int _centreCount;
        private static string _lastVisible = "";
        private static string _lastSeatMethod = "?";
        // v0.2.213: the local player's own recorded role pick (from the
        // AssignPlayerRole postfix). Survives the briefing-room array
        // clear; cleared on a new briefing-room entry (Start_Postfix)
        // and when the local player unassigns (PFFBMKJHHMK postfix).
        // COUNT means "no pick recorded".
        private static FLCHMJJDKDL _pickedRole = FLCHMJJDKDL.COUNT;
        private static string _lastRoleSrc = "";
        // v0.2.214: the LATCHED role. The 213 log proves the raw
        // role flips helm/tac at ~1 Hz in a public lobby (array and
        // pick both alternate - the game's network sync state
        // oscillates), and a card that swaps that fast reads as no
        // card at all. The latch holds the first resolved role and
        // only switches when a different role resolves consistently
        // for RoleLatchHoldS (2 s). A genuine role switch is
        // deliberate and sustained, so it still lands, just 2 s
        // later. Cleared on a new briefing-room entry (Start_Postfix).
        private static FLCHMJJDKDL _latchedRole = FLCHMJJDKDL.COUNT;
        private static FLCHMJJDKDL _pendingRole = FLCHMJJDKDL.COUNT;
        private static float _pendingRoleSince = 0f;
        private static float _latchedRoleLostSince = 0f;
        private static string _lastRawRole = "";
        private const float RoleLatchHoldS = 2.0f;
        // v0.2.214: card-render diagnostic. Set when a card is
        // shown; the next refresh reads the active card's
        // renderer.isVisible and logs it once, so the flight proves
        // whether any camera actually renders the card.
        private static bool _cardVisPending = false;
        private static bool _cardVisLogged = false;
        private static string _cardVisWhich = "";
        private static GameObject _cardVisGo = null;
        private static bool _cardShaderLogged = false;
        // v0.2.215: the table lip height, measured once by a
        // downward raycast from above the table centre. The 210
        // design put the card centre at console y + 0.15, but the
        // console transform y (-0.10) is near the floor, not the
        // table surface, so the cards landed in the floor at y 0.05
        // (the 214 log proves it). The raycast finds the real table
        // top; the card centre sits CardLiftM above it, so the
        // bottom edge rests on the lip. _lipYFallback is used (and
        // logged) only if the raycast finds no table surface.
        private static bool _lipYSet = false;
        private static float _lipY = 0f;
        private static bool _lipYFallback = false;

        internal static int Patch(Harmony harmony)
        {
            int hooked = 0;
            var start = AccessTools.Method(typeof(ConsoleBriefingRoom), "Start");
            if (start == null)
            {
                RollPatch.LogLine("ERROR: BriefingCards ConsoleBriefingRoom.Start not found; no instruction cards.");
            }
            else
            {
                harmony.Patch(start, postfix: new HarmonyMethod(typeof(BriefingCards), nameof(Start_Postfix)) { priority = BriefingToggle.RunLast });
                hooked++;
            }
            var refresh = AccessTools.Method(typeof(ConsoleBriefingRoom), "BatchUpdate");
            if (refresh == null)
            {
                RollPatch.LogLine("ERROR: BriefingCards ConsoleBriefingRoom.BatchUpdate not found; instruction cards will not refresh.");
            }
            else
            {
                harmony.Patch(refresh, postfix: new HarmonyMethod(typeof(BriefingCards), nameof(Refresh_Postfix)) { priority = BriefingToggle.RunLast });
                hooked++;
            }
            // v0.2.213: record the local player's own role pick. The
            // role-manager array is cleared on briefing-room entry and
            // only refilled by picks + master sync, so it can be empty
            // for the local player in a public lobby; the pick is the
            // fallback source. AssignPlayerRole always acts for the
            // local player (NDIOGIGMPBH.DIMFCNEMMPD), so any call with
            // a slot >= 0 IS the local player's pick. PFFBMKJHHMK is
            // the unassign path (toggle off, or reassign); clearing
            // the pick there keeps a stale pick from resolving.
            var roleMgrType = AccessTools.TypeByName("NovaRoleManager");
            if (roleMgrType == null)
            {
                RollPatch.LogLine("ERROR: BriefingCards NovaRoleManager type not found; role-pick fallback disabled.");
            }
            else
            {
                var assign = AccessTools.Method(roleMgrType, "AssignPlayerRole");
                if (assign == null)
                {
                    RollPatch.LogLine("ERROR: BriefingCards NovaRoleManager.AssignPlayerRole not found; role-pick fallback disabled.");
                }
                else
                {
                    harmony.Patch(assign, postfix: new HarmonyMethod(typeof(BriefingCards), nameof(AssignPlayerRole_Postfix)) { priority = Priority.High });
                    hooked++;
                }
                var unassign = AccessTools.Method(roleMgrType, "PFFBMKJHHMK");
                if (unassign == null)
                {
                    RollPatch.LogLine("ERROR: BriefingCards NovaRoleManager.PFFBMKJHHMK not found; stale-pick clearing disabled.");
                }
                else
                {
                    harmony.Patch(unassign, postfix: new HarmonyMethod(typeof(BriefingCards), nameof(UnassignRole_Postfix)) { priority = Priority.High });
                    hooked++;
                }
            }
            return hooked;
        }

        private static void Start_Postfix(ConsoleBriefingRoom __instance)
        {
            try
            {
                // New briefing-room entry: a new lobby session, so a
                // pick recorded in a previous lobby must not carry over.
                _pickedRole = FLCHMJJDKDL.COUNT;
                _lastRoleSrc = "";
                // v0.2.214: clear the role latch too - a new lobby
                // means a new role assignment.
                _latchedRole = FLCHMJJDKDL.COUNT;
                _pendingRole = FLCHMJJDKDL.COUNT;
                _latchedRoleLostSince = 0f;
                _lastRawRole = "";
                // v0.2.215: re-measure the lip height on a new
                // entry (one raycast; cheap, and a fresh read beats
                // a stale one if the first measure fell back).
                _lipYSet = false;
                AddCards(__instance);
            }
            catch (Exception e) { RollPatch.LogLine("BRIEFING CARDS: add failed: " + e.Message); }
        }

        // v0.2.213: the local player picked a role (slot 0 Captain,
        // 1 Engineering, 2 Helm, 3 Tactical). Record it; it is the
        // fallback when the role-manager array is empty for the
        // local player. Slot -1 means "unassigned" (a join-event
        // side effect, not a pick) and is ignored here.
        private static void AssignPlayerRole_Postfix(int __0)
        {
            try
            {
                if (__0 >= 0 && __0 <= (int)FLCHMJJDKDL.Tactical)
                    _pickedRole = (FLCHMJJDKDL)__0;
            }
            catch { }
        }

        // v0.2.213: a player was unassigned. If it is the local
        // player, the recorded pick is stale and must not resolve.
        // (Runs before the AssignPlayerRole postfix on a reassign,
        // so the new pick is recorded after this clears the old one.)
        private static void UnassignRole_Postfix(CBBCCGMALMP __0)
        {
            try
            {
                if (__0 != null && __0.isLocal)
                    _pickedRole = FLCHMJJDKDL.COUNT;
            }
            catch { }
        }

        private static void Refresh_Postfix(ConsoleBriefingRoom __instance)
        {
            try { RefreshCards(__instance); }
            catch (Exception e) { RollPatch.LogLine("BRIEFING CARDS: refresh failed: " + e.Message); }
        }

        // ---- textures (RollPatchData, same pattern as the lines PNGs) ----
        private static Texture2D LoadCardTexture(string fileName)
        {
            string path = null;
            try
            {
                string pluginPath = BepInEx.Paths.PluginPath;
                if (!string.IsNullOrEmpty(pluginPath))
                    path = System.IO.Path.Combine(System.IO.Path.Combine(pluginPath, "RollPatchData"), fileName);
            }
            catch { }
            if (path == null || !System.IO.File.Exists(path)) return null;
            try
            {
                byte[] bytes = System.IO.File.ReadAllBytes(path);
                Texture2D tex = new Texture2D(2, 2, TextureFormat.ARGB32, false);
                tex.hideFlags = HideFlags.DontSave;
                if (!tex.LoadImage(bytes)) return null;
                return tex;
            }
            catch { return null; }
        }

        private static bool EnsureTextures()
        {
            if (_texTried) return _helmTex != null && _tacTex != null;
            _texTried = true;
            _helmTex = LoadCardTexture("helm-instruction.png");
            _tacTex = LoadCardTexture("tactical-instruction.png");
            if (_helmTex == null || _tacTex == null)
            {
                RollPatch.LogLine("BRIEFING CARDS: instruction PNGs missing in RollPatchData (helm=" + (_helmTex != null) + ", tactical=" + (_tacTex != null) + "); cards hidden until they land.");
                return false;
            }
            RollPatch.LogLine("BRIEFING CARDS: textures loaded (helm " + _helmTex.width + "x" + _helmTex.height + ", tactical " + _tacTex.width + "x" + _tacTex.height + ").");
            _comboTex = Combine(_helmTex, _tacTex);
            if (_comboTex == null) { RollPatch.LogLine("BRIEFING CARDS: the strips aren't three panels of " + PanelW + " px; cards hidden."); return false; }
            RollPatch.LogLine("BRIEFING CARDS: 2x2 card made (" + _comboTex.width + "x" + _comboTex.height + ").");
            return true;
        }

        // The four panels into one 2 x 2 texture (rows bottom-up in Unity: the top row is the higher y).
        private static Texture2D Combine(Texture2D helm, Texture2D tac)
        {
            try
            {
                int h = helm.height;
                if (tac.height != h || helm.width < PanelX[2] + PanelW || tac.width < PanelX[2] + PanelW) return null;
                int slot = PanelW + PanelGap, w = 2 * slot, height = 2 * h + PanelGap;
                var tex = new Texture2D(w, height, TextureFormat.ARGB32, false) { name = "Flight3D_BriefingCards_2x2", hideFlags = HideFlags.DontSave, wrapMode = TextureWrapMode.Clamp };
                var clear = new Color[w * height];
                tex.SetPixels(clear);
                int x0 = PanelGap / 2, x1 = slot + PanelGap / 2, top = h + PanelGap;
                tex.SetPixels(x0, top, PanelW, h, helm.GetPixels(PanelX[0], 0, PanelW, h)); // Welcome
                tex.SetPixels(x1, top, PanelW, h, helm.GetPixels(PanelX[1], 0, PanelW, h)); // Helm and Tactical, Upgraded
                tex.SetPixels(x0, 0, PanelW, h, helm.GetPixels(PanelX[2], 0, PanelW, h));   // Helm Specifics
                tex.SetPixels(x1, 0, PanelW, h, tac.GetPixels(PanelX[2], 0, PanelW, h));    // Tactical Specifics
                tex.Apply(true, false);
                return tex;
            }
            catch (System.Exception e) { RollPatch.LogLine("BRIEFING CARDS: making the 2x2 card: " + e.Message); return null; }
        }

        private static float ComboHeightM => _comboTex == null ? CardHeightM : ComboWidthM * _comboTex.height / _comboTex.width;

        // The briefing room's game type, and the Revival mission picked (null outside one), as one string.
        private static string GameMode()
        {
            string type = "?", revival = null;
            try { type = Loader.GetMissionType().ToString(); } catch { }
            try { revival = StbcRevival.Missions.RevivalBriefing.RoomSelection(); } catch { }
            return type + "|" + (revival ?? "");
        }

        // ---- card construction ----
        private static Mesh MakeQuadMesh()
        {
            Mesh m = new Mesh();
            m.name = "Flight3D_BriefingCard_Quad";
            m.hideFlags = HideFlags.DontSave;
            m.vertices = new Vector3[]
            {
                new Vector3(-0.5f, -0.5f, 0f),
                new Vector3(0.5f, -0.5f, 0f),
                new Vector3(0.5f, 0.5f, 0f),
                new Vector3(-0.5f, 0.5f, 0f),
            };
            // White vertex colours: UI/Default (the card's shader, see MakeCard) multiplies by them.
            m.colors = new Color[] { Color.white, Color.white, Color.white, Color.white };
            m.uv = new Vector2[]
            {
                new Vector2(0f, 0f),
                new Vector2(1f, 0f),
                new Vector2(1f, 1f),
                new Vector2(0f, 1f),
            };
            m.normals = new Vector3[]
            {
                new Vector3(0f, 0f, 1f),
                new Vector3(0f, 0f, 1f),
                new Vector3(0f, 0f, 1f),
                new Vector3(0f, 0f, 1f),
            };
            // v0.2.214: DOUBLE-SIDED quad (both windings), so the
            // card renders regardless of which face the camera sees
            // and of the shader's culling. The 213 log proves the
            // cards are set active (visible=HELM/TACTICAL S0) but
            // Cleo has never seen one; a single-sided quad whose
            // front face points away from the seat camera would be
            // culled and invisible while "active". This removes that
            // possibility without moving the card.
            m.triangles = new int[] { 0, 1, 2, 0, 2, 3, 0, 3, 2, 0, 2, 1 };
            m.RecalculateBounds();
            return m;
        }

        private static GameObject MakeCard(string name, Texture2D tex, Mesh quad)
        {
            Shader sh = null;
            string shaderName = null;
            // UI/Default first: its depth test can be switched off (unity_GUIZTestMode), so the card is drawn over the
            // briefing table's ship hologram, whose saucer reached into the taller 2x2 card (1 Dec 2026).
            bool onTop = false;
            try { sh = Shader.Find("UI/Default"); if (sh != null) { shaderName = "UI/Default"; onTop = true; } } catch { sh = null; }
            if (sh == null) { try { sh = Shader.Find("Sprites/Default"); if (sh != null) shaderName = "Sprites/Default"; } catch { sh = null; } }
            if (sh == null) { try { sh = Shader.Find("Unlit/Transparent"); if (sh != null) shaderName = "Unlit/Transparent"; } catch { sh = null; } }
            if (sh == null || tex == null) return null;
            // v0.2.214: log which shader the card actually uses,
            // once, so the flight proves the material is the unlit
            // alpha plane it is meant to be.
            if (!_cardShaderLogged)
            {
                _cardShaderLogged = true;
                RollPatch.LogLine("BRIEFING CARDS: card material shader=" + shaderName + ", texture=" + tex.name + " " + tex.width + "x" + tex.height + ", " + (onTop ? "drawn over everything (queue 4000, no depth test)" : "renderQueue=3000") + ", double-sided quad.");
            }
            GameObject go = new GameObject(name);
            go.hideFlags = HideFlags.DontSave;
            go.SetActive(false);
            MeshFilter mf = go.AddComponent<MeshFilter>();
            MeshRenderer mr = go.AddComponent<MeshRenderer>();
            try { mf.sharedMesh = quad; } catch { }
            Material mat = new Material(sh);
            mat.name = name + "_Mat";
            mat.hideFlags = HideFlags.DontSave;
            try { mat.mainTexture = tex; } catch { }
            try { if (mat.HasProperty("_Color")) mat.SetColor("_Color", Color.white); } catch { }
            try { mat.renderQueue = onTop ? 4000 : 3000; } catch { }
            if (onTop) try { mat.SetInt("unity_GUIZTestMode", (int)UnityEngine.Rendering.CompareFunction.Always); } catch { }
            try { mr.material = mat; } catch { }
            go.transform.localScale = new Vector3(CardWidthM, CardHeightM, 1f);
            return go;
        }

        private static void AddCards(ConsoleBriefingRoom console)
        {
            if (console == null) return;
            if (_sets.ContainsKey(console)) return;
            if (!EnsureTextures()) return;
            Mesh quad = MakeQuadMesh();
            int seat = _sets.Count;
            // One card: the 2 x 2 tutorial (it rides in the helm slot; there's no second card).
            GameObject helmGO = MakeCard("Flight3D_BriefingCard_S" + seat, _comboTex, quad);
            GameObject tacGO = null;
            if (helmGO == null)
            {
                RollPatch.LogLine("BRIEFING CARDS: card build failed (no shader); seat " + seat + " has no cards.");
                return;
            }
            helmGO.transform.localScale = new Vector3(ComboWidthM, ComboHeightM, 1f);
            CardSet set = new CardSet();
            set.console = console;
            set.helm = helmGO;
            set.tactical = tacGO;
            set.seatIndex = seat;
            _sets[console] = set;
            RollPatch.LogLine("BRIEFING CARDS: seat " + seat + " card built (2x2 tutorial, " + ComboWidthM.ToString("F2") + "x" + ComboHeightM.ToString("F2") + " m).");
            RepositionAll();
        }

        // v0.2.215: measure the table lip height. A downward
        // raycast from above the table centre finds the table top;
        // the LOWEST upward-facing horizontal surface inside the
        // plausible table band is the lip (the floor is below the
        // band, and a hanging model would sit above the table, so
        // the lowest in-band hit is the table, not the ceiling).
        // The band keeps the floor out, and the normal check keeps
        // vertical console screens out. Measured once and cached;
        // falls back to centre y + 0.85 (a standard table height)
        // if no table surface is found, and logs which was used.
        private static float MeasureLipY(Vector3 centre)
        {
            if (_lipYSet) return _lipY;
            _lipYSet = true;
            _lipYFallback = true;
            _lipY = centre.y + 0.85f;
            try
            {
                Vector3 origin = centre + new Vector3(0f, 4f, 0f);
                RaycastHit[] hits = Physics.RaycastAll(origin, Vector3.down, 8f);
                if (hits != null)
                {
                    float lo = centre.y + 0.3f;
                    float hi = centre.y + 1.5f;
                    float best = float.MaxValue;
                    string bestName = "?";
                    foreach (RaycastHit h in hits)
                    {
                        if (h.collider == null) continue;
                        if (h.normal.y < 0.7f) continue;
                        if (h.point.y < lo || h.point.y > hi) continue;
                        if (h.point.y < best)
                        {
                            best = h.point.y;
                            try { bestName = h.collider.gameObject.name; } catch { bestName = "?"; }
                        }
                    }
                    if (best < float.MaxValue)
                    {
                        _lipY = best;
                        _lipYFallback = false;
                        RollPatch.LogLine("BRIEFING CARDS: lip height measured y " + _lipY.ToString("F2") + " (hit '" + bestName + "', centre y " + centre.y.ToString("F2") + ").");
                        return _lipY;
                    }
                }
            }
            catch { }
            RollPatch.LogLine("BRIEFING CARDS: lip height FALLBACK y " + _lipY.ToString("F2") + " (centre y + 0.85; raycast found no table surface).");
            return _lipY;
        }

        // ---- table geometry ----
        private static void RepositionAll()
        {
            try
            {
                if (_sets.Count == 0) return;
                // Drop entries whose console was destroyed on scene unload.
                List<ConsoleBriefingRoom> stale = null;
                foreach (ConsoleBriefingRoom c in _sets.Keys)
                {
                    if (c == null)
                    {
                        if (stale == null) stale = new List<ConsoleBriefingRoom>();
                        stale.Add(c);
                    }
                }
                if (stale != null)
                {
                    foreach (ConsoleBriefingRoom c in stale) _sets.Remove(c);
                    if (_sets.Count == 0) { _centreSet = false; _centreCount = 0; _lastVisible = ""; return; }
                }
                Vector3 sum = Vector3.zero;
                int n = 0;
                foreach (CardSet s in _sets.Values)
                {
                    if (s == null || s.console == null) continue;
                    sum += s.console.transform.position;
                    n++;
                }
                if (n == 0) return;
                Vector3 centre = sum / n;
                bool moved = !_centreSet || (centre - _tableCentre).sqrMagnitude > 0.0001f || n != _centreCount;
                _tableCentre = centre;
                _centreSet = true;
                _centreCount = n;
                if (!moved) return;
                RollPatch.LogLine("BRIEFING CARDS: table centre " + centre.x.ToString("F2") + "," + centre.y.ToString("F2") + "," + centre.z.ToString("F2") + " from " + n + " console(s).");
                // v0.2.215: measure the lip height once (raycast).
                float lipY = MeasureLipY(centre);
                foreach (CardSet s in _sets.Values)
                {
                    if (s == null || s.console == null) continue;
                    Vector3 cp = s.console.transform.position;
                    Vector3 outDir = cp - centre;
                    outDir.y = 0f;
                    float dist = outDir.magnitude;
                    if (dist < 0.1f) continue;
                    outDir /= dist;
                    // v0.2.216: BACK onto the lip at the top edge
                    // of the table (the green line Cleo drew in
                    // his 28 Nov ~01:21 EST screenshot). The 215
                    // card sat 0.15 m beyond the console, right
                    // in the seated player's face (in his
                    // playermodel, way too close) and showed its
                    // back (mirrored text). The card now sits on
                    // its own station's lip, 0.30 m back from the
                    // console toward the table, so it perches on
                    // the lip instead of floating in front of the
                    // player.
                    Vector3 cardPos = centre + outDir * (dist - LipBackM);
                    // v0.2.217: shift right a little, to the
                    // seated player's right while facing the
                    // table centre (Cleo 28 Nov ~01:59 EST).
                    Vector3 rightDir = new Vector3(-outDir.z, 0f, outDir.x);
                    cardPos += rightDir * RightShiftM;
                    // v0.2.217: stand on the measured lip, not on
                    // the console plane. CardLiftM (0.30, up from
                    // 0.22) lifts the centre above the lip so the
                    // card sits up on the lip, bottom edge resting
                    // on it.
                    cardPos.y = lipY + CardLiftM;
                    _cardY = cardPos.y; _cardYSet = true;
                    // v0.2.217: FLIP IT AROUND - the 216 facing
                    // (faceDir = console - cardPos) still showed
                    // the back to the player, text mirrored
                    // (Cleo 28 Nov ~01:59 EST; the 216 builder's
                    // caveat). The mesh front is +Z with correct
                    // UVs and the texture loads unflipped, so a
                    // mirrored read means the player sees the
                    // back. Flip 180 deg Y: faceDir = cardPos -
                    // console points from the console toward the
                    // card, so the FRONT faces the seated player
                    // and the text reads correctly. If it still
                    // reads mirrored in flight, the log's facing
                    // values will show it and the direction
                    // itself is the next step.
                    Vector3 faceDir = cardPos - cp;
                    faceDir.y = 0f;
                    if (faceDir.sqrMagnitude < 0.0001f) faceDir = outDir;
                    faceDir.Normalize();
                    Quaternion rot = Quaternion.LookRotation(faceDir, Vector3.up);
                    // v0.2.218: yaw the card counterclockwise
                    // towards the seated player by CardYawDeg
                    // (Cleo's guess, 20 deg - see the constant).
                    // The card's local Y is world up (up is
                    // Vector3.up in the LookRotation), so a
                    // world-Y yaw is a yaw about the card's own
                    // vertical axis: the card stays on the lip
                    // and keeps facing the chair, just turned.
                    rot = Quaternion.AngleAxis(CardYawDeg, Vector3.up) * rot;
                    if (s.helm != null)
                    {
                        s.helm.transform.position = cardPos;
                        s.helm.transform.rotation = rot;
                    }
                    if (s.tactical != null)
                    {
                        // 1 cm behind the helm card along the facing
                        // normal, so the two can never z-fight.
                        s.tactical.transform.position = cardPos - faceDir * CardDepthGapM;
                        s.tactical.transform.rotation = rot;
                    }
                    RollPatch.LogLine("BRIEFING CARDS: seat " + s.seatIndex + " console " + cp.x.ToString("F2") + "," + cp.y.ToString("F2") + "," + cp.z.ToString("F2") + " -> card " + cardPos.x.ToString("F2") + "," + cardPos.y.ToString("F2") + "," + cardPos.z.ToString("F2") + " facing " + faceDir.x.ToString("F2") + "," + faceDir.z.ToString("F2") + " yaw " + CardYawDeg.ToString("F0") + " deg (lip y " + lipY.ToString("F2") + (_lipYFallback ? ", fallback" : "") + ").");
                }
            }
            catch (Exception e) { RollPatch.LogLine("BRIEFING CARDS: reposition failed: " + e.Message); }
        }

        // ---- role + seat ----
        // v0.2.213: resolve the local player's role (Helm/Tactical)
        // and name the source. Primary: the role-manager array
        // (authoritative when populated - the 211 id comparison is
        // sound: GetLocalPlayerID returns the local CBBCCGMALMP's
        // KLNDGCGHADM, the same id space). Fallback: the local
        // player's own recorded pick, used ONLY while the array
        // slot for that role is empty. If the slot holds someone
        // else the pick is stale (unpicked, then taken) and must
        // not resolve. Returns COUNT when neither source resolves.
        // The array is empty in a public lobby because
        // NovaRoleManager clears it on every GamePhase_BriefingRoom
        // entry (three listeners) and only refills it by role picks
        // + master sync - the 212 log (role=-, seat=hotkey, 3D
        // MOVEMENT on) is that empty array, not a bad comparison.
        private static FLCHMJJDKDL LocalRole(out string source)
        {
            source = "-";
            try
            {
                var rm = NovaRoleManager.IEFBKOMBFGO;
                var npm = NovaPlayerManager.IEFBKOMBFGO;
                int localId = int.MinValue;
                if (npm != null)
                {
                    try { localId = npm.GetLocalPlayerID(); } catch { }
                }
                if (rm != null)
                {
                    foreach (FLCHMJJDKDL r in new FLCHMJJDKDL[] { FLCHMJJDKDL.Helm, FLCHMJJDKDL.Tactical })
                    {
                        CBBCCGMALMP assigned = null;
                        try { assigned = rm.GetPlayerForRole(r); } catch { }
                        if (assigned != null && localId != int.MinValue && assigned.KLNDGCGHADM == localId)
                        {
                            source = "array";
                            return r;
                        }
                    }
                    if (_pickedRole != FLCHMJJDKDL.COUNT)
                    {
                        CBBCCGMALMP slot = null;
                        try { slot = rm.GetPlayerForRole(_pickedRole); } catch { }
                        if (slot == null)
                        {
                            source = "pick";
                            return _pickedRole;
                        }
                    }
                    return FLCHMJJDKDL.COUNT;
                }
            }
            catch { }
            if (_pickedRole != FLCHMJJDKDL.COUNT)
            {
                source = "pick";
                return _pickedRole;
            }
            return FLCHMJJDKDL.COUNT;
        }


        // v0.2.214: the STABLE resolved role (see the latch fields).
        // The raw role (array else pick) oscillates in a public
        // lobby; the latch holds the first resolved role and only
        // switches when a different role resolves consistently for
        // RoleLatchHoldS. A raw loss (COUNT) holds the latch - the
        // seat gate hides the card when the player actually leaves
        // the role - unless no role resolves for 10 s, in which case
        // the latch clears. The raw role is logged change-only so
        // the flight still shows the oscillation underneath.
        private static FLCHMJJDKDL LatchedRole(out string source)
        {
            string rawSrc;
            FLCHMJJDKDL raw = LocalRole(out rawSrc);
            source = rawSrc;
            string rawTag = (raw == FLCHMJJDKDL.Helm ? "helm" : (raw == FLCHMJJDKDL.Tactical ? "tac" : "-")) + "/" + rawSrc;
            if (rawTag != _lastRawRole)
            {
                _lastRawRole = rawTag;
                RollPatch.LogLine("BRIEFING CARDS: raw role=" + rawTag + " (latched=" + (_latchedRole == FLCHMJJDKDL.Helm ? "helm" : (_latchedRole == FLCHMJJDKDL.Tactical ? "tac" : "-")) + ").");
            }
            if (_latchedRole == FLCHMJJDKDL.COUNT)
            {
                _latchedRoleLostSince = 0f;
                if (raw != FLCHMJJDKDL.COUNT)
                {
                    _latchedRole = raw;
                    _pendingRole = FLCHMJJDKDL.COUNT;
                    RollPatch.LogLine("BRIEFING CARDS: role latched=" + rawTag + ".");
                }
                return _latchedRole;
            }
            if (raw == _latchedRole)
            {
                _pendingRole = FLCHMJJDKDL.COUNT;
                _latchedRoleLostSince = 0f;
                return _latchedRole;
            }
            if (raw == FLCHMJJDKDL.COUNT)
            {
                if (_latchedRoleLostSince <= 0f) _latchedRoleLostSince = Time.time;
                if (Time.time - _latchedRoleLostSince >= 10f)
                {
                    _latchedRole = FLCHMJJDKDL.COUNT;
                    _pendingRole = FLCHMJJDKDL.COUNT;
                    _latchedRoleLostSince = 0f;
                    RollPatch.LogLine("BRIEFING CARDS: role latch cleared (no role resolved for 10 s).");
                }
                return _latchedRole;
            }
            _latchedRoleLostSince = 0f;
            if (_pendingRole != raw)
            {
                _pendingRole = raw;
                _pendingRoleSince = Time.time;
                return _latchedRole;
            }
            if (Time.time - _pendingRoleSince >= RoleLatchHoldS)
            {
                _latchedRole = raw;
                _pendingRole = FLCHMJJDKDL.COUNT;
                RollPatch.LogLine("BRIEFING CARDS: role latched=" + rawTag + " (held " + RoleLatchHoldS.ToString("F0") + " s).");
            }
            return _latchedRole;
        }

        private static bool IsLocalSeat(ConsoleBriefingRoom console)
        {
            try
            {
                if (console == null) return false;
                NovaPlayerInfo player;
                if (console.IsValidForHotKeyInput(out player)) return true;
            }
            catch { }
            return false;
        }

        private static bool IsNearestSeat(ConsoleBriefingRoom console)
        {
            try
            {
                Camera cam = null;
                try { cam = Camera.main; } catch { cam = null; }
                if (cam == null || console == null) return false;
                Vector3 cp = cam.transform.position;
                float best = float.MaxValue;
                ConsoleBriefingRoom bestConsole = null;
                foreach (CardSet s in _sets.Values)
                {
                    if (s == null || s.console == null) continue;
                    float d = (s.console.transform.position - cp).sqrMagnitude;
                    if (d < best) { best = d; bestConsole = s.console; }
                }
                if (bestConsole == null) return false;
                if (best > SeatProximityM * SeatProximityM) return false;
                return object.ReferenceEquals(bestConsole, console);
            }
            catch { return false; }
        }

        private static void RefreshCards(ConsoleBriefingRoom console)
        {
            if (console == null) return;
            CardSet set;
            if (!_sets.TryGetValue(console, out set) || set == null)
            {
                // Textures may have been missing at Start; retry once the
                // console is live (cheap: AddCards no-ops if registered).
                AddCards(console);
                if (!_sets.TryGetValue(console, out set) || set == null) return;
            }
            RepositionAll();
            // v0.2.213: resolve the role ONCE (array, else the
            // recorded pick) and name the source, so the log proves
            // which source the card came from.
            // v0.2.214: the LATCHED role, not the raw one - the raw
            // role flips helm/tac at ~1 Hz in a public lobby and a
            // card that swaps that fast reads as no card at all.
            string roleSrc;
            FLCHMJJDKDL myRole = LatchedRole(out roleSrc);
            bool isHelm = (myRole == FLCHMJJDKDL.Helm);
            bool isTac = (myRole == FLCHMJJDKDL.Tactical);
            bool atSeat = IsLocalSeat(console);
            bool nearSeat = false;
            if (!atSeat) nearSeat = IsNearestSeat(console);
            // v0.2.211: Cleo rule - a card shows only once the
            // player has hit 3D MOVEMENT and is in the correct
            // seat. Flight3D.Enabled is the toggle state (set
            // from the F3D room prop in the briefing room).
            bool f3d = Flight3D.Enabled;
            // Everyone sees BOTH cards, the helm's above the tactical's,
            // whatever their role (1 Dec 2026): the captain who switches
            // 3D MOVEMENT on, and anyone who may take either station later.
            // And only ONCE per player: the first time 3D MOVEMENT is on
            // in a briefing room, for as long as it stays on there. It is
            // recorded in the config ([Flight3D] TutorialSeen) the moment
            // the cards go up, so later briefing rooms show nothing.
            if (!f3d) _tutorialThisTime = false;
            else if (!_tutorialThisTime && !_tutorialEnded && (atSeat || nearSeat) && !TutorialSeen())
            {
                _tutorialThisTime = true;
                _tutorialShownAt = Time.realtimeSinceStartup;
                _tutorialMode = GameMode();
                MarkTutorialSeen();
            }
            if (_tutorialThisTime)
            {
                bool timeUp = Time.realtimeSinceStartup - _tutorialShownAt > TutorialSeconds;
                string mode = GameMode();
                if (timeUp || mode != _tutorialMode)
                {
                    _tutorialThisTime = false;
                    _tutorialEnded = true;
                    RollPatch.LogLine("BRIEFING CARDS: tutorial put away (" + (timeUp ? TutorialSeconds.ToString("F0") + " s up" : "game type changed: " + _tutorialMode + " -> " + mode) + ").");
                }
            }
            bool both = f3d && _tutorialThisTime && (atSeat || nearSeat);
            bool showHelm = both;
            bool showTac = both;
            try
            {
                if (_cardYSet && set.helm != null)
                {
                    // Its bottom edge where a strip's was (the strip's centre sat _cardY, half a strip above the lip).
                    float wantY = _cardY - CardHeightM / 2f + ComboHeightM / 2f;
                    Vector3 hp = set.helm.transform.position;
                    if (Mathf.Abs(hp.y - wantY) > 0.0005f) { hp.y = wantY; set.helm.transform.position = hp; }
                }
            }
            catch { }
            try
            {
                if (set.helm != null && set.helm.activeSelf != showHelm) set.helm.SetActive(showHelm);
                if (set.tactical != null && set.tactical.activeSelf != showTac) set.tactical.SetActive(showTac);
            }
            catch { }
            // v0.2.214: card-render diagnostic. When a card is first
            // shown, arm the check; on the next refresh (a frame has
            // rendered by then) read that card's renderer.isVisible
            // once. True means a camera renders it; False means no
            // camera sees it (wrong layer, out of frustum, or
            // culled) even though the card is active.
            try
            {
                if (_cardVisGo != null && !_cardVisGo.activeSelf) { _cardVisPending = false; _cardVisLogged = false; _cardVisGo = null; }
                GameObject shownGo = null;
                if (showHelm && set.helm != null && set.helm.activeSelf) shownGo = set.helm;
                else if (showTac && set.tactical != null && set.tactical.activeSelf) shownGo = set.tactical;
                if (shownGo != null && !_cardVisPending && !_cardVisLogged)
                {
                    _cardVisPending = true;
                    _cardVisGo = shownGo;
                    _cardVisWhich = showHelm ? ("HELM S" + set.seatIndex) : ("TACTICAL S" + set.seatIndex);
                }
                else if (_cardVisPending && _cardVisGo != null)
                {
                    _cardVisPending = false;
                    _cardVisLogged = true;
                    bool cardVis = false;
                    try { Renderer vr = _cardVisGo.GetComponent<Renderer>(); if (vr != null) cardVis = vr.isVisible; } catch { }
                    RollPatch.LogLine("BRIEFING CARDS: card " + _cardVisWhich + " renderer.isVisible=" + cardVis + " (one frame after SHOW; False means no camera renders it).");
                }
            }
            catch { }
            // v0.2.212: when 3D MOVEMENT is on but no card shows,
            // log the blocking reason (change-only, per console) -
            // the 211 flight proves f3d goes True yet no card
            // appears in the public lobby, and the old log cannot
            // say whether the role or the seat blocked it. The
            // gating-chain theory is refuted: the 209 ship gate
            // hides only the toggle, never clears F3D (F3D=True
            // at 22:44:40, Enabled=True at 22:45:00), and the
            // cards showed at 22:43, so placement is proven.
            // No gating change, no placement change.
            if (f3d && !showHelm && !showTac)
            {
                string block = "role=" + (isHelm ? "helm" : (isTac ? "tac" : "-")) + " src=" + roleSrc + " seat=" + (atSeat ? "hotkey" : (nearSeat ? "proximity" : "-"));
                if (block != set.lastBlocked)
                {
                    set.lastBlocked = block;
                    RollPatch.LogLine("BRIEFING CARDS: no card at seat S" + set.seatIndex + " (" + block + ") - need the matching role AND seat with 3D MOVEMENT on.");
                }
            }
            else set.lastBlocked = null;
            // v0.2.213: log the resolved role + source change-only,
            // so the flight proves which source named the role.
            string roleTag = (isHelm ? "helm" : (isTac ? "tac" : "-")) + "/" + roleSrc;
            if (roleTag != _lastRoleSrc)
            {
                _lastRoleSrc = roleTag;
                RollPatch.LogLine("BRIEFING CARDS: role=" + roleTag + " (array = role-manager, pick = recorded role pick).");
            }
            if (showHelm || showTac) _lastSeatMethod = atSeat ? "hotkey" : "proximity";
            string vis = "none";
            foreach (CardSet s2 in _sets.Values)
            {
                if (s2 == null) continue;
                if (s2.helm != null && s2.helm.activeSelf && s2.tactical != null && s2.tactical.activeSelf) { vis = "HELM + TACTICAL S" + s2.seatIndex; break; }
                if (s2.helm != null && s2.helm.activeSelf) { vis = "HELM S" + s2.seatIndex; break; }
                if (s2.tactical != null && s2.tactical.activeSelf) { vis = "TACTICAL S" + s2.seatIndex; break; }
            }
            if (vis != _lastVisible)
            {
                _lastVisible = vis;
                RollPatch.LogLine("BRIEFING CARDS: visible=" + vis + " (f3d=" + f3d + " role helm=" + isHelm + " tactical=" + isTac + " src=" + roleSrc + ", seat=" + _lastSeatMethod + ").");
            }
        }
    }
}
