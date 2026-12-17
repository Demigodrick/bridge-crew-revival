// RollPatch - was RollPatch.dll v0.2.233 (rocky.stbc.flight3d.roll).
// 3D flight: roll, pitch, 3D maps, TAC panel, scan, escape vector, briefing cards.
// Gated by the F3D toggle (Flight3D.Enabled). Toggle off = vanilla, except the hotkey + ROLL rows (section 9).
// Merged into StbcRevival.dll (Revival 0.8.5); namespace and file name unchanged.
// RollPatch — the real roll control for the Bridge Crew 3D flight project.
// Replaces the throwaway probe (ProbeRoll.dll): this one patches the flight
// model itself instead of fighting it.
//
// What it does
// ------------
// 1. Stops SimpleEngineClient.BatchFixedUpdate from zeroing the ship's pitch
//    and roll every physics frame. A Harmony prefix captures the Rigidbody's
//    rotation before the method runs; a postfix restores the pitch/roll the
//    method wiped, keeping whatever yaw the method applied. No IL surgery,
//    no transpiler: the whole method still runs, we just keep the two angles
//    it throws away. Only the PLAYER ship's engine client is touched; AI
//    ships run the original code untouched.
// 2. Gives roll a real control channel, the same shape as yaw. Roll Left
//    rolls left (port), Roll Right rolls right (starboard) — the keys are
//    NOT hardcoded: they are bindings in the game's KEYBINDINGS menu
//    (HELM tab, page 2), defaults H = Roll Left, J = Roll Right (see
//    RollBindings.cs). Roll is applied as torque about the ship's forward
//    axis. Acceleration mirrors yaw's power scaling: the ship's own
//    _maxYawAcc times the engine-power turning modifier (the same modifier
//    yaw's max rate uses: SimpleEngineClient.currentMaxYaw = maxYaw *
//    turningModifier, where turningModifier comes from engineering's power
//    allocation via SimpleEngineServer.applyPowerToSubsystemModifier),
//    times 1.2. Release the keys and the roll angle holds (angular drag
//    settles the rate). Helm only: roll input is accepted only from the
//    player seated at the helm station (the game's own gate,
//    ConsoleBase.IsValidForHotKeyInput — the same check
//    ConsoleHelm.BatchUpdate uses for its hotkeys). The rule is identical
//    in solo and multiplayer: you must be sitting in the helm seat — no
//    solo exception (Cleo's ruling, v0.1.3).
// 3. Networks the roll input so it works in multiplayer. The helm console's
//    state (ConsoleHelm.SerializeState / DeserializeState) gains one extra
//    float at the very end of its payload, carrying this machine's roll
//    (-1..1). The console payload is length-prefixed (ConsoleBase writes the
//    length after SerializeState returns), so the extra float is inside the
//    length, and a reader that doesn't know about it skips it by length.
//    On the receiving side the postfix reads the float only if this
//    payload actually has ≥4 bytes left, so an old-format sender (no roll
//    float) is read cleanly with no over-read and no misalignment. The
//    controlling client then rolls from the networked value, exactly the
//    way yaw travels (helm console state -> engine). Orientation itself
//    needs no new messages: NetworkSectorBody already syncs the full
//    rotation quaternion at 20 Hz, so every client sees the roll.
// 4. No server patch: SimpleEngineServer.BatchUpdate only runs the warp /
//    impulse managers and damage thresholds, and its ConsoleDeserialize only
//    reads the impulse and warp managers. The server never touches
//    orientation (verified by decompiling the installed DLLs; see
//    ../research/SimpleEngineServer-BatchUpdate.txt and
//    ../research/SimpleEngineServer-ConsoleDeserialize.txt).
//
// 5. Local-space yaw (v0.2.32, FIXED v0.2.34, Bug A). The game's yaw
//    torque is about world +Y: Unity's Rigidbody.AddTorque takes world
//    coordinates, so rolled 180 degrees the same joystick input turned
//    the ship the opposite way in ship terms. The postfix adds a
//    correction torque (localUp - worldUp) * yaw * _maxYawAcc after the
//    restore, so the net yaw drive is about the ship's local up, same
//    magnitude. At roll 0 the correction is exactly the zero vector
//    (vanilla bit-for-bit). Same gates as roll; toggle OFF skips it.
//    v0.2.32 NEVER ACTUALLY RAN: it read the yaw input with
//    Traverse.Property("yaw"), but the game's property names are
//    obfuscated in metadata (no property literally named "yaw" exists;
//    the decompiler only shows the real name via names.map), so the
//    read threw every frame and the silent catch degraded the
//    correction to exactly zero — Cleo's live test correctly reported
//    no effect (log 18 Nov 02:16-02:17 session: toggle ON, roll to
//    74 deg, _maxYawAcc=3.00 read fine, zero yaw warnings because the
//    catch was silent). v0.2.34 reads the auto-property's backing
//    field <HFBPECIMBEJ>k__BackingField directly (proven by xref src
//    of get_yaw/set_yaw), falls back to the obfuscated property name
//    HFBPECIMBEJ, and logs a one-time WARNING if both fail — never
//    silent again. Known cosmetic caveat: UpdateBank reads world-Y
//    angular velocity, so the cosmetic bank reads ~0 during rolled
//    turns (level-flight banking is unchanged).
//
// 6. Viewscreen target bracket rotates with the ship (v0.2.33, Bug B).
//    UI.ViewscreenTargetingDisplay.BatchLateUpdate orients each live
//    target marker with Quaternion.LookRotation(dir, Vector3.up) — world
//    up, every frame — while on the non-TOS bridge the viewscreen camera
//    rolls with the ship, so the reticle and its child "19.7 km" text
//    stayed world-aligned. A postfix re-sets each live marker's rotation
//    with the targeting camera's up as the hint, so bracket + text rotate
//    with the camera's frame (the ship's local Y where the camera rolls).
//    On the TOS bridge the camera is world-up stabilized, so this is a
//    no-op there. Same Flight3D.Enabled gate; toggle OFF is vanilla.
//    The original still does position, range text and active state; the
//    postfix only re-orients. Markers are local UI, no network impact.
//
// 7. Orientation pitch (v0.2.35). Joystick Y becomes pitch: the nose
//    points where you aim and stays there, same hold behaviour as roll
//    (angular drag settles the rate; the postfix already restores the
//    captured pitch across frames, since the game zeroes it every
//    FixedUpdate). One Harmony prefix on ConsoleHelm.OnSteeringValueChanged
//    (real name) — the single choke point every steering source funnels
//    through (joystick RightHandY, ElevateUp/Down hotkeys, VR trackpad and
//    buttons, AI helm, and the network mirror: DeserializeState sets
//    _steering.AxisValue, whose setter fires OnValueChanged, which is this
//    same handler — proven by xref src, 18 Nov). When Flight3D.Enabled the
//    prefix captures (y - 0.5) * 2 as LocalPitch and neutralizes y to 0.5
//    before the original runs, so the original's elevationChangeFactor
//    write is always 0. Capture is helm-gated (IsHelmLocal, same rule as
//    roll); the neutralize is NOT helm-gated, because a remote helm's Y
//    arrives here too via the AxisValue event on the controlling client —
//    neutralizing only local-helm calls would let remote Y drive elevation
//    AND pitch at once (double effect). AI helm is never the local helm
//    player, so its Y is neutralized but not captured: AI loses elevation
//    while the toggle is ON (interim; toggle OFF restores it).
//    Pitch torque is about the ship's LOCAL right axis, same accel family
//    as roll: _maxYawAcc * turningModifier * 1.2. Direction: positive
//    rotation about +right moves the nose DOWN (Rx(+t): forward (0,0,1)
//    -> (0,-sin t, cos t)), so a positive (joystick-up) input applies
//    torque about -right: nose up. No game pitch channel exists (no pitch
//    field, no _maxPitchAcc anywhere), so the 1.2 multiplier is ours,
//    chosen to match roll's feel. Networked like roll: a second float
//    appended to the helm SerializeState payload after the roll float,
//    read in the DeserializeState postfix only if >= 4 bytes remain, so
//    old-format senders (v0.2.34, roll only) are read cleanly and a
//    v0.2.34 receiver just skips the extra float by length.
//    ELEVATION: while the toggle is ON, the helm joystick's puck drives
//    spring elevation (LocalElevation, v0.2.38/0.2.43, via
//    EffectiveElevation) — the game's own spring holds the ship's
//    current elevation when the factor reads 0 (it decays the correction
//    and damps vertical velocity to 0). Toggle OFF is vanilla: the puck
//    is gone, the original TrackPad drives elevation again, no pitch.
//    v0.2.35 is orientation-only: velocity stays horizontal (the game
//    zeroes forward.y) — the ship pitches but keeps flying flat until
//    v0.2.36 makes velocity follow the nose.
//
// 8. Velocity follows the nose (v0.2.36 — Cleo's plan: "throttle moving
//    forward moves the ship in that direction"). The original sets
//    velocity = horizontalForward * _forwardSpeed + the elevation-spring
//    vertical term, and — the trap — it first recomputes _forwardSpeed
//    from the HORIZONTAL projection of the velocity, which shrinks by
//    cos(pitch) every frame and is 0 at 90 degrees pitch, so a pitched
//    ship could never build climb speed. The prefix now also captures
//    the along-nose speed (via the real get_forwardSpeed accessor — the
//    field itself is inherited from BaseEngines under an obfuscated name
//    with no names.map entry, so the accessors are the verified route,
//    same lesson as yaw) and the horizontal projection the original is
//    about to recompute (mirroring its formula exactly). The postfix,
//    after the restore, corrects sCorr = sIn + (sOut - proj) — the
//    throttle integration's own delta for this frame, applied to the
//    along-nose speed — writes it back via set_forwardSpeed, and sets
//    velocity = full 3D forward * sCorr. At level flight proj == sIn,
//    so sCorr == sOut: vanilla bit-for-bit except the spring vertical
//    term, dropped deliberately — with elevationChangeFactor 0 (toggle
//    ON) the spring's job is to damp vertical velocity to 0, which would
//    fight every climb and dive; at level flight velocity.y is 0, i.e.
//    the ship holds its elevation, which is what the spring was doing
//    anyway. Reverse throttle (sCorr < 0) moves backward along the nose.
//    Same gates as the rest of the postfix; toggle OFF is vanilla.
//    A failed forwardSpeed read/write logs a one-time WARNING and the
//    rewrite is skipped (velocity stays vanilla horizontal) — never
//    silent, same rule as the yaw read.
//
// 9. In-mission sync (v0.2.37 — the mid-mission joiner fix, from the
//    18 Nov multiplayer audit). Flight3D.Enabled used to be assigned
//    ONLY in the briefing room (BriefingToggle refresh): a player who
//    joined after launch never ran that code, so their gate stayed OFF
//    — at helm they broadcast roll 0 / pitch 0, and worse, if they
//    became the controlling client via host migration
//    (NetworkSectorBody.NetworkHostMigration) their engine postfix
//    returned early on Enabled and the original zeroed pitch/roll and
//    restored horizontal velocity for the rest of the mission. Now the
//    same room prop "F3D" (same source of truth, host-written) is read
//    outside the briefing room too, in two places: once a second
//    in-mission from RollPatch.Update, and immediately from a postfix
//    on ConsoleShipInterface.ConsoleSerialize — the exact method where
//    the game assigns control (it sets IsControlledLocally = true and
//    every subsystem client's ControlledLocally = true on the client
//    that serializes the ship interface; ConsoleDeserialize does the
//    false side on receivers), so the new controlling client picks the
//    value up before its next BatchFixedUpdate, with no window where
//    3D flight dies. The sync never writes the prop: the host's click
//    and the briefing-room reset-to-OFF stay the only writers, and
//    host-only enforcement is untouched (UI-level, known soft spot,
//    out of scope). Gate semantics identical everywhere else: OFF is
//    vanilla. Logs once per mission that the sync is active (proof it
//    runs even when the value never changes) and on every change.
//
// 10. Helm joystick (v0.2.43 — replaced the helm buttons, v0.2.38-42;
//    v0.2.44: 7.5 cm across, hand-pose fix; v0.2.45: the buttons came
//    back as the toggle-OFF state — BUILT WRONG, Cleo 18 Nov: the four
//    buttons are ENTIRELY deprecated, in both toggle states; toggle OFF
//    is vanilla. v0.2.46: buttons deleted entirely, joystick only.
//    v0.2.47: the speed + steering readouts are RESTORED on the real UI
//    (the v0.2.44/45 hiding is removed — the clone must not show them,
//    but the REAL UI must keep them, Cleo's v0.2.46 live test); the
//    joystick MOVES to the ring/pause spot (left end of the chevron
//    strip, computed at runtime from the ring centre); the clone's
//    fade-in overlay is stripped (press/hover glow + elevation marks).
//    One clone of the game's own Steering Track Pad at the ring spot.
//    Up/down = spring elevation, left/right = roll,
//    analog; the puck recentres on release. The clone keeps its
//    TrackPadInteraction (the input handler + puck driver) but CANNOT
//    steer: the original feeds OnSteeringValueChanged through one
//    runtime-only wiring (ConsoleHelm.Start adds
//    _steering.OnValueChanged), which a runtime clone does not inherit
//    — verified in the log, with RemoveAllListeners as belt and
//    braces. A deflected puck wins over the arrow keys for roll; a
//    centred puck defers to them. Puck Y sets LocalElevation, feeding
//    the section 11 spring; the 3D MOVE UP/DOWN keys are a second
//    source for the same field (v0.2.68). A remote helm's joystick
//    arrives via a third networked helm-console float (after pitch,
//    same length guard). The face is a stand-in: Cleo is modelling his own
//    joystick mesh, and the swap is local to HelmJoystick.cs (see the
//    SWAP POINT note there). The elevation spring itself is
//    section 11 (v0.2.42): the v0.2.38 wiring — prefix writes
//    LocalElevation into the engine's elevationChangeFactor and the
//    postfix keeps the spring's vertical velocity on top of the
//    nose-following velocity — JITTERED live (Cleo, 18 Nov): the game's
//    spring reads velocity.y as its state, and once velocity follows
//    the nose that value is the nose climb + the spring term mixed, so
//    the spring damps the climb and the postfix re-adds the spring
//    term, a coupled loop every frame. Section 11 reimplements the
//    spring with its own state. On release the ship stopped climbing
//    dead (a hard stop) under the old wiring; under section 11 the
//    release decays smoothly, like the original spring.
//    Placement (v0.2.47): the joystick sits on the ring — the ring
//    centre (1.4993, 49.6519, -1.3869, Unity coords, from the verified
//    pre-bake) is run through the live canvas transform at runtime,
//    with the direct-world vs via-GO-766 candidates logged and the
//    nearer to the canvas winning. The live test is the judge.
//
// 11. Elevation spring, reimplemented (v0.2.42 — Cleo: "reimplement
//    the one from the original joystick, but with our local space
//    rotation fix"). The ORIGINAL spring (SimpleEngineClient.
//    BatchFixedUpdate, decompiled 18 Nov, research
//    SimpleEngineClient-BatchFixedUpdate.txt) is a damped spring on
//    the ship's height, and its smoothing is inherent: the vertical
//    velocity vy is a STATE variable, integrated semi-implicitly
//    each FixedUpdate —
//      heightM = craft.systemTransform.Position.y / UnitToMeterScale
//      halfRange = (sector.MaxElevation - sector.MinElevation) / 2
//      elevation = clamp(heightM / halfRange, -1, 1)
//      target = factor * halfRange, clamped by headroom to the
//        sector ceiling/floor (factor > 0: min(a, b); factor < 0:
//        max(a, b2); factor 0: 0)
//      if (|vy| < 0.003 or elevation == sign(vy)) vy = 0  (deadband +
//        limit stop at the ceiling/floor)
//      vy += (PosSpringForce * target - PosSpringDamp * vy) * dt
//      velocity = horizontalForward * speed + up * vy
//    A step in the factor (the joystick puck) gives a smooth
//    second-order response — that is the smoothing Cleo remembers.
//    WHY IT CANNOT RUN AS-IS under 3D flight: the game's spring reads
//    velocity.y as its state, and in vanilla that IS purely the spring
//    (the forward part has y = 0). Since v0.2.36 velocity follows the
//    nose, velocity.y is nose-climb + spring mixed, so the game's
//    damping fights the climb and the v0.2.38 postfix re-adds the spring
//    term on top — the coupled loop Cleo saw as jitter. There is no
//    separate state to keep clean; the spring's state IS velocity.y.
//    So the patch owns the spring: IntegrateElevSpring() runs the
//    ORIGINAL law above, with the game's own constants (_posSpringForce
//    / _posSpringDamp, read off the engine) and the same target /
//    headroom math (sector bounds + height read off the craft's
//    systemTransform/sector — all real metadata names, proven by the
//    e42 xref dumps), but integrated into our OWN state variable
//    ElevSpringVy, never from velocity.y. The game's spring is idled:
//    the prefix forces elevationChangeFactor to 0 while the toggle is
//    ON (the steering prefix already neutralizes Y to 0.5, so the
//    original would write 0 anyway when steering fires; the explicit
//    write covers frames where it doesn't), so its output — which the
//    postfix overwrites — can never fight anything; its `elevation`
//    field is still written by the original, so the helm elevation
//    display keeps working. The postfix applies our spring along the
//    ship's LOCAL up: velocity = forward * sCorr + localUp *
//    ElevSpringVy. At level flight localUp == worldUp, so the
//    behaviour is the original spring exactly; rolled/pitched the
//    climb follows the ship's up (the v0.2.34 local-space principle).
//    Release: factor 0 makes the target 0, so ElevSpringVy decays
//    exponentially (damping only) — the original spring's smooth
//    release, not the v0.2.38 hard stop. Gates: controlling client
//    only (!isKinematic), toggle ON; warp/impulse zeroes the state
//    (the original zeroes velocity there). The spring state lives on
//    the controlling client; a remote helm's joystick arrives as the
//    networked float and drive it there, so host migration restarts
//    it from 0 (a smooth restart). If the sector/height read fails,
//    the last known half-range stands and the headroom clamp is
//    skipped for that frame (logged once); if the constants read
//    fails, fallback force/damp stand (logged once). Never silent.
//
// Known limits (v0.2.0)
// ---------------------
// - Bank display (v0.2.32): after the local-space yaw fix, UpdateBank's
//   cosmetic bank reads ~0 during rolled turns (it uses world-Y angular
//   velocity); level-flight banking is unchanged. Optional follow-up:
//   use local-up angular velocity there.
//   the toggle is ON is on the helm joystick (puck up/down, section
//   11): the steering joystick's Y is pitch now. Toggle OFF restores
//   vanilla elevation.
// - Mixed-version crews: a client without this plugin reads the helm state
//   fine (the extra float is skipped by length), but a client WITH it
//   reading an old-format sender just sees roll 0. Everyone in a crew runs
//   the same plugin set anyway, same as the Revival mod itself.
// - The turning modifier is read off the engine facade the same way the
//   game's own client yaw code reads it. On a remote (non-host) client the
//   server may never have computed it, in which case it reads 0 and we
//   fall back to 1.0 (yaw's own physics torque is unscaled there too).
//   The effective accel is logged, so the log shows which case applied.
// - The ROLL LEFT / ROLL RIGHT row labels are plain text, not localized
//   strings; they stay English if the language changes.
//
// Logging: BepInEx log AND roll-patch.log next to this DLL. Network
// roll/pitch/elevation log on change; failed resolves log one-time
// WARNINGs, never silently. The per-frame roll/pitch/yaw/elevation
// sampling lines from v0.2.32-36 were removed in v0.2.67 — they were
// diagnostic-only, and the live behaviour they proved (velocity
// follows the nose, roll/pitch hold) is settled.
//
// Uninstall: delete RollPatch.dll from BepInEx/plugins. Nothing permanent.
//
// v0.1.2: (1) H/J inverted — H rolls right, J rolls left. (2) Roll
// acceleration now tracks engine power: _maxYawAcc * turningModifier * 1.2,
// where turningModifier is the power-allocation modifier yaw's max rate
// uses (currentMaxYaw = maxYaw * turningModifier). (3) Helm-only gating:
// roll is accepted only from the player seated at helm, using the game's
// own ConsoleBase.IsValidForHotKeyInput, plus a solo fallback (only human
// aboard + helm AI-crewed) so solo play still works — in solo the local
// player sits at the captain's chair, not helm.
// v0.1.3: solo fallback removed at Cleo's ruling — the helm gate is now
// the game's own check only, identical in solo and multiplayer. Pressing
// H/J from the captain's chair in solo logs "roll input ignored" and
// does nothing; sit in helm to roll.
// v0.2.0: H/J unhardcoded — Roll Left / Roll Right are real bindings in
// the game's KEYBINDINGS menu (HELM tab, page 3 since v0.2.1), defaults
// Left Arrow = Roll Left, Right Arrow = Roll Right (H/J before v0.2.68;
// a saved H/J migrates once — see RollBindings.MigrateRollKeysToArrows).
// v0.2.68 adds 3D MOVE UP / DOWN (Up/Down Arrow): keyboard spring
// elevation while the toggle is ON, inert while OFF. The game's binding
// arrays are extended 19 -> 23 slots at runtime (see RollBindings.cs);
// bindings persist through the game's own PlayerPrefs store and RESET
// KEYBINDS restores the arrow keys.
// v0.2.15: the roll boxes are injected only for the duration of the
// game's own availability rebuild. This avoids changing the one-time
// pause-menu gather or driving the hand system from Update.
// v0.2.28: the briefing-room "3D MOVEMENT" toggle (host-only, per
// lobby) and the single Flight3D.Enabled gate it drives. Roll checks the
// gate at every point it can act (Update, EffectiveRoll, the
// BatchFixedUpdate restore+torque, and the network broadcast); the
// keybind menu stays always available and only the effect is gated.
// With the toggle OFF the code is a no-op and the game is vanilla.
// See Flight3D.cs (the flag + room-prop transport) and BriefingToggle.cs.
// v0.2.35: joystick Y becomes pitch (orientation only — velocity still
// follows the horizontal forward until v0.2.36). Pitch torque about the
// local right axis, _maxYawAcc * turningModifier * 1.2, nose up for
// joystick up; helm-gated capture, networked like roll; elevation is
// driven by the helm joystick puck while the toggle is ON.
// v0.2.36: velocity follows the nose — throttle forward moves the ship in
// the direction the nose points. Prefix captures the along-nose speed and
// the horizontal projection the original is about to recompute; postfix
// corrects sCorr = sIn + (sOut - proj), writes it back via
// set_forwardSpeed, and sets velocity = full 3D forward * sCorr. At level
// flight this is vanilla bit-for-bit except the dropped spring vertical
// term (which would fight every climb); the ship holds elevation level.
// v0.2.37: in-mission sync — the mid-mission joiner fix (18 Nov
// multiplayer audit). Flight3D.Enabled is now also read from the room
// prop "F3D" outside the briefing room: once a second in-mission from
// Update, and immediately on ConsoleShipInterface.ConsoleSerialize (the
// moment this client becomes the controlling client, host migration
// included). Same source of truth, same gate semantics, never writes
// the prop; the host's click and the briefing-room reset stay the only
// writers. Logs once per mission that the sync is active, and on every
// change.
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using HarmonyLib;
using Sector;
using Sector.Spacecraft.Subsystems;
using SVR.Network;
using StbcRevival;
using UnityEngine;

namespace Flight3D.RollPatch
{
        public class RollPatch
    {
        // Roll acceleration = _maxYawAcc * turningModifier * this.
        // 1.2 means roll accelerates 20% harder than yaw at the same power.
        // Cleo's call (17 Nov 2026): tie roll to engine power, then bump it.
        internal const float RollPowerMultiplier = 1.2f;
        // v0.2.35: pitch acceleration = _maxYawAcc * turningModifier * this.
        // Same 1.2 as roll — no game pitch accel exists to read, so pitch
        // matches roll's feel by construction. Positive input = nose up.
        internal const float PitchPowerMultiplier = 1.2f;
        // A networked roll value older than this is treated as released.
        private const float NetworkRollTimeoutSec = 1.5f;
        // v0.2.37: how often the in-mission room-prop sync runs (Update).
        private const float InMissionSyncEverySec = 1f;
        // How often to check whether the keybind menu exists yet.
        private const float MenuPollEverySec = 1f;
        // ...and how often once every live menu has its rows.
        private const float MenuSettledPollEverySec = 15f;

        // --- shared state, read by the Harmony patches ---------------------
        internal static float LocalRoll;            // -1..1, this machine's roll input
        internal static float NetworkRoll;          // -1..1, from a remote helm
        internal static DateTime NetworkRollSeen = DateTime.MinValue;
        // v0.2.35: pitch, same shape as roll. +1 = joystick up = nose up.
        internal static float LocalPitch;           // -1..1, this machine's pitch input
        internal static float NetworkPitch;         // -1..1, from a remote helm
        internal static DateTime NetworkPitchSeen = DateTime.MinValue;
        // v0.2.38: helm-joystick elevation, same shape as roll/pitch.
        // v0.2.43: the joystick replaced the buttons; v0.2.46: the
        // buttons are deleted entirely (Cleo: deprecated in both
        // toggle states). The joystick is the only helm control.
        // v0.2.68: the 3D MOVE UP/DOWN keys feed the same field (see
        // Update — a deflected puck wins, a centred puck defers).
        // +1 = puck up (climb) / Up Arrow, -1 = puck down (descend) / Down Arrow.
        internal static float LocalElevation;       // -1..1, this machine's elevation input (puck or 3D MOVE keys)
        internal static float NetworkElevation;     // -1..1, from a remote helm's joystick
        internal static DateTime NetworkElevationSeen = DateTime.MinValue;
        // v0.2.42: patch-owned elevation spring state (section 11).
        // The game's spring reads velocity.y as its state, polluted
        // once velocity follows the nose — so the patch integrates its
        // own state with the original law and constants.
        internal static float ElevSpringVy;            // m/s along local up, integrated state
        // Sideways movement (15 Dec 2026): the 3D MOVE UP / DOWN spring's
        // twin along the ship's own right. Keys only ([Flight3D]
        // StrafeLeftKey / StrafeRightKey, Q / E): hold to slide sideways
        // with no turn, let go and it eases to a stop. Same force and
        // damping as up / down, so the same top speed and feel; no height
        // limits apply to it. + is to the ship's right.
        internal static float LocalStrafe;             // -1..1, this machine's strafe keys
        internal static float NetworkStrafe;           // -1..1, from a remote helm
        internal static DateTime NetworkStrafeSeen = DateTime.MinValue;
        internal static float StrafeSpringVx;          // m/s along local right, integrated state
        private static float _lastNetworkStrafeLogged = float.NaN;
        private static bool _strafeLogged;
        internal static float ElevSpringForce = 0.01f; // PosSpringForce, read off the engine; fallback
        internal static float ElevSpringDamp = 1f;     // PosSpringDamp, read off the engine; fallback
        internal static bool ElevSpringConstantsKnown;
        internal static float ElevHalfRange = 500f;    // last known sector half-height (m); fallback
        internal static bool ElevSectorKnown;
        internal static SimpleEngineClient PlayerEngine;
        internal static SectorBody PlayerCraft;
        internal static Rigidbody PlayerRb;
        internal static float MaxYawAcc = 10f;     // read from the ship; fallback if unreadable
        internal static bool MaxYawAccKnown;
        internal static float TurningMod = 1f;      // engine-power turning modifier; refreshed in FixedUpdate
        internal static bool TurningModKnown;
        internal static object CachedFacade;        // the engine's SimpleEngine facade (ICIOFECOJKP)
        internal static Quaternion CapturedRotation = Quaternion.identity;
        internal static bool CapturedValid;
        // v0.2.166 (step 13): warp/impulse state, read ONCE per
        // BatchFixedUpdate tick by the prefix and shared with the
        // postfix + the elevation spring — the old code ran the
        // same 4-Traverse chain twice per tick (prefix spring +
        // postfix gate). Set only by the prefix, after the
        // player-engine gate; consumed only inside the same tick.
        internal static bool CapturedWarping;
        internal static float CapturedYaw;      // the engine's yaw input (-1..1), captured in the prefix
        internal static bool YawReadWarned;     // one-time WARNING already logged for a failed yaw read
        internal static bool YawReadConfirmed;  // one-time confirmation logged for a live nonzero yaw read
        // v0.2.36: the along-nose speed + the horizontal projection the
        // original is about to recompute, for the velocity-follows-nose
        // correction in the postfix. CapturedForwardValid is false when
        // the forwardSpeed read failed — the rewrite is then skipped.
        internal static float CapturedForwardSpeed;
        internal static float CapturedForwardProj;
        internal static bool CapturedForwardValid;

        private static bool _leftHeld;
        private static bool _rightHeld;
        private static bool _upHeld;
        private static bool _downHeld;
        private static bool _helmGateLogged;
        private static float _menuPollTimer;
        // v0.2.37: in-mission sync state (mid-mission joiner fix).
        private static float _inMissionSyncTimer;
        private static bool _inMissionSyncLogged;
        private static float _lastTurningModLogged = float.NaN;
        // v0.2.166 (step 7): 0.5 s cache — turningModifier only
        // changes with crew/power allocation; the old code ran a
        // Traverse property read every physics tick.
        private static float _turningModNextAt = 0f;
        private static float _lastNetworkRollLogged = float.NaN;
        private static float _lastNetworkPitchLogged = float.NaN;
        private static float _lastNetworkElevationLogged = float.NaN;

        internal static void LogLine(string line)
        {
            MergedLog.Roll(line);
        }

        private static void WriteLog(string line)
        {
            MergedLog.Roll(line);
        }

        private static Harmony _harmony;
        private static MethodInfo _setMeshTarget;
        private static bool _setMeshHooked;

        private static void SetMeshHook()
        {
            bool want = Flight3D.Enabled;
            if (want == _setMeshHooked || _harmony == null || _setMeshTarget == null) return;
            _setMeshHooked = want;
            try
            {
                var prefix = typeof(OriginalTrackPadDisplay).GetMethod(nameof(OriginalTrackPadDisplay.CanvasRenderer_SetMesh_Prefix), BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
                if (want) _harmony.Patch(_setMeshTarget, prefix: new HarmonyMethod(prefix));
                else _harmony.Unpatch(_setMeshTarget, prefix);
                WriteLog("orig trackpad: CanvasRenderer.SetMesh prefix " + (want ? "applied (3D MOVEMENT on)." : "removed (3D MOVEMENT off)."));
            }
            catch (Exception e)
            {
                WriteLog("WARNING: CanvasRenderer.SetMesh prefix could not be " + (want ? "applied" : "removed") + " (" + e.Message + ").");
            }
        }

        internal static void Register(Harmony harmony)
        {
            // v0.2.0: extend the game's binding store first, so the menu
            // rows and the roll reads both see the longer arrays.
            RollBindings.ExtendStore();

            int patched = 0;
            CanvasProbe.Patch(harmony); // timing only; not counted below

            // v0.2.65: CanvasRenderer.SetMesh is the final submission choke
            // point for a ConsoleHelm heading-value rebuild. Its prefix has
            // an exact renderer identity gate, so no other UI mesh is
            // inspected or changed.
            var canvasSetMesh = AccessTools.Method(typeof(CanvasRenderer), "SetMesh", new Type[] { typeof(Mesh) });
            if (canvasSetMesh == null)
            {
                WriteLog("ERROR: CanvasRenderer.SetMesh(Mesh) not found; original TrackPad heading may briefly flicker on a value update.");
            }
            else
            {
                // Not applied here any more (30 Nov 2026): every UI mesh in
                // the game goes through CanvasRenderer.SetMesh, and this
                // prefix exists for one heading number in 3D mode. It is put
                // on when 3D MOVEMENT comes on and taken off when it goes
                // off (SetMeshHook, from Tick), so a game that never uses 3D
                // never has it. Counted as hooked: the target was found.
                _harmony = harmony;
                _setMeshTarget = canvasSetMesh;
                patched++;
            }

            var batchFixedUpdate = AccessTools.Method(typeof(SimpleEngineClient), "BatchFixedUpdate");
            if (batchFixedUpdate == null)
            {
                WriteLog("ERROR: SimpleEngineClient.BatchFixedUpdate not found; roll will not work.");
            }
            else
            {
                harmony.Patch(batchFixedUpdate,
                    prefix: new HarmonyMethod(typeof(EnginePatches), nameof(EnginePatches.BatchFixedUpdate_Prefix)),
                    postfix: new HarmonyMethod(typeof(EnginePatches), nameof(EnginePatches.BatchFixedUpdate_Postfix)));
                patched++;
            }

            // ConsoleHelm.SerializeState / DeserializeState are the obfuscated
            // overrides LLNHLNENAAE / PMJDLIMBHEH (see names.map).
            var serializeState = AccessTools.Method(typeof(ConsoleHelm), "LLNHLNENAAE");
            if (serializeState == null)
            {
                WriteLog("ERROR: ConsoleHelm.SerializeState (LLNHLNENAAE) not found; multiplayer helm roll will not work.");
            }
            else
            {
                harmony.Patch(serializeState,
                    postfix: new HarmonyMethod(typeof(HelmStatePatches), nameof(HelmStatePatches.SerializeState_Postfix)));
                patched++;
            }

            var deserializeState = AccessTools.Method(typeof(ConsoleHelm), "PMJDLIMBHEH");
            if (deserializeState == null)
            {
                WriteLog("ERROR: ConsoleHelm.DeserializeState (PMJDLIMBHEH) not found; multiplayer helm roll will not work.");
            }
            else
            {
                harmony.Patch(deserializeState,
                    prefix: new HarmonyMethod(typeof(HelmStatePatches), nameof(HelmStatePatches.DeserializeState_Prefix)),
                    postfix: new HarmonyMethod(typeof(HelmStatePatches), nameof(HelmStatePatches.DeserializeState_Postfix)));
                patched++;
            }

            // v0.2.35: joystick Y becomes pitch. OnSteeringValueChanged is
            // the single choke point every steering source funnels through
            // (joystick, hotkeys, VR trackpad/buttons, AI helm, and the
            // network mirror via _steering.AxisValue). Real method name,
            // no obfuscation. The prefix captures Y as pitch and
            // neutralizes it so the original writes elevationChangeFactor
            // = 0; see SteeringPatches for the helm gate and the
            // why-not-helm-only neutralize.
            var onSteering = AccessTools.Method(typeof(ConsoleHelm), "OnSteeringValueChanged");
            if (onSteering == null)
            {
                WriteLog("ERROR: ConsoleHelm.OnSteeringValueChanged not found; joystick Y will stay elevation, no pitch.");
            }
            else
            {
                harmony.Patch(onSteering,
                    prefix: new HarmonyMethod(typeof(SteeringPatches), nameof(SteeringPatches.OnSteeringValueChanged_Prefix)));
                patched++;
            }

            // The pause-menu list is gathered only once, before the
            // KeybindUI creates our runtime rows. Do not alter that gather:
            // inject the rows only around each native availability rebuild.
            var handAnimatorType = AccessTools.TypeByName("HandAnimator");
            // RebuildAvailableInteractions is private and obfuscated in the
            // live assembly. BatchUpdate is the stable public wrapper that
            // calls it when the native changed flag is set.
            var handBatchUpdate = handAnimatorType != null
                ? AccessTools.Method(handAnimatorType, "BatchUpdate") : null;
            if (handBatchUpdate == null)
            {
                WriteLog("ERROR: HandAnimator.BatchUpdate not found; roll key boxes cannot join the hand target list.");
            }
            else
            {
                harmony.Patch(handBatchUpdate,
                    prefix: new HarmonyMethod(typeof(RollBindings), nameof(RollBindings.HandAnimator_Rebuild_Prefix)),
                    postfix: new HarmonyMethod(typeof(RollBindings), nameof(RollBindings.HandAnimator_Rebuild_Postfix)));
                // v0.2.167 (b): a second postfix on the same
                // target - the SphereMap clone-hand inject. Same
                // BatchUpdate hook, no new patch target (the
                // count above stays 15). It runs after the
                // rebuild and feeds the live grid/arrow clones
                // through the game's own GBNAFACIFDJ(List), so
                // they join the built available array the offer
                // alone can never reach.
                harmony.Patch(handBatchUpdate,
                    prefix: new HarmonyMethod(typeof(SphereMap), nameof(SphereMap.HandAnimator_BatchUpdate_Prefix)),
                    postfix: new HarmonyMethod(typeof(SphereMap), nameof(SphereMap.HandAnimator_BatchUpdate_Postfix)));
                patched++;
            }

            // No postfix on HandAnimator.BatchUpdate from this file except
            // the RollBindings rebuild bridge above (one normal rebuild,
            // no state writes) — never overwrite the animator's
            // _wristPosition every frame; it corrupts the hand state
            // machine (v0.2.51 live test).

            var handDown = handAnimatorType != null ? AccessTools.Method(handAnimatorType, "OnDown") : null;
            if (handDown == null)
            {
                WriteLog("ERROR: HandAnimator.OnDown not found; roll key clicks cannot be bridged to their Unity Buttons.");
            }
            else
            {
                harmony.Patch(handDown,
                    postfix: new HarmonyMethod(typeof(RollBindings), nameof(RollBindings.HandAnimator_OnDown_Postfix)));
                patched++;
            }

            // v0.2.0: add the ROLL LEFT / ROLL RIGHT rows to the game's
            // KEYBINDINGS menu (prefix on KeybindUI.Awake, before it builds
            // its entries) and re-apply our defaults after any ResetKeys.
            var keybindAwake = AccessTools.Method(typeof(UI.KeybindUI), "Awake");
            if (keybindAwake == null)
            {
                WriteLog("ERROR: UI.KeybindUI.Awake not found; roll keybind rows will not be added.");
            }
            else
            {
                harmony.Patch(keybindAwake,
                    prefix: new HarmonyMethod(typeof(RollBindings), nameof(RollBindings.KeybindUI_Awake_Prefix)));
                patched++;
            }

            // KeybindUI only activates/deactivates page GameObjects. Unlike
            // the other pause-menu controls, that transition does not always
            // notify HandAnimator, so its available list can remain stale.
            // Ask for one normal rebuild after each actual page selection.
            // Verified against keybindui-type-all.txt. "SelectPage" is the
            // decompiler alias; FPEMMFNBDPJ is the real metadata name.
            var selectPage = AccessTools.Method(typeof(UI.KeybindUI), "FPEMMFNBDPJ");
            if (selectPage == null)
            {
                WriteLog("ERROR: UI.KeybindUI.SelectPage not found; roll key boxes may not refresh when Helm page 3 opens.");
            }
            else
            {
                harmony.Patch(selectPage,
                    postfix: new HarmonyMethod(typeof(RollBindings), nameof(RollBindings.KeybindUI_SelectPage_Postfix)));
                patched++;
            }

            var resetKeys = AccessTools.Method(typeof(SVR.GJDABPJJLBF), "ResetKeys");
            if (resetKeys == null)
            {
                WriteLog("ERROR: Inputs.ResetKeys not found; RESET KEYBINDS will clear the roll bindings.");
            }
            else
            {
                harmony.Patch(resetKeys,
                    postfix: new HarmonyMethod(typeof(RollBindings), nameof(RollBindings.ResetKeys_Postfix)));
                patched++;
            }

            // v0.2.33: rotate the viewscreen target bracket (reticle +
            // distance text) with the ship. BatchLateUpdate is the
            // game's own per-frame marker placement; the postfix only
            // re-orients live markers with the targeting camera's up.
            var batchLateUpdate = AccessTools.Method(typeof(UI.ViewscreenTargetingDisplay), "BatchLateUpdate");
            if (batchLateUpdate == null)
            {
                WriteLog("ERROR: UI.ViewscreenTargetingDisplay.BatchLateUpdate not found; viewscreen target text will stay world-up.");
            }
            else
            {
                harmony.Patch(batchLateUpdate,
                    postfix: new HarmonyMethod(typeof(ViewscreenTargetingPatches), nameof(ViewscreenTargetingPatches.BatchLateUpdate_Postfix)));
                patched++;
            }

            // v0.2.208: phaser keybind — the stock hotkey routes through
            // a hand interaction that is never assigned, so the key
            // never fires. Prefix calls FirePhasers() directly on the
            // press edge; the FIRE button path is untouched.
            var tacBatchLateUpdate = AccessTools.Method(typeof(ConsoleTactical), "BatchLateUpdate");
            if (tacBatchLateUpdate == null)
            {
                WriteLog("ERROR: ConsoleTactical.BatchLateUpdate not found; phaser keybind will stay broken.");
            }
            else
            {
                harmony.Patch(tacBatchLateUpdate,
                    prefix: new HarmonyMethod(typeof(TacKeybindPatches), nameof(TacKeybindPatches.BatchLateUpdate_Prefix)));
                patched++;
            }

            // v0.2.197 (3D escape vector): the impulse direction
            // POLCIGDAIKK.FCEHMOCKECG is a flat yaw-only vector
            // (AngleAxis(course, up) * forward), but the ready gate
            // dots it with the ship's forward in 3D - so any pitch
            // breaks alignment even when yaw is right. The postfix
            // returns the game's own normalized 3D direction to the
            // impulse landing point (JAODCJIHCMJ) when the toggle is
            // ON and a course is plotted; otherwise the original
            // flat value is untouched. Warp is already 3D and is
            // not patched. Threshold 0.94 is unchanged.
            var impulseDirType = AccessTools.TypeByName("Sector.Spacecraft.POLCIGDAIKK");
            var impulseDirGetter = impulseDirType == null ? null : AccessTools.PropertyGetter(impulseDirType, "FCEHMOCKECG");
            if (impulseDirGetter == null)
            {
                WriteLog("ERROR: Sector.Spacecraft.POLCIGDAIKK.FCEHMOCKECG not found; impulse will stay flat 2D.");
            }
            else
            {
                harmony.Patch(impulseDirGetter,
                    postfix: new HarmonyMethod(typeof(EscapeVectorPatches), nameof(EscapeVectorPatches.ImpulseDirection_Postfix)));
                patched++;
            }

            // v0.2.37: the host-migration hook. ConsoleShipInterface.
            // ConsoleSerialize is where the game assigns control: it sets
            // IsControlledLocally = true and every subsystem client's
            // ControlledLocally = true on the client that serializes the
            // ship interface (ConsoleDeserialize does the false side on
            // receivers). When the master leaves mid-mission, the new
            // owner starts serializing — this postfix runs at that exact
            // moment, before the next BatchFixedUpdate, so the new
            // controlling client picks up the room's F3D value with no
            // window where its postfix returns early on Enabled and the
            // original snaps the ship level. Postfix only: it never
            // touches the serialization stream, it only reads the room
            // prop and maybe flips the local gate. ConsoleDeserialize is
            // deliberately NOT patched: receivers get the value from the
            // 1 Hz in-mission sync within a second, and nothing breaks
            // for a non-controller inside that second.
            var shipInterfaceSerialize = AccessTools.Method(typeof(ConsoleShipInterface), "ConsoleSerialize");
            if (shipInterfaceSerialize == null)
            {
                WriteLog("ERROR: ConsoleShipInterface.ConsoleSerialize not found; the host-migration sync will not run (the 1 Hz in-mission sync is the backstop).");
            }
            else
            {
                harmony.Patch(shipInterfaceSerialize,
                    postfix: new HarmonyMethod(typeof(ShipInterfacePatches), nameof(ShipInterfacePatches.ConsoleSerialize_Postfix)));
                patched++;
            }

            // v0.2.71 (Phase 0, map diag): log the NavMap geometry once
            // per mission session so the sphere centre + radius can be
            // picked from real numbers. Toggle-independent measurement,
            // no behaviour change — the postfix only reads and logs.
            var navMapBatchUpdate = AccessTools.Method(typeof(NavMap), "BatchUpdate");
            if (navMapBatchUpdate == null)
            {
                WriteLog("ERROR: NavMap.BatchUpdate not found; map-diag measurements will not run.");
            }
            else
            {
                harmony.Patch(navMapBatchUpdate,
                    postfix: new HarmonyMethod(typeof(MapDiag), nameof(MapDiag.NavMap_BatchUpdate_Postfix)));
                patched++;
            }

            // v0.2.173 (mode-signal probe, LOGGING ONLY): Harmony
            // prefixes on MapBase.StartFloatingMode /
            // StopFloatingMode. The decompile proves these are the
            // ICON-HOVER float (MapIcon.OnPointerEntered /
            // OnPointerExited), NOT the LOCAL/IMPULSE/WARP mode
            // switch - the prefixes exist to catch them firing
            // (or not) across a mode flip, so the flight can rule
            // the float state in or out as the signal. The 1 Hz
            // member dump itself lives in SphereMap.ModeProbeTick
            // (Tick's 1 Hz section); these prefixes are only the
            // event half of the probe.
            var startFloating = AccessTools.Method(typeof(MapBase), "StartFloatingMode");
            if (startFloating == null)
            {
                WriteLog("ERROR: MapBase.StartFloatingMode not found; mode probe prefixes will not run.");
            }
            else
            {
                harmony.Patch(startFloating,
                    prefix: new HarmonyMethod(typeof(SphereMap), nameof(SphereMap.MapBase_StartFloatingMode_Prefix)));
                patched++;
            }
            var stopFloating = AccessTools.Method(typeof(MapBase), "StopFloatingMode");
            if (stopFloating == null)
            {
                WriteLog("ERROR: MapBase.StopFloatingMode not found; mode probe prefixes will not run.");
            }
            else
            {
                harmony.Patch(stopFloating,
                    prefix: new HarmonyMethod(typeof(SphereMap), nameof(SphereMap.MapBase_StopFloatingMode_Prefix)));
                patched++;
            }

            // Re-apply our arrow-key defaults at boot too: InputManager.Start runs
            // LoadKeys/ResetKeys before the menu ever opens, and at that
            // point our slots did not exist yet (ApplyRollDefaults guards
            // the array length, so the pre-extension call is a no-op).
            RollBindings.ApplyRollDefaults();

            // v0.2.28: the briefing-room "3D MOVEMENT" toggle (host-only,
            // per lobby) and the single Flight3D.Enabled gate it drives.
            patched += BriefingToggle.Patch(harmony);
            patched += BriefingCards.Patch(harmony);

            // v0.2.233-merge (29 Nov 2026): patched counts patch CALLS
            // (23). Two targets are patched twice
            // (ConsoleBriefingRoom.Start + BatchUpdate, once each by
            // BriefingToggle and BriefingCards), so distinct targets
            // are 21 — log the distinct count, not the call count.
            int distinctTargets = patched - 2;

            WriteLog("roll-patch merged into StbcRevival 0.8.5 (ex v0.2.233) loaded. " + distinctTargets + "/21 patch targets hooked. "
                + "Roll Left = " + RollBindings.DefaultRollLeft + ", Roll Right = " + RollBindings.DefaultRollRight
                + ", 3D Move Up = " + RollBindings.DefaultMoveUp + ", 3D Move Down = " + RollBindings.DefaultMoveDown
                + " (rebind in KEYBINDINGS > HELM, page 3). Sit in helm to roll. "
                + "Joystick Y = pitch (nose up/down, holds) while the toggle is ON; throttle forward moves the ship in the direction the nose points. "
                + "The helm joystick (TrackPad clone ON THE RING at the pause spot) drives roll left/right and spring elevation up/down while ON; "
                + "the four helm buttons are entirely deprecated (never present, either toggle state). "
                + "The speed readout and the STEERING label + heading number stay visible on the real UI in BOTH toggle states (the clone's copies are stripped). "
                + "Chevrons: hide+copy — toggle ON hides GO 766's renderer and shows the pre-baked edited mesh copy (ring at the pause spot); toggle OFF restores the original. "
                + "3D MOVEMENT toggle in the briefing room (host only) enables roll, pitch, velocity-follows-nose, local-space yaw and viewscreen bracket rotation for the lobby; OFF is vanilla. "
                + "Mid-mission joiners pick the toggle up in-mission (1 Hz room-prop sync, plus immediately on becoming the controlling client). "
                + "Sphere map (Phase 1): the 3D sphere renders above the helm console while the toggle is ON in LOCAL mode (shell + reference plane + centre ship + lat/long grid and ring lines overtop + faint outer glow, no contacts yet); the grid rotates with the ship's yaw + pitch; the grid lines fade to 25% at the centre, full at the rim (fresnel, sphere lines only — the disc and its rings are untouched); the old flat 2D map's visuals are hidden while ON in LOCAL mode (its logic still runs) and restored when OFF or in IMPULSE/WARP; the sphere hides in IMPULSE/WARP too (LOCAL map only, Cleo's ruling); sphere sits +9.4 cm above the helm screen (hardcoded, Cleo tuned); OFF is vanilla. "
                + "Phase 2 Step 1 mode gating: the sphere is meant to show only on the LOCAL map and hide on the impulse/warp maps — the live test proved the mode signal never resolves (the InFlatMode lookup on MapBase returns null, so the gate assumes LOCAL); behaviour is unchanged from v0.2.85 until the signal is found. "
                + "Phase 2 Step 1b signal probe: this build only logs — it probes NavMap.InFlatMode, the get_InFlatMode methods, a member dump of MapBase/NavMap, the mode buttons, and candidate field values across a LOCAL -> IMPULSE -> WARP -> LOCAL cycle, so the real signal can be wired in next. "
                + "Phase 2 Step 4 entities on the sphere (placeholders): pooled markers keyed by Body (one per BodyInfos entry, own ship excluded), positions from Body.systemTransform per frame with the 180 deg rotation about Y (v0.2.93 mirror fix — negating local.z alone was a reflection that swapped left/right), lerped at 12/s, drop lines + plane dots in fixed #80c1d9 down to the reference plane, sensor-gated to the flat map's set; grid lines moved to queue 3102 and rings to 3103 so markers (3101, opaque, depth-writing) sit atop the shell/disc and inside the lines sphere. Step 5 model clone is still blocked on icon data."
                + "Mirror fix (v0.2.93, Cleo's breakthrough 19 Nov): the map was mirrored — a target on the right out the window showed on the left of the disc, while front/back was correct and the ship faced forward (that rules out a vertical flip); the cause was the marker path negating local.z alone, which is a reflection. The path now negates local.x AND local.z, a 180 deg rotation about Y, so left/right match the player's view. "
                + "Yaw offset SETTLED (v0.2.94): Cleo live-tested the v0.2.93 mirror fix with the N/M tuning tool live, pressed nothing, and said \"perfect now!\" (19 Nov ~19:26 EST) — so the settled helm offset is +20.75 deg (tactical -20.75 deg, mirror), hard-coded as the constant; the MAP YAW readout, the N/M binds and the per-press log lines are REMOVED in this build. "
                + "Phase 2 Step 4 rotation offset (v0.2.89, SIGN FIXED in v0.2.91): the sphere root is rotated by the per-station yaw offset, helm +20.75 deg (magnitude measured by Cleo in Blender, 19 Nov; the v0.2.89 value was -20.75 deg, the wrong sign — the runtime cross-check read +20.68 deg, diff 41.43 deg, the signature of a sign flip), so dead-ahead sits at root -Z; tactical -20.75 deg recorded (inferred) for Phase 5; the panel normal yaw is also read at creation and logged as a runtime cross-check (never auto-applied). "
                + "Centre ship (v0.2.90, STATIC in v0.2.95): the CYAN own-ship icon model from the main map — the 5 ship parts (Icon_Aegis, Impulse Engines, Nacelle Pylons, Phaser Banks, WarpCore), the ElevationQuad UI quad excluded, material in the icon's DefaultColor read live. The lay-flat is FIXED at plain -90 deg about X (nose at root -Z, dorsal up) and the parts are assembled relative to the icon's FloatingVisualTransform, whose heading rotation the game applies — the v0.2.90 orientation probe measured the icon's transient map pose and baked it once (one session rendered the ship belly-up), so it is deleted. Size 0.036 m (1.2x, Cleo's word 19 Nov). "
                + "v0.2.96 (Cleo's word 19 Nov): the centre ship is built the moment the own-ship icon resolves — the build is retried EVERY frame instead of every 5 s (the icon itself is game-paced at ~5-15 s after sphere creation, so the ship lands within a frame of it existing); the drop lines + plane dots are now 75% opacity (Unlit/Transparent, #80c1d9, queue 3101). "
                + "Phase 2 Step 5 (v0.2.97, Cleo's word 19 Nov): entity markers render their REAL 3D models from the flat-map icons (the CreateCentreShip way — part-by-part clone, assembled relative to the icon's FloatingVisualTransform, bounds-centred, scaled to 0.036 m, the same icon size on the sphere as the centre ship; the ElevationQuad UI quad is excluded, the model's material is the marker's own DefaultColor material), retried every frame until each icon resolves (icons are game-paced at ~5-15 s, so a model lands a few seconds after its marker — the placeholder stays until then, a marker is never model-less). Each model is oriented to its TRUE 3D heading in our code (Qmarker = Qrel * Qlayflat, full quaternion, never the icon's flat rotation — the rotation lerp is Step 6, this build snaps). "
                + "Colour diag (v0.2.98, Cleo's word 19 Nov — \"colours first, then flip\"): LOGGING ONLY, no behaviour change — the markers all read the same cyan template DefaultColor, so one-shot per icon at model-build time this build logs every candidate colour source (both appearance controllers' DefaultColor + all 7 state colours each, MapIcon's own 6 colour fields, every MeshRenderer sharedMaterial name/shader/_Color/_EmissionColor read-only, the _defaultSprite Image colour, the Detectable type name), plus the step-by-step reason the centre-ship DefaultColor read fails; the log from one live session is the deliverable, and the station flip comes after the colour work. "
                + "Colour fix (v0.2.99, Cleo's word 19 Nov — \"colours first, then flip\"): the markers now read the game's own faction colour from the icon model renderer's sharedMaterial _Color (v0.2.98 diag, log-proven) — 'Neutral_default' golden yellow for freighters, 'WireframeFriendly' cyan for friendlies, 'environment_default' dark grey-blue for the station — instead of the uniform template cyan ctrls[0].DefaultColor; icons whose model material has no _Color (the anomaly's point-cloud shader) fall back to DefaultColor; the 1 Hz re-check re-reads the live material so a state swap follows automatically; the centre ship stays white (Cleo's word — its WireframeFriendly material _Color is cyan, and the DefaultColor read fails because the own-ship icon has no appearance controllers at all). "
                + "Station flip (v0.2.100, Cleo's word 19 Nov — \"colours first, then flip\"): markers whose icon model is authored disc-in-XY (the station, mesh 'Icon_Station_01', bounds (1.2, 1.2, 0.8)) now use rotX(+90 deg) instead of the shared ship lay-flat rotX(-90 deg), so the station reads right-side up; ships keep -90 deg. The decision is by mesh identity (mesh name starts with 'Icon_Station'), not by shape — the shape rule misfires on escape pods (bounds (0.4, 0.4, 0.2), x=y, z<x, yet a shuttle), and the Detectable type is TargetableComponent for every icon. The anomaly ring is also disc-in-XY but symmetric, so its flip is invisible and it keeps -90 deg. The live eye is the decider: if the flip makes the station worse, the mesh's top is at +Z and the old code was right — revert is one constant. The model-built log line names which lay-flat each model got. The centre ship stays white; per-type scale is not in this build. "
                + "Distance scale fix (v0.2.106, Cleo's catch 19 Nov — the game shows K-7 at 68.0 km while our log read 6.9 km, a clean 10x): the distance the game displays is the sim-unit magnitude in metres (1 sim unit = 1 m for this quantity), so the shrink/logged distance no longer divides by SimulationSpace.UnitToMeterScale (=10, the world/render scale, not the display scale). The 35-70 km shrink range is unchanged; the N-key snapshot (v0.2.105) now reports distances that match the game's readout. "
                + "v0.2.107 (Cleo's word 20 Nov ~00:11 EST): (1) GLOBAL 90% — every icon-based entity marker is now 0.9x its size, at all times (one constant, applied last, so the cap scales too: 0.15 m -> 0.135 m; icon size 0.036 m -> 0.0324 m). The centre ship and the anomaly's true-range size are NOT scaled. (2) CENTRE SHIP — the v0.2.103 real-size change is reverted: the ship is a FIXED 0.0396 m (1.1x the v0.2.102 size 0.036 m; the real-size read returned 40000.0 m, the whole level's bounds, which grew it to the 0.15 m cap), right-side up (lay-flat -90 deg about X + 180 deg about Z — the plain -90 put the Aegis icon's dorsal down), and exactly on centre (ship GO at root origin, parts bounds-centred; the off-centre look was the 0.15 m size + upside-down bulk). (3) SHRINK RANGE 25-50 km (was 35-70 km). (4) ANOMALIES (plan 8.7) — Cleo's anomaly.obj (bumpy ball, 24,578 verts) renders in place of the icon's AnomalyRingwave ring, at TRUE RANGE SIZE (17.5 km diameter, the effective range — 0.0778 m on the map), rotating 10 deg/s, purple (opaque Standard + strong purple emission, plus a winding-flipped rim shell at 1.06x for the edge glow; a true Fresnel shader cannot be compiled at runtime in Unity 5.4, so this is the stock-shader rim-shell approximation, not a view-dependent falloff), with a drop line + dot whose line starts at the sphere's bottom surface (Cleo's word 20 Nov ~00:14 EST — no line through the ball), and the distance shrink applies (25-50 km) but NOT the 0.9 or the proximity boost. (5) PURPLE SPHERE GLOW (Cleo's word 20 Nov ~00:19 EST) — when the ship is inside an anomaly's effective range (trigger radius 8750 m, the rendered sphere's radius), the sphere's OUTER Fresnel glow (queue 3099) lerps to purple over 1 s, and back to normal over 1 s on leaving. "
                + "v0.2.108 (Cleo's live test of v0.2.107, 20 Nov ~00:42 EST — the centre ship read upside down AND backwards, the anomalies were too small, and the Fresnel did not work, the anomalies were solid opaque purple balls): (1) CENTRE SHIP — the lay-flat is now Euler(-90, 0, 180) * AngleAxis(180 deg about the local lateral/wing X axis), applied first in icon space; the Aegis icon is authored nose +Y, dorsal -Z (dorsal-flipped vs freighters), and the plain -90 put the dorsal down while the 180 about Z left the nose backward — the extra 180 about the wing axis flips both, so the nose points ahead (root -Z) and the dorsal is up. (2) ANOMALY SIZE — the size now comes from the anomaly's COLLIDER/TRIGGER diameter read live at runtime (the volume that actually starts the status effects), not the GameObject mesh (~4.3 km) and not the hardcoded 17.5 km; the read prefers a trigger SphereCollider, then any SphereCollider, then the largest collider by bounds, and logs every collider found (falling back to 17500 m if none is found). The purple-glow trigger now uses each anomaly's own per-marker radius instead of the global 8750 m. (3) ANOMALY FRESNEL — the main sphere is now TRANSPARENT (Legacy Shaders/Transparent/Diffuse first, very low alpha, so the centre is see-through and the bumps still catch light) with the rim shell kept as the edge glow, so the anomaly reads as a purple glowing bumpy ring with a transparent centre like Cleo's reference, not a solid ball; a true view-dependent Fresnel falloff is still impossible at runtime in Unity 5.4, so the rim glow stays a uniform shell. "
                + "v0.2.109 (Cleo's live test of v0.2.108, 20 Nov ~01:14 EST - the centre ship read right-side up (that fix landed), but the Fresnel was still not in effect (the anomalies were uniformly faint, no gradient, no edge glow) and the anomalies were still too small (N snapshot at 16.8 km, inside the radius, but the anomaly looked far away/small)): (1) ANOMALY SIZE - the trigger read is WIDENED: the v0.2.108 log proved no colliders live under the body GO, so the read now also walks the parent chain, scans the scene once per session for colliders on GOs named '*anomaly*', reflects over the body type for a radius/diameter/range field, and reads the Body's SystemTransform Radius + Scale - logging every candidate, so the live log names the source. The anomaly cap is raised from 0.15 m to the sphere diameter (0.40 m), so a trigger diameter above 33.75 km is no longer truncated. (2) ANOMALY FRESNEL - a TRUE view-dependent rim: per-vertex alpha from the view direction (factor = 0.03 + 0.97*pow(1 - |dot(N, V)|, 2), 10 Hz, change-only upload), mirroring the proven lines Fresnel v0.2.83/84, on a Sprites/Default material (the only stock shader that multiplies tex2D by the vertex colour - Legacy Transparent/Diffuse cannot do a gradient). The centre is nearly invisible (alpha 0.03), the rim is bright and opaque (alpha 1.0), and the bumps read through the per-vertex normals. The rim shell is REMOVED (it produced no visible edge glow, and a uniform shell would muddy the gradient). Each anomaly gets its own mesh clone (the Fresnel is per-marker). The purple-glow trigger still uses each anomaly's own per-marker radius. "
                + "v0.2.110 (Cleo's live test of v0.2.109, 20 Nov ~01:51 EST - the Fresnel WORKED (his eye), but the anomaly size was still wrong: the widened read picked a trigger SphereCollider on 'NewAsteroid', diam 51.1 m, so the anomaly rendered at 51 m instead of ~35 km; Cleo corrected the constant - the RADIUS is ~17.5 km, not the diameter, and the read 'found the wrong thing' - then said, 02:04 EST, stop the decompile hunt and just try the simple fix: take the size from before we changed anything and make it twice as big): the anomaly's true diameter is 35000 m (2x the original 17.5 km constant; map 0.1556 m, radius 17.5 km). The widened parent-chain subtree + scene scans are REMOVED - they leaked the sector's asteroid colliders - and the only collider read left is the body GO + children (proved 'none' in v0.2.108), so the 35000 m fallback applies and the size comes out as 35 km diameter by construction. The reflection + SystemTransform reads are log-only correlation for Cleo's scale question (Body Radius/Scale, body radius fields) and never set the diameter. The decompiled mechanism is BANKED, not built: SectorFXManager.UpdateCloudVolumeMembership round-robins one FXInterface per frame against every AnomalyCloudVolume and calls IsPositionInVolume, which tests (pos - sphere.Center).sqrMagnitude <= sphere.SqrRadius per CloudBoundingSphere in _boundingSpheres - a pure distance check against the sphere _radius, NO Unity Collider (that is why no colliders live under the body GO). On enter, StatusEffectManager applies the volume's StatusEffectData to the ship: SensorRangeModifier ('sensors reduced'), ScanRangeModifier, and DamageOverTime arrays ('subsystem damage'), sourced from Sector.AnomalyCloudBody._statusEffectData. The Fresnel and the centre ship are untouched. v0.2.111 (Cleo's live test of v0.2.110, 20 Nov ~02:22 EST - the purple Fresnel WORKED (his eye), but the anomaly model was still 'just a touch too small' at 17.5 km; he asked whether his 3d model itself was a bit too small): the model is NOT the issue - TryBuildAnomalyModel scales the mesh by baseSizeM / iconLongest (mesh longest 2.029 m, logged), so the rendered longest axis is exactly the true map diameter whatever the Blender scale, and the v0313 log proves it (35000 m -> map 0.1556 m, scale x0.076675). The diameter is bumped a touch, 35 km -> 40 km (map 0.1778 m, radius 20 km), grounded in the game's own data: the Body Radius is 20000.0 m for both anomaly prefabs (v0312 log), so Radius x2 = 40 km. The anomaly size-decision log line now prints the real anomaly cap (AnomalyFresnelCapM, 0.40 m) instead of MarkerMaxSizeM (0.15 m), which never applied to anomalies. The Fresnel and the centre ship are untouched. v0.2.112 (Cleo's idea, 20 Nov ~02:34 EST - the anomaly size is 'close enough' for now, and as entities shrink with distance their opacity should fall too, from 100% down to 50% max, same falloff as the shrink, with the height lines fading with them, and 'we need to make sure opacity renders correctly'): opacity = 1.0 - 0.5 x ComputeDistanceShrink (the shrink factor, so the fade and the shrink move together exactly - 100% inside 25 km, 50% at 50 km and beyond). The fade renders by a different route per marker kind, because each kind has a different material: entities (opaque Standard, queue 3102, ZWrite ON - Standard's transparent variant is NOT in this build, so _Color.a is ignored) swap to a per-marker Unlit/Transparent material (Cull Back, queue 3102, 1x1 tint texture baked with the faction colour RGB + the opacity) while fading and swap back to the Standard at full opacity, with hysteresis (fade below 0.995, back at 1.0); the Standard is kept, never destroyed, so the 1 Hz colour re-check still follows faction swaps while faded. Grown set pieces multiply the edge-fade vertex alpha by the distance opacity; anomalies multiply the Fresnel vertex alpha by it (centre stays nearly invisible, rim dims with distance). Drop lines switch to Sprites/Default (Unlit/Transparent ignores vertex colours, so a per-marker fade was impossible on it) and fade via SetColors (white RGB, alpha = the opacity - the gradient texture already carries #80c1d9, so the RGB must stay white); dots get a per-marker Unlit/Transparent material + 1x1 tint (alpha 0.75 x opacity) because the shared drop material cannot carry a per-marker alpha. Known limit: the faded entity writes no depth (ZWrite is baked Off in the transparent pass), so the back grid lines (3103) can paint over a faint distant entity - reads as translucency, not a bug; at full opacity the marker is back on Standard with its depth write intact. Opacity is logged in the N snapshot line, both size-decision lines, and the change-only shrink line.  v0.2.113 (Cleo's targeting-panel design, mockup image-9c34a821.png, 20 Nov ~03:07 EST - hide the top-right target UI, panel in the red-box gap: hull/shield bars left, 3x5 click-to-select grid middle, detail + arrows right, billboarded reticle in the sphere; the whole panel was built in one go): LIVE-TESTED FAILED 20 Nov ~03:54 EST (screenshot image-4f854ff2.png) - no text, wrong colours (light-blue panel, grey buttons), buttons could not be clicked, panel covered the mode buttons and readouts; Cleo: 'hardly what I specced... basically useless... Nothing works.' Log-proven causes: frame sprite Mdeco_19 never found (frame=none) so the Frame Image (null sprite, light blue at 0.9 alpha) painted a solid light-blue rectangle; mode-button sprite never found (button=none); the TMP text read returned null for every label (the OIKALDNFGKE property lives on TMP_Text, GetProperty on TextMeshProUGUI misses inherited non-public members); the runtime AddComponent<HandInteraction> had null trigger/mouse/collider fields so the hand refresh was skipped (hand=MISSING); HandAnimatorManager.Instance was null so NotifyAnimatorsForConsole never resolved. Rolled back to v0.2.112. v0.2.114 (Cleo's word 20 Nov ~03:55 EST - roll back, restart the UI ONE STEP AT A TIME, with the correct theming from the sprite atlases): ONE STEP ONLY - a single test button cloned whole from the game's own LOCAL mode button (the proven CloneRow pattern: the clone carries the mode button's Image sprite, TMP label, Button, and HandInteraction with trigger children already built), placed in the red-box gap just above the mode buttons, label TEST, click logs; no panel, no grid, no bars, no detail, no arrows, no reticle, no select yet. The TMP text read now walks the base types; the hand is refreshed the v0.2.25/26 way and registered via HandAnimator.UpdateHandInteractionsForConsole / AddMapIconInteraction (resolved directly, not via the dead HandAnimatorManager path). v0.2.115 (Cleo's word 20 Nov ~14:02 EST - replace the chevrons with his new file chevrons-new.obj, same treatment, with emission): the new file holds the helm strip + ring AND the tactical strip (the far end of the same centre console), just those. The hybrid is rebuilt from chevrons-new (merge-hybrid-0317.py): the new helm strip, tactical strip and ring are layered on the pre-baked box0269 base (+1 mm Y), the pre-baked strip tris under them dropped by bbox (kept=0 - the new parts fully replace the old strip at both ends; the middle span has no strip geometry in either file). New group-27 count is 430 (was 808), so WantStripTrisHybrid is 430. STEP 2 finding (no separate tactical GO): the tactical chevrons are part of GO 766 Console_Center_Cheverons submesh 27 itself - the pre-baked mesh spans the whole console (252 faces at the tactical end), so the existing hide+copy swap renders both ends; no new GO code was needed. The strips are the future home for the LOCAL/IMPULSE/WARP mode buttons (Cleo, 20 Nov) - the button move is the NEXT step, not this build; button height will match the secondary joystick. v0.2.116 (TEST button label/template fix, 22 Nov - the live log 14:16 EST proved the v0.2.114 button cloned from button_fullstop_left_OPT, not the LOCAL mode button, and its label is not TMP, so 0 labels were set to TEST and the button read FULL STOP on screen; the template finder now also scans legacy UnityEngine.UI.Text labels for LOCAL, and the first-hand-clickable fallback is removed, so a missing LOCAL is a visible retry instead of a wrong clone; the label set now runs on TMP SetText AND legacy .text, and the BUILT line logs the tmp/legacy split). v0.2.117 (custom UI, Cleo's word 22 Nov ~22:36 EST - his PNGs are the skin, code does layout + text: STEP 1 moves the REAL LOCAL/IMPULSE/WARP mode buttons down onto the chevron strips, same X, vertical centre at the secondary joystick height (HelmJoystick GO anchoredPosition, else the ring recompute), gated on the toggle only (they must stay moved in IMPULSE/WARP - they are how modes switch), originals stored and restored when the toggle goes off, all-or-nothing (fewer than 3 found = nothing moves), 1 Hz drift re-check; STEP 2 is a background panel from his background-ui.png in the red-box gap (bottom = mode row top + 6, top = NavMap centre, width = NavMap width - 12), 9-sliced with 16 px borders, loaded from RollPatchData at runtime; STEP 3 replaces the v0.2.114/116 TEST button - template is LOCAL when found, else FULL STOP by name (a KNOWN button, logged as such, never a silent fallback), its sprite is a 9-sliced fallback.png (PPU 2, so the 16-unit border fits a ~20-unit-tall button), label TEST via TMP SetText + legacy .text + a cloned-TMP-label fallback when neither path sets a label, placed ON the panel, click logging kept. The mode-button finder is rebuilt because v0.2.116's finder missed live at 22:10 EST: TMP text is now read by scanning EVERY string member on the TMP object (the named OIKALDNFGKE read never returned a non-null string in any live session), 3D TextMeshPro is scanned too, and a one-shot diagnostic dumps every canvas Button (rect, listeners, hand) and every text component (string members) so the log names what the mode buttons actually are if the move still cannot find them. Inventory (verified 23 Nov): 7 PNGs in the helm-buttons UI folder, all 128x128 - background-ui (cyan #54C7DB border, fill alpha 166/255), anomaly #731AE6, enemy #94131F, fallback #939393, freighters #C2A333, friendlies #1796A6, station #2B3D45; all fills alpha 191/255 except background-ui; corner radius 16 px, so 9-slice border 16 on all sides. No hybrid change; no disabled colours used anywhere (always the category colours). v0.2.118 (fix round for the v0.2.117 live test, Cleo's word 22 Nov ~23:08 EST - the panel rendered as a giant blurry ring, no text, the mode buttons had not moved, no test button visible: (1) MODE BUTTONS - the v0.2.117 finder searched only the helm canvas and the live DIAG proved they are NOT under it (33 buttons, 21 texts, no LOCAL/IMPULSE/WARP); the old probe log says they are MainPanel siblings and MainPanel has exactly 5 children (Target_Info, Throttle Display, right upper, MapSlider, NavMap_ConsoleHelm), so the finder now scans three scopes - helm canvas, canvas-parent subtree, every Canvas in the scene - matching by label text, click-listener method name, or GO name, Button AND Toggle. (2) PANEL SCALE - PPU 1 made the 16 px border 16 units thick (the giant ring); the sprite PPU is now read live from the game's own atlas button sprite (SPR_PushButton_BG on FULL STOP) and used for both the panel and the test button, so the tile renders at the same DPI as the game's buttons. (3) TEST BUTTON - it was built BEFORE the panel in the tick order, so the panel (later sibling) painted over it; the button is now set as last sibling on build and re-asserted when the panel builds. (4) LABELS - the v0.2.114-117 skip dropped every label because FULL STOP's HandInteraction sits ON the button root; the skip now only drops labels under a HandInteraction CHILD, SetText is verified by read-back, and a reverting localizer's components are destroyed on the clone and retried. The cloned-TMP-label fallback is REMOVED (it cloned Target_Info/Header Text '5383|TARGET NAME' and its SetText was reverted within a frame). The DIAG now also dumps MainPanel's siblings, all canvases in the scene, the FULL STOP hand path, and the clone label components. No hybrid change. v0.2.119 (fix round for the v0.2.118 live test, Cleo's word 22 Nov ~23:31 EST - the mode buttons STILL had not moved, the panel was visible but too big and too thin, still no test button or text; he drew the red box for the panel: the middle section between the left readout column and the steering circle, bottom just above the mode buttons. LOG DIAGNOSIS (session 23:27:58-23:31:19 EST): (1) MODE BUTTONS - the finder DID find the real ones (BasePanel/Mode Buttons/Localgroup/Local_tab_OPT, SystemGroup/System_tab_OPT, WarpGroup/Warp_Tab_OPT, matched by TMP label text) and the move was applied, but the test button was built BEFORE the move ran and its label still read LOCAL (see below), so the finder claimed OUR OWN test button as LOCAL and the real LOCAL never moved; the test button itself was moved down to the strips. (2) LAYOUT FIGHT - IMPULSE snapped back to centreY -147.1 continuously (drift re-applied every ~10 s all session); WARP's drift was invisible because the drift-log throttle was shared and IMPULSE always logged first. The parent layout re-asserts the tabs. (3) LABELS - the clone's label carries ConsoleTextChangedElement (in the DIAG label-component lines), and both the disable and destroy paths only matched type names containing Locali, so the localizer was never disabled or destroyed and SetText was reverted (tmp=0/1). (4) TOGGLE - the LOCAL template has NO Button component (button=False in the BUILT line): the mode tabs are Toggles, so the clone could take no onClick listener. (5) PANEL - rect was full nav width - 12 (643.4 wide) and ran off both screen edges; PPU 100 made the 16 px border 0.16 units (hairline). FIXES: finder excludes our own Flight3D_ GOs; moved buttons get LayoutElement.ignoreLayout = true (restored on toggle OFF) with a per-button drift-log throttle; one-shot DIAG of each mode button's components + parent chain (names the layout mechanism); localizer match extended to ConsoleTextChangedElement (disable + destroy, counted in the log); Toggle template neutralised (listeners removed, detached from its group, isOn false) and a Button added for the click log; panel rect is the red box (left -160, right +140 from a two-point image calibration: FULL STOP centre canvas -255.6 at image x 122, WARP centre 51.6 at image x 565.5, IMPULSE check within 2.5 px; top = NavMap centre 12.0, bottom = mode row top -136.9 + 6 = -130.9); custom sprites use PPU 50 (2x atlas: border 0.32 units, frame line ~0.08 units) instead of the atlas PPU 100. No hybrid change. v0.2.120 (fix round for the v0.2.119 live test, Cleo's word 22 Nov ~23:58 EST - panel size good but make it a touch taller and to the bottom, the 3 mode buttons not visible, test button + text seen and clickable but the hand vanishes, button needs our custom background, plus brighter selected-state PNGs: LOG DIAGNOSIS (session 23:48:48-23:58 EST): (1) MODE BUTTONS - the move DID apply (centreY -147.1 -> -217.9, ignoreLayout added) and the one drift (-228.1, shift 10.2 = the tab's anchoredPosition.y) was re-applied once and held, but -217.9 is BELOW the navRect bottom (-169.6), off the visible display - that is why Cleo never saw them. (2) LABELS - the localizer WAS destroyed (1 component) but Destroy is deferred to end of frame, so the retry in the same frame was still reverted and the DIAG still showed ConsoleTextChangedElement (tmp=0/1, label stayed LOCAL). (3) BUTTON - AddComponent<Button> on a Toggle returns null (one Selectable per GameObject): buttonAdded=False, no CLICKED lines, Cleo's click hit the raw Toggle. (4) SPRITE - BUILT claimed fallback.png but only the FIRST child Image was set; the visible face is the Toggle's graphic, a different child Image. (5) HAND - registration skipped at build (no HandAnimator instances) and never retried; the clone never got the v0.2.54 pose mirror (template pose data is right-hand only). FIXES: panel rect is bottom-anchored (bottom = navRect bottom + 6, height 158, same left/right); mode buttons sit just above the panel top (target = panel top + 6 + 10.25, joystick-height target parked - visibility first); localizers removed with DestroyImmediate; the Toggle is DestroyImmediate-d then a Button is added (ColorTint transition, spriteState cleared) with a Toggle onValueChanged fallback; fallback.png set on EVERY Image in the clone (logged per Image); the clone's hand gets the v0.2.54 pose mirror + wrist-cache invalidate, and registration is retried every tick until it lands; bright PNGs wired as a LATCHED single-select (radio group) - click goes bright and stays bright until another button is selected (Cleo's word 23:59 EST), logged in the BUILT line; 6 bright PNGs (anomaly/enemy/fallback/freighters/friendlies/station, 128x128) in RollPatchData. Note: fallback-bright.png is byte-identical to fallback.png (same SHA), so the test button shows no visible bright change - the latch logic is what this build proves. No hybrid change. v0.2.121 (fix round for the v0.2.120 live test, Cleo's word 23 Nov ~00:28 EST - panel spot + height good (make it a touch wider), test button seen + clickable but the hand vanishes on click, mode buttons visible but stacked/overlapping at the top, fallback-bright.png updated by Cleo, and a freighter button that lights up when clicked: LOG DIAGNOSIS (session 00:23:17-00:24:00 EST): (1) MODE BUTTONS - the move DID apply (centreY -147.1 -> +10.6) and the per-button rects in the log were side by side, but the live screenshot showed them stacked at the top with only IMPULSE visible - the DIAG mode-parent lines name the cause: each tab sits in a group (Localgroup/SystemGroup/WarpGroup) with a HorizontalLayoutGroup + ContentSizeFitter, and the v0.2.120 move set anchoredPosition on the TAB with ignoreLayout on the TAB, so the parent layout collapsed the groups to zero width and stacked the zero-width groups at the same X. (2) PANEL - BUILT rect (-160.0,-163.6)-(140.0,-5.6) 300x158, PPU 50, good spot + height; the panel is a direct canvas child created AFTER BasePanel, so it renders ON TOP of the mode buttons where they sit at the screen bottom. (3) HAND - pose mirror ran for only 2 of 6 poses (the loop SKIPS poses whose wrist arrays are null or shorter than 2, so 4 poses had NO left-hand data at all) and registration landed LATE (00:23:55, 38 s after build), after which the hand system re-initialised the interaction from its right-hand-only template data - the build-time mirror was overwritten, so the hand still vanished on click. (4) LABELS - the BUILT line read label=LOCAL (tmp=0 legacy=0) while the screen showed TEST: the OIKALDNFGKE property read-back lags the field SetText wrote. (5) BRIGHT - fallback-bright.png was updated by Cleo (SHA b1183123, now differs from fallback.png af22b662), and 2 new PNGs appeared in the UI folder: blank.png and divider left edge.png. FIXES: mode buttons move the GROUP (Localgroup/SystemGroup/WarpGroup), not the tab - shift applied to the group's anchoredPosition.y only, group X untouched, LayoutElement.ignoreLayout on the GROUP, tab position inside the group preserved by construction; target is the FULL STOP row (centreY about -156.8, the lowest row on screen - the 2nd joystick sits below the screen, so this is as low as the 2D display goes), measured live from FULL STOP's rect; panel wider 300 -> 330 (left -175, right +155, height 158 unchanged, bottom-anchored) and set as first sibling so the mode buttons paint above its bottom edge; pose mirror extended with a second pass that allocates + fills missing left-hand data from the first pose with valid right-hand data (logged per pose); the whole hand refresh (mirror + wrist cache + UpdateScaleInversion + BatchUpdate + mouse-mirror) re-applied when registration lands late; label read-back reads the m_text FIELD first, then the property; NEW freighter button on the panel next to TEST (freighters.png skin, freighters-bright.png latched on click in the same radio group, label = first live freighter's name or FREIGHTER, hand treated the same as TEST); all 15 UI PNGs re-copied into RollPatchData and hash-verified at install (incl. the updated fallback-bright.png, blank.png, divider left edge.png). No hybrid change. "
                + "v0.2.122 (fix round for the v0.2.121 live test, Cleo's word 23 Nov ~01:37 EST - the panel is good (5 units narrower each side and it will be perfect), TEST + FREIGHTER work (\"Buttons work! Nice job.\"), but the mode buttons sat at the FULL STOP row instead of level with the joystick, and the hands still vanish on click: LOG DIAGNOSIS (session 01:35:24-01:35:48 EST, snapshot 82,682 lines, extract 94 lines): (1) MODE BUTTONS - the group move DID apply (LOCAL/IMPULSE/WARP centreY -147.1 -> -156.8, one drift to -167.0 re-applied, held) but the target was the FULL STOP row, not the joystick line; the v0.2.121 reasoning (buttons cannot sit at joystick height on the 2D display) was wrong - the buttons are canvas elements and CAN sit below the navRect bottom (-169.6), as the v0.2.119 move to -217.9 proved (moved + held). (2) PANEL - BUILT rect (-175.0,-163.6)-(155.0,-5.6) 330x158, PPU 50, good spot + height. (3) HAND - the v0.2.121 fix (pose mirror second pass + refresh re-applied at late registration) was NOT enough: registration landed late (01:35:35, 11 s after build, rescan 6/0 append 6/0 availableOn=1 of 6 animators), the refresh was re-applied, clicks kept registering (TEST x4, FREIGHTER x5), yet the hand still vanished on click. The log RULES OUT availability loss (clicks kept working - the pointer path needs the interaction available) and missing wrist data (the clone has exactly 2 poses, the LOCAL tab's, both mirrored right-to-left with non-zero data, fill pass found nothing to fill: mirrored 2, filled 0, skipped 0). What it does NOT prove: which animator owns the interaction (identity never logged), whether a later native rebuild re-initialises the pose after our refresh, or whether the Toggle-destroy breaks something the HandInteraction references. FIXES: mode buttons retarget to the joystick's canvas Y read live from the HelmJoystick GO (ComputeJoystickCanvasY, fallback -217.9), groups still moved (X/spacing/centering preserved, drift recheck on groups); panel 330 -> 320 wide (left -170, right +150, height 158 unchanged); the button hand registration switches to the joystick's PROVEN offer pattern (direct append to the animator console lists holding the TEMPLATE hand, controls-changed flag + notify, verify with IsInteractionAvailable, re-offer if availability is lost, refresh re-applied at verify and at every re-offer) - the UpdateHandInteractionsForConsole rescan is dropped (the one registration step with no working precedent), the old rescan+append stays only as a fallback if the offer yields 0 availability after 5 s so the working clicks are never regressed; the offer logs per-animator availability WITH the animator path, and the refresh note now logs the trigger localPosition, so the next session names the failing input if the hand still vanishes. QUEUED NEXT STEP (Cleo, 23 Nov 01:37 EST): the proper entity-button grid (single-select latched bright, all buttons the same length without cutting off names) - noted in v0324-plan.md, NOT built in this round. No hybrid change. " 
                + "v0.2.127 (built from the v0.2.123 codebase after the rollback to 123 restored the entities live, Cleo's word 23 Nov ~13:56 EST - something in 124/125/126 genuinely broke the map, cause still unknown, bars code prime suspect but unproven: (1) MODE BUTTONS back to the 124 position, re-implemented fresh (NOT a port of 126): X -100 canvas units perspective compensation + Y -6 strip-centre offset, target centreY -223.9, drift recheck on both axes; the 124 live test proved this centering. (2) HULL/SHIELD VALUE LOGGER (read-only probe, Cleo's word 23 Nov ~13:56 EST - look for values that say 100%): one-shot scan at helm with the toggle ON + 30 s heartbeat while unproven, over the icon Body (MapIcon.get_Body()), NavMapManager.OwnShip, the icon itself, the Body's components, and the IDamageable interface probe (the UpdateHealthRings path); logs every numeric member reading 100 or a current == max pair and names the proven source. Reads only - it can never break the markers. NO BARS in this version: they are re-made fresh next version, wired to whatever source the logger proves. Panel 320 wide untouched. No hybrid change. QUEUED NEXT STEP: the proper entity-button grid - NOT built in this round. "
                + "v0.2.128 (built from the v0.2.127 codebase: (1) DIFFERENTIAL HULL/SHIELD LOGGER replaces the 127 absolute-value logger - the 127 flight (Cleo, 23 Nov ~14:44-14:52 EST, two missions, shields to 0%, hull 20% then 10% then 0%) proved NO source in 5 scans, only _percentChangeToDamagePowerNode=100 (a damage multiplier) and TargetInfoComponent.NPOBGHLDHEN=100 (reads 100 at hull 10%, not the hull current), and the IDamageable type was NOT found in any loaded assembly so the by-name interface probe is REMOVED: this version snapshots ALL numeric members at the first scan (baseline, ideally mission start at full health) and DIFFS every 30 s re-scan against it, logging every member that changed with before -> after values, plus the full numeric lists of the icon Body and TargetInfoComponent once and every 0.0-1.0 fraction member at baseline; the baseline resets per sphere creation and is keyed to the Body reference; the heartbeat never stops early now. (2) MODE-BUTTON DYNAMIC-GROW DIAG (diagnose only, no behaviour change): Cleo reports the LOCAL/IMPULSE/WARP buttons get bigger dynamically when the objective marker is next to them and thinks that is broken now - the decompile proves the mechanism (ConsoleHelm sets an ObjectiveOn bool on three per-mode Animators from mission-state bools, so the trigger is game state, not tab position) and the 127 DIAG proves the Animators are NOT on the tabs or groups, so they live on tab descendants; this DIAG locates them, samples tab/group scale + size + position and each Animator ObjectiveOn bool every 2 s, and logs only on CHANGE, plus the objective marker position; leading suspect is LayoutElement.ignoreLayout=true on the group severing the layout propagation of the growth, and the 1 Hz drift recheck never fired in the 127 flight (0 drift lines) so the recheck is NOT the fighter. NO BARS in this version: they are re-made fresh next version, wired to whatever source the diff logger proves. Panel 320 wide untouched. No hybrid change. QUEUED NEXT STEP: the proper entity-button grid - NOT built in this round. "
                + "v0.2.130 (built from the v0.2.129 codebase, Cleo's two fixes 23 Nov ~16:45 EST - the 129 bars WORK live (\"Yes! It works! They move properly.\"): (1) MODE BUTTONS SHIFT-ASIDE - in vanilla, when the objective marker appears the LOCAL/IMPULSE/WARP buttons shift right to make room for the marker on the left; in our version the marker overlapped the buttons (yellow diamond between IMPULSE and WARP). The 128 DIAG proved the game's trigger works (ConsoleHelm sets an ObjectiveOn bool on each mode-group Animator from mission state) but our moved groups do NOT shift. The decompile + the 129 log prove the mechanism: the marker is a GameObject named \"Objective Here\", a child of each mode group, carrying the ObjectiveModeAnimator; the 129 log measures the clip's own delta when ObjectiveOn flips true (IMPULSE, 16:31:22 EST): the tab moves +4.0 right within the group while the group moves -4.0 left, so the tab's canvas position does NOT move aside and the marker overlaps the buttons. The layout shift that moves the row aside in vanilla is severed by LayoutElement.ignoreLayout=true on the group, so this version applies its own shift: it locates each \"Objective Here\" marker + its Animator explicitly (not anims[0]), watches ObjectiveOn, and when true computes the shift LIVE from the scene geometry (canvas-local X-overlap between that group's marker and the neighbouring tabs, plus a 2-unit gap) and applies it to the group's anchoredPosition.x (the marker's own group shifts right to clear the previous tab, the next group shifts right to clear the marker); when false it is removed. The shift is computed once on the flip from live geometry and held while on (never recomputed from shifted geometry, so it cannot oscillate); the clip's measured +4.0 is the fallback when the marker/geometry cannot be read. The 1 Hz drift recheck adds the per-group aside shift to its target centreX, so it holds the shifted position. Logged (ObjectiveOn true/false, the measured shift, the applied shift, and the marker geometry one-shot) and the mode DIAG keeps running. Base moved position (-100 X / -6 Y, target centreY -223.9) and the z-lift are unchanged. (2) BAR % TEXT REDESIGN (Cleo's mockups, both bars, in-game font) - the % text now lives INSIDE the bars: rotated 90 degrees COUNTERCLOCKWISE (localRotation z=+90, reading bottom-to-top, per Cleo's 23 Nov ~16:46 EST clarification), centred horizontally in its 16-wide bar, positioned at the fill's trailing edge (the fill's top) and following it at the 4 Hz poll. Value > 25%: inside the fill (just below its top edge), DARK text #11242f. Value <= 25%: just OUTSIDE (above) the fill, bright infill colour (health #852d35, shield #2791ca). 0.02 hysteresis (outside at <= 0.23, back inside at >= 0.27), logged. Text is ~half the old % label size (localScale 0.5 on the clone; TMP fontSize is obfuscated and cannot be set by name, so the template size is kept). Bar colours are Cleo's specified values (health infill #852d35, shield infill #2791ca, bar background #11242f) - the three bar PNGs are recoloured to match (the old inner PNGs were health #872121 / shield #2491CA; the outer PNG's border #1E3E47 is kept as a design accent). The % labels above the bars are removed. The OWN SHIP title stays above the bars, fixed to ONE line via a fixed generous rect (80 wide, up from 48 - TMP's enableWordWrapping and preferredWidth are both obfuscated in this build and cannot be set/read by name, so the one-line fix is a wide rect, not a measurement) - the 129 image 1 showed it wrapping to \"OWN\"/\"SHIP\" and overlapping the % labels. The \"0%\" bug is fixed: the 129 log proves the labels are TMP (TextMeshProUGUI), NOT legacy Text as the 129 plan assumed, and the build-time set FAILED (setOk=False, readBack='LOCAL') for all three labels, so the labels never took their initial text at build; the 129 poll then wrote via a direct, unverified tmp.SetText with lastText marked BEFORE the write, so a failed write was never retried. The 130 poll writes through the localizer-safe setters (TstSetTmpLabel / TstSetLegacyLabel) to ALL text components on the clone (the TEST-button pattern), and only marks lastText on a verified write (a failed write is retried on the next poll; the read-back may lag the write, so a direct read of any component on the clone matching the target text also counts as verified). A one-shot log line confirms each label's component type and its first live read-back. Each bar reads its OWN fraction (hull label = hull fraction, shield label = shield fraction). Data sources, 4 Hz poll, and FULL + \"--%\" failure behaviour are unchanged (on failure the % label shows \"--%\" inside the full bar at the top, dark text). Never fake values. No entity grid. Panel 320 wide untouched. No hybrid change. QUEUED NEXT STEP: the proper entity-button grid - NOT built in this round. "
                + "v0.2.131 (built from the v0.2.130 codebase, Cleo's flight feedback 23 Nov ~17:44 EST, screenshot image-92ffb82f.png - the 130 bars WORK (bars move, text inside them) but four problems: (1) % TEXT COLOUR - the % text rendered WHITE, not the specified colours: the 130 build set tmp.color, which in this obfuscated build binds to Graphic.color and TMP ignores it for vertex colours (TMP renders from its own m_fontColor field, like text -> OIKALDNFGKE / fontSize / enableWordWrapping / preferredWidth). This version sets the colour by reflection on TMP_Text's font-colour field (prefer the field named m_fontColor, else any Color field declared on TMP_Text), then SetVerticesDirty() to rebuild the mesh, with read-back verification and a log line naming the field, the target colour and the read-back (MATCH/MISMATCH) per bar; legacy Text still uses Graphic.color (correct for it). Inside the fill (>25%): dark #11242f. Outside (<=25%): bright infill (health #852d35, shield #2791ca). (2) % TEXT ALIGNMENT - the outside text sat HALFWAY THROUGH the fill, and the screenshot shows the 100% text near the BOTTOM of a full bar. Two causes: the 130 offsets (+/-3) were computed from the rect HEIGHT (8 x 0.5 = 4), but after the 90-degree rotation the text's length runs along the rect WIDTH (22), so the text straddled the fill edge; and the 130 Y was computed in canvas space (BarsBottomY + 110 x frac). This version removes both by construction: each % label is REPARENTED to its fill (inner) RectTransform and anchored to the fill's TOP edge (anchor 0.5,1), so the label follows the fill's top edge automatically as the fill grows/shrinks and the offset is a fixed distance from that edge. Offset is now +/-12 (the unwrapped 100% is ~18 units long at scale 0.5, half ~9, so 12 clears it fully on either side with a small gap): inside centre = fill top - 12 (dark), outside centre = fill top + 12 (bright). The inside position moves from -3 to -12 because -3 only looked okay with the wrapped (shorter) text; with the wrap fixed the text is longer and -3 would poke ~5 units above the fill top (dark text on the dark empty background = invisible). If the reparent failed, the code falls back to the canvas-Y calculation with the same +/-12 offset. The label's anchoredPosition is logged on every inside/outside flip and on a 30 s heartbeat (both bars: anchoredPosition + frac + inside), so the log proves where the text sits. The inside position Cleo said looked okay is kept (inside, dark, at the fill top) - only the offset changes. 25% threshold + 0.02 hysteresis unchanged. (3) OWN SHIP TITLE - recoloured to the UI's light cyan #54C7DB (the game's template cyan; no hex was given, picked to read well on the dark panel) via the same reflection TMP colour setter, made bigger via localScale 1.25 (TMP fontSize is obfuscated), and moved up: centreY = fillTopFull + 10 + (9 x 1.25) x 0.5 = about -29.4 (10 above the bar top, was 2), centred over the two bars (centreX -144). At scale 1.25 the title is ~70 units wide, spanning about -179 to -109, which overhangs the panel's left edge (-170) by ~9 units - Cleo to rule from the screenshot. (4) % TEXT WRAPPING - 100% rendered as 10 / 0% because the 22-wide label rect was narrower than 100% at the template size. The % label rect is widened 22 -> 48 (fits 100% even if the template font is larger than estimated); the rect height stays 8 (wrapping is along the width; no Mask, so overflow is harmless). Data sources, 4 Hz poll, FULL + --% failure behaviour, CCW rotation, bar colours and the mode-button shift-aside fix are unchanged. Never fake values. No entity grid. Panel 320 wide untouched. No hybrid change. QUEUED NEXT STEP: the proper entity-button grid - NOT built in this round. "
+ "v0.2.132 (BAR SPACING + OBJECTIVE-MARKER/BUTTONS FIX + CUSTOM SHIP NAME LABEL - Cleo approved 131 (\"it works and looks good I think, great job!\") and gave three items. (1) BAR SPACING - push the HEALTH bar left so the gap between the health bar and the shield bar EQUALS the gap between the shield bar and the left edge of the background box (the panel). The health bar centreX is no longer a const: BarsMeasureHealthCentreX computes the gap G at build time from the live panel rect and the shield bar's actual RectTransform, sets BarsHealthCentreX so the inter-bar gap equals G, and stores G in BarsHealthGapG for the ship-name label; it falls back to G=6 / centreX -134 if the measurement is out of range or fails. The measured gaps and the new centreX are logged. (2) OBJECTIVE-MARKER / MODE-BUTTONS SHIFT-ASIDE - two defects proven from the 131 session log (check-live-0335): (a) STALE ANIMATOR REFS - the CreateSphere per-creation reset resets the DIAG's animator state but NOT the aside's marker/animator state, so after a scene reload the aside kept PRE-reload (destroyed) Animator refs and ModeObjectiveOn always returned false; the aside state is now reset in the same CreateSphere per-creation reset block and in the stale-buttons branch of UpdateModeButtons (mirroring what RestoreModeButtons already does), so the aside re-locates after a scene reload. (b) ZERO-WIDTH MARKER GEOMETRY - the marker's own RectTransform is 0.0 wide x 20.5 tall, so the computed overlap was 0 and the +4.0 fallback never fired (it only fired when the bounds could not be read). The marker's canvas X bounds are now the UNION of the marker's own RectTransform and all its descendant RectTransforms (ModeMarkerVisualXBounds); if the union width is still ~0 the diamond is treated as square (width = its height, 20.5) centred on the marker's canvas X centre; if the computed shift is still 0 while ObjectiveOn is true, the clip's measured +4.0 delta is used as a minimum. The shift (ObjectiveOn, measured shift, applied shift) is logged, the mode DIAG keeps running, and the buttons' base moved position (-100 X / -6 Y, target centreY -223.9) and z-lift are unchanged. (3) CUSTOM SHIP NAME LABEL - the old OWN SHIP title above the bars is removed; the label now shows the CUSTOM SHIP NAME the player sets in the briefing room via the STBC Revival mod (the button above our 3D MOVEMENT toggle). Revival stores it in StbcRevival.ShipName (internal static class): Name is the name part (\"USS VENTURE\"), the room's Photon property \"SHN\" wins in a room, else the player's own BepInEx config (Plugin.ShipName.Value, exposed as ShipName.Own), else a CustomShip class's default name. The label reads ShipName.Name by reflection (type found by scanning the loaded assemblies, PropertyInfo cached); the fallback chain is Name -> Own (config, split on the last comma for the name part) -> \"OWN SHIP\"; the source used and the name actually read are logged, and the name is re-checked at ~1 Hz in the bars poll (the label only updates on change). The label is the SAME SIZE as the bar % text (localScale 0.5), rotated 90 degrees COUNTERCLOCKWISE (rotZ 90, reads bottom-to-top), its bottom edge aligned with the BOTTOM of the health bar (BarsBottomY -155), placed to the RIGHT of the health bar at the same distance G as the health-to-shield gap (Job 1), in the same light cyan #54C7DB (Cleo objected to the size/position, not the colour). The rect width follows the name length (W = clamp(len * 9 + 4, 48, 220), centreY = BarsBottomY + W/4); the displayed name is truncated to 24 chars if longer (logged). The 131 % text fixes (CCW rotation, 25% threshold, colours), the 128 logger + mode DIAG, and the panel (320 wide) are unchanged. No entity grid. No hybrid change. QUEUED NEXT STEP: the proper entity-button grid - NOT built in this round. "
+ "v0.2.133 (BARS TO THE TOP + 10% WIDER/BIGGER + SHIP REGISTRY - Cleo flew 132 (\"Okay, awesome, it works! Fantastic.\" - the ship-name label shows MOONFLOWER) and gave three items. (1) BARS EXTEND TO THE TOP - both bars now reach the TOP edge of the background box (the panel), with the SAME gap at the top as at the bottom. BarsMeasureLayout runs at build time right after TstCanvasAndNavRect: it reads the panel rect via TstCustomPanelRect, computes bottomGap = BarsBottomY - panelBottom (8.6), barTop = panelTop - bottomGap, and sets BarsHeight (no longer a const) = barTop - BarsBottomY (expected about 140.8). The fill, the % text trailing-edge positioning, and the bar background all read BarsHeight and adapt automatically; the new height and both gaps are logged. Falls back to height 110 if the measurement is out of range. (2) BARS 10% WIDER + TEXT 10% BIGGER - BarsWidth 16 -> 17.6, BarsPctTextScale 0.5 -> 0.55 (the % text inside the bars AND the ship-name label). The GAPS stay the same (G = 6, the 132 measured gap, now the layout target BarsGapG): BarsShieldCentreX is no longer a const - BarsMeasureLayout sets it to panelLeft + G + BarsWidth/2 (expected about -155.2), so the shield's left edge stays G from the panel's left edge; BarsMeasureHealthCentreX (unchanged in shape) measures G from the live shield bar and places the health bar (expected about -131.6); the 132 fallbacks are no longer hard-coded -134 but compute from the shield (shield right + G + half-width). The ship-name label stays to the right of the health bar at gap G, and its centreY now reads BarsPctTextScale (the 0.25 factor was the 0.5 scale baked in), so its bottom edge stays at the health bar's bottom at the new scale. The % text offset (+/-12) is unchanged (\"100%\" is ~19.8 units long at scale 0.55, half ~9.9, so 12 still clears it fully). (3) SHIP REGISTRY - the ship-name label now shows the name + three spaces + the REGISTRY (e.g. \"MOONFLOWER   NCC-1234\"), in the same vertical CCW label. Revival stores the registry in StbcRevival.ShipName.Registry (read from ShipName.cs: Registry is the registry part, the stored value is \"Name, REGISTRY\", Clean() splits on the last comma, MaxRegistry 16; the room's Photon property \"SHN\" wins, else the player's own BepInEx config, else a CustomShip default - the same resolution as the name). It is read by reflection in the same assembly scan as Name (cached PropertyInfo), with the fallback Own (the part after the last comma); the name and registry are read together so the label never mixes sources. The registry is shown in a slightly DARKER cyan than the name's #54C7DB - #2E7D8C - as a TMP rich-text <color> tag inside the ONE label (the base colour stays #54C7DB, so the tag overrides only the registry); the name is truncated to 24 chars and the registry is shortened to what fits the 24-char visible cap (registry room = 24 - name length - 3), and if it shortens to nothing the label shows just the name, as in 132. The change detection compares the full visible display text (name + spaces + registry), so a registry change alone re-triggers the label update; the name, registry, and source are logged at build and on change. Kept: CCW rotation, 25% threshold + 0.02 hysteresis, bar colours (health #852d35, shield #2791ca, background #11242f), the 128-proven data sources (hull CKAEDHKEAAM / DOKGBJNEEMP raw HP max 600; shield DEDCBFJNKCB), the 4 Hz poll, FULL + \"--%\" failure behaviour. Mode buttons, logger, mode DIAG, and the panel are untouched. No entity grid. No hybrid change. QUEUED NEXT STEP: the proper entity-button grid - NOT built in this round. "
                + "v0.2.134 (VERTICAL DIVIDER LINE - Cleo's word 23 Nov ~19:33 EST, after flying 133: he added a divider PNG to the UI folder (\"divider left edge.png\", 128x128, a 4 px solid #54C7DB line on the left edge, the rest transparent) and asked for one divider to the RIGHT of the ship-name label to separate the UI so the selection grid can begin, same height as the bars so it never touches the background box outline. The divider is 9-sliced from that PNG (MakeNineSliceSprite, PPU 50, like the other UI PNGs) and built in CreateOwnShipBars after the bars and the ship-name label: rect 2.56 wide (the texture's natural width at PPU 50) x BarsHeight tall, bottom-anchored at BarsBottomY (-155), so it spans exactly the bars' height; the 4 px line renders at the rect's left edge (4/50 = 0.08 units thick, solid #54C7DB). Its left edge sits at gap G to the right of the ship-name label's right edge (the label is rotated 90 deg CCW, so its rendered horizontal half-extent is BarsPctLabelH * BarsPctTextScale / 2 = 2.2; the divider position is computed from the health bar + G, not from the label, so it builds even when the template label is missing). Sibling order is set explicitly to just above the panel (the background) so it renders under the buttons and above the background (the panel is first sibling, the TEST/FREIGHTER buttons are last siblings). BarsPositionDivider re-positions it whenever the ship-name label moves (a name/registry change re-sizes the label). A missing divider PNG is a loud log line, not a blocked build - the bars still build. The divider is destroyed with the bars (BarsDestroyVisuals). Bars, ship-name label, mode buttons, logger, mode DIAG, and the panel are unchanged. No entity grid. No hybrid change. QUEUED NEXT STEP: the proper entity-button grid - NOT built in this round. "
                + "v0.2.135 (DIVIDER DOUBLE-LINE FIX + % THRESHOLD 80% + SHIP NAME DOWN - Cleo's flight feedback 23 Nov ~19:56 EST, screenshot image-9c180474.png - the 134 divider is in but looks hollow, two distinct lines where there should be one. (1) DIVIDER DOUBLE-LINE - DIAGNOSED FIRST: the divider was built exactly once (one divider BUILT line in the 134 session log, rect 2.56x140.8 at (-105.1, -155)), the PNG is verified (single 4 px #54C7DB line at columns 0-3, all rows; DPI 72, standard - Unity ignores PNG DPI, PPU 50 is the only scale and it is correct), and the 9-slice borders are correct (the line sits wholly inside the 16 px left border; the rect is exactly the texture's natural width, so no border scaling). The screenshot's two spikes are ~4 image px apart at y=250; calibrated against the red bar (17.6 units at ~27 px, ~1.5 px/unit) that is ~2.6 units - exactly the divider rect's width (2.56) - so the line renders at BOTH edges of the rect, the transparent middle reading as hollow. Cause: the divider texture is created with new Texture2D() and LoadUiTexture never set wrapMode, so it stays at Unity's default Repeat; the 9-sliced Image's right border quad samples UVs up to u=1.0, where bilinear filtering wraps to u=0.0 - the texture's left edge, where the opaque line lives - rendering a second line at the rect's right edge. It showed only on the divider because it is the only UI texture with an opaque left edge and a transparent right edge (every other 9-sliced UI texture is symmetric - solid fill or a frame on all sides - so a wrapped sample reads the same colour). Fix, belt and braces: LoadUiTexture now sets wrapMode = Clamp on every UI texture (none of them tiles, so Clamp is correct for all and changes nothing visible on the symmetric ones), AND the divider is built from a plain borderless sprite (MakePlainSprite) with Image.Type.Simple instead of 9-sliced - a uniform vertical line has no corners to preserve, so the border quads (the second sampling path) are gone entirely; the vertical stretch is invisible because the line is uniform along its height. The divider BUILT log line now names the sprite type + wrapMode. (2) % THRESHOLD 25% -> 80% (Cleo: dark text on the bright fill reads clearer) - BarsPctInThreshold 0.80, hysteresis outside at <= 0.78, back inside at >= 0.82; the flip log line now prints the threshold/hysteresis/colour from the constants. The dark/inside % text also goes a touch darker, #11242f -> #0A1A22 (Cleo 23 Nov ~20:02 EST - only the dark/inside text; the bright/outside text colour and the bar background PNG are untouched; BarsDarkColour is used only for the % text, verified). (3) SHIP NAME DOWN - the label's text is centred in its rect but narrower than the rect (the 134 flight left the text's bottom end ~9 units above the bars' bottom -155), so the bars poll now corrects centreY by measurement once the TMP mesh exists: BarsMeasureShipNameTextWidth reads the rendered width in local units from the TMP CanvasRenderer mesh (GetMesh, a UnityEngine.UI API, not obfuscated), falling back to TMP_Text's Bounds property by reflection on the property TYPE; cy = BarsBottomY + measuredWidth x scale / 2, so the text's bottom end lands exactly on -155. One-shot per shown text (re-measures when the name/registry changes; a failed measurement keeps the estimate and retries next poll; an out-of-range one is logged once). The layout estimate in BarsShipNameLayout is unchanged as the initial position. Build note: the first 135 draft read the width from CanvasRenderer.GetMesh() and failed the build with CS1061 - GetMesh() does not exist in Unity 5.4 (only SetMesh), so the measurement reads TMP_Text's Mesh property and textBounds by reflection on the property TYPE instead (the member names are obfuscated, like text/fontSize/preferredWidth). Kept: bars (height ~140.8, width 17.6, colours, data sources, 4 Hz poll, FULL + --% failure behaviour), divider position/height, mode buttons + shift fix, logger, DIAG, panel. No entity grid. No hybrid change. QUEUED NEXT STEP: the proper entity-button grid - NOT built in this round. "
                + "v0.2.136 (ENTITY-COUNT LOGGER FOR GRID SIZING - Cleo's word 23 Nov ~20:22 EST: before building the selection grid, log how many entities actually show up on screen during missions - how many simultaneously at once - so the grid is sized from real missions, not a guess. Read-only probe in the 127/128 logger pattern, NOT the grid: no entity detection, no buttons, no selection. It counts the markers in _markers - the same set the future grid would show (pooled from BodyInfos, sensor-gated, own ship excluded) - sampled every Tick after ScanHullShieldSources. Log lines (all carry the [roll-patch HH:mm:ss.fff] timestamp): 'entity count: mission N tracking started' once per mission; 'entity count: N active / M pooled (mission N)' when the count changes; 'entity count: NEW PEAK N active / M pooled' when the active count beats the mission peak (names the mission peak and the session peak); 'entity count: heartbeat' every 30 s while tracking; 'entity count: mission N summary' when the mission ends (sphere down, or a new mission's CreateSphere) - the peak for that mission plus the session peak. A mission is one CreateSphere lifetime (the same convention as the hull logger's baseline); only tracked missions get a number. The summary is logged exactly once per mission (CreateSphere and the logger's sphere-down path both check-and-clear _entCountTracking). The pool caps at MarkerPoolCap (32): if pooled == 32 the count line says the true count may be higher. Non-invasive by construction: reads _markers only, never touches UpdateMarkers, the bars, the divider, the mode buttons, or the panel; every step try/catch-guarded and the whole method wrapped, so it can never throw out of Tick. Kept: bars (height ~140.8, width 17.6, colours, 80% threshold + 0.78/0.82 hysteresis, dark inside text #0A1A22, data sources, 4 Hz poll, FULL + --% failure behaviour), divider (plain sprite, wrapMode Clamp), ship-name label (MOONFLOWER   NCC-5353, bottom-aligned by measurement), mode buttons + shift fix, hull/shield logger, mode DIAG, panel. No entity grid - the grid itself is the NEXT step, sized from this logger's peaks. No hybrid change. "
                + "v0.2.137 (CODE-DRAWN DIVIDER - Cleo's word 23 Nov ~22:33 EST, after flying 136: the divider is a little too thin, make it in code and not a PNG, 8 px wide, on that edge, the colour of the border is #54C7DB, left edge spaced with our fixed distance. The divider is no longer built from Cleo's \"divider left edge.png\" (128x128, 4 px line, rendered 0.08 units thick): it is now a solid-colour rectangle drawn in code - a 1x1 white tint texture (MakeTintTexture, the same pattern as the marker / drop-line tints) under a plain sprite (MakePlainSprite) with Image.Type.Simple, the Image tinted solid #54C7DB (BarsShipNameColour, the same cyan as the ship-name label and the panel border), so the whole rect IS the line. BarsDividerWidth is now 0.16 (8 px at PPU 50, twice the old 4 px / 0.08). Position and height are unchanged: BarsPositionDivider still computes the divider's left edge at gap G from the ship-name label's right edge (from the health bar + G, not from the label, so it builds even when the template label is missing), bottom-anchored at BarsBottomY (-155), BarsHeight tall, so it spans exactly the bars' height and never touches the background box outline; sibling order is still just above the panel (under the buttons, above the background). A failed tint texture / sprite is a loud log line, not a blocked build - the bars still build. The divider PNG is NOT loaded anymore (Cleo's file in helm-buttons/UI is left alone; the copy is removed from RollPatchData by the install script, so RollPatchData now holds 17 UI PNGs). Bars, ship-name label, mode buttons + shift fix, hull/shield logger, entity-count logger, mode DIAG, and the panel are unchanged. No entity grid. No hybrid change. QUEUED NEXT STEP: the proper entity-button grid - built in v0.2.138 as layout only. "
                + "v0.2.138 (SELECTION GRID LAYOUT 3x5 - Cleo's word 23 Nov ~22:38-22:48 EST, mockup image-9c34a821.png, after the 136 entity-count logger peaked at 32 in a fleet battle and he ruled the grid should aim for around 15: a grid of 15 buttons, 3 columns x 5 rows, in a SQUARE, in the middle of the panel. LAYOUT ONLY - placeholder names, no live entity data, no click wiring, no selection state, so Cleo can judge spacing and readability by eye; population + click-to-select come after the layout is proven. The layout is measured from the live geometry at build time (GridMeasureLayout, after the bars build): the grid spans the SAME vertical extent as the bars (bottom BarsBottomY -155, top = BarsBottomY + BarsHeight, side = BarsHeight, about 140.8); the left edge is gap G right of the divider's right edge (divider rect read from _barsDividerGo when built, else the BarsPositionDivider formula); the right info space for the future selection dialogue is deliberately a bit WIDER than the left bars section (about 109.4 vs about 63.8), so the grid takes the middle remainder (expected left about -100.2, right about 40.6, button about 42.9 wide x 23.4 tall with gap G = 6 between boxes and the same gap from the divider). If the live measurement is out of range the layout falls back to the 137-measured numbers. Each button is a REAL button (cloned whole from the game's own LOCAL mode button, the v0.2.114 TEST-button pattern - Image sprite, TMP label, Toggle converted to a Button, all onClick listeners removed): skinned with the 9-sliced fallback.png (PPU 50) on every Image in the clone, built at scale 1, NO click listener, NO hand registration (Cleo's word - the grid takes the place of TEST/FREIGHTER, which are REMOVED in this version; their code paths stay in the file as dead code, and the hand DIAG on their clicks goes with them - the only click-time hand data, for the still-open hand-vanishes-on-click issue, so if the hand issue is revisited the DIAG must be re-added to whatever button replaces them). Placeholder labels are the mockup's 15 names (USS VENTURE, USS ODYSSEY, IKS KORATH, UNKNOWN CONTACT, STARBASE 04, CARGO VESSEL, USS DEFIANT, KLINGON SCOUT, FEDERATION SHUTTLE, UNKNOWN CONTACT 2, ROMULAN SHIP, CIVILIAN TRANSPORT, USS EXCELSIOR, MINING VESSEL, BORG CUBE - with \n splits on the longest ones) so the buttons prove they handle longer names: the label FIT is measured, not guessed - the template label's rendered width is measured once at build (TMP mesh-bounds reflection, the v0.2.135 BarsMeasureShipNameTextWidth pattern, else legacy preferredWidth), giving a per-char width, and each button's label scale is set so its longest line fits its button width, clamped [0.30, 0.55]; the label rect is sized to the text's natural size and scaled down to fit the button, so names are not cut off. Built once when the sphere is up (grid buttons are last siblings, above the panel), destroyed with the sphere / toggle off; the grid rect, each button's rect, the gaps, and the placeholder labels are logged. Kept: bars (height ~140.8, width 17.6, colours, 80% threshold + 0.78/0.82 hysteresis, dark inside text #0A1A22, data sources, 4 Hz poll, FULL + --% failure behaviour), ship-name label (MOONFLOWER   NCC-5353, bottom-aligned by measurement), code-drawn divider (0.16 units / 8 px, solid #54C7DB, left edge at gap G), mode buttons + shift fix, hull/shield logger, entity-count logger, mode DIAG, panel. No hybrid change. QUEUED NEXT STEP: populate the grid with live entities + click-to-select - NOT built in this round. "
                + "v0.2.139 (SELECTION GRID SPACING FIX - Cleo's word 23 Nov ~23:14 EST, screenshot image-5da5e161.png: the 138 grid buttons overlapped entirely and were all weird lengths, no vertical gaps, way too long, while the text looked great. DIAGNOSIS (log + code + screenshot, before any change): the code SET the right rects (log 23:12:46: grid (-100.2,-155)-(40.6,-14.2), buttons 42.9x23.4, gaps G=6, centres correct - the col-2 buttons share one x-centre and the row pitch matches) but the buttons RENDERED about 100 wide and overlapping, so something re-asserted the size after the code set it. The producing step: CreateGridButtons clones the LOCAL mode tab whole and only sets the clone's ROOT RectTransform, but the tab's root carries a VerticalLayoutGroup + ContentSizeFitter (the v0.2.121 DIAG), which re-assert the root's size to the content's preferred size every layout pass and override the sizeDelta - each button renders at its label's preferred size (the mockup names are longer than LOCAL, so the fitted width is larger and varies by label). The fix pattern already exists in the codebase (BarsCloneLabel strips layout components so the explicit rect holds); CreateGridButtons did not do it. THE FIX (Cleo's direction: an invisible container): a container GameObject (RectTransform, no Image) whose rect IS the grid area (square, bars height, gap G right of the divider); all 15 buttons parent to it, anchored to its top-left, with btnW/btnH derived FROM the container rect, so later size dialing is one rect change. Each clone has its layout components stripped (ContentSizeFitter, LayoutElement, VerticalLayoutGroup, HorizontalLayoutGroup, root + descendants, counted and logged) and every face Image stretch-filled to the button root, so the explicit 42.9x23.4 rect holds. The container rect, per-button rects, and strip counts are logged. Label text, scale, and fit are UNCHANGED (the text looks great; the tmp=0 legacy=0 / NO LABEL lines are the known read-back lag, the screen shows the names). Bars, ship-name label, code-drawn divider, mode buttons + shift fix, hull/shield logger, entity-count logger, mode DIAG, panel unchanged. No entity detection, no population, no selection. No hybrid change. QUEUED NEXT STEP: populate the grid with live entities + click-to-select - NOT built in this round. "
                + "v0.2.140 (three small fixes from Cleo's screenshot review, 23 Nov ~23:45 EST, image-a6728b3e.png - the 139 grid looks good: (1) DIVIDER THICKER - the code-drawn divider was 0.16 units (8 px) and read as basically dotted, so it is doubled to 0.32 units (16 px); position logic unchanged (left edge at gap G from the ship-name label, bottom-anchored at -155, bars height), still a solid #54C7DB rect. The dotted look may be sub-pixel aliasing as much as width; Cleo judges by eye. (2) UNKNOWN CONTACT 3-LINE FIX - the row-2 col-1 button rendered UNKNOWN on 3 lines (UNKNOW / N / CONTACT): the 139 fit estimated the label width from an average per-char width measured on LOCAL (7.0), which underestimates short, wide words - UNKNOWN is about 58-59 wide but its rect was 53.9, so TMP wrapped it mid-word. The fit now measures each label's REAL preferred size via TMP GetPreferredValues (found by signature via reflection) after setting the text, and sizes the rect to the larger of the real measurement (x1.05) and the old estimate, so no label's scale gets smaller than in 139 and no word wraps; a failed measurement falls back to the old estimate. The measured size is logged per button. No placeholder text changed. (3) % TEXT BOLD, IF A BOLD FACE EXISTS - Cleo asked to check first: the % labels' TMP font asset is inspected (found by type - the font property is obfuscated) with its fallback font assets, looking for a face named with Bold; TMP renders bold only from a bold font face, it does not synthesize it. If a bold variant is found, the font asset is swapped on ALL TMP components under BOTH % labels (the ship-name label stays regular); if none is found the % text stays exactly as-is and the log says so plainly. No <b> tags, no outline/dilate fakery, no different font family. Bars, ship-name label, grid, mode buttons + shift fix, hull/shield logger, entity-count logger, mode DIAG, panel unchanged. No entity detection, no population, no selection. No hybrid change. QUEUED NEXT STEP: populate the grid with live entities + click-to-select - NOT built in this round. "
                + "v0.2.141 (ICON-MESH DUMP FOR THE ICON-MAKER - Cleo's word 24 Nov ~00:16 EST, after making the Unity project at C:\\STBCREV\\ICON-MAKER (Unity 2022.3.22f1 LTS, Built-in pipeline - 5.4.4p1 would not load on his PC, and the viewer never talks to the game code, it only loads .obj files and renders PNGs): the mod now dumps every distinct icon mesh the markers use to a .obj file, so the icon-maker can load them. The hook is in TryBuildMarkerModel, right after ms.modelBuilt = true: DumpIconMeshes(partMeshes) dumps each mesh in the same partMeshes list the marker was just built from (ElevationQuad already excluded, anomaly routed to its own .obj, centre ship not touched). Dump path C:\\STBCREV\\icons\\models\\ (created if missing), one .obj per distinct mesh named by the mesh (Icon_D5.obj, Icon_Borg_Cube.obj, Icon_GraviticMine.obj). Format: vertices (v), vertex normals (vn, only when the mesh carries a full normal set), faces (f, all submeshes via GetTriangles); the mesh's data as-is, no transform (the viewer handles orientation); floats formatted with CultureInfo.InvariantCulture so a comma-decimal locale can never corrupt a file; written UTF-8 no-BOM. Trigger is automatic during a normal flight - each distinct mesh dumps the first time its marker model builds; no keypress, no UI. Dedup is a per-session HashSet plus a skip (logged) when the .obj already exists on disk from an earlier session, so repeat flights never rewrite files; a mesh with no name is skipped with a log line; filenames are sanitized (invalid Windows filename characters become _). Read safety: a non-readable mesh throws on .vertices, so the geometry read tries direct first, then an Instantiate-copy fallback (the copy is CPU-resident, so it reads); if neither yields vertices the mesh logs FAILED with the reason. The whole dump is try/catch-guarded per mesh and per call, so a dump failure can never break the map; it runs once per distinct mesh per session, never per frame. Every dump and skip is logged (sphere map: icon dump: dumped / skipped (already on disk) / skipped (no name) / FAILED, with verts + tris + path). The .obj files only appear AFTER Cleo flies - the install just puts the dump feature in place. Bars, ship-name label, divider, grid, mode buttons + shift fix, hull/shield logger, entity-count logger, mode DIAG, panel unchanged. No entity detection, no population, no selection. No hybrid change. QUEUED NEXT STEP: populate the grid with live entities + click-to-select - NOT built in this round. "
                + "v0.2.142 (BLANK ICON GRID 4x5, 1.5:1 - step 1 of the icon-grid plan, Cleo's word 24 Nov ~02:17 EST): the 15 text buttons (3x5, 42.9x23.4, fallback.png, placeholder names) are replaced by 20 BLANK boxes, 4 columns x 5 rows, exactly 1.5:1 (30.7 x 20.5), gap G=6, in the same Flight3D_GridContainer (140.8 x 140.8, square, bars height, gap G right of the divider). The button height follows from the width (btnH = btnW / 1.5), so the button block is 140.8 wide x 126.33 tall, top-aligned in the container with ~14.5 slack at the bottom. Each button is skinned with select-blank.png (9-slice, PPU 50, 16 px border, loaded from RollPatchData, load confirmed in the log) and carries NO text - the placeholder labels and the whole label-fit path (per-char measurement, GetPreferredValues, scale clamp) are gone; the clone's label GameObjects are deactivated (not destroyed) so step 3 can re-activate one for the number. The blank grid is always visible, even with no entities, so Cleo can see how big the grid is. Container fix kept (buttons parented to the invisible container, anchor top-left, sizes derived from the container rect, layout components stripped per button, face Images stretch-filled). No click wiring, no hand registration, no population, no icons, no numbers, no ordering, no selection in this step (those are steps 2-6). Panel, bars, ship-name label, divider, mode buttons + shift fix, hull/shield logger, entity-count logger, mode DIAG unchanged. No hybrid change. QUEUED NEXT STEP: populate the grid with live entities + category skins + icons - NOT built in this round. "
                + "v0.2.143 (three geometry fixes before step 2, Cleo's word 24 Nov ~03:04 EST, screenshot image-a01ef924.png - the 142 blank grid is live and in the right place: (1) SPHERE UP 5 cm - the sphere's bottom edge dipped into the top row of the grid, so the height offset is +4.4 -> +9.4 cm along the panel normal (the established tuning axis; the centre is derived from the panel position, so there is no absolute-Y const to bump); the whole root moves together, markers included. (2) DIVIDER THICKER - 0.32 -> 0.96 units (16 -> 48 px at PPU 50); 0.32 renders as about one screen pixel at this panel size, so doubling it in 140 still read as a hairline; 0.96 is about three pixels and should read as a solid line. Left edge unchanged (gap G from the ship-name label); the right edge moves 0.64 right and the grid shifts right with it to keep gap G (GridMeasureLayout reads the live divider rect). (3) GRID 4x6 = 24 - one more row fits if the buttons go shorter: width stays 30.7, height drops to 18.47, ratio 1.66:1 (GridButtonRatio 1.6625), button block fills the container height exactly (no bottom slack). Still blank select-blank boxes, no text, no click wiring, no hand registration, no population, no icons, no numbers, no ordering, no selection (those are steps 2-6). Panel, bars, ship-name label, mode buttons + shift fix, hull/shield logger, entity-count logger, mode DIAG unchanged. No hybrid change. QUEUED NEXT STEP: populate the grid with live entities + category skins + icons - NOT built in this round. "
                + "v0.2.144 (grid buttons 5% bigger about their own centres, Cleo's word 24 Nov ~03:32 EST, screenshot image-daf53f52.png - the grid looks great, just a touch small: buttons 30.70 x 18.47 -> 32.24 x 19.39, centres do NOT move, gaps shrink to ~4.47 horizontal / ~5.08 vertical, block overhangs the invisible container ~0.5 each side. First build pushed as a DIFF (the new standard): unified diff only, applied on the PC with git apply, hash-verified before and after. Still blank select-blank boxes, no text, no click wiring, no hand registration, no population, no icons, no numbers, no ordering, no selection (those are steps 2-6). No hybrid change. QUEUED NEXT STEP: populate the grid with live entities + category skins + icons - NOT built in this round. " + "v0.2.145 (remove dead/unused diagnostics, Cleo's word 24 Nov ~03:49 EST - the game boots a little slower: the mesh dump (v0.2.141, all 54 models already extracted), the entity-count logger (v0.2.136, fleet peak 32 already measured), the hull/shield differential logger (v0.2.127/128, sources proven, bars have their own read path), the Phase 2 Step 0 diag + mode-signal probe (v0.2.85/87, trail parked, log never read), the mode scale DIAG (v0.2.128, the live shift-aside uses its own fields), the one-shot canvas/parent/visibility dumps (v0.2.117-121), the colour diags (v0.2.98, question answered), the renderer check (v0.2.75) and the material survey (v0.2.74, a whole-scene Renderer enumeration at every sphere creation) are all removed - methods, fields, call sites, and their log lines. P2ResolveReflection is trimmed to live accessors only. Kept because live code still uses them: HullReadIconBody + HullIsNumeric (bars path) and _p2GetBodySystemName (P2BodyName). No behaviour change: grid, bars, sphere, mode buttons exactly as in 144. Bars + grid BUILT lines now read (145). QUEUED NEXT STEP: populate the grid with live entities + category skins + icons - NOT built in this round. " + "v0.2.146 (icon grid STEP 2: population + category colours + icons, Cleo's word 24 Nov ~04:25 EST - the big one, built unattended while he is away from the PC: the grid wires to the _markers lifecycle, one button per entity, created with its marker and removed on despawn; each populated button gets its category skin (enemy/freighters/anomaly/friendlies/station/fallback, 9-slice border 16, PPU 50, on every face Image) and its 128x128 icon PNG (centred, 95% of the box height, 1:1, preserveAspect); the icon is matched by the underlying model name first (the part mesh names stored at model-build time, generic Sphere/default skipped, the volatile object resolves via ExplodingBarrel_Core_LOD1), display-name base second (suffix stripped: number word, digit, single letter, or Greek initial), neither matching logs sphere map: grid: NO ICON with BOTH names and the button keeps its category skin; the mission objective, when identified by the BodyInfo-record / MapIcon / NavMap probes, gets the objective.png overlay (topmost layer, 9-slice border 36) and is exempt from the 24-button overflow, sitting at the top of its group; the category comes from TargetableComponent.GetCategory() (Revival-proven, mapped by name: Self/Friendly/Enemy/Neutral), never the plan's _category field; the 55 icon PNGs + objective.png are copied into RollPatchData at install. No click wiring, no numbers, no ordering sort, no selection (those are steps 3-5); the objective identification signal is unproven from the sources available here, so the three probes log once what they found and the overlay stays off if none fires. No hybrid change. QUEUED NEXT STEP: numbers/letters (step 3) - NOT built in this round. " + "v0.2.147 (bars % text nudge, Cleo's word 24 Nov ~04:26 EST - the dark-inside % text's % end touches the bar's border: the inside offset splits off from the shared +/-12, inside 12 -> 14 (the % is the top glyph, reading bottom-to-top, so its end sat only ~2.1 below the fill's top edge; at 14 it sits ~4.1 clear), the outside offset stays 12, threshold/colours/scale/rotation unchanged. No grid, toggle, shell or hybrid change. QUEUED NEXT STEP: numbers/letters (step 3) - NOT built in this round. " + "v0.2.148 (3D MOVEMENT button nudge, Cleo's word 24 Nov ~04:26 EST - the briefing-room toggle sits a little too high: AssemblyShiftUpPx 17 -> 15 (-2, a smidge), the whole assembly (row + box) moves down 2 px (pre-box shift 20 -> 18, expected row 86.1-110.2, frame 77.15-119.15, toggle at (-54.8, 98.2, 0.0)); RadioCentreOffsetPx -2.05, BoxTopExtraPx 6, threshold/colours unchanged. Label text unchanged (the rename is on hold - name list only, no build). No grid, bars, shell or hybrid change. QUEUED NEXT STEP: shell rotation fix (item 7) - NOT built in this round. " + "v0.2.149 (shell rotation fix, Cleo's word 24 Nov ~04:25 EST, item 7 of the bundle - the globe/map outer shell does not rotate properly when you roll: the grid lines were roll-blind by design since v0.2.77 (roll stays exactly 0, rotation from the forward vector only) while the markers became fully roll-aware in v0.2.101, so during any roll the markers swung around the sphere and the grid stayed put, diverging by exactly the roll angle. The fix inverts the ship's FULL rotation quaternion directly for the lines (Qlines = MapFrameRot * Qship^-1, the same marker frame the markers use: positions Ry(180) * Qship^-1 * relM, headings conjugated by MapFrameRot, live-verified in v0.2.93/101), so the grid counter-rolls with the ship and the markers stay on their grid lines; at roll 0 / pitch 0 this reduces to the settled yaw-flip behaviour (applied yaw still reads -heading). The +20.75 deg helm root rotation is NOT corrected here (it is common to the grid and the markers, both children of the root - a correction would put the grid 20.75 deg off the markers in yaw). The pitch direction flips as a consequence of the 180 deg marker-frame flip (the pole now tilts toward the nose when the ship pitches up, tracking the world-up marker; the old pitch sign was never live-verified, open since v0.2.80) and the applied roll reads -ship roll - both are open for the live test, exactly as the yaw sign was in v0.2.79. The per-axis LerpAngle is replaced by a quaternion Slerp (same lambda 12/s, same 0.05 deg deadband as a quaternion angle); the log line is extended to target/applied roll (throttled >= 5 deg, same as yaw/pitch). RULING CHANGE: supersedes the v0.2.77 NOT a full roll ruling and phase2-plan line 159. No grid, bars, toggle or hybrid change. QUEUED NEXT STEP: colour swatches (item 8) - NOT built in this round. " + "v0.2.150 (colour swatches, Cleo's word 24 Nov ~04:25 EST, item 8 of the bundle, the last one - colour swatches for the circle plane, the sphere, and the fresnel layer, lighter/darker variations, a gradient option, check the fresnel works: 8 swatches on M (Cyan Classic = the live values exactly, Cyan Dark, Cyan Light, Deep Blue, Teal, Violet, Amber, Gradient - deep indigo plane -> cyan shell -> bright white-cyan glow, stronger fresnel fade), each setting the shell, plane and fresnel glow-rim colours + emission and the lines fresnel centre factor; G steps the lines fresnel (gradient) strength through 0.25 -> 0.10 -> 0.50 -> 1.00 (off, lines uniform) -> back to 0.25, and M resets the fresnel step to the new swatch's own factor. N stays the snapshot (Cleo's ruling 24 Nov ~04:30 EST); M and G are verified free - the game's built-in defaults bind A/D/F/R/S/T/V/W (+ Q/Z in French), our own keys are N + the arrows, and M/G appear in the game's key-state table only as poll slots for GetAnyKeyDown (rebind capture), no game system acts on them. The fresnel check: the live log already proves it works (first pass 2266 verts, factor min 0.25 max 1.00, lines shader Sprites/Default, view camera Character Camera - the fade is per-vertex alpha on the grid lines only, disc/rings untouched); the fresnel log line now re-fires when the factor changes (M/G). The anomaly purple glow still wins inside an anomaly (it now lerps from the current swatch's glow colour, not the Cyan Classic const). The grid-lines PNG stays cyan in every swatch (its colour is baked in the texture - recolouring it would need per-scheme PNGs, not in this build). No grid, bars, toggle, shell or hybrid change. QUEUED NEXT STEP: numbers/letters (step 3) - NOT built in this round. " + "v0.2.151 (hardcoded 50/50 palette + icon size + icon tint, Cleo's word 24 Nov ~12:40 EST, live flight of 150 - everything works: (1) COLOUR - the M swatches are gone and the palette is hardcoded at the 50/50 midpoint of Cyan Classic (swatch 0) and Cyan Dark (swatch 1, his favourite): shell (0.12,0.36,0.48,0.15), plane (0.12,0.41,0.48,0.135), glow (0.12,0.36,0.48,0.09), emissions averaged the same way; the G key is gone too (he tried it - the fresnel is good as it is), so the lines fresnel centre is the const 0.25 again and never steps; N stays the snapshot. The anomaly purple glow still lerps from the GlowColor const. (2) ICON SIZE - the grid icons were a touch too big at 95% of the box height, just touching the button outline: 90% now (17.45 x 17.45 in a 32.24 x 19.39 box, ~0.97 units / ~6.7 art-px clear each side, about 3 art-px more than asked). (3) ICON TINT - the Polaris and escape-pod grid icons rendered WHITE in the 150 flight: the grid icon Image colour was never set (stays white from build, and the PNGs are white silhouettes), so the fix tints each icon with its marker's colour read back off the marker material (the TryApplyIconColor path) at slot-apply time, alpha forced to 1; log proof: Polaris 'Neutral_default' (0.76,0.64,0.20,0.50) gold, escape pods 'WireframeFriendly' (0.09,0.59,0.65,0.78) teal. Any read failure falls back to white (the 150 behaviour). The bars/grid BUILT log tags are bumped to (151) (they still read (147)). % bold verdict from the 150 flight: NO bold face exists (font 'UnitedSansSmCdBd SDF', no fallbacks), so the % text stays regular. Objective probes in the 150 flight: all three found nothing (BodyInfo record type 'AODPKCPPJDO' has no bool objective flag; MapIcon 'NavMapIcon' has none; no Body-typed objective member on NavMap/NavMapManager) - the overlay stays off. No toggle, shell, bars or hybrid change. QUEUED NEXT STEP: numbers/letters (step 3) - NOT built in this round. " + "v0.2.152 (icon tint ROLLBACK + box colour by marker colour, Cleo's correction 24 Nov ~13:21 EST, live flight of 151 - the 151 icon tint was WRONG: Cleo's ruling, emphatic, NEVER colour the icons, icons are ALWAYS white; the button BOX (skin/background) carries the entity's colour, not the icon. The 151 tint is removed (GridIconTintFor gone, icon Image colour forced white, _gridSlotTint state deleted); the marker-colour read stays and now drives the SKIN at slot-apply time: GridSkinFileForMarker picks the nearest of the six skin colours (enemy red #94131F, freighter gold #C2A333, anomaly purple #731AE6 base, friendly teal #1796A6, station #2B3D45, fallback grey #939393) to the marker's _Color by squared RGB distance, so the Polaris (marker gold 0.76,0.64,0.20) gets the freighter gold box and escape pods (marker teal 0.09,0.59,0.65) get the friendly teal box, with the icon white on both; while the colour is not read yet (colorFromIcon false, or white) the GROUP skin is used instead (the 146 behaviour), so a button is never left on the fallback skin for a colour that is merely late; the sort group is untouched (it drives sort order, not the skin); the -bright selected variant and the objective overlay derive from the skin file the same way (step 5). The re-exported anomaly_icon.png (softened fresnel, Cleo re-exported in Play mode, renamed on the PC from anomaly-icon.png to anomaly_icon.png, SHA FC36F863..., 22106 bytes) is copied into RollPatchData at install. No toggle, shell, bars, palette or hybrid change. QUEUED NEXT STEP: numbers/letters (step 3) - NOT built in this round. "
                + "v0.2.153 (anomaly boundary DIAG, Cleo's word 24 Nov ~13:38 EST - logging only, no visual change, no colour change (purple stays), no size wiring (the sphere marker stays 40 km), no grid change: (1) BOUNDING SPHERES - per anomaly, once per appearance, the AnomalyCloudVolume is resolved from SectorFXManager._cloudVolumes (matched by _sectorBody VALUE) and its _boundingSpheres field is read by type (List<CloudBoundingSphere> / CloudBoundingSphere[]; the field name is obfuscated, GetBoundingSphere has decoys so the field is read, never the method) and logged - sphere count, each sphere's Center + Radius + SqrRadius (volume-local units, with the volume lossyScale + Body Radius alongside), max radius x2 vs the current 40000 m marker; the volume + spheres are cached on the marker for the boundary check, with a bounded retry (first failure logs once, 20 attempts then give up). (2) SHIP STATUS EFFECTS - the live warnings are read off OpsPanel._activeStatusEffects (List<StatusEffectWarning>) and logged on change only (SensorsReduced, ScannersReduced, ShieldDrain, HullDmg, ...). (3) BOUNDARY - every 0.5 s the ship's world position is pushed through the volume's worldToLocalMatrix and tested against each sphere ((pos - Center).sqrMagnitude <= SqrRadius, the game's own check), logged on ENTER/LEAVE only with the distance to the sphere centre, the marker's rendered edge (realLongestM / 2) and the current status effects side by side - if ENTER fires exactly as the ship crosses the marker's edge, the 40 km size is right. The research (anomaly-how-it-works-2026-11-24.md section 6) already proved the effect starts at the bounding-sphere radius (the edge, intensity 0) and ramps to 1 at the centre - not at the model's midpoint. The size wiring comes after Cleo flies this and we see the numbers. No toggle, shell, bars, palette, hybrid or PNG change. QUEUED NEXT STEP: numbers/letters (step 3) - NOT built in this round. " + "v0.2.154 (icon grid step 3: numbers/letters, Cleo's word 24 Nov ~13:49 EST - 'Do both'): (1) PARSE - one function GridParseDisplayName(ms.name) -> (base, suffix), used by BOTH the icon fallback and the number label so they can never disagree: (a) number word ONE..TWENTY -> digit (defensive, zero observed); (b) last AND prev all-digits -> suffix = prev, strip BOTH (the double-number fleet form 'USS Saladin 9 1_' -> '9', never '1' for every ship); (c) last all-digits -> suffix = last, A1 RULE (Cleo 24 Nov, letter+number): if prev is a Greek word, suffix = its initial + last ('Bird of Prey Alpha 1_' -> 'A1'); (d) Greek word -> initial; (e) single A-Z letter -> itself; (f) else no suffix; base = name minus stripped tokens, upper-cased, leading 'USS ' removed; the '5' in 'D5' is never a suffix. GridDisplayNameBase is now a thin wrapper on the parse (the double form used to leave base 'SALADIN 9', matching no fallback key). (2) RENDER - icon left, number/letter right, white text: unnumbered keeps the icon centred; numbered shifts the icon left (centre -6.4, left edge 1 unit inside the button) and shows the suffix in white at the bars % text scale (0.55) in the freed right zone (label rect 12x8 at x 9.2); one deactivated label GameObject per button is captured at build (first TMP, else first legacy Text, never under a hand child), reparented to the button root and moved to the last sibling so the text draws above the icon and the objective overlay; text is written via the localizer-safe setters with read-back verification; the label scale resets to 0.55 on every apply. (3) FIT - measured live, not guessed: the TMP mesh-bounds reflection (the v0.2.135 pattern) measures each suffix once it lands (bounded retry, 120 frames); rendered = measured x scale must fit the 11.8-unit right zone, else the scale shrinks (floor 0.35) and the shrink is logged. No toggle, shell, bars, palette, hybrid, PNG, anomaly or grid-sort change. QUEUED NEXT STEP: ordering (step 4, hybrid decaying sort, 30 s hold) - NOT built in this round. " + "v0.2.155 (anomaly size wiring: true size + curve-aware scaling, Cleo's word 24 Nov ~14:48-14:53 EST - 'I'm down for the curve aware scaling... only when they're at like 20km or closer, we can ease it off out to normal curve scaling at 25km'): (1) TRUE SIZE - the marker size now comes from the AnomalyCloudVolume bounding spheres, not the 40 km constant: the 153 diag proved the effect boundary is ~17.6 km radius (ship ENTERED at 17.6 km, LEFT at 17.6-17.7 km, two anomalies), so the world radius is computed from the max bounding-sphere radius via the volume's localToWorldMatrix plus a live Unity->sim calibration from the ship/Body pair, falling back to lossyScale x 10, then to the 40 km Body-Radius fallback when the spheres never resolve; the true diameter is ~35 km. (2) CURVE-AWARE SCALING - anomalies only: the model's near edge lands at curve(D - R) (the game's own WorldToNavMap curve, same MethodInfo as the marker positions), so the edge touches the ship exactly at the boundary; full strength at D <= 20 km, eased to normal by 25 km (smoothstep), boost clamped [1, 3] (never shrinks below true size); the 40 km marker was already bigger than the true 35 km yet still left a gap at 0.01 km from the boundary, because the curve pushes the position outward while the size scales linearly - wiring the size alone would not close the gap. (3) GLOW - the purple outer glow now triggers on the true boundary radius (anomalyTrueRadiusM), not the 40 km marker, so it switches on exactly when the effect starts (~17.6 km) instead of at 20 km. No toggle, shell, bars, palette, hybrid, PNG, ship-size or grid change. The OpsPanel status-effect read still fails in flight (shows '?') - NOT fixed here; the distance boundary is the reliable signal. QUEUED NEXT STEP: ordering (step 4, hybrid decaying sort, 30 s hold) - NOT built in this round. " + "v0.2.156 (grid number/letter text 10% bigger, Cleo's word 24 Nov ~15:06 EST - the 154 letters worked great, make the text a touch bigger: GridNumTextScale 0.55 -> 0.605; a two-char suffix like A2 that does not fit the right zone at 0.605 shrinks back to 0.55 and never smaller (GridNumMinScale floor 0.35 -> 0.55), never stacked vertically - Cleo's shrink-back choice. Also removes the per-apply grid 'number label write did not verify' log: the TMP read-back (TstReadTmpText) has never returned a non-null string in any live session while SetText provably lands (the fit lines measure the rendered mesh, Cleo's 154 flight shows the letters), so it fired on every apply - 568 false positives in the 154 flight. The fit check (GridMeasureNumberFit, 'mesh never built') is the real verification. No toggle, shell, bars, palette, hybrid, PNG, anomaly, ship-size or grid-sort change. QUEUED NEXT STEP: ordering (step 4, hybrid decaying sort, 30 s hold) - NOT built in this round. " + "v0.2.157 (icon grid step 5 selection + step 6 hands + billboarded selection reticle + step 4 order index prep + anomaly ease 20-30 km, Cleo\'s word 24 Nov ~15:58 EST - the 156 grid looks good, text 10% bigger still but only when one line, then hands and selection as one build): (1) TEXT - GridNumTextScale 0.605 -> 0.6655, floor GridNumMinScale 0.55 -> 0.605: a suffix that fits on one line at 0.6655 uses 0.6655, one that would wrap to two lines shrinks to 0.605 and never smaller (the fit check is the one-line guard - suffixes are 1-2 chars with no space and TMP does not split a single word across lines). (2) CLICK + SELECTION - the 24 grid buttons are interactable in VR and on PC: the click passes through to the game\'s helm selection via MapBase.OnIconSelected(MapIcon) (the exact method the game calls on icon click, icon from NavMap.GetMapIconTransformForBody(body)), fallback ConsoleShipInterface.SetTarget(body.GetDetectable() as ITargetable) on the helm interface; the clicked button shows its -bright skin variant (single-select, latched) and the bright tile follows the GAME\'s helm selection, so Tab (CycleTargetEvent) and any out-of-grid selection move the bright tile too (read every frame from PlayerSpacecraft.get_HelmShipInterface() / get_TacticalShipInterface() GetTarget -> ITargetable -> SectorBody). (3) HANDS - the click hand DIAG is back on the grid buttons (HandWorldSnapshot at CLICK + the offer\'s VERIFIED line; the v0.2.125 open issue is VERIFY 0.362 m -> CLICK 49.473 m snap to world origin); each button\'s clone HandInteraction is refreshed at build (TstRefreshCloneHand: UpdateScaleInversion after final parenting + mouse-mirror + pose mirror + wrist-cache invalidate) and offered to the animators every frame (TstOfferCloneHand, the TEST-button pattern, 1 Hz throttle, re-offer if lost; RegisterTestButtonHand rescan+append only as a fallback if the offer yields 0). (4) RETICLE - two billboarded quads over the selected targets\' markers (helm-select.png for the helm selection, tactical-select.png for tactical; both PNGs new in RollPatchData): always face the camera, render queue 3105 (above the reticle queue 3104, the sphere lines 3103 and the entities 3102), 0.01 m toward the camera from the marker centre (tactical +0.002 m so the two never sit coplanar), spin clockwise together at 10 deg/s, default size 0.06 m; N/M dial the size +-10% per press (N bigger, M smaller, clamped 0.02-0.20 m, the chosen size logged) - N still snapshots when no reticle shows (the 151 ruling). (5) ORDER INDEX - the grid order (slot -> body) is stored every population refresh for the later < > arrows (GridSlotForBody accessor); the arrows themselves are NOT built. (6) ANOMALY EASE - AnomalyCurveNormalM 25000 -> 30000 (Cleo\'s word 24 Nov ~16:08 EST, 155 flight: the 20-25 km ease makes the anomaly get very big very fast): full strength at D <= 20 km, eased to normal by 30 km; the 25-30 km overlap with the distance shrink does not fight it (shrink first, then the boost compensates relative to the shrunk size). No toggle, shell, bars, palette, hybrid or ship-size change. QUEUED NEXT STEP: mission objective stuff. " + "v0.2.158 (selection-read fix, Cleo 157 flight 24 Nov ~16:32-16:33 EST - selection WORKS (39 clicks via MapBase.OnIconSelected, no delay) but the -bright skins never applied and the reticle never showed: ROOT CAUSE - SelReadTargetBody read the Body off the game selected target by the NAME 'SectorBody' (P2ReadProperty), but the ITargetable is obfuscated and has no member literally named that, so the read returned null every frame and the per-frame sync never saw a change (zero 'selection changed' lines, zero 'bright tile moved' lines) - so _selHelmBody stayed null, the bright skin swap never matched, and PositionReticle hid the reticle (its 'created' line fired, both PNGs ok, queue 3105). FIX - resolve the Body by TYPE, not by name: SelFindSectorBodyMember walks the target type hierarchy and returns the first field or property whose type is assignable to SectorBody (same pattern as GridFindBodyMember, name-agnostic), with fallbacks (the target IS a SectorBody; a SectorBody component on the target GameObject; the old name read last). A once-per-session diagnostic logs the resolution (target type, member found, body name) or the failure. The reticle positioning and the bright skin mapping are unchanged - they were never reached, not broken. Hands PARKED by Cleo (pose still vanishes on click) - NOT touched here. No toggle, shell, bars, palette, hybrid, PNG, text-size, anomaly or grid-sort change. QUEUED NEXT STEP: mission objective stuff. " + "v0.2.159 (reticle default 0.05 m + mission objective visuals, Cleo's word 24 Nov ~17:07 EST - the 158 bright + reticle work, he settled the reticle at 0.050 m (5.0 cm), and now the objectives): (1) RETICLE DEFAULT - SelRetDefaultSizeM 0.06 -> 0.05 (the size Cleo settled on in the 158 flight, ~16:57 EST log); N/M dial unchanged (+-10% per press, clamp 0.02-0.20 m). (2) SIGNAL - the real objective signal, found in Revival's names.map (decompiled game): the mission framework marks directive bodies with a DirectiveMarker (Body + HasDirective) on the MissionManager's DirectiveMarkerMonitor, and the NavMap toggles NavMapIcon.ShowDirectiveMarker from it. The three name-based probes (1-3, IsObjective/Objective/...) found nothing across many flights because those English names do not exist in the obfuscated game. Probe 4 reads the game's own members by their obfuscated names (MissionManager.Instance IEFBKOMBFGO -> DirectiveMarkerMonitor MINBIKODLCC -> _markerOfBody IKLMOALLGFM -> DirectiveMarker.Body MEPIKLNOAAB + HasDirective FKIEFJHNOMF, HasEnemy CFMNBCGAACP logged only), 1 Hz, AUTHORITATIVE and live (a body leaving the marker set stops being an objective, logged as cleared). (3) VISUALS - the objective.png overlay (built in 146, now driven by the probe), the drop line + plane dot turn orange #f9a132 for objectives (a second shared gradient material for the stalk, the dot texel re-bakes on the objective flip), and the entity glows: Cleo's objective-glow.png (his ruling 24 Nov - use his PNG, NOT a shader, so the entity material is never touched), a billboarded quad behind the model at queue 3102 (in front of the stalk 3101, behind the entity), 1.25x the model's current bound (capped at the normal entity cap so an anomaly objective does not fill the map), offset 20% of the bound behind the centre so it sorts before the entity and the entity occludes its centre. Hands PARKED - NOT touched here. No toggle, shell, bars, palette, hybrid, text-size, anomaly or grid-sort change. QUEUED NEXT STEP: ordering (step 4) - NOT built in this round. " + "v0.2.160 (selected-target detail panel + top-right target UI hide + N/M reticle dial removed, Cleo's word 24 Nov ~18:21 EST - 'I like it, looks good. Wanna build it?' on the revised block-out, with the constraint that the 3D model must not cover the text below): (1) DETAIL PANEL - in the empty right side of the UI box (right of the 24-entity grid, x grid-right+G to panel-right-G, 140.8 tall): a second clone of the selected marker's visual (same parts as the map icon, the marker's material so the colour matches; an anomaly keeps its own purple materials), fixed 0.07 m longest, live rotation copied from the marker every frame, positioned over the model slot and offset 0.045 m in front of the panel along the panel normal so it cannot reach back through the panel plane and cover the text; name (from the grid parse, base + suffix) + status, shield pie + % (blue #2791ca) and hull pie + % (red #852d35, pies 20 in 22-tall rows, Radial360 from the top, dark #0A1A22 disc behind each), distance + heading (the game's own ShowTargetInfo formula, world-frame bearing, D3 + degree sign), < > arrows at grid-button height (19.39) cycling the helm selection. Two text sizes only (Cleo's ruling): BIG 0.75 for the name, both % values, distance and heading; SMALL 0.60 for the status and the SHIELD/HULL labels. Name fit: one line at BIG, two lines at a word boundary (bottom-anchored - the name grows UP into the model slot, 32.4 -> 21.4, everything below never moves), then shrink to SMALL, then drop the status as a last resort; the name always shows. (2) STATUS SOURCE FOUND by the 160 research (decompile): the AI blackboard - SectorBody.GetTargetInfo().MFMBDCBJMPE, enum AI.BKABAGFMPFF (None 0, Engaging 1, Firing 2, Disengaging 3, Patrolling 4, Scanning 5, Disabled 6), re-read every 30 frames; blank for non-ships / null info. FIRING and SCANNING are shown - Cleo has an open ruling on whether those two should show or stay blank. NOT on tactical (TacticalTargetUI._statusLabel is subsystem ailments, not AI state) and NOT on MissionManager (directive state is objective state, not behaviour). (3) HEADING - the game's verbatim formula (ConsoleHelm.ShowTargetInfo): world-frame bearing from Vector3.forward to the direction-to-target, NOT relative to the own ship's facing (the provisional own-relative formula was wrong; the research proved it). (4) TOP-RIGHT HIDE - the game's own target panel is hidden while the detail panel is up and restored to its prior state when it goes away; the three TMP fields are NOT obfuscated (_targetNameText / _targetDistanceText / _targetHeadingText on ConsoleHelm); no parent panel field exists, so the parent is resolved live from _targetNameText.transform.parent (verified shared, path logged once) - the parent is deactivated unless it holds a Button/HandInteraction, in which case only the three text GameObjects are deactivated. (5) N/M DIAL REMOVED - the reticle size is hardcoded to 0.050 m (Cleo settled it in the 158 flight); N always snapshots now, M does nothing for the reticle. No toggle, shell, bars, palette, hybrid, PNG, anomaly or grid-sort change. QUEUED NEXT STEP: ordering (step 4) - NOT built in this round." + "v0.2.161 (detail panel fixes, Cleo's word 24 Nov ~18:58-18:59 EST - the 160 flight: the panel is in the right place and the status works, but five things were wrong): (1) TEXT BOXES TOO NARROW - every label wrapped mid-word (STATION -> SPA/CE/STA/TIO/N, SHIELD -> SHIEL/D, ENGAGING -> ENGAG/ING, 4.9 KM -> 4./9/K/M). ROOT CAUSE: the hug/fit measure the TMP mesh bounds on the SAME frame the text was set, but SetText only dirties the mesh - it rebuilds at the end of the frame (canvas update) - so they read the STALE mesh (the template's 'LOCAL' text, or the previous selection's text) and narrowed the rect to that stale width, then locked it. Proof: the name fit measured RAGUSA and OULU as the SAME 'rendered 34.5'. FIX: DetailSetLabelText records the frame the text was set on (_detailLastTextSetFrame); DetailMeasureLabelWidth returns 0 (not ready - the hug and the name fit already retry on a 0) while the frame has not advanced, so the hug/fit measure on the next frame, when the mesh is current. Safety net: the initial rects are widened so nothing wraps before the first hug runs (status 40 -> 80, shield/hull % 30 -> 40 with the % centre moved out to pie-right+2+20, SHIELD/HULL 40 -> 48, distance 40 -> 64, heading 40 -> 48). (2) MODEL TOO SMALL - Cleo wants it at least twice as big: DetailModelSizeM 0.07 -> 0.08 m (2x the live 0.037 m size; the 160 clamp min(slotH, slotW) x 0.95 capped it at the 0.039 m slot HEIGHT). The clamp is now by the slot WIDTH only (slotW x 0.95 = 0.11 m) - the model's longest dimension is its length (horizontal) and its vertical extent is only ~40-60% of that (D5 61%, freighter 38%, station 41%, Borg Cube 70%), so a 0.08 m model is ~0.03-0.05 m tall and fits the slot with at most a few units of dip. Forward offset 0.045 -> 0.055 m (still more than half the 0.08 m model) and a 6-unit upward bias on the model centre so the excess goes up (above the panel top, where there is no text) rather than down toward the name row. Cleo's eye is the verdict on text overlap. (3) SHIELD/HULL DETECTION - the pies/% showed '-' for every entity. ROOT CAUSE: the 160 read looked for MaxHealth/CurrentHealth/MaxShieldHealth/CurrentShieldHealth on the Body - those members do not exist on ANY Body type (the 160 flight log: DefaultShip, MeshSimBody, BorgCube, AnomalyCloudBody all read 'no MaxHealth member -> SET PIECE'). The health lives on AI.AgentShip and is exposed through SectorBody.GetTargetInfo() (the TargetInfoComponent, the same object the status read already resolves): EHMGJDHIMCJ = MaxHealth, GBNCJMFFIDI = CurrentHealth, ENKDCAEBMIH = MaxShieldHealth, ICOKADECALG = CurrentShieldHealth (each returns 0 when the AgentShip is null, so stations/anomalies/set pieces correctly show '-'). FIX: DetailReadHealthFracs tries the TargetInfoComponent path first (resolved once per selection, the four PropertyInfos cached by their obfuscated names) and falls back to the Body duck-type path. Logs once per body which path worked + the Max/Current values + the fractions (the 160 code had no logging in the health read). (4) ARROWS - clicks fired and the game methods resolved and invoked cleanly, but the selection NEVER changed (still 'Oulu_' after five next clicks). ROOT CAUSE: ConsoleHelm.OnSelectNextDown/OnSelectPreviousDown are no-ops when invoked directly (they likely only act on the game's own input path). FIX: the grid-order path is now PRIMARY - DetailCycle cycles _gridOrderBodies via GridSelectBody (the proven grid-click path) and only falls back to the game methods when the grid order is empty. (5) SHIELD/HULL TEXT COLOUR - the % and the SHIELD/HULL labels showed white/grey instead of blue/red. The 160 code set the labels grey by design (the plan said SMALL grey labels) and the % grey when there was no health. FIX: the shield/hull text is ALWAYS the row colour (shield % + SHIELD label -> #2791ca, hull % + HULL label -> #852d35, the same as the bars and the pies), value or not - the '-' renders in the row colour too. No mechanism change (the m_fontColor route already works). No toggle, shell, bars, palette, hybrid, PNG, anomaly or grid-sort change. QUEUED NEXT STEP: ordering (step 4) - NOT built in this round. " + "v0.2.162 (detail panel fixes round 2, Cleo's word 24 Nov ~19:34 EST - the 161 flight: the model looks better (bigger) and the pies WORK, but three things were still wrong): (1) TEXT BOXES STILL TOO NARROW - RAGUSA rendered as RAG/USA and PATROLLING / SHIELD / HULL / the distance as vertical stacks of single characters. ROOT CAUSE: the hug. The 161 one-frame defer did not fix it - the log proved the ratchet: the SAME text 'PROP - INDY_SOLARHUB' measured 60.4, then 54.5, then 48.8 across successive selections. The hug narrows the rect to a mesh-bounds measure that can be stale (the placeholder '—', the previous selection) or wrapped, then locks it forever; each cycle loses ~5-6 units until the rect is ~1 char wide. The distance text is re-set every frame as the ship moves, refreshing the global defer every frame, so the measures can block indefinitely and then land on a stale mesh. FIX: the hug is DELETED (DetailPlaceLabelHugged + DetailHugStaticLabels + the _detailHug flags are gone). FIXED WIDE rects, per Cleo's directive: left-column labels (name, shield %, hull %, distance) LEFT-aligned at the content left edge, right-column labels (status, SHIELD/HULL, heading) RIGHT-aligned at the content right edge - name 128.8 local (contentW / 0.75, the 161 rect only rendered 72.5 wide), status 80 (right edge at cR), shield/hull % 40 (left edge at pieRight), SHIELD/HULL 48 (right edge at cR), distance 64 (left edge at cL), heading 48 (right edge at cR). The alignment is set by REFLECTION (DetailSetTmpAlignment: the alignment enum is obfuscated, so the 'alignment' property is found on TMP_Text and the value parsed from its own enum type, 'Left' / 'Right'; legacy Text via TextAnchor; logged once per session - if it fails the labels stay centre-aligned in their wide rects, no wrapping, but not edge-aligned). The name fit still decides one line vs two lines (and shrink / drop status), but the measure is now ONLY a decision: DetailMeasureTextWidth, primary ILayoutElement.preferredWidth (font-based, immediate after SetText, no mesh, no ratchet - the direct tmp.preferredWidth member is obfuscated but the interface cast works), fallback the mesh-bounds measure; the source is logged once per session. The name rect width is re-set to contentW / scale whenever the fit changes the name scale, so a shrunk name still spans the full width left-aligned. (2) PIES UPSIDE DOWN - the fill started at the bottom. FIX: DetailSetPie rotates the pie Image 180 degrees (localRotation Euler(0,0,180)) so the fill starts at the TOP and sweeps down; fillClockwise stays true, the rotation preserves the sweep sense. (3) ARROWS STILL CANNOT BE CLICKED - ROOT CAUSE: the chevron label eats the raycast. The 161 flight log: ZERO 'arrow CLICKED' lines (last ones 18:58:07, the 160 session) while the grid fired 10 clicks in the same session; the arrows were BUILT three times and the arrow hands VERIFIED at the button, so the Button.onClick delegate never fired. The one structural difference from the grid: the grid deactivates its labels, while the arrows activate a chevron label stretched to fill the whole button - a live TMP Graphic with raycastTarget on by default, so the VR pointer raycast hits the label, not the button. FIX: the chevron label's raycastTarget is set false (TMP and legacy, the BarsCloneLabel practice), the Button enabled + interactable are asserted at build, and a 1 Hz self-check (DetailAssertArrowButtons) re-enables an arrow Button if anything disabled it at runtime and logs the repair. DetailCycle (grid-order primary, 161) is unchanged. No toggle, shell, bars, palette, hybrid, PNG, anomaly or grid-sort change. QUEUED NEXT STEP: ordering (step 4) - NOT built in this round." + "v0.2.163 (anomaly display names + hull red #bd1927 + single variables, Cleo's word 24 Nov ~20:14-20:19 EST - the 162 flight: it all works really good now, arrows work, but anomalies read as an odd internal name): any entity name containing ANOMALY or ANOMALIES anywhere (case-insensitive) now displays as exactly ANOMALY. The rule lives in GridParseDisplayName, the single name parse, so it covers both display paths at once: the detail panel name (DetailFullDisplayName) and the grid number/letter suffix (GridSuffixFor - an anomaly shows no suffix). The game's own names are internal ids (Anomaly_Sphere_01_Faint_c, AnomalyCloudCone_Alt2, AnomalyCloudSpherical_Alt2_M05b, all seen live in the 162 session). Display only: the Body, the icon lookup and the classification are untouched - anomalies still short-circuit to anomaly_icon.png before the fallback, and the fallback table already maps ANOMALY to anomaly_icon.png, so the icon is unchanged either way. Logged once per raw name. (2) HULL RED #bd1927 - Cleo's pick 24 Nov ~20:18 EST (his word: try #bd1927): BarsHealthInfill #852d35 -> #bd1927 (189,25,39), the single shared variable, so the bar % text, the hull pie and the hull text all change together; the bar fill itself is the health-bar-inner.png pixels (BarsMakeImage tints white, no tint), so the PNG is recoloured #852d35 -> #bd1927 (all 16384 pixels, alpha preserved) and pushed to the UI source, and the install script re-copies it into RollPatchData (new hash C46F1B0F..., 609 bytes). The shield blue #2791ca is untouched. (3) SINGLE VARIABLES - verified in this build (Cleo 24 Nov ~20:19 EST): BarsShieldInfill and BarsHealthInfill are each defined exactly once (SphereMap.cs 7016/7015) and the bar % text, the pies and the detail labels all reference those shared variables - no duplicate literal, no second definition; the only separately-baked colour was the bar-fill PNG (see (2)). No toggle, shell, palette, hybrid, anomaly-size, text-size or grid-sort change. QUEUED NEXT STEP: ordering (step 4) - NOT built in this round." + "v0.2.164 (top-right target panel containers hidden + grid step 4 ordering, Cleo's word 24 Nov ~20:34 EST - the 163 flight: 'done and looks good', hide the old target panel containers and do the grid sorting relevance): (1) TOP-RIGHT HIDE, CONTAINERS - the 160 hide only removed the three texts: the live log proved why (the name parent is .../Target_Info/Name, shared False, 2 children - the three texts do NOT share a parent, so the 160 parent-deactivate never fired). FIX: resolve the LOWEST COMMON ANCESTOR of the three text GameObjects (expected .../Target_Info, one level above the Name panel) and, when it holds no Button/HandInteraction and sits within 2 levels of the name text, deactivate the whole panel (mode 1, prior state recorded, restored on toggle-off). When the ancestor holds interactive components, or sits too far up, hide the visual children only (mode 2): deactivate each non-interactive direct child of the ancestor (sub-panels and backgrounds go away together) plus the ancestor's own background Image, and hide just the text where a sub-panel stays for an interactive part; every hidden GameObject + the Image enabled state is recorded and restored exactly. The resolve logs the three parent paths, the ancestor path, depth, child count and the mode, so the live log names what was hidden. (2) GRID ORDERING, STEP 4 - the hybrid decaying live sort (the plan + Cleo's 14:23 EST refinement): the slot order is now a persistent DISPLAY order, not the instant target order. New bodies insert at their target rank at once (insertion priority - a new enemy/friendly/freighter appears ahead of the stations/set pieces even if they were there first); stations/set pieces (Station/Other) re-sort freely with no hold; two existing bodies in the combat groups (Enemy/Freighter/Anomaly/Friendly) only swap after their distance inversion has held for 30 s (per pair, GridOrderHoldSeconds); the mission objective always moves at once (it sits at the top of its group). A hold resets if the order flips back inside the 30 s (logged when it ran 5+ s). The group order, the objective exemption from overflow and the 24-slot cap are unchanged. Each ordering decision is logged (insert / immediate move / hold started / swap after hold / hold reset), so a live failure attributes to its piece. No toggle, shell, bars, palette, hybrid, PNG, anomaly or text change. The colour palette is NOT in this build (deferred - Cleo chose the hide + ordering now). QUEUED NEXT STEP: the colour palette (all UI colours in one central place, for porting to other bridges)." + "v0.2.165 (dead-code build, Cleo's word 24 Nov ~22:18 EST - audit-verification steps 1-3: the 18 dead test/freighter prototype methods removed (CreateTestButton / CreateFreighterButton + their Update / Destroy / Clicked helpers + TstSelectButton / TstHandOwnerSide / TstFindButtonAncestor / TstIsDescendantOf / JoinCapped, about 900 lines), the 39 dead _tst / _frt backing fields removed, the 10 unread fields removed (declaration + write + reset), [BepInPlugin] version string 0.2.100 -> 0.2.165. KEPT live: the whole hand-offer path (TstOfferCloneHand / RegisterTestButtonHand / TstRefreshCloneHand), the label setters (TstSetTmpLabel / TstSetLegacyLabel / TstReadTmpText), TstMethodWalk, TstCanvasAndNavRect, HandWorldSnapshot, the shared _tstOffer setup fields. No behaviour change: grid, detail panel, bars, reticles identical to 164. " + "v0.2.166 (per-frame performance build, Cleo's word 24 Nov ~22:21 EST - speed up the code without anything stuttery; audit-verification steps 4, 5, 6, 7, 10, 11, 12, 13, 14; step 17 PollAxis delegate LEFT OUT - one cached Invoke per frame is negligible and a bound delegate would have to mirror _axisGetter's lifecycle across trackpad recreation: (1) TICK GATE - the five sphere-visual calls in Tick (lines rotation, lines Fresnel, markers, anomaly glow, anomaly boundary diag) now require _root.activeSelf as well as _root != null, so while hidden (toggle OFF or IMPULSE/WARP map) they do no FindObjectOfType / per-BodyInfo reflection / mesh upload; mode buttons / panel / bars / grid / detail stay ungated by design; state re-applies from live reads on the first visible frame. (2) GRID HAND STRING - GridOfferHands checks the per-button 1 Hz tickAt before calling TstOfferCloneHand (the same throttle the method's first line applies), so 'grid button ' + i is only built when the call proceeds, not 24x per frame. (3) FRESNEL - lines Fresnel now uploads mesh colours change-only (maxDelta > 0.02, mirroring the anomaly path) and both Fresnel paths use f * f instead of Mathf.Pow(f, 2f) (both exponents are const 2.0f). (4) TURNING MODIFIER - RefreshTurningModifier throttled to 0.5 s (TurningMod only changes with crew/power allocation). (5) MARKERS - NavMapManager cached (one helper shared with the detail heading); P2ReadField caches FieldInfos per (type, name) including nulls; the seen HashSet is reused via Clear. Per-frame position/rotation/size math untouched. (6) GRID POPULATION - rebuild/sort at 5 Hz (0.2 s), forced at once on a selection change so the bright tile still follows within one frame; candidate/shown/display/work/held lists reused via Clear; GetRange replaced with a direct loop. The overflow list stays freshly allocated (retained via _gridLastOverflow). The 30 s hold timers read Time.time and are unaffected. (7) DETAIL - DetailHeadingDeg uses the cached NavMapManager; FindHealthMember results cached per (type, leaf name) including nulls. (8) ENGINE - yaw backing-field FieldInfo resolved once (AccessTools.Field, property fallback kept, one-time WARNING kept); warp/impulse state read once per BatchFixedUpdate tick in the prefix and shared with the postfix + the elevation spring (the old code ran the 4-Traverse chain twice per tick); the prefix skips the yaw/spring/forward-speed reads entirely when the toggle is OFF (the postfix never consumes them then). (9) VIEWSCREEN - the Marker Component per bracket holder cached in a small list with a linear ReferenceEquals scan (no GetHashCode/Equals assumptions on game types); stale holders clear at 32 entries. Motion stays per-frame throughout: marker positions/rotations, shell rotation, detail model preview rotation, reticles. No toggle, shell, bars, grid-order, detail, palette, hybrid, PNG, anomaly or text change. QUEUED NEXT STEP: the colour palette (all UI colours in one central place, for porting to other bridges). " + "v0.2.167 (three bug fixes from Cleo's 166 flight, 24 Nov ~23:03 EST): (1) MODE SIGNAL - MapBase.InFlatMode never existed in the live assembly (no InFlatMode/_floatState/_floatAmount/FlatMode in the MapBase decompile), so ReadFlatMode returned true forever and the sphere + detail panel + model never hid on IMPULSE/WARP; the real signal is HANMHAJBDCE (float state Down = flat/LOCAL), with HBFKMBOBJLE field and MGNMJIOCOII amount fallbacks; LogFlatMode now reads the real fields. (2) HANDS - the offer appends clones to the console list (DPAFLMHJMEC) but IsInteractionAvailable only scans the built array (BDHOELKPOIF), and the rebuild never reads DPAFLMHJMEC during normal play (OIMPBCDHKCO branch), so clones were available on 0/6 animators forever; a BatchUpdate postfix now feeds the live grid/arrow clones through the game's own GBNAFACIFDJ(List) after every rebuild (idempotent, bounds-checked, helm-serving animators only); the click DIAG now reads the real hand position via OLLFEKPLDAH (the old read was the animator's rig-root transform, hence hand world=(0,0,0)); arrows get a build-time hand refresh like the grid. (3) ARROWS - byte-identical 162->166, so the failure is runtime state, not code; the 1 Hz self-check now re-asserts last-sibling + chevron raycastTarget=false + targetGraphic live, and a bounded raycast DIAG (build + first mode switch) names whatever eats the click. QUEUED NEXT STEP: Cleo's flight check (model hides on IMPULSE/WARP, hands press grid + arrows, arrows cycle again). " + "v0.2.168 (tactical station, first pass, Cleo's word 25 Nov ~00:02 and ~00:05 EST - hide the 2D map, put in the 3D sphere with -20.75 and try it out, do not overthink it): (1) SPHERE - the tactical station gets the SAME 3D map helm sees, just rotated: TryCreateTac reuses CreateSphereFor with TacticalStationYawOffsetDeg = -20.75 (inferred, not measured - the flight eye-check decides; if markers sit ~41 deg off, the sign is wrong, not the magnitude), same markers feed, same curve, same shell/lines/glow; Tick drives it (visibility gate, per-frame markers, centre-ship retry, 1 Hz flat-hide re-scan + marker-colour re-check + rebuild). (2) 2D MAP HIDE - the tactical flat map hides like helm's (component-disable, keepers kept, never destroyed, restored on toggle-off / IMPULSE-WARP / sphere down); a mirror of the helm flat-hide with tactical fields, so helm is byte-identical. (3) GRID - the tactical grid clones the helm grid container (same 24 buttons, same layout, scaled to the freed 2D-map rect, number floats copied unscaled in button-local units); one shared display order applied to both grids; the bright tile follows the TACTICAL selection (_selTacBody, never cross-wired); clicks select via the tactical NavMap + tactical interface (MapBase.OnIconSelected, then SetTarget fallback); hand offer through the shared template. (4) DIAGNOSTICS - TacDiagSurvey logs the tactical NavMap (canvas, localPos, path), the panel yaw read vs the -20.75 applied offset, the 2D map object and the hologram if found, and the duplicate top rows, alongside the helm equivalents; the tactical flat-hide hierarchy log names every node under the tactical NavMap. NOT in this build (Cleo's scope): no tactical detail panel, no duplicate-row hiding, no hologram removal, no hands work. QUEUED NEXT STEP: Cleo's 168 flight check (tactical sphere placement + -20.75 eye check, 2D map hidden in LOCAL / back in IMPULSE-WARP and on toggle-off, tactical grid buttons + bright tile follows the TACTICAL selection, tactical click changes the tactical target only)." + "v0.2.169 (try-again after the 168 flight, Cleo's word 25 Nov ~00:53 EST - revert to 167 and try again): (1) MODE SIGNAL DIAGNOSTIC - 168 showed nothing because ReadFlatMode reads BACKWARDS: HANMHAJBDCE returned false from the first read in the 168 flight, so the code believed IMPULSE/WARP the whole flight and every LOCAL-only element silently did nothing (both sphere CREATED lines say 'toggle ON, mode IMPULSE/WARP, sphere hidden'; zero bars/grid/detail/flat-hide lines; the joystick hand was VERIFIED, so the 167 hands fix works). NO invert yet - this build logs the raw values on every mode read so the flight proves the polarity: the sphere CREATED line and both mode-transition lines now carry the raw HANMHAJBDCE property read, the HBFKMBOBJLE state string and the MGNMJIOCOII amount, plus the derived flat value and which signal resolved, via one shared FlatModeRawValues helper. If the flight shows HANMHAJBDCE false on LOCAL and true on IMPULSE/WARP, the invert is one line in ReadFlatMode next build; if true on LOCAL, the signal is fine and the cause lies elsewhere. (2) TACTICAL NAVMAP SIGNATURE - 168 matched the CAPTAIN's NavMap (NavMap_ConsoleCaptain, canvas 'Contact List', localPos (0, 6.7)) because the candidate was ambiguous; the 168 flight survey PROVED the real tactical one: NavMap_ConsoleTactical, canvas 'Canvas-TacticalTopLevel', localPos (109.3, 1.5), path Bridge/Art/TacticalRoot/Interface-Tactical/Canvas-TacticalTopLevel/BasePanel/Main Panel/NavMap_ConsoleTactical. FindTacNavMap now matches that signature; the sphere and grid are built on it, not the captain's. No sphere/grid/bars/detail code touched (it never ran - its gate was false, not broken). QUEUED NEXT STEP: Cleo's mode-cycle flight (LOCAL -> IMPULSE -> WARP -> LOCAL) reading the raw values off the log, then the invert if the polarity proves backwards." + "v0.2.170 (assume-LOCAL fallback restored, Cleo's word 25 Nov ~01:44 EST - he just wants the 3D map back): (1) FALLBACK - ReadFlatMode now returns true (assume LOCAL) ALWAYS, the v0.2.85-166 behaviour. The 169 flight proved the 167 signal is FROZEN, not backwards: six raw reads across two missions and both stations, all byte-identical (HANMHAJBDCE=False, HBFKMBOBJLE=GoingUp, MGNMJIOCOII=0.00), and ZERO mode-transition lines even though Cleo flipped LOCAL -> IMPULSE -> WARP -> LOCAL (his screenshot proves the game was in LOCAL). Inverting a frozen-false read would show the sphere in every mode including IMPULSE/WARP, so no invert. The 167 mistake was trusting a read that never changes; never trust a signal that has not been proven to change. The 2D flat-map hide follows the same gate, so the 2D maps stay hidden - the accepted interim behaviour. The sphere will also show on IMPULSE/WARP until a real signal exists, exactly as 85-166 did. (2) SIGNAL HUNT - the parked v0.2.87 Step 1b probe log was finally read: NO member demonstrably changed across modes (no mode cycle ever happened in that session - the flat-map HIDDEN lines say LOCAL throughout, then the session goes quiet). get_InFlatMode (MapBase + NavMap) read False on LOCAL and stayed frozen; _lockIn3dMode stayed True; NavMap._plotterMode stayed False; _floatState/_floatAmount do not resolve on NavMap (they live on MapBase as HBFKMBOBJLE/MGNMJIOCOII). The ONLY members that ever changed were the MainPanel mode-button actives (btn[MapSlider] and btn[NavMap_ConsoleHelm], False -> True at 17:01:54 in LOCAL) - one flip, no return, ambiguous (mission-intro activation vs a mode flip), so NOT wired here; it is the prime candidate for 171, to be proven by a fresh 1 Hz change-only dump of every MapBase (12 props + 36 fields) and NavMap (10 props + 62 fields) member across a real mode cycle. The raw-value logging from 169 is kept on the CREATED + transition lines. QUEUED NEXT STEP: Cleo flies 170 and confirms the map is back in LOCAL; then 171 wires the proven signal." + "v0.2.171 (Cleo's word 25 Nov ~03:27 EST - 'Fix this now': the three 170-flight bugs + the tactical-panel measurement diag. (1) TAC FLAT HIDE - the one-time sweep + recorded-list-only rescan let late icons stay visible (the game re-enabled 4 components at 03:07:47, a minute after the sweep): the rescan now re-sweeps fresh every 1 Hz (Graphic + Renderer + Button + HandInteraction, restore list kept, never reset except on a new NavMap instance), held components are re-hidden per-frame like helm (the old 60 s throttle gated the work, not the log), HideOneSetTac actually re-disables held components the game re-enabled (it used to count them and leave them on), and MapBase _iconParent / _iconParent2ndPass are resolved by reflection and swept when under the tactical canvas outside the NavMap subtree (shared parents logged and skipped). (2) HELM HANDS - the log corrects the report: both stations cycled offered -> available ~5 s -> lost -> re-offer every ~11 s; helm verified once (03:07:06-11) while tac held 40 s; root cause, the 167 postfix never fed a hand in the whole session (zero inject lines) - it fed helm hands only, its gate needed the console list to currently hold a clone, and its bounds/invoke failures were silent: the postfix now feeds the tactical grid hands too, gates on either console plus an ever-served animator set (cleared on grid rebuild), feeds a partial list when the 128-entry array is nearly full, logs invoke failures, and reports a 60 s summary (calls / feeds / served animators) so the next flight proves the mechanism. (3) RETICLES - both quads were children of the helm root and positioned from the helm pool, so the tactical reticle rendered on the helm sphere and nothing showed on tactical: a second pair is cloned onto the tactical root (helm-select.png for _selHelmBody, tactical-select.png for _selTacBody), positioned from _tacMarkers through _tacRoot, 0.050 m, queue 3105, 10 deg/s, created lazily when the tac root exists. (4) MEASURE DIAG - TacDiagMeasure logs the plan section 2.3 numbers once per session (canvas/BasePanel/Main Panel rects + nav-frame definition, section rects, shield-label rects, zoom buttons, phaser segments + BURST + title + bar container/layout, defense_readouts children, bottom-strip candidates, old NavMapButtons, warn-icon search, TargetOverview texts) plus a stray-visuals enumeration of map-icon components outside the tac NavMap subtree. " + "v0.2.172 (tactical panel rework Rev 3, Cleo's word 25 Nov ~04:22 EST - 'Build 172 first'): (1) TACTICAL BARS - clone of the helm bars at helm scale, in the tac nav rect (shield centreX -22.7, health 0.9, bottom 63.9, height 140.8, ship-name label included, divider right of the label, grid left = divider right + 6 = 33.06); own-ship values from the shared sources (station-independent), 4 Hz poll, same colours / 0.80 threshold / % text inside the bars. (2) TACTICAL DETAIL PANEL - clone of the helm panel (model 0.08 m, name + status, shield/hull pies + %, distance + heading, single < > arrow row), reads _selTacBody + _tacMarkers, top-aligned with the bars (topY = navTop 204.7, bottom 63.9, content 96.8 wide); NO top-right hide on tactical (that is the separate TargetOverview hide). Arrows cycle the TAC grid slot order via GridSelectBodyTac, fallback ConsoleTactical.OnSelectNextDown/OnSelectPreviousDown (resolved the same way as the helm one). (3) GRID RE-ANCHORED LOWER - gridLeft = tac bars block right (33.06), gridTop = navTop - 53 (151.7); the grid MOVES, it is not rebuilt, and it waits for the tac bars first. (4) CHEVRON ROW - the whole MapSlider (zoom -/+ are glyph sprites on its track, not Buttons) far left, shield status texts (label_shieldStatus + Shield Integrity Display + tmp_toggle_label, the label separated from the toggle GameObject into the middle) middle, bare toggle right; closed-loop moves in the current parents (no strip container exists), strip Y measured live. (5) PHASER BAR - the one structural rebuild: _phaserSubsystemPowerMeter resolved live via reflection (5 real segments, not the diag loose 8); the HorizontalLayoutGroup is disabled and the segments re-laid vertically bottom-to-top in array order; PHASERS title CCW 90, BURST shorter + rotated CCW with phaser-burst.png (new icon child, counter-rotated CW 90 so the glyph reads upright); fill direction verified live (full end at top, depletes downward). (6) TORPEDOES tucked left against the compressed phaser box (gap G = 6, from the measured phaser right edge). (7) SCANNING TRIM - block narrowed until scanningRightX == torpedoRightX (hard rule, from the measured torpedo right edge); rows untouched, statusIcon2 slot kept. (8) DUPLICATE TOP ROWS - TargetOverview hidden per the helm rule (parent only if no Button/HandInteraction in the subtree, else texts alone), gated on the tac detail panel being built; display-only, never SetTarget(null). Every chop step restores on toggle-off / sphere down (keepers rule). Hands fix + mode signal probe still separate tracks; hologram still 173." + "v0.2.173 (mode-signal probe, Cleo's word 25 Nov ~04:41 EST - separate push after 172, logging only, no behaviour change, no UI change: (1) 1 Hz CHANGE-ONLY dump of every MapBase + NavMap member (re-enumerated live by reflection, DeclaredOnly, both stations) + the MainPanel mode-button actives (MapSlider + the NavMap GO itself), first dump per station a silent baseline with the key candidates logged once, later dumps one compact line per change set, 60 s heartbeat proves the dump is alive. (2) Harmony prefixes on MapBase.StartFloatingMode / StopFloatingMode (registered in RollPatch.cs next to the NavMap.BatchUpdate diag). DECOMPILE FINDING (MapBase.cs, checked before building): Start/StopFloatingMode are the ICON-HOVER float, not the LOCAL/IMPULSE/WARP mode - MapIcon.OnPointerEntered calls StartFloatingMode (HBFKMBOBJLE = GoingUp), OnPointerExited calls StopFloatingMode (QueuedDown, CNBBNJDANHD = now); HANMHAJBDCE is HBFKMBOBJLE == Down; the stepper animates MGNMJIOCOII 0->1 over _secondsToAnimateZ (2 s) GoingUp->Up and 1->0 GoingDown->Down, but QueuedDown->GoingDown is BLOCKED while _lockIn3dMode (a [SerializeField] prefab bool, never assigned in code; the 87 probe read it True on helm), and Start() floats the map at once when it is set - so a _lockIn3dMode map can never settle to Down and HANMHAJBDCE stays false, consistent with the frozen 168/169 reads. Unexplained: HBFKMBOBJLE frozen at GoingUp with MGNMJIOCOII frozen at 0.00 - the stepper should reach Up/1.00 in 2 s; the probe measures whether the stepper ticks on the instance we read. ReadFlatMode still assumes LOCAL until a signal is PROVEN by a flight (LOCAL -> IMPULSE -> WARP -> LOCAL from helm, tomorrow); nothing here wires any member into the gate. " + "v0.2.174 (hands three-measures diag, Cleo\'s word 25 Nov ~04:41 EST - separate push after the mode probe, PC on, door open all night): LOGGING ONLY, no behaviour change, no fix. (1) 1 HZ PER-ANIMATOR DIAG (HandsDiagTick, called from Tick\'s 1 Hz section next to ModeProbeTick, toggle-independent): per animator in the manager\'s dict, all three measures side by side - console-list membership (clone in DPAFLMHJMEC?), live-array membership + count (clone in PICAKAPMNMM[0..ODFEKNNBKBP)?, scanned the postfix\'s own way), IsInteractionAvailable(clone) - plus which console it serves (list holds the helm template/clone vs the tac clone), which rebuild branch it takes (ILKBPGBMNLC / PEDDEKPBJDL / OIMPBCDHKCO / else), its current console (KHDENOMKIJE), and whether it is the local player\'s (Camera.main pawn root). Change-only lines + a 60 s heartbeat with the counts and the local hand position. (2) FALLBACK RETURN LOGGING - every RegisterTestButtonHand call site (helm/tac grid, helm/tac detail arrows, tac chop zoom/toggle) now logs the returned string when it is NOT a 'hand registration:' success, so the helm fallback\'s silent failure is visible at last. (3) LOCAL HAND AT VERIFY - the VERIFIED line now appends the local animator\'s HandWorldSnapshot (Cleo\'s own hand, not the first available crewbot one). DECOMPILE (HandAnimator.cs, read before building): IsInteractionAvailable scans BDHOELKPOIF[0..NMPLKOMLFJB), and ODFEKNNBKBP IS NMPLKOMLFJB; the rebuild MLNEOCMIDFM resets the count to 0 every run and its steady-state OIMPBCDHKCO branch feeds BDHOELKPOIF from INEDHKJCEJE + OCLCDDKECII + MAINAGDHGLN only - DPAFLMHJMEC is NEVER read there, so the clones the offer appends to the console list drop out of the built array at the next rebuild, and the postfix feed (which lands, 0 -> 26 live) is wiped within a frame; the else branch DOES feed DPAFLMHJMEC, which is why the verify passed once at mission start. The diag flight (tomorrow: a normal mission, press helm grid buttons) proves which animators take which branch and whether the live array ever holds a clone at sample time. Hands fix is the next separate push, after a flight proves the diag; hologram renumbers to later." + "v0.2.175 (tactical chop RETRY, Cleo's word 25 Nov ~13:38 EST - 'Retry the chop but you need to be mindful about where the tactical station screen actually is. and how to properly chop and rotate the UI.': (1) ROW - bars+grid+detail re-anchored to the FACE (BasePanel space), not the 2D-map nav rect: row bottom = weapons top + 6, row top = bottom + 140.8, bars left = Subsystems right + 6, grid 53 below the row top, detail to the row top - the 172 row overflowed the nav rect by 48 and the arrows did not click. (2) PHASER - PhaserPips (80.2x9.6, the real power bar - the 5 Range Indicator pips were the wrong object) rotated 90 deg CCW into a vertical bar, box shrunk to ~108, title re-placed from the real bar, BOTH BURST labels hidden with a 1 Hz re-assert, spr_topBars divider resized to boxW - 12. (3) BARS LABELS - the % / ship-name template is extracted and retried at 1 Hz (the 174 NO TEMPLATE LABEL was timing: tac bars built before _helmNavMap resolved). (4) CHEVRON - strip moved to the TOP of the face (y 200..228, centres 214): the 174 strip at face bottom +14 is behind the console lip and invisible from the seat; the mockup's bottom spot is on the lip, which has no UI surface. (5) SCANNING - trim for real: container + GridLayoutGroup cellSize + rows + highlights, all recorded for restore (the 172 container resize was never recorded, and the rows were never trimmed). (6) ARROWS - raycast diag falls back to Camera.main when canvas.worldCamera is null and logs the camera + world position (the 174 screen=(-1.3, 49.8) was a broken projection). (7) SOUND - tac grid buttons + detail arrows re-point their ConsoleUIAudioComponent _emitterTransform to the tac clone (decompile-proven: every play does SetGameObjectOverride(_emitterTransform.gameObject) then Play()). (8) ORBS - TryBuildMarkerModel / TryApplyIconColor / UpdateMarkerColours take a tactical flag and resolve icons from the marker's OWN station NavMap, falling back to helm. No hands change, no AI, no phaser indicator, no palette." + "v0.2.176 (tactical panel FROM-SCRATCH boxes, Cleo's word 25 Nov ~14:56 EST - 'the chop is done, make the phaser and scanning boxes from scratch': (1) BLOCK - bars/grid/detail are 1:1 copies of the helm panel at the same relative position (panel rect from TstCustomPanelRect(tacNavRect), bars/grid/detail by the helm formulas - no more face-anchored row); tac background-ui.png panel behind the block. (2) PHASER - original background hidden, our own background-ui.png background; vertical PhaserPips bar kept (rotation correct); broken rotated title hidden, our own upright PHASERS text; old BURST button hidden; NEW vertical FIRE button (select-blank.png 1:2 + phaser-burst.png icon, right of the bar) invoking the old button's onClick. (3) TORPEDO - background replaced with our own, contents as-is. (4) SHIFT LEFT - phaser/torpedo/scanning stacked in the left column. (5) SCANNING - full from-scratch, dynamic rows from the live scan data (checkmarks + names, life signs/cargo counts), no hull/shield/status text; original moved off-screen. (6) ICONS - the 175 regression fixed (grid + map entity icons show again). (7) CHEVRON - strip to the face bottom, one line, visible bottom -105.6. Dead TacChopRtOrig code deleted. No hands change, no AI, no phaser indicator, no palette." + "v0.2.177 (tactical panel fixes, direct in code, Cleo 25 Nov ~20:07 EST - the Unity scene editor is parked, the web tool is out, fix it directly using the real layout from the full dump C:\\STBCFULLDUMP): (1) PHASER ROTATION - Tac176BuildPhaser re-applies the 175 recipe (disable the Phasers - Direct Fire VerticalLayoutGroup, re-parent PhaserPips onto the box, rotate 90 CCW, box-left) BEFORE measuring, so the bar is vertical again (dump: spr_barFG 9.5x81.1 rot 90) and the FIRE button sizes from the rotated bar (~40x81, was 4.7x9.4). (2) CASCADE - the 176 analysis blamed the own-ship icon, but the log proves the tac bars DID build and the grid waited on a bad sentinel: TacBarsBlockRight is legitimately -99.4, so `<= 0f` was true forever; the grid now waits on a _tacBarsLayoutMeasured flag set by TacBarsMeasureLayout. BarsResolveSources falls back to the tac NavMap own-ship icon when the helm one is null (176: tac centre ship built 16:32:03, helm icon never appeared); the tac poll reports the real _barsFailReason instead of the stale \"not built\"; UpdateTacChop runs Tac176Poll() even while the chop is still building, so the scan mirror + interactable mirrors run from the first frame. (3) SCAN - the \"STRING\" template placeholder is treated as unpopulated (never baked into our rows); new rows start blank and a stale name clears when the original goes back to unpopulated. (4) TORPEDO - the DISARMED label is tmp_toggle_label under ToggleSlider_armTorpedos (dump + 174 inventory). (5) GRID ICON - \"SPACE STATION\" added to the fallback table (the table only had \"STATION\") + a station group fallback, so ?-model entities get their icon from the same classification as the sphere marker. (6) CHEVRON - strip raised 28 (centre -63.6, band -77.6..-49.6) so the shield status clears the console lip; known tension: the left-column stack bottom (-78.1) now overlaps the raised chevron band (zoom puck on the torpedo box background) - boxes are NOT resized, flagged for the layout pass. No Unity scene change, no web-tool change, no EnemyAI change, no hybrid change, no new PNG. No hands change, no AI, no phaser indicator, no palette." + "v0.2.178 (tactical panel layout from Cleo Layer Editor drawing, 25 Nov - his layout is the authority: (1) PANEL - the helm-copy block is 320x158 at x 2..322, y -101..57 (helm size, not the layout 334x174); bars/grid/detail derive from it as a 1:1 helm copy, shifted right 172 / down 52. (2) BACKGROUNDS - phaser, torpedo and scan backgrounds are standalone background-ui.png 9-slice canvas rects, isolated from the controls on top so they resize independently. (3) PHASER - bar to the layout centre (-314.9, -59.0, dump size 9.5x81.1), FIRE button 22.9x49.7 at (-292.0, -75.55) with the phaser-burst icon, wired to the old fire button; no PHASERS title (his layout has none). (4) TORPEDO - longer box 182.9x115.9 at (-166.25, -59.0); the game torpedo controls (DISARMED label, arm toggle, 30) go inside it untouched. (5) SCAN - fixed box 251.5x173.8 at (-200.55, 94.15) built from scratch; 4 rows at the fixed layout positions (198.2x33.1) with live names from the game scan data, never a baked placeholder; each row shows a progress bar (mirrored from the original row meter fill) or a number (life signs, cargo); 4 per-row SCAN buttons (30.5x33.1) each fire the REAL scan for just that row subsystem (Route A: select only that row checkbox, call TacticalTargetUI.OnScanButtonClicked, which runs the whole real pipeline - range check, network RPC, progress, completion); fallback is the old SCAN Button onClick, never a faked result. (6) CHEVRON - zoom left (-242.5) and shield toggle right (256.8) on the layout chevron strip (centre -174.9, band -199.7..-150.1, below the face on the lip), with the mode-button z-lift so they render on the console surface; the 177 raised strip (-63.6) is superseded. Shield status texts (label + Shield Integrity Display) moved ABOVE the block (centred 62.4, y 85 / 69); the toggle label rides with the toggle. Chevron Y discrepancy flagged: layout -174.9, dump original -81, 177 raised -63.6, mode-button line -217.9 - the game on-face chevron Y falls inside the phaser/torpedo boxes and the tactical block, so the zoom/toggle go at the layout Y on the lip. (7) 3D MAP - untouched. No Unity scene change, no web-tool change, no EnemyAI change, no hybrid change, no new PNG. No hands change, no AI, no phaser indicator, no palette."  + "v0.2.179 (178-flight fix, Cleos screenshot verdict 25 Nov: (1) BLOCK RIGHT 172 DOWN 52 - the tac bars/grid/detail measure functions now use the layout rect DIRECTLY (Tac179PanelRect: 2..322, -101..57) instead of asking TstCustomPanelRect to guess the station from a navRect; the 178 bug was the tac build running before UpdateTacChop resolves _tacNavRect, so the exact-match check failed and the block landed on the helm-copy rect (-170..150, -49..109) - the 178 flight log proves it (bars -155.2/-131.6, grid centre -29.0, -84.6); the bars catch fallback now uses the layout values too (bottom -92.4, shield 16.8, health 40.4, block right 72.6). (2) BACKGROUNDS - our background-ui.png rects and the scan box are now parented to the BasePanel (sibling 0 block panel, 1 phaser bg, 2 torpedo bg, 3 scan box) with worldPositionStays, so they render ON the screen above the BasePanel background image and below Main Panel and the controls; in 178 SetAsFirstSibling on the canvas root put them BEHIND the opaque BasePanel, so they only poked out at the edges and the scan box was invisible; the poll asserts the BasePanel siblings now. (3) ORIGINAL BACKGROUNDS HIDDEN - the whole background GOs are set inactive (recorded, restored on toggle-off), not just one Image: phaser hides spr_phaserGroupBackground + PhaserFeedback, torpedo hides spr_Background + ArmTorpedoGroup/spr_fill; the 178 single-Image disable left the fill + line + gradient + topBars visible. (4) PHASER + TORPEDO UP 20 - bar centre -59.0 to -39.0, FIRE -75.55 to -55.55, backgrounds -59.0 to -39.0 (estimates from the screenshot, flagged for the next flight). (5) CHEVRON - zoom UP 12 RIGHT 25 to (-217.5, -162.9), shield toggle UP 12 LEFT 25 to (231.8, -162.9) (estimates). The tactical panel background needs no separate move - it was already at the layout rect and now aligns with the block. No Unity scene change, no web-tool change, no EnemyAI change, no hybrid change, no new PNG. No hands change, no AI, no phaser indicator, no palette." + "v0.2.180 (179-flight fix, Cleos screenshot verdict 25 Nov: (1) PLANE - the tac BasePanel sits 65.4 in front of the canvas plane and is pitched 12.5 deg about X (scene dump), so every original control lives in that tilted plane while our 176-179 panels were built flat (z=0, identity rot) - they floated 65.4 behind the screen and sat 12.5 deg off it; our backgrounds + scan box are now placed IN the BasePanel plane (Tac180PlaceOnBasePanel: local rot identity, local z 0.1, position/size derived from the canvas rect via bx/by/tiltCos) and the clone groups (grid container, bars, detail) are flattened onto it (Tac180FlattenToScreen: local rot = BasePanel rot, local z from the plane equation); the helm panels were correct because the helm canvas has no such offset. (2) ORDER - our backgrounds sit immediately BEFORE Main Panel (block, phaser, torpedo, scan, Main Panel) - the 179 siblings 0-3 put them BEFORE the screen base image, so the opaque Tactical_Bg rendered ON TOP of them; the poll asserts the relative order now. (3) HIDE - Tac180HideAllNamed hides EVERY match (two spr_phaserGroupBackground fill + line, two spr_Background fill + line, torpedo spr_stroke) - 179 hid only the first match of each, so the line stayed visible and Cleo still saw the old phaser box; the full canvas hierarchy was walked and every asset group accounted for (torpedo, scan area, tactical block). (4) BLOCK NUDGE - UP 8 LEFT 10 (panel -8..312, -93..65; bars fallback bottom -84.4, shield 6.8, health 30.4, block right 62.6). Torpedo position unchanged, chevron unchanged, no 3D map change, no Unity scene change, no web-tool change, no EnemyAI change, no hybrid change, no new PNG. No hands change, no AI, no phaser indicator, no palette." + "v0.2.181 (180-flight fix + scan redesign appearance, Cleo screenshot verdict 25 Nov: (1) BLOCK ALIGN - contents sat about 6 units too far right of the background box (PlaceOnBasePanel vs FlattenToScreen); contents now use Tac181ContentsPanelRect (panel rect left 6) and the panel rect itself moved left 6, so background -14..306 (LEFT 6) and contents laid out for -20..300 (LEFT 12). (2) OLD SCAN BG - the five SubsystemBackground GOs (Framing + Main Panel) are NOT children of Subsystems, so the 176 +2000y move never moved them; Tac181HideAllNamedPrefix hides every SubsystemBackground (and its numbered duplicates) under the BasePanel. (3) SCAN ROWS - root cause proven from the 180 log: the mirror destroyed our rows 4 s after building them when the originals read as gone for one poll at mission start, then could not re-add them because Tac176FindTemplate fails later in the session (TstFindModeButtons, empty detail = helm NavMap unresolvable); fix is two parts: the button template is now CACHED once found, and the mirror never removes rows on a transiently empty live list (only when the live list is non-empty and a key is missing). (4) SCAN ICON - Cleo made scan-icon.png (white radar symbol, 128x128, 2513 bytes); the four per-row SCAN buttons show the icon (white, 3px inset, FIRE-button pattern) with no text, so nothing wraps. (5) TORPEDO UP 4 (-35.0; phaser untouched). (6) SCAN BOX UP 16 (110.15; it overlapped the phaser/torpedo tops by 11.7; rows ride with it via Tac178ScanRowCy relative to the bg cy). (7) SHIELD STATUS UP 14 (label 99, display 83; hidden behind the grid). (8) TAC GLOBE UP 2 cm (tac-only lift, helm untouched). (9) CHEVRON UP 8 (-154.9; zoom/toggle cx unchanged). Scan appearance: subsystem names WHITE; progress bar WHITE while scanning, BLUE #2791ca at 100% (bar, not pie - a pie would be about 24px in a 33.1-tall row); rows with a count still show the number. Stock scan behaviour researched from the decompile (Scanner.cs + TacticalTargetUI.cs): 7 subsystems, checkbox select + one SCAN button, 5 s base x ScanTimeBonus x N selected (parallel but each N times slower - the slowdown is a duration multiplier, not a queue), 100% marks the subsystem known and unlocks its button (Phasers/Shields/Engines only), Life shows the people count, Cargo shows GetCargoLabel + item count, precision fire is a timing minigame (3x general / 2x subsystem damage) via ConsoleTactical.SetPrecisionFireActive. Simultaneous scanning (drop the xN) + precision-fire click are 182 (need a Scanner.ScanSubsystems postfix + the activation call sequence, and their own flight test). No Unity scene change, no web-tool change, no EnemyAI change, no hybrid change. One new PNG (scan-icon.png). No hands change, no AI, no phaser indicator, no palette." + "v0.2.182 (181-flight fix + root causes - (1) PANEL RECT UNIFIED: the 181 two-rect split (background -14..306, contents -20..300) was a 6-unit mismatch at the source; ONE rect Tac182PanelRect now, used by the background and the bars/grid/detail, and the whole block moves LEFT 20, UP 12 (-34..286 x -81..77) so it sits fully on screen with a margin. (2) FLATTEN FIX: the 180 flatten never ran in the 181 session (log-proven: zero tac180 flatten lines - the sphere-map builds run about 0.8 s before _tacCanvas resolves, so the silent null guards fail and the one-shot builds never retry); the guards now log their reason and a poll re-assert Tac182AssertFlatten re-flattens the grid container, 6 bar pieces and 15 detail pieces on drift (log only on change), and verifies the shield label/display local rotation stays identity (scene dump proves they already sit in the BasePanel plane - z=0 chain, identity rotations - so a naive flatten would double the tilt). The parallax between the flat canvas plane and the BasePanel plane (65.4, 12.5 deg) was the real misalignment - the 181 LEFT 6/12 moves were compensating for it. (3) PHASER/TORPEDO: shared centre cy -47.0 (phaser DOWN 8, torpedo DOWN 12) so they align with each other (both 115.9 tall, identical tops 10.95) and clear the scan box bottom (23.2) by 12.25; phaser bar and FIRE button ride with the phaser bg. (4) NO-TARGET DIALOG: the game message container (TargetingUI/NoTargetSelected) is not a child of the scan box, so a poll step Tac182CentreNoTargetDialog now keeps it centred on the scan box (-200.55, 110.15), change-only. (5) SHIELD STATUS UP 12 with the block (label 111, display 95). (6) CHEVRON UP 8 more (-146.9; cx unchanged). Poll re-order note: the repeated re-orders are an external disturbance of the BasePanel sibling indices between polls (the 180 assert converges in one pass) - harmless, log spam only; a tolerant relative-order fix belongs in a later build. No Unity scene change, no web-tool change, no EnemyAI change, no hybrid change, no new PNG. No hands change, no AI, no phaser indicator, no palette.)" + "v0.2.183 (182-flight fix - (1) SHIELD TEXTS SPLIT TO THE CORNERS: label top-left (8, 90), display top-right (210, 90), both above the block top edge (77) - pixel-measured from the annotated screenshot (health bar cx 4.4 at image 713, SHIELD STATUS at 801, left red square centre 718.5, right 1011.5; perspective-corrected). (2) CHEVRON LIFT ROOT CAUSE: the 182 log proves ComputeModeButtonLiftZ returned false with an empty detail (lift z=0.0) - the _helmNavMap null guard bailed before the global GameObject.Find(HelmJoystick), so the zoom/toggle sat at z=0 in the BasePanel plane behind the lip surface, invisible but clickable; the find now runs FIRST with no _helmNavMap dependency (181 proved -28.7 via the joystick GO), the 0.03 m fallback uses the helm canvas or the tac canvas, every path sets a detail string, and a poll re-assert Tac183AssertChevronLift re-applies the lift on drift. (3) HIDE OLD UI BITS: TargetNameLabel + TooltipLabel (children of TargetSubsystems, never moved by the 176 +2000y) and decoration1 (5) (thin vertical at the face left edge, in the uncovered strip) - all record + SetActive(false), restored on toggle-off; the white slotted panel at the image far left is the neighbouring Distributed Systems station, NOT touched. (4) SCAN ROWS DISAPPEAR WITH NO TARGET: poll step Tac183UpdateScanRowsVisibility hides our rows + per-row SCAN buttons when the game NoTargetSelected GO is active, shows them with a target; change-only, never destroys rows. (5) SCAN + TORPEDO + PHASER BOXES UP 4 (tiny): shared cy -43.0, scan bg 114.15, gap to the scan box unchanged at 12.25. (6) PHASER BAR TOP LINE: the hooked line is the spr_barFG frame top end cap (scene dump proves the connection line sits mid-height right of the bar, not at the top); the frame is hidden, fill + background stay, burst icon untouched. No Unity scene change, no web-tool change, no EnemyAI change, no hybrid change, no new PNG. No hands change, no AI, no phaser indicator, no palette.)" + "v0.2.184 (183-flight fix - (1) SHIP-NAME LABEL ROTATION: MOONFLOWER + NCC-5353 vertical again (the 182 flatten overwrote the clone 90 deg CCW with the BasePanel pitch; the flatten now composes bpRot * Euler(0,0,rotZ) and the poll re-assert expects the same, so the label reads bottom-to-top along the bars as on helm). (2) THREE BOXES UP 12: phaser, torpedo and scan boxes up 12 canvas units (20 screen px at the measured vertical scale ~1.5 px/unit); phaser + torpedo keep a shared cy -31.0, scan bg 126.15, gap to the scan box unchanged. (3) CHEVRON LIFT REAL CAUSE: the 183 poll re-assert overwrote the good -28.7 lift with +25.0 whenever GameObject.Find(HelmJoystick) returned null (helm canvas inactive at tactical); the +25.0 fallback had the wrong sign (the joystick sits at -28.7, toward the viewer) - the fallback is REMOVED, the joystick transform is cached once found and reused, and the poll leaves z alone when the joystick is not found. (4) SCAN ROWS REGRESSION: NoTargetSelected means no SCANNABLE target, not no target (it stayed active while the detail panel showed a station, freighters and anomalies); the visibility rule now uses _selTacBody != null, the same target the detail panel reads, so rows show whenever a target is selected and hide only when there is genuinely none. (5) GREEN BARS: the top bar is the NoTargetSelected decoration subtree, now hidden; the bottom segmented bar is OUR PhaserPips phaser-charge bar (9.6x78.3, segment count varies with charge) plus the FIRE button burst icon, NOT old UI, left alone. (6) GRID ICONS: Ship - SpaceStationProcedural 32 now classifies as a station by name (SPACESTATION), so the group fallback gives it space_station.png; the number label no longer wraps, so 32 stays on one line. (7) FIRE BUTTON FLASH: on click the button box swaps to blank.png for 0.5 s, then reverts to select-blank.png (poll-timed, no blocking wait). No Unity scene change, no web-tool change, no EnemyAI change, no hybrid change, no new PNG. No hands change, no AI, no phaser indicator, no palette.)" + "v0.2.185 (184-flight alignment, Cleo: most important is the separate elements of the tactical block aligned properly: (1) ALIGNMENT ROOT CAUSE - Tac182AssertFlatten rotZs had 20 entries for 21 GOs, so the loop threw IndexOutOfRangeException at i=20 every poll and the outer catch swallowed it, so the grid-container and shield-status blocks never ran and the grid was never flattened - it sat in the flat canvas plane while bars/detail/background were on the BasePanel plane (parallax: grid too high, background too tall, detail not aligned with the grid); rotZs is now 21 entries with the pies at 180, the loop is bounded by the shortest array, and a length mismatch is logged once; the grid container is also flattened at build and the detail pies flatten with rotZ 180 (DetailSetPie sets 180 so the fill starts at the top, Cleo 161 - the bare flatten wiped it and the pies fought the assert 47 times in 184). (2) BLOCK LEFT 8 and BACKGROUND UP 8 (Cleo direction): panel rect -42..278, background top 77 to 85 (layout rect unchanged for content), shield texts shift left 8 with the block (label 0, display 202). (3) SCAN BARS PROVEN WIRED from the dump (Scanner update loop advances ScanProgress and calls CEMANBLNMCP, which sets each row fillMeter to Clamp01(ScanProgress/ScanDuration); our mirror reads that exact meter Image and writes it to our barFill, white while scanning, blue at 100 percent) - no rewire; coarse fill-change logging added so the next flight proves animation (184 log had no fill lines; Cleo did click SCAN on ENGINES and LIFE SIGNS in 184). (4) OLD UI: LineToScan hidden (the blue bar at the scan box left, spr_Blockout 10.2x92.5 at canvas (-316,122)); LineToPhasers untouched (bottom segmented bar is OUR PhaserPips meter plus FIRE burst icon and STAYS). (5) CHEVRON: toggle up 3 (measured from the 184 screenshot against the strip top border, the toggle sat about 3-4 px low), zoom stays; poll cy re-assert holds both to their targets. No Unity scene change, no web-tool change, no EnemyAI change, no hybrid change, no new PNG.)" + "v0.2.186 (185-flight fixes, Cleo 26 Nov ~03:44-03:49 EST - the tactical block alignment is confirmed good and does NOT move: (1) SHIELD TEXTS nudged to the background edges (measured from screenshot 1): label LEFT 15 (glyph left edge was ~17 units inside the background left edge -42) and display RIGHT 14 (glyph right edge was ~19-22 units short of the background right edge 278); both UP 6 (they straddled the top edge line at 85). New Tac186 constants (label -15/96, display 216/96). (2) GRID ICONS: root cause is slow marker-model builds - the game creates flat-map icons lazily over minutes, the grid already refreshes per frame and self-heals once a model builds (Cleo re-seat pop-in correlates with TIME, not the chair: icons did not exist 3 s after re-seat, resolved from 03:46:23); NO lookup change and NO new PNGs (parent instruction); the only first-load gap is GridFallbackIconTable missing solar/midas array name keys for existing PNGs (parent decision, not taken). (3) GRID NUMBERS: TMP mesh never builds for most slots (suffixes set, text set, label active, white) - root cause NOT established, no speculative fix; the station 32 DID build, so the mechanism works sometimes. (4) DETAIL MODEL: one-shot retry gap - TacDetailBuildModelPreview ran only on selection change, so a late model build was never retried; TacDetailUpdateModelPreview (and the helm DetailUpdateModelPreview) now retry the build every poll when the clone is missing and the marker is ready (modelBuilt, visualGo, iconLongest > 0). (5) DARK GREEN STRIP: LineToPhasers/spr_Blockout, 10.2x92.5 at canvas (-318.9, 49.2), colour [0,1.0,0.85] green-teal (dump-proven; the 185 note conflated it with the PhaserPips meter, but that meter is a HORIZONTAL bar at the phaser box bottom and STAYS) - hidden, same pattern as LineToScan. (6) PRECISION CIRCLES gated on scan completion (Cleo): the row checkmark was coloured by the Toggle (on as soon as SCAN is pressed); it now shows only when fill >= 0.999 or a count is present, hidden otherwise, cyan when shown. (7) FLOATING ORIGINAL SCAN UI hidden: the Subsystem rows visual children (labels, 100%, status icons, ScanMeter) and scanningButtonContent (OPTIMAL / X0 bar) - the whole TargetingUI subtree sits on the flat canvas plane and rendered displaced into the bridge; the row GOs stay ACTIVE so the mirror (GetComponentsInChildren true) and the Toggle set keep working, and our panel rows/bars/SCAN buttons are untouched. No EnemyAI change, no hybrid change, no new PNG.)" + "v0.2.187 (186-flight fixes, Cleo 26 Nov ~04:32 EST - the 186 alignment is confirmed good and does NOT move: (1) BARS UP 2 (measured: grid first-row top y 712, bar frame top y 716, ~4 px = 3.3 units, part perspective; a tiny nudge, half the gap, flight confirms or corrects - Tac187BarsLift applied to rowBottom and barTop so height stays 140.8). (2) SHIELD TEXTS aligned (measured: LOWERED glyph centre y 677, SHIELD STATUS glyph centre ~y 687, gap 10 px = 8.2 units; root cause dump-proven: label_shieldStatus rect 32.2 tall vs Shield Integrity Display 20.0, both TMP pivot 0.5,0.5, so TacChopMoveTo centres the RECT and the label glyphs sit low in its taller rect - label cy 96 -> 104, display stays 96, both clear the background top border at 85). (3) CHEVRONS UP 3 (measured: zoom glyph y 1018 vs strip centre 1013.5, toggle glyph y 987.5 vs strip centre 983.25, both ~4.5 px low; zoom cy -146.9 -> -143.9, toggle cy -143.9 -> -140.9, 3-unit offset kept, poll re-assert updated). (4) SCAN BUTTONS FIXED + IDLE BARS HIDDEN: root cause - Tac183HideOldBits indexed subs.GetChild(i) (TargetingUI/TargetSubsystems, fewer children) while looping origSubs.childCount (4 rows), throwing UnityException Transform child out of bounds every frame, so _tac183HideOldBitsDone never stuck, _tacChopBuilt never became true, and Tac176OfferHands / TacChopOfferHands NEVER ran - the SCAN buttons (and FIRE + scan rows) had no HandInteraction offered, so the hands could not click them and no scanning-row log line ever fired in the 186 flight (the buttons were wired correctly all along: onClick -> Tac178ScanRowSubsystem -> Route A OnScanButtonClicked). Fixed to origSubs.GetChild(i). Bars: the bar now shows ONLY while a scan runs (0 < fill < 1, white) or is complete (fill >= 0.999, blue); at fill 0 (not scanned) the whole bar is hidden (the original meter reads 1.00 for unpopulated rows, so a full white bar showed before any scan). Scan duration still comes from the game (Scanner drives fillMeter, read each poll) - nothing hardcoded. (5) TARGET SWITCHING SMOOTH: the scan mirror + row visibility lived in the 1 Hz Tac176Poll, so a target switch took up to 1 s to show on the scan side; they now run in Tac187ScanFastPoll at 10 Hz (0.1 s) from UpdateTacChop in both branches, while the expensive asserts stay at 1 Hz. (6) EMPTY GRID SLOTS NOT CLICKABLE: GridApplySlot left the Button interactable and the HandInteraction offered on empty slots (the click just no-opd on a null body); now an empty slot gets Button.interactable = false AND its HandInteraction disabled, and the offer loops skip empty slots (re-enabled + re-offered when populated). No EnemyAI change, no hybrid change, no new PNG.)" + "v0.2.188 (grid numbers DIAG ONLY, Cleo 26 Nov ~05:37 EST - logging only, no behaviour change, no positions, no visuals, no scales, the 185 alignment does not move: the 186 flight proved the TMP mesh never builds for slots 0-2 on BOTH grids (GridMeasureNumberTextWidth stays 0 for 120 frames) while the station 32 DID build - text set, read-back verified, colour white, GO active - and the root cause is NOT established. New GridDiagNumState logs one line per slot with slot index, entity name (from the marker pool), suffix, TMP text (m_text field read-back + .text property), font name (or null), colour, GO activeSelf + activeInHierarchy, TMP enabled, textInfo characterCount + meshInfo[0] vertexCount, and the measured mesh width. Hooked at apply time in GridApplySlot (phase build) and at the fit-check resolution in GridMeasureNumberFit (phase built when the mesh lands, 120f when the 120-try bound hits, legacy for legacy Text labels on the first fit check). One line per slot per phase, then it stops - no per-frame spam. The next flight number diag lines say which of these holds: text missing (the SetText never landed), font null (no font asset on the cloned label), component disabled or GO inactive in hierarchy, or text present with chars/verts 0 (TMP never generated geometry). No EnemyAI change, no hybrid change, no new PNG.)" + "v0.2.189 (TAC scan fixes, Cleo 26 Nov ~12:45 EST - the 188 flight confirmed the tactical alignment PERFECT and the unneeded UI gone, so nothing moves: (1) SCAN BUTTON FLASH - the pressed button face swaps to blank.png for 0.1 s on a valid scan (reverted by the 10 Hz fast poll, not the 1 Hz poll). (2) FIRE FLASH 0.5 -> 0.1 s (Cleo recalled 0.3 - the actual value was 0.5). (3) PROGRESS BAR - the bar Images get a real sprite (blank.png; a null-sprite Image renders nothing, the leading explanation for the invisible bar in the 188 flight) and the fill is driven from the Scanner own record (ScanProgress / ScanDuration, smooth and exact) with the original meter as fallback; the completion gate now uses IsSubsystemKnown, not the epsilon-stepped meter (the final 0.03 step under the 0.05 epsilon never lands, so fill >= 0.999 never fired and the bar never turned blue). (4) ONE-SCAN-THEN-BREAKS - root cause dump-proven: ScanSubsystems no-ops while ANY record exists for the target (Scanner.cs:671-686) and records are removed ONLY on completion, so a stalled scan (target drifts out of range, or the target is switched mid-scan - the 188 LIFE SIGNS fill froze at 0.27) blocked every later scan; on a SCAN press, records for the selected target whose progress has not advanced for > 10 s are removed (JOPEMJEDGLA.Remove, the same operation the game itself uses on completion), stale only, never a healthy in-flight record. The checkbox ticking was already correct (the 188 ENGINES scan proves it). (5) LIFE/CARGO 0 - the game itself leaves the health label empty for nothing onboard (NO LIFE SIGNS / TRANSPORT COMPLETE), so a known Life/Cargo row with no count now shows 0; the subsystem is stored per row at SCAN-press time because the game renames the row at completion. (6) BUTTONS + PRECISION DOT - SCAN buttons hide while any scan runs for the selected target and stay hidden once their subsystem is known (per-row lastKnown, re-read from the original rows on target switch-back); a small cyan dot (10x10, top-left corner of the bar) appears for known targetable subsystems (weapons, shields, engines, comms) and clicking it sets the original row radio Toggle on and calls ConsoleTactical.SetPrecisionFireActive(true). The 188 grid-numbers diag stays in (logging only): the station 32 mesh DID build ([built] chars 3 verts 12 meshW 6.9) while the D5 slots did not within 120 frames on BOTH grids (chars 0 verts 0, hier False at [120f]) - the 186 failure was intermittent, not fixed. No EnemyAI change, no hybrid change, no new PNG.)" + "v0.2.190 (Cleo flight feedback 26 Nov ~13:48 EST, six items, tactical alignment untouched): (1) REAL-SIZE ON TAC - root cause: UpdateMarkerEdgeFade used the helm sphere centre (_root) for ALL markers, so a tac grown set piece had every vertex outside the 0.20 m fade radius and was fully transparent on tac while huge and solid on helm; the fade now takes the per-station root (UpdateMarkerEdgeFade(ms, root), caller passes its station root, null falls back to _root). (2) SCANNED FRIENDLY ROWS - dash-only names (--, -) now count as no name (the 4th row showed -- with a SCAN icon), and the SCAN button now also requires a real row name. (3) SCAN BAR BLUE WHILE SCANNING - the existing bar turns blue (shield blue #2791ca) while a scan runs, not only at completion; no sprite change (the bar still renders as a frame outline because blank.png is a frame, not a solid - a solid PNG would need Cleo to make one). (4) GRID NUMBERS POP IN/OUT - root cause: the fit budget is 120 population ticks at 5 Hz (~24 s), not 120 frames, and both grids are measured on the same refresh, so the inactive grid budget burned while its TMP mesh could not build (go True / hier False); the measure now skips (keeps pending, burns no try) while the label is not active-in-hierarchy, and a slot that timed out while hidden re-arms the moment its label becomes visible with a suffix still on it (a timeout while visible never re-arms); a re-arm is logged. (5) OBJECTIVE DETECTION - root cause (decompile-proven): the DirectiveMarker MEPIKLNOAAB is a SystemTransform, not a SectorBody, and the probe tried to resolve a SectorBody off it and always failed, so no objective was ever flagged; the probe now builds a SystemTransform to SectorBody map from the marker pool (via SectorBody.get_systemTransform) and looks the marker transform up by reference; the read-OK line now logs how many markers mapped to a body. (6) CROSS-SELECTION MARKERS - each grid shows an outline for what the OTHER station has selected (helm grid: cyan tac-select-grid.png for tac selection; tac grid: gold helm-select-grid.png for helm selection), one overlay child per button created before the objective overlay so the objective renders ATOP it; the two PNGs are new in RollPatchData (26 UI PNGs). No EnemyAI change, no hybrid change." + "v0.2.191 (TAC 190-flight fixes, Cleo 26 Nov ~15:08 EST: (1) OBJECTIVE PROLOGUE - the follow-up Cleo approved: the monitor is re-resolved EVERY read (MissionManager re-assigns it per mission, the member has a setter, so a DLL-load cache goes stale); the probe-4 read logs on change plus a 30 s heartbeat (the old once-only line always showed the first read, when the dict is still empty); probe 5 reads NavMapIcon.ShowDirectiveMarker (FFLDFALALNO, set by the game from IsTracked, NavMap.cs:3663) as the fallback, bypassing the monitor dict; the objective flag is now applied to BOTH marker pools (helm and tac hold separate MarkerState instances, so flagging only helm left tac blind). (2) SOLID SCAN BAR - the bar sprite is a code-generated solid white box (blank.png was a frame outline); blue while scanning stays. (3) CROSS-SELECT PNGS - Cleo updated both (tac cyan + helm gold, now 2304 opaque px, thicker outlines); the new files are in RollPatchData. (4) TAC NUMBERS/ICONS - root cause: the grid pool flips helm <-> tac when Cleo changes station, and the slot-state arrays recorded the OLD pool, so the change detection skipped the apply and the tac grid never got a fresh apply while live (text set while inactive, TMP mesh never builds, numbers only appear on a re-apply, i.e. on selection); a pool flip now resets both grids slot state for a full re-apply; plus a cross-pool icon fallback (tac markers lack partMeshNames because the model build is helm-gated, so the same body is tried in the other pool). (5) TAC BARS UP 3 px (towards the top of the screen) - TacBarsLift 2 -> 4.5 units (4 px = 3.3 units, so 3 px is ~2.5). Load line fixed (was stale at 0.2.189). No EnemyAI change, no hybrid change." + "v0.2.192 (3D MAP ROTATE, Cleo 26 Nov ~16:51 EST: (1) MAP ROTATE BUTTON - a toggle button on the chevron rolls the whole 3D map parent 90 deg backwards (top tips back towards the viewer) to a top-down view over 2 s, smoothstep eased in and out; click again to roll back; tac and helm independent (one MapRotateState per station, reusable for the captain map later); tac button sits LEFT of the shield toggle at the same Y, helm button at the right end of the chevron anchored off the helm MapSlider; 1:1 square, same size as the sibling chevron button (measured live), select-blank skin, blank.png 0.1 s flash on press (SCAN pattern); map-rotate.png icon (Cleo made it, 256x256) flips 180 deg over the same 2 s. (2) DETAIL MODEL - the detail-panel ship copied the root rotation, so it would tilt with the map; it now copies only the yaw (helm +20.75, tac -20.75), staying upright top-down. (3) ROOT - the root rotation is now re-asserted every frame from yaw + pitch (was set once at creation), and a recreated root is seeded with the current pitch so a re-seat keeps the top-down view. Markers and reticle follow the parent automatically (no change); the phaser cone side is a separate PhaserDLL build. No EnemyAI change, no hybrid change." + "v0.2.193 (MAP ROTATE BUTTON FIX, Cleo 26 Nov ~17:55 EST, 192 flight: (1) BUTTON DID NOT WORK - the 192 click never fired (ZERO CLICKED lines in the 192 log); root causes: the clone kept the mode-button Toggle alongside the fresh Button, enabled/interactable was never asserted, the button was never forced to the last sibling, and the Button targetGraphic was never set. Fixed to the proven detail-arrow pattern: Toggle destroyed, fresh Button with targetGraphic + ColorTint + empty SpriteState, enabled + interactable asserted at build, SetAsLastSibling, and a 1 Hz self-check (MapRotateAssertButtons) re-asserts all three. (2) BUTTON SKIN - the 192 build only set the root Image, so the button kept the game mode-button look; now ALL Images are skinned with select-blank.png 9-slice (grid / arrow pattern) with blank.png 0.1 s flash on press, and the face Image is returned to the builders for the flash. (3) TEMPLATE POLLUTION - TstIsOurUiGo only excluded Flight3D_ names, so the tac button cloned MapRotateBtn_helm (a clone of a clone); it now also excludes MapRotateBtn_ names. (4) TAC POSITION - the tac button moves LEFT by one button width from the shield toggle. (5) HELM POSITION - the 192 build anchored off the MapSlider (zoom), which lives at the top right of the panel, so the button landed up above the zoom overlapping it; it now anchors off the mode buttons (IMPULSE/WARP), which sit ON the helm chevron strip, at the right end. No EnemyAI change, no hybrid change." + "v0.2.194 (MAP ROTATE BUTTON POSITIONS, Cleo 26 Nov ~18:29 EST, 193 flight: (1) TAC STILL COVERING THE SHIELD TOGGLE - the 193 button sat on the toggle OFF label: the label (tmp_toggle_label, a child of the toggle) sticks out ~59 units LEFT of the toggle switch rect (193 log diag: label canvas 198.4-253.0 vs toggle 257.8-298.8), so the button at 173.3 overlapped the label span 151.9-206.5. The button now anchors off the label left edge (measured live, 59.4 fallback), one gap left of it. (2) HELM BUTTON MISSING - never built: the 193 build required the mode buttons to live under the nav map canvas, but the log shows (not under the helm canvas (Warp_Tab_OPT)) every tick. The mode buttons live under their own canvas; the helm button now uses the rightmost mode button own canvas as parent + reference and anchors right of WARP at the same Y, on the chevron aligned with LOCAL/IMPULSE/WARP. Helm failure logs are throttled to one per 30 s (the 193 build spammed 4117 map rotate lines in one session). No EnemyAI change, no hybrid change." + "v0.2.195 (MAP ROTATE BUTTON NUDGES, Cleo 26 Nov ~19:05 EST, 194 flight: (1) TAC STILL TOO FAR RIGHT - the 194 button at 133.9 sat 8 units left of the shield toggle OFF label, which reads as touching. It now shifts 40 further left off the label anchor (centre ~93.9, right edge ~103.9, gap ~48 to the label; the zoom sits at -217.5, far clear on the left). (2) HELM NOT FAR ENOUGH RIGHT - the 194 button at -0.2 sat right of WARP with an 8-unit gap, but Cleo wants it much further right, at the right end of the chevron. It now anchors off the right edge of the chevron strip, measured live: the mode buttons parent rect when it extends right of WARP, else the canvas rect right edge, 24-unit inset, same Y as LOCAL/IMPULSE/WARP. No EnemyAI change, no hybrid change." + "v0.2.196 (HANDS FIX, Cleo 26 Nov ~20:53 EST, 174 diag: (1) RIGHT-HAND LIVE-ARRAY GAP, root cause proven from the decompile + 174 log: the game rebuild filter (HandAnimator.LIIIDIDGPDE) admits an interaction to a hand available array only if it sits on that hand side of the station (station-local x < 0 left, x >= 0 right) for the MouseAndKeyboard scheme with branch C off. Our grid clones sit on one side, so each clone only ever reaches ONE hand (helm grid left, tac grid right) and the other hand can never use it. Fix: after the feed calls the game rebuild, clones still missing are direct-appended to the live array with the same entry the filter would have built (Interaction, CharacterTriggerTransform from GetTriggerSpot, DistanceToHandSquared 0, AnimationWeight 0); the next BatchUpdate rebuild wipes them and the postfix re-appends them, same lifecycle as the feed. No list replaced, no rebuild forced, no animation target set, no picker suppressed. (2) FALLBACK CONSOLE - RegisterTestButtonHand hardcoded ConsoleHelm for every button, so the fallback could never engage while seated at tac (no ConsoleHelm instance then - 174 log: registration skipped for tac grid buttons 0-11 and 18-23 + both detail arrows). It now takes the button station console (tac buttons on ConsoleTactical, helm on ConsoleHelm, default helm). (3) HELM BRANCH ELSE - explained, not a defect: the else rebuild feeds the console list, which holds our clones; the filter was the blocker, not the branch. No EnemyAI change, no hybrid change." + "v0.2.197 (3D ESCAPE VECTOR, Cleo 26 Nov ~22:16 EST, cone 20 degrees, works on all axes: (1) IMPULSE 3D DIRECTION - POLCIGDAIKK.FCEHMOCKECG was a flat yaw-only vector (AngleAxis(course, up) * forward) but the ready gate dots it with the ship forward in 3D, so any pitch broke alignment even when yaw was right. A Harmony postfix on the getter returns the game own normalized 3D direction to the impulse landing point (JAODCJIHCMJ) when the toggle is ON and a course is plotted; otherwise the original flat value is untouched. The gate (GetAmtFacingToTarget, IsPointingAwayFromDestination, tight 0.999 check) is now a true 3D 20-degree cone, dot >= 0.94 unchanged. Warp is already 3D and is not patched. (2) ESCAPE-VECTOR CIRCLE - a code-generated ring (cyan #54C7DB, green when aligned) on the viewscreen targeting display at camera + dir * 5 (the game marker distance) and on the 3D map sphere (0.06 m, queue 3105, billboarded) at MapFrameRot * Inverse(shipRot) * dir on the sphere radius; one shared EscapeVector.TryGetDirection helper (impulse course plotted, else warp destination via Bridge.AGAFPEFMEGB) drives both. Hidden when the toggle is off, no destination is active, or the direction is behind the camera. No EnemyAI change, no hybrid change." + "v0.2.198 (HANDS LOOP FIX + MAP ROTATE BUTTON POSITIONS, Cleo 26 Nov ~23:05 EST: (1) HANDS - the 196 direct-append forced DistanceToHandSquared=0, which the game weight pass (HandAnimator.JKGECJELAHD, weight derived from distance) reads as max weight, so the hand fully engaged the clone constantly and the ~8/s re-append restarted the animation; the left hand on tac looped stuck up. The append now writes the real squared world distance from the hand trigger spot to the interaction (the game own computation, BINKLBJBBPE/MKGHFINNEGN) and never touches AnimationWeight, so the game weight pass derives it. No banned pattern reintroduced. (2) HELM MAP ROTATE BUTTON - the 195 canvas-right anchor put it at 315.6, off the chevron (WarpGroup ends at -18.4); now anchored off WARP right edge + 40 gap, on the chevron next to the mode buttons, same Y. (3) TAC MAP ROTATE BUTTON - dropped 3 so its centre lines up with the shield toggle. No EnemyAI change, no hybrid change." + "v0.2.199 (ESCAPE-VECTOR UI, Cleo 26 Nov ~23:05 EST: (1) RING MODEL - the 197 code-generated quad ring read as a square, green and very faint, so Cleo made a real torus (escape-vector.obj, flat on the ground, axis Y; 1024 verts, 1024 quads, bounds X/Z +/-0.993, Y +/-0.0615). RollPatch loads it from RollPatchData at runtime with the chevron .obj parser (Revival conversion, quads fanned, signed-volume winding check) and puts it on the outer sphere of the 3D map at the escape direction, axis along the direction from the sphere centre outward so the ring faces outward and shows where to line up, 0.06 m, cyan normally, green when aligned, with a 0.005 m radial offset so the tube clears the shell. The viewscreen ring from 197 stays as is. (2) VIEWSCREEN ARROW - when lining up for warp or impulse and the escape vector is not visible on the viewscreen (bridge window, out the ship window), a green chevron appears on the viewscreen at the screen edge (viewport clamped to an 0.08 margin, 5 m marker distance, billboarded) and points toward the target (screen-space angle from the clamped point to the true viewport point; behind-camera coordinates are un-mirrored first). On screen the ring shows and the arrow hides. (3) GREEN LINE - a LineRenderer on the 3D map (helm and tac) runs from the ship (sphere centre) to the ring, green, queue 3105. No EnemyAI change, no hybrid change." + "v0.2.200 (RING FRESNEL + LINE BARBER-POLE PULSE + VIEWSCREEN ARROW FIX, Cleo 26 Nov ~00:37 EST: (1) RING FRESNEL - the torus ring was too bright; per-vertex alpha from the view direction (the proven anomaly/lines fresnel pattern, Sprites/Default so the gradient reaches the fragment), centre 0.35 at the tube face to 0.85 at the rim, power 2.0, 10 Hz, change-only upload; colour/position unchanged. (2) LINE PULSE - the green line gets a barber-pole pulse: a striped green texture (3 bands) scrolled along the line so a bright band travels slowly from the ship toward the ring (one line-length per ~4 s), opacity wave for directionality. (3) VIEWSCREEN ARROW - the 199 arrow was built (log 00:30:57) but never stayed visible: the BatchLateUpdate postfix runs for every ViewscreenTargetingDisplay instance and the TacticalZoom instance (null camera) hid the circle and arrow every frame right after the main bridge display showed them. A null-camera instance now returns without touching them; only an instance with a real camera drives the show/hide. Transition logging (arrow/circle show/hide with viewport coords + camera name) and the camera name at build prove the trigger. No EnemyAI change, no hybrid change.)" + "v0.2.215 (Cleo 28 Nov ~01:00 EST, briefing-card placement: Cleo can see the cards now (214 fixed the visibility) but they sit in the floor, backwards, and on the wrong station. Root cause: the cards were placed on the lip OPPOSITE their seat (centre - outDir * (dist + LipOutM)), so the card near a chair belonged to the station across the table and faced away from the seated player (its back reads mirrored), and the height came from the console transform y (-0.10, near the floor) + 0.15, not from the table lip. Fix: cards now sit on the SAME lip as their seat, toward the chair (centre + outDir * (dist + LipOutM)), face outward toward the seated player (faceDir = cardPos - console, a 180 deg Y flip), and stand on the measured lip height (a downward raycast from above the table centre finds the table top; the card centre sits CardLiftM above it so the bottom edge rests on the lip; falls back to console y + 0.85 if the raycast misses). The lip height and the new anchors are logged change-only. No gating change, no role-latch change, no material change. No EnemyAI change, no hybrid change.)" + "v0.2.216 (Cleo 28 Nov ~01:21 EST, briefing-card placement refine: Cleo can see the cards now (215 got them up out of the floor) but they sit in his playermodel, way too close, mirrored, and off the lip. Root cause: the cards sit 0.15 m beyond the console (dist + LipOutM), right in the seated player face, and the 215 facing (cardPos - console) shows the back to the player. The cards now sit on the lip at the top edge of the table (the green line Cleo drew): back from the console onto the table edge (dist - LipBackM, 0.30 m) and up a bit (CardLiftM 0.15 to 0.22), and the facing is reversed (console - cardPos, a 180 deg Y flip, just under 180 in Cleo words) so the front faces the seated player and the text reads correctly. The lip height is still the raycast measurement with the centre y + 0.85 fallback (the 215 raycast found no table surface). No gating change, no role-latch change, no material change. No EnemyAI change, no hybrid change.)" + "v0.2.217 (Cleo 28 Nov ~02:00 EST, briefing-card placement final nudge: the 216 cards were closer but still mirrored, too close and too low. (1) FLIP - the 216 facing (console - cardPos) still showed the back, text mirrored; the mesh front is +Z with correct UVs and the texture loads unflipped, so a mirrored read means the player sees the back. The facing is flipped 180 deg Y (cardPos - console) so the front faces the seated player and the text reads correctly. (2) UP - CardLiftM 0.22 to 0.30, the card sits a bit higher on the lip. (3) BACK - LipBackM 0.30 to 0.45, the card sits a little further back from the console onto the lip. (4) RIGHT - a new RightShiftM 0.10 moves the card a little to the seated player's right while facing the table centre. No gating change, no role-latch change, no material change. No EnemyAI change, no hybrid change.)" + "v0.2.218 (Cleo 28 Nov ~02:22 EST, briefing-card rotation: the 217 cards sit on the lip and read correctly, but are off at an angle. The cards now rotate counterclockwise towards the seated player by CardYawDeg (20 deg) about the card's own vertical (Y) axis - the rotation is applied as a world-Y yaw on the LookRotation, so the card stays on the lip and keeps facing the chair, just turned. 20 deg is Cleo's guess, he is not sure it is 20: CardYawDeg is a single named constant, a one-line dial-in, and the anchor lines log the yaw in degrees so the flight can confirm whether 20 is right or needs adjusting. No position change, no gating change, no role-latch change, no material change. No EnemyAI change, no hybrid change.)" + "v0.2.201 (MAP GEOMETRY - ASTEROIDS ON THE 3D MAP, Cleo 26 Nov ~00:37 EST, plan from the 27 Nov ~00:40 EST research: (1) READ - asteroids are AsteroidHighQuality MonoBehaviours on pooled GOs (size 33-1454 m, localScale = size), spawned by AsteroidFieldGeneratorBody; fields live in SectorFXManager (private List FOCIJCHHPJF, singleton IEFBKOMBFGO), each field holding its live rocks in private List FFDEBIINICI. Read path is the singleton -> field list -> FFDEBIINICI via reflection, NO scene scan (the v0.2.109 scan leaked asteroids into the anomaly size read). The field body never registers as a Detectable (no Detectable/Register reference in its decompile) and a one-time BodyInfos check proves it. (2) PLACEMENT - Unity world -> sim via a live calibration factor from the field body (sim pos vs world pos, fallback 0.1); the same 180 deg Y mirror + WorldToNavMap curve mapping as the markers, per station. (3) SIZE - true size (no 25-50 km shrink), curve-derivative scale (the anomaly formula: 2 * (curve(D) - curve(D-R)) * SphereRadius), per-nav curve. (4) RENDER - a separate pass, NOT MarkerState/BodyInfos, so nothing lands on the grid: one GO per rock per station, copied mesh + shared dark-grey #2B3D45 fade material at 25% opacity, per-vertex edge fade (v0.2.102 pattern, opacity 1.0). Despawn when a rock leaves the field list or goes inactive. Full per-vertex warp is a later refinement, NOT here. No EnemyAI change, no hybrid change." + "v0.2.202 (MAP PROJECTILES - FIRED TORPEDOES AND PHASERS ON THE 3D MAP, Cleo 26 Nov ~00:37 EST, plan from the 27 Nov ~00:41 EST research: (1) PHASERS - BeamTurretBolt read live via FindObjectsOfType; the beam segment is the bolt LineRenderer _line (private, reflection) with the bolt-head transform as fallback; drawn on the map as a LineRenderer between the two mapped points (the height-stalk pattern), glowing orange, fading in over 0.12 s and out over the last 0.5 s of the bolt life (death time read from the bolt, 5 s); a short bolt travels, a held beam spans emitter to target. (2) TORPEDOES - LauncherTorpedo read live via FindObjectsOfType; position and rotation from the live transform, forward is travel direction; capsule cloned from the live torpedo MeshFilter when it has one, otherwise a code-generated capsule (radius 1, length 4 along Z); oriented with the map entity rotation code; fixed readable size 0.008 m (true size would be invisible). (3) TRAIL - a code-generated fading polyline behind the torpedo map position, sampling past positions, blue at the head fading to black then to 0 percent opacity like smoke (gradient texture along the line UV). (4) OFF-GRID - both reads are FindObjectsOfType, separate from BodyInfos, so neither can land on the grid; a one-time BodyInfos check proves no torpedo is among the bodies. No EnemyAI change, no hybrid change.)" + "v0.2.203 (HANDS FIX - FULL-DUMP RESEARCH, Cleo 26 Nov ~00:37 EST, research completed 27 Nov ~00:45 EST: (1) DIRECT-APPEND REMOVED - the 196 direct-append put every clone in BOTH hands available arrays, breaking the game one-hand invariant, so both hands targeted the same buttons and clicks landed on the wrong interaction (the fighting / deselecting). The feed GBNAFACIFDJ invocation stays; it is the only path into the available array, since the BatchUpdate rebuild never reads the console list. (2) FEED EXTENDED - the feed now covers ALL clone hands (tac detail arrows, tac fire, tac scan buttons, scan rows hand + dotHand, map rotate helm + tac, chop zoom + toggle), not just grid + arrows, so the scan rows are no longer 0-available and the offer verifies them. (3) RESCAN KEPT as a rare fallback (the offer verifies now, so the fallback and its rescan stop running in the common case). (4) NOT DONE - the centre split (moving button anchors so the side rule splits the grid) is deferred: the anchor is the hand reach target, so moving it would misplace the hand; the filter already enforces one hand per clone. The 198 real-distance fix is moot (the game recomputes distance per frame). No EnemyAI change, no hybrid change.)" + "v0.2.204 (PHASER BEAM RED + GLOW, Cleo 27 Nov ~02:17 EST: (1) BEAM RED - ProjBeamColor orange (1, 0.60, 0.18) to red (1, 0.12, 0.12); the per-frame _Color set carries it, fade (in 0.12 s, out last 0.5 s) and the muzzle-to-head reconstruction unchanged. (2) GLOW - no post-process bloom in Unity 5.4 BepInEx, so a wider fainter line under the bright core fakes it, same approach for both: beam halo 0.006 m (3x core) same red at 0.35 alpha, queue 3104 under the core 3105, alpha rides the core fade; trail halo 0.0075/0.0015 m with the same gradient texture at 0.35 _Color alpha. A glow failure never fails the beam or torpedo. No EnemyAI change, no hybrid change.)" + "v0.2.205 (HELM HANDS FIX - FULL-DUMP HAND REBUILD RESEARCH, Cleo 27 Nov ~02:17 EST, 203 flight 02:11-02:16 EST: (1) ROOT CAUSE - the gameplay hand rebuild (HandAnimator.MLNEOCMIDFM, OIMPBCDHKCO branch) reads INEDHKJCEJE + OCLCDDKECII + MAINAGDHGLN[current console] and NEVER reads the console list DPAFLMHJMEC the offer and fallback append to, so our clones (created after Start) were in none of the rebuild sources: every rebuild dropped them, the feed re-added them 86 times a second (5160 feeds in 60 s), and the offer rechecks caught the gaps (390 availability-lost events in 5 min). The helm grid clones never verified (0 in the session) while tac clones did. (2) REBUILD-SOURCE REGISTRATION - each clone is now registered in MAINAGDHGLN[its console] (helm clones to ConsoleHelm, tac clones to ConsoleTactical), additive, stock entries kept, so the game own rebuild admits them through its own filter every time and they stay available. A Harmony prefix on HandAnimator.BatchUpdate prunes destroyed clones out of MAINAGDHGLN before the rebuild runs, so a grid teardown can never leave a dead HandInteraction for the filter to throw on. (3) FEED SCOPING - the feed now only offers helm clones to helm animators and tac clones to tac animators (before it offered every clone to every gated animator). (4) OFFER SHORTCUT - state 0 goes straight to verify when the clone is already available via the rebuild source, instead of waiting on the template and console list. The fallback rescan is untouched. No EnemyAI change, no hybrid change.)" + "v0.2.206 (VIEWSCREEN ARROW VISIBLE - Cleo 27 Nov ~03:05 EST, 203 flight 02:11-02:16 EST: the arrow was built and SHOWN twice but Cleo never saw it, both times clamped to viewport 0.92 at the right edge. (1) WINDOW BOUNDS - the viewscreen camera renders to a RenderTexture displayed on the bridge window mesh, and the glass does not necessarily cover the full texture, so the arrow is now clamped inside the window mesh measured UV bounds at runtime (renderers whose material mainTexture is the camera targetTexture, union of mesh UVs intersected with [0,1], 0.04 margin, full-viewport fallback if no window mesh is found); the same bounds drive the on-screen test for both the circle and the arrow, so exactly one shows. (2) MARKER LAYER - the arrow and circle are created on the game own viewscreen marker layer (captured from a resolved TargetingBracket bracket, fallback lowest set bit of the camera cullingMask), so they render wherever the game markers render. (3) UNMISSABLE - arrow 0.4 m to 0.6 m, chevron stroke wider. (4) MODE TAGGING - arrow and circle log lines carry mode=warp or mode=impulse. (5) DIAGNOSTICS - one-time camera/window/layer bundle logged on first build, plus renderer.isVisible one frame after the first SHOW. No EnemyAI change, no hybrid change.)" + "v0.2.207 (VIEWSCREEN ARROW AS 3D ASSET + VIEWSCREEN CIRCLE AS TORUS + BEAM 2X FASTER - Cleo 27 Nov ~04:28 EST, 206 flight: the arrow rendered as a solid green square at the extreme right edge, mostly outside the window glass, and Cleo saw nothing until he walked right up to the viewscreen. (1) ARROW ASSET - the viewscreen arrow is now Cleo's escape-arrow.obj (flat disc, axis Y, green triangle on the outer edge at local -X, 2 materials), loaded with the shared .obj parser, copied into RollPatchData by the installer; it sits flat against the window at 5 m on the marker layer, and spins about its own axis so the triangle points at the vector, smoothly lerped (no snap, 8/s), first build snaps; the old code-generated chevron quad is gone. (2) CIRCLE AS TORUS - the viewscreen circle is now the 3D torus (escape-vector.obj, own mesh copy so the map ring fresnel cannot dim it), cyan/green via _Color, same on-screen window-bounds condition. (3) BEAM 2X - phaser beam fade in 0.12 to 0.06 s, fade out 0.5 to 0.25 s, and the map beam now ends at half the bolt life (3.0 s reads as ~1.5 s on the map); red colour and glow halo unchanged. No EnemyAI change, no hybrid change.)" + "v0.2.208 (ASTEROIDS FROM MISSION STATICS + PHASER KEYBIND + LAT/LONG FRESNEL - Cleo 27 Nov ~04:28 EST, 206 flight: (1) ASTEROIDS - the field lists were empty in a dense field (206 log: resolved 2 field(s), 0 live rock(s)), because FFDEBIINICI is only filled by the generator spawn methods (cap ~26) while the dense field is mission-placed statics; the pass now also reads ALL AsteroidHighQuality via FindObjectsOfType (1 Hz discovery, cached list processed every frame), same placement/size/fade, field list stays primary, plus a static-scan log line (total, in-field, statics). (2) KEYBIND - the phaser hotkey routed through a hand interaction that is never assigned (ConsoleTactical.cs:402, no assignment), so the key never fired; a prefix on ConsoleTactical.BatchLateUpdate now calls FirePhasers() directly on the press edge, only when the local player is seated at tactical; FIRE button untouched, cone gate still applies. (3) FRESNEL - lat/long lines centre factor 0.25 to 0.05, quite transparent in the middle like the anomaly, same opacity at the rim; both maps share the lines mesh so both get it. (4) ENVELOPE - live PhaserDLL config verified at EnvelopeDeg 55 (110 total), no change needed. No EnemyAI change, no hybrid change.)" + "v0.2.209 (SCAN STUCK FIX + ARROW PROP + LIFE COUNT + PROJECTILE VISIBILITY + BRIEFING AEGIS GATE + OBJECTIVE GLOW - Cleo 27 Nov flight debrief: (1) SCAN - one subsystem per target: the game's Scanner no-ops while ANY record exists for the target and the update loop only advances progress in scanning range, so a target drifting out of range mid-scan leaves a record that never completes and never clears; RollPatch compounded it - _tac189AnyScanning hid ALL SCAN buttons while a record existed, and Tac189ClearStaleRecords (the only cure) ran only on SCAN press, which needs a visible button. The clear now also runs in the 1 Hz Tac176Poll, so a stalled record removes itself after 10 s of frozen progress and the buttons come back. No scan-duration or SCAN-button change. (2) ARROW PROP - the escape-vector arrow was screen-locked (viewport-clamped, moving with the head). It is now a physical prop: a fixed world-space anchor just in front of the window glass (window-mesh bounds centre + 0.25 m toward the bridge interior, captured once in MeasureWindowUVBounds from the largest mesh whose material shows the camera's RenderTexture), same escape-arrow.obj asset, same 20 deg cone direction logic, camera-facing orientation with the spin from the escape direction in camera-local space (same Atan2(-dy,-dx) mapping as 207, lerped 8/s). No window mesh = arrow hides + logs, never falls back to screen-locked. (3) LIFE COUNT - a scanned escape pod read 'Life found' with no number. The game writes the people count into the row's health label, but the result NAME carried no number. The mirror now appends the scanned object's own life-sign count to the Life row name ('LIFE FOUND: 6'), never hardcoded; the separate count label is unchanged. (4) PROJECTILES - the 27 Nov log proves beams and torpedoes ARE detected and built (beam built, life 3.0 s, map life 1.50 s; torpedo mesh cloned 'Torpedo_Photon'), with correct materials (Sprites/Default, queue 3105, on top of the sphere at 3100 and markers at 3102) and the same mapping as the visible markers, so the miss is visibility, not spawn: the beam was 2 mm wide and the torpedo 8 mm on a 40 cm map. Beam core 0.002 -> 0.004 m, glow 0.006 -> 0.012 m, torpedo 0.008 -> 0.016 m; the beam-ends log now also prints the mapped length so the next flight confirms placement. No beam-speed or map-life change. (5) BRIEFING GATE - the 3D MOVEMENT button in the briefing room is now shown only when the AEGIS is selected (read off the console's own _aegisToggle, the Ship Types row); any other ship hides the toggle and its box, change-only logged with the selected ship name. Fail-open: an unreadable ship toggle leaves the button visible. Gating only; what the button does is unchanged. (6) OBJECTIVE GLOW - the tactical station's objective glow rendered on the helm map, twice: UpdateObjectiveGlow / MakeObjectiveGlowQuad hard-coded _root (helm) for parenting + positioning, while isObjective is set on BOTH marker pools (helm _markers and tac _tacMarkers) and UpdateMarkersFor runs for both maps, so the tactical objective's glow landed on helm and the helm marker made a second one there. The glow now belongs to tactical only: UpdateObjectiveGlow takes the tactical flag, the helm pass destroys any glow on its MarkerState and returns, and only the tactical pass builds/positions the quad, parented to _tacRoot. The stalk/dot are children of the per-map marker GO and were already on the right map. No appearance, colour or objective change. No EnemyAI change, no hybrid change.)" + "v0.2.210 (ARROW ON SELECTION + BRIEFING CARDS - Cleo 27 Nov flight debrief: (1) ARROW - Cleo did not see the arrow for impulse or warp. Two causes, both proven: the 209 physical-prop anchor never resolved (the 16:03 log shows the circle SHOWN mode=warp, then arrow hidden - no window mesh anchor; the window-mesh search needs a renderer whose material shows the camera RenderTexture, and no such line exists in the whole log - the ViewWindow camera renders to the eye, not a texture), and the impulse gate required a plotted course while helm selects the target before plotting. The arrow now shows whenever helm has an impulse or warp target selected: impulse reads the selected destination object (MCNGOGECDLC) and the true 3D direction to it (JAODCJIHCMJ), warp falls back to the selected warp system (LLGKIKMABOJ) when GetWarpDirection fails. After 3 failed window-mesh tries the anchor falls back to the camera itself (0.5 m behind the ViewWindow camera, inside the bridge); the anchor re-captures on each show so it tracks the ship. The load line is fixed (was stale at 0.2.196, count 19/15) and now reads 0.2.210 with 21 patch targets. (2) CARDS - Cleo added helm-instruction.png and tactical-instruction.png (2048x512, 4:1) and wants them perched on the briefing table lip, facing the player in the correct seat. New BriefingCards: 8 copies (helm/tactical x 4 seats), flat quad planes 1.2x0.3 m, unlit shader with alpha transparency, no collider; each console builds its two cards on the lip opposite itself and only the card matching the local player station (NovaRoleManager: Helm=2, Tactical=3) AND seat (IsValidForHotKeyInput, Camera.main proximity fallback) is visible. Positions are logged for dial-in. No EnemyAI change, no hybrid change.)" + "v0.2.211 (BRIEFING CARDS GATE + ROLE FLICKER FIX - Cleo 27 Nov ~16:50 EST: (1) GATE - the 210 cards gated on role and seat only, so they would show as soon as a role was picked, before 3D MOVEMENT was on. Cleo rule: a card shows only once the player has hit 3D MOVEMENT and is in the correct seat. RefreshCards now requires Flight3D.Enabled (the F3D room-prop toggle state) as well as the role and seat match. (2) FLICKER - Cleo flew 210 and saw no cards at all. The 210 flight log proves why: textures loaded (2048x512 both), all 4 seats built, table centre and anchors logged, but the visibility line flipped HELM S0 / none every 1-2 s while Cleo sat in helm (16:49:50-58). Root cause: LocalRoleIs compared PlayerInfo objects with ReferenceEquals, but base.GetInfoForPlayer(int) hands back a fresh PlayerInfo whenever the roster rebuilds, so two lookups for the same player are different objects and the check flips. Fix: compare player ids by value - the id assigned to the role (CBBCCGMALMP.KLNDGCGHADM, public int, proven in the decompile) against GetLocalPlayerID(). No GetInfoForPlayer calls remain in the role check. The visible log line now also carries f3d so the next flight proves the gate. No EnemyAI change, no hybrid change.)" + "v0.2.212 (Cleo 27 Nov ~22:54 EST, four items: (1) BRIEFING CARDS - the 211 flight proves the cards showed at 22:43 (HELM/TACTICAL S4, seat=hotkey) but never in the public lobby after 3D MOVEMENT went on at 22:44:40 (F3D=True, Enabled=True). The gating-chain theory is REFUTED: the 209 ship gate hides only the toggle, never clears F3D, and placement is proven, so the blocker is the role or the seat check, which the old log cannot distinguish. No gating change, no placement change. RefreshCards now logs the blocking reason change-only (role + seat, per console) when 3D MOVEMENT is on but no card shows, so the next flight names the culprit. (2) SCAN RANGE - per-row SCAN buttons hide when the target is beyond 30 km and return within 30 km (distance is the marker's real sim distance from the own ship; unknown distance fails open). Change-only log with distance and target. Scan duration, logic and wiring untouched. (3) ARROW IN THE BRIDGE - the 211 flight proves the 210 CAMERA FALLBACK anchored the arrow 0.5 m BEHIND the ViewWindow camera (2.83,2.64,33.29; camera 2.86,2.46,33.75), a space camera at y ~2.5, not in the bridge (y ~50), so no camera rendered it (isVisible=False). The arrow now anchors in the bridge interior off the helm NavMap (1.5 m toward the window, 1.0 m up), faces the seats on the Default layer, and spins in the disc's own frame. Same escape-arrow.obj, same 20 deg cone, same show condition. Anchor logged with window direction. (4) OLD SCAN PANEL - the 186 hide ran fully at 22:44:54 but the game re-activates the original scan UI when a target is selected, and the one-time hide never re-ran. A 1 Hz re-assert in the poll now re-hides any covered element that comes back (rows' children, scanningButtonContent, labels, decorations, lines, SubsystemBackgrounds) and re-applies the +2000y off-screen move if the game reset the position. Throttled summary log. The new TAC scan panel is untouched. No EnemyAI change, no hybrid change.)" + "v0.2.213 (Cleo 27 Nov ~23:54 EST, two items: (1) BRIEFING CARDS ROLE - the 212 log names it: no card at seat S0 (role=- seat=hotkey), 3D MOVEMENT on. The role-manager array is the source and it is EMPTY in a public lobby: NovaRoleManager clears the whole role array on every GamePhase_BriefingRoom entry (three listeners) and only refills it by role picks + master sync. The 211 id comparison is sound (GetLocalPlayerID returns the local CBBCCGMALMP KLNDGCGHADM, same id space) - the source is empty, not the comparison. Fix: record the local player own role pick via a postfix on NovaRoleManager.AssignPlayerRole (the single choke point, always the local player) and use it as the fallback while the array slot for that role is empty; if the slot holds someone else the pick is stale and must not resolve. A PFFBMKJHHMK postfix clears the pick when the local player unassigns, and Start clears it on a new briefing-room entry. The resolved role + source (array/pick) is logged change-only. No gating change, no placement change. (2) IMPULSE ESCAPE VECTOR - impulse never showed the vector (every escape-vector line in the live log is mode=warp). Root cause: the resolver read engine.ICIOFECOJKP.ImpulseManager, but ImpulseManager appears NOWHERE in the decompile, so it always returned null. The resolver now reads the POLCIGDAIKK the way the game does: craft.GCOAODPDBEI.POLCIGDAIKK (ConsoleHelm reads the same path); the old engine-facade path is kept as a fallback only. MCNGOGECDLC is set on selection (JGCIAAIPFPP) and JAODCJIHCMJ is valid whenever a destination is set, so impulse now goes through the same arrow, ring, green line and 20-degree cone check as warp. Warp untouched, cone 0.94 untouched. Change-only impulse diagnostics name the failing step (resolve/dest/dir). No EnemyAI change, no hybrid change.)" + "v0.2.214 (Cleo 28 Nov ~00:30 EST, three items: (1) ROLL GATE DURING IMPULSE - IsWarpingOrImpulsing read engine.ICIOFECOJKP.ImpulseManager, but ImpulseManager appears NOWHERE in the decompile, so the impulse half always returned null and the gate NEVER fired during impulse (the 213 follow-up). The impulse half now reads the plotted flag PBBNLCBNGHH off the POLCIGDAIKK (craft.GCOAODPDBEI.POLCIGDAIKK, the 213 path): plotted = on an impulse run (gate on), destination selected but not plotted = line-up (gate off, roll to align). The old facade path stays as a fallback only. Warp behaviour unchanged, cone unchanged. Gate state logged change-only. (2) SCAN MULTIPLE SUBSYSTEMS - after a scan COMPLETES, the record remains, and the game Scanner no-ops while ANY record exists for a target, so the next subsystem could never start. The game removes a record on completion only inside its update loops, which run only while the target is in scanning range, so a scan completing as the target leaves range leaves a full-progress record behind. Tac189ClearStaleRecords now also removes a record that has sat at full progress (progress >= duration) for >= 2 s (the game own loop removes a completed record within a frame, so 2 s means it is definitively stuck), using the game own JOPEMJEDGLA.Remove, logged change-only with the subsystem and the time at full progress. The 10 s frozen-progress rule is unchanged. Scan duration, the 30 km SCAN-button gate and the button wiring are unchanged. (3) BRIEFING CARDS ROLE STABILITY + MATERIAL - the 213 log proves the raw role flips helm/tac at ~1 Hz in a public lobby (the array and the pick alternate as the game network sync state oscillates), and a card swapping that fast reads as no card at all. BriefingCards now latches the first resolved role and only switches when a different role resolves consistently for 2 s; the latch holds through a raw loss and clears after 10 s of no role or on a new briefing-room entry. The raw role + source is still logged change-only, so the oscillation underneath stays visible. The card quad is now double-sided (both windings) so it renders regardless of which face the seat camera sees or the shader culling, and the material shader + texture are logged once at build. No gating change, no placement change. No EnemyAI change, no hybrid change.)" + "v0.2.219 (OPERATION MINE, Cleo's word 23 Nov 2026, trigger PROJECT MINE, invoked 28 Nov ~02:24 EST: gravitic mine + volatile object entities render at HALF icon size - the 3D map marker (MineVolatileIconScale 0.5, applied at model-build time and LAST in the per-frame size block after shrink/boost/cap/0.9, so the distance shrink can never grow them back) and the TAC grid icon (45% of box height instead of 90%). Identified by part mesh name (Icon_GraviticMine, ExplodingBarrel_Core_LOD1) or display-name base (GRAVITIC MINE, VOLATILE OBJECT, EXPLODING BARREL), so it fires before the model builds too; the grid slot change detection includes the flag, so a slot re-applies when the flag flips. No other entity size changes, no gating change, no role-latch change, no card change, no material change. No EnemyAI change, no hybrid change.)" + "v0.2.220 (TAC bars UP about 5 px (Cleo, 28 Nov ~02:25 EST): the TAC station hull + shield bars move up towards the top of the panel - TacBarsLift 4.5 -> 8.5 (+4.0 units, ~4.9 px; 4 px = 3.3 units). One constant moves the whole assembly (barTop, rowBottom, both fallbacks); height stays 140.8, bar size, colours (#2791ca shield, #bd1927 hull), labels, % text, ship name and the 0.96-unit divider unchanged; the grid is independent and does not move. The BUILT log now reports the lift. No gate, role-latch, card, mine/volatile, material or EnemyAI change, no hybrid change.)" + "v0.2.221 (Card yaw direction fix (Cleo, 28 Nov ~02:59 EST): 218 set CardYawDeg +20 (counterclockwise) but the cards needed clockwise, so they sat ~45 deg off; yaw is now -25 (clockwise 25 from the original position, a 45-degree clockwise correction from +20). CardYawDeg stays the single named constant; the anchor lines log the yaw in degrees so the flight can dial it in. No position change (LipBackM 0.45, CardLiftM 0.30, RightShiftM 0.10), no gate, role-latch, quad, material or EnemyAI change, no hybrid change.)" + "v0.2.222 (production-readiness bug-fix pass (Cleo, 28 Nov ~03:15 EST - bug fixing NOW, merge LATER): (1) MENU POLL - the keybind-menu scan (FindObjectsOfType + Resources.FindObjectsOfTypeAll) ran every frame; the timer is now checked first, so the scan runs at 1 Hz with identical poll behaviour. (2) MAP DIAG - the NavMap log key is an int instance ID + scene name in a dictionary instead of a per-frame string concat. (3) CLOCK - network roll/pitch/elevation timeouts and the briefing reset use DateTime.UtcNow instead of DateTime.Now (DST-proof; log timestamps stay local). (4) KEY/MOUSE BRIDGE - CachedKeybindUI is checked before Camera.main, and the camera is read once per call. (5) FRESNEL - Camera.main is cached per session (re-fetch when null) in the lines/anomaly/escape-ring fresnel paths and the grid glow/reticle paths. (6) UI TEXTURES - LoadUiTexture caches by filename, so bars/detail/grid/custom-panel rebuilds reuse the decoded PNG instead of re-decoding + re-running the alpha-bleed pass per rebuild. (7) RETICLES - DestroySelectionReticles destroys each quad's own Material (the shared PNG texture is untouched). (8) ROLL GATE - the engine facade chain (ICIOFECOJKP / IsWarping / ImpulseManager / IsOperating) resolves its PropertyInfos once per type with a Traverse fallback. (9) DEAD CODE - removed LocalRoleIs, the Tac179 panel/assert/hide/reparent helpers, TacChopResizeKeepLeft + its face fields, and write-only _tac176Built, _customPanelBottom, _escArrowMat/_escArrowClearMat, _gridObjDirManager. (10) P2ReadProperty mirrors the v0.2.166 FieldInfo cache. AutoFlush left ON (the log is the only flight diagnostic; a buffered flush could lose lines on a crash). No gate, role-latch, card, mine/volatile, bars-lift, gameplay or EnemyAI change, no hybrid change.)" + "v0.2.223 (FPS round 2, production pass (Cleo, 28 Nov ~04:00 EST - performance and dead-code work only, no gameplay change): (1) SHARED BODY SCAN - the helm and tactical marker loops read BodyInfos once per frame from one shared snapshot (body, visibility, category, objective, sim position/rotation) instead of re-running the per-body reflection twice; a spawn between the two maps is impossible mid-tick (one main thread, no game code runs inside Tick), so both maps read the same data and a contact appears on both or neither, never one. (2) CURVE DELEGATE - NavMap.WorldToNavMap is bound once per NavMap as a Func<float, float> and called directly at all five sites instead of MethodInfo.Invoke with a fresh object[] each time; if the bind fails (return type is not float) it logs once and falls back to Invoke. (3) ASTEROID COMPONENTS - a pooled rock reuses the MeshFilter/MeshRenderer/mesh resolved when its map copy was built instead of GetComponent per rock per frame per map; any mesh swap re-resolves. (4) JOYSTICK DELEGATE - the TrackPad axis getter is bound once as Func<Vector2>, Invoke fallback on bind failure. (5) ESCAPE VECTOR - the impulse plotted/destination/direction properties use cached PropertyInfo (same type-checked pattern as the 222 roll-gate facade) instead of Traverse.Create chains per frame. (6) TRACKPAD - the heading CanvasRenderer is cached at discovery instead of a native canvasRenderer read on every SetMesh game-wide. (7) CLEANUP - the duplicated Traverse fallback in ReadEngineYaw is removed (identical call, could only throw twice); GridProbeObjectiveRecord is deleted (superseded by the shared scan, no other callers). Deliberately NOT changed: no throttling of the grid/detail/hand offers (a stale grid is game-breaking); the 24,578-vert anomaly Fresnel loop is not decimated (any decimation changes the gradient); Mesh.colors stays float (colors32 would quantize alpha); AutoFlush stays ON. No gate, role-latch, card, mine/volatile, bars-lift, gameplay or EnemyAI change, no hybrid change.)" + "v0.2.224 (scan bugs, Cleo's word 28 Nov ~14:07 EST, live in flight - (1) MULTI-SUBSYSTEM SCAN: the 214 completed-record theory was wrong - the game's ScanSubsystems gate (Scanner.cs:671-686) no-ops while ANY record exists for the target, so a second per-row SCAN press while the first subsystem is still scanning did nothing (proven live 28 Nov 14:05:51 LIFE SIGNS press, 14:05:57 ENGINES press 5.4 s later, gate no-op; the 214 completed-record removal never fired in the whole log). Fix: a SCAN press while a scan is already running for the target now calls the Scanner's own record-creation method directly (resolved by shape: private void (target, bool, List<subsystem-enum>)), which has no any-record gate and creates a record only for a subsystem with none, so the new subsystem joins the running scan; the completion callbacks were already set by the first ScanSubsystems call so completion still fires. Falls back to Route A if the method cannot be resolved; never fakes a scan. Solo only - the direct call skips the OnTacticalStartedScanning RPC, so in multiplayer other consoles would not be told about the added subsystem. SCAN-button visibility is now per-row: a row hides only while ITS subsystem has a live record (10 Hz snapshot set), not while ANY scan runs. (2) OLD CHECKBOXES IN THE BRIDGE: the game's row refresh re-activates the original scan-row children and the 1 Hz re-hide left up to a 1 s window where they rendered at the +2000y park position (proven live: re-hid 8 row children every cycle 28 Nov). Fix: Tac212Rehide now also disables the Graphic components on the hidden element and its descendants - the game's SetActive(true) cannot re-enable a disabled component, so a re-activated row renders nothing. The Toggle is not a Graphic so the rows keep working as the mirror's data source; the meter fillAmount stays readable as the bar fallback; each disabled component is recorded in the element's TacChopRecord so the toggle-off restore re-enables it (the 176 pattern). No gate, role-latch, card, mine/volatile, bars-lift, gameplay or EnemyAI change, no hybrid change.)" + "v0.2.225 (224-flight fix, Cleo's word 28 Nov ~16:12 EST - 'Build 225 that way': 224 kept Route C + the Graphic-disable and added per-row SCAN-button visibility; the flight proved the SCAN button dead (zero press lines, buttons shown + interactable True, grid clicks working in the same session). The log + code check exonerated the per-row visibility as the direct cause (no visibility toggles after show, and the snapshot set could never have been populated with no scan running) while the Graphic-disable stays the only unexonerated 224 delta with no connecting path found in the code - so 225 keeps the two dump-proven fixes and reverts ONLY the per-row visibility: Route C stays (a SCAN press while a scan runs calls the Scanner's own record-creation method directly, GMDHHDFOBIP, Scanner.cs:753, creating a record only for a subsystem with none; falls back to Route A if unresolvable; solo only, skips the network RPC), the Graphic-disable stays (Tac212Rehide also disables the Graphic components on the hidden element and its descendants, each recorded in the element's TacChopRecord for toggle-off restore), and SCAN-button visibility is back to the 223 GLOBAL gate (all buttons hide while ANY scan runs); the per-row SetActive + the 10 Hz snapshot set (_tac189ScanningSubs, including its staleness hole) are removed entirely. Also fixes the stale load line (224 printed 0.2.214). No card, grid, bar, hand, or precision-fire change; precision fire stays parked until scanning is proven.)" + "v0.2.226 (225-flight scan fix, Cleo's word 28 Nov ~16:39 EST - the 225 flight proved the second SCAN press dead: exactly ONE press line (16:38:55.834 SHIELDS, Route A), fill 0.02-0.92, buttons hidden at scan start, 3 reappeared at 16:39:13.946 when the record completed, but interactable never came back True, so press 2 died at the Unity Button before the handler and Route C never ran. Dump root cause (TacticalTargetUI.cs:3364-3369): stock re-enables the old SCAN button only when flag11 = num3 > 0 (checked+visible unknown boxes) - after scan 1 no unknown box is checked (the handler unchecked the rest, the completion callback hides the finished box at :4491, and ValidateCheckboxes :3586 fires only on toggle-change, never on completion), so num3 = 0 forever. Cleo's checkbox model is CONFIRMED: OnScanButtonClicked :3820 reads CheckboxChecked per row and passes the checked list to ScanSubsystems; Route C (direct GMDHHDFOBIP, Scanner.cs:753) is a correct record-creation call, it simply never ran because no press reached the handler. FIX (dump-proven): the 10 Hz fast poll enforces stock's own at-least-one-box rule while idle - if no unknown row's box is checked, check the first unknown one, so the old button comes back within ~0.1 s of completion. Tac212Rehide is EXONERATED for this failure (stock re-asserts checkbox active every frame while idle at :3111, and IsVisible is a cached flag, so only isOn matters) and is untouched. LOGGING: press-entry line (row, sub, oldBtn interactable, live-record count, anyScanning, per-row boxes), a latched held-False diagnostic in the 1 Hz poll (buttons shown + oldBtn off + no scan = a press dies at the Button), and a log line whenever the poll checks a box. No card, grid, bar, hand, or precision-fire change; precision fire stays parked until scanning is proven.)" + "v0.2.227 (precision fire, Cleo's word 28 Nov ~20:10 EST - 'yes we need to add the precision fire. So it works properly.' Dump-verified first: the 189 green dot was NOT the stock radio and never appeared in flight - the new-row init nulled nr.dotBtn/dotHand right after the dot build, so the visibility gate never fired and the dot GameObject stayed inactive; even built, the click only set the row radio on and forced SetPrecisionFireActive(true), never called SetTargetSubsystem, never toggled off, never enforced one-at-a-time. Stock chain (TacticalTargetUI.cs + BeamWeaponClient.cs + ConsoleTacticalShipInterface.cs): each row radioButton Toggle onValueChanged calls ConsoleShipInterface.SetTargetSubsystem(HGKJKJMPFMB.X or EMPTY) - that is what aims the beam at the subsystem; the weapon client drives the PrecisionPhaserFire timing widget itself from power/crew state (FPDCLAMMJGC) and Fire() evaluates hit/miss at fire time from the arrow position (damage 2x subsystem / 3x general, BoostPhaserDamage flag) - there is no separate long beam, the beam is stock. Eligibility rule (TacticalTargetUI.cs:3124-3134): the radio HandInteraction is Interactable only for Phasers/Shields/Engines once known - Comms/Life/Cargo/Science get no radio, so the 189 dot Comms entry is REMOVED. One-at-a-time: no ToggleGroup or uncheck code exists in the dump (scene wiring, unverifiable from the decompile), so our code enforces it. BUILD: fixed the init-order bug (the dot init lines that nulled the just-built dot are gone); the dot is now a real toggle - on: turn every other row radio off, set this radio on (SubsystemUI.radioButton/radioButtonTNG via the _subsystemUIs array, Toggle-scan fallback), call SetTargetSubsystem(X) directly by reflection, SetPrecisionFireActive(true); off: radio off, SetTargetSubsystem(EMPTY), SetPrecisionFireActive(false). The dot turns green while its row is the precision target, cyan while available, reconciled with the live radio once a second. PhaserDLL untouched - beam, cone gate, CanFire and FIRE are stock/PhaserDLL already. No scan, card, grid, bar, or hotkey change.)" + "v0.2.228 (AllMenusHaveRows timer fix, Cleo's word 28 Nov ~20:16 EST - 'We should fix that after this', after precision fire 227. FPS audit v3 Critical #1, re-checked 28 Nov and still live in 227: _menuPollTimer was only reset inside the !AllMenusHaveRows() branch, so in the normal rows-added state the timer stayed expired and AllMenusHaveRows() - Diag13SceneObjects, FindObjectsOfType + Resources.FindObjectsOfTypeAll, a full-memory scan - ran EVERY frame. The v0.2.222 timer-first check did not fix it, it only gated the poll call. BUILD: the timer is now reset on the true branch too - when it expires, reset to MenuPollEverySec (1 s) first, then only poll when rows are missing. The full-memory scan now runs at most once per second in both states (rows missing AND rows added), never every frame. Nothing else changes - precision fire 227 stays exactly as built. No scan, card, grid, bar, or hotkey change.)" + "v0.2.229 (precision timing widget on OUR scan dialog, Cleo's word 28 Nov ~20:27 EST - 'It should show up on our new scan dialog'. Dump re-verified: PrecisionPhaserFire is a QuasarWidget (target-zone + moving-arrow, Normal/Hit/Missed) held as ConsoleTactical._precisionPhaserFireDisplay, scene-wired to the STOCK TNG console - SetPrecisionFireActive only flips its Quasar visible flag and shows the stock _precisionFireGroupTNG ('Precision Mode Active' green / 'Precision Mode Lost' yellow status). Nothing reparents it, so in 227/228 it showed (if at all) at its stock position, never on our dialog. Who moves the arrow is NOT in decompile/full (no BeamWeaponClient.cs, no caller of the arrow setters), so the 227 'weapon client drives it' is unverified - the live state is read off the component itself instead. BUILD: a mirror, not a reparent (the stock widget is never touched): our own 251.5x18 strip on the dialog's bottom edge at canvas (-200.55, 38.0), y 29..47, same background-ui 9-slice, same BasePanel plane + sibling assert as the scan box; status text left (stock status text, 'NNNN|' prefix stripped), timing track right (116 wide, zone rect + arrow bar, cyan/white Normal, green Hit, red Missed), driven at 10 Hz from the stock widget's live arrow/zone/state fields, shown only while the stock widget is visible plus a 3 s 'Precision Mode Lost' linger (yellow). The 227 dot toggle logic, scan fixes, card placement, grid, bars and hotkey are untouched.)" + "v0.2.231 (Cleo 28 Nov ~23:24 EST flight of 230, five items: (1) PRECISION DOT VISIBLE - the 230 flight proves the dot toggles (15 precision ON/OFF lines 23:19:47-23:20:10) but Cleo sees no green radio button and has to click the name: the dot was 10x10, CYAN like the checkmark, parked at the bar top-left corner (6, 10) overlapping the cyan checkmark and the blue bar, so it merged into the blob. The dot is now 14x14 GREEN, parked mid-left between the checkmark (x 6..18) and the name (name moves 24 -> 42), a distinct button immediately left of the name; while it IS the precision target it stays green and gains a white centre pip. The mechanic is untouched (Tac189PrecisionDot, SetTargetSubsystem, one-at-a-time, Phasers/Shields/Engines only). The dot show/hide is now logged change-only per row (the 230 log had no appearance line). (2) FPS - the asteroid edge fade ran its per-vertex loop every frame per rock per map while the fade only moves on a seconds-long edge crossing and the upload was already change-only: the compute now runs at 10 Hz per map (same precedent as the anomaly fresnel); positions/sizes/rotations still update every frame. The rest of the audit list was re-checked and ruled OUT, not re-applied: markers/grid/detail stay unthrottled (Cleo rule - stale grid is game-breaking), lines fresnel already cached-camera + change-only upload, curve already a compiled delegate, asteroid per-rock already reflection-free, projectile scan already 0.1 s, log burst is build-time only. (3) BRIDGE ARROW REMOVED - the 3D green arrow prop is gone (Cleo: fine without it): prop GO + mesh + anchor + spin + loader + show/hide + update + diag + TryHelmBridgeAnchor + EscapeArrowObjFileName + ViewscreenArrowSizeM deleted, install no longer copies escape-arrow.obj into RollPatchData (the stale copy is removed). The escape-vector RING (torus on the sphere) and green LINE (ship to ring, both maps) are untouched. (4) BRIEFING CARDS PER SEAT - VERIFIED UNIFORM, no code change: RepositionAll computes every card from its own console transform + the shared centre/lipY with identical constants, so in each seat frame the card sits 0.45 m back toward the centre, 0.10 m right, 0.30 m above the lip, yaw -25 - and the 23:16:34 flight log proves it live (all four seats: same |offset| 0.46 m, same lip y 1.05, same yaw -25; seatIndex is only a label). (5) PhaserDLL envelope is a separate DLL (v0.1.12, +/-55 -> +/-40). No hybrid change.)" + "v0.2.232 (ASTEROIDS REMOVED, Cleo 29 Nov ~00:10 EST - \"the asteroids don't work yet, how about we leave the asteroid code out for now, it's ok without it\": the whole asteroid rendering path is out of SphereMap.cs - the SectorFXManager field-list read, the mission-placed static scan, the per-rock map copies, the per-vertex edge fade (including the 231 10 Hz throttle, now moot), the asteroid pools/roots/seen sets, all asteroid logging and the Icon_Asteroid grid icon entry. The projectile pass keeps its own mapping: it now computes its own live Unity->sim factor from BodyInfos (same relative-distance math the asteroid pass used on field bodies; live factor is 10.000 in the 28 Nov flights, NOT the 0.1 fallback, so a bare 0.1 constant would have put every torpedo/beam 100x too close to the ship). The anomaly-size comments that mention the old NewAsteroid collider leak stay - they document why the anomaly read is narrow, not asteroid rendering. The 231 staging copy keeps the removed code recoverable. Nothing else changes.)" + "v0.2.233 (ESCAPE VECTOR CLEARS AFTER IMPULSE, Cleo 29 Nov ~01:31 EST - after an impulse the vector for the impulse just taken stayed on the 3D map: root cause, the game never clears the impulse destination (POLCIGDAIKK.BGDPHLDEPLI is only nulled in Destroy) and only clears the plotted flag on arrival, so the stale destination kept TryImpulseDirection true forever (live log: dir=zero at arrival 01:27:14, then impulse ok again 01:27:40). Fix: a run-done latch on the dump-proven impulse state machine (KANLFOJDHPL: Turning/Accelerating/Flying/Decelerating/Cooldown/Deactivated) - a run ending (was running, now Cooldown or Deactivated) latches done and suppresses the impulse vector until helm picks a new destination (destination reference changes) or plots a new course (plotted flag true); warp is untouched, it self-clears (the selected system equals the current system on arrival, so the warp direction goes zero). Nothing else changes.)");

            // v0.2.13-diag: instance inventory at load (animators usually
            // absent yet — "none found" is data; re-logged on menu open).
        }

        // The player craft, reached the same way the Revival mod reaches it.
        private static SectorBody ResolvePlayerCraft()
        {
            try { return Bridge.AGAFPEFMEGB?.DADHBNBICAJ as SectorBody; }
            catch { return null; }
        }

        private static bool InMission()
        {
            try { return Mission.MissionManager.IEFBKOMBFGO != null; }
            catch { return false; }
        }

        // Best-effort: don't roll while warping or on an impulse run.
        // Any failure here just means "no gate", never a crash.
        //
        // v0.1.1: the old code read GCOAODPDBEI off the SectorBody. That
        // member exists only on AI.AgentShip (the AI ships' engines
        // holder), never on a player craft — so it always returned null
        // and this gate NEVER fired. The gate now reads the warp/impulse
        // state off the resolved engine client, exactly the way the game's
        // own BatchFixedUpdate does: engine -> facade (ICIOFECOJKP) ->
        // IsWarping / ImpulseManager.IsOperating.
        // v0.2.214: the impulse half of that read is DEAD -
        // ImpulseManager appears NOWHERE in the decompile, so the
        // facade lookup always returned null and this gate NEVER
        // fired during impulse (the 213 follow-up). The impulse half
        // now reads the plotted flag off the POLCIGDAIKK the way the
        // game does (craft.GCOAODPDBEI.POLCIGDAIKK, the 213 path):
        // plotted = on an impulse run; destination selected but not
        // plotted is line-up, roll to align. The old facade path
        // stays below as a fallback only. Warp behaviour unchanged.
        // Gate state is logged change-only so the flight proves it
        // fires during impulse.
        private static bool _rollGateLast = false;
        private static bool _rollGateImpulseLast = false;

        // v0.2.222: the facade chain (engine -> ICIOFECOJKP ->
        // IsWarping / ImpulseManager.IsOperating) ran as fresh
        // Traverse.Create + member resolves on EVERY FixedUpdate
        // tick. The members are resolved once per type and cached;
        // a failed resolve falls back to the Traverse read, so a
        // miss costs nothing and can never break the gate. Types
        // are fixed for the session, so the cache cannot go stale
        // (a different runtime type re-resolves).
        private static PropertyInfo _facadeProp;
        private static bool _facadePropTried;
        private static Type _facadeWarpType;
        private static PropertyInfo _facadeIsWarpingProp;
        private static Type _facadeImpType;
        private static PropertyInfo _facadeImpulseMgrProp;
        private static Type _impulseOpType;
        private static PropertyInfo _impulseIsOperatingProp;

        private static object ReadEngineFacade(SimpleEngineClient engine)
        {
            try
            {
                if (_facadeProp == null && !_facadePropTried)
                {
                    _facadePropTried = true;
                    _facadeProp = AccessTools.Property(typeof(SimpleEngineClient), "ICIOFECOJKP");
                }
                if (_facadeProp != null) return _facadeProp.GetValue(engine, null);
            }
            catch { }
            try { return Traverse.Create(engine).Property("ICIOFECOJKP").GetValue(); }
            catch { return null; }
        }

        // The property's getter, looked up once per (type, name), misses
        // included. The game's PROPERTY names are obfuscated in metadata but
        // its accessor METHODS kept their names (get_IsWarping), so
        // AccessTools.Property(t, "IsWarping") never resolves: the old code
        // retried it on every call, fell through to Traverse, which failed
        // the same way, and Harmony logged a warning for each - some 70
        // lines a second into the BepInEx log during a mission, and "is the
        // ship warping" always read false.
        private static readonly Dictionary<string, MethodInfo> _facadeGetters = new Dictionary<string, MethodInfo>();

        private static object ReadFacadeProp(object obj, string name, ref Type typeCache, ref PropertyInfo propCache)
        {
            try
            {
                Type t = obj.GetType();
                string key = t.FullName + "|" + name;
                MethodInfo getter;
                if (!_facadeGetters.TryGetValue(key, out getter))
                {
                    const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
                    for (Type at = t; at != null && getter == null; at = at.BaseType)
                        getter = at.GetMethod("get_" + name, flags | BindingFlags.DeclaredOnly, null, Type.EmptyTypes, null);
                    _facadeGetters[key] = getter;
                    if (getter == null) LogLine("WARNING: " + t.FullName + ".get_" + name + " not found; it reads as unset.");
                }
                return getter != null ? getter.Invoke(obj, null) : null;
            }
            catch { return null; }
        }

        internal static bool IsWarpingOrImpulsing(SectorBody craft)
        {
            bool warping = false;
            bool impulse = false;
            object facade = null;
            try
            {
                var engine = PlayerEngine;
                if (engine != null) facade = ReadEngineFacade(engine);
            }
            catch { }
            try
            {
                if (facade != null)
                {
                    object isWarping = ReadFacadeProp(facade, "IsWarping", ref _facadeWarpType, ref _facadeIsWarpingProp);
                    if (isWarping is bool w && w) warping = true;
                }
            }
            catch { }
            try { impulse = EscapeVector.IsImpulsePlotted(); } catch { impulse = false; }
            if (!impulse)
            {
                try
                {
                    if (facade == null)
                    {
                        var engine = PlayerEngine;
                        if (engine != null) facade = ReadEngineFacade(engine);
                    }
                    if (facade != null)
                    {
                        object imp = ReadFacadeProp(facade, "ImpulseManager", ref _facadeImpType, ref _facadeImpulseMgrProp);
                        if (imp != null)
                        {
                            object operating = ReadFacadeProp(imp, "IsOperating", ref _impulseOpType, ref _impulseIsOperatingProp);
                            if (operating is bool o && o) impulse = true;
                        }
                    }
                }
                catch { }
            }
            bool result = warping || impulse;
            if (result != _rollGateLast || impulse != _rollGateImpulseLast)
            {
                _rollGateLast = result;
                _rollGateImpulseLast = impulse;
                RollPatch.LogLine("roll gate: warping/impulsing=" + result + " (warping=" + warping + ", impulse plotted=" + impulse + ").");
            }
            return result;
        }

        internal static void Tick()
        {
            // v0.2.0: the keys are bindings now, not hardcoded H/J.
            // Bridge Crew's craft basis is opposite the original menu
            // assumption: positive torque is port/left and negative is
            // starboard/right. Keep saved keybind IDs/labels unchanged and
            // correct direction only at this input-to-torque boundary.
            // v0.2.43: helm joystick — poll the puck axis first (frame
            // level; console discovery inside is throttled to 1 Hz),
            // then the keys into the held flags. The joystick is analog
            // and wins over the keys when deflected; centred, the keys
            // drive roll (below). v0.2.46: the buttons are deleted
            // entirely (Cleo: deprecated in both toggle states).
            MergedLog.FlushIfDue();
            SetMeshHook();
            long prof = Prof.Start();
            HelmJoystick.Tick();
            Prof.Stop("helm joystick", prof);
            prof = Prof.Start();
            ChevronsMeshSwap.Tick();
            Prof.Stop("chevrons", prof);
            prof = Prof.Start();
            SphereMap.Tick();
            Prof.Stop("SPHERE MAP TICK (all)", prof);
            Prof.FrameEnd();
            _leftHeld = RollBindings.RollLeftHeld();
            _rightHeld = RollBindings.RollRightHeld();
            _upHeld = RollBindings.MoveUpHeld();
            _downHeld = RollBindings.MoveDownHeld();
            // Helm only, using the game's own gate:
            // ConsoleBase.IsValidForHotKeyInput — the check
            // ConsoleHelm.BatchUpdate uses for its hotkeys. No solo
            // exception (v0.1.3): solo needs the helm seat too.
            bool helm = IsHelmLocal();
            if ((_leftHeld || _rightHeld || _upHeld || _downHeld) && !helm && !_helmGateLogged)
            {
                WriteLog("roll / 3D-move input ignored: local player is not on helm.");
                _helmGateLogged = true;
            }
            // v0.2.28: the briefing-room toggle gates everything. OFF means
            // vanilla: no roll input is even registered.
            // v0.2.43: roll — a deflected joystick wins over the keys;
            // a centred joystick defers to them. Same gates as before
            // (toggle, helm seat).
            float keyRoll = (_leftHeld != _rightHeld) ? (_leftHeld ? 1f : -1f) : 0f;
            // 0.8.14: the stick's left / right is strafe by default, so in VR roll is on the controllers' grips
            // (GripRoll): left grip rolls left, right grip rolls right. A deflected stick (when it is set to
            // roll) wins, then the grips, then the keys.
            float gripRoll = (Flight3D.Enabled && helm) ? GripRollInput() : 0f;
            LocalRoll = (Flight3D.Enabled && helm)
                ? (HelmJoystick.RollInput != 0f ? HelmJoystick.RollInput : gripRoll != 0f ? gripRoll : keyRoll)
                : 0f;

            // v0.2.43: helm joystick — analog elevation from the puck
            // (up = climb, down = descend). Same gates as roll (toggle,
            // helm seat). Centred puck reads 0.
            // v0.2.68: the 3D MOVE UP / DOWN keys are a second source
            // for the same spring input: a deflected puck wins over the
            // keys, a centred puck defers to them — exactly like roll.
            // Toggle OFF: LocalElevation is 0 and the game's own spring
            // runs, so the move keys do nothing (like roll).
            float keyElev = (_upHeld != _downHeld) ? (_upHeld ? 1f : -1f) : 0f;
            LocalElevation = (Flight3D.Enabled && helm)
                ? (HelmJoystick.ElevationInput != 0f ? HelmJoystick.ElevationInput : keyElev)
                : 0f;

            // Sideways: the two strafe keys, at the helm with the toggle on.
            float keyStrafe = 0f;
            if (Flight3D.Enabled && helm)
            {
                bool sl = StrafeKeyHeld(MergedConfig.StrafeLeftKey), sr = StrafeKeyHeld(MergedConfig.StrafeRightKey);
                if (sl != sr) keyStrafe = sr ? 1f : -1f;
                if (keyStrafe != 0f && !_strafeLogged)
                {
                    _strafeLogged = true;
                    WriteLog("3D MOVEMENT: strafe " + (sr ? "right" : "left") + " key held - sideways movement active (keys: "
                        + MergedConfig.StrafeLeftKey.Value + " / " + MergedConfig.StrafeRightKey.Value + ").");
                }
            }
            // The stick wins over the keys when it is pushed sideways, as with roll and climb.
            LocalStrafe = (Flight3D.Enabled && helm && HelmJoystick.StrafeInput != 0f) ? HelmJoystick.StrafeInput : keyStrafe;

            // v0.2.37: mid-mission joiner fix — sync Enabled from the room
            // prop in-mission, not just in the briefing room. A player
            // joining after launch never runs BriefingToggle, so without
            // this their gate stays OFF (helm broadcasts roll/pitch 0)
            // and, worse, if they become the controlling client via host
            // migration their engine postfix returns early and 3D flight
            // dies. 1 Hz while in-mission; the briefing-room refresh
            // still owns the lobby, and the ship-interface serialize
            // postfix picks the value up immediately on becoming the
            // controlling client. Logs once per mission that the sync is
            // active (proof it runs, even when the value never changes)
            // and on every change (inside SyncEnabledFromRoomProp).
            // Placed before the craft resolve so it runs even while the
            // craft is still resolving for a fresh joiner.
            _inMissionSyncTimer -= Time.deltaTime;
            if (_inMissionSyncTimer <= 0f)
            {
                _inMissionSyncTimer = InMissionSyncEverySec;
                if (InMission())
                {
                    var prop = Flight3D.SyncEnabledFromRoomProp("in-mission sync");
                    if (!_inMissionSyncLogged)
                    {
                        _inMissionSyncLogged = true;
                        WriteLog("3D MOVEMENT: in-mission sync active (" + Flight3D.RoomDiagnostics() + "); room prop F3D="
                            + (prop.HasValue ? prop.Value.ToString() : "absent") + ", Enabled=" + Flight3D.Enabled + ".");
                    }
                }
                else
                {
                    _inMissionSyncLogged = false;
                }
            }

            // If the keybind menu was already built before we loaded, the
            // Awake prefix missed it; poll until our rows are in.
            // v0.2.14: per-instance — poll until EVERY live KeybindUI has
            // the rows, not just the first one found.
            _menuPollTimer -= Time.deltaTime;
            // v0.2.222: timer first - the scan (FindObjectsOfType +
            // Resources.FindObjectsOfTypeAll) ran every frame; the
            // poll below was already 1 Hz gated, so checking the
            // timer first changes nothing but the scan rate.
            // v0.2.228: the 222 gate was not enough - the timer was
            // only reset inside the !AllMenusHaveRows() branch, so
            // once the rows were in, the timer stayed expired and
            // AllMenusHaveRows() (the full-memory scan) ran EVERY
            // frame. Reset the timer on both branches: the scan now
            // runs at most once per MenuPollEverySec in either state.
            // Once every live menu has its rows the scan backs off to
            // MenuSettledPollEverySec: a new KeybindUI gets its rows from
            // the Awake prefix, so this poll is only the backstop, and at
            // 1 Hz it was two whole-memory scans a second for the whole
            // session, in the menus and in every mission.
            if (_menuPollTimer <= 0f)
            {
                if (RollBindings.AllMenusHaveRows())
                {
                    _menuPollTimer = MenuSettledPollEverySec;
                }
                else
                {
                    _menuPollTimer = MenuPollEverySec;
                    RollBindings.PollForMenu();
                }
            }

            // The keybind screen is a pause-menu surface, not a HandAnimator
            // popup. The native rebuild hook supplies its rows.  The pointer
            // must retain its normal queued-event path; the bridge only
            // supplements its missing runtime-row hit test.
            RollBindings.UpdateCustomKeyMouseTarget();

            // Refresh the cached player ship / engine / rigidbody every frame.
            // The BatchFixedUpdate patches compare by reference, so this
            // stays cheap in the physics step.
            var craft = ResolvePlayerCraft();
            if (craft == null)
            {
                PlayerCraft = null;
                PlayerEngine = null;
                PlayerRb = null;
                CachedFacade = null;
                return;
            }
            if (craft != PlayerCraft)
            {
                PlayerCraft = craft;
                PlayerEngine = null;
                PlayerRb = craft.GetComponent<Rigidbody>();
                CachedFacade = null;
                // v0.1.1: the old primary lookup read GCOAODPDBEI off the
                // SectorBody. That member exists only on AI.AgentShip, never
                // on a player craft, so it always returned null and the
                // patches never fired. The GetComponent fallback missed too:
                // the engine client lives on a child GameObject of the ship,
                // not the craft root (Defiant.cs reaches it the same way —
                // SimpleEngine.GetComponent<SimpleEngineClient>() on the
                // subsystem's own GameObject). GetComponentInChildren
                // searches the whole ship hierarchy, root included.
                SimpleEngineClient onRoot = null;
                SimpleEngineClient inChildren = null;
                try { onRoot = craft.GetComponent<SimpleEngineClient>(); } catch { }
                try { inChildren = craft.GetComponentInChildren<SimpleEngineClient>(); } catch { }
                PlayerEngine = inChildren ?? onRoot;
                WriteLog("engine lookup: craft=" + craft.name
                    + ", GetComponent=" + Describe(onRoot)
                    + ", GetComponentInChildren=" + Describe(inChildren)
                    + ", resolved=" + Describe(PlayerEngine));
                TryReadMaxYawAcc();
                _helmGateLogged = false;
            }
            FixedTick();
        }

        private static string Describe(object o)
        {
            return o == null ? "null" : o.GetType().FullName;
        }

        // Reads the ship's _maxYawAcc once the engine is resolved, for the
        // roll-acceleration scale. Called from Update() and from the patch's
        // rigidbody-match path, whichever resolves the engine first.
        internal static void TryReadMaxYawAcc()
        {
            if (PlayerEngine == null || MaxYawAccKnown) return;
            try
            {
                var acc = Traverse.Create(PlayerEngine).Field("_maxYawAcc").GetValue<float>();
                if (acc > 0f)
                {
                    MaxYawAcc = acc;
                    MaxYawAccKnown = true;
                    LogLine("player engine found: craft=" + (PlayerCraft != null ? PlayerCraft.name : "?")
                        + ", _maxYawAcc=" + acc.ToString("F2") + " deg/s^2");
                }
            }
            catch (Exception e)
            {
                LogLine("WARNING: could not read _maxYawAcc (" + e.Message + "); using fallback " + MaxYawAcc + " deg/s^2.");
                MaxYawAccKnown = true; // don't spam; fallback stands
            }
        }

        // v0.2.34: reads the engine's yaw input (-1..1) for the
        // local-space yaw correction. WHY NOT Traverse.Property("yaw"):
        // v0.2.32 did exactly that and it silently returned 0 every
        // frame — the game's property names are obfuscated in metadata
        // (no property literally named "yaw" exists; the decompiler only
        // shows the real name via names.map), so the read threw, the
        // catch degraded the correction torque to exactly zero, and the
        // ship yawed pure world-space. Proven 18 Nov: xref src of
        // get_yaw/set_yaw shows the auto-property's backing field is
        // <HFBPECIMBEJ>k__BackingField (property metadata name
        // HFBPECIMBEJ). Read that field directly (same pattern as the
        // working _maxYawAcc field read and RollBindings'
        // <...>k__BackingField read); fall back to the obfuscated
        // property name; NEVER fail silently again — a failed read logs
        // a one-time WARNING so a dead correction can never again look
        // like a live one.
        // v0.2.166 (step 13): the yaw backing-field FieldInfo,
        // resolved once — the old code ran Traverse.Create +
        // Field resolve on every physics tick.
        private static FieldInfo _yawBackingField;
        private static bool _yawBackingFieldTried;

        internal static float ReadEngineYaw(SimpleEngineClient engine)
        {
            try
            {
                if (_yawBackingField == null && !_yawBackingFieldTried)
                {
                    _yawBackingFieldTried = true;
                    _yawBackingField = AccessTools.Field(typeof(SimpleEngineClient), "<HFBPECIMBEJ>k__BackingField");
                }
                if (_yawBackingField != null) return (float)_yawBackingField.GetValue(engine);
            }
            catch { }
            try { return Traverse.Create(engine).Property("HFBPECIMBEJ").GetValue<float>(); }
            catch { }
            // v0.2.223: the identical fallback above used to run
            // twice in a row - a second doomed call after the
            // first threw. One fallback is the whole behaviour.
            if (!YawReadWarned)
            {
                YawReadWarned = true;
                LogLine("WARNING: could not read engine yaw (backing field <HFBPECIMBEJ> + property HFBPECIMBEJ both failed); local-space yaw correction is OFF, yaw stays vanilla world-Y.");
            }
            return 0f;
        }

        // v0.2.36: the engine's along-nose speed (_forwardSpeed) for the
        // velocity-follows-nose correction. WHY NOT
        // Traverse.Field("_forwardSpeed"): the field is inherited from
        // BaseEngines under an obfuscated name — the type dump shows no
        // field literally named _forwardSpeed on SimpleEngineClient, and
        // names.map has no entry for it (it is one of BaseEngines'
        // JJKFLPGCCKD / BGNCJJPAFNP / CNCJHIFPBBB). The ACCESSOR method
        // names are real (proven by the type dump + getter/setter src,
        // 18 Nov: get_forwardSpeed returns the field, set_forwardSpeed
        // assigns it, and nothing else in the game calls the setter), so
        // read/write goes through them — same lesson as the yaw read.
        // MethodInfos are resolved once and cached; a failed resolve or
        // invoke logs a one-time WARNING and the caller skips the velocity
        // rewrite (velocity stays vanilla horizontal) — never silent.
        private static MethodInfo _getForwardSpeed;
        private static MethodInfo _setForwardSpeed;
        private static bool _forwardSpeedWarned;

        internal static bool TryReadForwardSpeed(SimpleEngineClient engine, out float speed)
        {
            speed = 0f;
            try
            {
                if (_getForwardSpeed == null)
                {
                    _getForwardSpeed = typeof(SimpleEngineClient).GetMethod("get_forwardSpeed",
                        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                }
                if (_getForwardSpeed == null) throw new MissingMethodException("get_forwardSpeed not found on SimpleEngineClient");
                speed = (float)_getForwardSpeed.Invoke(engine, null);
                return true;
            }
            catch (Exception e)
            {
                if (!_forwardSpeedWarned)
                {
                    _forwardSpeedWarned = true;
                    LogLine("WARNING: could not read engine forwardSpeed (" + e.Message + "); velocity-follows-nose is OFF, velocity stays vanilla horizontal.");
                }
                return false;
            }
        }

        internal static bool TryWriteForwardSpeed(SimpleEngineClient engine, float speed)
        {
            try
            {
                if (_setForwardSpeed == null)
                {
                    _setForwardSpeed = typeof(SimpleEngineClient).GetMethod("set_forwardSpeed",
                        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                }
                if (_setForwardSpeed == null) throw new MissingMethodException("set_forwardSpeed not found on SimpleEngineClient");
                _setForwardSpeed.Invoke(engine, new object[] { speed });
                return true;
            }
            catch (Exception e)
            {
                if (!_forwardSpeedWarned)
                {
                    _forwardSpeedWarned = true;
                    LogLine("WARNING: could not write engine forwardSpeed (" + e.Message + "); velocity-follows-nose is OFF, velocity stays vanilla horizontal.");
                }
                return false;
            }
        }

        // v0.2.38: the engine's elevation factor. v0.2.38 wrote the helm
        // buttons (SHIP UP / SHIP DOWN) here; v0.2.42 writes 0 to idle
        // the game's spring (section 11) — the patch owns the spring
        // now. WHY NOT Traverse.Field:
        // elevationChangeFactor is a real property on SimpleEngineClient
        // (get_/set_elevationChangeFactor — proven by the a5/c/c2
        // decompiles, 18 Nov); the field behind it is inherited from
        // BaseEngines under an obfuscated name with no names.map entry,
        // so the accessors are the verified route (same lesson as
        // yaw/forwardSpeed). The setter is resolved once and cached; a
        // failed resolve or invoke logs a one-time WARNING and the
        // the joystick loses elevation (roll/pitch are unaffected) — never
        // silent.
        private static MethodInfo _setElevationFactor;
        private static bool _elevationFactorWarned;

        internal static void SetEngineElevationFactor(SimpleEngineClient engine, float factor)
        {
            try
            {
                if (_setElevationFactor == null)
                {
                    _setElevationFactor = typeof(SimpleEngineClient).GetMethod("set_elevationChangeFactor",
                        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                    if (_setElevationFactor == null && typeof(SimpleEngineClient).BaseType != null)
                    {
                        // Inherited from SimpleEngine: walk one base up.
                        _setElevationFactor = typeof(SimpleEngineClient).BaseType.GetMethod("set_elevationChangeFactor",
                            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                    }
                }
                if (_setElevationFactor == null) throw new MissingMethodException("set_elevationChangeFactor not found on SimpleEngineClient");
                _setElevationFactor.Invoke(engine, new object[] { factor });
            }
            catch (Exception e)
            {
                if (!_elevationFactorWarned)
                {
                    _elevationFactorWarned = true;
                    LogLine("WARNING: could not write engine elevationChangeFactor (" + e.Message + "); helm-joystick elevation is OFF (roll/pitch unaffected).");
                }
            }
        }

        // v0.2.42: the patch-owned elevation spring (section 11).
        // Reads the game's own constants (_posSpringForce /
        // _posSpringDamp, real field names on SimpleEngineClient, same
        // Traverse pattern as _maxYawAcc) once per engine; a failed
        // read logs a one-time WARNING and the fallback stands — never
        // silent.
        private static bool _elevSpringWarned;

        internal static void TryReadElevSpringConstants()
        {
            if (PlayerEngine == null || ElevSpringConstantsKnown) return;
            try
            {
                ElevSpringForce = Traverse.Create(PlayerEngine).Field("_posSpringForce").GetValue<float>();
                ElevSpringDamp = Traverse.Create(PlayerEngine).Field("_posSpringDamp").GetValue<float>();
                ElevSpringConstantsKnown = true;
                LogLine("elevation spring constants: force=" + ElevSpringForce.ToString("F4")
                    + ", damp=" + ElevSpringDamp.ToString("F4") + " (read off the engine).");
            }
            catch (Exception e)
            {
                ElevSpringConstantsKnown = true; // don't spam; fallback stands
                LogLine("WARNING: could not read elevation spring constants (" + e.Message
                    + "); using fallback force=" + ElevSpringForce.ToString("F4")
                    + " damp=" + ElevSpringDamp.ToString("F4") + ".");
            }
        }

        // v0.2.42: sector bounds + ship height for the spring's
        // target/headroom math — the original's access path
        // (craft.systemTransform.Position.y / UnitToMeterScale,
        // craft.sector.Max/MinElevation). All real metadata names,
        // proven by the e42 xref dumps 18 Nov: SectorBody
        // get_systemTransform / get_sector, SystemTransform.Position
        // (Vector3d), ISector get_MaxElevation / get_MinElevation,
        // SimulationSpace.UnitToMeterScale (static double). Resolved
        // once and cached; a failed resolve logs once and the last
        // known half-range stands (the headroom clamp is skipped for
        // that frame). Never silent.
        private static MethodInfo _getSystemTransform;
        private static MethodInfo _getSector;
        private static MethodInfo _getSysPosition;
        private static MethodInfo _getMaxElevation;
        private static MethodInfo _getMinElevation;
        private static FieldInfo _unitToMeterScale;
        private static bool _elevSectorResolved;
        private static bool _elevSectorWarned;

        // Sim units in a metre (SimulationSpace.UnitToMeterScale), once TryReadElevSector has resolved it; else 1.
        internal static float SimUnitsPerMetre()
        {
            try { if (_unitToMeterScale != null) return (float)(double)_unitToMeterScale.GetValue(null); } catch { }
            return 1f;
        }

        internal static bool TryReadElevSector(out float halfRange, out float heightM)
        {
            halfRange = ElevHalfRange;
            heightM = float.NaN;
            try
            {
                if (!_elevSectorResolved)
                {
                    _elevSectorResolved = true;
                    var sectorBodyType = typeof(SectorBody);
                    _getSystemTransform = sectorBodyType.GetMethod("get_systemTransform",
                        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                    _getSector = sectorBodyType.GetMethod("get_sector",
                        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                    var simSpaceType = AccessTools.TypeByName("SimulationSpace");
                    if (simSpaceType != null)
                        _unitToMeterScale = simSpaceType.GetField("UnitToMeterScale",
                            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                    if (_getSystemTransform == null || _getSector == null || _unitToMeterScale == null)
                        throw new MissingMethodException("elevation sector accessors did not resolve (systemTransform="
                            + (_getSystemTransform != null) + ", sector=" + (_getSector != null)
                            + ", UnitToMeterScale=" + (_unitToMeterScale != null) + ").");
                }
                if (PlayerCraft == null) return false;
                var sysTransform = _getSystemTransform.Invoke(PlayerCraft, null);
                if (sysTransform == null) return false;
                if (_getSysPosition == null)
                    _getSysPosition = sysTransform.GetType().GetMethod("get_Position",
                        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                var sector = _getSector.Invoke(PlayerCraft, null);
                if (sector == null) return false;
                if (_getMaxElevation == null)
                    _getMaxElevation = sector.GetType().GetMethod("get_MaxElevation",
                        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                if (_getMinElevation == null)
                    _getMinElevation = sector.GetType().GetMethod("get_MinElevation",
                        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                if (_getSysPosition == null || _getMaxElevation == null || _getMinElevation == null)
                    throw new MissingMethodException("elevation sector accessors did not resolve on second pass.");
                var pos = _getSysPosition.Invoke(sysTransform, null);
                double scale = (double)_unitToMeterScale.GetValue(null);
                double posY = ((Vector3d)pos).y;
                float maxElev = (float)_getMaxElevation.Invoke(sector, null);
                float minElev = (float)_getMinElevation.Invoke(sector, null);
                halfRange = (maxElev - minElev) * 0.5f;
                heightM = (float)(posY / scale);
                if (!ElevSectorKnown)
                {
                    ElevSectorKnown = true;
                    LogLine("elevation sector: halfRange=" + halfRange.ToString("F1")
                        + " m, UnitToMeterScale=" + scale + " (read off the craft).");
                }
                return true;
            }
            catch (Exception e)
            {
                if (!_elevSectorWarned)
                {
                    _elevSectorWarned = true;
                    LogLine("WARNING: could not read elevation sector/height (" + e.Message
                        + "); using last known halfRange=" + ElevHalfRange.ToString("F1")
                        + " m with no headroom clamp.");
                }
                return false;
            }
        }

        // v0.2.42: one FixedUpdate step of the patch-owned elevation
        // spring — the ORIGINAL law (section 11), integrated into our
        // own state, never from velocity.y. Called from the
        // BatchFixedUpdate prefix (controlling client, toggle ON).
        // Warp/impulse zeroes the state, mirroring the original
        // zeroing velocity there.
        // The grips, in VR only (a gamepad's own "grab" must not roll the ship): + is a roll to the left, as
        // the roll keys' is. The game reads the grips only to close the hand into a fist.
        private const float GripDeadzone = 0.25f;
        private static bool _gripRollLogged;

        private static float GripRollInput()
        {
            try
            {
                if (MergedConfig.GripRoll == null || !MergedConfig.GripRoll.Value) return 0f;
                if (!UnityEngine.VR.VRSettings.enabled) return 0f;
                float left = SVR.InputManager.GetAxis(SVR.FEKBGPPHGEP.LeftHandGrab);
                float right = SVR.InputManager.GetAxis(SVR.FEKBGPPHGEP.RightHandGrab);
                left = left > GripDeadzone ? (left - GripDeadzone) / (1f - GripDeadzone) : 0f;
                right = right > GripDeadzone ? (right - GripDeadzone) / (1f - GripDeadzone) : 0f;
                float roll = Mathf.Clamp(left - right, -1f, 1f);
                if (roll != 0f && !_gripRollLogged)
                {
                    _gripRollLogged = true;
                    WriteLog("3D MOVEMENT: grip roll active (left grip " + left.ToString("F2") + ", right grip " + right.ToString("F2") + ").");
                }
                return roll;
            }
            catch { return 0f; }
        }

        private static bool StrafeKeyHeld(BepInEx.Configuration.ConfigEntry<KeyCode> key)
        {
            try { return key != null && key.Value != KeyCode.None && Input.GetKey(key.Value); }
            catch { return false; }
        }

        internal static float EffectiveStrafe()
        {
            if (!Flight3D.Enabled) return 0f;
            if (LocalStrafe != 0f) return LocalStrafe;
            if ((DateTime.UtcNow - NetworkStrafeSeen).TotalSeconds <= NetworkRollTimeoutSec) return NetworkStrafe;
            return 0f;
        }

        internal static float LocalStrafeForNetwork()
        {
            if (!Flight3D.Enabled) return 0f;
            if (PlayerCraft == null || !InMission()) return 0f;
            if (!IsHelmLocal()) return 0f;
            if (IsWarpingOrImpulsing(PlayerCraft)) return 0f;
            return LocalStrafe;
        }

        internal static void SetNetworkStrafe(float strafe)
        {
            if (float.IsNaN(strafe) || float.IsInfinity(strafe)) return;
            NetworkStrafe = Mathf.Clamp(strafe, -1f, 1f);
            NetworkStrafeSeen = DateTime.UtcNow;
            if (float.IsNaN(_lastNetworkStrafeLogged) || Mathf.Abs(strafe - _lastNetworkStrafeLogged) > 0.01f)
            {
                _lastNetworkStrafeLogged = strafe;
                WriteLog("network strafe received: " + strafe.ToString("F2"));
            }
        }

        // The up / down spring's shape (IntegrateElevSpring) without its
        // headroom limits: speed heads for force * (input * half height)
        // / damping, and decays to rest when the keys are let go.
        internal static void IntegrateStrafeSpring()
        {
            try
            {
                if (RollPatch.CapturedWarping) { StrafeSpringVx = 0f; return; }
                float factor = EffectiveStrafe();
                float vx = StrafeSpringVx;
                if (factor == 0f && Mathf.Abs(vx) < 0.003f) { StrafeSpringVx = 0f; return; }
                float accel = ElevSpringForce * (factor * ElevHalfRange) - ElevSpringDamp * vx;
                float next = vx + accel * Time.fixedDeltaTime;
                StrafeSpringVx = float.IsNaN(next) || float.IsInfinity(next) ? 0f : next;
            }
            catch { StrafeSpringVx = 0f; }
        }

        internal static void IntegrateElevSpring()
        {
            try
            {
                TryReadElevSpringConstants();
                // v0.2.166 (step 13): the prefix sets CapturedWarping
                // before calling this (its only caller) — no second
                // 4-Traverse chain per tick.
                if (RollPatch.CapturedWarping) { ElevSpringVy = 0f; return; }
                float factor = EffectiveElevation(); // -1, 0, 1 (local joystick or network)
                float halfRange;
                float heightM;
                bool haveHeight = TryReadElevSector(out halfRange, out heightM);
                if (haveHeight) ElevHalfRange = halfRange;
                else halfRange = ElevHalfRange;
                float target = 0f;
                if (haveHeight)
                {
                    float a = factor * halfRange;
                    float b = halfRange - heightM;
                    float b2 = -halfRange - heightM;
                    if (factor > 0f) target = Mathf.Min(a, b);
                    else if (factor < 0f) target = Mathf.Max(a, b2);
                }
                else if (factor != 0f)
                {
                    target = factor * halfRange; // no headroom data: unclamped target
                }
                float elevNorm = haveHeight ? Mathf.Clamp(heightM / halfRange, -1f, 1f) : 0f;
                float vy = ElevSpringVy;
                if (Mathf.Abs(vy) < 0.003f || elevNorm == Mathf.Sign(vy)) vy = 0f;
                float accel = ElevSpringForce * target - ElevSpringDamp * vy;
                float nextVy = vy + accel * Time.fixedDeltaTime;
                ElevSpringVy = float.IsNaN(nextVy) || float.IsInfinity(nextVy) ? 0f : nextVy;
            }
            catch (Exception e)
            {
                if (!_elevSpringWarned)
                {
                    _elevSpringWarned = true;
                    LogLine("WARNING: elevation spring integration failed (" + e.Message
                        + "); elevation is OFF this session (roll/pitch unaffected).");
                }
                ElevSpringVy = 0f;
            }
        }

        // v0.1.2 — helm-only gate. The game's own check: ConsoleHelm.BatchUpdate
        // runs its hotkeys only when IsValidForHotKeyInput passes, i.e. the
        // local player (PlayerManager.Instance.LocalPlayer) owns the helm
        // console. That is exactly the rule Cleo asked for: only the person
        // on the helm station rolls, host or another player.
        // v0.1.3: the solo fallback is gone at Cleo's ruling. The rule is
        // identical in solo and multiplayer — sit in the helm seat to roll.
        // In solo the local player starts at the captain's chair, so the
        // roll keys there log "roll input ignored" and do nothing, by design.
        // Fail-closed: any error counts as "not helm".
        // This game's own ship's helm console. In a PvP match every game
        // also holds the other ship's helm console (PvpConsoles' copy, fed
        // by that ship's helm player): its steering and its roll / pitch /
        // elevation floats are the other ship's and must never reach this
        // ship's inputs. Bridge's helm is always your own set's.
        internal static bool IsOwnHelm(ConsoleHelm console)
        {
            try
            {
                var own = Bridge.AGAFPEFMEGB;
                return own == null || ReferenceEquals(own, console);
            }
            catch { return true; }
        }

        internal static bool IsHelmLocal()
        {
            try
            {
                var helm = Bridge.AGAFPEFMEGB;
                if (helm == null) return false;
                NovaPlayerInfo player;
                return helm.IsValidForHotKeyInput(out player);
            }
            catch { return false; }
        }

        // The engine's SimpleEngine facade (ICIOFECOJKP), cached per ship.
        // Same object IsWarpingOrImpulsing already reads.
        internal static object ResolveFacade()
        {
            if (CachedFacade != null) return CachedFacade;
            try
            {
                var engine = PlayerEngine;
                if (engine == null) return null;
                CachedFacade = Traverse.Create(engine).Property("ICIOFECOJKP").GetValue();
                return CachedFacade;
            }
            catch { return null; }
        }

        // v0.1.2 — read the engine-power turning modifier and keep the
        // cached TurningMod fresh. This is the same modifier yaw's max rate
        // uses (SimpleEngineClient.currentMaxYaw = maxYaw * turningModifier),
        // computed on the server from engineering's power allocation
        // (SimpleEngineServer.applyPowerToSubsystemModifier: power units +
        // distribution modifier + crew bonus). Read off the facade exactly
        // the way the game's own client yaw code reads it.
        // If it reads <= 0 the server never computed it on this machine
        // (remote non-host client) — fall back to 1.0 so roll still works
        // wherever yaw's own physics torque works.
        internal static void RefreshTurningModifier()
        {
            // v0.2.166 (step 7): 1-2 Hz is indistinguishable in
            // gameplay — the cached value stands between refreshes.
            if (Time.time < _turningModNextAt) return;
            _turningModNextAt = Time.time + 0.5f;
            float mod = 1f;
            bool readable = false;
            try
            {
                var facade = ResolveFacade();
                if (facade != null)
                {
                    float v = Traverse.Create(facade).Property("turningModifier").GetValue<float>();
                    if (v > 0f && !float.IsNaN(v) && !float.IsInfinity(v)) { mod = v; readable = true; }
                }
            }
            catch { }
            TurningMod = mod;
            if (!TurningModKnown || Mathf.Abs(mod - _lastTurningModLogged) > 0.05f)
            {
                TurningModKnown = true;
                _lastTurningModLogged = mod;
                float eff = MaxYawAcc * mod * RollPowerMultiplier;
                WriteLog("roll accel: _maxYawAcc=" + MaxYawAcc.ToString("F2")
                    + " deg/s^2, turningModifier=" + mod.ToString("F2")
                    + (readable ? "" : " (unreadable/0 on this client, using 1.0)")
                    + ", x" + RollPowerMultiplier.ToString("F1")
                    + " => effective=" + eff.ToString("F2") + " deg/s^2");
            }
        }

        // The engine client's own Rigidbody (property CIMBLPNKDGC on
        // SimpleEngineClient; the same Rigidbody BatchFixedUpdate zeroes).
        internal static Rigidbody EngineRigidbody(SimpleEngineClient engine)
        {
            try { return Traverse.Create(engine).Property("CIMBLPNKDGC").GetValue() as Rigidbody; }
            catch { return null; }
        }

        // True when this BatchFixedUpdate instance is the player ship's
        // engine. By the resolved reference when we have it; while the
        // engine is still unresolved, by the Rigidbody — which we reliably
        // find off the craft. A rigidbody match self-heals the resolution:
        // the instance IS the player engine, so cache it and read the
        // tuning value now. Once resolved, this is a cheap reference check.
        internal static bool IsPlayerEngine(SimpleEngineClient instance)
        {
            if (instance == null) return false;
            if (PlayerEngine != null) return instance == PlayerEngine;
            if (PlayerRb != null)
            {
                var rb = EngineRigidbody(instance);
                if (rb != null && rb == PlayerRb)
                {
                    PlayerEngine = instance;
                    LogLine("player engine resolved via rigidbody match: " + instance.GetType().FullName);
                    TryReadMaxYawAcc();
                    return true;
                }
            }
            return false;
        }

        // Roll this frame: local keys win; otherwise the networked value
        // from the helm console state, if it arrived recently.
        internal static float EffectiveRoll()
        {
            // v0.2.28: toggle OFF = vanilla. One choke point covering
            // local and networked input alike.
            if (!Flight3D.Enabled) return 0f;
            if (LocalRoll != 0f) return LocalRoll;
            if ((DateTime.UtcNow - NetworkRollSeen).TotalSeconds <= NetworkRollTimeoutSec) return NetworkRoll;
            return 0f;
        }

        // What SerializeState broadcasts: our own roll input, gated like the torque.
        // v0.1.2: only the helm player broadcasts (non-helm LocalRoll is
        // already 0 from Update, this is belt and braces).
        internal static float LocalRollForNetwork()
        {
            // v0.2.28: toggle OFF broadcasts 0, like a released key.
            if (!Flight3D.Enabled) return 0f;
            if (PlayerCraft == null || !InMission()) return 0f;
            if (!IsHelmLocal()) return 0f;
            if (IsWarpingOrImpulsing(PlayerCraft)) return 0f;
            return LocalRoll;
        }

        internal static void SetNetworkRoll(float roll)
        {
            // A number that is not a number (NaN, infinity) passes straight
            // through Mathf.Clamp and would reach the ship's velocity or
            // torque: a crewmate's game, or anything on the wire, must not
            // be able to send one. Dropped; the last good value times out.
            if (float.IsNaN(roll) || float.IsInfinity(roll)) return;
            NetworkRoll = Mathf.Clamp(roll, -1f, 1f);
            NetworkRollSeen = DateTime.UtcNow;
            if (float.IsNaN(_lastNetworkRollLogged)
                || Mathf.Abs(roll - _lastNetworkRollLogged) > 0.01f)
            {
                _lastNetworkRollLogged = roll;
                WriteLog("network roll received: " + roll.ToString("F2"));
            }
        }

        // v0.2.35: pitch this frame — same shape as EffectiveRoll.
        // Local keys win; otherwise the networked value from the helm
        // console state, if it arrived recently. Toggle OFF = vanilla.
        internal static float EffectivePitch()
        {
            if (!Flight3D.Enabled) return 0f;
            if (LocalPitch != 0f) return LocalPitch;
            if ((DateTime.UtcNow - NetworkPitchSeen).TotalSeconds <= NetworkRollTimeoutSec) return NetworkPitch;
            return 0f;
        }

        // What SerializeState broadcasts: our own pitch input, gated like
        // the torque. Only the helm player broadcasts (non-helm LocalPitch
        // is never captured in the first place — the steering prefix
        // captures only for IsHelmLocal — this is belt and braces).
        internal static float LocalPitchForNetwork()
        {
            if (!Flight3D.Enabled) return 0f;
            if (PlayerCraft == null || !InMission()) return 0f;
            if (!IsHelmLocal()) return 0f;
            if (IsWarpingOrImpulsing(PlayerCraft)) return 0f;
            return LocalPitch;
        }

        internal static void SetNetworkPitch(float pitch)
        {
            if (float.IsNaN(pitch) || float.IsInfinity(pitch)) return;
            NetworkPitch = Mathf.Clamp(pitch, -1f, 1f);
            NetworkPitchSeen = DateTime.UtcNow;
            if (float.IsNaN(_lastNetworkPitchLogged)
                || Mathf.Abs(pitch - _lastNetworkPitchLogged) > 0.01f)
            {
                _lastNetworkPitchLogged = pitch;
                WriteLog("network pitch received: " + pitch.ToString("F2"));
            }
        }

        // v0.2.38: helm-joystick elevation this frame — same shape as
        // EffectiveRoll / EffectivePitch. Local joystick wins; otherwise
        // the networked value from the helm console state, if it arrived
        // recently. Toggle OFF = vanilla (no elevation input at all).
        internal static float EffectiveElevation()
        {
            if (!Flight3D.Enabled) return 0f;
            if (LocalElevation != 0f) return LocalElevation;
            if ((DateTime.UtcNow - NetworkElevationSeen).TotalSeconds <= NetworkRollTimeoutSec) return NetworkElevation;
            return 0f;
        }

        // What SerializeState broadcasts: our own joystick elevation input,
        // gated like the torque. Only the helm player broadcasts
        // (non-helm LocalElevation is already 0 from Update, this is
        // belt and braces).
        internal static float LocalElevationForNetwork()
        {
            if (!Flight3D.Enabled) return 0f;
            if (PlayerCraft == null || !InMission()) return 0f;
            if (!IsHelmLocal()) return 0f;
            if (IsWarpingOrImpulsing(PlayerCraft)) return 0f;
            return LocalElevation;
        }

        internal static void SetNetworkElevation(float elevation)
        {
            if (float.IsNaN(elevation) || float.IsInfinity(elevation)) return;
            NetworkElevation = Mathf.Clamp(elevation, -1f, 1f);
            NetworkElevationSeen = DateTime.UtcNow;
            if (float.IsNaN(_lastNetworkElevationLogged)
                || Mathf.Abs(elevation - _lastNetworkElevationLogged) > 0.01f)
            {
                _lastNetworkElevationLogged = elevation;
                WriteLog("network elevation received: " + elevation.ToString("F2"));
            }
        }

        // Was FixedUpdate on the old plugin object; the merged build
        // drives it from Tick instead (the 0.5 s cache inside
        // RefreshTurningModifier makes the cadence unobservable).
        internal static void FixedTick()
        {
            var craft = PlayerCraft;
            var rb = PlayerRb;
            if (craft == null || rb == null || !InMission())
            {
                return;
            }
            RefreshTurningModifier();
        }
    }

    // ---- The flight-model patch -------------------------------------------------
    // BatchFixedUpdate zeroes pitch and roll every FixedUpdate:
    //   eulerAngles.x = 0f; eulerAngles.z = 0f; Rigidbody.rotation = Quaternion.Euler(eulerAngles);
    // We capture the rotation before it runs and restore pitch/roll after,
    // then add roll torque about the forward axis. The method's yaw torque,
    // drag, velocity and elevation spring all still run untouched.
    // ---- The ship-interface control hook (v0.2.37, Bug: mid-mission
    // joiners) ----------------------------------------------------------
    // ConsoleShipInterface.ConsoleSerialize is where the game assigns
    // control of the ship: it sets IsControlledLocally = true and every
    // subsystem client's ControlledLocally = true on the client that
    // serializes the ship interface (see research
    // mp-csi-consoleserialize-src.txt; ConsoleDeserialize does the
    // false side on receivers). When the master leaves mid-mission, the
    // new owner starts serializing — this postfix runs at that exact
    // moment, before the next BatchFixedUpdate, so the new controlling
    // client picks up the room's F3D value with no window where its
    // engine postfix returns early on Enabled and the original snaps
    // the ship level. It never touches the serialization stream: it
    // only reads the room prop and maybe flips the local gate (the
    // change log lives in Flight3D.SyncEnabledFromRoomProp). A failed
    // read is silent here (ReadProp logs its own failure); the 1 Hz
    // in-mission sync in Update is the backstop either way.
    internal static class ShipInterfacePatches
    {
        internal static void ConsoleSerialize_Postfix()
        {
            try { Flight3D.SyncEnabledFromRoomProp("ship-interface serialize (controlling client)"); }
            catch (Exception e) { RollPatch.LogLine("3D MOVEMENT: ship-interface sync failed: " + e.Message); }
        }
    }

    // v0.2.208: PHASER KEYBIND — the stock hotkey routes through a hand
    // interaction (_firePhasersHotkeyInteraction) that is never assigned
    // (declared ConsoleTactical.cs:402, no assignment in the decompile),
    // so the keybind condition is always false and the key never fires.
    // This prefix calls FirePhasers() directly on the press edge,
    // bypassing the hand interaction entirely. The FIRE button path is
    // untouched. The cone gate still applies (FirePhasers ->
    // OnFirePhasers -> CanFire -> IsTargetInCone, which PhaserDLL
    // gates). Only when the local player is seated at this tactical
    // console (IsValidForHotKeyInput, the stock gate).
    internal static class TacKeybindPatches
    {
        private static bool _tacFireHotkeyPrev;
        private static bool _tacFireHotkeyLogged;

        internal static bool BatchLateUpdate_Prefix(ConsoleTactical __instance)
        {
            try
            {
                bool pressed = false;
                try { pressed = SVR.InputManager.GetAction(SVR.LONCAPHEAPA.Hotkey_FirePhasers); } catch { pressed = false; }
                if (pressed && !_tacFireHotkeyPrev)
                {
                    NovaPlayerInfo player = null;
                    bool valid = false;
                    try { valid = __instance.IsValidForHotKeyInput(out player); } catch { valid = false; }
                    if (valid)
                    {
                        try { __instance.FirePhasers(); } catch (Exception e) { RollPatch.LogLine("tactical keybind: FirePhasers failed (" + e.GetType().Name + ": " + e.Message + ")."); }
                        if (!_tacFireHotkeyLogged)
                        {
                            _tacFireHotkeyLogged = true;
                            RollPatch.LogLine("tactical keybind: phaser hotkey pressed - FirePhasers() called directly (stock hand-interaction path is null).");
                        }
                    }
                }
                _tacFireHotkeyPrev = pressed;
            }
            catch { }
            return true;
        }
    }

    internal static class EnginePatches
    {
        internal static bool BatchFixedUpdate_Prefix(SimpleEngineClient __instance)
        {
            long __prof = Prof.Start();
            try { return EnginePrefixRun(__instance); }
            finally { Prof.Stop("patch: engine prefix", __prof); }
        }

        private static bool EnginePrefixRun(SimpleEngineClient __instance)
        {
            RollPatch.CapturedValid = false;
            RollPatch.CapturedYaw = 0f;
            if (__instance == null || !RollPatch.IsPlayerEngine(__instance)) return true;
            var rb = RollPatch.PlayerRb ?? RollPatch.EngineRigidbody(__instance);
            if (rb == null) return true;
            // v0.2.166 (step 13): toggle OFF — the postfix returns
            // early on !Enabled, so the yaw / spring / forward-speed
            // reads below are never consumed; skip them (they ran
            // every tick even with the toggle off). CapturedValid
            // stays false, so the postfix returns at its first
            // gate, exactly as before.
            if (!Flight3D.Enabled) return true;
            // v0.2.166 (step 13): warp/impulse state, read once per
            // tick and shared with the postfix + the spring below.
            RollPatch.CapturedWarping = RollPatch.IsWarpingOrImpulsing(RollPatch.PlayerCraft);
            RollPatch.CapturedRotation = rb.rotation;
            RollPatch.CapturedValid = true;
            // v0.2.34: the engine's current yaw input, for the
            // local-space yaw correction in the postfix. Read here
            // (pre-clamp); BatchFixedUpdate only clamps it to -1..1,
            // which valid inputs already satisfy. ReadEngineYaw reads
            // the backing field <HFBPECIMBEJ>k__BackingField — v0.2.32's
            // Traverse.Property("yaw") threw every frame (obfuscated
            // metadata name) and silently zeroed the correction.
            RollPatch.CapturedYaw = RollPatch.ReadEngineYaw(__instance);
            if (!RollPatch.YawReadConfirmed && RollPatch.CapturedYaw != 0f)
            {
                RollPatch.YawReadConfirmed = true;
                RollPatch.LogLine("yaw input live: yaw=" + RollPatch.CapturedYaw.ToString("F2")
                    + " (backing field <HFBPECIMBEJ>); local-space yaw correction active.");
            }
            // v0.2.42: the patch owns the elevation spring (section 11).
            // The v0.2.38 wiring — prefix writes LocalElevation into
            // elevationChangeFactor, postfix keeps the spring's velocity
            // — jittered live: the game's spring reads velocity.y as its
            // state, polluted once velocity follows the nose. Now the
            // prefix idles the game's spring (factor forced 0; the
            // steering prefix already neutralizes Y, so the original
            // would write 0 when steering fires — this covers frames
            // where it doesn't) and integrates OUR spring into its own
            // state; the postfix applies it along local up. Only the
            // controlling client (!isKinematic): a remote helm's joystick
            // arrive via the networked elevation float (HelmStatePatches),
            // and a kinematic engine never runs the spring. Toggle OFF
            // never touches it (vanilla steering).
            if (Flight3D.Enabled && rb != null && !rb.isKinematic)
            {
                RollPatch.SetEngineElevationFactor(__instance, 0f);
                RollPatch.IntegrateElevSpring();
                RollPatch.IntegrateStrafeSpring();
            }
            // v0.2.36: the along-nose speed + the horizontal projection the
            // original is about to recompute, for the velocity-follows-nose
            // correction in the postfix. proj mirrors the original's formula
            // exactly: Sign(_forwardSpeed) * |Project(velocity, forward.y=0)|.
            // (Vector3.Project handles a near-zero forward — nose straight
            // up/down — by returning zero, so proj is 0 there, not NaN.)
            RollPatch.CapturedForwardValid = false;
            RollPatch.CapturedForwardSpeed = 0f;
            RollPatch.CapturedForwardProj = 0f;
            float sIn;
            if (RollPatch.TryReadForwardSpeed(__instance, out sIn))
            {
                Vector3 fh = rb.transform.forward;
                fh.y = 0f;
                RollPatch.CapturedForwardSpeed = sIn;
                RollPatch.CapturedForwardProj = Mathf.Sign(sIn) * Vector3.Project(rb.velocity, fh).magnitude;
                RollPatch.CapturedForwardValid = true;
            }
            return true;
        }

        internal static void BatchFixedUpdate_Postfix(SimpleEngineClient __instance)
        {
            long __prof = Prof.Start();
            try { EnginePostfixRun(__instance); }
            finally { Prof.Stop("patch: engine postfix", __prof); }
        }

        private static void EnginePostfixRun(SimpleEngineClient __instance)
        {
            if (__instance == null || !RollPatch.IsPlayerEngine(__instance)) return;
            if (!RollPatch.CapturedValid) return;
            // v0.2.28: toggle OFF skips BOTH the restore and the torque —
            // the restore alone would already change vanilla behaviour
            // (the game zeroes pitch/roll every FixedUpdate).
            if (!Flight3D.Enabled) return;
            var rb = RollPatch.PlayerRb ?? RollPatch.EngineRigidbody(__instance);
            if (rb == null) return;
            // Not controlled locally (remote ship / kinematic): the original
            // never touched the rotation, so there is nothing to restore and
            // torque would do nothing. isKinematic is set by the original
            // itself (isKinematic = !ControlledLocally).
            if (rb.isKinematic) return;
            // Warp / impulse: the original doesn't touch rotation here, and
            // it zeroes angular velocity, so neither restore nor torque.
            // v0.2.166 (step 13): the prefix already read the warp
            // state this tick — reuse it, no second Traverse chain.
            if (RollPatch.CapturedWarping) return;

            var captured = RollPatch.CapturedRotation.eulerAngles;
            var current = rb.rotation.eulerAngles;
            // Restore pitch and roll, keep whatever yaw the method applied.
            rb.rotation = Quaternion.Euler(captured.x, current.y, captured.z);

            // v0.2.32, FIXED v0.2.34: local-space yaw (Bug A). The game's
            // yaw torque is about world +Y (Rigidbody.AddTorque takes
            // world coordinates), so rolled 180 degrees the same
            // joystick input turned the ship the opposite way in ship
            // terms. This correction tilts the net yaw drive onto the
            // ship's local up: (localUp - worldUp) * yaw * _maxYawAcc.
            // Net = original world-Y term + correction = torque about
            // local up, same magnitude. At roll 0 the correction is
            // exactly the zero vector (vanilla bit-for-bit). Placed
            // here, before the roll block, so the roll==0 early return
            // below cannot skip it. v0.2.32's correction never fired in
            // practice: CapturedYaw was always 0 because the prefix read
            // Traverse.Property("yaw"), which cannot resolve (obfuscated
            // metadata name). v0.2.34 reads the backing field
            // <HFBPECIMBEJ>k__BackingField instead (see ReadEngineYaw),
            // so this line finally receives the real yaw input. Same
            // gates as roll (Flight3D.Enabled, player engine,
            // !isKinematic, !IsWarpingOrImpulsing - all checked above);
            // toggle OFF never reaches this line. Deliberately NOT an
            // input remap: a scalar remap at OnSteeringValueChanged /
            // SetYaw cannot tilt the torque axis, and it would corrupt
            // the networked _steering values and the helm steering
            // display. The correction touches no shared state (yaw is
            // only read).
            rb.AddTorque((rb.transform.up - Vector3.up) * RollPatch.CapturedYaw * RollPatch.MaxYawAcc * Mathf.Deg2Rad, ForceMode.Acceleration);

            // v0.2.36: velocity follows the nose (Cleo's plan: "throttle
            // moving forward moves the ship in that direction"). The
            // original just set velocity = horizontalForward * _forwardSpeed
            // + the elevation-spring vertical term, and — the trap — it
            // first recomputed _forwardSpeed from the HORIZONTAL projection
            // of the velocity, which shrinks by cos(pitch) every frame and
            // is 0 at 90 degrees pitch, so a pitched ship could never build
            // climb speed. Correction: sCorr = sIn + (sOut - proj) — the
            // throttle integration's own delta for this frame, applied to
            // the along-nose speed the prefix saved — then write it back
            // via set_forwardSpeed and set velocity = full 3D forward *
            // sCorr. At level flight proj == sIn, so sCorr == sOut and the
            // forward is the horizontal forward: vanilla bit-for-bit
            // except the spring vertical term, dropped deliberately — with
            // elevationChangeFactor 0 (toggle ON) the spring's job is to
            // damp vertical velocity to 0, which would fight every climb
            // and dive; dropping it makes velocity exactly nose * speed,
            // and at level flight velocity.y is 0, i.e. the ship holds its
            // elevation, which is what the spring was doing anyway. Reverse
            // throttle (sCorr < 0) moves backward along the nose. Placed
            // here, before the pitch/roll blocks, so no early return can
            // skip it. Same gates as the rest of the postfix; toggle OFF
            // never reaches this line. If the forwardSpeed read/write
            // failed (one-time WARNING in the helpers), the rewrite is
            // skipped and velocity stays vanilla horizontal.
            if (RollPatch.CapturedForwardValid)
            {
                float sOut;
                if (RollPatch.TryReadForwardSpeed(__instance, out sOut))
                {
                    float sCorr = RollPatch.CapturedForwardSpeed + (sOut - RollPatch.CapturedForwardProj);
                    if (RollPatch.TryWriteForwardSpeed(__instance, sCorr))
                    {
                        // v0.2.42: the patch-owned elevation spring
                        // (section 11), applied along LOCAL up. At level
                        // flight localUp == worldUp: the original spring
                        // exactly. Rolled/pitched the climb follows the
                        // ship's up. ElevSpringVy decays smoothly to 0
                        // when the joystick is centred (the original spring's
                        // release) — never a hard stop — and is 0 at
                        // level flight when idle, so the ship holds
                        // elevation like the spring did.
                        Vector3 newVel = rb.transform.forward * sCorr;
                        newVel += rb.transform.up * RollPatch.ElevSpringVy;
                        newVel += rb.transform.right * RollPatch.StrafeSpringVx;
                        rb.velocity = newVel;
                    }
                }
            }

            // v0.2.35: pitch (joystick Y). Torque about the ship's local
            // right axis, same accel family as roll: _maxYawAcc *
            // turningModifier * 1.2 (no game pitch accel exists to read).
            // Direction: positive rotation about +right moves the nose
            // DOWN (Rx(+t): forward (0,0,1) -> (0,-sin t, cos t)), so a
            // positive input (joystick up) needs torque about -right for
            // nose-up. Angular drag (applied by the original method to all
            // axes) caps the rate and settles it when the input stops, so
            // the nose holds where you point it — same as roll. Placed
            // before the roll early-return below so pitch is never skipped
            // when roll is 0. Same gates as roll (Flight3D.Enabled, player
            // engine, !isKinematic, !IsWarpingOrImpulsing — all checked
            // above); toggle OFF never reaches this line. v0.2.35 is
            // orientation-only: velocity stays horizontal (the original
            // zeroes forward.y) until v0.2.36.
            float pitch = RollPatch.EffectivePitch();
            // The ship's own AI at the helm flies in 3D too (AiHelm3D).
            float aiPitch, aiRoll;
            bool aiHelm = AiHelm3D.Steer(rb, out aiPitch, out aiRoll);
            if (aiHelm) pitch = aiPitch;
            if (pitch != 0f)
            {
                Vector3 right = rb.transform.right;
                float pitchAccel = RollPatch.MaxYawAcc * RollPatch.TurningMod * RollPatch.PitchPowerMultiplier * Mathf.Deg2Rad;
                rb.AddTorque(-right * pitch * pitchAccel, ForceMode.Acceleration);
            }

            float roll = RollPatch.EffectiveRoll();
            if (aiHelm) roll = aiRoll;
            if (roll == 0f) return;
            // Same torque shape as yaw: acceleration in deg/s^2, converted to
            // rad/s^2, about the ship's forward axis. v0.1.2: the acceleration
            // tracks engine power — _maxYawAcc * turningModifier * 1.2.
            // Angular drag (applied by the original method to all axes) caps
            // the rate and settles it when the input stops, so the roll angle holds.
            Vector3 forward = rb.transform.forward;
            float accel = RollPatch.MaxYawAcc * RollPatch.TurningMod * RollPatch.RollPowerMultiplier * Mathf.Deg2Rad;
            rb.AddTorque(forward * roll * accel, ForceMode.Acceleration);
        }
    }

    // ---- The viewscreen targeting-bracket patch (v0.2.33, Bug B) --------
    // UI.ViewscreenTargetingDisplay.BatchLateUpdate positions each live
    // target marker 5 units from the targeting camera and orients it with
    // Quaternion.LookRotation(dir, Vector3.up) — world up, every frame.
    // On the non-TOS bridge the viewscreen camera rolls with the ship
    // (ConsoleCaptain.SetViewScreen copies the ship body's rotation onto
    // the camera rig), so the bracket and its child distance text
    // ("19.7 km", a world-space TextMeshPro under the bracket) stayed
    // world-aligned while the starfield rolled. This postfix re-sets each
    // live marker's rotation with the TARGETING CAMERA's up as the hint,
    // so bracket + text rotate with the camera's frame (the ship's local
    // Y where the camera rolls) and stay upright relative to the ship.
    // On the TOS bridge the camera is world-up stabilized, so camera up
    // == world up and this is a no-op there. The text's own 90-degree
    // prefab-local rotation composes with the parent rotation and is
    // untouched; its offset from the reticle is a fixed prefab-local
    // offset, also untouched. Gate: Flight3D.Enabled — OFF leaves the
    // original world-up rotation exactly as the game set it. The
    // original runs first (position, range text, active state all still
    // its work); this only re-orients, still inside LateUpdate, so
    // before the frame renders. Markers are local UI (one per console);
    // no network traffic. TacticalZoom sets TargetingCamera null and the
    // original already hid the markers — a null camera here just skips.
    // Private fields are the obfuscated metadata names from the
    // decompiles (research b3-vtd-type-all.txt): _targetingCamera =
    // EBLCALHBAJN, _markersByConsole = IDOOKIHDDHP, TargetMarker.Marker
    // = the TargetingBracket (its Transform is its own transform —
    // TargetingBracket.Awake caches base.transform).
    internal static class ViewscreenTargetingPatches
    {
        private static FieldInfo _targetingCameraField;
        private static FieldInfo _markersByConsoleField;
        private static bool _fieldsResolved;
        private static bool _patchWarned;
        // v0.2.166 (step 14): the Marker Component per bracket
        // holder, cached — the old code ran Traverse.Create +
        // Field("Marker") for every marker every LateUpdate.
        // A small list with a linear ReferenceEquals scan (no
        // GetHashCode/Equals assumptions on game types — the same
        // rule the grid's GridTargetIndex follows; the count is
        // one bracket per live target per console, so the scan is
        // trivial). A destroyed bracket compares == null and
        // re-resolves; stale holders (target left) sit until the
        // 32-entry cap clears the list. RollPatch.cs has no
        // System.Collections.Generic using, so the type is fully
        // qualified.
        private class ViewscreenMarkerEntry { public object holder; public Component bracket; }
        private static System.Collections.Generic.List<ViewscreenMarkerEntry> _viewscreenMarkers = new System.Collections.Generic.List<ViewscreenMarkerEntry>();

        internal static void BatchLateUpdate_Postfix(UI.ViewscreenTargetingDisplay __instance)
        {
            long __prof = Prof.Start();
            try { ViewscreenPostfixRun(__instance); }
            finally { Prof.Stop("patch: viewscreen brackets", __prof); }
        }

        private static void ViewscreenPostfixRun(UI.ViewscreenTargetingDisplay __instance)
        {
            if (__instance == null) return;
            if (!Flight3D.Enabled) { HideEscapeVectorCircle(); return; }
            try
            {
                if (!_fieldsResolved)
                {
                    _fieldsResolved = true;
                    var t = typeof(UI.ViewscreenTargetingDisplay);
                    _targetingCameraField = AccessTools.Field(t, "EBLCALHBAJN");
                    _markersByConsoleField = AccessTools.Field(t, "IDOOKIHDDHP");
                    if (_targetingCameraField == null || _markersByConsoleField == null)
                    {
                        RollPatch.LogLine("WARNING: ViewscreenTargetingDisplay fields not found (camera="
                            + (_targetingCameraField != null) + ", markers=" + (_markersByConsoleField != null)
                            + "); viewscreen target text will stay world-up.");
                    }
                }
                if (_targetingCameraField == null || _markersByConsoleField == null) return;
                var camera = _targetingCameraField.GetValue(__instance) as Camera;
                // v0.2.200: a null-camera instance (TacticalZoom) must
                // NOT hide the circle. The postfix runs for every
                // ViewscreenTargetingDisplay instance, and the null-camera
                // one hid our GOs every frame right after the main bridge
                // display showed them — that is why the 199 circle (built,
                // log-proven at 00:30:57) never stayed visible. Only an
                // instance with a real camera drives the show/hide.
                if (camera == null) return; // TacticalZoom: markers already hidden by the original.
                UpdateEscapeVectorCircle(camera);
                var markers = _markersByConsoleField.GetValue(__instance) as System.Collections.IDictionary;
                if (markers == null) return;
                Vector3 camPos = camera.transform.position;
                Vector3 camUp = camera.transform.up;
                foreach (System.Collections.DictionaryEntry entry in markers)
                {
                    if (entry.Value == null) continue;
                    Component bracket = null;
                    ViewscreenMarkerEntry found = null;
                    for (int mi = 0; mi < _viewscreenMarkers.Count; mi++)
                    {
                        if (object.ReferenceEquals(_viewscreenMarkers[mi].holder, entry.Value)) { found = _viewscreenMarkers[mi]; break; }
                    }
                    if (found != null) bracket = found.bracket;
                    if (bracket == null)
                    {
                        bracket = Traverse.Create(entry.Value).Field("Marker").GetValue() as Component;
                        if (found != null) found.bracket = bracket;
                        else _viewscreenMarkers.Add(new ViewscreenMarkerEntry { holder = entry.Value, bracket = bracket });
                    }
                    if (bracket == null) continue;
                    // v0.2.206: the game own viewscreen marker
                    // layer, so our circle renders wherever
                    // the game markers render.
                    if (_viewscreenMarkerLayer < 0) { try { _viewscreenMarkerLayer = bracket.gameObject.layer; } catch { } }
                    Transform markerTransform = bracket.transform;
                    if (markerTransform == null || !bracket.gameObject.activeSelf) continue;
                    Vector3 dir = (markerTransform.position - camPos).normalized;
                    if (dir.sqrMagnitude < 0.1f) continue; // same guard as the original
                    Vector3 up = camUp;
                    // Degenerate LookRotation (target near-parallel to the
                    // up hint): fall back to world up, same edge case as
                    // the original; if that is parallel too, leave the
                    // original rotation alone.
                    if (Mathf.Abs(Vector3.Dot(dir, up)) > 0.999f)
                    {
                        up = Vector3.up;
                        if (Mathf.Abs(Vector3.Dot(dir, up)) > 0.999f) continue;
                    }
                    markerTransform.rotation = Quaternion.LookRotation(dir, up);
                }
                // v0.2.166 (step 14): bound the cache — stale holders
                // for targets that left clear in one go; the next
                // frame re-resolves the handful of live ones.
                if (_viewscreenMarkers.Count > 32) _viewscreenMarkers.Clear();
            }
            catch (Exception e)
            {
                if (!_patchWarned)
                {
                    _patchWarned = true;
                    RollPatch.LogLine("WARNING: viewscreen bracket rotation failed (" + e.Message + "); brackets stay world-up.");
                }
            }
        }

        // v0.2.197 (3D escape vector): RollPatch-owned ring quad on the
        // viewscreen at the escape direction (camera + dir * 5, the
        // same 5-unit distance as the game's markers), cyan normally,
        // green when the forward is inside the 20-degree cone.
        private static GameObject _escCircleGo = null;
        private static Material _escCircleMat = null;
        private static bool _escCircleLastGreen = false;
        private static bool _escCircleWarned = false;
        // v0.2.207: the viewscreen circle is the 3D torus
        // (escape-vector.obj), loaded as its own mesh copy so the
        // map ring fresnel (per-vertex alpha on the shared mesh)
        // cannot dim it.
        private static Mesh _escCircleMesh = null;
        private static float _escCircleDiamM = 0f;
        private static bool _escCircleMeshFailed = false;
        private static bool _escCircleObjWarned = false;
        private static float _escCircleRetryAt = 0f;
        // v0.2.231 (item 3): the bridge escape-vector arrow is
        // REMOVED (Cleo, 28 Nov ~23:24 EST: fine without it).
        // Everything arrow-only in this class goes with it: the
        // prop GO + mesh + anchor + spin state, the loader, the
        // show/hide + anchor + update methods, and the diag that
        // only the arrow called. The escape-vector CIRCLE (torus
        // on the viewscreen glass) and the map RING + green LINE
        // are untouched.
        // v0.2.200: show/hide transition logging (state-change only)
        // for the escape-vector circle.
        private static bool _escCircleShown = false;
        // v0.2.206: window-glass bounds + marker layer + diagnostics.
        // The viewscreen camera renders to a RenderTexture displayed
        // on the bridge window mesh; the mesh UV range is the part of
        // the texture actually on the glass. Measured once at runtime
        // from the mesh itself, never guessed.
        private static float _escWinUMin = 0f;
        private static float _escWinUMax = 1f;
        private static float _escWinVMin = 0f;
        private static float _escWinVMax = 1f;
        private static bool _escWinMeasured = false;
        private static float _escWinLastTry = -10f;
        private static int _escWinTries = 0;
        private static string _escLastMode = "impulse";
        private static int _viewscreenMarkerLayer = -1;

        // v0.2.207: RollPatchData path for a viewscreen .obj, and the
        // circle mesh loader (torus). Uses the shared
        // SphereMap.TryLoadObjMesh parser. A missing file is
        // retried every 60 s so a late copy lands; a bad file fails
        // once and stays failed.
        private static string EscObjPath(string fileName)
        {
            try
            {
                string pluginPath = BepInEx.Paths.PluginPath;
                if (!string.IsNullOrEmpty(pluginPath)) return Path.Combine(Path.Combine(pluginPath, "RollPatchData"), fileName);
            }
            catch { }
            return null;
        }

        private static bool TryLoadEscapeCircleMesh()
        {
            if (_escCircleMesh != null) return true;
            if (_escCircleMeshFailed) return false;
            try { if (Time.realtimeSinceStartup < _escCircleRetryAt) return false; } catch { }
            string path = EscObjPath(SphereMap.EscapeRingObjFileName);
            if (path == null || !File.Exists(path))
            {
                if (!_escCircleObjWarned)
                {
                    _escCircleObjWarned = true;
                    RollPatch.LogLine("viewscreen: escape-vector circle model " + SphereMap.EscapeRingObjFileName + " NOT FOUND (" + (path ?? "?") + "); viewscreen circle hidden until it lands in RollPatchData.");
                }
                try { _escCircleRetryAt = Time.realtimeSinceStartup + 60f; } catch { }
                return false;
            }
            Mesh m;
            float d;
            string[] names;
            if (!SphereMap.TryLoadObjMesh(path, "viewscreen: escape-vector circle model", out m, out d, out names))
            {
                _escCircleMeshFailed = true;
                return false;
            }
            _escCircleMesh = m;
            _escCircleDiamM = d;
            return true;
        }

        private static void HideEscapeVectorCircle()
        {
            try
            {
                if (_escCircleGo != null && _escCircleGo.activeSelf)
                {
                    _escCircleGo.SetActive(false);
                    if (_escCircleShown) { _escCircleShown = false; RollPatch.LogLine("viewscreen: escape-vector circle hidden (mode=" + _escLastMode + ")."); }
                }
            }
            catch { }
        }

        private static void UpdateEscapeVectorCircle(Camera camera)
        {
            try
            {
                if (camera == null) { HideEscapeVectorCircle(); return; }
                Vector3 dir; bool aligned; bool isWarp;
                if (!EscapeVector.TryGetDirection(out dir, out aligned, out isWarp)) { HideEscapeVectorCircle(); return; }
                Vector3 camFwd = camera.transform.forward;
                if (Vector3.Dot(dir, camFwd) <= 0f) { HideEscapeVectorCircle(); return; } // behind the camera: nothing to aim at
                Vector3 camUp = camera.transform.up;
                if (Mathf.Abs(Vector3.Dot(dir, camUp)) > 0.999f)
                {
                    camUp = Vector3.up;
                    if (Mathf.Abs(Vector3.Dot(dir, camUp)) > 0.999f) { HideEscapeVectorCircle(); return; }
                }
                // v0.2.206: the circle only shows when the
                // direction projects onto the window glass
                // itself (measured UV bounds, not the full
                // viewport). Off the glass the circle hides.
                Vector3 circleVp = camera.WorldToViewportPoint(camera.transform.position + dir * EscapeVector.ViewscreenCircleDistM);
                float cUMin, cUMax, cVMin, cVMax;
                WindowBoundsFor(camera, out cUMin, out cUMax, out cVMin, out cVMax);
                if (circleVp.z <= 0f || circleVp.x < cUMin || circleVp.x > cUMax || circleVp.y < cVMin || circleVp.y > cVMax) { HideEscapeVectorCircle(); return; }
                if (_escCircleGo == null)
                {
                    // v0.2.207: the viewscreen circle is the 3D torus
                    // (escape-vector.obj), not the flat quad. Own mesh
                    // copy, so the map ring fresnel cannot dim it.
                    if (!TryLoadEscapeCircleMesh()) return;
                    Shader sh = null;
                    try { sh = Shader.Find("Sprites/Default"); } catch { sh = null; }
                    if (sh == null) { try { sh = Shader.Find("Unlit/Transparent"); } catch { sh = null; } }
                    if (sh == null)
                    {
                        if (!_escCircleWarned) { _escCircleWarned = true; RollPatch.LogLine("WARNING: escape-vector circle: no shader (Sprites/Default, Unlit/Transparent); circle will not show."); }
                        return;
                    }
                    GameObject go = new GameObject("Flight3D_EscapeCircle");
                    go.hideFlags = HideFlags.DontSave;
                    go.SetActive(false);
                    MeshFilter mf = go.AddComponent<MeshFilter>();
                    MeshRenderer mr = go.AddComponent<MeshRenderer>();
                    try { mf.sharedMesh = _escCircleMesh; } catch { }
                    Material m = new Material(sh);
                    m.name = "Flight3D_EscapeCircle_Mat";
                    m.hideFlags = HideFlags.DontSave;
                    try { m.renderQueue = 3000; } catch { }
                    try { if (m.HasProperty("_Color")) m.SetColor("_Color", aligned ? EscapeVector.Green : EscapeVector.Cyan); } catch { }
                    try { mr.material = m; } catch { }
                    _escCircleMat = m;
                    _escCircleGo = go;
                    try { go.layer = EscapeVectorLayer(camera); } catch { }
                }
                if (aligned != _escCircleLastGreen)
                {
                    _escCircleLastGreen = aligned;
                    try { if (_escCircleMat != null && _escCircleMat.HasProperty("_Color")) _escCircleMat.SetColor("_Color", aligned ? EscapeVector.Green : EscapeVector.Cyan); } catch { }
                }
                try
                {
                    if (!_escCircleGo.activeSelf) _escCircleGo.SetActive(true);
                    if (!_escCircleShown)
                    {
                        _escCircleShown = true;
                        string camName = "unknown";
                        try { camName = camera.name; } catch { camName = "unknown"; }
                        RollPatch.LogLine("viewscreen: escape-vector circle SHOWN (aligned=" + aligned + ", mode=" + EscMode(isWarp) + ", camera='" + camName + "').");
                    }
                    _escCircleGo.transform.position = camera.transform.position + dir * EscapeVector.ViewscreenCircleDistM;
                    // v0.2.207: the torus axis is local Y, so tip it
                    // 90 degrees to face along dir (flat against the
                    // window); the ring is symmetric about its axis.
                    _escCircleGo.transform.rotation = Quaternion.LookRotation(dir, camUp) * Quaternion.Euler(90f, 0f, 0f);
                    float cScale = (_escCircleDiamM > 0f) ? (EscapeVector.ViewscreenCircleSizeM / _escCircleDiamM) : 0.25f;
                    _escCircleGo.transform.localScale = new Vector3(cScale, cScale, cScale);
                }
                catch { }
            }
            catch { /* never throw out of LateUpdate */ }
        }

        private static string EscMode(bool isWarp) { return isWarp ? "warp" : "impulse"; }

        private static int EscapeVectorLayer(Camera camera)
        {
            try
            {
                if (_viewscreenMarkerLayer >= 0) return _viewscreenMarkerLayer;
                if (camera != null)
                {
                    int mask = camera.cullingMask;
                    for (int i = 0; i < 32; i++) { if ((mask & (1 << i)) != 0) return i; }
                }
            }
            catch { }
            return 0;
        }

        private static bool MeasureWindowUVBounds(Camera camera)
        {
            if (_escWinMeasured) return true;
            try
            {
                if (Time.time - _escWinLastTry < 1f) return false;
                _escWinLastTry = Time.time;
                _escWinTries++;
                if (camera == null) return false;
                RenderTexture rt = camera.targetTexture;
                if (rt == null) return false;
                Renderer[] renderers = UnityEngine.Object.FindObjectsOfType<Renderer>();
                if (renderers == null || renderers.Length == 0) return false;
                float uMin = float.MaxValue, uMax = float.MinValue;
                float vMin = float.MaxValue, vMax = float.MinValue;
                int found = 0;
                string foundNames = "";
                for (int i = 0; i < renderers.Length; i++)
                {
                    Renderer r = renderers[i];
                    if (r == null) continue;
                    Material m = null;
                    try { m = r.sharedMaterial; } catch { m = null; }
                    if (m == null) continue;
                    Texture tex = null;
                    try { tex = m.mainTexture; } catch { tex = null; }
                    if (!object.ReferenceEquals(tex, rt)) continue;
                    MeshFilter mf = null;
                    try { mf = r.GetComponent<MeshFilter>(); } catch { mf = null; }
                    if (mf == null) continue;
                    Mesh mesh = null;
                    try { mesh = mf.sharedMesh; } catch { mesh = null; }
                    if (mesh == null) continue;
                    Vector2[] uvs = null;
                    try { uvs = mesh.uv; } catch { uvs = null; }
                    if (uvs == null || uvs.Length == 0) continue;
                    found++;
                    if (found <= 3) { try { foundNames += r.gameObject.name + ";"; } catch { } }
                    for (int j = 0; j < uvs.Length; j++)
                    {
                        if (uvs[j].x < uMin) uMin = uvs[j].x;
                        if (uvs[j].x > uMax) uMax = uvs[j].x;
                        if (uvs[j].y < vMin) vMin = uvs[j].y;
                        if (uvs[j].y > vMax) vMax = uvs[j].y;
                    }
                }
                if (found == 0)
                {
                    if (_escWinTries >= 10)
                    {
                        _escWinMeasured = true;
                        RollPatch.LogLine("viewscreen: window mesh NOT FOUND after 10 tries; using full viewport [0,1] for the ring clamp.");
                    }
                    return false;
                }
                if (uMin < 0f) uMin = 0f;
                if (vMin < 0f) vMin = 0f;
                if (uMax > 1f) uMax = 1f;
                if (vMax > 1f) vMax = 1f;
                if (uMax <= uMin || vMax <= vMin) return false;
                _escWinUMin = uMin; _escWinUMax = uMax;
                _escWinVMin = vMin; _escWinVMax = vMax;
                _escWinMeasured = true;
                RollPatch.LogLine("viewscreen: window UV bounds u=[" + uMin.ToString("F2") + "," + uMax.ToString("F2") + "] v=[" + vMin.ToString("F2") + "," + vMax.ToString("F2") + "] from " + found + " mesh(es) (" + foundNames + ").");
                // This function only measures the UV bounds
                // for the circle's ring clamp.
                return true;
            }
            catch { return false; }
        }

        private static void WindowBoundsFor(Camera camera, out float uMin, out float uMax, out float vMin, out float vMax)
        {
            uMin = 0f; uMax = 1f; vMin = 0f; vMax = 1f;
            try
            {
                if (_escWinMeasured) { uMin = _escWinUMin; uMax = _escWinUMax; vMin = _escWinVMin; vMax = _escWinVMax; return; }
                if (MeasureWindowUVBounds(camera)) { uMin = _escWinUMin; uMax = _escWinUMax; vMin = _escWinVMin; vMax = _escWinVMax; }
            }
            catch { }
        }

    }

    // ---- The 3D escape vector (v0.2.197) -----------------------------------
    // The warp/impulse destination is a 3D point you align to. The cone
    // is 20 degrees (dot >= 0.94, the game's own threshold, never
    // changed) and it works no matter the axes, so long as the ship's
    // forward is inside the cone of the target direction. TryGetDirection
    // is the single source of truth for both UI circles (viewscreen +
    // 3D map): impulse when a course is plotted, else warp when a warp
    // destination is set. The ring textures are generated in code
    // (white ring tinted cyan/green at bake time, so no shader needs
    // a _Color tint path). All reads are try/catch-guarded; a failure
    // means "no escape vector", never a crash, never a throw.
    internal static class EscapeVector
    {
        internal const float AlignDot = 0.94f; // 20-degree cone, the game's threshold
        internal static readonly Color Cyan = new Color(0.33f, 0.78f, 0.86f, 1f); // #54C7DB template cyan
        internal static readonly Color Green = new Color(0.15f, 0.85f, 0.35f, 1f);
        internal const float ViewscreenCircleDistM = 5f; // same 5 units as the game's viewscreen markers
        internal const float ViewscreenCircleSizeM = 0.5f;

        // v0.2.213: the impulse-direction object (POLCIGDAIKK),
        // resolved the way the game does it. Cached per craft.
        private static object _impulseDirObj = null;
        private static object _impulseDirCraft = null;
        private static string _impulseDiag = "";
        private static object _warpIface = null;
        private static object _warpHelm = null;
        private static MethodInfo _warpDirMethod = null;
        private static bool _warpDirResolved = false;
        private static bool _warpWarned = false;

        // v0.2.223: the impulse-direction properties (plotted /
        // destination / direction) were re-resolved with
        // Traverse.Create on every frame (twice - helm and
        // tactical markers). The members are resolved once per
        // runtime type and cached, the same type-checked pattern
        // as the 222 roll-gate facade (ReadFacadeProp); a failed
        // resolve falls back to the Traverse read, so a miss
        // costs nothing and can never break the vector.
        private static Type _impulsePlottedType;
        private static PropertyInfo _impulsePlottedProp;
        private static Type _impulseDestType;
        private static PropertyInfo _impulseDestProp;
        private static Type _impulseDirType;
        private static PropertyInfo _impulseDirProp;
        private static Type _impulseStateType;
        private static PropertyInfo _impulseStateProp;

        // v0.2.233: run-done latch. The game never clears the impulse
        // destination (BGDPHLDEPLI is only nulled in Destroy), so after
        // a run the stale destination would keep the vector up forever.
        // _impulseDone latches when a run ends; _impulseDoneDest is the
        // destination that run belonged to; _impulseSawRun is true while
        // a run is in progress. Cleared by a new destination reference
        // or a newly plotted course (see TryImpulseDirection).
        private static bool _impulseDone = false;
        private static object _impulseDoneDest = null;
        private static bool _impulseSawRun = false;

        private static object ReadImpulseProp(object impulse, string name, ref Type typeCache, ref PropertyInfo propCache)
        {
            try
            {
                Type t = impulse.GetType();
                if (propCache == null || typeCache != t)
                {
                    typeCache = t;
                    propCache = AccessTools.Property(t, name);
                }
                if (propCache != null) return propCache.GetValue(impulse, null);
            }
            catch { }
            try { return Traverse.Create(impulse).Property(name).GetValue(); }
            catch { return null; }
        }

        // v0.2.233: read the impulse state machine (KANLFOJDHPL,
        // POLCIGDAIKK.DPANMALGKFB: Turning 0, Accelerating 1, Flying 2,
        // Decelerating 3, Cooldown 4, Deactivated 5). -1 when unreadable
        // (fail-open: the latch never fires on an unreadable state).
        // Same cached pattern as ReadImpulseProp.
        private static int ReadImpulseState(object impulse)
        {
            try
            {
                object v = ReadImpulseProp(impulse, "KANLFOJDHPL", ref _impulseStateType, ref _impulseStateProp);
                if (v == null) return -1;
                return Convert.ToInt32(v);
            }
            catch { return -1; }
        }

        internal static bool TryGetDirection(out Vector3 dir, out bool aligned, out bool isWarp)
        {
            dir = Vector3.zero; aligned = false; isWarp = false;
            try
            {
                if (!Flight3D.Enabled) return false;
                Vector3 d;
                if (TryImpulseDirection(out d)) { isWarp = false; }
                else if (TryWarpDirection(out d)) { isWarp = true; }
                else return false;
                dir = d;
                var craft = RollPatch.PlayerCraft;
                if (craft == null) return false;
                Vector3 fwd = craft.transform.forward;
                aligned = Vector3.Dot(dir, fwd) >= AlignDot;
                return true;
            }
            catch { dir = Vector3.zero; aligned = false; isWarp = false; return false; }
        }

        // v0.2.213: resolve the POLCIGDAIKK (the impulse-direction
        // object) the way the game itself does it:
        // craft.GCOAODPDBEI.POLCIGDAIKK. GCOAODPDBEI is a DPPNABLKMFE
        // on BaseSpacecraft (the craft IS one, via PlayerSpacecraft);
        // ConsoleHelm reads DADHBNBICAJ.GCOAODPDBEI.POLCIGDAIKK.
        // The old path (engine.ICIOFECOJKP.ImpulseManager) is DEAD:
        // "ImpulseManager" appears NOWHERE in the decompile, and
        // neither do IsOperating / IsWarping as engine-facade
        // members, so the old resolver always returned null and
        // impulse NEVER showed the vector (every escape-vector line
        // in the live log is mode=warp). The old path is kept as a
        // fallback only, in case some engine facade does carry it.
        private static object ResolveImpulseDirection()
        {
            try
            {
                var craft = RollPatch.PlayerCraft;
                if (craft == null) { _impulseDirObj = null; _impulseDirCraft = null; return null; }
                if (_impulseDirObj != null && object.ReferenceEquals(craft, _impulseDirCraft)) return _impulseDirObj;
                _impulseDirCraft = craft;
                _impulseDirObj = null;
                object engines = TryGet(craft, "GCOAODPDBEI");
                if (engines != null)
                {
                    _impulseDirObj = TryGet(engines, "POLCIGDAIKK");
                    if (_impulseDirObj != null) return _impulseDirObj;
                }
                var engine = RollPatch.PlayerEngine;
                if (engine != null)
                {
                    try
                    {
                        var facade = Traverse.Create(engine).Property("ICIOFECOJKP").GetValue();
                        if (facade != null)
                            _impulseDirObj = Traverse.Create(facade).Property("ImpulseManager").GetValue();
                    }
                    catch { }
                }
                return _impulseDirObj;
            }
            catch { _impulseDirObj = null; _impulseDirCraft = null; return null; }
        }

        // v0.2.214: is an impulse course plotted (the roll gate).
        // The plotted flag PBBNLCBNGHH flips when helm plots the
        // course (JFPHDEFGDBC) and is the game's own "on an impulse
        // run" signal: destination selected but not plotted is
        // line-up (roll to align), plotted is the run (no roll).
        // Resolved the same way as the impulse direction
        // (craft.GCOAODPDBEI.POLCIGDAIKK, the 213 path); the old
        // engine.ICIOFECOJKP.ImpulseManager path is DEAD
        // (ImpulseManager appears nowhere in the decompile) and is
        // kept only as a fallback inside the resolver.
        internal static bool IsImpulsePlotted()
        {
            try
            {
                var impulse = ResolveImpulseDirection();
                if (impulse == null) return false;
                object plotted = ReadImpulseProp(impulse, "PBBNLCBNGHH", ref _impulsePlottedType, ref _impulsePlottedProp);
                return plotted is bool p && p;
            }
            catch { return false; }
        }

        // v0.2.213: change-only diagnostic for the impulse resolve,
        // so the flight log proves whether impulse now shows the
        // vector and, if not, which step fails (resolve / dest /
        // direction). TryGetDirection logs mode=impulse when the
        // vector shows, the same as warp.
        private static void ImpulseDiag(string state)
        {
            if (state == _impulseDiag) return;
            _impulseDiag = state;
            RollPatch.LogLine("escape-vector: impulse " + state + " (resolve = craft.GCOAODPDBEI.POLCIGDAIKK; dest = MCNGOGECDLC, dir = JAODCJIHCMJ).");
        }

        private static bool TryImpulseDirection(out Vector3 dir)
        {
            dir = Vector3.zero;
            try
            {
                var impulse = ResolveImpulseDirection();
                if (impulse == null) { ImpulseDiag("resolve=null"); return false; }
                // v0.2.210: the escape vector shows while helm is
                // SETTING UP impulse, not only after the course is
                // plotted. The
                // destination object (MCNGOGECDLC) is set the moment
                // helm selects a target (POLCIGDAIKK.JGCIAAIPFPP
                // resolves it from the selected body; the plotted flag
                // PBBNLCBNGHH only flips when the course is plotted,
                // in JFPHDEFGDBC), so the old gate hid the vector
                // during line-up. The true 3D direction to the
                // selected destination (JAODCJIHCMJ) is the same value
                // the FCEHMOCKECG postfix returns once plotted, and
                // it is valid whenever a destination is set, plotted
                // or not.
                var dest = ReadImpulseProp(impulse, "MCNGOGECDLC", ref _impulseDestType, ref _impulseDestProp);
                if (dest == null) { _impulseDone = false; _impulseDoneDest = null; _impulseSawRun = false; ImpulseDiag("dest=null"); return false; }
                // v0.2.233: run-done latch. The game clears the plotted
                // flag on arrival (Decelerating -> Cooldown, SendPlotIs-
                // Cleared) but never clears the destination, so without
                // this the stale destination keeps the vector up forever
                // after the run. A run ending latches done; a new
                // destination reference or a newly plotted course clears it.
                // Line-up (dest set, not plotted, Deactivated) and the
                // run itself still show the vector, as before.
                object plottedObj = ReadImpulseProp(impulse, "PBBNLCBNGHH", ref _impulsePlottedType, ref _impulsePlottedProp);
                bool plotted = plottedObj is bool pb && pb;
                int st = ReadImpulseState(impulse);
                bool running = st >= 0 && st <= 3;
                bool idle = st == 4 || st == 5;
                if (running) { _impulseSawRun = true; _impulseDone = false; }
                else if (idle && _impulseSawRun) { _impulseDone = true; _impulseDoneDest = dest; _impulseSawRun = false; }
                if (plotted) _impulseDone = false;
                if (_impulseDone && !object.ReferenceEquals(dest, _impulseDoneDest)) _impulseDone = false;
                if (_impulseDone) { ImpulseDiag("done"); return false; }
                object d = ReadImpulseProp(impulse, "JAODCJIHCMJ", ref _impulseDirType, ref _impulseDirProp);
                if (!(d is Vector3 v)) { ImpulseDiag("dir=not-vector3"); return false; }
                if (v.sqrMagnitude < 0.0001f) { ImpulseDiag("dir=zero"); return false; }
                if (float.IsNaN(v.x) || float.IsNaN(v.y) || float.IsNaN(v.z)) { ImpulseDiag("dir=nan"); return false; }
                ImpulseDiag("ok");
                dir = v.normalized;
                return true;
            }
            catch { ImpulseDiag("resolve=throw"); return false; }
        }

        private static bool TryWarpDirection(out Vector3 dir)
        {
            dir = Vector3.zero;
            try
            {
                var helm = Bridge.AGAFPEFMEGB;
                if (helm == null) return false;
                if (_warpIface == null || !object.ReferenceEquals(helm, _warpHelm))
                {
                    _warpHelm = helm;
                    _warpIface = null;
                    _warpDirMethod = null;
                    _warpDirResolved = false;
                    var t = Traverse.Create(helm);
                    var v = t.Field("BJLCFFKCFFN").GetValue();
                    if (v == null) v = t.Property("BJLCFFKCFFN").GetValue();
                    _warpIface = v;
                }
                if (_warpIface == null) return false;
                if (!_warpDirResolved)
                {
                    _warpDirResolved = true;
                    _warpDirMethod = AccessTools.Method(_warpIface.GetType(), "GetWarpDirection");
                    if (_warpDirMethod == null && !_warpWarned)
                    {
                        _warpWarned = true;
                        RollPatch.LogLine("WARNING: escape-vector: ConsoleHelmShipInterface.GetWarpDirection not found; warp circle will not show.");
                    }
                }
                if (_warpDirMethod == null) return false;
                object[] args = new object[] { Vector3.zero };
                bool ok = (bool)_warpDirMethod.Invoke(_warpIface, args);
                if (!ok)
                {
                    // v0.2.210: GetWarpDirection needs a warp
                    // destination the game counts as valid. Fall
                    // back to helm SELECTED warp target instead,
                    // so the vector shows as soon as helm picks one.
                    if (!TryWarpSelectionDirection(out dir)) return false;
                    return true;
                }
                Vector3 v2 = (Vector3)args[0];
                if (v2.sqrMagnitude < 0.0001f) return false;
                if (float.IsNaN(v2.x) || float.IsNaN(v2.y) || float.IsNaN(v2.z)) return false;
                dir = v2.normalized;
                return true;
            }
            catch { return false; }
        }

        // v0.2.210: the warp selection fallback. LLGKIKMABOJ is the
        // SystemRoot helm picked as the warp destination (set on
        // selection, before anything is engaged); its Position is
        // the destination in universe coordinates. The direction is
        // (dest - ship system position), the interface own
        // DPOGIGJPLBD math. Any unreadable step means "no warp
        // target", never a throw.
        private static bool TryWarpSelectionDirection(out Vector3 dir)
        {
            dir = Vector3.zero;
            try
            {
                if (_warpIface == null) return false;
                object sel = TryGet(_warpIface, "LLGKIKMABOJ");
                if (sel == null) return false;
                object destPos = TryGet(sel, "Position");
                if (!(destPos is Vector3 dp)) return false;
                object craft = TryGet(_warpIface, "craft");
                if (craft == null) return false;
                object sysBody = TryGet(craft, "ALPAOOKFIEE");
                if (sysBody == null) return false;
                object sys = TryGet(sysBody, "System");
                if (sys == null) return false;
                object sysPos = TryGet(sys, "Position");
                if (!(sysPos is Vector3 sp)) return false;
                Vector3 v = dp - sp;
                if (v.sqrMagnitude < 0.0001f) return false;
                if (float.IsNaN(v.x) || float.IsNaN(v.y) || float.IsNaN(v.z)) return false;
                dir = v.normalized;
                return true;
            }
            catch { return false; }
        }

        // v0.2.210: read a member by name, Property first, then
        // Field. Missing or unreadable returns null, never throws.
        private static object TryGet(object obj, string name)
        {
            if (obj == null) return null;
            try { object v = Traverse.Create(obj).Property(name).GetValue(); if (v != null) return v; } catch { }
            try { return Traverse.Create(obj).Field(name).GetValue(); } catch { return null; }
        }
    }

    // ---- The impulse-direction postfix (v0.2.197) ---------------------------
    // POLCIGDAIKK.FCEHMOCKECG is the flat yaw-only impulse direction,
    // but the ready gate (GetAmtFacingToTarget, IsPointingAwayFrom-
    // Destination, the tight 0.999 check) dots it with the ship's
    // forward in 3D. Returning the game's own normalized 3D direction
    // to the impulse landing point (JAODCJIHCMJ) when the toggle is ON
    // and a course is plotted makes the gate a true 3D 20-degree cone
    // and moves the viewscreen impulse marker to the true 3D direction.
    // Toggle OFF, no course plotted, or a degenerate direction: the
    // original flat value is untouched. Never throws.
    internal static class EscapeVectorPatches
    {
        internal static void ImpulseDirection_Postfix(object __instance, ref Vector3 __result)
        {
            if (!Flight3D.Enabled) return;
            try
            {
                if (__instance == null) return;
                var plotted = Traverse.Create(__instance).Property("PBBNLCBNGHH").GetValue();
                if (!(plotted is bool p) || !p) return;
                var d = Traverse.Create(__instance).Property("JAODCJIHCMJ").GetValue();
                if (!(d is Vector3 v)) return;
                if (v.sqrMagnitude < 0.0001f) return;
                if (float.IsNaN(v.x) || float.IsNaN(v.y) || float.IsNaN(v.z)) return;
                __result = v;
            }
            catch { /* never throw out of a game getter */ }
        }
    }

    // ---- The steering-input patch (v0.2.35, pitch) -------------------------
    // ConsoleHelm.OnSteeringValueChanged(Vector2) is the single choke
    // point every steering source funnels through: TOSSpaceViewControls
    // (joystick RightHandX/Y + steer/elevate hotkeys), ConsoleHelm.
    // BatchUpdate (keyboard hotkeys), the VR trackpad (Start wires
    // _steering.OnValueChanged to it) and UpdateSteeringFromButtons, AI
    // helm (USSAegisCrew), and the network mirror (DeserializeState sets
    // _steering.AxisValue, whose setter fires OnValueChanged — proven by
    // xref src of set_AxisValue, 18 Nov). The original maps x to yaw
    // (SetYaw((x - 0.5) * 2)) and y to elevationChangeFactor
    // ((y - 0.5) * 2). When Flight3D.Enabled, Y becomes pitch instead:
    // the prefix captures (y - 0.5) * 2 as LocalPitch and neutralizes y
    // to 0.5, so the original still runs SetYaw(x) untouched and writes
    // elevationChangeFactor = 0.
    // Capture is helm-gated (IsHelmLocal, the same rule as roll): only
    // the local player seated at helm produces pitch input. The
    // neutralize is deliberately NOT helm-gated: a remote helm's Y
    // arrives here too via the AxisValue event on the controlling
    // client, and neutralizing only local-helm calls would let remote Y
    // drive elevation on the controlling client while the networked
    // pitch float (HelmStatePatches) also drives pitch — a double
    // effect. AI helm is never the local helm player, so its Y is
    // neutralized but never captured: AI loses elevation while the
    // toggle is ON (interim; toggle OFF restores vanilla elevation).
    // Toggle OFF: the prefix returns immediately and the game is
    // vanilla — Y drives elevation again, no pitch is captured.
    // The prefix is silent by design (it fires every frame).
    // ---- The ship's own AI at the helm, in 3D (30 Nov 2026) ----------------
    // The game's AI helm (USSAegisCrew's helm tree) steers left / right
    // toward its destination and, separately, pushes the pad up / down to
    // reach an ordered height. With 3D MOVEMENT on, the pad's up / down is
    // discarded for everyone (SteeringPatches) and pitch is only read from
    // a human at the helm, so an AI helm flew flat: it could never climb
    // or dive to a target above or below it.
    // Here, while a crew bot holds the helm: the nose is pitched toward
    // the crew's destination marker (the same marker its left / right
    // steering uses), by at most MaxPitchDeg; with no destination order it
    // eases back to level; the roll is always eased back to level; and near
    // the top or bottom of the sector it will not pitch further out. Runs
    // where the ship is simulated (the engine postfix's own gates), which
    // is the host, where the crew AI runs. The yaw is the game's own.
    internal static class AiHelm3D
    {
        private const float MaxPitchDeg = 35f;
        private const float PitchFullInputAtDeg = 20f; // full pitch input at this much error
        private const float RateDamping = 0.1f;        // input taken off per deg/s of rotation
        private const double MinRangeUnits = 1.0;
        private static float _checkAt;
        private static bool _botAtHelm;
        private static float _logAt;
        private static bool _wasActive;
        private static bool _whoLogged;
        // Manoeuvres.
        private const float BankMaxDeg = 35f;
        private const float WeaveShare = 0.6f;            // of the sector's half height
        private const float WeavePeriodS = 40f;
        private const float WeavePitchPerHalfDeg = 60f;   // pitch asked per half-height of error
        private const float WeaveMaxPitchDeg = 20f;
        private static bool _weaving;
        private static float _weaveStart;

        private static bool BotAtHelm()
        {
            if (Time.unscaledTime < _checkAt) return _botAtHelm;
            _checkAt = Time.unscaledTime + 0.5f;
            bool bot = false;
            try
            {
                // A station the AI crews has no player of its own (its
                // console's Player is null; the first build asked for a
                // player marked AI and so never switched on), so: a helm
                // console, an AI crew, and no human at the helm.
                var helm = Bridge.AGAFPEFMEGB;
                var player = helm != null ? helm.FKKJLMLCKJI : null;
                bot = helm != null && Bridge.JGANGMLKAFG != null && (player == null || player.AOMGCCGDJJC);
                if (!_whoLogged || bot != _botAtHelm)
                {
                    _whoLogged = true;
                    RollPatch.LogLine("ai helm 3d: helm check - console " + (helm != null) + ", AI crew " + (Bridge.JGANGMLKAFG != null) + ", player at helm "
                        + (player == null ? "none" : (player.AOMGCCGDJJC ? "a bot" : "a human")) + " -> " + (bot ? "the AI flies in 3D" : "left alone") + ".");
                }
            }
            catch { bot = false; }
            _botAtHelm = bot;
            return bot;
        }

        // The crew's destination, as a direction from the ship (sim units), when it has a move order to one.
        private static bool Destination(out Vector3d to, out bool isShip)
        {
            to = Vector3d.zero;
            isShip = false;
            try
            {
                var orders = AI.CommandManager.JOMJCMPJGEK != null ? AI.CommandManager.JOMJCMPJGEK.AACGBEMCAGH : null;
                if (orders == null) return false;
                AI.OJADMPIBCFG mode;
                if (!orders.TryGetValue(AI.IAHDEGHOPAK.MoveMode, out mode) || mode == null || mode.moveMode != AI.LMHJLBGOFGM.NavMarker) return false;
                var crew = Bridge.JGANGMLKAFG;
                var bb = crew != null ? crew.NMJIEDJOOCJ : null;
                var marker = bb != null ? bb.NavMarker : null;
                var craft = RollPatch.PlayerCraft;
                if (marker == null || craft == null) return false;
                var there = marker.ALPAOOKFIEE;
                var here = craft.ALPAOOKFIEE;
                if (there == null || here == null || there.System != here.System) return false;
                to = there.Position - here.Position;
                try
                {
                    AI.OJADMPIBCFG dest;
                    if (orders.TryGetValue(AI.IAHDEGHOPAK.Destination, out dest) && dest != null && dest.targetable != null)
                        isShip = dest.targetable.AHMPFHDGMKJ as AI.AgentShip != null;
                }
                catch { isShip = false; }
                return true;
            }
            catch { return false; }
        }

        internal static bool Steer(Rigidbody rb, out float pitch, out float roll)
        {
            pitch = 0f; roll = 0f;
            try
            {
                if (rb == null || !BotAtHelm())
                {
                    if (_wasActive) { _wasActive = false; RollPatch.LogLine("ai helm 3d: off (a player has the helm, or nobody does)."); }
                    return false;
                }
                if (!_wasActive) { _wasActive = true; RollPatch.LogLine("ai helm 3d: on - a crew bot has the helm; it pitches toward its destination and keeps the ship level in roll."); }

                Vector3 fwd = rb.transform.forward, right = rb.transform.right;
                float nowPitchDeg = Mathf.Asin(Mathf.Clamp(fwd.y, -1f, 1f)) * Mathf.Rad2Deg;

                float wantDeg = 0f;
                Vector3d to;
                bool destIsShip;
                bool haveDest = Destination(out to, out destIsShip);
                if (haveDest)
                {
                    double flat = System.Math.Sqrt(to.x * to.x + to.z * to.z);
                    if (flat > MinRangeUnits || System.Math.Abs(to.y) > MinRangeUnits)
                        wantDeg = Mathf.Clamp((float)(System.Math.Atan2(to.y, flat) * 57.29578), -MaxPitchDeg, MaxPitchDeg);
                }
                float half, height;
                bool haveHeight = RollPatch.TryReadElevSector(out half, out height) && half > 0f && !float.IsNaN(height);
                // Manoeuvres (30 Nov 2026): heading for a SHIP, the helm
                // does not sit level at its target's height (most fights
                // are on one plane, so it flew flat): it weaves, climbing
                // and diving through WeaveShare of the sector's height
                // around the target's, one full swing every WeavePeriodS.
                string doing = haveDest ? "to destination" : "levelling";
                if (haveDest && destIsShip && haveHeight)
                {
                    if (!_weaving) { _weaving = true; _weaveStart = Time.time; }
                    float swing = Mathf.Sin((Time.time - _weaveStart) * 2f * Mathf.PI / WeavePeriodS);
                    float wantHeight = Mathf.Clamp(height + (float)to.y / Mathf.Max(1f, RollPatch.SimUnitsPerMetre()), -half, half) * (1f - WeaveShare) + swing * half * WeaveShare;
                    wantDeg = Mathf.Clamp((wantHeight - height) / half * WeavePitchPerHalfDeg, -WeaveMaxPitchDeg, WeaveMaxPitchDeg);
                    doing = "weaving (height " + height.ToString("F0") + " -> " + wantHeight.ToString("F0") + " of +/-" + half.ToString("F0") + ")";
                }
                else _weaving = false;
                // Not out of the top or bottom of the sector.
                if (haveHeight)
                {
                    if (height > half * 0.9f && wantDeg > 0f) wantDeg = 0f;
                    if (height < -half * 0.9f && wantDeg < 0f) wantDeg = 0f;
                    if (height > half && wantDeg >= 0f) wantDeg = -10f;
                    if (height < -half && wantDeg <= 0f) wantDeg = 10f;
                }

                Vector3 w = rb.angularVelocity * Mathf.Rad2Deg;         // deg/s, world
                float noseUpRate = -Vector3.Dot(w, right);              // + = nose rising
                float rollRate = Vector3.Dot(w, fwd);                   // + = right wing rising
                // Pitch input turns the nose toward the SHIP's up, which is
                // the world's down while it is rolled over: seen live (30
                // Nov), handed the helm upside down, full "nose up" drove
                // the nose from -8 to -40 degrees until the roll came back.
                // So the correction is scaled by how upright the ship is
                // (negative when inverted, nothing at 90 degrees of roll).
                float upright = rb.transform.up.y;
                pitch = Mathf.Clamp((wantDeg - nowPitchDeg) / PitchFullInputAtDeg * upright - noseUpRate * RateDamping, -1f, 1f);
                float rollDeg = Mathf.Asin(Mathf.Clamp(right.y, -1f, 1f)) * Mathf.Rad2Deg; // + = right wing up
                // Upside down: any roll input turns it back; take the short way.
                if (rb.transform.up.y < 0f) rollDeg = rollDeg >= 0f ? 180f - rollDeg : -180f - rollDeg;
                // Banks into its turns: the wing on the inside of the turn
                // goes down, by up to BankMaxDeg at full steering (yaw + =
                // turning right = right wing down = a negative roll angle).
                float wantRollDeg = -Mathf.Clamp(RollPatch.CapturedYaw, -1f, 1f) * BankMaxDeg;
                roll = Mathf.Clamp((wantRollDeg - rollDeg) / PitchFullInputAtDeg - rollRate * RateDamping, -1f, 1f);
                if (Mathf.Abs(pitch) < 0.02f) pitch = 0f;
                if (Mathf.Abs(roll) < 0.02f) roll = 0f;

                if (Time.unscaledTime >= _logAt)
                {
                    _logAt = Time.unscaledTime + 5f;
                    RollPatch.LogLine("ai helm 3d: " + doing + ", steering " + RollPatch.CapturedYaw.ToString("F2") + " bank want " + wantRollDeg.ToString("F0") + ", pitch now " + nowPitchDeg.ToString("F0") + " want " + wantDeg.ToString("F0")
                        + " input " + pitch.ToString("F2") + "; roll now " + rollDeg.ToString("F0") + " input " + roll.ToString("F2") + ".");
                }
                return true;
            }
            catch (Exception e)
            {
                if (Time.unscaledTime >= _logAt) { _logAt = Time.unscaledTime + 5f; RollPatch.LogLine("ai helm 3d: failed (" + e.GetType().Name + ": " + e.Message + "); the helm flies flat."); }
                pitch = 0f; roll = 0f;
                return false;
            }
        }
    }

    internal static class SteeringPatches
    {
        internal static bool OnSteeringValueChanged_Prefix(ConsoleHelm __instance, ref Vector2 __0)
        {
            if (!Flight3D.Enabled) return true;
            // PvP: the other ship's helm console (its copy on this game)
            // keeps the game's own steering; only this ship's is ours.
            if (!RollPatch.IsOwnHelm(__instance)) return true;
            if (RollPatch.IsHelmLocal())
            {
                RollPatch.LocalPitch = Mathf.Clamp((__0.y - 0.5f) * 2f, -1f, 1f);
            }
            __0.y = 0.5f;
            return true;
        }
    }

    // ---- The helm console state patch (multiplayer) ---------------------------
    // ConsoleHelm.SerializeState writes: full-stop, has-ship, view/panel,
    // [original-Enterprise block], warp throttle, throttle slider,
    // steering.x, steering.y, then the ship interface's own part. The
    // ConsoleBase wrapper writes the total length AFTER SerializeState
    // returns, so a float appended in the postfix is inside the length.
    // DeserializeState reads the same layout; the postfix reads the float
    // only if this payload still has >= 4 bytes left, so an old-format
    // sender (no roll float) is read cleanly with no over-read.
    // v0.2.35: a second float (pitch) is appended after the roll float,
    // with the same per-float length guard, so v0.2.34 senders (roll only)
    // are still read cleanly.
    // v0.2.38: a third float (elevation, helm joystick since v0.2.43) follows the pitch
    // float, same per-float length guard, so v0.2.37 senders (roll+pitch)
    // are still read cleanly.
    internal static class HelmStatePatches
    {
        internal struct HelmRead
        {
            public bool Valid;
            public uint Start;   // reader position at DeserializeState entry
            public uint Length;  // payload length from the wrapper's prefix
        }

        internal static void SerializeState_Postfix(ConsoleHelm __instance, PLPKPDFOLDL __0, ref bool __result)
        {
            if (!__result || __0 == null) return;
            // Toggle OFF: the helm state is the game's own, byte for byte.
            // A reader without the three floats does NOT skip them by
            // length (ConsoleBase.ConsoleDeserialize returns false when
            // DeserializeState succeeds short of the length), so they are
            // only ever sent in a 3D MOVEMENT crew. The reader below takes
            // either form by the length it is given.
            if (!Flight3D.Enabled) return;
            try
            {
                // PvP: the other ship's helm console (serialized here when
                // it is unmanned and this game is the host) carries zeros,
                // never this ship's helm input.
                bool own = RollPatch.IsOwnHelm(__instance);
                float roll = own ? RollPatch.LocalRollForNetwork() : 0f;
                __0.WriteFloat(roll);
                // v0.2.35: pitch float follows the roll float. Same
                // length-prefix rule: inside the payload length, skipped
                // by length on old readers.
                float pitch = own ? RollPatch.LocalPitchForNetwork() : 0f;
                __0.WriteFloat(pitch);
                // v0.2.38: elevation float follows the pitch float. Same
                // length-prefix rule: inside the payload length, skipped
                // by length on old readers.
                float elev = own ? RollPatch.LocalElevationForNetwork() : 0f;
                __0.WriteFloat(elev);
                // Sideways: a fourth float, after elevation, same rule.
                float strafe = own ? RollPatch.LocalStrafeForNetwork() : 0f;
                __0.WriteFloat(strafe);
            }
            catch (Exception e)
            {
                RollPatch.LogLine("serialize roll float failed: " + e.Message);
            }
        }

        internal static void DeserializeState_Prefix(ConsoleHelm __instance, PLPKPDFOLDL __0, float __1, out HelmRead __state)
        {
            __state = new HelmRead();
            if (__0 == null) return;
            try
            {
                // The wrapper read [length:uint][type:byte] before calling us,
                // so the length sits 5 bytes behind the current position.
                uint start = __0.LLPAKGEPJJP;
                if (start < 5) return;
                __0.Seek(start - 5);
                uint len = 0;
                if (!__0.ReadUInt(ref len)) { __0.Seek(start); return; }
                __0.Seek(start);
                __state = new HelmRead { Valid = true, Start = start, Length = len };
            }
            catch { __state = new HelmRead(); }
        }

        internal static void DeserializeState_Postfix(ConsoleHelm __instance, PLPKPDFOLDL __0, float __1, ref bool __result, HelmRead __state)
        {
            if (!__result || __0 == null || !__state.Valid) return;
            // v0.1.2 (c): the roll float can only arrive inside the HELM
            // console's own state, and only the helm owner writes a nonzero
            // value into it — local input and the broadcast are both gated
            // by IsHelmLocal(). There is nothing to check on receipt beyond
            // the length guard below; a non-helm sender's float is always 0.
            try
            {
                // PvP: the floats are always read (the position must end at
                // the payload's length), but only this ship's helm console's
                // are applied; the other ship's are that ship's.
                bool own = RollPatch.IsOwnHelm(__instance);
                uint end = __state.Start - 5 + __state.Length;
                uint pos = __0.LLPAKGEPJJP;
                if (end <= pos) return;               // nothing left in this payload
                if (end - pos < 4) return;            // old format: no roll float
                float roll = 0f;
                if (__0.ReadFloat(ref roll) && own) RollPatch.SetNetworkRoll(roll);
                // v0.2.35: pitch float follows the roll float. Same length
                // guard: a v0.2.34 sender (roll only) leaves < 4 bytes,
                // so pitch is just not read and the last value times out.
                pos = __0.LLPAKGEPJJP;
                if (end <= pos) return;
                if (end - pos < 4) return;            // old format: no pitch float
                float pitch = 0f;
                if (__0.ReadFloat(ref pitch) && own) RollPatch.SetNetworkPitch(pitch);
                // v0.2.38: elevation float follows the pitch float. Same
                // length guard: a v0.2.37 sender (roll+pitch only) leaves
                // < 4 bytes, so elevation is just not read and the last
                // value times out.
                pos = __0.LLPAKGEPJJP;
                if (end <= pos) return;
                if (end - pos < 4) return;            // old format: no elevation float
                float elev = 0f;
                if (__0.ReadFloat(ref elev) && own) RollPatch.SetNetworkElevation(elev);
                // Sideways float follows the elevation float. Same length
                // guard: a sender without it leaves < 4 bytes.
                pos = __0.LLPAKGEPJJP;
                if (end <= pos) return;
                if (end - pos < 4) return;
                float strafe = 0f;
                if (__0.ReadFloat(ref strafe) && own) RollPatch.SetNetworkStrafe(strafe);
            }
            catch (Exception e)
            {
                RollPatch.LogLine("deserialize roll float failed: " + e.Message);
            }
        }
    }
}
