// PhaserRoomGate - was PhaserDLL.dll v0.1.12 (rocky.stbc.phasercone).
// Phaser cone gate: F3D toggle + host check for the cone.
// Gated by the F3D toggle (Flight3D.Enabled). Toggle off = vanilla, except the hotkey + ROLL rows (section 9).
// Merged into StbcRevival.dll (Revival 0.8.5); namespace and file name unchanged.
// PhaserRoomGate - the F3D toggle read and the host check.
// Thin caller of Flight3D (the single gate): the room-property read
// itself lives there. This gate keeps its own arming discipline, its
// own dead latch, and its BehaviorAllowed() (F3D + host) semantics.
//
// BLACK SCREEN RULE (25 Nov 2026, EnemyAI v0.1.0 - load-bearing):
// NEVER touch NDIOGIGMPBH before a mission is running. Touching it
// in a plugin Awake (intro, Photon not initialized yet) throws in
// its static constructor and POISONS the type for the whole session,
// black-screening the game. This gate is ARMED only once a
// BeamWeaponClient exists (the manager tick finds one, which only
// happens in a mission) or by the first IsTargetInCone call. Until
// armed, every method returns its safe default WITHOUT touching
// Photon. If the Photon type initializer ever fails anyway, the dead
// latch trips and the gate stays offline for the session instead of
// retrying a poisoned type.

using System;
using Flight3D.RollPatch;
using StbcRevival;

namespace PhaserDLL
{
    internal static class PhaserRoomGate
    {
        internal const string RoomKey = "F3D";

        // Set by the manager tick once a BeamWeaponClient exists
        // (a mission is running, Photon is up), or by the first
        // IsTargetInCone call. Until then, no Photon access at all.
        private static bool s_armed;

        // Tripped when the Photon type initializer fails. A poisoned
        // type never recovers in this session; stop touching it.
        private static bool s_photonDead;

        // Called from the manager tick (once a client exists) and from
        // the IsTargetInCone prefix on its first call.
        internal static void Arm()
        {
            s_armed = true;
        }

        internal static bool IsArmed()
        {
            return s_armed;
        }

        // Out of a room, or the room's host (master client). The
        // captain is master by launch, so master == host here.
        internal static bool IsHostOrSolo()
        {
            if (!s_armed || s_photonDead) return false;
            try
            {
                var room = NDIOGIGMPBH.BHEKCKGOOKJ;
                return room == null || NDIOGIGMPBH.CMFPPLBMHAJ;
            }
            catch (TypeInitializationException e)
            {
                s_photonDead = true;
                MergedLog.Phaser("ROOMGATE photon dead (type initializer failed): " + e.Message);
                return false;
            }
            catch { return false; }
        }

        // Room diagnostics for the log: exists, player count, master,
        // offline mode. Delegates to Flight3D (the single gate).
        internal static string RoomDiagnostics()
        {
            if (!s_armed) return "room=? (gate not armed)";
            if (s_photonDead) return "room=? (photon dead)";
            try
            {
                return global::Flight3D.RollPatch.Flight3D.RoomDiagnostics();
            }
            catch (TypeInitializationException e)
            {
                s_photonDead = true;
                return "room=? (photon dead: " + e.Message + ")";
            }
            catch (Exception e) { return "room=? (" + e.Message + ")"; }
        }

        // The room's F3D value: true/false, or null when there is no
        // room or the key is absent. Absent is NOT false. The read
        // itself lives in Flight3D (the single gate); this is a thin
        // caller that keeps the arming discipline and the dead latch.
        internal static bool? ReadF3D()
        {
            if (!s_armed || s_photonDead) return null;
            try
            {
                return global::Flight3D.RollPatch.Flight3D.ReadProp();
            }
            catch (TypeInitializationException e)
            {
                s_photonDead = true;
                MergedLog.Phaser("ROOMGATE photon dead (type initializer failed): " + e.Message);
                return null;
            }
            catch (Exception e)
            {
                MergedLog.Phaser("GATE read error: " + e.Message);
                return null;
            }
        }

        internal static string ReadF3DText()
        {
            bool? v = ReadF3D();
            if (v == null) return "absent";
            return v.Value ? "true" : "false";
        }

        // Cone gate. True when the 3D MOVEMENT toggle is on, on EVERY
        // crew member's game, not the host's alone: the cone is drawn
        // on each game's own helm and tactical maps, and the fire gate
        // (BeamWeaponClient.IsTargetInCone) is asked by the tactical
        // officer's own game when they press FIRE. With the host
        // requirement a tactical officer who was not the host saw no
        // cone and fired stock phasers. Each game aims its own cone
        // from the same target and ship, and (PvP) only for its own
        // ship (PhaserCone.IsPlayerShip: the bridge's ship).
        // Flight3D.Enabled is the crew-wide flag (synced from the room
        // property F3D in the briefing room and once a second in a
        // mission) and touches no Photon type.
        internal static bool BehaviorAllowed()
        {
            return global::Flight3D.RollPatch.Flight3D.Enabled;
        }
    }
}
