// PhaserCone - was PhaserDLL.dll v0.1.12 (rocky.stbc.phasercone).
// Phaser cone: teardrop mesh render + trigger, cone fire gate (math + physics).
// Gated by the F3D toggle (Flight3D.Enabled). Toggle off = vanilla, except the hotkey + ROLL rows (section 9).
// Merged into StbcRevival.dll (Revival 0.8.5); namespace and file name unchanged.
// PhaserCone - the cone state machine, the two copies, the math check,
// the trigger, and the per-vertex fresnel render. Owns no Harmony patches
// (those live in PhaserPatches.cs); the patches call into here.
//
// MEASURED FACTS (verified at build time, not assumed):
// - Mesh: tip y +0.979, widest ring y -0.67 r 1.222, bottom y -1.754.
//   The tip offset (-0.979 in Y) is BAKED into the loaded vertices, so the
//   mesh GO sits at the pivot origin with rotation -90 deg about X and the
//   mesh extends from the tip forward +Z, length 2.733.
// - Profile (pretty mesh rings, dist-from-tip -> radius, mesh units):
//   27 measured rings (v0.1.7): (0, 0.177) ... (1.649, 1.222) ...
//   (2.729, 0.043). Diameter grows from the tip outward to 60% of the
//   length, then tapers through the bulb to a point at the far end.
//   v0.1.7: the old 5-point table's tail chord (1.651, 1.222) ->
//   (2.733, 0.043) underestimated the real radius by up to 0.39 mesh
//   units (~2900 m at 20 km) - the 203 flight MISMATCHes (all "trigger
//   True, math False" at the far end) were the math being too tight,
//   not the trigger being too wide: the trigger (convex hull of the
//   decimated mesh) tracks the pretty mesh within +/-0.05 at every
//   ring, because the teardrop profile is concave throughout and the
//   hull follows it exactly.
// - Unity units: 1 Unity unit = 10 sim units (SystemTransform.cs:405,
//   UnityPosition = SimPosition / UnitToMeterScale, UnitToMeterScale = 10).
//   So the world trigger length in Unity units = RangeAtCurrentPower / 10.
//   The math check works in sim units (Vector3d), where the range compares
//   directly (exactly as IsTargetInRange does).
// - Render parent: the tactical sphere ROOT (Flight3D_TacSphereMap), NOT
//   the CentreShip. The CentreShip GO is built once with a fixed lay-flat
//   rotation and never rotates per-tick; its local frame has the nose at
//   -Y. The root carries the station yaw (-20.75 deg) and has dead-ahead
//   at root -Z - the clean frame. If the root is absent the render copy
//   waits (retried each tick); the trigger still works.
// - v0.1.2: the render copy points BACKWARDS in v0.1.1 (cone forward
//   +Z, dead-ahead root -Z - the RENDER log line documents it and Cleo
//   confirmed it in flight). The render pivot now adds 180 deg yaw
//   (Euler(-pitch, yaw+180, 0)); the trigger pivot and the math check
//   stay in ship space (forward +Z). The render mesh tip sits at the
//   ship's nose (+0.0198 m, half the 0.0396 m centre-ship model).
//   A second render copy lives on the HELM sphere root
//   (Flight3D_SphereMap), same sweep, same scale, same +180 deg.
// - v0.1.2: the render length comes from the game's own
//   NavMap.WorldToNavMap curve (not the linear range x 0.20/45000):
//   mapLength = curve(range) x 0.20 m, invoked on the NavMap of the
//   render copy's station, linear range/45000 fallback.
// - v0.1.2: GetShip was BROKEN (see the method): ICIOFECOJKP is a
//   PROPERTY, not a field, so GetField returned null and the gate never
//   ran a verdict, the cone never slewed, never locked (the 26 Nov
//   flight log proves all three: agree=0, desired 0.0, no LOCK).
// - v0.1.3: FMDNNFLLMMN is ALSO a property (public, on SubsystemFacade),
//   not a field on Subsystem - v0.1.2 read it with GetField and the
//   gate/slew/lock/pips died again the same way (GETSHIP FAILED x3 in
//   the 0.1.2 flight log). All reflection reads now go through
//   FindMember (property-first hierarchy walk).
// - v0.1.4: the fresnel HUE never reached the GPU - the mesh.colors
//   upload was gated on ALPHA delta only, so a lock hue change
//   (orange->green) with a static view never uploaded and the visible
//   cone stayed orange while LOCK/FIRE said green (0.1.3 flight). The
//   upload is now forced on hue change (lastHue per copy). Slew 20 ->
//   8 deg/s (40%, Cleo's call) and the desired bearing is lerped
//   (halfway per 0.5 s re-aim) so the cone stops chasing the re-aim
//   jumps (FIRE yaw swung +27.5 to -29.3). agree/mismatch now compare
//   the trigger's fresh report against the math (before, verdict==math
//   always when UseTriggerAsGate was off, so agree just counted Gate
//   calls - and the 60 s heartbeat never fired inside the short D5
//   engagement, so agree stayed 0). The alternating CANFIRE False is
//   the stock fire cycle (cooldown between shots), benign - the cone
//   never blocked a shot.
// - v0.1.5: cone size VERIFIED, not changed - the SCALE lines prove the
//   rendered length is the curve value (WorldToNavMap x 0.20 m): 7.5 km =
//   0.0634 m tac, 15 km = 0.1038 m, 20 km = 0.1258 m. The small look at
//   low pips is the curve, not a bug (7.5 km is genuinely short range).
//   Slew 8 -> 6.4 deg/s (20% slower, Cleo's call) and the slew now eases
//   in over the first 0.4 s of a move and eases out over the last 8 deg,
//   instead of a constant speed. No cone composition fix: proven (26 Nov)
//   the cone already follows the map parent automatically and the
//   inverse-pitch composition would break it, so ApplyPivotRotation is
//   untouched.
// - Fire gate = the MATH check (authoritative). The trigger is the
//   independent physics confirmation; on disagreement the math wins and a
//   MISMATCH line is written. Config UseTriggerAsGate makes the trigger
//   the gate when it has a fresh report for the current target.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using HarmonyLib;
using Sector;
using Sector.Spacecraft;
using Sector.Spacecraft.Subsystems;
using UnityEngine;

namespace PhaserDLL
{
    internal static class PhaserCone
    {
        // ---- constants ----
        internal const float MeshLength = 2.733f;
        internal const float ConeSizeFactor = 1.10f; // v0.1.6: cone 10% bigger across the board (render only, Cleo's call - the new teardrop shape reads small). Applied to the render scale; the trigger and the gate math are untouched, so the fire decision is unchanged.
        internal const float MeshTipY = 0.979f;
        internal const float UnityPerSim = 0.1f; // 1 Unity unit = 10 sim units
        internal const float MapScaleM = 0.20f / 45000f; // linear fallback only (see CurveAt)
        internal const float SphereRadiusM = 0.20f; // map sphere radius, metres
        internal const float MapSaturationM = 45000f; // WorldToNavMap saturates here
        internal const float ConeNoseOffsetM = 0.0198f; // half the 0.0396 m centre-ship model: the nose
        internal const int ConeRenderQueue = 3102; // entity band, below reticle 3105
        // Fresnel defaults (v0.1.2: way down from 1.0/0.40/1.0 - the old
        // values saturated the 1,788-tri mesh into fully opaque). Live
        // values come from config (PhaserPlugin.Fresnel*); the config
        // binds to these constants, so they are the single source of
        // truth for the defaults (v0.1.11: PhaserPlugin used duplicated
        // literals before, and these constants were dead).
        internal const float FresnelPower = 2.0f;
        internal const float FresnelCentreAlpha = 0.08f;
        internal const float FresnelRimAlpha = 0.30f;
        internal const float FresnelIntervalS = 0.1f;
        internal const float HeartbeatIntervalS = 60f;
        // Scene-search retry cadence (v0.1.11): GameObject.Find and
        // FindObjectsOfType scan the scene, so a map that is not up yet
        // must not be re-searched every frame. The render copy and the
        // NavMap resolution retry at 1 Hz until the maps appear; the
        // trigger and the math check keep working meanwhile, so the
        // only cost of the wait is the visible cone appearing up to
        // a second later.
        internal const float RenderBuildRetryS = 1.0f;
        internal const float NavResolveRetryS = 1.0f;

        internal static readonly Color ConeOrange = new Color(0.976f, 0.631f, 0.196f, 1f); // #f9a132
        internal static readonly Color ConeGreen = new Color(0f, 1f, 0f, 1f);

        // Radius profile: dist-from-tip (mesh units) -> radius (mesh units).
        // Measured from the pretty mesh (ring radii, v0.1.7: 27 rings).
        // Diameter grows from the tip outward to the widest ring at 60%
        // of length, then tapers. The d=0.069 -> 1.139 gap has no mesh
        // vertices (the long straight frustum); linear interpolation
        // across it is exact.
        private static readonly float[,] Profile = new float[,]
        {
            { 0.000f, 0.177f },
            { 0.009f, 0.208f },
            { 0.019f, 0.239f },
            { 0.039f, 0.264f },
            { 0.069f, 0.279f },
            { 1.139f, 1.003f },
            { 1.299f, 1.106f },
            { 1.369f, 1.145f },
            { 1.409f, 1.166f },
            { 1.449f, 1.185f },
            { 1.489f, 1.200f },
            { 1.569f, 1.215f },
            { 1.649f, 1.222f },
            { 1.719f, 1.221f },
            { 1.789f, 1.216f },
            { 1.949f, 1.176f },
            { 2.079f, 1.122f },
            { 2.169f, 1.067f },
            { 2.279f, 0.981f },
            { 2.359f, 0.906f },
            { 2.449f, 0.799f },
            { 2.519f, 0.714f },
            { 2.589f, 0.589f },
            { 2.629f, 0.493f },
            { 2.679f, 0.355f },
            { 2.699f, 0.308f },
            { 2.729f, 0.043f },
        };

        // ---- state ----
        private static bool s_built;
        private static bool s_buildFailedLogged;
        private static bool s_gateOffLogged;
        private static bool s_notPlayerLogged;
        private static GameObject s_shipGo;
        private static BeamWeaponClient s_client;
        private static HOLJLCLENCA s_target;
        private static string s_targetName = "?";
        private static float s_range = 20000f; // sim units, live from KIHLKOCHIEI
        private static float s_lastScaleRange = -1f;
        private static int s_lastPips = -1;
        private static float s_zoomCheckLast = -100f; // v0.1.6: last zoom-curve check (0.5 s cadence)
        private static float s_lastZoomLogAt = -100f; // v0.1.6: last ZOOM log line (2 s throttle)
        // v0.1.7: bolt attribution poll state.
        private static Type s_boltType;              // BeamTurretBolt, resolved once
        private static bool s_boltTypeFailed;        // type did not resolve (logged once)
        private static PropertyInfo s_pBoltFireShip; // bolt.CICJEEAADBB (property)
        private static FieldInfo s_fBoltFireShip;    // bolt.CICJEEAADBB (field)
        private static HashSet<int> s_boltSeen = new HashSet<int>(); // instance IDs already logged
        // v0.1.10: reused scratch set for the live-bolt scan (was a
        // new HashSet<int> every 0.5 s poll). The FindObjectsOfType
        // scan itself stays: there is no firing signal to gate on
        // without missing bolts (enemy bolts exist while the player
        // is not locked), and a spawn/despawn hook would be a
        // re-architecture, out of scope for this pass.
        private static HashSet<int> s_boltStillLive = new HashSet<int>();
        private static float s_boltPollLast = -100f; // last bolt poll (0.5 s cadence)

        private static float s_yawDeg;          // current aim, ship-local, deg
        private static float s_pitchDeg;        // current aim, ship-local, deg
        private static float s_desiredYawDeg;
        private static float s_desiredPitchDeg;
        // v0.1.4: desired-bearing smoothing. The raw bearing is
        // recomputed every 0.5 s; lerping the stored desired toward it
        // (halfway per re-aim, time constant ~0.7 s) stops the cone
        // chasing the re-aim jumps - the jitter Cleo saw (FIRE yaw swung
        // +27.5 to -29.3 in the 0.1.3 flight). s_desiredSnap makes the
        // first re-aim after a target change snap (fresh target), so
        // switching targets stays crisp.
        private const float DesiredSmoothAlpha = 0.5f;
        private static bool s_desiredSnap;
        private static float s_lastReaim = -10f;
        // v0.1.5: slew ease in/out state. s_slewMoving is true while the
        // cone is slewing toward the desired bearing; s_slewT0 is when
        // the current move began (set when it starts from rest, or on
        // a target change). The ease-in ramps the rate over the first
        // 0.4 s of a move; the ease-out ramps it down over the last
        // 8 deg. A move in progress does not re-ease.
        private static float s_slewT0;
        private static bool s_slewMoving;
        private static bool s_locked;
        private static bool s_lastVerdict;
        private static Color s_hue = new Color(0.976f, 0.631f, 0.196f, 1f);
        // v0.1.10: cached Camera.main for the fresnel pass (was
        // FindGameObjectsWithTag on every 10 Hz pass per copy).
        // Re-fetch only when null; Unity's == null also catches a
        // destroyed camera, so a new main camera is picked up.
        private static Camera s_fresnelCam;

        // Trigger state (independent confirmation).
        private static bool s_triggerInside;
        private static SectorBody s_triggerBody;
        private static float s_triggerLastSeen = -100f;
        private static bool s_triggerFailed; // trigger mesh unusable; math-only
        private static int s_mismatchCount;
        private static int s_agreeCount;

        // Meshes + render state.
        private static Mesh s_triggerMesh;     // decimated mesh
        private static Material s_coneMat;

        // One visible render copy per 3D map (tactical + helm). Each has
        // its OWN fresnel mesh clone (separate vertex-colour arrays) so
        // the view-dependent alpha is computed per copy from its own
        // transform. The sweep state (yaw/pitch/range/hue) is shared.
        private sealed class RenderCopy
        {
            public string rootName;      // sphere root GO name
            public string station;       // "tac" / "helm" (for logs)
            public GameObject rootGo;
            public GameObject pivotGo;
            public GameObject meshGo;
            public MeshFilter filter;
            public Mesh mesh;            // own fresnel clone
            public Vector3[] verts;
            public Vector3[] normals;
            public Color[] colours;
            public float lastUpdate = -1f;
            // v0.1.4: the hue last uploaded to this copy's mesh. The
            // upload was gated on ALPHA delta only, so a hue change
            // (orange->green on lock) with a static view never uploaded
            // and the visible cone stayed orange while LOCK/FIRE said
            // green. Tracking the uploaded hue forces the upload.
            public Color lastHue;
            public bool logged;
            public NavMap nav;           // this station's NavMap (curve source, may be null)
            public float lastCurve = -1f; // last WorldToNavMap value used for this copy's scale
            public float lastBuildTry = -100f; // last GameObject.Find attempt (1 Hz retry, see BuildRender)
        }
        private static RenderCopy s_tacRender;
        private static RenderCopy s_helmRender;

        // Gate verdict freshness: set when Gate computes a verdict
        // during THIS CanFire call (reset by the CanFire prefix), so
        // LogCanFire never blames the cone on a stale verdict again.
        internal static bool GateRanThisCall;

        // GameObjects.
        private static GameObject s_managerGo;
        private static GameObject s_triggerRootGo;
        private static GameObject s_triggerPivotGo;

        private static float s_heartbeatLast = -100f;
        private static float s_clientFindLast = -100f;

        // Reflection caches (private game members).
        // v0.1.2: ICIOFECOJKP is a PROPERTY (BeamWeaponClient.cs:259:
        // "private new BeamWeapon ICIOFECOJKP => (BeamWeapon)base.
        // ICIOFECOJKP;"), NOT a field. v0.1.1 read it with GetField,
        // which returns null for a property - so GetShip returned null
        // on every call and the gate never ran, the cone never slewed,
        // never locked (the 26 Nov flight log proves all three).
        private static PropertyInfo s_pClientWeapon; // BeamWeaponClient.ICIOFECOJKP (property)
        // v0.1.3: FMDNNFLLMMN is a PUBLIC PROPERTY on SubsystemFacade
        // (backing field BAPNEMLKIOK__BackingField), NOT a protected
        // field on Subsystem - the v0.1.2 plan cited the wrong member
        // with the same obfuscated name. BeamWeapon : BaseWeapon :
        // SubsystemFacade : MonoBehaviour never inherits from Subsystem.
        // GetField + AccessTools.Field both miss properties, so GetShip
        // returned null on every call in the 0.1.2 flight (GETSHIP
        // FAILED x3 in the log) and the gate/slew/lock/pips all died.
        private static PropertyInfo s_pWeaponShip; // weapon.FMDNNFLLMMN (property, SubsystemFacade)
        private static FieldInfo s_fWeaponShip;   // fallback if a field is ever found instead
        private static Type s_weaponShipDeclaring; // which type declared the member (logged once)
        private static PropertyInfo s_pShipPower;  // ship.OANIPEEJPKG (property, BaseSpacecraft)
        private static FieldInfo s_fShipPower;    // fallback (pip source, best-effort)
        private static PropertyInfo s_pPowerPips;  // power.CLCKBILCFMP (property, warp core)
        private static FieldInfo s_fPowerPips;    // fallback
        private static bool s_getShipPropLogged;
        private static bool s_getShipWeaponLogged;
        private static bool s_getShipFieldLogged;
        private static bool s_getShipNullLogged;
        private static bool s_getShipOkLogged;
        // v0.1.3: target distance (sim units) from ComputeDesiredBearing,
        // for the heartbeat's cone-reaches-target proof.
        private static float s_targetDistSim;

        // WorldToNavMap curve (RollPatch AnomalyCurveAt pattern): the
        // game's own method, resolved once, invoked on the NavMap of
        // the render copy's station (helm/tac have separate zooms).
        private static MethodInfo s_mWorldToNavMap;
        // v0.1.10: cached open-instance delegate for WorldToNavMap
        // (Func<NavMap, float, float>). CurveAt ran MethodInfo.Invoke
        // + new object[] + float boxing on every call; the delegate
        // is a direct call with no per-call allocation. Null when
        // the delegate could not be built (signature drift, a
        // non-float return) - then CurveAt falls back to Invoke.
        private static Func<NavMap, float, float> s_curveFunc;
        private static bool s_curveDelegateLogged;
        private static bool s_navLogged;
        private static float s_navResolveLast = -100f; // last ResolveNavMaps scene scan (1 Hz retry)
        private static bool s_curveMethodLogged; // method itself did not resolve
        private static bool s_curveNavLogged;    // method fine, NavMap instance null
        private static bool s_helmLateLogged;    // helm NavMap found after first resolution

        // v0.1.10: the six one-line state getters (IsBuilt, IsLocked,
        // TargetName, YawDeg, PitchDeg, Range) are removed - verified
        // dead (no callers in this DLL, no string lookups, no
        // cross-DLL references, internal so no external callers).
        // NoteTrigger is NOT dead: PhaserConeTrigger calls it on
        // Enter/Stay/Exit, and it stays.

        // ---- reflection helpers ----

        // Walks the type hierarchy with DeclaredOnly at each level,
        // looking for a PROPERTY first, then a FIELD. .NET GetField /
        // GetProperty on a derived type does NOT return inherited
        // non-public members, and AccessTools.Field / Property has the
        // same gap - that is exactly how v0.1.1 (ICIOFECOJKP, property
        // on BeamWeaponClient) and v0.1.2 (FMDNNFLLMMN, property on
        // SubsystemFacade) both broke: the member is a property on a
        // base class. Every reflection read in this DLL goes through
        // here, so the trap cannot recur. Returns false when neither
        // a property nor a field with that name exists anywhere in
        // the hierarchy; declaring is the type that declared it.
        private static bool FindMember(Type type, string name, out PropertyInfo prop, out FieldInfo field, out Type declaring)
        {
            prop = null; field = null; declaring = null;
            try
            {
                for (Type t = type; t != null; t = t.BaseType)
                {
                    prop = t.GetProperty(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly);
                    if (prop != null) { declaring = t; return true; }
                    field = t.GetField(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly);
                    if (field != null) { declaring = t; return true; }
                }
            }
            catch { }
            return false;
        }

        // Reads a member found by FindMember (property or field).
        private static object ReadMember(PropertyInfo prop, FieldInfo field, object obj)
        {
            if (prop != null) return prop.GetValue(obj, null);
            if (field != null) return field.GetValue(obj);
            return null;
        }

        // The BeamWeaponClient's ship (SubsystemFacade.FMDNNFLLMMN),
        // via the private ICIOFECOJKP property. Returns null on any failure.
        // v0.1.2: ICIOFECOJKP is a PROPERTY (BeamWeaponClient.cs:259),
        // not a field - v0.1.1 used GetField and got null every time,
        // which silently disabled the gate, the slew, and the lock.
        // v0.1.3: FMDNNFLLMMN is ALSO a property (public, on
        // SubsystemFacade) - v0.1.2 read it with GetField and got null
        // every time, same failure mode one member deeper. Each failure
        // step logs once (GETSHIP) so this can never silently fail again.
        internal static object GetShip(BeamWeaponClient client)
        {
            try
            {
                if (client == null) return null;
                if (s_pClientWeapon == null)
                {
                    s_pClientWeapon = typeof(BeamWeaponClient).GetProperty("ICIOFECOJKP",
                        BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly);
                    if (s_pClientWeapon == null)
                        s_pClientWeapon = AccessTools.Property(typeof(BeamWeaponClient), "ICIOFECOJKP");
                }
                if (s_pClientWeapon == null)
                {
                    if (!s_getShipPropLogged)
                    {
                        s_getShipPropLogged = true;
                        PhaserPlugin.Write("GETSHIP FAILED: ICIOFECOJKP property not found on BeamWeaponClient - gate/slew/lock disabled (stock phasers)");
                    }
                    return null;
                }
                object weapon = s_pClientWeapon.GetValue(client, null);
                if (weapon == null)
                {
                    if (!s_getShipWeaponLogged)
                    {
                        s_getShipWeaponLogged = true;
                        PhaserPlugin.Write("GETSHIP FAILED: ICIOFECOJKP returned null (weapon not created yet?) - gate/slew/lock disabled (stock phasers)");
                    }
                    return null;
                }
                if (s_pWeaponShip == null && s_fWeaponShip == null)
                {
                    PropertyInfo p; FieldInfo f; Type decl;
                    if (FindMember(weapon.GetType(), "FMDNNFLLMMN", out p, out f, out decl))
                    {
                        s_pWeaponShip = p; s_fWeaponShip = f; s_weaponShipDeclaring = decl;
                    }
                }
                if (s_pWeaponShip == null && s_fWeaponShip == null)
                {
                    if (!s_getShipFieldLogged)
                    {
                        s_getShipFieldLogged = true;
                        PhaserPlugin.Write("GETSHIP FAILED: FMDNNFLLMMN member not found on " + weapon.GetType().Name + " (property or field, whole hierarchy) - gate/slew/lock disabled (stock phasers)");
                    }
                    return null;
                }
                if (!s_getShipOkLogged)
                {
                    s_getShipOkLogged = true;
                    PhaserPlugin.Write("GETSHIP ship via " + s_weaponShipDeclaring.Name + ".FMDNNFLLMMN " + (s_pWeaponShip != null ? "property" : "field") + " - gate/slew/lock armed");
                }
                object ship = ReadMember(s_pWeaponShip, s_fWeaponShip, weapon);
                if (ship == null && !s_getShipNullLogged)
                {
                    s_getShipNullLogged = true;
                    PhaserPlugin.Write("GETSHIP FAILED: FMDNNFLLMMN is null - gate/slew/lock disabled (stock phasers)");
                }
                return ship;
            }
            catch (Exception e)
            {
                if (!s_getShipNullLogged)
                {
                    s_getShipNullLogged = true;
                    PhaserPlugin.Write("GETSHIP FAILED (" + e.GetType().Name + ": " + e.Message + ") - gate/slew/lock disabled (stock phasers)");
                }
                return null;
            }
        }

        // True iff the ship object IS the local player's ship
        // (Bridge.Instance.FMDNNFLLMMN - the player ship class CMFLDCJNMJJ).
        internal static bool IsPlayerShip(object ship)
        {
            try
            {
                if (ship == null) return false;
                object bridgeShip = null;
                try
                {
                    if (Bridge.Instance != null) bridgeShip = Bridge.Instance.FMDNNFLLMMN;
                }
                catch { bridgeShip = null; }
                if (bridgeShip == null) return false;
                return object.ReferenceEquals(ship, bridgeShip);
            }
            catch { return false; }
        }

        private static GameObject ShipGameObject(object ship)
        {
            try
            {
                Component c = ship as Component;
                if (c != null) return c.gameObject;
            }
            catch { }
            return null;
        }

        // Best-effort pip count for the log (ship power levels). -1 if
        // the read fails; never blocks the cone.
        private static int ReadPips(object ship)
        {
            try
            {
                if (ship == null) return -1;
                // v0.1.3: OANIPEEJPKG is a PROPERTY on BaseSpacecraft and
                // CLCKBILCFMP is a PROPERTY on the warp core - both were
                // read with AccessTools.Field, which returns null for
                // properties, so pips read "?" in every 0.1.2 SCALE line.
                if (s_pShipPower == null && s_fShipPower == null)
                {
                    PropertyInfo p; FieldInfo f; Type decl;
                    if (FindMember(ship.GetType(), "OANIPEEJPKG", out p, out f, out decl))
                    { s_pShipPower = p; s_fShipPower = f; }
                }
                if (s_pShipPower == null && s_fShipPower == null) return -1;
                object power = ReadMember(s_pShipPower, s_fShipPower, ship);
                if (power == null) return -1;
                if (s_pPowerPips == null && s_fPowerPips == null)
                {
                    PropertyInfo p; FieldInfo f; Type decl;
                    if (FindMember(power.GetType(), "CLCKBILCFMP", out p, out f, out decl))
                    { s_pPowerPips = p; s_fPowerPips = f; }
                }
                if (s_pPowerPips == null && s_fPowerPips == null) return -1;
                object v = ReadMember(s_pPowerPips, s_fPowerPips, power);
                if (v is int) return (int)v;
                return Convert.ToInt32(v);
            }
            catch { return -1; }
        }

        private static string BodyName(HOLJLCLENCA body)
        {
            try
            {
                if (body == null) return "?";
                SectorBody sb = body as SectorBody;
                if (sb != null) return sb.name;
                return body.ToString();
            }
            catch { return "?"; }
        }

        private static double BodyRadius(HOLJLCLENCA body)
        {
            try
            {
                SectorBody sb = body as SectorBody;
                if (sb == null) return 0.0;
                return sb.OOCLPMNONMG;
            }
            catch { return 0.0; }
        }

        // ---- the map distance curve (v0.1.2, RollPatch AnomalyCurveAt pattern) ----

        // Resolves the game's own NavMap.WorldToNavMap method once, and
        // locates the helm + tac NavMaps by RollPatch's signatures
        // (parent canvas + local position). The curve's domain is SIM
        // units; it returns 0..1 (the AnimationCurve keys are
        // [0:0, 7665.9:322.1, 45000:1000], value /1000, plus the
        // station's zoom factor, clamped). Markers are placed through
        // this curve, so the cone's render length must use it too or
        // the cone falls short of the target it can fire on.
        private static void ResolveNavMaps()
        {
            // v0.1.11: the NavMap scan runs at most once a second. The
            // tick calls this every frame while a station's NavMap is
            // still null, and FindObjectsOfType scans the whole scene.
            if (Time.time - s_navResolveLast < NavResolveRetryS) return;
            s_navResolveLast = Time.time;
            try
            {
                if (s_mWorldToNavMap == null)
                {
                    try { s_mWorldToNavMap = AccessTools.Method(typeof(NavMap), "WorldToNavMap", new Type[] { typeof(float) }); } catch { s_mWorldToNavMap = null; }
                    // v0.1.10: build the direct-call delegate once.
                    // Any failure leaves s_curveFunc null and CurveAt
                    // keeps the Invoke path, so this can never break
                    // the cone scale.
                    if (s_mWorldToNavMap != null && s_curveFunc == null)
                    {
                        try { s_curveFunc = (Func<NavMap, float, float>)Delegate.CreateDelegate(typeof(Func<NavMap, float, float>), s_mWorldToNavMap); } catch { s_curveFunc = null; }
                        if (s_curveFunc != null && !s_curveDelegateLogged)
                        {
                            s_curveDelegateLogged = true;
                            PhaserPlugin.Write("CURVE WorldToNavMap delegate cached (direct call, no MethodInfo.Invoke per probe)");
                        }
                    }
                }
                if (s_mWorldToNavMap == null) return;
                NavMap helmNav = null;
                NavMap tacNav = null;
                try
                {
                    NavMap[] maps = UnityEngine.Object.FindObjectsOfType<NavMap>();
                    if (maps != null)
                    {
                        foreach (NavMap m in maps)
                        {
                            if (m == null) continue;
                            try
                            {
                                Canvas canvas = m.GetComponentInParent<Canvas>();
                                if (canvas == null) continue;
                                Vector3 lp = m.transform.localPosition;
                                if (canvas.gameObject.name == "MainPanel" && Mathf.Abs(lp.x - (-19.1f)) < 0.5f && Mathf.Abs(lp.y - 12f) < 0.5f) helmNav = m;
                                else if (canvas.gameObject.name == "Canvas-TacticalTopLevel" && Mathf.Abs(lp.x - 109.3f) < 0.5f && Mathf.Abs(lp.y - 1.5f) < 0.5f) tacNav = m;
                            }
                            catch { } // a broken NavMap entry must not abort the scan.
                        }
                    }
                }
                catch { } // a failed scan keeps the linear fallback; retried at 1 Hz.
                if (s_tacRender != null && s_tacRender.nav == null) s_tacRender.nav = tacNav;
                if (s_helmRender != null && s_helmRender.nav == null) s_helmRender.nav = helmNav;
                bool firstLog = !s_navLogged;
                if (!s_navLogged && (tacNav != null || helmNav != null))
                {
                    s_navLogged = true;
                    PhaserPlugin.Write("CURVE NavMaps resolved: tac=" + (tacNav != null ? "yes" : "no") + " helm=" + (helmNav != null ? "yes" : "no") + " (WorldToNavMap per station, zoom honoured)");
                }
                // v0.1.3: the helm map usually appears after tac (its
                // station builds later); the per-tick retry picks it up
                // silently, so log once when it arrives late.
                if (helmNav != null && !s_helmLateLogged)
                {
                    s_helmLateLogged = true;
                    if (!firstLog)
                        PhaserPlugin.Write("CURVE helm NavMap found late (zoom honoured from here)");
                }
            }
            catch { } // resolution is best-effort and retried; the cone falls back to the linear curve.
        }

        // The curve value (0..1) at a sim distance, from the game's own
        // WorldToNavMap on the given NavMap. Linear range/45000 fallback
        // (logged once) when the method or the NavMap never resolves.
        private static float CurveAt(float distSim, NavMap nav)
        {
            float c = -1f;
            if (s_mWorldToNavMap != null && nav != null)
            {
                try
                {
                    if (s_curveFunc != null)
                    {
                        c = s_curveFunc(nav, distSim);
                    }
                    else
                    {
                        object r = s_mWorldToNavMap.Invoke(nav, new object[] { distSim });
                        if (r != null) c = Convert.ToSingle(r);
                    }
                }
                catch { c = -1f; }
            }
            if (c < 0f)
            {
                // v0.1.3: the old message blamed the method for both
                // causes. The method resolves fine (public float on
                // NavMap); the early fallback is the NavMap INSTANCE
                // being null - the stations are not built yet at
                // mission start, so the cone sits at half length until
                // the per-tick retry finds the maps. Say which it is.
                if (s_mWorldToNavMap == null)
                {
                    if (!s_curveMethodLogged)
                    {
                        s_curveMethodLogged = true;
                        PhaserPlugin.Write("CURVE WorldToNavMap method did not resolve - using the linear 45000 m fallback (cone will sit short of the curve; markers use the curve)");
                    }
                }
                else if (nav == null)
                {
                    if (!s_curveNavLogged)
                    {
                        s_curveNavLogged = true;
                        PhaserPlugin.Write("CURVE NavMap not found yet (stations still building) - using the linear 45000 m fallback until the maps resolve; the cone corrects itself once they do");
                    }
                }
                c = Mathf.Clamp01(distSim / MapSaturationM);
            }
            if (c < 0f) c = 0f;
            else if (c > 1f) c = 1f;
            return c;
        }

        // ---- mesh loading (RollPatch ParseAnomalyObj pattern) ----

        private static string[] SplitLine(string line)
        {
            return line.Split(new char[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
        }

        private static float ParseF(string s)
        {
            return float.Parse(s, CultureInfo.InvariantCulture);
        }

        // Loads one .obj (quads fan-triangulated) with the project's proven
        // Blender->Unity conversion: position (x, y, -z), normal (x, y, -z),
        // winding swap (0, 2, 1). The tip offset (-0.979 in Y) is BAKED into
        // the vertices so the mesh GO sits at the pivot origin and the mesh
        // extends from the tip forward +Z after its -90 deg X rotation.
        // Returns null on failure. triCountOut reports the triangle count.
        private static Mesh LoadConeMesh(string fileName, out int triCountOut)
        {
            triCountOut = 0;
            string path = null;
            try
            {
                string pluginPath = BepInEx.Paths.PluginPath;
                if (!string.IsNullOrEmpty(pluginPath))
                    path = Path.Combine(Path.Combine(pluginPath, "PhaserData"), fileName);
            }
            catch { } // a bad plugin path leaves path null; the NOT FOUND line below reports it.
            if (path == null || !File.Exists(path))
            {
                PhaserPlugin.Write("MESH " + fileName + " NOT FOUND (" + (path ?? "?") + ")");
                return null;
            }
            try
            {
                List<Vector3> pos = new List<Vector3>();
                List<Vector2> uv = new List<Vector2>();
                List<Vector3> nrm = new List<Vector3>();
                List<int[]> tris = new List<int[]>();
                using (StreamReader r = new StreamReader(path))
                {
                    string line;
                    while ((line = r.ReadLine()) != null)
                    {
                        if (line.Length == 0 || line[0] == '#') continue;
                        if (line[0] == 'v' && line.Length > 1 && line[1] == ' ')
                        {
                            string[] p = SplitLine(line);
                            // Bake the tip offset: tip y +0.979 -> 0.
                            pos.Add(new Vector3(ParseF(p[1]), ParseF(p[2]) - MeshTipY, -ParseF(p[3])));
                        }
                        else if (line[0] == 'v' && line.Length > 2 && line[1] == 't' && line[2] == ' ')
                        {
                            string[] p = SplitLine(line);
                            uv.Add(new Vector2(ParseF(p[1]), ParseF(p[2])));
                        }
                        else if (line[0] == 'v' && line.Length > 2 && line[1] == 'n' && line[2] == ' ')
                        {
                            string[] p = SplitLine(line);
                            nrm.Add(new Vector3(ParseF(p[1]), ParseF(p[2]), -ParseF(p[3])));
                        }
                        else if (line[0] == 'f' && line.Length > 1 && line[1] == ' ')
                        {
                            string[] p = SplitLine(line);
                            List<int[]> corners = new List<int[]>();
                            for (int i = 1; i < p.Length; i++)
                            {
                                string[] t = p[i].Split('/');
                                int vi = int.Parse(t[0], CultureInfo.InvariantCulture) - 1;
                                int vti = t.Length > 1 && t[1].Length > 0 ? int.Parse(t[1], CultureInfo.InvariantCulture) - 1 : -1;
                                int vni = t.Length > 2 && t[2].Length > 0 ? int.Parse(t[2], CultureInfo.InvariantCulture) - 1 : -1;
                                corners.Add(new int[] { vi, vti, vni });
                            }
                            for (int k = 1; k + 1 < corners.Count; k++)
                            {
                                tris.Add(new int[] {
                                    corners[0][0], corners[0][1], corners[0][2],
                                    corners[k][0], corners[k][1], corners[k][2],
                                    corners[k + 1][0], corners[k + 1][1], corners[k + 1][2] });
                            }
                        }
                    }
                }
                // Build the mesh with the winding swap (0, 2, 1) and a
                // per-corner remap (same as RollPatch AddPartTris).
                List<Vector3> cPos = new List<Vector3>();
                List<Vector2> cUv = new List<Vector2>();
                List<Vector3> cNrm = new List<Vector3>();
                List<int> outTris = new List<int>();
                Dictionary<string, int> remap = new Dictionary<string, int>();
                int[] order = new int[] { 0, 2, 1 };
                foreach (int[] tri in tris)
                {
                    foreach (int o in order)
                    {
                        int vi = tri[o * 3];
                        int vti = tri[o * 3 + 1];
                        int vni = tri[o * 3 + 2];
                        string key = vi + "/" + vti + "/" + vni;
                        int idx;
                        if (!remap.TryGetValue(key, out idx))
                        {
                            Vector3 p = pos[vi];
                            Vector3 n = vni >= 0 && vni < nrm.Count ? nrm[vni] : Vector3.up;
                            Vector2 t = vti >= 0 && vti < uv.Count ? uv[vti] : Vector2.zero;
                            cPos.Add(p);
                            cNrm.Add(n);
                            cUv.Add(t);
                            idx = cPos.Count - 1;
                            remap[key] = idx;
                        }
                        outTris.Add(idx);
                    }
                }
                Mesh m = new Mesh();
                m.name = "PhaserCone_" + fileName;
                m.hideFlags = HideFlags.DontSave;
                m.vertices = cPos.ToArray();
                m.normals = cNrm.ToArray();
                m.uv = cUv.ToArray();
                m.triangles = outTris.ToArray();
                m.RecalculateBounds();
                triCountOut = outTris.Count / 3;
                return m;
            }
            catch (Exception e)
            {
                PhaserPlugin.Write("MESH " + fileName + " READ FAILED (" + e.GetType().Name + ": " + e.Message + ")");
                return null;
            }
        }

        // Radius profile lookup (mesh units): piecewise-linear through the
        // measured rings. 0 outside the mesh (behind the tip / past the
        // far end).
        private static float ProfileRadius(float meshZ)
        {
            if (meshZ < 0f) return 0f;
            int n = Profile.GetLength(0);
            if (meshZ >= Profile[n - 1, 0]) return 0f;
            for (int i = 0; i + 1 < n; i++)
            {
                float z0 = Profile[i, 0];
                float z1 = Profile[i + 1, 0];
                if (meshZ >= z0 && meshZ <= z1)
                {
                    float r0 = Profile[i, 1];
                    float r1 = Profile[i + 1, 1];
                    float t = (z1 > z0) ? (meshZ - z0) / (z1 - z0) : 0f;
                    return r0 + (r1 - r0) * t;
                }
            }
            return 0f;
        }

        // ---- the math check (authoritative, sim space) ----

        // True iff the target is inside the cone volume RIGHT NOW: axial
        // distance within the current range AND radial distance within the
        // teardrop profile at that axial distance (plus the target's own
        // body radius as the size epsilon). Uses the cone's CURRENT aim
        // (s_yawDeg / s_pitchDeg), not the desired bearing - so FIRE works
        // the moment the cone's direction catches up to the target.
        internal static bool MathInside(BeamWeaponClient client, HOLJLCLENCA target)
        {
            try
            {
                if (client == null || target == null) return false;
                object ship = GetShip(client);
                if (ship == null) return false;
                BaseSpacecraft bs = ship as BaseSpacecraft;
                if (bs == null) return false;
                SystemTransform shipT = bs.ALPAOOKFIEE;
                SystemTransform targetT = target.ALPAOOKFIEE;
                if (shipT == null || targetT == null) return false;
                Vector3d sp = shipT.Position;
                Vector3d tp = targetT.Position;
                double dx = tp.x - sp.x;
                double dy = tp.y - sp.y;
                double dz = tp.z - sp.z;
                double distSq = dx * dx + dy * dy + dz * dz;
                double range = (double)s_range;
                if (range <= 0.0) return false;
                if (distSq > range * range) return false;
                double dist = Math.Sqrt(distSq);
                if (dist < 0.001) return true; // on top of the ship: inside
                // Aim direction in sim space: ship rotation * sweep rotation.
                // Note the pitch sign: Euler(+pitch, yaw, 0) * forward points
                // DOWN for positive pitch (R_x(+t) takes +Z toward -Y), so
                // the pivot uses Euler(-pitch, yaw, 0) - pitch here is the
                // elevation angle, positive = up. ApplyPivotRotation uses
                // the same rotation, so the trigger and the math agree.
                Quaternion shipRot = shipT.Rotation;
                Quaternion pivotRot = Quaternion.Euler(-s_pitchDeg, s_yawDeg, 0f);
                Vector3 aimV = shipRot * (pivotRot * Vector3.forward);
                double ax = aimV.x;
                double ay = aimV.y;
                double az = aimV.z;
                double al = Math.Sqrt(ax * ax + ay * ay + az * az);
                if (al < 0.0001) return false;
                ax /= al; ay /= al; az /= al;
                double z = dx * ax + dy * ay + dz * az;
                if (z < 0.0) return false; // behind the tip
                if (z > range) return false;
                double radialSq = distSq - z * z;
                double radial = radialSq > 0.0 ? Math.Sqrt(radialSq) : 0.0;
                double scale = range / (double)MeshLength;
                double meshZ = z / scale;
                double allowed = (double)ProfileRadius((float)meshZ) * scale;
                allowed += BodyRadius(target); // target's own size
                return radial <= allowed;
            }
            catch { return false; }
        }

        // v0.1.9: the full fire-validity check. CanFire includes range,
        // the cooldown between shots, power, energy, and the gate itself
        // (IsTargetInCone), so it is the real "would a shot go now"
        // answer. Green is gated on it: green only when fire would
        // happen. Fail open to the math on any error, so a CanFire
        // failure never kills the cone.
        private static bool CanFireNow()
        {
            try
            {
                if (s_client == null) return false;
                return s_client.CanFire();
            }
            catch { return true; }
        }

        // ---- manager seeding (v0.1.1) ----

        // Creates the sweep manager if it does not exist yet: a
        // persistent root GO (DontDestroyOnLoad) so its tick runs from
        // game load, across scene loads, and arms the gate the moment
        // a BeamWeaponClient exists (mission running). v0.1.0 created
        // the manager only inside EnsureBuilt, which is only reached
        // from the IsTargetInCone prefix (or the tick, which needs the
        // manager) - so the cone never built until the first shot.
        // Called from the plugin Awake (seed at load) and from
        // EnsureBuilt (fallback if the load-time creation failed).
        internal static void EnsureManager()
        {
            if (s_managerGo != null) return;
            try
            {
                GameObject mgr = new GameObject("PhaserConeManager");
                UnityEngine.Object.DontDestroyOnLoad(mgr);
                mgr.AddComponent<PhaserConeManager>();
                s_managerGo = mgr;
            }
            catch (Exception e)
            {
                PhaserPlugin.Write("MANAGER create failed (" + e.GetType().Name + ": " + e.Message + "); cone falls back to the v0.1.0 seed (first shot)");
            }
        }

        // One fresnel clone of the pretty mesh (per-vertex colours,
        // white init). The caller owns the returned Mesh.
        private static Mesh MakeFresnelClone(Mesh pretty)
        {
            try
            {
                Mesh fresnel = new Mesh();
                fresnel.name = "PhaserCone_Fresnel";
                fresnel.hideFlags = HideFlags.DontSave;
                fresnel.vertices = pretty.vertices;
                Vector3[] srcN = pretty.normals;
                if (srcN != null && srcN.Length == pretty.vertexCount) fresnel.normals = srcN;
                fresnel.uv = pretty.uv;
                Color[] initCols = new Color[pretty.vertexCount];
                for (int i = 0; i < initCols.Length; i++) initCols[i] = Color.white;
                fresnel.colors = initCols;
                fresnel.subMeshCount = 1;
                fresnel.SetTriangles(pretty.GetTriangles(0), 0);
                fresnel.RecalculateBounds();
                if (fresnel.normals == null || fresnel.normals.Length != fresnel.vertexCount)
                {
                    try { fresnel.RecalculateNormals(); } catch { } // normals are copied from the pretty mesh above; recalculation only covers a mesh without them.
                }
                return fresnel;
            }
            catch
            {
                return null;
            }
        }

        // ---- build ----

        // Builds the cone (trigger + manager + render if the map is up).
        // Called lazily from the IsTargetInCone prefix and from the tick.
        // Returns true when the trigger exists and the sweep can run.
        internal static bool EnsureBuilt(BeamWeaponClient client)
        {
            if (s_built) return true;
            if (!PhaserPlugin.Enabled()) return false;
            try
            {
                // Player ship GameObject: from the client, else Bridge.
                GameObject shipGo = null;
                string shipPath = "?";
                object ship = (client != null) ? GetShip(client) : null;
                if (ship != null) shipGo = ShipGameObject(ship);
                if (shipGo != null) shipPath = "client ship";
                if (shipGo == null)
                {
                    try
                    {
                        if (Bridge.Instance != null && Bridge.Instance.FMDNNFLLMMN != null)
                        {
                            Component c = Bridge.Instance.FMDNNFLLMMN as Component;
                            if (c != null) { shipGo = c.gameObject; shipPath = "Bridge.Instance ship"; }
                        }
                    }
                    catch { } // each ship lookup is a fallback; failure falls through to the next source.
                }
                if (shipGo == null && client != null)
                {
                    // Last resort: the client's own transform root.
                    try
                    {
                        Transform t = client.transform;
                        while (t != null && t.parent != null) t = t.parent;
                        if (t != null) { shipGo = t.gameObject; shipPath = "client transform root"; }
                    }
                    catch { } // no ship from any source logs BUILD FAILED once below; the cone retries.
                }
                if (shipGo == null)
                {
                    if (!s_buildFailedLogged)
                    {
                        s_buildFailedLogged = true;
                        PhaserPlugin.Write("BUILD FAILED: player ship GameObject not found; cone not built (stock phasers, will retry)");
                    }
                    return false;
                }
                s_shipGo = shipGo;

                // Meshes.
                int prettyTris;
                Mesh pretty = LoadConeMesh("phaser cone.obj", out prettyTris);
                int trigTris;
                Mesh trig = LoadConeMesh("phaser cone-252.obj", out trigTris);
                if (pretty == null || trig == null)
                {
                    if (!s_buildFailedLogged)
                    {
                        s_buildFailedLogged = true;
                        PhaserPlugin.Write("BUILD FAILED: mesh load failed (pretty=" + (pretty == null ? "null" : prettyTris.ToString()) + ", trigger=" + (trig == null ? "null" : trigTris.ToString()) + "); cone not built (stock phasers, will retry)");
                    }
                    return false;
                }
                if (trigTris > 255)
                {
                    // Convex MeshCollider cap: refuse the trigger mesh,
                    // run math-only (loud log, not a silent fallback).
                    s_triggerFailed = true;
                    PhaserPlugin.Write("BUILD WARNING: trigger mesh has " + trigTris + " tris (convex cap 255) - trigger collider NOT built, math check is the sole gate");
                    trig = null;
                }
                // Fresnel clones of the pretty mesh (per-vertex colours),
                // one per render copy: each copy needs its OWN clone so
                // the view-dependent alpha is computed per copy from its
                // own transform (a shared mesh would show the tac copy's
                // alpha on the helm map).
                if (s_tacRender == null) s_tacRender = new RenderCopy { rootName = "Flight3D_TacSphereMap", station = "tac" };
                if (s_helmRender == null) s_helmRender = new RenderCopy { rootName = "Flight3D_SphereMap", station = "helm" };
                s_tacRender.mesh = MakeFresnelClone(pretty);
                s_helmRender.mesh = MakeFresnelClone(pretty);
                if (s_tacRender.mesh == null || s_helmRender.mesh == null)
                {
                    if (!s_buildFailedLogged)
                    {
                        s_buildFailedLogged = true;
                        PhaserPlugin.Write("BUILD FAILED: fresnel clone failed; cone not built (stock phasers, will retry)");
                    }
                    return false;
                }
                s_triggerMesh = trig;
                // The source pretty mesh is only needed for the clones.
                try { UnityEngine.Object.Destroy(pretty); } catch { } // best-effort cleanup; the source mesh is only needed for the clones.

                // Material (own, Sprites/Default - vertex colour carries
                // hue + fresnel alpha, same as the anomaly).
                s_coneMat = MakeConeMaterial();

                // Manager (drives the sweep). Persistent root GO
                // (DontDestroyOnLoad), seeded at load by the plugin;
                // this is the fallback if that creation failed. It is
                // NOT a child of the ship any more (v0.1.1): a ship
                // child dies with the ship on mission end, and the
                // tick is what re-arms and rebuilds for the next
                // mission, so the manager must outlive the mission.
                // Mission end is detected by the tick (no client) which
                // resets the cone state; the manager itself stays alive.
                EnsureManager();

                // Trigger copy: root (at the ship) -> pivot (sweep yaw/pitch)
                // -> mesh (tip at the pivot, -90 deg about X, forward +Z).
                s_triggerRootGo = new GameObject("PhaserConeTrigger");
                s_triggerRootGo.transform.SetParent(shipGo.transform, false);
                s_triggerRootGo.transform.localPosition = Vector3.zero;
                s_triggerRootGo.transform.localRotation = Quaternion.identity;
                s_triggerRootGo.transform.localScale = Vector3.one;
                Rigidbody rb = s_triggerRootGo.AddComponent<Rigidbody>();
                rb.isKinematic = true;
                rb.useGravity = false;
                s_triggerPivotGo = new GameObject("PhaserConePivot");
                s_triggerPivotGo.transform.SetParent(s_triggerRootGo.transform, false);
                s_triggerPivotGo.transform.localPosition = Vector3.zero;
                s_triggerPivotGo.transform.localRotation = Quaternion.identity;
                s_triggerPivotGo.transform.localScale = Vector3.one;
                GameObject trigMeshGo = new GameObject("PhaserConeTriggerMesh");
                trigMeshGo.transform.SetParent(s_triggerPivotGo.transform, false);
                trigMeshGo.transform.localPosition = Vector3.zero;
                trigMeshGo.transform.localRotation = Quaternion.Euler(-90f, 0f, 0f);
                trigMeshGo.transform.localScale = Vector3.one;
                if (trig != null)
                {
                    MeshCollider mc = trigMeshGo.AddComponent<MeshCollider>();
                    mc.sharedMesh = trig;
                    mc.convex = true;
                    mc.isTrigger = true;
                }
                s_triggerRootGo.AddComponent<PhaserConeTrigger>();

                // Render copies on the tactical + helm maps (if the maps
                // are up; the tick retries until they appear).
                ResolveNavMaps();
                BuildRender(s_tacRender);
                BuildRender(s_helmRender);

                // Read the live range BEFORE the first ApplyScale (the
                // default 20000 would be wrong at low pips).
                try { if (client != null) s_range = client.KIHLKOCHIEI; } catch { } // a stale client throws; the default range stands until the client is valid.
                if (s_range <= 0f) s_range = 20000f;
                ApplyScale();
                s_built = true;
                s_buildFailedLogged = false;
                PhaserPlugin.Write("START cone built | ship GO '" + shipGo.name + "' via " + shipPath
                    + " | pretty " + pretty.vertexCount + " verts / " + prettyTris + " tris"
                    + " | trigger " + (trig == null ? "NONE (math-only)" : trig.vertexCount + " verts / " + trigTris + " tris")
                    + " | tip offset baked -0.979 Y, rot -90 deg X"
                    + " | unity 1 unit = 10 sim units (trigger length = range/10)"
                    + " | render tac " + (s_tacRender.rootGo != null ? "Flight3D_TacSphereMap" : "PENDING (map not up)")
                    + " | render helm " + (s_helmRender.rootGo != null ? "Flight3D_SphereMap" : "PENDING (map not up)")
                    + " | render +180 deg yaw, tip at nose +0.0198 m, length from WorldToNavMap curve"
                    + " | gate " + PhaserRoomGate.ReadF3DText() + " | " + PhaserRoomGate.RoomDiagnostics());
                // v0.1.7: log the trigger's parent chain, so the log
                // alone confirms the trigger lives in world space on
                // the ship (not a stale static copy).
                try
                {
                    PhaserPlugin.Write("TRIGGER root parent='" + GoPath(s_triggerRootGo) + "'"
                        + " pivot localRot=" + (s_triggerPivotGo != null ? s_triggerPivotGo.transform.localRotation.ToString() : "?")
                        + " mesh localRot=" + (s_triggerPivotGo != null && s_triggerPivotGo.transform.childCount > 0 ? s_triggerPivotGo.transform.GetChild(0).localRotation.ToString() : "?"));
                }
                catch { } // logging only: a stale transform must not fail the build.
                return true;
            }
            catch (Exception e)
            {
                PhaserPlugin.Write("BUILD FAILED (" + e.GetType().Name + ": " + e.Message + "); cone not built (stock phasers, will retry)");
                return false;
            }
        }

        // Render copy on one sphere root (tactical or helm). Returns
        // true when built. The copy's fresnel mesh is its own clone
        // (built in EnsureBuilt); this only parents it under the root.
        private static bool BuildRender(RenderCopy copy)
        {
            if (copy == null) return false;
            if (copy.rootGo != null) return true;
            if (copy.mesh == null || s_coneMat == null) return false;
            // v0.1.11: GameObject.Find scans the scene by name, and the
            // tick retries this every frame while the map root is still
            // missing. Retry at 1 Hz instead; the maps are normally up
            // on the first try, so this only slows a late map's cone
            // by up to a second.
            if (Time.time - copy.lastBuildTry < RenderBuildRetryS) return false;
            copy.lastBuildTry = Time.time;
            try
            {
                GameObject root = GameObject.Find(copy.rootName);
                if (root == null) return false;
                copy.rootGo = new GameObject("PhaserConeRender");
                copy.rootGo.transform.SetParent(root.transform, false);
                copy.rootGo.transform.localPosition = Vector3.zero;
                copy.rootGo.transform.localRotation = Quaternion.identity;
                copy.rootGo.transform.localScale = Vector3.one;
                copy.pivotGo = new GameObject("PhaserConeRenderPivot");
                copy.pivotGo.transform.SetParent(copy.rootGo.transform, false);
                copy.pivotGo.transform.localPosition = Vector3.zero;
                copy.pivotGo.transform.localRotation = Quaternion.identity;
                copy.pivotGo.transform.localScale = Vector3.one;
                GameObject meshGo = new GameObject("PhaserConeRenderMesh");
                meshGo.transform.SetParent(copy.pivotGo.transform, false);
                // Tip at the ship's nose (+0.0198 m along the aim, in the
                // pivot's frame so it follows the slew); the scale in
                // ApplyScale makes the far end land at the range point.
                meshGo.transform.localPosition = new Vector3(0f, 0f, ConeNoseOffsetM);
                meshGo.transform.localRotation = Quaternion.Euler(-90f, 0f, 0f);
                meshGo.transform.localScale = Vector3.one;
                copy.meshGo = meshGo;
                MeshFilter mf = meshGo.AddComponent<MeshFilter>();
                mf.sharedMesh = copy.mesh;
                copy.filter = mf;
                MeshRenderer mr = meshGo.AddComponent<MeshRenderer>();
                mr.sharedMaterial = s_coneMat;
                try { mr.lightmapIndex = -1; } catch { } // optional: not every Unity 5.4 renderer exposes lightmapIndex.
                copy.verts = copy.mesh.vertices;
                copy.normals = copy.mesh.normals;
                copy.colours = new Color[copy.mesh.vertexCount];
                for (int i = 0; i < copy.colours.Length; i++) copy.colours[i] = Color.white;
                copy.lastHue = s_hue; // v0.1.4: first upload carries the current hue
                copy.lastUpdate = -1f;
                ApplyScale();
                ApplyPivotRotation();
                PhaserPlugin.Write("RENDER built on " + copy.rootName + " (" + copy.station + ": dead-ahead = root -Z, cone +180 deg yaw, tip at nose +0.0198 m, length from WorldToNavMap curve)");
                return true;
            }
            catch (Exception e)
            {
                PhaserPlugin.Write("RENDER build failed (" + copy.station + ", " + e.GetType().Name + ": " + e.Message + "); trigger still works, render retried next tick");
                copy.rootGo = null;
                copy.pivotGo = null;
                copy.meshGo = null;
                copy.filter = null;
                return false;
            }
        }

        private static Material MakeConeMaterial()
        {
            try
            {
                Shader found = null;
                try { found = Shader.Find("Sprites/Default"); } catch { found = null; }
                if (found == null)
                {
                    PhaserPlugin.Write("MATERIAL: shader 'Sprites/Default' NOT in build; render copy cannot be built");
                    return null;
                }
                Material m = new Material(found);
                m.name = "PhaserCone";
                m.hideFlags = HideFlags.DontSave;
                // Each material tweak below is optional: a rejected
                // property keeps its default, so failures are swallowed.
                bool hasColor = false;
                try { hasColor = m.HasProperty("_Color"); } catch { hasColor = false; }
                if (hasColor)
                {
                    try { m.SetColor("_Color", Color.white); } catch { }
                }
                try { if (m.HasProperty("_ZWrite")) m.SetInt("_ZWrite", 0); } catch { }
                try { if (m.HasProperty("_SrcBlend")) m.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha); } catch { }
                try { if (m.HasProperty("_DstBlend")) m.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha); } catch { }
                try { m.renderQueue = ConeRenderQueue; } catch { }
                return m;
            }
            catch (Exception e)
            {
                PhaserPlugin.Write("MATERIAL build failed (" + e.GetType().Name + ": " + e.Message + ")");
                return null;
            }
        }

        // Applies the current range to the trigger + both render copies'
        // scales. Trigger: world scale, range/10 (unchanged). Render:
        // the length comes from the game's own WorldToNavMap curve for
        // the copy's station (mapLength = curve(range) x 0.20 m), minus
        // the nose offset (the tip sits at the nose, the far end lands
        // exactly at the range point) - NOT the old linear
        // range x 0.20/45000, which fell ~23% short at 20 km.
        private static void ApplyScale()
        {
            try
            {
                float range = s_range;
                if (range <= 0f) range = 20000f;
                float worldScale = (range * UnityPerSim) / MeshLength;
                if (s_triggerPivotGo != null)
                {
                    Transform meshT = s_triggerPivotGo.transform.childCount > 0 ? s_triggerPivotGo.transform.GetChild(0) : null;
                    if (meshT != null) meshT.localScale = new Vector3(worldScale, worldScale, worldScale);
                }
                ApplyRenderScale(s_tacRender, range);
                ApplyRenderScale(s_helmRender, range);
            }
            catch { } // a failed scene write must not break the tick; the scale is retried on the next range or zoom change.
        }

        private static void ApplyRenderScale(RenderCopy copy, float range)
        {
            try
            {
                if (copy == null || copy.meshGo == null) return;
                float curve = CurveAt(range, copy.nav);
                copy.lastCurve = curve;
                float mapLength = curve * SphereRadiusM;
                float coneLength = mapLength - ConeNoseOffsetM;
                if (coneLength < 0.001f) coneLength = 0.001f;
                float mapScale = (coneLength / MeshLength) * ConeSizeFactor;
                copy.meshGo.transform.localScale = new Vector3(mapScale, mapScale, mapScale);
            }
            catch { } // a failed scene write must not break the tick; the scale is retried on the next range or zoom change.
        }

        private static void ApplyPivotRotation()
        {
            try
            {
                // Trigger + math (ship space): Euler(-pitch, yaw, 0)
                // points the cone forward +Z. -pitch: Euler(+pitch, yaw,
                // 0) points the cone down for positive pitch; the
                // elevation angle needs -pitch.
                Quaternion r = Quaternion.Euler(-s_pitchDeg, s_yawDeg, 0f);
                if (s_triggerPivotGo != null) s_triggerPivotGo.transform.localRotation = r;
                // Render (map space): dead-ahead is root -Z, so the
                // render pivot adds 180 deg yaw (v0.1.1 pointed the
                // cone backwards). R_y(180) composed with the sweep
                // keeps pitch-up as pitch-up (the Y component survives
                // the Y rotation).
                Quaternion rr = Quaternion.Euler(-s_pitchDeg, s_yawDeg + 180f, 0f);
                if (s_tacRender != null && s_tacRender.pivotGo != null) s_tacRender.pivotGo.transform.localRotation = rr;
                if (s_helmRender != null && s_helmRender.pivotGo != null) s_helmRender.pivotGo.transform.localRotation = rr;
            }
            catch { } // a failed scene write must not break the tick; the rotation is retried whenever the aim moves.
        }

        // ---- gate (called from the IsTargetInCone prefix) ----

        // Returns true to run the stock method, false to use __result.
        internal static bool Gate(BeamWeaponClient client, HOLJLCLENCA target, ref bool result)
        {
            try
            {
                if (!PhaserPlugin.Enabled()) return true;
                PhaserRoomGate.Arm();
                if (!PhaserRoomGate.BehaviorAllowed())
                {
                    if (!s_gateOffLogged)
                    {
                        s_gateOffLogged = true;
                        PhaserPlugin.Write("GATE stock: F3D/host gate off (F3D=" + PhaserRoomGate.ReadF3DText() + "); phasers stock until the toggle is on");
                    }
                    return true;
                }
                s_gateOffLogged = false;
                if (client == null || target == null) return true;
                object ship = GetShip(client);
                if (ship == null || !IsPlayerShip(ship))
                {
                    if (!s_notPlayerLogged)
                    {
                        s_notPlayerLogged = true;
                        PhaserPlugin.Write("GATE stock: IsTargetInCone for a non-player ship; cone is player-only");
                    }
                    return true;
                }
                s_notPlayerLogged = false;
                if (!EnsureBuilt(client)) return true; // fail open to stock
                bool math = MathInside(client, target);
                bool verdict = math;
                string winner = "math";
                // v0.1.4: the trigger's fresh report for THIS target,
                // used twice - as the gate when UseTriggerAsGate is on,
                // and as the independent confirmation either way. The
                // report is fresh while the target overlaps the trigger
                // (OnTriggerStay refreshes it every physics frame) and
                // for 1 s after an exit (NoteTrigger timestamps exits
                // too, so outside-agreement counts as well).
                bool triggerFresh = false;
                bool triggerSays = false;
                if (!s_triggerFailed)
                {
                    SectorBody want = target as SectorBody;
                    if (want != null && s_triggerBody != null && object.ReferenceEquals(s_triggerBody, want) && (Time.time - s_triggerLastSeen) < 1.0f)
                    {
                        triggerFresh = true;
                        triggerSays = s_triggerInside;
                    }
                }
                if (PhaserPlugin.UseTriggerAsGate() && triggerFresh)
                {
                    // Trigger-primary mode: the trigger decides when it
                    // has a fresh report for the current target; the math
                    // is the fallback when it has not reported.
                    verdict = triggerSays;
                    winner = "trigger";
                }
                // v0.1.4: agree/mismatch now compare the trigger against
                // the math. Before this, verdict==math always when
                // UseTriggerAsGate was off, so agree just counted Gate
                // calls - and the 60 s heartbeat never fired inside the
                // short D5 engagement, so agree stayed 0 in the log.
                // No fresh trigger report: no comparison, no count.
                if (triggerFresh)
                {
                    if (triggerSays == math)
                    {
                        s_agreeCount++;
                    }
                    else
                    {
                        s_mismatchCount++;
                        PhaserPlugin.Write("MISMATCH target '" + BodyName(target) + "': trigger says " + triggerSays + ", math says " + math + " - " + winner + " wins (gate=" + verdict + ")");
                    }
                }
                s_lastVerdict = verdict;
                GateRanThisCall = true; // this CanFire call ran the gate (LogCanFire reads it)
                result = verdict;
                return false;
            }
            catch (Exception e)
            {
                PhaserPlugin.Write("GATE error (" + e.GetType().Name + ": " + e.Message + ") - stock phasers");
                return true;
            }
        }

        // ---- trigger callbacks ----

        // Called from PhaserConeTrigger OnTriggerEnter/Stay/Exit.
        // Only the CURRENT target counts; the player ship's own collider
        // and anything that is not a sector body are ignored.
        internal static void NoteTrigger(Collider other, bool isExit)
        {
            try
            {
                if (s_triggerFailed) return;
                if (other == null) return;
                if (s_target == null) return;
                SectorBody sb = null;
                try { sb = other.GetComponentInParent<SectorBody>(); } catch { sb = null; }
                if (sb == null) return;
                object ship = null;
                try
                {
                    if (Bridge.Instance != null) ship = Bridge.Instance.FMDNNFLLMMN;
                }
                catch { }
                if (ship != null)
                {
                    Component sc = ship as Component;
                    if (sc != null && sb.gameObject == sc.gameObject) return; // own ship
                }
                SectorBody want = s_target as SectorBody;
                if (want == null) return;
                if (!object.ReferenceEquals(sb, want)) return; // not the target
                if (isExit)
                {
                    if (s_triggerInside)
                    {
                        s_triggerInside = false;
                        // v0.1.4: an exit IS a fresh report (the trigger
                        // just told us the target left), so timestamp it
                        // - the gate can then count outside-agreement for
                        // ~1 s instead of going silent after every exit.
                        s_triggerLastSeen = Time.time;
                        PhaserPlugin.Write("TRIGGER exit target '" + BodyName(s_target) + "'");
                    }
                    return;
                }
                if (!s_triggerInside)
                {
                    s_triggerInside = true;
                    s_triggerBody = sb;
                    PhaserPlugin.Write("TRIGGER enter target '" + BodyName(s_target) + "'");
                }
                s_triggerLastSeen = Time.time;
            }
            catch { } // the trigger report is best-effort; the math check still gates fire without it.
        }

        // ---- bolt attribution (v0.1.7) ----

        // Polls live BeamTurretBolt objects every 0.5 s and logs each
        // NEW bolt once with its firing ship: PLAYER when the bolt's
        // firing ship is the player ship GO, ENEMY otherwise. This is
        // what proves the player's bolts fire when the cone is green
        // (the 203 flight log had 98 beam-ends lines but no
        // attribution). No new Harmony patch; the stock fire cycle is
        // untouched. Bolts live 5 s, so a 0.5 s poll cannot miss one.
        private static readonly List<Component> s_boltScan = new List<Component>();

        private static void PollBolts()
        {
            try
            {
                float now = Time.time;
                if (now - s_boltPollLast < 0.5f) return;
                s_boltPollLast = now;
                if (s_boltType == null && !s_boltTypeFailed)
                {
                    s_boltType = FindTypeByName("BeamTurretBolt");
                    if (s_boltType == null)
                    {
                        s_boltTypeFailed = true;
                        PhaserPlugin.Write("BOLT type BeamTurretBolt did not resolve - bolt attribution off");
                        return;
                    }
                }
                if (s_boltType == null) return;
                // The kept list of every bolt, filtered for the live ones
                // (SceneScan), not a whole-scene search twice a second.
                UnityEngine.Object[] live = null;
                try
                {
                    global::Flight3D.RollPatch.SceneScan.Active(s_boltType, 5f, s_boltScan);
                    live = s_boltScan.ToArray();
                }
                catch { live = null; }
                if (live == null) return;
                s_boltStillLive.Clear();
                foreach (UnityEngine.Object o in live)
                {
                    if (o == null) continue;
                    int id = 0;
                    try { id = o.GetInstanceID(); } catch { continue; }
                    s_boltStillLive.Add(id);
                    if (s_boltSeen.Contains(id)) continue;
                    s_boltSeen.Add(id);
                    string who = "?";
                    string shipName = "?";
                    try
                    {
                        Component bolt = o as Component;
                        if (bolt != null)
                        {
                            if (s_pBoltFireShip == null && s_fBoltFireShip == null)
                            {
                                PropertyInfo p; FieldInfo f; Type decl;
                                if (FindMember(bolt.GetType(), "CICJEEAADBB", out p, out f, out decl))
                                { s_pBoltFireShip = p; s_fBoltFireShip = f; }
                            }
                            if (s_pBoltFireShip != null || s_fBoltFireShip != null)
                            {
                                object fs = ReadMember(s_pBoltFireShip, s_fBoltFireShip, bolt);
                                Component fc = fs as Component;
                                if (fc != null && fc.gameObject != null)
                                {
                                    shipName = fc.gameObject.name;
                                    GameObject playerGo = s_shipGo;
                                    if (playerGo == null)
                                    {
                                        // Cone not built yet: resolve the
                                        // player ship from Bridge instead.
                                        try
                                        {
                                            if (Bridge.Instance != null && Bridge.Instance.FMDNNFLLMMN != null)
                                            {
                                                Component bc = Bridge.Instance.FMDNNFLLMMN as Component;
                                                if (bc != null) playerGo = bc.gameObject;
                                            }
                                        }
                                        catch { } // best-effort: without the player ship the bolt logs as enemy (attribution only, never the fire decision).
                                    }
                                    who = (playerGo != null && object.ReferenceEquals(fc.gameObject, playerGo)) ? "player" : "enemy";
                                }
                            }
                        }
                    }
                    catch { } // diagnostic only: an unreadable bolt still logs, with an unknown ship.
                    PhaserPlugin.Write("BOLT " + who + " ship='" + shipName + "' locked=" + s_locked + " target='" + s_targetName + "'");
                }
                // Prune bolts that despawned, so the seen set stays bounded.
                s_boltSeen.IntersectWith(s_boltStillLive);
            }
            catch { } // bolt attribution is diagnostic only; a failed poll is retried in 0.5 s and the game is unaffected.
        }

        // Resolves a type by name across the loaded assemblies (the
        // game types live in Assembly-CSharp; Type.GetType needs the
        // assembly-qualified name). Returns null when not found.
        private static Type FindTypeByName(string name)
        {
            try
            {
                foreach (Assembly a in AppDomain.CurrentDomain.GetAssemblies())
                {
                    Type t = null;
                    try { t = a.GetType(name); } catch { t = null; }
                    if (t != null) return t;
                }
            }
            catch { }
            return null;
        }

        // Full hierarchy path of a GameObject ("A/B/C"), for the
        // TRIGGER parent log.
        private static string GoPath(GameObject go)
        {
            try
            {
                if (go == null) return "?";
                string path = go.name;
                Transform t = go.transform.parent;
                while (t != null)
                {
                    path = t.gameObject.name + "/" + path;
                    t = t.parent;
                }
                return path;
            }
            catch { return "?"; }
        }

        // Hides/shows one render copy (gate off = hidden, gate on = shown).
        private static void SetRenderActive(RenderCopy copy, bool active)
        {
            try
            {
                if (copy == null || copy.rootGo == null) return;
                if (copy.rootGo.activeSelf != active) copy.rootGo.SetActive(active);
            }
            catch { }
        }

        // "curve=0.546 len=0.1092 m" for the SCALE log, per copy.
        private static string CurveLenStr(RenderCopy copy)
        {
            try
            {
                if (copy == null) return "?";
                float curve = copy.lastCurve;
                if (curve < 0f) curve = CurveAt(s_range, copy.nav);
                return "curve=" + curve.ToString("F3") + " len=" + (curve * SphereRadiusM).ToString("F4") + " m";
            }
            catch { return "?"; }
        }

        // ---- tick (called from PhaserConeManager.Update) ----

        internal static void Tick()
        {
            try
            {
                if (!PhaserPlugin.Enabled())
                {
                    // Keep the manager alive (ResetCone, not Teardown):
                    // re-enabling the config rebuilds the cone with no
                    // firing. A full teardown would stop the tick and
                    // the cone could never come back until a shot.
                    if (s_built) ResetCone("disabled in config");
                    return;
                }
                // Find the local player's BeamWeaponClient (cached, slow retry).
                if (s_client == null)
                {
                    // Toggle OFF: no cone to build, so no whole-scene scan
                    // for the ship's phasers every second (menus, lobby
                    // and every toggle-OFF mission). Flight3D.Enabled is a
                    // plain flag: it touches no Photon type.
                    if (!global::Flight3D.RollPatch.Flight3D.Enabled)
                    {
                        if (s_built) ResetCone("3D MOVEMENT off");
                        return;
                    }
                    if (Time.time - s_clientFindLast < 1f) return;
                    s_clientFindLast = Time.time;
                    s_client = FindLocalClient();
                    if (s_client == null)
                    {
                        // v0.1.1: the manager outlives the mission now,
                        // so a missing client with built state means the
                        // mission ended (ship despawned). Reset the cone
                        // state; the manager stays alive and rebuilds
                        // for the next mission.
                        if (s_built) ResetCone("no BeamWeaponClient - mission ended");
                        return;
                    }
                }
                if (!PhaserRoomGate.IsArmed()) PhaserRoomGate.Arm();
                if (!PhaserRoomGate.BehaviorAllowed())
                {
                    SetRenderActive(s_tacRender, false);
                    SetRenderActive(s_helmRender, false);
                    return;
                }
                SetRenderActive(s_tacRender, true);
                SetRenderActive(s_helmRender, true);

                // Target + range, live from the client.
                HOLJLCLENCA target = null;
                float range = s_range;
                try { target = s_client.KPLNDEOBNNJ; } catch { target = null; }
                try { range = s_client.KIHLKOCHIEI; } catch { } // a stale client throws; the last range stands.
                if (range > 0f && range != s_range)
                {
                    int pips = ReadPips(GetShip(s_client));
                    s_range = range;
                    ApplyScale();
                    if (Mathf.Abs(range - s_lastScaleRange) > 1f || pips != s_lastPips)
                    {
                        s_lastScaleRange = range;
                        s_lastPips = pips;
                        PhaserPlugin.Write("SCALE pips=" + (pips < 0 ? "?" : pips.ToString()) + " range=" + (range / 1000f).ToString("F1") + " km"
                            + " worldLen=" + (range * UnityPerSim).ToString("F0") + " units (scale x" + ((range * UnityPerSim) / MeshLength).ToString("F0") + ")"
                            + " mapLen tac=" + CurveLenStr(s_tacRender) + " helm=" + CurveLenStr(s_helmRender)
                            + " (curve, not linear " + (range * MapScaleM).ToString("F4") + " m)");
                    }
                }

                // v0.1.6: zoom moves the WorldToNavMap curve without
                // changing the range, so the cone would sit at the old
                // size until the next range change. Re-scale when either
                // station's curve has moved (0.5 s cadence; the curve is
                // zoom-aware per station, proven by the 199 flight log:
                // tac and helm curves differ ~12.5% at the same range).
                if (Time.time - s_zoomCheckLast >= 0.5f)
                {
                    s_zoomCheckLast = Time.time;
                    float tacCurve = s_tacRender != null ? CurveAt(s_range, s_tacRender.nav) : -1f;
                    float helmCurve = s_helmRender != null ? CurveAt(s_range, s_helmRender.nav) : -1f;
                    bool zoomMoved = false;
                    if (s_tacRender != null && s_tacRender.lastCurve >= 0f && Mathf.Abs(tacCurve - s_tacRender.lastCurve) > 0.005f) zoomMoved = true;
                    if (s_helmRender != null && s_helmRender.lastCurve >= 0f && Mathf.Abs(helmCurve - s_helmRender.lastCurve) > 0.005f) zoomMoved = true;
                    if (zoomMoved)
                    {
                        ApplyScale();
                        if (Time.time - s_lastZoomLogAt >= 2f)
                        {
                            s_lastZoomLogAt = Time.time;
                            PhaserPlugin.Write("ZOOM curve moved (zoom changed): tac=" + tacCurve.ToString("F3") + " helm=" + helmCurve.ToString("F3")
                                + " range=" + (s_range / 1000f).ToString("F1") + " km mapLen tac=" + CurveLenStr(s_tacRender) + " helm=" + CurveLenStr(s_helmRender));
                        }
                    }
                }

                // v0.1.7: bolt attribution poll (0.5 s cadence, inside PollBolts).
                PollBolts();

                if (target != s_target)
                {
                    if (s_target != null && s_locked)
                        PhaserPlugin.Write("UNLOCK target '" + s_targetName + "' cleared");
                    s_target = target;
                    s_targetName = BodyName(target);
                    s_triggerInside = false;
                    s_triggerBody = null;
                    s_slewMoving = false; // v0.1.5: new target starts a fresh eased move
                    if (target != null)
                    {
                        s_desiredYawDeg = 0f;
                        s_desiredPitchDeg = 0f;
                        s_lastReaim = -10f; // re-aim immediately
                        s_desiredSnap = true; // v0.1.4: first re-aim snaps to the new target
                        PhaserPlugin.Write("SWEEP target '" + s_targetName + "' selected; cone slewing from yaw " + s_yawDeg.ToString("F1") + " pitch " + s_pitchDeg.ToString("F1"));
                    }
                    else
                    {
                        s_desiredYawDeg = 0f;
                        s_desiredPitchDeg = 0f;
                    }
                }

                if (!s_built)
                {
                    if (!EnsureBuilt(s_client)) return;
                }
                if ((s_tacRender != null && s_tacRender.nav == null) || (s_helmRender != null && s_helmRender.nav == null)) ResolveNavMaps();
                if (s_tacRender != null && s_tacRender.rootGo == null) BuildRender(s_tacRender);
                if (s_helmRender != null && s_helmRender.rootGo == null) BuildRender(s_helmRender);

                // Re-aim the DESIRED bearing every 0.5 s from the target's
                // live position (a raycast-like update). The slew below runs
                // every frame toward the last desired bearing, slowly.
                float now = Time.time;
                if (s_target != null && now - s_lastReaim >= PhaserPlugin.ReaimIntervalS())
                {
                    s_lastReaim = now;
                    ComputeDesiredBearing();
                }
                else if (s_target == null)
                {
                    s_desiredYawDeg = 0f;
                    s_desiredPitchDeg = 0f;
                    s_targetDistSim = 0f;
                }

                // Slew toward the desired bearing with ease in/out (v0.1.5):
                // ease in ramps the rate up over the first 0.4 s of a move
                // (from rest, or after a target change) and ease out ramps
                // it down over the last 8 deg, so the cone accelerates and
                // decelerates smoothly instead of moving at a constant
                // speed and stopping dead. A move in progress does not
                // re-ease: the desired drifts as the target maneuvers.
                float rate = PhaserPlugin.SweepRateDegPerSec();
                float dt = Time.deltaTime;
                if (dt > 0f && dt < 1f)
                {
                    float rem = Mathf.Max(Mathf.Abs(s_desiredYawDeg - s_yawDeg), Mathf.Abs(s_desiredPitchDeg - s_pitchDeg));
                    if (rem < 0.1f)
                    {
                        // Arrived: snap exactly and mark at rest so the next move eases in.
                        if (s_yawDeg != s_desiredYawDeg || s_pitchDeg != s_desiredPitchDeg)
                        {
                            s_yawDeg = s_desiredYawDeg;
                            s_pitchDeg = s_desiredPitchDeg;
                            ApplyPivotRotation();
                        }
                        s_slewMoving = false;
                    }
                    else
                    {
                        if (!s_slewMoving)
                        {
                            s_slewMoving = true;
                            s_slewT0 = Time.time;
                        }
                        float tIn = Mathf.Clamp01((Time.time - s_slewT0) / 0.4f);
                        float fIn = tIn * tIn * (3f - 2f * tIn);
                        float tOut = Mathf.Clamp01(rem / 8f);
                        float fOut = tOut * tOut * (3f - 2f * tOut);
                        if (fOut < 0.2f) fOut = 0.2f;
                        float step = rate * fIn * fOut * dt;
                        float ny = Mathf.MoveTowards(s_yawDeg, s_desiredYawDeg, step);
                        float np = Mathf.MoveTowards(s_pitchDeg, s_desiredPitchDeg, step);
                        if (ny != s_yawDeg || np != s_pitchDeg)
                        {
                            s_yawDeg = ny;
                            s_pitchDeg = np;
                            ApplyPivotRotation();
                        }
                    }
                }

                // Lock state from the CURRENT aim (fire as soon as the
                // target is inside the cone - no waiting for alignment).
                // v0.1.9: green means fire would happen, not just "inside
                // the cone volume". MathInside alone is looser than the
                // real fire condition: CanFire also requires range,
                // cooldown, power and energy (the stock checks that run
                // before IsTargetInCone), so the cone showed green while
                // a stock check (usually the cooldown between shots)
                // blocked the fire, typically with the target just
                // outside the cone's edge. CanFire is only called when
                // the math already says inside, so the extra call costs
                // nothing while sweeping.
                bool mathInside = (s_target != null) && MathInside(s_client, s_target);
                bool inside = mathInside ? CanFireNow() : false;
                if (inside != s_locked)
                {
                    s_locked = inside;
                    s_hue = inside ? ConeGreen : ConeOrange;
                    if (s_tacRender != null) s_tacRender.lastUpdate = -1f;
                    if (s_helmRender != null) s_helmRender.lastUpdate = -1f;
                    if (inside)
                        PhaserPlugin.Write("LOCK target '" + s_targetName + "' inside cone at yaw " + s_yawDeg.ToString("F1") + " pitch " + s_pitchDeg.ToString("F1") + " range " + (s_range / 1000f).ToString("F1") + " km - colour GREEN, FIRE enabled agree=" + s_agreeCount + " mismatch=" + s_mismatchCount);
                    else if (mathInside)
                        PhaserPlugin.Write("UNLOCK target '" + s_targetName + "' inside cone but CanFire false (stock block: cooldown/range/power/energy) - colour ORANGE, FIRE disabled");
                    else
                        PhaserPlugin.Write("UNLOCK target '" + s_targetName + "' left cone/range (yaw " + s_yawDeg.ToString("F1") + " pitch " + s_pitchDeg.ToString("F1") + ") - colour ORANGE, FIRE disabled");
                }

                UpdateFresnel();

                if (now - s_heartbeatLast >= HeartbeatIntervalS)
                {
                    s_heartbeatLast = now;
                    // v0.1.3: prove the cone reaches the selected target
                    // on the map - target map radius vs cone far-end
                    // radius. tgtMapR <= coneLen means the target sits
                    // inside the cone's length on the tac map.
                    string reach = "";
                    if (s_target != null && s_targetDistSim > 0f)
                    {
                        float tgtMapR = CurveAt(s_targetDistSim, s_tacRender != null ? s_tacRender.nav : null) * SphereRadiusM;
                        float coneLen = (s_tacRender != null && s_tacRender.lastCurve >= 0f) ? s_tacRender.lastCurve * SphereRadiusM : -1f;
                        reach = " tgtDist=" + (s_targetDistSim / 1000f).ToString("F1") + " km tgtMapR=" + tgtMapR.ToString("F4") + " m coneLen=" + (coneLen < 0f ? "?" : coneLen.ToString("F4") + " m");
                    }
                    PhaserPlugin.Write("HEARTBEAT state=" + (s_target == null ? "idle" : (s_locked ? "locked" : "sweeping"))
                        + " target='" + s_targetName + "' yaw=" + s_yawDeg.ToString("F1") + " pitch=" + s_pitchDeg.ToString("F1")
                        + " desiredYaw=" + s_desiredYawDeg.ToString("F1") + " desiredPitch=" + s_desiredPitchDeg.ToString("F1")
                        + " range=" + (s_range / 1000f).ToString("F1") + " km colour=" + (s_locked ? "green" : "orange")
                        + " triggerInside=" + s_triggerInside + " agree=" + s_agreeCount + " mismatch=" + s_mismatchCount + reach);
                }
            }
            catch (Exception e)
            {
                PhaserPlugin.Write("TICK error (" + e.GetType().Name + ": " + e.Message + ")");
            }
        }

        private static BeamWeaponClient FindLocalClient()
        {
            try
            {
                BeamWeaponClient[] all = UnityEngine.Object.FindObjectsOfType<BeamWeaponClient>();
                if (all == null || all.Length == 0) return null;
                if (all.Length == 1) return all[0];
                for (int i = 0; i < all.Length; i++)
                {
                    object ship = GetShip(all[i]);
                    if (ship != null && IsPlayerShip(ship)) return all[i];
                }
                return all[0];
            }
            catch { return null; }
        }

        // Desired bearing to the target in ship-local space, clamped to the
        // cone of influence (+/- envelope on yaw and pitch). The cone parks
        // at the limit when the target is outside the envelope.
        private static void ComputeDesiredBearing()
        {
            try
            {
                if (s_client == null || s_target == null) return;
                object ship = GetShip(s_client);
                if (ship == null) return;
                BaseSpacecraft bs = ship as BaseSpacecraft;
                if (bs == null) return;
                SystemTransform shipT = bs.ALPAOOKFIEE;
                SystemTransform targetT = s_target.ALPAOOKFIEE;
                if (shipT == null || targetT == null) return;
                Vector3d sp = shipT.Position;
                Vector3d tp = targetT.Position;
                Vector3 dir = new Vector3((float)(tp.x - sp.x), (float)(tp.y - sp.y), (float)(tp.z - sp.z));
                if (dir.sqrMagnitude < 0.0001f) return;
                // v0.1.3: keep the target distance for the heartbeat's
                // cone-reaches-target proof (tgtMapR vs coneLen).
                s_targetDistSim = dir.magnitude;
                dir.Normalize();
                Quaternion shipRot = shipT.Rotation;
                Vector3 local = Quaternion.Inverse(shipRot) * dir;
                float yaw = Mathf.Atan2(local.x, local.z) * Mathf.Rad2Deg;
                float pitch = Mathf.Asin(Mathf.Clamp(local.y, -1f, 1f)) * Mathf.Rad2Deg;
                float env = PhaserPlugin.EnvelopeDeg();
                float rawYaw = Mathf.Clamp(yaw, -env, env);
                float rawPitch = Mathf.Clamp(pitch, -env, env);
                // v0.1.4: smooth the desired bearing instead of snapping
                // it to the raw bearing every 0.5 s re-aim - the raw
                // bearing jumps as the target maneuvers, and the cone
                // chasing those jumps at full rate is the jitter Cleo
                // saw (FIRE yaw swung +27.5 to -29.3 in the 0.1.3
                // flight; the re-aim is 0.5 s, not 0.25 s). Halfway per
                // re-aim = time constant ~0.7 s. The first re-aim after
                // a target change snaps, so switching targets stays crisp.
                if (s_desiredSnap)
                {
                    s_desiredSnap = false;
                    s_desiredYawDeg = rawYaw;
                    s_desiredPitchDeg = rawPitch;
                }
                else
                {
                    s_desiredYawDeg = Mathf.Lerp(s_desiredYawDeg, rawYaw, DesiredSmoothAlpha);
                    s_desiredPitchDeg = Mathf.Lerp(s_desiredPitchDeg, rawPitch, DesiredSmoothAlpha);
                }
            }
            catch { } // a stale transform keeps the last desired bearing; the re-aim retries in 0.5 s.
        }

        // Per-vertex fresnel (RollPatch UpdateAnomalyFresnel pattern):
        // alpha = centre + (rim - centre) * pow(1 - |dot(N, V)|, power),
        // RGB = the current hue (orange/green). 10 Hz, change-only upload.
        // One pass per render copy (each has its own mesh clone and its
        // own view direction); values come from config (v0.1.2 defaults:
        // power 2.0, centre 0.08, rim 0.30 - the old 1.0/0.40/1.0
        // saturated the 1,788-tri mesh into fully opaque).
        private static void UpdateFresnel()
        {
            try
            {
                UpdateFresnelCopy(s_tacRender);
                UpdateFresnelCopy(s_helmRender);
            }
            catch (Exception e)
            {
                PhaserPlugin.Write("FRESNEL update failed (" + e.GetType().Name + ": " + e.Message + ")");
            }
        }

        private static void UpdateFresnelCopy(RenderCopy copy)
        {
            try
            {
                if (copy == null || copy.mesh == null || copy.filter == null || copy.verts == null || copy.normals == null || copy.colours == null) return;
                if (copy.verts.Length != copy.normals.Length || copy.colours.Length != copy.verts.Length) return;
                if (copy.lastUpdate >= 0f && Time.time - copy.lastUpdate < FresnelIntervalS) return;
                copy.lastUpdate = Time.time;
                if (s_fresnelCam == null)
                {
                    try { s_fresnelCam = Camera.main; } catch { s_fresnelCam = null; }
                }
                Camera cam = s_fresnelCam;
                if (cam == null) return;
                float power = PhaserPlugin.FresnelPower();
                float centre = PhaserPlugin.FresnelCentreAlpha();
                float rim = PhaserPlugin.FresnelRimAlpha();
                Vector3 camLocal = copy.filter.transform.InverseTransformPoint(cam.transform.position);
                float maxDelta = 0f;
                for (int i = 0; i < copy.verts.Length; i++)
                {
                    Vector3 toCam = camLocal - copy.verts[i];
                    float len = toCam.magnitude;
                    float f = 1f;
                    if (len > 0.0001f)
                    {
                        // v0.1.11: one reciprocal multiply instead of a
                        // Vector3 divide (three float divisions) per
                        // vertex. Same value within float rounding, far
                        // below the 0.02 upload threshold.
                        float invLen = 1f / len;
                        float d = Mathf.Abs(Vector3.Dot(copy.normals[i], toCam)) * invLen;
                        f = 1f - d;
                    }
                    // v0.1.10: x*x fast path for the default power 2.0
                    // (config default); any other power keeps Pow.
                    float alpha = centre + (rim - centre) * (power == 2f ? f * f : Mathf.Pow(f, power));
                    float delta = alpha - copy.colours[i].a;
                    if (delta < 0f) delta = -delta;
                    if (delta > maxDelta) maxDelta = delta;
                    copy.colours[i] = new Color(s_hue.r, s_hue.g, s_hue.b, alpha);
                }
                // v0.1.4: the upload was gated on ALPHA delta only, so
                // a hue change (orange->green on lock) with a static
                // view never uploaded - the CPU array went green but
                // the GPU kept the old orange vertex colours, and the
                // visible cone stayed orange while LOCK/FIRE said green
                // (the 0.1.3 flight). Force the upload when the hue
                // changed since the last upload, and log it - that line
                // is the proof the visible cone followed the lock.
                bool hueChanged = (copy.lastHue.r != s_hue.r || copy.lastHue.g != s_hue.g || copy.lastHue.b != s_hue.b);
                if (maxDelta > 0.02f || hueChanged)
                {
                    try { copy.mesh.colors = copy.colours; } catch { } // defensive: the upload cannot fail while the mesh is alive (lengths checked above); a destroyed mesh exits early on the next pass.
                    if (hueChanged)
                    {
                        copy.lastHue = s_hue;
                        PhaserPlugin.Write("FRESNEL hue " + (s_locked ? "green" : "orange") + " uploaded (" + copy.station + ")");
                    }
                }
                if (!copy.logged)
                {
                    copy.logged = true;
                    PhaserPlugin.Write("FRESNEL on (" + copy.station + "): per-vertex alpha from the view direction (Sprites/Default, centre " + centre.ToString("F2") + " -> rim " + rim.ToString("F2") + ", power " + power.ToString("F1") + "), hue " + (s_locked ? "green" : "orange") + ", " + copy.verts.Length + " verts, 10 Hz, change-only upload");
                }
            }
            catch (Exception e)
            {
                PhaserPlugin.Write("FRESNEL update failed (" + (copy != null ? copy.station : "?") + ", " + e.GetType().Name + ": " + e.Message + ")");
            }
        }

        // ---- fire logging (called from the patches) ----
        // Logging only: these must never throw back into the game's fire
        // path, so a logging failure is swallowed and the game continues.

        internal static void LogFirePress()
        {
            try
            {
                PhaserPlugin.Write("FIRE pressed target='" + s_targetName + "' locked=" + s_locked + " yaw=" + s_yawDeg.ToString("F1") + " pitch=" + s_pitchDeg.ToString("F1") + " range=" + (s_range / 1000f).ToString("F1") + " km colour=" + (s_locked ? "green" : "orange") + " triggerInside=" + s_triggerInside + " agree=" + s_agreeCount + " mismatch=" + s_mismatchCount);
            }
            catch { }
        }

        internal static void LogCanFire(BeamWeaponClient client, bool result)
        {
            try
            {
                if (client == null) return;
                HOLJLCLENCA target = null;
                try { target = client.KPLNDEOBNNJ; } catch { }
                if (target == null) return;
                bool rangeOk = false;
                try { rangeOk = client.IsTargetInRange(target); } catch { }
                // v0.1.2: s_lastVerdict is only meaningful when Gate ran
                // during THIS CanFire call (GateRanThisCall, reset by the
                // CanFire prefix). Before this fix the stale false blamed
                // the cone for stock blocks (e.g. cooldown) in the log.
                bool coneOk = s_lastVerdict;
                string why;
                if (result) why = "allowed";
                else if (!rangeOk) why = "blocked by RANGE";
                else if (GateRanThisCall && !coneOk) why = "blocked by CONE";
                // v0.1.4: the old label read like a cone block. It is
                // the stock fire cycle - CanFire is polled continuously
                // and returns false during the cooldown/power gap between
                // shots, short-circuiting before IsTargetInCone runs
                // (gateRan=False). The cone never blocked a shot here
                // (the 0.1.3 flight: 8 FIRE presses went through while
                // these False lines alternated with the True ones).
                else if (!GateRanThisCall) why = "blocked by stock (cooldown/power; cone not consulted this call, last cone verdict allowed)";
                else why = "blocked by stock (cooldown/power/warp/turret; cone allowed)";
                PhaserPlugin.Write("CANFIRE result=" + result + " (" + why + ") target='" + BodyName(target) + "' rangeOk=" + rangeOk + " coneOk=" + coneOk + " gateRan=" + GateRanThisCall + " locked=" + s_locked);
            }
            catch { }
        }

        // ---- teardown ----

        // Full teardown: destroys the manager GO too. Used by the
        // plugin OnDestroy and the manager OnDestroy.
        internal static void Teardown(string reason)
        {
            TeardownCore(reason, true);
        }

        // Mission-end / config-disable reset: destroys the trigger +
        // render copies and resets all cone state, but KEEPS the
        // manager GO alive so its tick can re-arm and rebuild for the
        // next mission (or on re-enable) with no firing. v0.1.1: the
        // manager is persistent, so a full teardown here would stop
        // the tick and the cone could never come back until a shot.
        internal static void ResetCone(string reason)
        {
            TeardownCore(reason, false);
        }

        private static void TeardownCore(string reason, bool destroyManager)
        {
            try
            {
                if (s_built || (s_tacRender != null && s_tacRender.rootGo != null) || (s_helmRender != null && s_helmRender.rootGo != null) || s_triggerRootGo != null || (destroyManager && s_managerGo != null))
                    PhaserPlugin.Write("TEARDOWN cone (" + reason + ")");
            }
            catch { }
            // Each destroy is best-effort: the object may already be
            // gone (mission end destroys the ship first); a failed
            // destroy must not abort the reset.
            try { if (destroyManager && s_managerGo != null) UnityEngine.Object.Destroy(s_managerGo); } catch { }
            try { if (s_triggerRootGo != null) UnityEngine.Object.Destroy(s_triggerRootGo); } catch { }
            try { if (s_tacRender != null && s_tacRender.rootGo != null) UnityEngine.Object.Destroy(s_tacRender.rootGo); } catch { }
            try { if (s_helmRender != null && s_helmRender.rootGo != null) UnityEngine.Object.Destroy(s_helmRender.rootGo); } catch { }
            try { if (s_tacRender != null && s_tacRender.mesh != null) UnityEngine.Object.Destroy(s_tacRender.mesh); } catch { }
            try { if (s_helmRender != null && s_helmRender.mesh != null) UnityEngine.Object.Destroy(s_helmRender.mesh); } catch { }
            try { if (s_triggerMesh != null) UnityEngine.Object.Destroy(s_triggerMesh); } catch { }
            try { if (s_coneMat != null) UnityEngine.Object.Destroy(s_coneMat); } catch { }
            s_built = false;
            s_buildFailedLogged = false;
            s_gateOffLogged = false;
            s_notPlayerLogged = false;
            s_getShipPropLogged = false;
            s_getShipWeaponLogged = false;
            s_getShipFieldLogged = false;
            s_getShipNullLogged = false;
            s_getShipOkLogged = false;
            s_curveMethodLogged = false;
            s_curveNavLogged = false;
            s_helmLateLogged = false;
            s_navLogged = false;
            s_navResolveLast = -100f;
            s_targetDistSim = 0f;
            s_shipGo = null;
            s_client = null;
            s_target = null;
            s_targetName = "?";
            s_range = 20000f;
            s_lastScaleRange = -1f;
            s_lastPips = -1;
            s_yawDeg = 0f;
            s_pitchDeg = 0f;
            s_desiredYawDeg = 0f;
            s_desiredPitchDeg = 0f;
            s_desiredSnap = false;
            s_lastReaim = -10f;
            s_slewMoving = false;
            s_slewT0 = 0f;
            s_locked = false;
            s_lastVerdict = false;
            s_hue = ConeOrange;
            s_triggerInside = false;
            s_triggerBody = null;
            s_triggerLastSeen = -100f;
            s_triggerFailed = false;
            s_mismatchCount = 0;
            s_agreeCount = 0;
            s_boltSeen.Clear();
            s_boltPollLast = -100f;
            s_triggerMesh = null;
            s_coneMat = null;
            if (destroyManager) s_managerGo = null;
            s_triggerRootGo = null;
            s_triggerPivotGo = null;
            if (s_tacRender != null)
            {
                s_tacRender.rootGo = null;
                s_tacRender.pivotGo = null;
                s_tacRender.meshGo = null;
                s_tacRender.filter = null;
                s_tacRender.mesh = null;
                s_tacRender.verts = null;
                s_tacRender.normals = null;
                s_tacRender.colours = null;
                s_tacRender.lastHue = ConeOrange;
                s_tacRender.lastUpdate = -1f;
                s_tacRender.logged = false;
                s_tacRender.nav = null;
                s_tacRender.lastCurve = -1f;
                s_tacRender.lastBuildTry = -100f;
            }
            if (s_helmRender != null)
            {
                s_helmRender.rootGo = null;
                s_helmRender.pivotGo = null;
                s_helmRender.meshGo = null;
                s_helmRender.filter = null;
                s_helmRender.mesh = null;
                s_helmRender.verts = null;
                s_helmRender.normals = null;
                s_helmRender.colours = null;
                s_helmRender.lastHue = ConeOrange;
                s_helmRender.lastUpdate = -1f;
                s_helmRender.logged = false;
                s_helmRender.nav = null;
                s_helmRender.lastCurve = -1f;
                s_helmRender.lastBuildTry = -100f;
            }
            GateRanThisCall = false;
            s_heartbeatLast = -100f;
            s_clientFindLast = -100f;
        }
    }

    // Drives PhaserCone.Tick every frame. Lives on the persistent
    // manager GO (a DontDestroyOnLoad root, seeded at load in v0.1.1),
    // NOT on the ship: the tick is what re-arms the gate and rebuilds
    // the cone for each mission, so the manager must outlive the
    // mission. Mission end is detected by the tick (no client), which
    // resets the cone state and keeps the manager alive.
    internal class PhaserConeManager : MonoBehaviour
    {
        void Update()
        {
            long __prof = global::Flight3D.RollPatch.Prof.Start();
            PhaserCone.Tick();
            global::Flight3D.RollPatch.Prof.Stop("phaser cone tick", __prof);
        }

        void OnDestroy()
        {
            PhaserCone.Teardown("manager destroyed (plugin unloading)");
        }
    }

    // The trigger listener on the trigger root GO. Reports the CURRENT
    // target entering / staying in / leaving the trigger volume.
    internal class PhaserConeTrigger : MonoBehaviour
    {
        void OnTriggerEnter(Collider other)
        {
            PhaserCone.NoteTrigger(other, false);
        }

        void OnTriggerStay(Collider other)
        {
            PhaserCone.NoteTrigger(other, false);
        }

        void OnTriggerExit(Collider other)
        {
            PhaserCone.NoteTrigger(other, true);
        }
    }
}
