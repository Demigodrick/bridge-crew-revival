// EnemyAIRoomGate - was EnemyAI.dll v0.2.6 (rocky.stbc.enemyai).
// Enemy AI gate: F3D toggle + host check for AI behaviour.
// Gated by the F3D toggle (Flight3D.Enabled). Toggle off = vanilla, except the hotkey + ROLL rows (section 9).
// Merged into StbcRevival.dll (Revival 0.8.5); namespace and file name unchanged.
// EnemyAIRoomGate - the F3D toggle read and the host check.
// Thin caller of Flight3D (the single gate): the room-property read
// itself lives there. This gate keeps its own arming discipline, its
// own dead latch, and its BehaviorAllowed() (F3D + host) semantics.
//
// BLACK SCREEN (25 Nov 2026, v0.1.0): the FIRST launch with this
// DLL black-screened the game - stuck in GamePhase_Intro at
// ~200 fps, black screen, no music, never reached the menu; removing
// the DLL fixed the launch. Root cause, proven by the live logs:
// the plugin's Awake() START line read this gate, which touches
// NDIOGIGMPBH (PhotonNetwork). Its static constructor throws a
// NullReferenceException that early - Photon is not initialized yet
// in the intro - and a failed type initializer POISONS the type for
// the whole session (every later access throws
// TypeInitializationException). The game then cannot initialize its
// networking and the intro never advances. Revival's own
// GameState.Room() fails the same way afterwards; the stack trace
// naming our old HostingOrAlone is the poisoned-type rethrow
// carrying the original trigger site, NOT Revival's reflection
// resolving to us - decompiled GameState.Static (installed
// StbcRevival.dll 0.7.48, verified with ilspycmd) calls
// t.GetMethod(getter, Static|Public, ...) on an EXPLICIT type, and
// Patches.PhotonNetworkType is the first type in the game's
// ServerSettings assembly with a PhotonServerSettings field and a
// versionPUN field, so our type (different assembly, neither field)
// can never be selected by it.
//
// RULE (load-bearing): NEVER touch NDIOGIGMPBH before a mission is
// running. This gate is ARMED only by the first ship spawn
// (Patch_Spawn calls Arm() after registering the ship - a ship
// existing proves a mission is running and Photon is up). Until
// armed, every method returns its safe default WITHOUT touching
// Photon. The plugin's Awake() must NEVER call this gate. If the
// Photon type initializer ever fails anyway, the dead latch trips
// and the gate stays offline for the session instead of retrying
// a poisoned type.
//
// Renames in v0.1.1 (belt and braces): EnemyAIGate ->
// EnemyAIRoomGate, HostingOrAlone -> IsHostOrSolo, so no Revival
// reflection could ever resolve to these names.
//
// Phase 0 note: the diag does NOT gate on F3D - it logs in whatever
// mode the mission runs in, and records the F3D value on every
// heartbeat so the flight data is labelled. The gate below exists
// for the behavior phase: AI changes must not apply when the toggle
// is off, so behavior code will call IsF3DOn() before doing anything.

using System;
using Flight3D.RollPatch;
using StbcRevival;

namespace EnemyAI
{
    internal static class EnemyAIRoomGate
    {
        internal const string RoomKey = "F3D";

        // Set by the first ship spawn (a mission is running, Photon
        // is up). Until then, no Photon access at all - see header.
        private static bool s_armed;

        // Tripped when the Photon type initializer fails. A poisoned
        // type never recovers in this session; stop touching it.
        private static bool s_photonDead;

        // Called from Patch_Spawn after the first ship registers.
        internal static void Arm()
        {
            s_armed = true;
        }

        // Out of a room, or the room's host (master client). Same
        // shape as Revival's host check: the captain is master by
        // launch, so master == host here.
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
                MergedLog.Enemy("ROOMGATE photon dead (type initializer failed): " + e.Message);
                return false;
            }
            catch { return false; }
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
                MergedLog.Enemy("ROOMGATE photon dead (type initializer failed): " + e.Message);
                return null;
            }
            catch (Exception e)
            {
                MergedLog.Enemy("GATE read error: " + e.Message);
                return null;
            }
        }

        internal static string ReadF3DText()
        {
            bool? v = ReadF3D();
            if (v == null) return "absent";
            return v.Value ? "true" : "false";
        }

        // Behavior-phase gate. True only when the 3D MOVEMENT toggle
        // is on AND this client is the host. Unused in Phase 0.
        internal static bool BehaviorAllowed()
        {
            if (!IsHostOrSolo()) return false;
            bool? v = ReadF3D();
            return v != null && v.Value;
        }
    }
}
