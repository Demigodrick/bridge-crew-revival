// Flight3D - was RollPatch.dll v0.2.233 (rocky.stbc.flight3d.roll).
// 3D flight: roll, pitch, 3D maps, TAC panel, scan, escape vector, briefing cards.
// Gated by the F3D toggle (Flight3D.Enabled). Toggle off = vanilla, except the hotkey + ROLL rows (section 9).
// Merged into StbcRevival.dll (Revival 0.8.5); namespace and file name unchanged.
// Flight3D — the single gate for the 3D-flight features.
//
// One flag, one source of truth: the room custom property "F3D".
// The lobby host (captain) sets it from the briefing-room "3D MOVEMENT"
// toggle; every client reads it back in the briefing room and keeps its
// own copy for the mission. Default OFF: with the toggle off, the game
// behaves exactly as Revival-as-is (vanilla). Roll checks this flag now;
// pitch, movement and UI check the same flag later. No per-feature
// toggles.
//
// Photon naming: PUN's TYPE names are obfuscated in this build
// (PhotonNetwork = NDIOGIGMPBH, Room = AOFOFMFGNGN — see names.map),
// The API members are obfuscated too, but only at the PROPERTY level:
// the obfuscator renamed the properties (room = BHEKCKGOOKJ,
// isMasterClient = CMFPPLBMHAJ, offlineMode = HECOODODCEP,
// playerCount = FEHCBDKDHMI, customProperties = PCDMCKFFBAC) while
// leaving the accessor METHOD names real (get_room, get_isMasterClient
// … — which is how Revival's reflection finds them). C# refuses
// explicit accessor calls (CS0571), so the obfuscated PROPERTY names
// are used directly here — the same convention the rest of this plugin
// uses for obfuscated game members (e.g. ConsoleHelm LLNHLNENAAE).
// SetCustomProperties is a plain method and kept its real name.
//
// Solo: Photon runs in offline mode. The briefing console's BatchUpdate
// early-returns when room == null, yet the console fully works in solo,
// which supports (but does not prove) that the offline room object
// exists. Whether a room property round-trips offline is UNPROVEN, so
// the read path distinguishes "prop absent" from "prop false": if we
// wrote a value and the prop never shows it, the local value stands and
// the log says so. The host's own click always sets the local flag
// immediately, so a broken round-trip can only strand the toggle's
// display, never the host's own gate.
//
// The room property is inert for clients without the mod (unknown keys
// are ignored), and for a mixed-version crew only modded clients gate.
using System;
using UnityEngine;
using StbcRevival;
using Hashtable = ExitGames.Client.Photon.Hashtable;

namespace Flight3D.RollPatch
{
    internal static class Flight3D
    {
        // Room custom-property key. "RV" is Revival's mission, "SHN" its
        // ship name; "F3D" is ours.
        internal const string RoomKey = "F3D";

        // The gate. Default OFF (vanilla). Set from the room property in
        // the briefing room (BriefingToggle refresh); set immediately on
        // the host's own click; v0.2.37 also syncs it in-mission (see
        // SyncEnabledFromRoomProp) so a mid-mission joiner picks the
        // lobby's choice up too.
        internal static bool Enabled;

        // Last value we wrote to the room, for the round-trip check.
        private static bool _lastWritten;
        private static bool _lastWrittenKnown;
        private static bool _roundTripLogged;
        private static bool _propAbsentWarned;

        // Out of a room, or the room's host (master client). Same shape
        // as Revival's HostingOrAlone: the captain is master by launch
        // (StartLaunchCountdown promotes them), so master == host here.
        internal static bool HostingOrAlone()
        {
            try
            {
                var room = NDIOGIGMPBH.BHEKCKGOOKJ;
                return room == null || NDIOGIGMPBH.CMFPPLBMHAJ;
            }
            catch { return false; }
        }

        internal static object CurrentRoom()
        {
            try { return NDIOGIGMPBH.BHEKCKGOOKJ; }
            catch { return null; }
        }

        // Room diagnostics for the log: exists, player count, master,
        // offline mode (the solo question).
        internal static string RoomDiagnostics()
        {
            try
            {
                var room = NDIOGIGMPBH.BHEKCKGOOKJ;
                if (room == null) return "room=null";
                return "room!=null, players=" + room.FEHCBDKDHMI
                    + ", master=" + NDIOGIGMPBH.CMFPPLBMHAJ
                    + ", offline=" + NDIOGIGMPBH.HECOODODCEP;
            }
            catch (Exception e) { return "room=? (" + e.Message + ")"; }
        }

        // The room's F3D value: true/false, or null when there is no room
        // or the key is absent. Absent is NOT false — see the header.
        internal static bool? ReadProp()
        {
            try
            {
                var room = NDIOGIGMPBH.BHEKCKGOOKJ;
                if (room == null) return null;
                var props = room.PCDMCKFFBAC;
                if (props == null || !props.ContainsKey(RoomKey)) return null;
                var value = props[RoomKey];
                if (value is bool b) return b;
                return Convert.ToBoolean(value);
            }
            catch (Exception e)
            {
                MergedLog.Roll("3D MOVEMENT: room-prop read failed: " + e.Message);
                return null;
            }
        }

        // Write F3D to the room. Returns whether it was sent. The write
        // is safe to call before Photon is connected — the room is just
        // null then, and this returns false.
        internal static bool WriteProp(bool value)
        {
            try
            {
                var room = NDIOGIGMPBH.BHEKCKGOOKJ;
                if (room == null)
                {
                    MergedLog.Roll("3D MOVEMENT: cannot write room prop F3D=" + value + " (no room).");
                    return false;
                }
                room.SetCustomProperties(new Hashtable { [RoomKey] = value }, null, false);
                _lastWritten = value;
                _lastWrittenKnown = true;
                _roundTripLogged = false;
                _propAbsentWarned = false;
                return true;
            }
            catch (Exception e)
            {
                MergedLog.Roll("3D MOVEMENT: room-prop write failed: " + e.Message);
                return false;
            }
        }

        // v0.2.37: the in-mission sync — the mid-mission joiner fix.
        // The briefing-room refresh (BriefingToggle) used to be the only
        // place that assigned Enabled from the room prop, and it only
        // runs in the briefing room. A player joining after launch never
        // runs it, so their gate stayed OFF: at helm they broadcast roll
        // 0 / pitch 0, and worse, if they became the controlling client
        // via host migration their engine postfix returned early on
        // Enabled and the original snapped the ship level for the rest
        // of the mission. This reads the same room prop "F3D" (the same
        // source of truth, host-written) and applies it anywhere. Two
        // call sites: once a second in-mission from RollPatch.Update,
        // and immediately from the ConsoleShipInterface.ConsoleSerialize
        // postfix — the moment this client becomes the controlling
        // client, migration included. Logs only when the value actually
        // changes, so a steady state is silent. Never writes the prop:
        // the host's click and the briefing-room reset stay the only
        // writers. Absent prop is not false (same rule as the briefing
        // read): the local flag stands. Returns the prop value (null
        // when absent) for the caller's proof logging.
        internal static bool? SyncEnabledFromRoomProp(string source)
        {
            var prop = ReadProp();
            if (prop.HasValue && prop.Value != Enabled)
            {
                Enabled = prop.Value;
                MergedLog.Roll("3D MOVEMENT " + (prop.Value ? "ON" : "OFF") + " (room prop F3D, " + source + ").");
            }
            return prop;
        }

        // The solo round-trip check: after a write, the next refresh that
        // reads the same value back proves the room property survives the
        // trip (offline mode included). Logged once per write.
        internal static void CheckRoundTrip(bool readValue)
        {
            if (!_lastWrittenKnown || _roundTripLogged) return;
            if (readValue != _lastWritten) return;
            _roundTripLogged = true;
            MergedLog.Roll("3D MOVEMENT: room-prop round-trip OK: wrote F3D=" + _lastWritten
                + ", read F3D=" + readValue + " (" + RoomDiagnostics() + ").");
        }

        // We wrote a value but the key never appears: the room does not
        // round-trip props (offline solo is the suspect). The local flag
        // stands — log it once per write so the gap is visible, not silent.
        internal static void CheckPropAbsent()
        {
            if (!_lastWrittenKnown || _propAbsentWarned) return;
            _propAbsentWarned = true;
            MergedLog.Roll("3D MOVEMENT: room prop F3D absent after writing F3D=" + _lastWritten
                + " (" + RoomDiagnostics() + "); keeping local Enabled=" + Enabled + ".");
        }
    }
}
