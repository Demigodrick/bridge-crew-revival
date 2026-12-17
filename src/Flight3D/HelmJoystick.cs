// HelmJoystick - was RollPatch.dll v0.2.233 (rocky.stbc.flight3d.roll).
// Helm joystick (trackpad puck): roll + elevation input.
// Gated by the F3D toggle (Flight3D.Enabled). Toggle off = vanilla, except the hotkey + ROLL rows (section 9).
// Merged into StbcRevival.dll (Revival 0.8.5); namespace and file name unchanged.
// HelmJoystick — the TrackPad-clone joystick on the helm ring.
//
// Clones the game's own TrackPad (the steering puck) onto the helm ring
// at the pause spot, 7.5 cm across, and drives roll (puck X), spring
// elevation (puck Y) and pitch (the game's steering value, captured in
// RollPatch's OnSteeringValueChanged prefix) from it while the 3D
// MOVEMENT toggle is ON. Toggle OFF hides the clone and restores the
// original TrackPad fully vanilla. The clone's copies of the speed +
// steering readouts are stripped at creation; the REAL UI keeps them
// in both toggle states. DropArrows = false: the arrow chevrons stay
// (live-test knob).
//
// Hand pose (v0.2.54, confirmed live by Cleo): the TrackPad template's
// pose data is authored for the RIGHT hand only, and the LEFT hand (the
// one that operates the joystick) has no pose data — so the fix mirrors
// the right-hand pose data into the left-hand slots for ALL 6 poses,
// invalidates the wrist cache (earlier logs read a stale cache, not a
// recompute), and lowers the serialized pose-0 wrist positions. No
// forcing of any kind: no postfix on HandAnimator.BatchUpdate, no
// LateUpdate wrist-bone override, no _wristPosition field writes.
// The hand target is fixed through the game's own pose data instead.
//
// Offer machine (v0.2.48): the clone's TrackPadInteraction is NOT in
// any HandAnimator list (created after the console's Start gather), so
// it is offered to the helm console lists until a hand takes it, then
// re-verified; retries until available, re-offers if availability is
// lost. Runs at 1 Hz, only while the toggle is ON and the clone is
// active. One normal hand rebuild is requested at creation so the
// joystick is targetable even if the player is already seated.
// Ring position: read from the helm canvas; the GO 766 fallback is
// kept as-is (its reading lands ~50 m off and should never win,
// never confirmed from a live log).
//
using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace Flight3D.RollPatch
{
    internal static class HelmJoystick
    {
        // ---- placement ------------------------------------------------------
        // All sizes in metres; converted to canvas units at runtime with
        // the canvas's own scale. v0.2.47: the joystick sits ON THE RING
        // (the joystick base Cleo modelled at the pause symbol's old
        // spot, left end of the chevron strip) — NOT the old ROLL LEFT
        // slot. The ring centre is a WORLD position in the batched
        // chevrons mesh's space (level6), verified offline by the
        // pre-bake (prebake-chevrons-0247.py): the ring's bbox centre
        // in Unity coords, +1 mm lift already applied (the ring as it
        // will actually render). The canvas position is computed AT
        // RUNTIME from the live transforms (see CreateJoystickFace) —
        // never a hand-computed magic constant. 7.5 cm across (v0.2.44;
        // Cleo, 18 Nov: the 4.75 cm clone was "way too small").
        internal const float JoystickDiameterM = 0.075f;    // 7.5 cm across (v0.2.44; was 0.0475 in v0.2.43 — "way too small")
        internal const float JoystickNudgeDownM = 0.0075f;  // v0.2.48: 0.75 cm DOWN toward the sitter (Cleo, image-112: "move down a little more, just a bit")
        internal const float PoseLowerM = 0.05f;             // v0.2.52: 5 cm total, DOWN + HORIZONTAL TOWARD THE PLAYER, applied to pose 0's (hover) SERIALIZED LocalWristPositions (Cleo, image-115/116: 2.5 cm straight down was not enough — "hand needs to move down more towards the player"). The v0.2.50 direction bug is fixed here: canvas local -Z in world is (0.1, 1.0, 0.3), mostly UP, so the toward-player component is Y-zeroed BEFORE combining (TowardPlayerHorizontal). Pose 1 (press) is left as authored (not lowered).
        // v0.2.51 — DECOUPLED forced wrist (Cleo, image-118/119/120:
        // "decouple the hand from the control itself and force it to
        // show up lower"). ABSOLUTE target, not a delta: the puck
        // trigger position + up + toward the player (horizontal).
        // The wrist sits just above the puck when gripping a flat puck.
        // (v0.2.52: the forced-wrist constants are gone with the forcing
        // layers — see the removal note below.)
        internal const float LiftM = 0.03f;                // 3 cm proud of the canvas plane, toward the player (the screen juts out; Cleo, 18 Nov)
        internal const float Deadzone = 0.05f;             // on the -1..1 input scale; the puck recentres to 0.5, so centred reads ~0
        internal static readonly bool DropArrows = false;  // LIVE-TEST KNOB: true drops the arrows children, leaving background circle + puck only (small-puck fallback)
        // Ring centre in the chevrons mesh's world space (Unity coords).
        // The batched combined mesh's vertices are WORLD-space (level6),
        // so this is a world position, not a GO-766-local one.
        internal static readonly Vector3 RingCentreWorld = new Vector3(1.4993f, 49.6519f, -1.3869f);

        // v0.2.53 — F3 formatting for wrist diagnostics. Unity's
        // Vector3.ToString() is F1: a 3.5 cm Y move (49.700 -> 49.665)
        // rounds to the same "49.7", so the v0.2.48-52 logs could never
        // tell whether GetWristPosition actually moved. All wrist
        // before/after values from here on are F3.
        internal static string V3F3(Vector3 v)
        {
            return "(" + v.x.ToString("F3") + ", " + v.y.ToString("F3") + ", " + v.z.ToString("F3") + ")";
        }

        internal static string EulF1(Quaternion q)
        {
            Vector3 e = q.eulerAngles;
            return "(" + e.x.ToString("F1") + ", " + e.y.ToString("F1") + ", " + e.z.ToString("F1") + ")";
        }

        private const string CanvasName = "Canvas-HelmMainPanel";
        private const string RestLeftName = "RestingPositionHand_left";
        private const string TrackPadRootName = "Steering Track Pad";
        private const string TrackPadName = "TrackPad";
        private const string ElevationMarksName = "ElevationMarks";
        private const string HeadingIndicatorName = "Heading Indicator";
        private const string TrackPadBackgroundName = "TrackPad_background";
        private const string HeadingDisplayName = "Heading Display";
        private const string HeadingLabelName = "label_Heading";
        private const string ArrowsName = "arrows";
        // v0.2.47: the fade-in overlay children (see StripOverlay below).
        private const string EffectsName = "effects";
        private const string TrackPadGlowName = "spr_trackPad_glow";
        private const string ElevationMarksSpriteName = "spr_elevationMarks";
        // v0.2.48: the fourth overlay element (see the strip below).
        private const string SterringOuterName = "sterring_outer";
        private const string ChevronsName = "Console_Center_Cheverons";

        // ---- outputs, read by RollPatch.Update -------------------------------
        // Analog, -1..1. RollInput + = roll left (port, same sign as H);
        // ElevationInput + = climb (same sign as SHIP UP). 0 = centred.
        // Gating (toggle + helm seat) happens in RollPatch.Update.
        internal static float RollInput;
        // Sideways (0.8.14): with [Flight3D] HelmJoystickSideways = Strafe the stick's left / right is this,
        // + to the ship's right, and RollInput stays 0; with Roll it is the other way round.
        internal static float StrafeInput;
        internal static float ElevationInput;

        private static ConsoleHelm _console;
        private static GameObject _root;
        private static Component _trackPad;
        private static MethodInfo _axisGetter;
        private static string _axisGetterName;
        // v0.2.223: the axis getter bound once as a delegate
        // (same pattern as SphereMap's _flatModeGetter) - PollAxis
        // used to pay MethodInfo.Invoke + a Vector2 box every
        // frame. Bound to the _trackPad the resolver ran on, so it
        // is cleared with _axisGetter and re-bound on resolve.
        private static Func<Vector2> _axisGetterFn;
        private static bool _axisWarned;
        private static bool _created;
        private static float _discoverTimer;
        private static bool _canvasWarned;
        private static bool _templateWarned;

        // v0.2.48 — hand offer for the clone (same pattern as the
        // roll rows' old v0.2.5 offer): the clone's
        // TrackPadInteraction is NOT in any HandAnimator list (it is
        // created after the console's Start gather), and the
        // creation-time rebuild notify found 0 animators (16:06:26),
        // so the hand never posed on the puck. Offer it to the helm
        // console lists until a hand takes it, then re-verify.
        private static HandInteraction _templateHand;
        private static HandInteraction _cloneHand;
        private static int _offerState; // 0 offer, 1 verify, 2 verified
        private static float _offerVerifyAt;
        private static float _offerRecheckAt;
        private static float _offerTickAt;
        private static bool _offerSetupDone;
        private static bool _offerSetupFailed;
        private static bool _offerLoggedOff;
        private static System.Collections.IDictionary _offerAnimators;
        private static FieldInfo _offerConsoleListF;
        private static FieldInfo _offerControlsChangedF;
        private static MethodInfo _offerEnabledChangedM;
        private static MethodInfo _offerIsAvailableM;

        // No forcing of any kind in this file: no postfix on
        // HandAnimator.BatchUpdate, no LateUpdate wrist-bone override, no
        // _wristPosition field writes. The hand target is fixed through
        // the game's own pose data instead (LowerSerializedPoseWrist, in
        // RepairHandPoseAndTrigger).

        // Called every frame from RollPatch.Update. The axis poll is
        // frame-level (a drag is); console discovery is throttled to
        // 1 Hz inside EnsureCreated.
        // v0.2.47: the speed + steering readouts are NO LONGER hidden
        // (Cleo's v0.2.46 live test: the clone must not show them, but
        // the REAL UI must keep them — the v0.2.44/45 hiding is removed
        // entirely; the real UI keeps its readouts in BOTH toggle
        // states). The clone's copies stay stripped at creation.
        internal static void Tick()
        {
            PollAxis();
            _discoverTimer -= Time.deltaTime;
            if (_discoverTimer <= 0f)
            {
                _discoverTimer = 1f;
                EnsureCreated();
            }
            ApplyVisibility();
            // v0.2.55: the ORIGINAL TrackPad's display (elevation
            // numbers + glow hidden while ON, restored while OFF).
            OriginalTrackPadDisplay.Tick();
            OfferJoystickToHands();
        }

        // v0.2.46 — the joystick is the only helm control (the buttons
        // are deleted entirely, Cleo 18 Nov). Shown and working while
        // the toggle is ON, hidden while it is OFF (vanilla helm).
        // Applied every frame from Tick so a toggle flip takes effect
        // at once and a freshly created joystick obeys the current
        // toggle; SetActive is only called on a change. Hiding zeroes
        // the outputs at once (the puck may stay deflected while
        // inactive — its recenter only runs while active — and a hidden
        // joystick must never report an input). PollAxis also returns 0
        // while the root is inactive, so a stale deflection cannot leak
        // through.
        private static bool _joystickShown = true;
        internal static void ApplyVisibility()
        {
            if (!_created || _root == null) return;
            bool wantShown = Flight3D.Enabled;
            if (wantShown == _joystickShown) return;
            try { _root.SetActive(wantShown); } catch { }
            if (!wantShown)
            {
                RollInput = 0f;
                StrafeInput = 0f;
                ElevationInput = 0f;
            }
            _joystickShown = wantShown;
            RollPatch.LogLine("helm joystick: " + (wantShown ? "SHOWN (toggle ON — the joystick is the control)" : "HIDDEN (toggle OFF — vanilla helm)") + ".");
        }

        // The real UI keeps its speed + steering readouts in both toggle states.

        private static void PollAxis()
        {
            if (!_created || _trackPad == null || _root == null || !_root.activeInHierarchy)
            {
                RollInput = 0f;
                StrafeInput = 0f;
                ElevationInput = 0f;
                return;
            }
            if (_axisGetter == null)
            {
                RollInput = 0f;
                StrafeInput = 0f;
                ElevationInput = 0f;
                return;
            }
            Vector2 axis;
            try { axis = _axisGetterFn != null ? _axisGetterFn() : (Vector2)_axisGetter.Invoke(_trackPad, null); }
            catch (Exception e)
            {
                if (!_axisWarned)
                {
                    _axisWarned = true;
                    RollPatch.LogLine("helm joystick: AxisValue poll failed (" + e.Message + "); joystick reads 0 this session.");
                }
                RollInput = 0f;
                StrafeInput = 0f;
                ElevationInput = 0f;
                return;
            }
            // AxisValue is 0..1, 0.5 neutral. Puck left (x < 0.5) rolls
            // left (positive torque = port, the H key's sign); puck up
            // (y > 0.5) climbs (SHIP UP's sign).
            float roll = Mathf.Clamp((0.5f - axis.x) * 2f, -1f, 1f);
            float elev = Mathf.Clamp((axis.y - 0.5f) * 2f, -1f, 1f);
            if (Mathf.Abs(roll) < Deadzone) roll = 0f;
            if (Mathf.Abs(elev) < Deadzone) elev = 0f;
            // A translate stick by default: left / right slides the ship (the puck's left is roll's +, the
            // ship's left is strafe's -, hence the sign), up / down climbs and dives.
            bool sidewaysIsRoll = false;
            try { sidewaysIsRoll = string.Equals((StbcRevival.MergedConfig.HelmJoystickSideways.Value ?? "").Trim(), "Roll", StringComparison.OrdinalIgnoreCase); } catch { }
            RollInput = sidewaysIsRoll ? roll : 0f;
            StrafeInput = sidewaysIsRoll ? 0f : -roll;
            ElevationInput = elev;
        }

        // ---- console discovery / creation ------------------------------------
        private static void EnsureCreated()
        {
            ConsoleHelm helm = null;
            try { helm = Bridge.AGAFPEFMEGB; } catch { }
            if (helm == null)
            {
                if (_created) ClearJoystick();
                return;
            }
            if (_created && _console == helm && _root != null) return;
            if (_created) ClearJoystick();
            _console = helm;
            _canvasWarned = false;
            _templateWarned = false;
            try { CreateJoystickFace(helm); }
            catch (Exception e) { RollPatch.LogLine("helm joystick: creation failed: " + e.ToString()); }
        }

        private static void ClearJoystick()
        {
            // v0.2.55: restore the ORIGINAL TrackPad's display first
            // (its targets are the console's own objects, not the clone).
            OriginalTrackPadDisplay.Clear();
            try
            {
                if (_root != null) UnityEngine.Object.Destroy(_root);
            }
            catch { }
            // v0.2.47: the speed + steering readouts are never hidden
            // any more, so there is nothing to restore here (the
            // v0.2.44/45 restore loops are gone with the hiding).
            _joystickShown = true;
            _root = null;
            _trackPad = null;
            _templateHand = null;
            _cloneHand = null;
            _offerState = 0;
            _offerLoggedOff = false;
            _axisGetter = null;
            _axisGetterName = null;
            _axisGetterFn = null;
            _axisWarned = false;
            _created = false;
            _console = null;
            RollInput = 0f;
            ElevationInput = 0f;
        }

        private static Transform FindCanvas(ConsoleHelm helm)
        {
            foreach (var t in helm.GetComponentsInChildren<Transform>(true))
            {
                if (t != null && t.name == CanvasName) return t;
            }
            return null;
        }

        private static Transform FindChild(Transform parent, string name)
        {
            foreach (var t in parent.GetComponentsInChildren<Transform>(true))
            {
                if (t != null && t.name == name) return t;
            }
            return null;
        }

        // SWAP POINT: the joystick face. Today this clones the game's
        // Steering Track Pad (stand-in until Cleo's mesh arrives). When
        // his .obj lands, replace this method's body with the mesh loader
        // (same spot, same scale, same _trackPad replacement: a drag
        // handler on the mesh that produces the same 0..1 axis) and keep
        // everything else in this file untouched.
        private static void CreateJoystickFace(ConsoleHelm helm)
        {
            Transform canvas = FindCanvas(helm);
            if (canvas == null)
            {
                if (!_canvasWarned)
                {
                    _canvasWarned = true;
                    RollPatch.LogLine("helm joystick: " + CanvasName + " not found under the helm console; no joystick created (TOS bridge?).");
                }
                return;
            }
            // v0.2.47: the speed + steering readouts are NOT cached or
            // hidden any more — the real UI keeps them in both toggle
            // states (Cleo's v0.2.46 live test). The clone's copies of
            // them are still stripped at creation below.
            Transform restLeft = FindChild(canvas, RestLeftName);
            if (restLeft == null)
            {
                RollPatch.LogLine("helm joystick: left hand rest not found under the helm canvas; no joystick created.");
                return;
            }
            Transform templateRoot = FindChild(canvas, TrackPadRootName);
            if (templateRoot == null)
            {
                if (!_templateWarned)
                {
                    _templateWarned = true;
                    RollPatch.LogLine("helm joystick: template " + TrackPadRootName + " not found under the helm canvas; no joystick created.");
                }
                return;
            }
            Transform templatePad = FindChild(templateRoot, TrackPadName);
            if (templatePad == null)
            {
                if (!_templateWarned)
                {
                    _templateWarned = true;
                    RollPatch.LogLine("helm joystick: " + TrackPadName + " not found under " + TrackPadRootName + "; no joystick created.");
                }
                return;
            }
            // The template's TrackPadInteraction is the input handler
            // (authored HandInteraction, real poses) — cloning it is the
            // whole point; a bare AddComponent could never work.
            var templateInteraction = templatePad.GetComponent<TrackPadInteraction>();
            if (templateInteraction == null)
            {
                if (!_templateWarned)
                {
                    _templateWarned = true;
                    RollPatch.LogLine("helm joystick: template " + TrackPadName + " has no TrackPadInteraction; cloning it would repeat the v0.2.38 failure. No joystick created.");
                }
                return;
            }
            // v0.2.48: keep the ORIGINAL TrackPad's interaction — the
            // hand offer uses it as the reference (the console list
            // that holds it is the helm's list).
            _templateHand = templateInteraction as HandInteraction;
            // v0.2.55: discover the ORIGINAL TrackPad's display
            // elements (elevation numbers, glow, heading number) so
            // Tick() can hide/restore them with the toggle. Discover
            // never throws and never blocks the clone's creation.
            OriginalTrackPadDisplay.Discover(templateRoot, templatePad);
            // Canvas scale is 0.0012 measured (1 unit = 1.2 mm); read it
            // live instead of trusting the measurement.
            float unitsPerMetre = 1f / Mathf.Max(1e-6f, canvas.lossyScale.x);
            float joystickUnits = JoystickDiameterM * unitsPerMetre;
            float liftUnits = LiftM * unitsPerMetre;
            // v0.2.47 — THE RING SPOT. The joystick sits ON the ring
            // (the joystick base Cleo modelled at the pause symbol's
            // old spot, left end of the chevron strip), NOT the old
            // ROLL LEFT slot (the v0.2.40/41 slot math is gone). The
            // ring centre is a WORLD position in the batched chevrons
            // mesh's space (level6): the mesh's vertices are world-
            // space, so the ring centre used directly as a world
            // position is the correct reading. The other reading —
            // the same numbers run through GO 766's localToWorldMatrix
            // (as if the mesh were local to GO 766) — applies GO 766's
            // -90 deg X rotation and ~50 m Y offset to world-space
            // vertices and lands ~50 m off the bridge. Both are
            // computed here and the one NEARER the helm canvas wins,
            // so a wrong reading is visible in the log, not silent.
            // The z is the lift off the canvas plane (from the hand
            // rest, as before) — the ring's x/y come from the canvas
            // transform, the depth stays the 3 cm lift.
            Vector3 ringWorld = RingCentreWorld;
            GameObject chevrons = null;
            try { chevrons = GameObject.Find(ChevronsName); } catch { }
            if (chevrons != null)
            {
                Vector3 viaGO766 = chevrons.transform.localToWorldMatrix.MultiplyPoint3x4(RingCentreWorld);
                float dDirect = Vector3.Distance(ringWorld, canvas.position);
                float dVia = Vector3.Distance(viaGO766, canvas.position);
                RollPatch.LogLine("helm joystick: ring candidates — direct world " + ringWorld + " (dist to canvas " + dDirect.ToString("F2") + " m), via GO 766 " + viaGO766 + " (dist " + dVia.ToString("F2") + " m); using " + (dDirect <= dVia ? "direct (batched mesh is world-space)" : "via GO 766") + ".");
                if (dVia < dDirect) ringWorld = viaGO766;
            }
            else
            {
                RollPatch.LogLine("helm joystick: " + ChevronsName + " not found; using the ring centre directly as a world position " + ringWorld + ".");
            }
            Vector3 ringCanvasLocal = canvas.InverseTransformPoint(ringWorld);
            float cx = ringCanvasLocal.x;
            float cy = ringCanvasLocal.y;
            float cz = restLeft.localPosition.z - liftUnits;
            // v0.2.48: nudge DOWN a bit (Cleo, image-112: "the joystick
            // could move down a little more, just a bit"). Canvas-local
            // -y is down the panel toward the sitter; 0.75 cm.
            float nudgeUnits = JoystickNudgeDownM * unitsPerMetre;
            cy -= nudgeUnits;
            // Scale from the template's own rect: the Steering Track Pad
            // is 100x100 units (12x12 cm); the clone shrinks to
            // JoystickDiameterM (7.5 cm in v0.2.44).
            var templateRt = templateRoot.GetComponent<RectTransform>();
            float templateWidth = templateRt != null ? templateRt.rect.width : 0f;
            float scale = templateWidth > 1f ? joystickUnits / templateWidth : 0.4f;
            RollPatch.LogLine("helm joystick: canvas scale=" + canvas.lossyScale.x.ToString("F5")
                + " (1 unit=" + (canvas.lossyScale.x * 1000f).ToString("F2") + " mm), joystick=" + joystickUnits.ToString("F1")
                + " units (" + (JoystickDiameterM * 100f).ToString("F0") + " cm), template rect=" + templateWidth.ToString("F1")
                + " units, scale=" + scale.ToString("F3") + ", spot=(" + cx.ToString("F1") + ", " + cy.ToString("F1") + ", " + cz.ToString("F1")
                + ") (RING spot — ring world " + ringWorld + ", canvas local " + ringCanvasLocal + ", nudge down " + (JoystickNudgeDownM * 100f).ToString("F2") + " cm = " + nudgeUnits.ToString("F1") + " units), rest L=" + restLeft.localPosition + ".");
            GameObject go = null;
            try { go = UnityEngine.Object.Instantiate(templateRoot.gameObject); }
            catch (Exception e)
            {
                RollPatch.LogLine("helm joystick: Instantiate failed: " + e.Message);
                return;
            }
            if (go == null)
            {
                RollPatch.LogLine("helm joystick: Instantiate returned null.");
                return;
            }
            go.name = "HelmJoystick";
            // Hide the duplicate at once: the clone sits on top of the
            // original trackpad at full scale until the surgery below
            // finishes. Awake already ran at Instantiate (v0.2.26).
            go.SetActive(false);
            // Strip the live readouts (siblings of TrackPad under the
            // Steering Track Pad root): ElevationMarks and the Heading
            // Indicator read live ship state and must not ride along.
            // TrackPad_background (circle + glow + brackets) stays.
            try
            {
                var doomed = new List<GameObject>();
                foreach (Transform child in go.transform)
                {
                    if (child.name == ElevationMarksName || child.name == HeadingIndicatorName) doomed.Add(child.gameObject);
                }
                foreach (var d in doomed) UnityEngine.Object.Destroy(d);
                RollPatch.LogLine("helm joystick: stripped " + doomed.Count + " readout subtrees (ElevationMarks, Heading Indicator).");
            }
            catch (Exception e) { RollPatch.LogLine("helm joystick: stripping readouts failed: " + e.Message); }
            // v0.2.45: also strip the clone's copy of the heading number
            // and its caption. The number in Cleo's v0.2.44 screenshots
            // sits directly above the joystick, i.e. it may be the
            // clone's copy of Heading Display [GO 995] — the clone
            // carries TrackPad_background (with Heading Display +
            // label_Heading), so remove them here. (v0.2.47: the
            // ORIGINALS are no longer hidden — the real UI keeps its
            // readouts in both toggle states; only the clone's copies
            // are stripped.) The strip is visual only — the axis
            // polling reads the TrackPadInteraction, not the text.
            try
            {
                var bg = FindChild(go.transform, TrackPadBackgroundName);
                var stripped = 0;
                if (bg != null)
                {
                    var doomed2 = new List<GameObject>();
                    foreach (Transform child in bg)
                    {
                        if (child.name == HeadingDisplayName || child.name == HeadingLabelName) doomed2.Add(child.gameObject);
                    }
                    foreach (var d in doomed2) UnityEngine.Object.Destroy(d);
                    stripped = doomed2.Count;
                }
                RollPatch.LogLine("helm joystick: stripped " + stripped + " heading-readout children from the clone (Heading Display, label_Heading).");
            }
            catch (Exception e) { RollPatch.LogLine("helm joystick: stripping clone heading readout failed: " + e.Message); }
            // v0.2.47: strip the FADE-IN OVERLAY (Cleo's v0.2.46 live
            // test: "there is another texture that fades in when you
            // interact with the joystick ... an overlay that is supposed
            // to show UI elements like the speed and heading, it doesn't
            // need to be there for our second joystick ... certain parts
            // of SpriteAtlasTexture-Widgets-2048x1024-fmt12.png").
            // The overlay is the pad's interaction-feedback chrome —
            // the press glow (effects / spr_effects_glow), the hover
            // glow (spr_trackPad_glow), and the elevation-marks graphic
            // (spr_elevationMarks). None of these is the puck, the
            // background circle, the arrows, or the outer frame, so
            // stripping them cannot change the joystick's face or its
            // input. Visual only — the TrackPadInteraction (axis
            // polling) is untouched. Each stripped element's
            // sprite/texture name is logged BEFORE it is destroyed, so
            // the log proves whether it came from the Widgets atlas
            // Cleo named. NOTE: Destroy() only takes effect at end of
            // frame — the clone-contents log below still lists the
            // stripped elements (they are gone by the next frame).
            // v0.2.48: sterring_outer IS stripped now. v0.2.47 kept it
            // as "part of the static face", but its CanvasGroup sits at
            // alpha 0.00 at rest (it is NOT visible at rest in vanilla
            // either — it is fade-in chrome, not static face), and the
            // glow SURVIVED the 3-strip in Cleo's session-1 test
            // (image-111, 16:04) — the remaining fade lives here and/or
            // in the clone's Animator (see below).
            try
            {
                var pad = FindChild(go.transform, TrackPadName);
                var bg = FindChild(go.transform, TrackPadBackgroundName);
                int stripped = 0;
                if (pad != null && StripOverlayChild(pad, EffectsName, "press glow (effects / spr_effects_glow) — fades in on grab")) stripped++;
                if (bg != null && StripOverlayChild(bg, TrackPadGlowName, "hover glow — fades in on hover")) stripped++;
                if (bg != null && StripOverlayChild(bg, ElevationMarksSpriteName, "elevation-marks readout graphic — part of the pad's readout overlay")) stripped++;
                if (StripOverlaySubtree(go.transform, SterringOuterName, "outer frame — CanvasGroup alpha 0.00 at rest, fade-in overlay chrome (not static face)")) stripped++;
                RollPatch.LogLine("helm joystick: overlay stripped " + stripped + "/4 (effects, spr_trackPad_glow, spr_elevationMarks, sterring_outer).");
            }
            catch (Exception e) { RollPatch.LogLine("helm joystick: stripping the fade-in overlay failed: " + e.Message); }
            // v0.2.48: the TrackPad carries an Animator (template
            // components, 16:06:26) and the glow is Animator-driven —
            // a clip fading CanvasGroup alphas on hover/grab. The clone
            // does not need hover/press animation (static face + puck);
            // disable every Animator on the clone so no fade can run.
            // Input reads TrackPadInteraction directly and poses use
            // HandInteraction — neither needs the Animator.
            try
            {
                var anims = go.GetComponentsInChildren<Animator>(true);
                int disabled = 0;
                foreach (var a in anims)
                {
                    if (a == null) continue;
                    string ctrl = "?";
                    try { ctrl = a.runtimeAnimatorController != null ? a.runtimeAnimatorController.name : "?"; } catch { }
                    try { a.enabled = false; disabled++; } catch { }
                    RollPatch.LogLine("helm joystick: Animator disabled on " + a.gameObject.name + " (controller=" + ctrl + ") — the clone has no hover/press animation.");
                }
                RollPatch.LogLine("helm joystick: Animators disabled on the clone: " + disabled + "/" + anims.Length + ".");
            }
            catch (Exception e) { RollPatch.LogLine("helm joystick: disabling clone Animators failed: " + e.Message); }
            // v0.2.47: prove the clone has NO readout children left.
            // Enumerate every remaining Image (sprite + texture name),
            // CanvasGroup (alpha at rest) and Text on the clone, once,
            // at creation. If a speed/heading readout survived the
            // strips it shows up here by name; if the overlay is still
            // seen live, the CanvasGroup alphas here say which element
            // fades in.
            if (DropArrows)
            {
                try
                {
                    var pad = FindChild(go.transform, TrackPadName);
                    var arrows = pad != null ? FindChild(pad, ArrowsName) : null;
                    if (arrows != null)
                    {
                        UnityEngine.Object.Destroy(arrows.gameObject);
                        RollPatch.LogLine("helm joystick: arrows dropped (DropArrows=true) — background circle + puck only.");
                    }
                }
                catch (Exception e) { RollPatch.LogLine("helm joystick: dropping arrows failed: " + e.Message); }
            }
            // Parent FIRST, then position/scale, then refresh the hand:
            // Awake cached the scale/axis conversion where the component
            // was added (v0.2.26), so it must see the final hierarchy.
            go.transform.SetParent(canvas, false);
            var rt = go.GetComponent<RectTransform>();
            if (rt == null)
            {
                RollPatch.LogLine("helm joystick: ERROR: clone has no RectTransform; destroying it.");
                UnityEngine.Object.Destroy(go);
                return;
            }
            rt.anchorMin = new Vector2(0.5f, 0.5f);
            rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = new Vector2(cx, cy);
            rt.localScale = new Vector3(scale, scale, scale);
            Vector3 lp = rt.localPosition;
            rt.localPosition = new Vector3(lp.x, lp.y, cz);
            _root = go;

            // The clone's TrackPadInteraction: verify it cannot steer,
            // then resolve the axis poll.
            var trackPad = go.GetComponentInChildren<TrackPadInteraction>(true);
            if (trackPad == null)
            {
                RollPatch.LogLine("helm joystick: ERROR: clone has no TrackPadInteraction; destroying it.");
                UnityEngine.Object.Destroy(go);
                _root = null;
                return;
            }
            _trackPad = trackPad;
            _cloneHand = trackPad as HandInteraction;
            StripSteering(trackPad);
            if (!ResolveAxisGetter(trackPad))
            {
                RollPatch.LogLine("helm joystick: ERROR: could not resolve the AxisValue getter; destroying the clone (a joystick that cannot be read is worse than none).");
                UnityEngine.Object.Destroy(go);
                _root = null;
                _trackPad = null;
                return;
            }
            // Refresh the hand now that the final parent/position/scale
            // are set, and mirror the finalized trigger geometry to the
            // flat mouse-ray collider (v0.2.25/v0.2.26). v0.2.53: refresh
            // the helper ROTATION first (Awake cached GetAxisFlipRotation
            // in temporary parentless space — the v0.2.26-class bug; see
            // RefreshHelperRotation), so UpdateScaleInversion and the
            // pose/trigger repairs below all use the corrected frame.
            RefreshHelperRotation(trackPad);
            try
            {
                trackPad.UpdateScaleInversion();
                trackPad.BatchUpdate();
            }
            catch (Exception e) { RollPatch.LogLine("helm joystick: UpdateScaleInversion/BatchUpdate failed: " + e.Message); }
            // v0.2.44 pose fix (Cleo: "the hand doesn't pose on it
            // properly", live 18 Nov) — see RepairHandPoseAndTrigger:
            // the hand poses are scale-invariant world-metre offsets,
            // so the hand posed for the 12 cm pad on the 4.75 cm clone.
            // Scale the pose offsets by the clone factor and repair
            // the degenerate trigger, BEFORE the mouse trigger mirrors
            // the (fixed) trigger geometry below.
            RepairHandPoseAndTrigger(trackPad, scale);
            RefreshMouseTriggerFromFinalLayout(trackPad);
            try { Traverse.Create(trackPad).Field("Interactable").SetValue(true); }
            catch (Exception e) { RollPatch.LogLine("helm joystick: could not set Interactable: " + e.Message); }
            try
            {
                var sr = AccessTools.Field(typeof(HandInteraction), "_sideRestriction");
                if (sr != null) sr.SetValue(trackPad, Enum.Parse(sr.FieldType, "Either"));
            }
            catch { }
            go.SetActive(true);
            _created = true;
            // v0.2.46: a freshly created joystick obeys the current
            // toggle at once (hidden while OFF — vanilla helm).
            ApplyVisibility();
            RequestHandRebuild();
            RollPatch.LogLine("helm joystick: created (cloned from " + TrackPadRootName + ", scale=" + scale.ToString("F3")
                + ", axis getter=" + _axisGetterName + "). Up/down = spring elevation, left/right = roll, toggle-gated.");
        }

        // v0.2.47 — strip one fade-in overlay child (direct child only)
        // and log its sprite/texture BEFORE destroying it, so the log
        // proves whether it came from the Widgets atlas Cleo named
        // (SpriteAtlasTexture-Widgets-2048x1024-fmt12.png). Destroying a
        // whole subtree (effects) also destroys its children.
        private static bool StripOverlayChild(Transform parent, string childName, string why)
        {
            if (parent == null) return false;
            Transform child = parent.Find(childName);
            if (child == null)
            {
                RollPatch.LogLine("helm joystick: overlay strip: '" + childName + "' not found under " + parent.name + " (already gone?).");
                return false;
            }
            try
            {
                var img = child.GetComponent<UnityEngine.UI.Image>();
                if (img != null)
                {
                    string spr = img.sprite != null ? img.sprite.name : "?";
                    string tex = (img.sprite != null && img.sprite.texture != null) ? img.sprite.texture.name : "?";
                    RollPatch.LogLine("helm joystick: overlay strip: " + childName + " (Image sprite=" + spr + " texture=" + tex + ") — " + why + ".");
                }
                else
                {
                    RollPatch.LogLine("helm joystick: overlay strip: " + childName + " (no Image on the root — subtree) — " + why + ".");
                }
            }
            catch (Exception e) { RollPatch.LogLine("helm joystick: overlay strip log failed for " + childName + ": " + e.Message); }
            try { UnityEngine.Object.Destroy(child.gameObject); } catch { return false; }
            return true;
        }

        // v0.2.48 — strip one fade-in overlay subtree found ANYWHERE
        // under the clone (its parent is not always the obvious one),
        // logging every Image + CanvasGroup under it BEFORE destroying
        // it, so the log proves what it held. Used for sterring_outer.
        private static bool StripOverlaySubtree(Transform root, string childName, string why)
        {
            if (root == null) return false;
            Transform child = FindChild(root, childName);
            if (child == null)
            {
                RollPatch.LogLine("helm joystick: overlay strip: '" + childName + "' not found under " + root.name + " (already gone?).");
                return false;
            }
            try
            {
                foreach (var img in child.GetComponentsInChildren<UnityEngine.UI.Image>(true))
                {
                    if (img == null) continue;
                    string spr = img.sprite != null ? img.sprite.name : "?";
                    string tex = (img.sprite != null && img.sprite.texture != null) ? img.sprite.texture.name : "?";
                    RollPatch.LogLine("helm joystick: overlay strip: " + childName + " contains Image " + img.gameObject.name + " sprite=" + spr + " texture=" + tex + ".");
                }
                foreach (var cg in child.GetComponentsInChildren<CanvasGroup>(true))
                {
                    if (cg == null) continue;
                    RollPatch.LogLine("helm joystick: overlay strip: " + childName + " contains CanvasGroup " + cg.gameObject.name + " alpha=" + cg.alpha.ToString("F2") + ".");
                }
                RollPatch.LogLine("helm joystick: overlay strip: " + childName + " — " + why + ".");
            }
            catch (Exception e) { RollPatch.LogLine("helm joystick: overlay strip log failed for " + childName + ": " + e.Message); }
            try { UnityEngine.Object.Destroy(child.gameObject); } catch { return false; }
            return true;
        }

        // The steering strip. The original feeds ConsoleHelm through ONE
        // wiring: ConsoleHelm.Start adds _steering.OnValueChanged to
        // OnSteeringValueChanged. That wiring is runtime-only — Unity
        // does not serialize event listeners — so a runtime clone starts
        // with NO listeners. Verify it (persistent + runtime counts)
        // and call RemoveAllListeners() as belt and braces. If a
        // listener ever shows up here, the log says so and the clone
        // must NOT be trusted until it is understood.
        private static void StripSteering(Component trackPad)
        {
            try
            {
                Type tpType = trackPad.GetType();
                object onValueChanged = null;
                FieldInfo eventField = null;
                for (Type t = tpType; t != null && eventField == null; t = t.BaseType)
                {
                    foreach (var f in t.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                    {
                        if (typeof(UnityEngine.Events.UnityEventBase).IsAssignableFrom(f.FieldType))
                        {
                            eventField = f;
                            break;
                        }
                    }
                }
                if (eventField == null)
                {
                    RollPatch.LogLine("helm joystick: steering strip skipped — no UnityEvent field found on the clone (OnValueChanged unresolved).");
                    return;
                }
                onValueChanged = eventField.GetValue(trackPad);
                if (onValueChanged == null)
                {
                    RollPatch.LogLine("helm joystick: steering strip: OnValueChanged field (" + eventField.Name + ") is null on the clone — nothing to clear.");
                    return;
                }
                int persistent = -1;
                int runtime = -1;
                try
                {
                    var evt = (UnityEngine.Events.UnityEventBase)onValueChanged;
                    persistent = evt.GetPersistentEventCount();
                    var del = Traverse.Create(evt).Field("m_Calls").GetValue();
                    if (del != null)
                    {
                        var list = Traverse.Create(del).Field("m_RuntimeCalls").GetValue() as System.Collections.IList;
                        runtime = list != null ? list.Count : 0;
                    }
                    evt.RemoveAllListeners();
                    int after = evt.GetPersistentEventCount();
                    RollPatch.LogLine("helm joystick: steering strip: OnValueChanged (" + eventField.Name + ") persistent=" + persistent
                        + " runtime=" + runtime + " before, persistent=" + after + " after RemoveAllListeners (want 0/0 — the clone must not feed OnSteeringValueChanged).");
                }
                catch (Exception e) { RollPatch.LogLine("helm joystick: steering strip count/clear failed (" + e.Message + "); clone treated as untrusted — watch the live test for yaw/pitch while dragging it."); }
            }
            catch (Exception e) { RollPatch.LogLine("helm joystick: steering strip failed: " + e.Message); }
        }

        // Resolve the AxisValue getter by reflection. The property's
        // metadata name is DIBDFMHFAPL (real name AxisValue, xref
        // names.map) — resolve by TYPE, not by name, so an obfuscation
        // shift cannot silently read the wrong value: the single
        // Vector2 property declared on TrackPadInteraction itself.
        private static bool ResolveAxisGetter(Component trackPad)
        {
            _axisGetterFn = null;
            try
            {
                Type tpType = trackPad.GetType();
                PropertyInfo found = null;
                foreach (var p in tpType.GetProperties(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                {
                    if (p.PropertyType != typeof(Vector2)) continue;
                    if (p.GetGetMethod(true) == null) continue;
                    if (found != null)
                    {
                        RollPatch.LogLine("helm joystick: ambiguous Vector2 properties on TrackPadInteraction (" + found.Name + " and " + p.Name + "); using " + found.Name + ".");
                        break;
                    }
                    found = p;
                }
                if (found == null)
                {
                    RollPatch.LogLine("helm joystick: no Vector2 property found on TrackPadInteraction; cannot poll the axis.");
                    return false;
                }
                // Prefer the known AxisValue property if several exist.
                if (found.Name != "DIBDFMHFAPL" && found.Name != "AxisValue")
                {
                    foreach (var p in tpType.GetProperties(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                    {
                        if ((p.Name == "DIBDFMHFAPL" || p.Name == "AxisValue") && p.PropertyType == typeof(Vector2) && p.GetGetMethod(true) != null)
                        {
                            found = p;
                            break;
                        }
                    }
                }
                _axisGetter = found.GetGetMethod(true);
                _axisGetterName = found.Name;
                try
                {
                    _axisGetterFn = (Func<Vector2>)Delegate.CreateDelegate(typeof(Func<Vector2>), trackPad, _axisGetter);
                }
                catch (Exception e)
                {
                    // The getter still works via MethodInfo.Invoke
                    // (PollAxis falls back); the bind is an
                    // optimisation, never a requirement.
                    _axisGetterFn = null;
                    RollPatch.LogLine("helm joystick: axis delegate did not bind (" + e.Message + "); polling falls back to MethodInfo.Invoke.");
                }
                RollPatch.LogLine("helm joystick: AxisValue getter resolved: " + found.Name + " (declaring type " + found.DeclaringType.Name + ").");
                return _axisGetter != null;
            }
            catch (Exception e)
            {
                RollPatch.LogLine("helm joystick: AxisValue getter resolution failed: " + e.Message);
                return false;
            }
        }

        // v0.2.53 — refresh the helper ROTATION after final parenting.
        // Cleo's v0.2.52 live test (18 Nov ~19:08 EST): the hand is
        // STILL too high, same as before, and "the wrist is where the
        // hand should be" — the wrist TARGET is at the puck (the v0.2.52
        // log: GetWristPosition(0) = the puck), but the VISIBLE hand
        // (palm/fingers) sits above it. The position levers are
        // exhausted (serialized lowering in v0.2.52; the F1 log could
        // not even prove whether the wrist moved — see V3F3 above), so
        // the remaining error is ORIENTATION: the visible hand's pose
        // relative to the wrist comes from the wrist ROTATION
        // (LocalWristRotations, applied in the helper's frame).
        //
        // The suspect is the same class of bug v0.2.26 fixed for the
        // SCALE conversion: HandInteraction.Awake sets
        // _scaleAndAxesHelper.localRotation = GetAxisFlipRotation()
        // and then calls UpdateScaleInversion() — but for a CLONE,
        // Awake runs at Instantiate, in a temporary PARENTLESS space.
        // v0.2.26 refreshed UpdateScaleInversion() after final
        // parenting (the decisive keybind fix) but NEVER refreshed the
        // helper's ROTATION. If GetAxisFlipRotation() reads anything
        // from the parent chain (console / canvas), Awake cached the
        // wrong flip and the clone's wrist rotation has been wrong
        // ever since — the hand points up instead of down onto the
        // puck, no matter where the wrist target sits. The fix is the
        // game's own method, re-computed in the final parented space,
        // exactly parallel to the v0.2.26 scale refresh. If the value
        // is unchanged, the refresh is a no-op and the log proves the
        // rotation hypothesis dead; the template comparison lines
        // (helper rotation + pose-0 LocalWristRotations, clone vs
        // template) then name the next step. Called BEFORE
        // UpdateScaleInversion/BatchUpdate in CreateJoystickFace, so
        // everything downstream (pose repair, trigger repair, mouse
        // mirror) uses the corrected frame.
        private static void RefreshHelperRotation(Component trackPad)
        {
            try
            {
                Transform helper = trackPad.transform.Find(trackPad.name + "_ScaleAndAxesHelper");
                if (helper == null)
                {
                    RollPatch.LogLine("helm joystick: helper rotation refresh skipped — _ScaleAndAxesHelper not found under " + trackPad.name + ".");
                    return;
                }
                Transform templateHelper = null;
                if (_templateHand != null)
                {
                    try { templateHelper = _templateHand.transform.Find(_templateHand.name + "_ScaleAndAxesHelper"); } catch { }
                }
                Quaternion before = helper.localRotation;
                Quaternion templateRot = templateHelper != null ? templateHelper.localRotation : Quaternion.identity;
                Quaternion flipped = Quaternion.identity;
                bool flippedOk = false;
                try { flipped = Traverse.Create(trackPad).Method("GetAxisFlipRotation").GetValue<Quaternion>(); flippedOk = true; } catch (Exception e) { RollPatch.LogLine("helm joystick: helper rotation refresh — GetAxisFlipRotation() failed: " + e.Message); }
                if (flippedOk)
                {
                    helper.localRotation = flipped;
                    RollPatch.LogLine("helm joystick: helper rotation refresh — clone helper before=" + EulF1(before) + ", GetAxisFlipRotation now=" + EulF1(flipped) + ", template helper=" + EulF1(templateRot) + ".");
                }
                else
                {
                    RollPatch.LogLine("helm joystick: helper rotation refresh — clone helper=" + EulF1(before) + ", template helper=" + EulF1(templateRot) + " (GetAxisFlipRotation unresolved — no change made).");
                }
            }
            catch (Exception e) { RollPatch.LogLine("helm joystick: helper rotation refresh failed: " + e.Message); }
        }

        // v0.2.44 — hand-pose fix. Diagnosed from the decompiled
        // HandInteraction (hand-src-Awake.txt, hand-src-BatchUpdate.txt,
        // diag-hi-updatescale.txt, diag-hi-autobox.txt) and the v0.2.43
        // live log (14:12:55, 18 Nov): the clone's hand trigger came
        // out degenerate (localScale (0, 0.1, 0)) and the hand posed
        // for the 12 cm pad on the 4.75 cm clone.
        //
        // Why the pose is wrong: UpdateScaleInversion() counter-scales
        // the _ScaleAndAxesHelper to lossyScale 1, so the authored pose
        // offsets (LocalWristPositions / LocalCharacterTriggerPositions)
        // are WORLD-METRE offsets that do NOT shrink with the clone.
        // The wrist transforms are children of the helper, placed at
        // those authored offsets in Awake. On a 0.396-scale clone the
        // hand still poses for the full-size pad — palm flat, fingers
        // overshooting the tiny puck. The FULL STOP button clones
        // (v0.2.39-42) never showed this because a press pose is
        // tolerant (the fingertip only has to touch the button); the
        // TrackPad's palm-flat pose is not. Fix: scale every pose
        // offset child of the helper by the clone factor, so the hand
        // poses proportionally to the pad it is actually on.
        //
        // Why the trigger is degenerate: the TrackPad's _triggerShape
        // is AutoBox, and UpdateAutoBoxCorners() sets ONLY
        // _triggerScale.x from the rect corners (after the axis flip,
        // the width projects off x for this canvas) — x comes out 0
        // while y/z keep their serialized (0.1, 0). The buttons never
        // hit this (their shape is a plain Box with a real serialized
        // scale). Fix: point _autoBoxRect at the clone root
        // (defensive), switch the shape to Box so BatchUpdate stops
        // re-zeroing x every frame, and give the trigger a real box
        // the size of the pad. The mouse trigger (a clone of the
        // trigger) then mirrors a real box instead of a degenerate one.
        //
        // v0.2.54 — MIRROR the right-hand pose data into the left-hand
        // slots (see the file header). The TrackPad template is authored
        // for the RIGHT hand only: every pose's slot [1] (right) has
        // real offsets/rotations and slot [0] (left) is zeros. The clone
        // sits on the LEFT side and the LEFT hand takes it (AddIfAvailable
        // station-X gate), so the left hand poses with no offset, an
        // identity rotation and (if Animations[0] is null) no clip — the
        // wrist lands at the puck but the palm sits flat and high. The
        // mirror gives the left hand the right hand's pose, reflected
        // across the pad's sagittal plane (helper-local YZ plane: negate
        // X). Positions mirror by negating x; rotations mirror exactly
        // as R' = M*R*M, M = diag(-1,1,1); trigger positions mirror the
        // same way; the Animations clip is copied only if the left slot
        // has none, with AnimationIndices re-resolved for the left hand.
        // The WristTransform / CharacterTriggerTransform children are
        // updated to match, so the game's own GetWristPositionAndRotation
        // (which reads the children) sees the mirrored pose. Runs BEFORE
        // the scale/lower below, so the x0.625 scale and the 5 cm pose-0
        // lowering apply to the mirrored data too.
        // Mirror a rotation across the helper-local YZ plane (negate X):
        // R' = M*R*M, M = diag(-1,1,1). For a quaternion (x, y, z, w)
        // that works out exactly to (x, -y, -z, w) — verified against
        // the matrix form (a Y-rotation flips sign, an X-rotation is
        // unchanged, identity stays identity). No Matrix4x4 needed
        // (Matrix4x4.Rotate does not exist in Unity 5.4).
        private static Quaternion MirrorRotationYZ(Quaternion q)
        {
            return new Quaternion(q.x, -q.y, -q.z, q.w);
        }

        private static void MirrorRightHandPoseToLeft(HandInteraction hand)
        {
            try
            {
                FieldInfo posesField = AccessTools.Field(typeof(HandInteraction), "_poses");
                if (posesField == null)
                {
                    RollPatch.LogLine("helm joystick: pose mirror skipped — _poses field not found.");
                    return;
                }
                Array poses = posesField.GetValue(hand) as Array;
                if (poses == null || poses.Length == 0)
                {
                    RollPatch.LogLine("helm joystick: pose mirror skipped — _poses is empty.");
                    return;
                }
                Type poseType = poses.GetType().GetElementType();
                FieldInfo animsF = poseType != null ? poseType.GetField("Animations", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic) : null;
                FieldInfo animIdxF = poseType != null ? poseType.GetField("AnimationIndices", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic) : null;
                FieldInfo wristPosF = poseType != null ? poseType.GetField("LocalWristPositions", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic) : null;
                FieldInfo wristRotF = poseType != null ? poseType.GetField("LocalWristRotations", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic) : null;
                FieldInfo wristTrF = poseType != null ? poseType.GetField("WristTransforms", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic) : null;
                FieldInfo trigPosF = poseType != null ? poseType.GetField("LocalCharacterTriggerPositions", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic) : null;
                FieldInfo trigTrF = poseType != null ? poseType.GetField("CharacterTriggerTransforms", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic) : null;
                // Is the pose data clip-derived? If _useHandPlacementFromAnimation
                // is true, Awake sampled the clips into these arrays — and a
                // later re-init would do it again and overwrite the mirror,
                // so the clone gets the flag cleared below.
                FieldInfo useAnimF = AccessTools.Field(typeof(HandInteraction), "_useHandPlacementFromAnimation");
                bool useAnim = false;
                if (useAnimF != null) { try { useAnim = (bool)useAnimF.GetValue(hand); } catch { } }
                // Animation index resolver (same call Awake uses, per hand).
                MethodInfo getAnimIdx = null;
                Type nacType = AccessTools.TypeByName("SVR.NovaAnimationController") ?? AccessTools.TypeByName("NovaAnimationController");
                if (nacType != null) getAnimIdx = AccessTools.Method(nacType, "GetHandAnimationIndex");
                int mirrored = 0;
                for (int j = 0; j < poses.Length; j++)
                {
                    object pose = poses.GetValue(j);
                    Vector3[] wp = wristPosF != null ? wristPosF.GetValue(pose) as Vector3[] : null;
                    Quaternion[] wr = wristRotF != null ? wristRotF.GetValue(pose) as Quaternion[] : null;
                    Vector3[] tp = trigPosF != null ? trigPosF.GetValue(pose) as Vector3[] : null;
                    AnimationClip[] an = animsF != null ? animsF.GetValue(pose) as AnimationClip[] : null;
                    int[] ai = animIdxF != null ? animIdxF.GetValue(pose) as int[] : null;
                    Transform[] wt = wristTrF != null ? wristTrF.GetValue(pose) as Transform[] : null;
                    Transform[] tt = trigTrF != null ? trigTrF.GetValue(pose) as Transform[] : null;
                    if (wp == null || wr == null || wp.Length < 2 || wr.Length < 2) continue;
                    Vector3 posR = wp[1];
                    Quaternion rotR = wr[1];
                    Vector3 trigR = (tp != null && tp.Length > 1) ? tp[1] : Vector3.zero;
                    Vector3 posL = new Vector3(-posR.x, posR.y, posR.z);
                    Quaternion rotL = MirrorRotationYZ(rotR);
                    Vector3 trigL = new Vector3(-trigR.x, trigR.y, trigR.z);
                    wp[0] = posL;
                    wr[0] = rotL;
                    if (tp != null && tp.Length > 1) tp[0] = trigL;
                    if (wt != null && wt.Length > 1 && wt[0] != null)
                    {
                        wt[0].localPosition = posL;
                        wt[0].localRotation = rotL;
                    }
                    if (tt != null && tt.Length > 1 && tt[0] != null) tt[0].localPosition = trigL;
                    string animNote = "";
                    if (an != null && an.Length > 1)
                    {
                        string animL = an[0] != null ? an[0].name : "null";
                        string animR = an[1] != null ? an[1].name : "null";
                        if (an[0] == null && an[1] != null)
                        {
                            an[0] = an[1];
                            if (ai != null && ai.Length > 1 && getAnimIdx != null)
                            {
                                try { ai[0] = (int)getAnimIdx.Invoke(null, new object[] { 0, an[1].name }); } catch { }
                            }
                            animNote = " (Animations[0] was null - copied right clip '" + animR + "', index re-resolved for the left hand)";
                        }
                        else animNote = " (Animations[0]=" + animL + ", [1]=" + animR + ")";
                    }
                    mirrored++;
                    if (j == 0)
                    {
                        RollPatch.LogLine("helm joystick: pose mirror, pose 0 (hover) — right slot [1] wrist " + V3F3(posR) + " rot " + EulF1(rotR) + " trigger " + V3F3(trigR)
                            + " -> left slot [0] wrist " + V3F3(posL) + " rot " + EulF1(rotL) + " trigger " + V3F3(trigL) + animNote + ".");
                    }
                    else if (j == 1)
                    {
                        RollPatch.LogLine("helm joystick: pose mirror, pose 1 (press) — right slot [1] wrist " + V3F3(posR) + " rot " + EulF1(rotR) + " -> left slot [0] wrist " + V3F3(posL) + " rot " + EulF1(rotL) + animNote + ".");
                    }
                }
                if (useAnimF != null)
                {
                    try { useAnimF.SetValue(hand, false); } catch { }
                }
                RollPatch.LogLine("helm joystick: pose mirror done — right-hand pose data mirrored into the left-hand slots for " + mirrored + " pose(s); _useHandPlacementFromAnimation was " + useAnim + " (now false on the clone, so no re-init re-derives the pose from the clips).");
            }
            catch (Exception e) { RollPatch.LogLine("helm joystick: pose mirror failed (" + e.Message + ")."); }
        }

        // v0.2.54 — invalidate the wrist cache. GetWristPosition /
        // GetWristPositionAndRotation return the cached DGEHPNDKDFE /
        // OHNGIOELCIE whenever _isStatic and the blend parameter is
        // settled — the v0.2.48-53 before/after reads measured that cache,
        // which is why the wrist never appeared to move. Clearing the
        // game's own IGABPGADPPL / MCCGABGIAOK flags (the same flags the
        // game itself clears) forces the next call to recompute from the
        // WristTransform children. This is cache invalidation, not a
        // forced wrist: the values still come from the game's own pose
        // data, recomputed by the game's own method.
        private static void InvalidateWristCache(HandInteraction hand)
        {
            try
            {
                FieldInfo posF = AccessTools.Field(typeof(HandInteraction), "IGABPGADPPL");
                FieldInfo rotF = AccessTools.Field(typeof(HandInteraction), "MCCGABGIAOK");
                if (posF != null) posF.SetValue(hand, new bool[2] { false, false });
                if (rotF != null) rotF.SetValue(hand, new bool[2] { false, false });
                RollPatch.LogLine("helm joystick: wrist cache invalidated (IGABPGADPPL/MCCGABGIAOK cleared for both hands) — the next GetWristPositionAndRotation recomputes from the children.");
            }
            catch (Exception e) { RollPatch.LogLine("helm joystick: wrist cache invalidation failed (" + e.Message + ")."); }
        }

        private static void RepairHandPoseAndTrigger(Component trackPad, float cloneScale)
        {
            var hand = trackPad as HandInteraction;
            if (hand == null)
            {
                RollPatch.LogLine("helm joystick: pose repair skipped — clone is not a HandInteraction.");
                return;
            }
            // --- pose offsets: scale to the clone -------------------------
            try
            {
                Transform helper = trackPad.transform.Find(trackPad.name + "_ScaleAndAxesHelper");
                if (helper == null)
                {
                    RollPatch.LogLine("helm joystick: pose repair: _ScaleAndAxesHelper not found under " + trackPad.name + "; pose offsets left at authored size.");
                }
                else
                {
                    // GetWristPosition is the animator's own read of the
                    // pose — log it before/after so the fix is verifiable
                    // from the log alone. (0) = LEFT hand, (1) = RIGHT
                    // hand (corrected v0.2.54).
                    Vector3 w0before = Vector3.zero, w1before = Vector3.zero;
                    try { w0before = Traverse.Create(hand).Method("GetWristPosition", 0).GetValue<Vector3>(); } catch { }
                    try { w1before = Traverse.Create(hand).Method("GetWristPosition", 1).GetValue<Vector3>(); } catch { }
                    // v0.2.54: mirror FIRST — the left hand (which takes
                    // this left-side control) has NO pose data in the
                    // template, so give it the mirrored right-hand pose
                    // before the scale/lower below. Then the existing
                    // scale (x0.625) and 5 cm pose-0 lowering apply to
                    // the mirrored data too.
                    MirrorRightHandPoseToLeft(hand);
                    // v0.2.52: the offset direction is DOWN + HORIZONTAL
                    // TOWARD THE PLAYER (Cleo, image-115/116: 2.5 cm
                    // straight down was not enough — "hand needs to move
                    // down more towards the player"). The v0.2.50 bug:
                    // canvas local -Z in world is (0.1, 1.0, 0.3),
                    // mostly UP, so using it raw cancelled the down.
                    // TowardPlayerHorizontal() zeroes Y BEFORE combining,
                    // so down + toward-player is a true 5 cm (3.5 down +
                    // 3.5 toward the sitter). The helper counter-scales
                    // to lossyScale 1, so local units are world metres.
                    // The offset is applied to pose 0's (hover)
                    // SERIALIZED LocalWristPositions FIRST (see
                    // LowerSerializedPoseWrist below). GetWristPosition-
                    // AndRotation reads the WristTransform children, and
                    // v0.2.54 proved why the v0.2.48/49/50 before/after
                    // reads never moved: GetWristPosition CACHES its
                    // result while _isStatic and the blend is settled,
                    // so those reads measured the cache, not a recompute.
                    // The children loop below then keeps the children in
                    // sync (pose-0 children get the same offset, matched
                    // by position against the pre-change serialized
                    // values; all children keep the x0.625 scale).
                    Vector3 offsetDirWorld = (Vector3.down + TowardPlayerHorizontal()).normalized;
                    Vector3 offsetLocal = helper.InverseTransformDirection(offsetDirWorld);
                    RollPatch.LogLine("helm joystick: hand offset dir world=" + offsetDirWorld + " (down " + Vector3.down + " + toward-player-horizontal " + TowardPlayerHorizontal() + "), magnitude " + (PoseLowerM * 100f).ToString("F1") + " cm total.");
                    System.Collections.Generic.List<Vector3> pose0Snapshot;
                    LowerSerializedPoseWrist(hand, offsetLocal, out pose0Snapshot);
                    int scaled = 0;
                    int lowered = 0;
                    foreach (Transform child in helper)
                    {
                        if (child == null) continue;
                        if (child.name == trackPad.name + "_Trigger" || child.name == trackPad.name + "_MouseTrigger") continue;
                        Vector3 before = child.localPosition;
                        // v0.2.52: move the whole pose down + toward the
                        // player — the TrackPad's authored hover pose
                        // sits too high on the 7.5 cm clone (Cleo,
                        // image-115/116). The scaling changed almost
                        // nothing (v0.2.48 log: left-wrist offsets all
                        // (0,0,0), right-wrist small +0.1 Y) because the
                        // height is IN the authored pose, not in the
                        // scale — and the children alone never moved
                        // GetWristPosition, which is why the serialized
                        // data is lowered above. Children belonging to
                        // pose 0 (matched by position against the
                        // pre-change serialized values) get the same
                        // offset so the two stay in sync; pose 1
                        // (press) and any other poses are scaled only.
                        Vector3 moved = before * cloneScale;
                        bool isPose0 = false;
                        if (pose0Snapshot != null)
                        {
                            foreach (Vector3 snap in pose0Snapshot)
                            {
                                if ((before - snap).sqrMagnitude < 0.000001f) { isPose0 = true; break; }
                            }
                        }
                        if (isPose0) { moved += offsetLocal * PoseLowerM; lowered++; }
                        child.localPosition = moved;
                        scaled++;
                    }
                    // v0.2.54: invalidate the wrist cache BEFORE the
                    // after-read, so it is a TRUE recompute from the new
                    // children — not the stale cached value the
                    // v0.2.48-53 logs measured.
                    InvalidateWristCache(hand);
                    Vector3 w0after = Vector3.zero, w1after = Vector3.zero;
                    try { w0after = Traverse.Create(hand).Method("GetWristPosition", 0).GetValue<Vector3>(); } catch { }
                    try { w1after = Traverse.Create(hand).Method("GetWristPosition", 1).GetValue<Vector3>(); } catch { }
                    RollPatch.LogLine("helm joystick: pose repair: scaled " + scaled + " pose-offset children by x" + cloneScale.ToString("F3")
                        + ", lowered " + lowered + " pose-0 children by " + (PoseLowerM * 100f).ToString("F1") + " cm down + toward the player"
                        + "; GetWristPosition(0=left) " + V3F3(w0before) + " -> " + V3F3(w0after) + " (delta " + V3F3(w0after - w0before) + ", " + ((w0after - w0before).magnitude * 100f).ToString("F1") + " cm)"
                        + ", (1=right) " + V3F3(w1before) + " -> " + V3F3(w1after) + " (delta " + V3F3(w1after - w1before) + ", " + ((w1after - w1before).magnitude * 100f).ToString("F1") + " cm)"
                        + " (true recompute after cache invalidation — want the LEFT wrist ~" + (PoseLowerM * 100f).ToString("F1") + " cm lower AND mirrored to the left side of the puck).");
                }
            }
            catch (Exception e) { RollPatch.LogLine("helm joystick: pose-offset scaling failed: " + e.Message); }
            // --- trigger: repair the degenerate box -----------------------
            try
            {
                var shapeField = AccessTools.Field(typeof(HandInteraction), "_triggerShape");
                var scaleField = AccessTools.Field(typeof(HandInteraction), "_triggerScale");
                var triggerField = AccessTools.Field(typeof(HandInteraction), "LHLHCOKENFJ");
                var autoBoxField = AccessTools.Field(typeof(HandInteraction), "JMEKCPLBKPH");
                if (shapeField == null || scaleField == null || triggerField == null)
                {
                    RollPatch.LogLine("helm joystick: trigger repair skipped — HandInteraction fields unresolved.");
                    return;
                }
                object shape = shapeField.GetValue(hand);
                Vector3 trigScale = (Vector3)scaleField.GetValue(hand);
                Transform trigger = triggerField.GetValue(hand) as Transform;
                RollPatch.LogLine("helm joystick: trigger before repair: shape=" + (shape != null ? shape.ToString() : "?")
                    + " _triggerScale=" + trigScale + " _trigger.localScale=" + (trigger != null ? trigger.localScale.ToString() : "?") + ".");
                // Defensive: point the AutoBox rect at the clone root
                // (Awake captured the parent at Instantiate; the clone's
                // root rect is the right one).
                try
                {
                    if (autoBoxField != null && _root != null)
                    {
                        var rootRt = _root.GetComponent<RectTransform>();
                        if (rootRt != null) autoBoxField.SetValue(hand, rootRt);
                    }
                }
                catch { }
                string shapeName = shape != null ? shape.ToString() : "";
                if (shapeName == "AutoBox")
                {
                    // Switch AutoBox -> Box so BatchUpdate stops
                    // re-zeroing _triggerScale.x every frame
                    // (UpdateAutoBoxCorners only sets .x, from rect
                    // corners after the axis flip — 0 for this canvas).
                    // A Box keeps the scale we set.
                    try
                    {
                        object box = Enum.Parse(shapeField.FieldType, "Box");
                        shapeField.SetValue(hand, box);
                        RollPatch.LogLine("helm joystick: trigger shape AutoBox -> Box (stops BatchUpdate re-zeroing the trigger x).");
                    }
                    catch (Exception e) { RollPatch.LogLine("helm joystick: could not set trigger shape to Box: " + e.Message); }
                }
                if (shapeName == "AutoBox" || shapeName == "Box")
                {
                    // Real box, the size of the pad, in helper space
                    // (world metres — the helper counter-scales to
                    // lossyScale 1). Keep the authored thickness (y).
                    Vector3 fixedScale = new Vector3(JoystickDiameterM, trigScale.y, JoystickDiameterM);
                    if (fixedScale.y <= 0f) fixedScale.y = 0.1f;
                    scaleField.SetValue(hand, fixedScale);
                    if (trigger != null) trigger.localScale = fixedScale;
                    RollPatch.LogLine("helm joystick: trigger repaired: _triggerScale=" + fixedScale + " _trigger.localScale=" + (trigger != null ? trigger.localScale.ToString() : "?") + " (pad is " + (JoystickDiameterM * 100f).ToString("F0") + " cm across).");
                }
                else
                {
                    RollPatch.LogLine("helm joystick: trigger shape is " + shapeName + " (not AutoBox/Box) — trigger scale left as authored.");
                }
                try { hand.BatchUpdate(); } catch (Exception e) { RollPatch.LogLine("helm joystick: BatchUpdate after trigger repair failed: " + e.Message); }
                Vector3 after = trigger != null ? trigger.localScale : Vector3.zero;
                RollPatch.LogLine("helm joystick: trigger after BatchUpdate: localScale=" + after + " (want ~(" + JoystickDiameterM.ToString("F3") + ", 0.1, " + JoystickDiameterM.ToString("F3") + ")).");
            }
            catch (Exception e) { RollPatch.LogLine("helm joystick: trigger repair failed: " + e.Message); }
        }

        // v0.2.52 — lower pose 0's (hover) SERIALIZED wrist positions.
        // This is the game's own pose data, and the one lever never
        // changed before: HandInteraction.Awake builds the WristTransform
        // children FROM _poses[j].LocalWristPositions (hand-src-Awake.txt),
        // and GetWristPositionAndRotation reads the _poses array — so the
        // v0.2.44-50 builds, which moved only the children, could never
        // change GetWristPosition (the v0.2.48/49/50 logs prove it: the
        // before/after values were identical). The Pose struct's
        // LocalWristPositions / LocalCharacterTriggerPositions fields
        // hold Vector3[] references, so modifying the arrays' elements
        // in place persists without writing the struct back. Only pose 0
        // (hover — UpdatePoseWeights: _poses[0].Weight = 1 - press) is
        // lowered; pose 1 (press) stays authored so the grip lands on
        // the pad. The snapshot returned is pose 0's PRE-change values,
        // so the children loop can match pose-0 children by position
        // and keep them in sync with the serialized data. Everything
        // resolves defensively: if a field name does not resolve, the
        // log says so and the children-only behaviour is unchanged.
        private static void LowerSerializedPoseWrist(HandInteraction hand, Vector3 offsetLocal, out System.Collections.Generic.List<Vector3> pose0Snapshot)
        {
            pose0Snapshot = new System.Collections.Generic.List<Vector3>();
            try
            {
                FieldInfo posesField = AccessTools.Field(typeof(HandInteraction), "_poses");
                if (posesField == null)
                {
                    RollPatch.LogLine("helm joystick: serialized pose lower skipped — _poses field not found.");
                    return;
                }
                Array poses = posesField.GetValue(hand) as Array;
                if (poses == null || poses.Length == 0)
                {
                    RollPatch.LogLine("helm joystick: serialized pose lower skipped — _poses is empty.");
                    return;
                }
                Type poseType = poses.GetType().GetElementType();
                FieldInfo wristPosField = poseType != null ? poseType.GetField("LocalWristPositions", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic) : null;
                FieldInfo trigPosField = poseType != null ? poseType.GetField("LocalCharacterTriggerPositions", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic) : null;
                System.Text.StringBuilder fields = new System.Text.StringBuilder();
                if (poseType != null)
                {
                    foreach (FieldInfo f in poseType.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
                    {
                        if (fields.Length > 0) fields.Append(", ");
                        fields.Append(f.Name);
                    }
                }
                RollPatch.LogLine("helm joystick: serialized pose data — _poses.Length=" + poses.Length + ", Pose fields=[" + fields.ToString() + "], LocalWristPositions " + (wristPosField != null ? "resolved" : "NOT FOUND") + ", LocalCharacterTriggerPositions " + (trigPosField != null ? "resolved" : "NOT FOUND") + ".");
                if (wristPosField == null && trigPosField == null) return;
                object pose0 = poses.GetValue(0);
                Vector3[] w = wristPosField != null ? wristPosField.GetValue(pose0) as Vector3[] : null;
                Vector3[] t = trigPosField != null ? trigPosField.GetValue(pose0) as Vector3[] : null;
                Vector3 shift = offsetLocal * PoseLowerM;
                if (w != null)
                {
                    for (int i = 0; i < w.Length; i++)
                    {
                        pose0Snapshot.Add(w[i]);
                        w[i] = w[i] + shift;
                    }
                }
                if (t != null)
                {
                    for (int i = 0; i < t.Length; i++)
                    {
                        pose0Snapshot.Add(t[i]);
                        t[i] = t[i] + shift;
                    }
                }
            }
            catch (Exception e) { RollPatch.LogLine("helm joystick: serialized pose lower failed (" + e.Message + ")."); }
        }

        // Same pattern as RollBindings' RefreshMouseTriggerFromFinalLayout
        // (v0.2.25): Awake clones the mouse collider before the runtime
        // object's final RectTransform is set. BatchUpdate corrects only
        // the hand trigger, so mirror that finalized geometry to the flat
        // mouse trigger that HandPointer raycasts.
        private static void RefreshMouseTriggerFromFinalLayout(HandInteraction hand)
        {
            try
            {
                var trigger = AccessTools.Field(typeof(HandInteraction), "LHLHCOKENFJ")?.GetValue(hand) as Transform;
                var mouse = AccessTools.Field(typeof(HandInteraction), "JMLDIGCLEKF")?.GetValue(hand) as Transform;
                var mouseCollider = AccessTools.Field(typeof(HandInteraction), "JJGDKFLEHLH")?.GetValue(hand) as Collider;
                if (trigger == null || mouse == null || mouseCollider == null)
                {
                    RollPatch.LogLine("helm joystick: mouse-trigger refresh skipped: runtime trigger fields unavailable.");
                    return;
                }
                var triggerScale = trigger.localScale;
                var mousePosition = trigger.localPosition;
                mousePosition.y -= triggerScale.y * 0.5f;
                mouse.localPosition = mousePosition;
                mouse.localScale = new Vector3(triggerScale.x, 0.001f, triggerScale.z);
                mouseCollider.enabled = true;
                RollPatch.LogLine("helm joystick: mouse-trigger refreshed: trigger=" + triggerScale + ", mouse=" + mouse.localScale + ".");
            }
            catch (Exception e) { RollPatch.LogLine("helm joystick: mouse-trigger refresh failed: " + e.Message); }
        }

        // v0.2.48 — offer the clone's TrackPadInteraction to the hands.
        // The console list
        // (DPAFLMHJMEC) is gathered at Start from the console's
        // children, so the runtime-created clone is in none of them,
        // and the creation-time rebuild notify found 0 animators
        // (16:06:26) — the hand never posed on the puck. Append the
        // clone to every console list that holds the ORIGINAL TrackPad
        // (same console), flag controls-changed, notify a rebuild,
        // then verify with IsInteractionAvailable. Retries until a
        // hand takes it; re-offers if availability is lost. Runs at
        // 1 Hz, only while the toggle is ON and the clone is active —
        // an inactive joystick must never be hand-targetable.
        private static void OfferJoystickToHands()
        {
            try
            {
                if (Time.unscaledTime < _offerTickAt) return;
                _offerTickAt = Time.unscaledTime + 1f;
                if (!_created || _cloneHand == null || _templateHand == null || _root == null)
                {
                    if (_offerState != 0) _offerState = 0;
                    return;
                }
                if (!Flight3D.Enabled || !_root.activeInHierarchy)
                {
                    if (_offerState != 0)
                    {
                        _offerState = 0;
                        if (!_offerLoggedOff)
                        {
                            _offerLoggedOff = true;
                            RollPatch.LogLine("helm joystick: hand offer paused (toggle OFF / clone hidden); will re-offer when ON.");
                        }
                    }
                    return;
                }
                _offerLoggedOff = false;
                if (!OfferSetup()) return;
                if (_offerState == 0)
                {
                    int offered = 0, animators = 0, listsHoldingTemplate = 0;
                    bool cloneInList = false;
                    foreach (var key in _offerAnimators.Keys)
                    {
                        var anim = key;
                        try
                        {
                            animators++;
                            var list = _offerConsoleListF != null ? _offerConsoleListF.GetValue(anim) as List<HandInteraction> : null;
                            if (list == null) continue;
                            bool hasTemplate = list.Contains(_templateHand);
                            bool hasClone = list.Contains(_cloneHand);
                            if (hasTemplate) listsHoldingTemplate++;
                            if (hasClone) cloneInList = true;
                            if (hasTemplate && !hasClone)
                            {
                                list.Add(_cloneHand);
                                if (_offerControlsChangedF != null) _offerControlsChangedF.SetValue(anim, true);
                                try { if (_offerEnabledChangedM != null) _offerEnabledChangedM.Invoke(anim, null); } catch { }
                                offered++;
                            }
                        }
                        catch { }
                    }
                    if (offered > 0)
                    {
                        _offerState = 1;
                        _offerVerifyAt = Time.unscaledTime + 1f;
                        RollPatch.LogLine("helm joystick: offered to the hands — console lists appended=" + offered + " (animators=" + animators + ", lists holding the original TrackPad=" + listsHoldingTemplate + "). Verifying in 1s.");
                    }
                    else if (cloneInList)
                    {
                        _offerState = 1;
                        _offerVerifyAt = Time.unscaledTime + 1f;
                        RollPatch.LogLine("helm joystick: clone already in a console list (animators=" + animators + "); verifying in 1s.");
                    }
                    return;
                }
                if (_offerState == 1 && Time.unscaledTime >= _offerVerifyAt)
                {
                    int available = CountAvailableJoystick();
                    if (available >= 1)
                    {
                        _offerState = 2;
                        _offerRecheckAt = Time.unscaledTime + 5f;
                        RollPatch.LogLine("helm joystick: hand VERIFIED — the clone interaction is available on " + available + " animator(s); the hand can pose on the puck now.");
                    }
                    else if (Time.unscaledTime >= _offerVerifyAt + 4f)
                    {
                        _offerState = 2;
                        _offerRecheckAt = Time.unscaledTime + 5f;
                        RollPatch.LogLine("helm joystick: WARNING — offered but the clone interaction is available on 0 animator(s) after 5s; the hand may still pose on the original pad.");
                    }
                }
                else if (_offerState == 2 && Time.unscaledTime >= _offerRecheckAt)
                {
                    int available = CountAvailableJoystick();
                    if (available < 1)
                    {
                        _offerState = 0;
                        RollPatch.LogLine("helm joystick: hand availability lost (0 animator(s)); re-offering.");
                    }
                    else
                    {
                        _offerRecheckAt = Time.unscaledTime + 5f;
                    }
                }
            }
            catch (Exception e) { RollPatch.LogLine("helm joystick: hand offer failed (" + e.Message + ")."); }
        }

        // Resolve the HandAnimator reflection once (same manager,
        // dict and members as the roll rows' offer setup).
        // Logs once, loudly, if anything is missing.
        private static bool OfferSetup()
        {
            if (_offerSetupDone) return !_offerSetupFailed;
            _offerSetupDone = true;
            try
            {
                Type mgrType = AccessTools.TypeByName("HandAnimatorManager");
                if (mgrType == null)
                {
                    RollPatch.LogLine("helm joystick: hand offer setup FAILED — HandAnimatorManager type not found.");
                    _offerSetupFailed = true; return false;
                }
                object mgr = null;
                try { mgr = Traverse.Create(mgrType).Method("get_Instance").GetValue(); }
                catch (Exception e)
                {
                    RollPatch.LogLine("helm joystick: hand offer setup FAILED — HandAnimatorManager.get_Instance threw (" + e.Message + ").");
                    _offerSetupFailed = true; return false;
                }
                if (mgr == null)
                {
                    RollPatch.LogLine("helm joystick: hand offer setup FAILED — HandAnimatorManager.Instance is null.");
                    _offerSetupFailed = true; return false;
                }
                _offerAnimators = AccessTools.Field(mgrType, "AFBJOJJNCEA")?.GetValue(mgr) as System.Collections.IDictionary;
                if (_offerAnimators == null)
                {
                    RollPatch.LogLine("helm joystick: hand offer setup FAILED — animator dict (AFBJOJJNCEA) is null.");
                    _offerSetupFailed = true; return false;
                }
                var animType = AccessTools.TypeByName("HandAnimator");
                _offerConsoleListF = animType != null ? AccessTools.Field(animType, "DPAFLMHJMEC") : null;
                _offerControlsChangedF = animType != null ? AccessTools.Field(animType, "OLMKBPANPIO") : null;
                _offerEnabledChangedM = animType != null ? AccessTools.Method(animType, "HandInteractionEnabledChanged") : null;
                _offerIsAvailableM = animType != null ? AccessTools.Method(animType, "IsInteractionAvailable") : null;
                var missing = new List<string>();
                if (_offerConsoleListF == null) missing.Add("DPAFLMHJMEC");
                if (_offerControlsChangedF == null) missing.Add("OLMKBPANPIO");
                if (_offerEnabledChangedM == null) missing.Add("HandInteractionEnabledChanged");
                if (_offerIsAvailableM == null) missing.Add("IsInteractionAvailable");
                if (missing.Count > 0)
                    RollPatch.LogLine("helm joystick: hand offer setup WARNING — members missing: " + string.Join(", ", missing.ToArray()) + ". The offer will use whichever lists resolve.");
                RollPatch.LogLine("helm joystick: hand offer setup OK — animators=" + _offerAnimators.Count + ".");
                return true;
            }
            catch (Exception e)
            {
                RollPatch.LogLine("helm joystick: hand offer setup FAILED (" + e.Message + ").");
                _offerSetupFailed = true; return false;
            }
        }

        // How many animators have the clone interaction available
        // (IsInteractionAvailable — the list the hand pose path reads).
        private static int CountAvailableJoystick()
        {
            int available = 0;
            if (_offerIsAvailableM == null || _offerAnimators == null || _cloneHand == null) return 0;
            try
            {
                foreach (var key in _offerAnimators.Keys)
                {
                    try
                    {
                        if (_offerIsAvailableM.Invoke(key, new object[] { _cloneHand }) is true) available++;
                    }
                    catch { }
                }
            }
            catch { }
            return available;
        }

        // v0.2.54 — log each available animator's Target / Active
        // interaction. The hand poses on its Target; while Cleo hovers
        // the joystick the Target should read CLONE, and while he
        // drags it the Active should too. If it ever reads ORIGINAL
        // TrackPad, the hand is posing on the 12 cm pad, not the puck.
        // force=true logs once at verify time (a baseline, whatever
        // the hand is on); force=false logs only when the clone is
        // involved and the state changed (the hover/drag capture).

        // Consoles re-gather hands fresh on console change; one notify
        // asks the animators to rebuild now, so the joystick is
        // targetable even if the player is already seated at helm when
        // it is created. No list writes (the v0.2.6-0.2.14 lesson).
        private static void RequestHandRebuild()
        {
            try
            {
                var animType = AccessTools.TypeByName("HandAnimator");
                if (animType == null)
                {
                    RollPatch.LogLine("helm joystick: HandAnimator type not found; hand rebuild not requested.");
                    return;
                }
                var notify = AccessTools.Method(animType, "HandInteractionEnabledChanged");
                if (notify == null)
                {
                    RollPatch.LogLine("helm joystick: HandInteractionEnabledChanged not found; hand rebuild not requested.");
                    return;
                }
                int n = 0;
                foreach (var obj in UnityEngine.Object.FindObjectsOfType(animType))
                {
                    try { notify.Invoke(obj, null); n++; }
                    catch { }
                }
                RollPatch.LogLine("helm joystick: requested hand rebuild on " + n + " animator(s).");
            }
            catch (Exception e) { RollPatch.LogLine("helm joystick: hand rebuild request failed: " + e.Message); }
        }

        // Toward the player, HORIZONTAL. The canvas normal (-Z in world)
        // points up-and-toward the sitter (v0.2.50 log: (0.1, 1.0, 0.3))
        // — the v0.2.50 mistake was using that raw vector, so "toward
        // the player" cancelled the down. Zero the Y here.
        private static Vector3 TowardPlayerHorizontal()
        {
            Vector3 dir = Vector3.forward;
            try
            {
                Transform canvasT = _root != null && _root.transform.parent != null ? _root.transform.parent : null;
                if (canvasT != null) dir = canvasT.TransformDirection(Vector3.back);
                else if (_trackPad != null) dir = _trackPad.transform.TransformDirection(Vector3.back);
            }
            catch { }
            dir.y = 0f;
            if (dir.sqrMagnitude < 0.0001f) return Vector3.forward;
            return dir.normalized;
        }
    }
}