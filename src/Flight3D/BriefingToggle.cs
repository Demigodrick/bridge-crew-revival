// BriefingToggle - was RollPatch.dll v0.2.233 (rocky.stbc.flight3d.roll).
// Briefing-room 3D MOVEMENT toggle (host-only) driving the F3D gate.
// Gated by the F3D toggle (Flight3D.Enabled). Toggle off = vanilla, except the hotkey + ROLL rows (section 9).
// Merged into StbcRevival.dll (Revival 0.8.5); namespace and file name unchanged.
// BriefingToggle — the briefing-room "3D MOVEMENT" toggle (v0.2.28)
// and its group box (v0.2.29).
//
// A clone of the Ongoing Voyages radio row, placed in the free band
// under the SHIP NAME button (the red-box area of Cleo's screenshots),
// above the GAME TYPE header. Styled like the existing radio rows, but
// a SINGLE on/off toggle, not a multi-choice list.
//
// v0.2.29: a 9-sliced box around the toggle, matching the game's own
// GAME TYPE box. The game's box is NOT missionAssets_02 (that sprite
// is the big MissionContainer panel); it is two stacked Sliced Images
// — a blue outline frame (Mdeco_19, tinted) over a translucent dark
// rounded-square fill (spr_basic_round_square_128, tinted). The box is
// built by copying the sprite/tint/type off the GAME TYPE pair found
// on this console (smallest rects containing the mission rows), sized
// from the toggle row's own union rect plus the padding the GAME TYPE
// box uses, and drawn BEHIND the toggle (lower sibling index) with
// raycastTarget=false so it can never block a click. No hand work:
// a plain Image has no HandInteraction.
//
// v0.2.30: Cleo's live test of v0.2.29 found the box top tight against
// the toggle while the bottom had room (the row union's invisible TMP
// padding below the glyphs pulls the box centre 2 units below the
// radio's visual centre). The box grows 10 px taller at the TOP only
// (bottom edge unchanged) and the toggle row shifts up 5 px, so the
// row sits centred in the taller box. See BoxTopExtraPx.
//
// v0.2.31 (sign corrected v0.2.69): Cleo's live test of v0.2.30 found the toggle STILL slightly
// low in its box. Measured: the toggle pivot (the radio's centre) sits
// at 87.2 while the row union the box is centred on is 73.1-97.2
// (centre 85.15) — a 2.05 gap between the radio's centre and the box
// centre, from the row union's invisible TMP padding. The fix nudges
// the row by exactly that measured gap (RadioCentreOffsetPx) AFTER
// the box is placed, so the box — top and bottom edges — does not move
// at all and the radio ends up centred in it. v0.2.69: the v0.2.31
// nudge had the wrong sign (+2.05, up) — the union centre is 2.05
// BELOW the radio, so the radio must move DOWN; RadioCentreOffsetPx
// is now -2.05. Hit areas and hand poses are refit after the nudge,
// so they match the final position.
//
// The mechanism is Revival's (RevivalBriefing / ShipChoice / ShipNameBox),
// reimplemented here in our own code — no Revival code is copied:
//   - clone the row, group = null (a GAME TYPE clone would inherit the
//     mission ToggleGroup: clicking it would deselect Campaign /
//     Procedural, and SyncBridgeToggles' per-frame writes would force
//     it off), listeners replaced, not added (the clone inherits
//     OnProceduralToggled; left in place it would call
//     Loader.SetMissionType(Procedural)),
//   - re-apply every frame in a BatchUpdate postfix (isOn from the room
//     prop, interactable = IsChooser, label colour) with an `applying`
//     guard, because programmatic isOn sets fire onValueChanged,
//   - interactable = IsChooser regardless of state (the game uses
//     interactable = flag && !isOn for its rows; copied, an ON toggle
//     could never be switched off),
//   - no hand-system work: HandAnimator re-gathers FRESH on every
//     console change (unlike the pause menu's one-time Start gather),
//     which is why Revival's clones are hand-clickable with zero hand
//     code. The one preventive step is re-calling
//     HandInteraction.UpdateScaleInversion() after final parenting
//     (the v0.2.26 fix: Awake caches the scale/axis conversion in the
//     temporary pre-parenting space), plus fitting the row's
//     BoxColliders to its own rect so they cannot swallow neighbours'
//     clicks.
//
// Host-only: only the chooser (the captain, read back out of the
// mission toggles exactly the way Revival's IsChooser does) can press
// it. The setting lives in the room custom property "F3D", not in the
// toggle — LaunchGame() reads no toggle; mission type/ship live in the
// Loader singleton, set earlier by toggle handlers. Every client reads
// the prop every frame, so all four briefing consoles show the same
// state, and late joiners get the current room properties on join.
//
// Reset: a 3D-movement bool has no save-file source, so without an
// explicit reset the previous lobby's ON would leak into the next lobby
// (Loader is a session-persistent singleton; the ship toggles survive
// legitimately because GamePhase_BriefingRoom re-applies them from the
// save file). The host resets to OFF on briefing-room entry.
// v0.2.69: Cleo's live test of v0.2.68 found the box colliding with
// OPEN TO PUBLIC in a custom lobby (its bottom edge touched the OPEN TO
// PUBLIC box top; ~11 px free above toward SHIP NAME) and the text
// sitting high in the box. Three changes: (1) the v0.2.31 nudge had
// the WRONG SIGN — the union centre is 2.05 BELOW the radio (the TMP
// padding sits below the glyphs), so the radio sits 2.05 ABOVE the box
// centre and must move DOWN, not up; RadioCentreOffsetPx is now -2.05.
// (2) The whole assembly moves up AssemblyShiftUpPx (7) toward SHIP
// NAME, applied to the row BEFORE AddBox so the box follows. (3) The
// box thins: BoxTopExtraPx 10 -> 6 (frame 46 -> ~42 tall); the pre-box
// row shift is BoxTopExtraPx/2 so it follows automatically (5 -> 3).
// Expected new values (from the v0.2.68 log): row 78.1-102.2 (centre
// 90.15), frame 145.5x42.0 (69.15-111.15), radio on the box centre
// after the -2.05 nudge. The 0.0-band measurement and the Ship Name
// lookup are NOT touched in this version.
using System;
using System.Collections.Generic;
using HarmonyLib;
using StbcRevival;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Flight3D.RollPatch
{
    internal static class BriefingToggle
    {
        private static readonly Dictionary<ConsoleBriefingRoom, Toggle> toggles =
            new Dictionary<ConsoleBriefingRoom, Toggle>();
        private static readonly Dictionary<ConsoleBriefingRoom, Color[]> colours =
            new Dictionary<ConsoleBriefingRoom, Color[]>();
        // v0.2.209 (item 5): the 3D MOVEMENT box GameObjects, so the
        // AEGIS gate can hide the box with the toggle (an empty box
        // with no toggle would read as a broken panel).
        private static readonly Dictionary<ConsoleBriefingRoom, GameObject[]> boxes =
            new Dictionary<ConsoleBriefingRoom, GameObject[]>();
        private static bool _applying;
        private static DateTime _lastReset = DateTime.MinValue;
        private static bool _resetPending;

        // The briefing room's Start and BatchUpdate postfixes run LAST, after
        // Revival's own (RevivalBriefing at the default 400, ShipChoice at
        // Low, 200), as the merge notes meant: they were at Priority.High,
        // which Harmony runs FIRST, so the toggle was placed before Revival
        // had moved the game-type rows and added the ship box ("band is 0.0
        // tall ... may overlap" in the log on every entry).
        internal const int RunLast = Priority.VeryLow;

        internal static int Patch(Harmony harmony)
        {
            int hooked = 0;
            var start = AccessTools.Method(typeof(ConsoleBriefingRoom), "Start");
            if (start == null)
            {
                RollPatch.LogLine("ERROR: ConsoleBriefingRoom.Start not found; no 3D MOVEMENT toggle.");
            }
            else
            {
                harmony.Patch(start, postfix: new HarmonyMethod(typeof(BriefingToggle), nameof(Start_Postfix)) { priority = BriefingToggle.RunLast });
                hooked++;
            }
            var refresh = AccessTools.Method(typeof(ConsoleBriefingRoom), "BatchUpdate");
            if (refresh == null)
            {
                RollPatch.LogLine("ERROR: ConsoleBriefingRoom.BatchUpdate not found; 3D MOVEMENT toggle will not refresh.");
            }
            else
            {
                harmony.Patch(refresh, postfix: new HarmonyMethod(typeof(BriefingToggle), nameof(Refresh_Postfix)) { priority = BriefingToggle.RunLast });
                hooked++;
            }
            return hooked;
        }

        private static T Field<T>(ConsoleBriefingRoom console, string name) where T : class =>
            AccessTools.Field(typeof(ConsoleBriefingRoom), name)?.GetValue(console) as T;

        // Whoever can change the mission category on this console (the
        // captain, or alone as a spectator): the console makes exactly the
        // unselected categories interactable for them, so read it back
        // out of the toggles. Same readback as Revival's IsChooser.
        internal static bool IsChooser(ConsoleBriefingRoom console)
        {
            var proc = Field<Toggle>(console, "_proceduralMissionToggle");
            var camp = Field<Toggle>(console, "_campaignMissionToggle");
            return proc != null && camp != null
                && ((!proc.isOn && proc.interactable) || (!camp.isOn && camp.interactable));
        }

        private static void Start_Postfix(ConsoleBriefingRoom __instance)
        {
            var console = __instance;
            try
            {
                AddToggle(console);
            }
            catch (Exception e)
            {
                RollPatch.LogLine("3D MOVEMENT: couldn't add the briefing toggle: " + e.Message);
            }

            // Reset to OFF on briefing-room entry (host only; the four
            // consoles' Starts fire together, so one reset per entry).
            try
            {
                if (Flight3D.HostingOrAlone() && (DateTime.UtcNow - _lastReset).TotalSeconds > 5.0)
                {
                    _lastReset = DateTime.UtcNow;
                    Flight3D.Enabled = false;
                    if (Flight3D.WriteProp(false))
                    {
                        RollPatch.LogLine("3D MOVEMENT reset to OFF on briefing-room entry (" + Flight3D.RoomDiagnostics() + ").");
                    }
                    else
                    {
                        // No room yet (Start ran before the room existed):
                        // retry on the first refresh that has a room.
                        _resetPending = true;
                    }
                }
            }
            catch (Exception e)
            {
                RollPatch.LogLine("3D MOVEMENT: reset on briefing entry failed: " + e.Message);
            }
        }

        private static void AddToggle(ConsoleBriefingRoom console)
        {
            if (toggles.ContainsKey(console)) return;
            var proc = Field<Toggle>(console, "_proceduralMissionToggle");
            var camp = Field<Toggle>(console, "_campaignMissionToggle");
            if (proc == null || camp == null)
            {
                RollPatch.LogLine("3D MOVEMENT: mission toggles not found on this console; no toggle added.");
                return;
            }
            var parent = proc.transform.parent;
            if (parent == null)
            {
                RollPatch.LogLine("3D MOVEMENT: procedural row has no parent; no toggle added.");
                return;
            }

            // Cache this console's enabled/disabled label colours.
            try
            {
                var enabled = (Color)AccessTools.Field(typeof(ConsoleBriefingRoom), "_enabledOptionsColor").GetValue(console);
                var disabled = (Color)AccessTools.Field(typeof(ConsoleBriefingRoom), "_disabledOptionsColor").GetValue(console);
                colours[console] = new[] { enabled, disabled };
            }
            catch { colours[console] = new[] { Color.white, Color.grey }; }

            // ---- measure the neighbourhood, in the parent's space -------
            // The free band is between the Ship Name button's bottom and
            // the GAME TYPE header's top, minus the OpenRoom button's slot
            // (OpenRoom appears there for the master client while the room
            // is open-but-not-visible, and Revival keeps it as
            // "CREW PASSWORD" for the host — a toggle there would collide).
            var space = parent;
            var procRect = RectInSpace(proc.transform, space);
            var campRect = RectInSpace(camp.transform, space);
            var shipRect = RectOfNamedButton(console, "Ship Name Button", space);
            var openRect = RectOfNamedButton(console, "OpenRoom", space);
            var headerRect = RectOfText(console, "GAME TYPE", space);
            float rowHeight = procRect.height;
            float shipBottom = shipRect.height > 0f ? shipRect.yMin : openRect.yMax;
            float headerTop = headerRect.height > 0f ? headerRect.yMax : campRect.yMax;

            var copy = (GameObject)UnityEngine.Object.Instantiate(proc.gameObject, parent, false);
            copy.name = "3D Movement Toggle";
            var toggle = copy.GetComponent<Toggle>();
            if (toggle == null)
            {
                UnityEngine.Object.Destroy(copy);
                RollPatch.LogLine("3D MOVEMENT: cloned row has no Toggle; no toggle added.");
                return;
            }
            // (1) Out of the mission ToggleGroup. (2) Fresh listeners: the
            // clone inherits OnProceduralToggled, which would set the
            // mission type to Procedural on every click.
            // Out of the GAME TYPE group, properly. The copy registered
            // itself with the procedural row's ToggleGroup when it was
            // made (Toggle.OnEnable), and Unity's group setter does not
            // take it back out (it clears the field first, then has no
            // old group left to unregister from). Left in, the group
            // switched this toggle OFF whenever a game type was ticked:
            // turn 3D MOVEMENT on, pick REVIVAL MISSIONS, and the mission
            // launched with it off (seen live, 29 Nov 2026).
            var oldGroup = toggle.group;
            if (oldGroup != null)
            {
                try { oldGroup.UnregisterToggle(toggle); }
                catch (Exception e) { RollPatch.LogLine("3D MOVEMENT: couldn't leave the game-type toggle group: " + e.Message); }
            }
            toggle.group = null;
            toggle.onValueChanged = new Toggle.ToggleEvent();
            toggle.isOn = false;
            int labels = 0;
            foreach (var label in copy.GetComponentsInChildren<TMP_Text>(true))
            {
                // Unknown key falls back to the literal (same as Revival).
                label.SetLocalizedText("3D MOVEMENT");
                labels++;
            }

            // ---- place it in the measured free band ---------------------
            PlaceToggle(console, copy, toggle, procRect, campRect, headerRect, openRect, shipBottom, headerTop, rowHeight);
            // v0.2.30: the box grows BoxTopExtraPx taller at the top only
            // (bottom edge anchored), so shift the row up by half the extra
            // now — before hit-area fitting, the hand refresh and the box
            // measure — so the row ends up centred in the taller box.
            // Measured v0.2.29: row (-64.8,68.1)-(66.2,92.2), frame 36.0
            // tall centred on the row (62.15-98.15); after the shift the
            // row is 73.1-97.2 and the 46.0-tall frame is 62.15-108.15.
            // Clearances (log-measured): the only rect above the toggle is
            // OpenRoom (top 82.2); the row moves AWAY from it, the box is
            // raycastTarget=false, and the GAME TYPE header (top 56.6)
            // sits 5.6 below the unchanged box bottom. The Ship Name
            // button's own rect is not measurable from the log (the name
            // lookup returns not found on every console) — the live test
            // is the check that the taller top clears it.
            // v0.2.69: BoxTopExtraPx 10 -> 6 (frame 46 -> ~42 tall) and
            // the whole assembly moves up AssemblyShiftUpPx (7) toward
            // SHIP NAME — Cleo's v0.2.68 live test showed the box
            // colliding with OPEN TO PUBLIC below (~0 gap) with ~11 px
            // free above, so +7 roughly centres the box in the band.
            // The pre-box shift is BoxTopExtraPx/2 + AssemblyShiftUpPx
            // (3 + 7 = 10); the box is measured after the shift, so it
            // follows the row. Expected: row 78.1-102.2 (centre 90.15),
            // frame 145.5x42.0 (69.15-111.15).
            // v0.2.70: AssemblyShiftUpPx 7 -> 17 (+10, Cleo's ask after
            // v0.2.69, image-132). Pre-box shift is now 3 + 17 = 20.
            // Expected: row 88.1-112.2 (centre 100.15), frame
            // 145.5x42.0 (79.15-121.15), toggle at (-54.8, 100.2, 0.0).
            copy.transform.localPosition += new Vector3(0f, BoxTopExtraPx / 2f + AssemblyShiftUpPx, 0f);
            RollPatch.LogLine("3D MOVEMENT: toggle shifted up " + (BoxTopExtraPx / 2f + AssemblyShiftUpPx).ToString("F1")
                + " to centre in the taller box (top +" + BoxTopExtraPx.ToString("F1") + ") and "
                + AssemblyShiftUpPx.ToString("F1") + " toward SHIP NAME.");
            copy.transform.SetSiblingIndex(proc.transform.GetSiblingIndex() + 1);
            FitHitAreas(copy);
            RefreshHandPoses(copy);
            AddBox(console, copy, toggle, parent, procRect, campRect, headerRect);

            // v0.2.31, corrected v0.2.69: the nudge moves the row by the
            // measured radio-centre gap (RadioCentreOffsetPx) AFTER the
            // box is placed, so the box — top and bottom edges — does
            // not move and the radio ends up centred in it. The v0.2.31
            // nudge had the WRONG SIGN (+2.05, up): the union centre is
            // 2.05 BELOW the radio because the TMP padding sits below
            // the glyphs, so the radio sat 2.05 ABOVE the box centre and
            // the +2.05 nudge doubled the offset to 4.1. The radio must
            // move DOWN: RadioCentreOffsetPx is now -2.05. Refit hit
            // areas and refresh hand poses afterwards, so both match the
            // final position (they were fitted to the pre-nudge position
            // above).
            copy.transform.localPosition += new Vector3(0f, RadioCentreOffsetPx, 0f);
            RollPatch.LogLine("3D MOVEMENT: toggle nudged " + RadioCentreOffsetPx.ToString("F2")
                + " to centre the radio in the box (box top/bottom unchanged).");
            CentreBetweenShipNameAndOpen(console, copy, space, shipRect, openRect);
            FitHitAreas(copy);
            RefreshHandPoses(copy);

            toggle.onValueChanged.AddListener(on => OnToggled(console, toggle, on));
            toggles[console] = toggle;
            RollPatch.LogLine("3D MOVEMENT: toggle added at " + copy.transform.localPosition
                + " (parent=" + parent.name + ", group=" + (toggle.group == null ? "null" : "SET!")
                + ", labels=" + labels + ", isOn=" + toggle.isOn + ").");
        }

        private static void PlaceToggle(ConsoleBriefingRoom console, GameObject copy, Toggle toggle,
            Rect procRect, Rect campRect, Rect headerRect, Rect openRect,
            float shipBottom, float headerTop, float rowHeight)
        {
            var parent = copy.transform.parent;
            // Free intervals in the band [headerTop, shipBottom], with the
            // OpenRoom slot removed. Prefer the interval directly under
            // the Ship Name button; take the tallest one that fits a row.
            var intervals = new List<Vector2> { new Vector2(headerTop, shipBottom) };
            if (openRect.height > 0f && openRect.yMax > headerTop && openRect.yMin < shipBottom)
            {
                intervals.Clear();
                intervals.Add(new Vector2(headerTop, openRect.yMin));
                intervals.Add(new Vector2(openRect.yMax, shipBottom));
            }
            Vector2 best = intervals[0];
            foreach (var iv in intervals)
                if (iv.y - iv.x > best.y - best.x) best = iv;
            float centerY;
            if (best.y - best.x >= rowHeight)
            {
                centerY = (best.x + best.y) / 2f;
            }
            else
            {
                // No full row-height slot: shift the GAME TYPE header down
                // by the deficit if the gap under it allows — but only
                // when the best interval is the one under the header (the
                // lower one); the interval above OpenRoom never grows from
                // a header shift. Otherwise place centred and say so
                // loudly (the live test will show it).
                float deficit = rowHeight - (best.y - best.x);
                float gapBelowHeader = headerRect.height > 0f ? headerRect.yMin - campRect.yMax : 0f;
                bool underHeader = Mathf.Approximately(best.x, headerTop);
                if (underHeader && headerRect.height > 0f && gapBelowHeader >= deficit)
                {
                    var ht = FindText(console, "GAME TYPE");
                    if (ht != null)
                    {
                        ht.transform.localPosition += new Vector3(0f, -deficit, 0f);
                        RollPatch.LogLine("3D MOVEMENT: GAME TYPE header shifted down " + deficit.ToString("F1")
                            + " to make a full row-height slot (gap below it was " + gapBelowHeader.ToString("F1") + ").");
                        best = new Vector2(best.x - deficit, best.y);
                        centerY = (best.x + best.y) / 2f;
                    }
                    else centerY = (best.x + best.y) / 2f;
                }
                else
                {
                    centerY = (best.x + best.y) / 2f;
                    RollPatch.LogLine("WARNING: 3D MOVEMENT band is " + (best.y - best.x).ToString("F1")
                        + " tall, row needs " + rowHeight.ToString("F1")
                        + " (header gap " + gapBelowHeader.ToString("F1") + "); placed centred, may overlap — check live.");
                }
            }
            float centerX = procRect.center.x;
            var rt = copy.transform as RectTransform;
            if (rt != null)
            {
                // localPosition is the pivot point in the parent's space;
                // the clone shares the procedural row's pivot, so the band
                // centre in the parent's space is the position directly.
                // Keep the row's authored z (the clone inherits it).
                rt.localPosition = new Vector3(centerX, centerY, rt.localPosition.z);
            }
            else
            {
                copy.transform.localPosition = new Vector3(centerX, centerY, copy.transform.localPosition.z);
            }
            // The parent must actually contain the placement: if the band
            // fell outside the GAME TYPE box (e.g. a Mask would clip it),
            // say so — the live test is the judge.
            var parentRt = parent as RectTransform;
            if (parentRt != null && !parentRt.rect.Contains(new Vector2(centerX, centerY)))
                RollPatch.LogLine("WARNING: 3D MOVEMENT placement (" + centerX.ToString("F1") + "," + centerY.ToString("F1")
                    + ") is outside parent " + parent.name + " rect " + parentRt.rect + "; check it is visible live.");
            if (HasMask(parent))
                RollPatch.LogLine("3D MOVEMENT: parent chain of " + parent.name + " has a Mask; placement is inside it: "
                    + (parentRt == null || parentRt.rect.Contains(new Vector2(centerX, centerY))));
        }

        // The captain picks; for everyone else the toggle just shows the
        // room's choice.
        private static void OnToggled(ConsoleBriefingRoom console, Toggle toggle, bool on)
        {
            if (_applying) return;
            if (!IsChooser(console))
            {
                // Cannot happen through the UI (interactable=false), but
                // never let a stray event flip the room's setting.
                _applying = true;
                try { toggle.isOn = !on; } finally { _applying = false; }
                return;
            }
            Flight3D.Enabled = on;
            Flight3D.WriteProp(on);
            RollPatch.LogLine("3D MOVEMENT " + (on ? "ON" : "OFF")
                + " (host set room prop F3D=" + on + "; " + Flight3D.RoomDiagnostics() + ").");
        }

        // The ship the crew flies when it is not the plain Aegis, or null.
        // Checked twice a second (the PvP picks are room-property reads).
        private static float _shipCheckAt;
        private static string _unsupportedShip;
        private static string UnsupportedShip()
        {
            if (Time.unscaledTime < _shipCheckAt) return _unsupportedShip;
            _shipCheckAt = Time.unscaledTime + 0.5f;
            string found = null;
            try
            {
                if (PvpLobby.InPvpRoom)
                {
                    int a = PvpShipChoice.Of("A"), b = PvpShipChoice.Of("B");
                    if (a != PvpShipChoice.Aegis) found = "ship A: " + PvpShipChoice.Name(a);
                    else if (b != PvpShipChoice.Aegis) found = "ship B: " + PvpShipChoice.Name(b);
                }
                else
                {
                    // InUse, not FlownNow: a campaign mission is flown on the
                    // game's own ship whatever the ship box says, and a class
                    // whose model is not on this PC is not flown either.
                    var custom = CustomShip.InUse;
                    if (custom != null) found = custom.Name;
                }
            }
            catch { found = null; } // fail open, as the stock toggle read does
            _unsupportedShip = found;
            return found;
        }

        private static void Refresh_Postfix(ConsoleBriefingRoom __instance)
        {
            var console = __instance;
            Toggle toggle;
            if (!toggles.TryGetValue(console, out toggle) || toggle == null) return;
            try
            {
                // Deferred reset: Start ran before the room existed.
                if (_resetPending && Flight3D.HostingOrAlone() && Flight3D.CurrentRoom() != null)
                {
                    _resetPending = false;
                    Flight3D.Enabled = false;
                    if (Flight3D.WriteProp(false))
                        RollPatch.LogLine("3D MOVEMENT reset to OFF on briefing-room entry (deferred, room now available).");
                }

                // Read the room's choice. Absent is not false (see
                // Flight3D): if the room never shows a value we wrote, the
                // local flag stands and the log says so.
                var prop = Flight3D.ReadProp();
                if (prop.HasValue)
                {
                    if (prop.Value != Flight3D.Enabled)
                    {
                        Flight3D.Enabled = prop.Value;
                        RollPatch.LogLine("3D MOVEMENT " + (prop.Value ? "ON" : "OFF") + " (room prop F3D).");
                    }
                    Flight3D.CheckRoundTrip(prop.Value);
                }
                else
                {
                    Flight3D.CheckPropAbsent();
                }

                // v0.2.209 (item 5): the 3D MOVEMENT toggle only
                // exists for the AEGIS - the 3D flight work is built
                // for her bridge. Any other selected ship hides the
                // toggle (and its box) entirely. Fail-open: if the
                // ship toggle cannot be read, the button stays
                // visible (the pre-209 behaviour). Gating only;
                // what the button does when shown is unchanged.
                Toggle aegisTgl = Field<Toggle>(console, "_aegisToggle");
                Toggle entTgl = Field<Toggle>(console, "_enterpriseToggle");
                Toggle tngTgl = Field<Toggle>(console, "_tngToggle");
                bool aegisSelected = aegisTgl == null || aegisTgl.isOn;
                string shipName = "unknown";
                if (aegisTgl != null && aegisTgl.isOn) shipName = "AEGIS";
                else if (entTgl != null && entTgl.isOn) shipName = "Enterprise";
                else if (tngTgl != null && tngTgl.isOn) shipName = "TNG";
                // Revival's own ship classes (Defiant, Excelsior, Intrepid...)
                // keep the Aegis toggle on underneath (ShipChoice.Chose), and
                // a PvP room has a pick per ship (PvpShipChoice): neither is
                // the Aegis's bridge, so the stock toggle alone is not enough.
                string unsupported = UnsupportedShip();
                if (unsupported != null) { aegisSelected = false; shipName = unsupported; }
                // Hiding the toggle must not leave the room's choice ON with
                // no control to switch it off: the host resets it.
                if (!aegisSelected && Flight3D.Enabled && Flight3D.HostingOrAlone())
                {
                    Flight3D.Enabled = false;
                    Flight3D.WriteProp(false);
                    RollPatch.LogLine("3D MOVEMENT reset to OFF (selected ship: " + shipName + " - the Aegis only).");
                }
                GameObject toggleGO = toggle.gameObject;
                if (toggleGO != null && toggleGO.activeSelf != aegisSelected)
                {
                    toggleGO.SetActive(aegisSelected);
                    RollPatch.LogLine("3D MOVEMENT: briefing toggle " + (aegisSelected ? "SHOWN" : "HIDDEN") + " (selected ship: " + shipName + ").");
                }
                GameObject[] boxGos;
                if (boxes.TryGetValue(console, out boxGos) && boxGos != null)
                {
                    foreach (GameObject b in boxGos)
                    {
                        if (b != null && b.activeSelf != aegisSelected) b.SetActive(aegisSelected);
                    }
                }
                if (!aegisSelected) return;
                // Re-apply every frame: isOn from the (synced) flag,
                // interactable = chooser regardless of state (an ON toggle
                // must stay switchable-off), label colour bright when the
                // toggle is on or choosable, greyed otherwise.
                bool chooser = IsChooser(console);
                _applying = true;
                try
                {
                    if (toggle.isOn != Flight3D.Enabled) toggle.isOn = Flight3D.Enabled;
                    if (toggle.interactable != chooser) toggle.interactable = chooser;
                    Color colour;
                    Color[] pair;
                    if (colours.TryGetValue(console, out pair) && pair != null && pair.Length >= 2)
                        colour = (Flight3D.Enabled || chooser) ? pair[0] : pair[1];
                    else
                        colour = (Flight3D.Enabled || chooser) ? Color.white : Color.grey;
                    foreach (var label in toggle.GetComponentsInChildren<TMP_Text>(true))
                    {
                        // TMP's own colour (DANKDBKPDNI, what the console
                        // sets), not Graphic.color, which TMP doesn't draw with.
                        if (label.DANKDBKPDNI != colour) label.DANKDBKPDNI = colour;
                    }
                }
                finally { _applying = false; }
            }
            catch (Exception e)
            {
                _applying = false;
                RollPatch.LogLine("3D MOVEMENT: briefing refresh failed: " + e.Message);
                toggles[console] = null; // don't repeat every frame
            }
        }

        // ---- the group box (v0.2.29) --------------------------------------
        // A 9-sliced box around the toggle, built the way the game builds
        // the GAME TYPE box: two stacked Sliced Images (blue outline
        // frame over a translucent dark fill). The sprite/tint/type are
        // copied off the GAME TYPE pair on this console, so the box
        // matches exactly; the size is the toggle row's own union rect
        // plus the padding the GAME TYPE box uses, all measured at
        // runtime in the toggle's parent space. The box is a plain Image
        // (no HandInteraction, raycastTarget=false), drawn behind the
        // toggle, so it can never block a click or touch the hands.
        //
        // v0.2.30: extra box height at the TOP only (Cleo's live-test
        // feedback on v0.2.29: the top edge sat tight against the
        // toggle). The toggle row is shifted up by half this amount in
        // AddToggle before the box is measured, so the taller frame —
        // centred on the shifted row — keeps its bottom edge exactly
        // where v0.2.29 put it and the row ends up centred in it.
        private const float BoxTopExtraPx = 6f; // v0.2.69: was 10f (frame 46 tall); 6f thins it to ~42.
        // v0.2.31: the gap between the radio's visual centre and the
        // centre of the row union the box is centred on. Measured
        // v0.2.30 (log, identical on all four consoles): toggle pivot
        // 87.2, row union 73.1-97.2 (centre 85.15) — the union's
        // invisible TMP padding below the glyphs displaces it 2.05
        // from the radio. v0.2.69: the v0.2.31 nudge applied this with
        // the WRONG SIGN (+2.05, up), doubling the offset — the union
        // centre is BELOW the radio, so the radio must move DOWN.
        // Cleo's v0.2.30 screenshot confirms the toggle reads slightly
        // low in the box. The nudge is applied in AddToggle after
        // AddBox, so the box stays exactly put.
        private const float RadioCentreOffsetPx = -2.05f; // v0.2.69: was +2.05f (wrong sign).
        // v0.2.69: move the whole toggle assembly up toward SHIP NAME
        // (Cleo: the v0.2.68 box collides with OPEN TO PUBLIC below it
        // in a custom lobby). Applied to the row BEFORE AddBox, so the
        // box follows. +7 roughly centres the box in the band (~11 px
        // free above, ~0 below in v0.2.68).
        // v0.2.70: Cleo asked for +10 more (image-132, after v0.2.69:
        // the box still sits low, gap above visibly larger than the
        // ~0 gap below). 7 -> 17. The +10 uses the headroom above;
        // if the next screenshot shows it touching SHIP NAME, back
        // this number off — the Ship Name rect is not measurable
        // from the log, so the live test is the check.
        // v0.2.148: Cleo's word 24 Nov ~04:26 EST - still a little
        // too high up: 17 -> 15 (-2, a smidge). The whole assembly
        // (row + box) moves down 2: pre-box shift 20 -> 18, expected
        // row 86.1-110.2 (centre 98.15), frame 77.15-119.15, toggle
        // at (-54.8, 98.2, 0.0). Both clearances stay positive as
        // long as they were at 17 (2 px is small); the recorded
        // 13-14 fallback stays if a screenshot ever shows the box
        // touching SHIP NAME.
        private const float AssemblyShiftUpPx = 15f;
        private static void AddBox(ConsoleBriefingRoom console, GameObject toggleGO, Toggle toggle,
            Transform parent, Rect procRect, Rect campRect, Rect headerRect)
        {
            try
            {
                // Find the GAME TYPE pair: the smallest Mdeco_19 frame and
                // spr_basic_round_square_128 fill whose rects contain the
                // mission rows. (missionAssets_02 is NOT this box — it is
                // the MissionContainer panel.)
                Image frameRef = null, fillRef = null, bgRef = null;
                foreach (var img in console.GetComponentsInChildren<Image>(true))
                {
                    if (img == null || img.sprite == null) continue;
                    var r = RectInSpace(img.transform, parent);
                    if (r.width <= 0f || r.height <= 0f || !r.Contains(procRect.center)) continue;
                    float area = r.width * r.height;
                    if (img.sprite.name == "Mdeco_19")
                    {
                        if (frameRef == null || area < RectInSpace(frameRef.transform, parent).width * RectInSpace(frameRef.transform, parent).height)
                            frameRef = img;
                    }
                    else if (img.sprite.name == "spr_basic_round_square_128")
                    {
                        if (fillRef == null || area < RectInSpace(fillRef.transform, parent).width * RectInSpace(fillRef.transform, parent).height)
                            fillRef = img;
                    }
                    else if (img.sprite.name == "SPR_Box_BG" && bgRef == null)
                    {
                        bgRef = img;
                    }
                }
                if (frameRef == null || fillRef == null)
                {
                    // Fill fallback: the largest fill sprite inside the
                    // frame (its rect may not contain the row centre).
                    if (frameRef != null && fillRef == null)
                    {
                        var frameR = RectInSpace(frameRef.transform, parent);
                        foreach (var img in console.GetComponentsInChildren<Image>(true))
                        {
                            if (img == null || img.sprite == null || img.sprite.name != "spr_basic_round_square_128") continue;
                            var r = RectInSpace(img.transform, parent);
                            if (r.width <= 0f || r.height <= 0f) continue;
                            if (r.xMin >= frameR.xMin - 1f && r.xMax <= frameR.xMax + 1f
                                && r.yMin >= frameR.yMin - 1f && r.yMax <= frameR.yMax + 1f)
                            {
                                if (fillRef == null || r.width * r.height > RectInSpace(fillRef.transform, parent).width * RectInSpace(fillRef.transform, parent).height)
                                    fillRef = img;
                            }
                        }
                    }
                }
                if (frameRef == null && bgRef == null)
                {
                    RollPatch.LogLine("3D MOVEMENT: no GAME TYPE box pair found on this console (no Mdeco_19 / SPR_Box_BG); toggle has no box.");
                    return;
                }

                // Padding the GAME TYPE box uses, measured from the pair:
                // the rows' span is the campaign/procedural row unions
                // plus one pitch (the third, Revival, row below).
                var campUnion = RowUnion(Field<Toggle>(console, "_campaignMissionToggle").transform, parent);
                var procUnion = RowUnion(Field<Toggle>(console, "_proceduralMissionToggle").transform, parent);
                float pitch = campRect.center.y - procRect.center.y;
                float spanW = Mathf.Max(campUnion.width, procUnion.width);
                float spanH = (campUnion.yMax - procUnion.yMin) + pitch;
                if (spanW <= 0f) spanW = headerRect.width > 0f ? headerRect.width : procRect.width;
                if (spanH <= 0f) spanH = (campRect.yMax - procRect.yMin) + pitch;

                var toggleRt = toggleGO.transform as RectTransform;
                if (toggleRt == null)
                {
                    RollPatch.LogLine("3D MOVEMENT: toggle has no RectTransform; no box added.");
                    return;
                }
                var rowRect = RowUnion(toggleGO.transform, parent);
                float z = toggleGO.transform.localPosition.z;

                if (frameRef != null && fillRef != null)
                {
                    var frameR = RectInSpace(frameRef.transform, parent);
                    var fillR = RectInSpace(fillRef.transform, parent);
                    float padX = Mathf.Clamp((frameR.width - spanW) / 2f, 2f, 12f);
                    float padY = Mathf.Clamp((frameR.height - spanH) / 2f, 2f, 12f);
                    float insetX = Mathf.Clamp((frameR.width - fillR.width) / 2f, 0f, 12f);
                    float insetY = Mathf.Clamp((frameR.height - fillR.height) / 2f, 0f, 12f);
                    float frameW = rowRect.width + 2f * padX;
                    float frameH = Mathf.Max(rowRect.height + 2f * padY, 36f) + BoxTopExtraPx;
                    float fillW = Mathf.Max(frameW - 2f * insetX, 10f);
                    float fillH = Mathf.Max(frameH - 2f * insetY, 10f);
                    var frameGO = MakeBoxImage(parent, "3D Movement Box Frame", frameRef, rowRect.center, frameW, frameH, toggleRt, z);
                    var fillGO = MakeBoxImage(parent, "3D Movement Box Fill", fillRef, rowRect.center, fillW, fillH, toggleRt, z);
                    if (frameGO == null || fillGO == null) return;
                    int idx = toggleGO.transform.GetSiblingIndex();
                    frameGO.transform.SetSiblingIndex(idx);
                    fillGO.transform.SetSiblingIndex(idx + 1);
                    boxes[console] = new GameObject[] { frameGO, fillGO };
                    RollPatch.LogLine("3D MOVEMENT: box added (frame " + frameRef.sprite.name + " " + Fmt(frameR)
                        + ", fill " + fillRef.sprite.name + " " + Fmt(fillR)
                        + "; row " + Fmt(rowRect) + ", pad " + padX.ToString("F1") + "/" + padY.ToString("F1")
                        + ", inset " + insetX.ToString("F1") + "/" + insetY.ToString("F1")
                        + " -> frame " + frameW.ToString("F1") + "x" + frameH.ToString("F1")
                        + ", fill " + fillW.ToString("F1") + "x" + fillH.ToString("F1") + ").");
                }
                else if (bgRef != null)
                {
                    // Single-sprite fallback (SPR_Box_BG): one baked box,
                    // same size as the frame would have been (v0.2.30: the
                    // same +BoxTopExtraPx top growth, centred on the
                    // shifted row, so the bottom edge stays put here too).
                    float padX = 6f, padY = 2f;
                    float frameW = rowRect.width + 2f * padX;
                    float frameH = Mathf.Max(rowRect.height + 2f * padY, 36f) + BoxTopExtraPx;
                    var bgGO = MakeBoxImage(parent, "3D Movement Box", bgRef, rowRect.center, frameW, frameH, toggleRt, z);
                    if (bgGO == null) return;
                    bgGO.transform.SetSiblingIndex(toggleGO.transform.GetSiblingIndex());
                    boxes[console] = new GameObject[] { bgGO };
                    RollPatch.LogLine("3D MOVEMENT: box added (single-sprite fallback " + bgRef.sprite.name
                        + "; row " + Fmt(rowRect) + " -> box " + frameW.ToString("F1") + "x" + frameH.ToString("F1") + ").");
                }
                else
                {
                    RollPatch.LogLine("3D MOVEMENT: GAME TYPE frame found but no fill and no SPR_Box_BG fallback; toggle has no box.");
                }
            }
            catch (Exception e)
            {
                RollPatch.LogLine("3D MOVEMENT: box add failed: " + e.Message);
            }
        }

        // A row's full visual span: the radio rect plus its label text
        // rects, in the given space. (The Toggle's own RectTransform is
        // just the 20x20 radio; the label extends far to the right.)
        private static Rect RowUnion(Transform row, Transform space)
        {
            if (row == null) return new Rect();
            var u = RectInSpace(row, space);
            foreach (var tmp in row.GetComponentsInChildren<TMP_Text>(true))
            {
                if (tmp == null) continue;
                var r = RectInSpace(tmp.transform, space);
                if (r.width > 0f && r.height > 0f) u = UnionRect(u, r);
            }
            return u;
        }

        private static Rect UnionRect(Rect a, Rect b)
        {
            if (a.width <= 0f && a.height <= 0f) return b;
            if (b.width <= 0f && b.height <= 0f) return a;
            return Rect.MinMaxRect(Mathf.Min(a.xMin, b.xMin), Mathf.Min(a.yMin, b.yMin),
                Mathf.Max(a.xMax, b.xMax), Mathf.Max(a.yMax, b.yMax));
        }

        // A fresh background Image copying a reference Image's look
        // (sprite, tint, sliced type). Plain Image: no HandInteraction,
        // raycastTarget=false, so it can never eat a click.
        private static GameObject MakeBoxImage(Transform parent, string name, Image reference,
            Vector2 center, float w, float h, RectTransform like, float z)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var img = go.AddComponent<Image>();
            var rt = go.transform as RectTransform;
            if (rt == null)
            {
                RollPatch.LogLine("3D MOVEMENT: " + name + " has no RectTransform; skipped.");
                UnityEngine.Object.Destroy(go);
                return null;
            }
            img.sprite = reference.sprite;
            img.color = reference.color;
            img.type = Image.Type.Sliced;
            img.fillCenter = reference.fillCenter;
            img.raycastTarget = false;
            rt.anchorMin = like.anchorMin;
            rt.anchorMax = like.anchorMax;
            rt.pivot = like.pivot;
            rt.sizeDelta = new Vector2(w, h);
            rt.localPosition = new Vector3(center.x, center.y, z);
            return go;
        }

        // ---- measurement helpers ------------------------------------------

        // A transform's rect in another transform's space, via world corners.
        // The toggle and its box, centred in the gap between Revival's SHIP NAME button and OPEN TO PUBLIC, measured
        // rather than shifted by a fixed amount: the fixed shifts were tuned while the toggle was placed before SHIP NAME
        // existed, and once it was placed after (so it sees the finished layout) they carried it onto SHIP NAME.
        private static void CentreBetweenShipNameAndOpen(ConsoleBriefingRoom console, GameObject toggleGO, Transform space, Rect shipRect, Rect openRect)
        {
            try
            {
                if (shipRect.height <= 0f || openRect.height <= 0f || shipRect.yMin <= openRect.yMax) return;
                if (!boxes.TryGetValue(console, out var parts) || parts == null || parts.Length == 0 || parts[0] == null) return;
                var frame = RectInSpace(parts[0].transform, space);
                if (frame.height <= 0f) return;
                float gap = shipRect.yMin - openRect.yMax;
                float delta = (shipRect.yMin + openRect.yMax) / 2f - frame.center.y;
                var move = space.TransformVector(new Vector3(0f, delta, 0f));
                toggleGO.transform.position += move;
                foreach (var part in parts) if (part != null) part.transform.position += move;
                RollPatch.LogLine("3D MOVEMENT: toggle and box moved " + delta.ToString("F1") + " to centre between SHIP NAME (bottom "
                    + shipRect.yMin.ToString("F1") + ") and OPEN TO PUBLIC (top " + openRect.yMax.ToString("F1") + "): gap "
                    + gap.ToString("F1") + ", box " + frame.height.ToString("F1") + (frame.height > gap ? " (taller than the gap: they touch)" : "") + ".");
            }
            catch (Exception e) { RollPatch.LogLine("3D MOVEMENT: centring between SHIP NAME and OPEN TO PUBLIC: " + e.Message); }
        }

        private static Rect RectInSpace(Transform t, Transform space)
        {
            var rt = t as RectTransform;
            if (rt == null || space == null) return new Rect();
            var corners = new Vector3[4];
            rt.GetWorldCorners(corners);
            float xMin = float.MaxValue, yMin = float.MaxValue, xMax = float.MinValue, yMax = float.MinValue;
            foreach (var c in corners)
            {
                var p = space.InverseTransformPoint(c);
                xMin = Mathf.Min(xMin, p.x); xMax = Mathf.Max(xMax, p.x);
                yMin = Mathf.Min(yMin, p.y); yMax = Mathf.Max(yMax, p.y);
            }
            return Rect.MinMaxRect(xMin, yMin, xMax, yMax);
        }

        private static Rect RectOfNamedButton(ConsoleBriefingRoom console, string name, Transform space)
        {
            foreach (var b in console.GetComponentsInChildren<Button>(true))
            {
                if (b != null && b.name == name) return RectInSpace(b.transform, space);
            }
            return new Rect();
        }

        // TMP's text property is obfuscated in this build; read it the way
        // Revival does (get_text), with fallbacks.
        private static string ReadText(TMP_Text tmp)
        {
            try
            {
                var getText = AccessTools.Method(typeof(TMP_Text), "get_text");
                if (getText != null) return getText.Invoke(tmp, null) as string;
            }
            catch { }
            try { return Traverse.Create(tmp).Property("text").GetValue<string>(); }
            catch { }
            try { return Traverse.Create(tmp).Property("OIKALDNFGKE").GetValue<string>(); }
            catch { return null; }
        }

        private static TMP_Text FindText(ConsoleBriefingRoom console, string wanted)
        {
            foreach (var tmp in console.GetComponentsInChildren<TMP_Text>(true))
            {
                if (tmp == null) continue;
                var text = ReadText(tmp);
                if (text != null && text.Trim().Equals(wanted, StringComparison.OrdinalIgnoreCase)) return tmp;
            }
            return null;
        }

        private static Rect RectOfText(ConsoleBriefingRoom console, string wanted, Transform space)
        {
            var tmp = FindText(console, wanted);
            return tmp != null ? RectInSpace(tmp.transform, space) : new Rect();
        }

        private static bool HasMask(Transform t)
        {
            for (var p = t; p != null; p = p.parent)
            {
                if (p.GetComponent<Mask>() != null || p.GetComponent<RectMask2D>() != null) return true;
            }
            return false;
        }

        private static string Fmt(Rect r)
        {
            if (r.height <= 0f && r.width <= 0f) return "(not found)";
            return "(" + r.xMin.ToString("F1") + "," + r.yMin.ToString("F1") + ")-("
                + r.xMax.ToString("F1") + "," + r.yMax.ToString("F1") + ")";
        }

        // ---- hit areas ------------------------------------------------------
        // A cloned row carries row-wide BoxColliders that can swallow
        // neighbours' clicks. Fit them to the toggle's own rect (same
        // mechanism as Revival's ShipChoice.FitHitAreas, reimplemented):
        // the rectangle in each collider's own axes, keeping its depth.
        private static void FitHitAreas(GameObject go)
        {
            try
            {
                var rt = go.transform as RectTransform;
                if (rt == null) return;
                var corners = new Vector3[4];
                rt.GetWorldCorners(corners);
                var fitted = new List<string>();
                foreach (var c in go.GetComponentsInChildren<BoxCollider>(true))
                {
                    var t = c.transform;
                    Vector3 a = t.InverseTransformPoint(corners[0]), b = t.InverseTransformPoint(corners[2]);
                    var ext = new Vector3(Mathf.Abs(b.x - a.x), Mathf.Abs(b.y - a.y), Mathf.Abs(b.z - a.z));
                    int depth = ext.x <= ext.y && ext.x <= ext.z ? 0 : ext.y <= ext.z ? 1 : 2;
                    string was = c.size.x.ToString("F1") + "x" + c.size.y.ToString("F1") + "x" + c.size.z.ToString("F1");
                    Vector3 centre = c.center, size = c.size;
                    for (int i = 0; i < 3; i++)
                        if (i != depth) { centre[i] = (a[i] + b[i]) / 2f; size[i] = Mathf.Max(1e-3f, ext[i]); }
                    c.center = centre; c.size = size;
                    fitted.Add(t.name + " " + was + " -> " + c.size.x.ToString("F1") + "x" + c.size.y.ToString("F1") + "x" + c.size.z.ToString("F1"));
                }
                RollPatch.LogLine("3D MOVEMENT: hit areas fitted (" + (fitted.Count == 0 ? "none found" : string.Join("; ", fitted.ToArray())) + ").");
            }
            catch (Exception e)
            {
                RollPatch.LogLine("3D MOVEMENT: FitHitAreas failed: " + e.Message);
            }
        }

        // HandInteraction.Awake caches the scale/axis conversion in the
        // temporary pre-parenting space (the v0.2.26 finding). Refresh it
        // now that the clone has its final parent and position, and run
        // one BatchUpdate so the trigger geometry matches the final rect.
        // No rebuild, no list replacement, no pointer suppression.
        private static void RefreshHandPoses(GameObject go)
        {
            try
            {
                int n = 0;
                foreach (var hand in go.GetComponentsInChildren<HandInteraction>(true))
                {
                    if (hand == null) continue;
                    try { hand.UpdateScaleInversion(); hand.BatchUpdate(); n++; }
                    catch (Exception e) { RollPatch.LogLine("3D MOVEMENT: hand refresh failed on " + hand.name + ": " + e.Message); }
                }
                RollPatch.LogLine("3D MOVEMENT: hand poses refreshed on " + n + " HandInteraction(s).");
            }
            catch (Exception e)
            {
                RollPatch.LogLine("3D MOVEMENT: hand refresh failed: " + e.Message);
            }
        }
    }
}
