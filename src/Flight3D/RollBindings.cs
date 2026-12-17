// RollBindings - was RollPatch.dll v0.2.233 (rocky.stbc.flight3d.roll).
// Roll / 3D-move keybindings + hand bridge for the keybind menu rows.
// Gated by the F3D toggle (Flight3D.Enabled). Toggle off = vanilla, except the hotkey + ROLL rows (section 9).
// Merged into StbcRevival.dll (Revival 0.8.5); namespace and file name unchanged.
// RollBindings — Roll Left / Roll Right in the game's KEYBINDINGS menu.
// Replaces the hardcoded H/J of v0.1.x with real, rebindable bindings.
//
// How the game's binding system works (decompiled from the installed
// Assembly-CSharp.dll; evidence in ../research/keybind-*.txt):
// - SVR.KeyBinding (real name SVR.MABFFPBKABH) is a FIXED enum, 19 values
//   (None..VoiceCommand, COUNT = 19). It cannot gain new members at runtime.
// - SVR.Inputs (real name SVR.GJDABPJJLBF) keeps two static arrays,
//   Bindings_Primary / Bindings_Secondary, both KeyCode[19], indexed by
//   (int)KeyBinding. GetBoundKey(action) is Input.GetKey(primary) ||
//   Input.GetKey(secondary). LoadKeys/StoreKeys persist per action to
//   PlayerPrefs keys "bindNamePrimary_<ActionName>" /
//   "bindNameSecondary_<ActionName>". ResetKeys zeroes the arrays, then
//   writes the built-in defaults. StoreKeys runs when the keybind menu
//   closes (KeybindUI.OnDisable); LoadKeys runs from InputManager.Start.
// - The menu (UI.KeybindUI) builds one KeybindEntry per KeybindButton x
//   primary/secondary in CreateKeybindEntries (called from Awake).
//   Clicking a key box -> BeginRebind -> KeybindUI.Update sees anyKeyDown
//   -> TryRebind -> Inputs.RebindKeyForAction(action, allowMouse, secondary).
//   Escape clears the binding (CheckBindableKey). Pages are KeybindPage
//   GameObjects; PanelTab.ShowPage activates one page at a time.
//   MaxPages = _pages.Length, so appending a page just works.
//
// What we do, in our own files only:
// 1. Extend the game's binding arrays at runtime from KeyCode[19] to
//    KeyCode[23] (copy + replace the static fields; every reader looks the
//    arrays up by field, so all of them see the longer arrays). Our actions
//    are (KeyBinding)19 = RollLeft, (KeyBinding)20 = RollRight,
//    (KeyBinding)21 = MoveUp and (KeyBinding)22 = MoveDown. No game
//    code is changed: GetBoundKey, RebindKeyForAction, LoadKeys, StoreKeys,
//    ResetKeys, CountBindings all loop the array length, so they all work
//    for the new slots. PlayerPrefs keys become "bindNamePrimary_19" etc.
//    (an unnamed enum value stringifies to its number). Defaults are the
//    arrow keys (v0.2.68: Left/Right = roll, Up/Down = 3D move), applied,
//    then LoadKeys re-runs so saved rebinds win. A postfix on
//    Inputs.ResetKeys re-applies our defaults after a reset. A one-time
//    migration (see ExtendStore) moves saved H/J roll bindings to the
//    arrows; a binding customized to anything else is never touched.
// 2. Add four rows to the HELM tab, on a NEW page 3 (v0.2.1; v0.2.0 put
//    them on page 2 and they ran off the bottom of the panel). The page is
//    a clone of the Helm page-2 KeybindPage GameObject with its built-in
//    rows removed, appended to the Helm PanelTab's _pages array — so the
//    game's own paging (ChangePage clamps to MaxPages, SelectPage shows
//    "n/3") treats it exactly like a built-in page. The rows themselves
//    are clones of the FULL STOP row's GameObject, with their
//    KeybindButton._input pointed at our actions and their labels set to
//    ROLL LEFT / ROLL RIGHT / 3D MOVE UP / 3D MOVE DOWN. They are appended to KeybindUI._keybinds
//    before CreateKeybindEntries runs (Harmony prefix on KeybindUI.Awake),
//    so the game's own entry building, click-to-rebind, Escape-to-clear,
//    Reset and ShowKey flows all treat them exactly like built-in rows.
//    If the menu was already built, entries are created by hand and
//    appended instead.
//    v0.2.2 fixed the page-3 container lookup: v0.2.1 searched the clone
//    for the ORIGINAL page's name, but the clone is renamed before the
//    search and the rows are direct children of the page (KeybindPage has
//    no container field), so the name no longer exists in the clone and
//    the lookup always failed — no page 3 at all. The container is now
//    found as the parent of the clone's own FULL STOP row (the same
//    relationship v0.2.0 used on page 2), and if page 3 still can't be
//    built the rows fall back to page 2 instead of vanishing.
//    v0.2.3 moves the rows to the TOP of page 3: v0.2.2 placed them at
//    the template's (FULL STOP's) slot — the bottom of the page, with a
//    big empty gap above. They now sit in the top two row slots, the
//    same positions the built-in rows occupy on page 2. (On the page-2
//    fallback the old placement is kept, so they can't overlap the
//    built-in rows there.)
//    v0.2.68 adds the 3D MOVE UP / DOWN rows in the next two slots
//    (steps 2 and 3). Helm page 2 has only three rows, so the authored
//    rows for those slot positions live on Helm page 1 (the Steer /
//    Elevate rows); the move rows clone those, same principle as
//    v0.2.24. The game's own pages prove four rows fit: Helm page 1
//    already shows four.
// 3. Make the rows actually hoverable/clickable (v0.2.1–v0.2.4). The
//    mouse path is HandPointer.PickMouseTarget: it only ever considers
//    HandAnimator.AvailableInteractions, and only those whose
//    MouseTriggerCollider the mouse ray hits. AvailableInteractions is
//    rebuilt by RebuildAvailableInteractions, which — while a popup is
//    open (HandAnimator.PEDDEKPBJDL) — uses the popup's control snapshot
//    JCBMFLAAFND, taken when the popup opened. The keybind menu is such
//    a popup, and it has NO ConsoleBase ancestor at all, so no console
//    re-gather can ever contain our rows.
//    v0.2.1's refresh was wrong twice over, and the live log proves it:
//    it verified the console list (DPAFLMHJMEC) instead of the popup
//    snapshot, found 0/4 ("menu console=none"), and it ran exactly once
//    — RollPatch.Update only polls while !RowsAdded, so the 30-try retry
//    never ran and its warning never fired. The snapshot is taken when
//    the menu opens, and our rows are made just after (KeybindUI.Awake
//    / the late path), so the snapshot never has them; the built-in rows
//    are in it because they existed when the popup opened.
//    v0.2.4 fixes it with the game's own pattern, copied from Revival's
//    settings list (RevivalSettings.OfferRows): while the menu is open,
//    every frame check each animator's popup snapshot; if the popup is
//    ours and the snapshot lacks our rows, replace it with a fresh
//    gather from the popup root, flag the change, and trigger a rebuild
//    (HandInteractionEnabledChanged). Our cloned rows also get
//    _sideRestriction = Either, like Revival's clones. No new input
//    flow, no VR-specific handling: the rows go through the exact same
//    lists as the built-in rows. (Cleo's ruling, 17 Nov 2026.)
// 4. The roll patch reads Inputs.GetBoundKey(RollLeft/RollRight) instead
//    of hardcoded keys. If the store extension ever fails, it falls back
//    to the hardcoded arrow keys and logs loudly; the menu rows are only added
//    when the extension succeeded, so ShowKey can never index out of range.
//
// Cleo's rulings (17 Nov 2026, arrows 19 Nov 2026): rows are named
// "Roll Left", "Roll Right", "3D Move Up" and "3D Move Down"; defaults
// Left Arrow = Roll Left, Right Arrow = Roll Right (H/J before v0.2.68),
// Up Arrow = 3D Move Up, Down Arrow = 3D Move Down. The move rows are
// keyboard control of the spring elevation while the toggle is ON and
// inert while it is OFF, exactly like roll. Rows live on Helm page 3;
// they must behave exactly like the built-in rows in VR and PC.
// v0.2.15 (the live mechanism): at the native HandAnimator rebuild,
// temporarily supply the eight boxes (four rows x primary/secondary),
// then restore the original array; after a keybind page transition,
// request one normal hand rebuild; for ONLY those eight boxes,
// supplement the missing mouse-hit step by nominating the real
// interaction and invoking the game-wired Unity Button on an actual
// mouse-down. The stock
// HandPointer keeps running; its event queue is required. Do NOT
// suppress HandPointer.PickMouseTarget, do NOT do repeated hand
// rebuilds, do NOT do broad list replacement, do NOT force animation
// targets. The v0.2.5 offer, the v0.2.14 Start prefix + 4 Hz notify,
// and the v0.2.11/v0.2.13 diagnostic logging were removed in v0.2.67
// (superseded / diagnostic-only; git has them).
//
using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using KeyBinding = SVR.MABFFPBKABH;
using Inputs = SVR.GJDABPJJLBF;

namespace Flight3D.RollPatch
{
    internal static class RollBindings
    {
        // Our actions: just past the game's KeyBinding.COUNT (19).
        internal const int RollLeftId = 19;
        internal const int RollRightId = 20;
        internal const int MoveUpId = 21;
        internal const int MoveDownId = 22;
        internal static readonly KeyBinding RollLeft = (KeyBinding)RollLeftId;
        internal static readonly KeyBinding RollRight = (KeyBinding)RollRightId;
        internal static readonly KeyBinding MoveUp = (KeyBinding)MoveUpId;
        internal static readonly KeyBinding MoveDown = (KeyBinding)MoveDownId;

        // Cleo's defaults (v0.2.68): the arrow keys. Roll was H/J before.
        internal const KeyCode DefaultRollLeft = KeyCode.LeftArrow;
        internal const KeyCode DefaultRollRight = KeyCode.RightArrow;
        internal const KeyCode DefaultMoveUp = KeyCode.UpArrow;
        internal const KeyCode DefaultMoveDown = KeyCode.DownArrow;

        internal static bool StoreExtended;
        internal static bool RowsAdded; // at least one KeybindUI instance has the rows
        // v0.2.14: per-instance guard. The old single RowsAdded static let
        // the first KeybindUI patched (v0.2.6) skip a second live instance
        // entirely, and let the Start prefix double-count. Rows are now
        // tracked by KeybindUI instance ID; RowsAdded stays as the
        // "any instance has rows" flag the Update poll gates on.
        private static HashSet<int> _rowsAddedUIIds = new HashSet<int>();
        internal static bool Page3Added;
        private static bool _fallbackWarned;
        private static UI.KeybindUI _cachedUI;
        // Every keybind menu seen so far (destroyed ones are dropped as they are found).
        private static readonly List<UI.KeybindUI> _knownUIs = new List<UI.KeybindUI>();
        private static KeybindButton _leftRow;
        private static KeybindButton _rightRow;
        private static KeybindButton _upRow;
        private static KeybindButton _downRow;
        private static int _helmTabIndex = -1;

        private static void Log(string line)
        {
            RollPatch.LogLine(line);
        }

        // --- the game's binding store, extended --------------------------------
        // Swap Bindings_Primary/Secondary from KeyCode[19] to KeyCode[23].
        // Safe: every reader looks the arrays up by field and indexes by
        // (int)KeyBinding; nothing caches the length or iterates the enum.
        // (Inputs.Update fills a caller-provided button array from named
        // actions only; it never walks the binding arrays.)
        internal static bool ExtendStore()
        {
            if (StoreExtended) return true;
            try
            {
                var t = Traverse.Create(typeof(Inputs));
                var primary = t.Field("Bindings_Primary").GetValue<KeyCode[]>();
                var secondary = t.Field("Bindings_Secondary").GetValue<KeyCode[]>();
                if (primary == null || secondary == null)
                {
                    Log("ERROR: binding store fields not found; roll keys stay hardcoded to the arrow keys.");
                    return false;
                }
                if (primary.Length > MoveDownId && secondary.Length > MoveDownId)
                {
                    // Already extended (e.g. a second load in this session).
                    StoreExtended = true;
                    return true;
                }
                var p2 = new KeyCode[MoveDownId + 1];
                var s2 = new KeyCode[MoveDownId + 1];
                Array.Copy(primary, p2, primary.Length);
                Array.Copy(secondary, s2, secondary.Length);
                t.Field("Bindings_Primary").SetValue(p2);
                t.Field("Bindings_Secondary").SetValue(s2);
                ApplyRollDefaults();
                // Saved rebinds win over defaults. LoadKeys loops the array
                // length, so with the longer arrays it reads our slots too
                // (PlayerPrefs "bindNamePrimary_19" .. "_22"). Idempotent:
                // it only overwrites slots that have a saved key.
                Inputs.LoadKeys();
                // v0.2.68: roll defaults moved H/J -> arrows. A saved H/J
                // is the old default, not a choice, so migrate it once.
                // Anything else a player saved is left alone, and the
                // PlayerPrefs flag makes this run once ever — a player who
                // deliberately rebinds back to H/J is never re-migrated.
                MigrateRollKeysToArrows();
                StoreExtended = true;
                Log("binding store extended: 19 -> 23 slots. Roll Left = "
                    + Inputs.LookupKey(RollLeft, false) + ", Roll Right = "
                    + Inputs.LookupKey(RollRight, false) + ", 3D Move Up = "
                    + Inputs.LookupKey(MoveUp, false) + ", 3D Move Down = "
                    + Inputs.LookupKey(MoveDown, false) + " (defaults: arrow keys).");
                return true;
            }
            catch (Exception e)
            {
                Log("ERROR: extending binding store failed (" + e.Message + "); roll keys stay hardcoded to the arrow keys.");
                return false;
            }
        }

        // One-time migration for the v0.2.68 default change (H/J -> arrows).
        // Runs after LoadKeys, so the arrays hold the saved values: a slot
        // that still reads the OLD default is migrated; any other value —
        // a deliberate rebind — is untouched. Persists via StoreKeys so the
        // migration survives a session that never opens the keybind menu
        // (StoreKeys normally runs only on menu close). The flag is set
        // even when nothing migrates, so this runs exactly once ever.
        private static void MigrateRollKeysToArrows()
        {
            const string flagKey = "Flight3D_RollArrowsMigrated";
            try
            {
                if (PlayerPrefs.GetInt(flagKey, 0) != 0) return;
                var t = Traverse.Create(typeof(Inputs));
                var p = t.Field("Bindings_Primary").GetValue<KeyCode[]>();
                bool migrated = false;
                if (p != null && p.Length > RollRightId)
                {
                    if (p[RollLeftId] == KeyCode.H) { p[RollLeftId] = DefaultRollLeft; migrated = true; }
                    if (p[RollRightId] == KeyCode.J) { p[RollRightId] = DefaultRollRight; migrated = true; }
                }
                PlayerPrefs.SetInt(flagKey, 1);
                PlayerPrefs.Save();
                if (migrated)
                {
                    Inputs.StoreKeys();
                    Log("roll defaults migrated: saved H/J -> arrow keys (one-time, v0.2.68).");
                }
            }
            catch (Exception e)
            {
                Log("WARNING: roll-key migration skipped (" + e.Message + "); saved H/J stays until rebound.");
            }
        }

        // The defaults for our four slots. Called after extension and after
        // every Inputs.ResetKeys (postfix), so RESET KEYBINDS restores the
        // arrow keys. Guards the array length: if ResetKeys runs before our
        // extension (InputManager.Start at boot), this is a silent no-op.
        internal static void ApplyRollDefaults()
        {
            try
            {
                var t = Traverse.Create(typeof(Inputs));
                var p = t.Field("Bindings_Primary").GetValue<KeyCode[]>();
                var s = t.Field("Bindings_Secondary").GetValue<KeyCode[]>();
                if (p == null || s == null || p.Length <= MoveDownId || s.Length <= MoveDownId) return;
                p[RollLeftId] = DefaultRollLeft;
                p[RollRightId] = DefaultRollRight;
                p[MoveUpId] = DefaultMoveUp;
                p[MoveDownId] = DefaultMoveDown;
                s[RollLeftId] = KeyCode.None;
                s[RollRightId] = KeyCode.None;
                s[MoveUpId] = KeyCode.None;
                s[MoveDownId] = KeyCode.None;
            }
            catch { }
        }

        // Postfix on Inputs.ResetKeys: the game zeroes the arrays and writes
        // its own defaults; ours go back in right after.
        internal static void ResetKeys_Postfix()
        {
            ApplyRollDefaults();
        }

        // --- reads used by the roll patch --------------------------------------
        internal static bool RollLeftHeld()
        {
            if (StoreExtended) return Inputs.GetBoundKey(RollLeft);
            WarnFallbackOnce();
            return Input.GetKey(DefaultRollLeft);
        }

        internal static bool RollRightHeld()
        {
            if (StoreExtended) return Inputs.GetBoundKey(RollRight);
            WarnFallbackOnce();
            return Input.GetKey(DefaultRollRight);
        }

        // v0.2.68: 3D MOVE keys. Same shape as the roll reads: the bound
        // keys while the store is extended, the hardcoded arrow defaults
        // while it is not. The toggle gate lives in RollPatch.Update
        // (LocalElevation is forced 0 while OFF), not here.
        internal static bool MoveUpHeld()
        {
            if (StoreExtended) return Inputs.GetBoundKey(MoveUp);
            WarnFallbackOnce();
            return Input.GetKey(DefaultMoveUp);
        }

        internal static bool MoveDownHeld()
        {
            if (StoreExtended) return Inputs.GetBoundKey(MoveDown);
            WarnFallbackOnce();
            return Input.GetKey(DefaultMoveDown);
        }

        private static void WarnFallbackOnce()
        {
            if (_fallbackWarned) return;
            _fallbackWarned = true;
            Log("WARNING: binding store not extended; using hardcoded arrow-key fallback.");
        }

        // --- the menu rows ------------------------------------------------------
        // Harmony prefix on KeybindUI.Awake: Awake calls CreateKeybindEntries
        // first thing, so extending _keybinds here means the game's own entry
        // building picks our rows up, and InitListeners wires their clicks.
        internal static void KeybindUI_Awake_Prefix(UI.KeybindUI __instance)
        {
            try { EnsureRollRows(__instance); }
            catch (Exception e) { Log("keybind Awake prefix failed: " + e.Message); }
        }

        // SelectPage is the precise moment page 3 becomes active. This does
        // not edit any HandAnimator list or page state: it sets the game's
        // own rebuild flag once, exactly as a normal interaction enable does.
        internal static void KeybindUI_SelectPage_Postfix(UI.KeybindUI __instance)
        {
            try
            {
                // A page-arrow click can complete after its former key-box
                // target has already received the click. Clear that hidden
                // entry rather than leaving the menu in rebind mode.
                Traverse.Create(__instance).Field("IENJDKIABNP").SetValue(null);
                AccessTools.Field(typeof(Inputs), "<ICLBNPJECHL>k__BackingField")?.SetValue(null, false);
                var hint = Traverse.Create(__instance).Field("_hintText").GetValue<GameObject>();
                if (hint != null) hint.SetActive(false);

                var type = AccessTools.TypeByName("HandAnimator");
                var notify = type != null ? AccessTools.Method(type, "HandInteractionEnabledChanged") : null;
                if (type == null || notify == null) return;
                int count = 0;
                foreach (var obj in UnityEngine.Object.FindObjectsOfType(type))
                {
                    try { notify.Invoke(obj, null); count++; }
                    catch { }
                }
                Log("keybind page selected: requested native hand rebuild for " + count + " animator(s).");
            }
            catch (Exception e) { Log("keybind page hand refresh skipped: " + e.Message); }
        }

        // Poll from RollPatch.Update (once a second) until the rows exist:
        // covers the menu having been built before our plugin loaded.
        // (The hand interaction for the rows is supplied separately,
        // inside HandAnimator's native rebuild — the old v0.2.1 refresh
        // that lived here ran exactly once and verified the wrong list.)
        // v0.2.14: poll EVERY live KeybindUI instance, not just the first
        // FindObjectOfType returns — the pause menu exists in more than
        // one loaded scene, so there can be two live KeybindUIs at once;
        // v0.2.6 patched only the first and the other kept 2 pages.
        internal static void PollForMenu()
        {
            try
            {
                foreach (var c in Diag13SceneObjects(typeof(UI.KeybindUI)))
                {
                    var ui = c as UI.KeybindUI;
                    if (ui != null) EnsureRollRows(ui);
                }
            }
            catch { }
        }

        // True when every live KeybindUI instance has the rows (or there
        // is no KeybindUI in the scene yet and at least one instance got
        // them earlier — the Update poll then stays quiet). False while
        // any live instance still lacks them, so the poll keeps running.
        internal static bool AllMenusHaveRows()
        {
            try
            {
                var uis = Diag13SceneObjects(typeof(UI.KeybindUI));
                // No menu alive: nothing lacks rows (the next one gets
                // them from the Awake prefix), so the poll can rest
                // instead of scanning every second until one exists.
                if (uis.Count == 0) return true;
                foreach (var c in uis)
                {
                    var ui = c as UI.KeybindUI;
                    if (ui != null && !_knownUIs.Contains(ui)) _knownUIs.Add(ui);
                    if (ui != null && !_rowsAddedUIIds.Contains(ui.GetInstanceID())) return false;
                }
                return true;
            }
            catch { return RowsAdded; }
        }

        internal static bool EnsureRollRows(UI.KeybindUI ui)
        {
            if (ui == null) return false;
            if (!_knownUIs.Contains(ui)) _knownUIs.Add(ui);
            // v0.2.14: per-instance guard — a second live KeybindUI must
            // get its own rows, not be skipped by the first instance's flag.
            int uiId = ui.GetInstanceID();
            if (_rowsAddedUIIds.Contains(uiId)) return true;
            if (!StoreExtended && !ExtendStore()) return false;
            try
            {
                var keybinds = Traverse.Create(ui).Field("_keybinds").GetValue<KeybindButton[]>();
                if (keybinds == null)
                {
                    Log("ERROR: KeybindUI._keybinds is null; cannot add roll rows.");
                    return false;
                }
                foreach (var b in keybinds)
                {
                    // Rows already present on THIS instance (added by an
                    // earlier call this session): mark this instance done
                    // and point the row statics at its rows if unset.
                    if (b != null && (int)ButtonAction(b) == RollLeftId)
                    {
                        _rowsAddedUIIds.Add(uiId);
                        RowsAdded = true;
                        if (_leftRow == null || _rightRow == null || _upRow == null || _downRow == null) FindExistingRows(keybinds);
                        return true;
                    }
                }
                KeybindButton template = null;
                KeybindButton topPoseTemplate = null;
                KeybindButton middlePoseTemplate = null;
                foreach (var b in keybinds)
                {
                    if (b == null) continue;
                    var existingAction = ButtonAction(b);
                    if (existingAction == KeyBinding.Helm_FullStop) template = b;
                    else if (existingAction == KeyBinding.Helm_ThrottleUp) topPoseTemplate = b;
                    else if (existingAction == KeyBinding.Helm_ThrottleDown) middlePoseTemplate = b;
                }
                // v0.2.68: pose templates for the 3rd/4th slots. Helm page 2
                // has only three rows, so the authored rows for those slot
                // positions are the 3rd/4th rows of Helm page 1 (the Steer /
                // Elevate rows), top-first by anchored Y. Falls back to the
                // FULL STOP template if a page-1 row is missing.
                var page1Rows = HelmPage1Rows(keybinds, template);
                KeybindButton thirdSlotTemplate = page1Rows.Count > 2 ? page1Rows[2] : template;
                KeybindButton fourthSlotTemplate = page1Rows.Count > 3 ? page1Rows[3] : template;
                if (template == null)
                {
                    Log("ERROR: no Helm_FullStop row found in the keybind menu; cannot clone roll rows.");
                    return false;
                }
                // v0.2.1: the rows live on a NEW Helm page 3. v0.2.0 put them
                // on page 2 and they ran off the bottom of the panel.
                // Fallback (v0.2.2): if page 3 can't be built, the rows go
                // back on page 2 (proven to work; they overflow the panel,
                // but a visible overflowing page 2 beats an invisible
                // page 3 — v0.2.1 added nothing at all when page 3 failed).
                var container = EnsureRollPage3(ui, template);
                bool onPage3 = container != null;
                if (!onPage3)
                {
                    container = template.transform.parent;
                    Log("WARNING: Helm page 3 unavailable; falling back to page 2 for the roll rows.");
                }
                if (container == null) return false;
                bool hasLayout = container.GetComponent<LayoutGroup>() != null;
                float pitch = RowPitch(template);
                // v0.2.3: on page 3 the rows sit in the TOP two slots (the
                // template FULL STOP is the BOTTOM row of page 2, so
                // placing at its slot left them at the bottom with a big
                // empty gap above). On the page-2 fallback the old
                // placement is kept — top slots there belong to the
                // built-in rows and must not be overlapped.
                float baseY = 0f;
                var trt0 = template.GetComponent<RectTransform>();
                if (trt0 != null) baseY = trt0.anchoredPosition.y;
                if (onPage3) baseY = TopRowY(template);
                // Page 3 uses the top four slots. Clone the authored row
                // which normally occupies each respective slot, not the
                // Full Stop row merely used to find the page. A
                // KeybindButton contains complete per-slot HandInteraction
                // wrist/trigger poses, so this preserves the authored
                // geometry.
                var leftTemplate = onPage3 && topPoseTemplate != null ? topPoseTemplate : template;
                var rightTemplate = onPage3 && middlePoseTemplate != null ? middlePoseTemplate : template;
                var upTemplate = onPage3 ? thirdSlotTemplate : template;
                var downTemplate = onPage3 ? fourthSlotTemplate : template;
                var left = CloneRow(leftTemplate, container, RollLeft, "ROLL LEFT", hasLayout, pitch, 0, baseY);
                var right = CloneRow(rightTemplate, container, RollRight, "ROLL RIGHT", hasLayout, pitch, 1, baseY);
                var up = CloneRow(upTemplate, container, MoveUp, "3D MOVE UP", hasLayout, pitch, 2, baseY);
                var down = CloneRow(downTemplate, container, MoveDown, "3D MOVE DOWN", hasLayout, pitch, 3, baseY);
                if (left == null || right == null || up == null || down == null) return false;
                _leftRow = left;
                _rightRow = right;
                _upRow = up;
                _downRow = down;
                var grown = new KeybindButton[keybinds.Length + 4];
                Array.Copy(keybinds, grown, keybinds.Length);
                grown[keybinds.Length] = left;
                grown[keybinds.Length + 1] = right;
                grown[keybinds.Length + 2] = up;
                grown[keybinds.Length + 3] = down;
                Traverse.Create(ui).Field("_keybinds").SetValue(grown);
                // If the menu was already built (Awake ran before us), the
                // entries array exists and our rows aren't in it yet.
                BuildEntriesLate(ui, left, right, up, down);
                _rowsAddedUIIds.Add(uiId);
                RowsAdded = true;
                Log("keybind rows added on Helm page " + (onPage3 ? "3" : "2 (fallback)") + ": ROLL LEFT ("
                    + Inputs.LookupKey(RollLeft, false) + "), ROLL RIGHT ("
                    + Inputs.LookupKey(RollRight, false) + "), 3D MOVE UP ("
                    + Inputs.LookupKey(MoveUp, false) + "), 3D MOVE DOWN ("
                    + Inputs.LookupKey(MoveDown, false) + "). Rebind in KEYBINDINGS > HELM, page "
                    + (onPage3 ? "3" : "2") + ".");
                if (onPage3)
                {
                    Log("page 3 hand-pose sources: ROLL LEFT <- Helm_ThrottleUp (page 2 top), ROLL RIGHT <- Helm_ThrottleDown (page 2 middle), 3D MOVE UP <- "
                        + ButtonAction(thirdSlotTemplate) + " (page 1 slot 3), 3D MOVE DOWN <- " + ButtonAction(fourthSlotTemplate) + " (page 1 slot 4).");
                    Log("page 3 row Y: ROLL LEFT=" + RowY(left) + ", ROLL RIGHT=" + RowY(right)
                        + ", 3D MOVE UP=" + RowY(up) + ", 3D MOVE DOWN=" + RowY(down)
                        + " (pitch=" + pitch + ", baseY=" + baseY + ").");
                }
                RefreshPageCount(ui);
                // Do not write the popup/console snapshots here. KeybindUI
                // is a pause-menu surface; v0.2.15 supplies the eight boxes
                // only inside HandAnimator's native rebuild instead.
                return true;
            }
            catch (Exception e)
            {
                Log("ERROR: adding keybind rows failed (" + e.Message + ").");
                return false;
            }
        }

        // Point _leftRow/_rightRow/_upRow/_downRow at rows that already exist
        // in this instance's _keybinds (found by the already-present scan
        // above). Only fills unset statics — the last instance to ADD rows
        // owns them otherwise, exactly as before.
        private static void FindExistingRows(KeybindButton[] keybinds)
        {
            try
            {
                foreach (var b in keybinds)
                {
                    if (b == null) continue;
                    int action = (int)ButtonAction(b);
                    if (action == RollLeftId && _leftRow == null) _leftRow = b;
                    if (action == RollRightId && _rightRow == null) _rightRow = b;
                    if (action == MoveUpId && _upRow == null) _upRow = b;
                    if (action == MoveDownId && _downRow == null) _downRow = b;
                }
            }
            catch { }
        }

        // Helm page 1's rows, top-first by anchored Y: the other Helm page
        // (SteerRight, SteerLeft, ElevateUp, ElevateDown — four rows).
        // Page 2 holds only ThrottleUp / ThrottleDown / FullStop, so its
        // 3rd/4th slots have no authored rows of their own. Returns an
        // empty list if the page-1 rows cannot be found; the caller falls
        // back to the FULL STOP template.
        private static List<KeybindButton> HelmPage1Rows(KeybindButton[] keybinds, KeybindButton template)
        {
            var rows = new List<KeybindButton>();
            try
            {
                var page2 = PageOf(template);
                if (page2 == null) return rows;
                foreach (var b in keybinds)
                {
                    if (b == null) continue;
                    int a = (int)ButtonAction(b);
                    if (a < (int)KeyBinding.Helm_FullStop || a > (int)KeyBinding.Helm_ElevateDown) continue;
                    if (PageOf(b) == page2) continue;
                    rows.Add(b);
                }
                rows.Sort(delegate (KeybindButton x, KeybindButton y) { return RowY(y).CompareTo(RowY(x)); });
            }
            catch { }
            return rows;
        }

        // The KeybindPage ancestor of a row (null when there is none).
        private static KeybindPage PageOf(KeybindButton b)
        {
            try
            {
                Transform t = b.transform;
                while (t != null)
                {
                    var page = t.GetComponent<KeybindPage>();
                    if (page != null) return page;
                    t = t.parent;
                }
            }
            catch { }
            return null;
        }

        // A row's anchored Y (top-positive), or 0 when unreadable.
        private static float RowY(KeybindButton b)
        {
            try
            {
                var rt = b.GetComponent<RectTransform>();
                return rt != null ? rt.anchoredPosition.y : 0f;
            }
            catch { return 0f; }
        }

        // --- v0.2.15: temporary native-rebuild source extension ------------
        // KeybindUI creates these rows after HandAnimator.Start has made its
        // one-time pause-menu gather. Permanently replacing that gather (or
        // repeatedly notifying hands from Update) caused the ESC regressions
        // in 0.2.6-0.2.14. Instead, wrap just one call to the game's own
        // RebuildAvailableInteractions: it still performs every normal gate
        // (active page, interactable, side, station X and input scheme), then
        // the original array is restored before the method returns.
        internal static void HandAnimator_Rebuild_Prefix(object __instance,
            ref HandInteraction[] __state)
        {
            long __prof = Prof.Start();
            try { HandRebuildPrefixRun(__instance, ref __state); }
            finally { Prof.Stop("patch: hand animator prefix (keys)", __prof); }
        }

        private static FieldInfo _handsFieldCached, _pauseFieldCached;
        private static readonly Dictionary<int, UI.KeybindUI> _keybindUiByMenu = new Dictionary<int, UI.KeybindUI>();

        private static void HandRebuildPrefixRun(object __instance,
            ref HandInteraction[] __state)
        {
            __state = null;
            try
            {
                if (__instance == null) return;
                var animator = __instance as Component;
                if (animator == null) return;
                // Verified live metadata names (the decompiler aliases are
                // _handInteractions and _pauseMenuUI respectively).
                if (_handsFieldCached == null) _handsFieldCached = AccessTools.Field(animator.GetType(), "ADKCNGOPPMB");
                if (_pauseFieldCached == null) _pauseFieldCached = AccessTools.Field(animator.GetType(), "MDFFKJCIHFP");
                var handsField = _handsFieldCached;
                var pauseField = _pauseFieldCached;
                if (handsField == null || pauseField == null) return;

                var pauseMenu = pauseField.GetValue(animator) as Component;
                if (pauseMenu == null) return;
                // Pause menu closed: no key rows to offer. This ran a deep
                // search of the menu for every hand animator every frame
                // (0.9 ms a frame in a mission).
                if (!pauseMenu.gameObject.activeInHierarchy) return;
                int menuId = pauseMenu.GetInstanceID();
                UI.KeybindUI ui;
                if (!_keybindUiByMenu.TryGetValue(menuId, out ui) || ui == null)
                {
                    ui = pauseMenu.GetComponentInChildren<UI.KeybindUI>(true);
                    _keybindUiByMenu[menuId] = ui;
                }
                if (ui == null) return;
                // Only while the keybind screen itself is open. The pause menu's object stays active while the menu
                // is closed (so the check above does not hold this back), and everything below then ran for every
                // hand animator on every frame: the rows looked up by reflection and the animator's whole hand list
                // copied into a longer one, 30 KB of garbage a frame, for rows nobody could see.
                if (!ui.gameObject.activeInHierarchy) return;
                var buttons = Traverse.Create(ui).Field("_keybinds").GetValue<KeybindButton[]>();
                if (buttons == null) return;

                var extras = new List<HandInteraction>(8);
                foreach (var button in buttons)
                {
                    if (button == null) continue;
                    int action = (int)ButtonAction(button);
                    if (action != RollLeftId && action != RollRightId && action != MoveUpId && action != MoveDownId) continue;
                    var primary = RowHand(button, false);
                    var secondary = RowHand(button, true);
                    if (primary != null) extras.Add(primary);
                    if (secondary != null) extras.Add(secondary);
                }
                if (extras.Count == 0) return;

                var original = handsField.GetValue(animator) as HandInteraction[];
                if (original == null) return;
                // A future game build could gather rows itself. Avoid adding
                // a duplicate interaction in that case.
                bool needsExtension = false;
                foreach (var hand in extras)
                    if (Array.IndexOf(original, hand) < 0) { needsExtension = true; break; }
                if (!needsExtension) return;

                var extended = new HandInteraction[original.Length + extras.Count];
                Array.Copy(original, extended, original.Length);
                extras.CopyTo(extended, original.Length);
                handsField.SetValue(animator, extended);
                __state = original;
            }
            catch (Exception e)
            {
                Log("hand rebuild bridge skipped: " + e.Message);
                __state = null;
            }
        }

        internal static void HandAnimator_Rebuild_Postfix(object __instance,
            HandInteraction[] __state)
        {
            long __prof = Prof.Start();
            try { HandRebuildPostfixRun(__instance, __state); }
            finally { Prof.Stop("patch: hand animator postfix (keys)", __prof); }
        }

        private static void HandRebuildPostfixRun(object __instance,
            HandInteraction[] __state)
        {
            if (__instance == null) return;
            try
            {
                if (__state != null)
                {
                    var field = AccessTools.Field(__instance.GetType(), "ADKCNGOPPMB");
                    if (field != null) field.SetValue(__instance, __state);
                }
            }
            catch (Exception e) { Log("hand rebuild bridge restore failed: " + e.Message); }
        }

        // The native pointer reaches HandAnimator.OnDown only after its own
        // mouse ray, hover and side checks have succeeded. Bridge that real
        // hand click to the cloned Unity Button's normal keybind listener.
        internal static void HandAnimator_OnDown_Postfix(HandInteraction __0)
        {
            try
            {
                if (__0 == null) return;
                var row = __0.GetComponentInParent<KeybindButton>();
                if (row == null) return;
                int action = (int)ButtonAction(row);
                if (action != RollLeftId && action != RollRightId && action != MoveUpId && action != MoveDownId) return;
                var button = __0.GetComponentInChildren<Button>(true);
                if (button == null) return;
                button.onClick.Invoke();
                Log("key hand-click bridged to Button: " + ActionLabel(action) + ".");
            }
            catch (Exception e) { Log("key hand-click bridge failed: " + e.Message); }
        }

        // Display label for one of our four actions (roll rows keep the
        // v0.2.15 log wording via the shared helper).
        private static string ActionLabel(int action)
        {
            if (action == RollLeftId) return "ROLL LEFT";
            if (action == RollRightId) return "ROLL RIGHT";
            if (action == MoveUpId) return "3D MOVE UP";
            return "3D MOVE DOWN";
        }

        // HandPointer never nominates the runtime-cloned boxes despite their
        // being live and available. Mirror only its final hit-test step for
        // these eight controls: nominate the real interaction through the
        // game's setter (so the right hand moves) and invoke the already
        // game-wired Button on an actual mouse-down.  Returns true only when
        // the mouse is currently over one of those eight controls.
        internal static bool UpdateCustomKeyMouseTarget()
        {
            try
            {
                // v0.2.222: cached menu first - the menu is closed
                // most of the time, so this skips the Camera.main
                // scan entirely in the common case. The camera is
                // then read once and reused below.
                var ui = CachedKeybindUI();
                if (ui == null || !ui.gameObject.activeInHierarchy) return false;
                Camera cam = Camera.main;
                if (cam == null) return false;
                var buttons = Traverse.Create(ui).Field("_keybinds").GetValue<KeybindButton[]>();
                if (buttons == null) return false;
                Ray ray = cam.ScreenPointToRay(Input.mousePosition);
                KeybindButton hitRow = null;
                HandInteraction hitHand = null;
                Button hitButton = null;
                foreach (var row in buttons)
                {
                    if (row == null || !row.gameObject.activeInHierarchy) continue;
                    int action = (int)ButtonAction(row);
                    if (action != RollLeftId && action != RollRightId && action != MoveUpId && action != MoveDownId) continue;
                    foreach (var hand in new[] { RowHand(row, false), RowHand(row, true) })
                    {
                        if (hand == null || !hand.gameObject.activeInHierarchy) continue;
                        var button = hand.GetComponentInChildren<Button>(true);
                        bool nativeRayHit = false;
                        try
                        {
                            var collider = AccessTools.Field(typeof(HandInteraction), "JJGDKFLEHLH")?.GetValue(hand) as Collider;
                            RaycastHit ignored;
                            nativeRayHit = collider != null && collider.enabled && collider.Raycast(ray, out ignored, float.MaxValue);
                        }
                        catch { }
                        // When this is a genuine native collider hit, leave
                        // it for HandPointer.PickMouseTarget later this frame.
                        // That path queues the normal hover/click events and
                        // owns the wrist pose. The rectangle bridge is only
                        // retained for a failed native ray.
                        if (nativeRayHit) return false;
                        bool hit = false;
                        if (button != null)
                        {
                            var rect = button.transform as RectTransform;
                            if (rect != null) hit = RectTransformUtility.RectangleContainsScreenPoint(rect, Input.mousePosition, cam);
                        }
                        if (!hit) continue;
                        hitRow = row; hitHand = hand; hitButton = button;
                        break;
                    }
                    if (hitHand != null) break;
                }
                if (hitHand == null) return false;
                var type = AccessTools.TypeByName("HandAnimator");
                var setTarget = type != null ? AccessTools.Method(type, "set_TargetInteraction") : null;
                var handIndex = type != null ? AccessTools.Field(type, "OHLJJIOEMOB") : null;
                if (setTarget != null && handIndex != null)
                {
                    foreach (var animatorObj in UnityEngine.Object.FindObjectsOfType(type))
                    {
                        var animator = animatorObj as Component;
                        if (animator == null || (int)handIndex.GetValue(animator) != 1) continue;
                        setTarget.Invoke(animator, new object[] { hitHand });
                    }
                }
                if (Input.GetMouseButtonDown(0) && hitButton != null)
                {
                    hitButton.onClick.Invoke();
                    Log("key mouse bridge clicked: " + ActionLabel((int)ButtonAction(hitRow)) + ".");
                }
                return true;
            }
            catch (Exception e)
            {
                Log("key mouse bridge skipped: " + e.Message);
                return false;
            }
        }

        // --- Helm page 3 (v0.2.1) ------------------------------------------------
        // Clone the Helm page-2 KeybindPage GameObject, strip its built-in
        // rows, and append it to the Helm PanelTab's _pages. The game's own
        // paging reads MaxPages from _pages.Length and clamps page changes
        // to it, so the new page behaves exactly like a built-in one.
        // Returns the new page's row container, or null on failure.
        private static Transform EnsureRollPage3(UI.KeybindUI ui, KeybindButton template)
        {
            if (Page3Added)
            {
                var existing = FindRollPageContainer(ui);
                if (existing != null) return existing;
            }
            try
            {
                // The page GameObject holding the template row: walk up to
                // the ancestor with a KeybindPage component.
                Transform t = template.transform;
                GameObject pageGo = null;
                while (t != null)
                {
                    if (t.GetComponent<KeybindPage>() != null) { pageGo = t.gameObject; break; }
                    t = t.parent;
                }
                if (pageGo == null)
                {
                    Log("ERROR: no KeybindPage ancestor for the FULL STOP row; cannot add Helm page 3.");
                    return null;
                }
                // The Helm PanelTab: the tab whose pages contain this page.
                var tabs = Traverse.Create(ui).Field("_panelTabs").GetValue<object[]>();
                if (tabs == null)
                {
                    Log("ERROR: KeybindUI._panelTabs is null; cannot add Helm page 3.");
                    return null;
                }
                object helmTab = null;
                int helmIndex = -1;
                for (int i = 0; i < tabs.Length; i++)
                {
                    if (tabs[i] == null) continue;
                    var pages = Traverse.Create(tabs[i]).Field("_pages").GetValue<KeybindPage[]>();
                    if (pages == null) continue;
                    foreach (var p in pages)
                    {
                        if (p != null && p.gameObject == pageGo) { helmTab = tabs[i]; helmIndex = i; break; }
                    }
                    if (helmTab != null) break;
                }
                if (helmTab == null)
                {
                    Log("ERROR: Helm panel tab not found; cannot add page 3.");
                    return null;
                }
                _helmTabIndex = helmIndex;
                var pagesNow = Traverse.Create(helmTab).Field("_pages").GetValue<KeybindPage[]>();
                foreach (var p in pagesNow)
                {
                    if (p != null && p.gameObject.name == "KeybindPage_Helm3_Roll")
                    {
                        Page3Added = true;
                        return FindRollPageContainer(ui);
                    }
                }
                var clone = UnityEngine.Object.Instantiate(pageGo);
                clone.name = "KeybindPage_Helm3_Roll";
                clone.transform.SetParent(pageGo.transform.parent, false);
                clone.SetActive(false);
                // The row container inside the clone. v0.2.1 searched for
                // it BY NAME — the original page's name — but the clone
                // was already renamed above, and the rows are direct
                // children of the page GameObject (KeybindPage has no
                // container field), so the original name no longer exists
                // anywhere in the clone and the lookup always returned
                // null. Find it the same way v0.2.0 found the container
                // on page 2: the parent of the FULL STOP row — here, the
                // parent of the clone's own FULL STOP row. Structure, not
                // names: immune to the rename.
                var container = FindClonedRowParent(clone);
                if (container == null)
                {
                    Log("ERROR: row container not found in cloned page; cannot add Helm page 3.");
                    UnityEngine.Object.Destroy(clone);
                    return null;
                }
                // Strip the cloned built-in rows (all KeybindButton children);
                // our roll rows are added fresh below.
                foreach (var b in clone.GetComponentsInChildren<KeybindButton>(true))
                {
                    UnityEngine.Object.Destroy(b.gameObject);
                }
                var newPage = clone.GetComponent<KeybindPage>();
                if (newPage == null)
                {
                    Log("ERROR: cloned page has no KeybindPage; cannot add Helm page 3.");
                    UnityEngine.Object.Destroy(clone);
                    return null;
                }
                var grown = new KeybindPage[pagesNow.Length + 1];
                Array.Copy(pagesNow, grown, pagesNow.Length);
                grown[pagesNow.Length] = newPage;
                Traverse.Create(helmTab).Field("_pages").SetValue(grown);
                Page3Added = true;
                var marker = clone.AddComponent<RollPageMarker>();
                marker.Container = container;
                Log("keybind Helm page 3 added (ROLL LEFT / ROLL RIGHT / 3D MOVE UP / 3D MOVE DOWN live here now); Helm pages: "
                    + grown.Length + ".");
                return container;
            }
            catch (Exception e)
            {
                Log("ERROR: adding Helm page 3 failed (" + e.Message + ").");
                return null;
            }
        }

        // The row container of our page 3, found again on later calls via
        // the marker left on the page GameObject.
        private static Transform FindRollPageContainer(UI.KeybindUI ui)
        {
            try
            {
                var tabs = Traverse.Create(ui).Field("_panelTabs").GetValue<object[]>();
                if (tabs == null) return null;
                foreach (var tab in tabs)
                {
                    if (tab == null) continue;
                    var pages = Traverse.Create(tab).Field("_pages").GetValue<KeybindPage[]>();
                    if (pages == null) continue;
                    foreach (var p in pages)
                    {
                        if (p == null || p.gameObject.name != "KeybindPage_Helm3_Roll") continue;
                        var marker = p.gameObject.GetComponent<RollPageMarker>();
                        if (marker != null && marker.Container != null) return marker.Container;
                        Log("WARNING: page 3 marker missing; using page root as row container.");
                        return p.transform;
                    }
                }
            }
            catch { }
            return null;
        }

        // Tiny marker so we can find the row container again on later calls.
        internal class RollPageMarker : MonoBehaviour
        {
            internal Transform Container;
        }

        // The container of the rows on a page is the parent of its FULL
        // STOP row (the rows are direct children of the page GameObject;
        // KeybindPage has no separate container field). Same relationship
        // v0.2.0 used on page 2 (template.transform.parent), found here
        // on the clone — so the clone's rename can't break it.
        private static Transform FindClonedRowParent(GameObject clone)
        {
            try
            {
                foreach (var b in clone.GetComponentsInChildren<KeybindButton>(true))
                {
                    if (b != null && ButtonAction(b) == KeyBinding.Helm_FullStop)
                        return b.transform.parent;
                }
            }
            catch { }
            // No FULL STOP row in the clone (unexpected): the page root
            // itself is the container when rows are direct children.
            return clone.transform;
        }

        private static KeyBinding ButtonAction(KeybindButton b)
        {
            // NOTE: the Action property's real metadata name is obfuscated
            // (DJKIJKMFGEC); its getter method kept the name get_Action.
            try { return Traverse.Create(b).Method("get_Action").GetValue<KeyBinding>(); }
            catch { return KeyBinding.None; }
        }

        // The Y of the TOP row slot on the template's page: the highest
        // anchoredPosition.y among the template's KeybindButton siblings
        // (anchored Y is up-positive, so the top row is the largest Y).
        // v0.2.3: the roll rows sit in the top two slots of page 3.
        private static float TopRowY(KeybindButton template)
        {
            try
            {
                var rt = template.GetComponent<RectTransform>();
                float top = rt != null ? rt.anchoredPosition.y : 0f;
                var parent = template.transform.parent;
                if (parent == null) return top;
                for (int i = 0; i < parent.childCount; i++)
                {
                    var sib = parent.GetChild(i);
                    if (sib.GetComponent<KeybindButton>() == null) continue;
                    var srt = sib.GetComponent<RectTransform>();
                    if (srt != null && srt.anchoredPosition.y > top) top = srt.anchoredPosition.y;
                }
                return top;
            }
            catch { return 0f; }
        }

        // Vertical distance between the template row and the row above it, so
        // clones can be placed by hand when the page has no layout group.
        // Falls back to the template's own height.
        private static float RowPitch(KeybindButton template)
        {
            try
            {
                var rt = template.GetComponent<RectTransform>();
                if (rt == null) return 0f;
                var parent = template.transform.parent;
                int idx = template.transform.GetSiblingIndex();
                for (int i = idx - 1; i >= 0; i--)
                {
                    var sib = parent.GetChild(i);
                    if (sib.GetComponent<KeybindButton>() == null) continue;
                    var srt = sib.GetComponent<RectTransform>();
                    if (srt != null) return Mathf.Abs(rt.anchoredPosition.y - srt.anchoredPosition.y);
                }
                return Mathf.Abs(rt.sizeDelta.y);
            }
            catch { return 0f; }
        }

        private static KeybindButton CloneRow(KeybindButton template, Transform parent,
            KeyBinding action, string label, bool hasLayout, float pitch, int step, float baseY)
        {
            try
            {
                var go = UnityEngine.Object.Instantiate(template.gameObject);
                // Roll rows keep their v0.2.x names; the move rows are named
                // for their action. Nothing looks these names up — they are
                // for the log and the scene hierarchy only.
                string suffix = action == RollLeft ? "RollLeft" : action == RollRight ? "RollRight" : action == MoveUp ? "MoveUp" : "MoveDown";
                go.name = "KeybindButton_" + suffix;
                go.transform.SetParent(parent, false);
                if (hasLayout)
                {
                    // Layout group drives positions; append at the end.
                    go.transform.SetSiblingIndex(parent.childCount - 1);
                }
                else
                {
                    go.transform.SetSiblingIndex(step);
                    var rt = go.GetComponent<RectTransform>();
                    var trt = template.GetComponent<RectTransform>();
                    // Row `step` sits `step` pitches below baseY — the top
                    // slot on page 3 (v0.2.3), the template's own slot on
                    // the page-2 fallback. (First row sits where the
                    // template's top row sits; later rows step down.)
                    if (rt != null && trt != null && pitch > 0f)
                        rt.anchoredPosition = new Vector2(trt.anchoredPosition.x, baseY - pitch * step);
                    else if (rt != null && trt != null)
                        Log("WARNING: no layout group and no row pitch for " + label + "; rows may overlap.");
                }
                var button = go.GetComponent<KeybindButton>();
                if (button == null)
                {
                    Log("ERROR: cloned row has no KeybindButton for " + label + ".");
                    return null;
                }
                Traverse.Create(button).Field("_input").SetValue(action);
                // The label is the row's own text, outside the two key boxes
                // (the key boxes' texts are the HandInteractions' children
                // and are filled by ShowKey — leave those alone).
                // (Same note as ButtonAction: the Primary/Secondary
                // properties' real metadata names are obfuscated; the
                // getters kept the names get_Primary / get_Secondary.)
                var primary = Traverse.Create(button).Method("get_Primary").GetValue<HandInteraction>();
                var secondary = Traverse.Create(button).Method("get_Secondary").GetValue<HandInteraction>();
                // v0.2.4: either hand may use our boxes. The template's
                // restriction is for its own side of the panel; ours sit
                // where either hand reaches — same as Revival's cloned
                // settings rows, which set _sideRestriction to Either.
                foreach (var hand in new[] { primary, secondary })
                {
                    if (hand == null) continue;
                    try
                    {
                        var sr = AccessTools.Field(typeof(HandInteraction), "_sideRestriction");
                        if (sr != null) sr.SetValue(hand, Enum.Parse(sr.FieldType, "Either"));
                    }
                    catch { }
                    RefreshMouseTriggerFromFinalLayout(hand, label);
                }
                int labels = 0;
                foreach (var tmp in go.GetComponentsInChildren<TextMeshProUGUI>(true))
                {
                    var t = tmp.transform;
                    bool underBox = (primary != null && IsDescendantOf(t, primary.transform))
                        || (secondary != null && IsDescendantOf(t, secondary.transform));
                    if (underBox) continue;
                    // NOTE: the text property's real name in this TMP build
                    // is obfuscated (OIKALDNFGKE); SetText is the public API.
                    tmp.SetText(label);
                    labels++;
                    DisableLocalizers(tmp.gameObject);
                }
                if (labels == 0)
                    Log("WARNING: no label text found on the cloned " + label + " row; it may still read FULL STOP.");
                return button;
            }
            catch (Exception e)
            {
                Log("ERROR: cloning keybind row for " + label + " failed (" + e.Message + ").");
                return null;
            }
        }

        // Awake clones the mouse collider before AutoBox has measured this
        // runtime row's final RectTransform. BatchUpdate corrects only the
        // hand trigger, so mirror that finalized geometry to the flat mouse
        // trigger that HandPointer raycasts.
        private static void RefreshMouseTriggerFromFinalLayout(HandInteraction hand, string label)
        {
            try
            {
                // Instantiate invokes Awake before CloneRow reparents the
                // clone to its real page. Awake caches the scale/axis
                // conversion in that transient parentless space. Recompute
                // it only now, after the final page-3 RectTransform and its
                // ancestors are in place, before deriving trigger geometry.
                hand.UpdateScaleInversion();
                hand.BatchUpdate();
                var trigger = AccessTools.Field(typeof(HandInteraction), "LHLHCOKENFJ")?.GetValue(hand) as Transform;
                var mouse = AccessTools.Field(typeof(HandInteraction), "JMLDIGCLEKF")?.GetValue(hand) as Transform;
                var mouseCollider = AccessTools.Field(typeof(HandInteraction), "JJGDKFLEHLH")?.GetValue(hand) as Collider;
                if (trigger == null || mouse == null || mouseCollider == null)
                {
                    Log("mouse-trigger refresh skipped for " + label + ": runtime trigger fields unavailable.");
                    return;
                }
                var triggerScale = trigger.localScale;
                var mousePosition = trigger.localPosition;
                mousePosition.y -= triggerScale.y * 0.5f;
                mouse.localPosition = mousePosition;
                mouse.localScale = new Vector3(triggerScale.x, 0.001f, triggerScale.z);
                mouseCollider.enabled = true;
                Log("mouse-trigger refreshed for " + label + ": trigger=" + triggerScale + ", mouse=" + mouse.localScale + ".");
            }
            catch (Exception e) { Log("mouse-trigger refresh failed for " + label + ": " + e.Message); }
        }

        private static bool IsDescendantOf(Transform t, Transform ancestor)
        {
            while (t != null)
            {
                if (t == ancestor) return true;
                t = t.parent;
            }
            return false;
        }

        // Stop a localization component re-applying the template's text to
        // our clone's label (labels here are plain text, not localized).
        private static void DisableLocalizers(GameObject go)
        {
            try
            {
                foreach (var c in go.GetComponents<Component>())
                {
                    if (c == null) continue;
                    var tn = c.GetType().FullName ?? "";
                    if (tn.IndexOf("Locali", StringComparison.OrdinalIgnoreCase) < 0) continue;
                    var b = c as Behaviour;
                    if (b != null) b.enabled = false;
                }
            }
            catch { }
        }

        private static UI.KeybindUI CachedKeybindUI()
        {
            try
            {
                // From the menus already seen (each gets its rows through
                // EnsureRollRows, and the 15 s backstop scan sees the rest),
                // never a search of its own. This used to be
                // FindObjectOfType<KeybindUI>() whenever the kept one was
                // null, and FindObjectOfType only finds ACTIVE objects: with
                // the pause menu closed it found nothing and was asked again
                // on EVERY frame, a whole-scene search each time - 15 ms a
                // frame in a 57-ship battle (the frame profiler, 16 Dec 2026:
                // 19.4 ms in this tick, 4 ms of it the sphere map), with 3D
                // MOVEMENT on or off, since 0.8.6.
                if (_cachedUI != null && _cachedUI.gameObject.activeInHierarchy) return _cachedUI;
                _cachedUI = null;
                for (int i = _knownUIs.Count - 1; i >= 0; i--)
                {
                    var ui = _knownUIs[i];
                    if (ui == null) { _knownUIs.RemoveAt(i); continue; }
                    if (ui.gameObject.activeInHierarchy) _cachedUI = ui;
                }
                return _cachedUI;
            }
            catch { return null; }
        }

        // Keep the "n/m" page count text honest after adding page 3. The
        // game recomputes it on the next page/tab change anyway; this just
        // makes it right immediately when the player is on the Helm tab.
        private static void RefreshPageCount(UI.KeybindUI ui)
        {
            try
            {
                if (_helmTabIndex < 0) return;
                var t = Traverse.Create(ui);
                int tabIndex = t.Field("JNOEPKNHFCJ").GetValue<int>();
                if (tabIndex != _helmTabIndex) return;
                var tabs = t.Field("_panelTabs").GetValue<object[]>();
                if (tabs == null || tabIndex >= tabs.Length || tabs[tabIndex] == null) return;
                var pages = Traverse.Create(tabs[tabIndex]).Field("_pages").GetValue<KeybindPage[]>();
                if (pages == null) return;
                // Keep the game's cached page count in step too, so a later
                // SelectPage rebuilds the "n/m" string with the new total.
                try { t.Field("JILHPKGDCBF").SetValue(pages.Length); } catch { }
                int pageIndex = t.Field("GDAHOJEFDHC").GetValue<int>();
                var texts = t.Field("NBNEGBLADFK").GetValue<TextMeshProUGUI[]>();
                if (texts == null) return;
                string s = (pageIndex + 1) + "/" + pages.Length;
                foreach (var tmp in texts)
                {
                    if (tmp != null) tmp.SetText(s);
                }
            }
            catch { }
        }

        // All scene instances of a type: active ones via FindObjectsOfType,
        // plus inactive scene objects via FindObjectsOfTypeAll (prefabs and
        // assets have no valid scene and are dropped). Same pattern as the
        // v0.2.11 pause-health walk.
        private static List<Component> Diag13SceneObjects(Type t)
        {
            var list = new List<Component>();
            try
            {
                var active = UnityEngine.Object.FindObjectsOfType(t);
                if (active != null)
                    foreach (var o in active)
                    {
                        var c = o as Component;
                        if (c != null && !list.Contains(c)) list.Add(c);
                    }
                var all = Resources.FindObjectsOfTypeAll(t);
                if (all != null)
                    foreach (var o in all)
                    {
                        var c = o as Component;
                        if (c != null && c.gameObject.scene.IsValid() && !list.Contains(c)) list.Add(c);
                    }
            }
            catch { }
            return list;
        }

        // Late path: KeybindUI.Awake already ran, so _entries (real field
        // name GOKOLAIJOOM) is built. Create our eight entries by hand
        // (primary + secondary per row) and append them, wiring each key
        // box's click to BeginRebind exactly as MapKeybindButtons does.
        private static void BuildEntriesLate(UI.KeybindUI ui, KeybindButton left, KeybindButton right, KeybindButton up, KeybindButton down)
        {
            try
            {
                var entries = Traverse.Create(ui).Field("GOKOLAIJOOM").GetValue<Array>();
                if (entries == null) return; // Awake hasn't run; CreateKeybindEntries will pick the rows up.
                var entryType = AccessTools.Inner(typeof(UI.KeybindUI), "EDGMEMNNDIP");
                if (entryType == null)
                {
                    Log("WARNING: KeybindEntry type not found; late rows will not be clickable until the menu is rebuilt.");
                    return;
                }
                var made = new object[8];
                var boxes = new HandInteraction[8];
                made[0] = MakeEntry(entryType, left, RollLeft, false);
                boxes[0] = RowHand(left, false);
                made[1] = MakeEntry(entryType, left, RollLeft, true);
                boxes[1] = RowHand(left, true);
                made[2] = MakeEntry(entryType, right, RollRight, false);
                boxes[2] = RowHand(right, false);
                made[3] = MakeEntry(entryType, right, RollRight, true);
                boxes[3] = RowHand(right, true);
                made[4] = MakeEntry(entryType, up, MoveUp, false);
                boxes[4] = RowHand(up, false);
                made[5] = MakeEntry(entryType, up, MoveUp, true);
                boxes[5] = RowHand(up, true);
                made[6] = MakeEntry(entryType, down, MoveDown, false);
                boxes[6] = RowHand(down, false);
                made[7] = MakeEntry(entryType, down, MoveDown, true);
                boxes[7] = RowHand(down, true);
                var grown = Array.CreateInstance(entryType, entries.Length + 8);
                Array.Copy(entries, grown, entries.Length);
                for (int i = 0; i < 8; i++) grown.SetValue(made[i], entries.Length + i);
                Traverse.Create(ui).Field("GOKOLAIJOOM").SetValue(grown);
                var beginRebind = AccessTools.Method(typeof(UI.KeybindUI), "KPJNKGNIMNC");
                if (beginRebind == null)
                {
                    Log("WARNING: BeginRebind not found; late rows will not be clickable until the menu is rebuilt.");
                    return;
                }
                for (int i = 0; i < 8; i++)
                {
                    if (made[i] == null || boxes[i] == null) continue;
                    var entry = made[i]; // capture per iteration
                    var button = boxes[i].GetComponentInChildren<Button>();
                    if (button == null) continue;
                    button.onClick.AddListener((UnityEngine.Events.UnityAction)delegate
                    {
                        try { beginRebind.Invoke(ui, new object[] { entry }); }
                        catch (Exception ex) { Log("late rebind invoke failed: " + ex.Message); }
                    });
                }
            }
            catch (Exception e)
            {
                Log("WARNING: late keybind entry build failed (" + e.Message + "); rows may not be clickable until the menu is rebuilt.");
            }
        }

        private static HandInteraction RowHand(KeybindButton row, bool secondary)
        {
            try { return Traverse.Create(row).Method(secondary ? "get_Secondary" : "get_Primary").GetValue<HandInteraction>(); }
            catch { return null; }
        }

        private static object MakeEntry(Type entryType, KeybindButton row, KeyBinding action, bool secondary)
        {
            try
            {
                var hi = Traverse.Create(row).Method(secondary ? "get_Secondary" : "get_Primary").GetValue<HandInteraction>();
                if (hi == null) return null;
                return Activator.CreateInstance(entryType,
                    BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance, null,
                    new object[] { action, hi, secondary }, null);
            }
            catch (Exception e)
            {
                Log("WARNING: KeybindEntry creation failed (" + e.Message + ").");
                return null;
            }
        }
    }
}
