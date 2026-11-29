// OriginalTrackPadDisplay - was RollPatch.dll v0.2.233 (rocky.stbc.flight3d.roll).
// Original trackpad heading display (heading-value rebuild fix).
// Gated by the F3D toggle (Flight3D.Enabled). Toggle off = vanilla, except the hotkey + ROLL rows (section 9).
// Merged into StbcRevival.dll (Revival 0.8.5); namespace and file name unchanged.
using System;
using System.Collections.Generic;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Flight3D.RollPatch
{

// The ORIGINAL Steering TrackPad's display (Cleo, 18 Nov 2026):
// toggle ON hides the elevation scrolling numbers (-60..60, inside
// ElevationMarks), the elevation readout graphic (spr_elevationMarks),
// the press glow (effects), the hover glow (spr_trackPad_glow) and the
// fade-in outer frame (sterring_outer) — SetActive(false) only, nothing
// destroyed, so toggle OFF restores every target to its recorded
// activeSelf and the original is fully vanilla again. Both Animators
// stay enabled; the puck's hold animation and the original steering
// are untouched. Deliberately kept: Heading Indicator, label_Heading
// (STEERING caption), spr_framing_elevation, the Selectable, the puck.
//
// The heading number (Heading Display, GO 995, TextMeshProUGUI) is kept
// white by a Harmony prefix on CanvasRenderer.SetMesh(Mesh) (installed
// in RollPatch.cs): at native submission, gated on toggle-ON and on the
// exact Heading Display renderer, the incoming mesh's vertex colors are
// whitened and the TMP source colors (m_fontColor32, vertex gradient,
// meshInfo colors) are restored to their at-rest white. The clip
// (xyPad_background hover/pressed/exit/hover_idle) animates exactly
// m_fontColor.r/g/b on Heading Display and nothing else — there is no
// unpinned channel; submission is the final choke point.
internal static class OriginalTrackPadDisplay
{
    private const string TrackPadBackgroundName = "TrackPad_background";
    private const string ElevationMarksName = "ElevationMarks";
    private const string ElevationMarksSpriteName = "spr_elevationMarks";
    private const string EffectsName = "effects";
    private const string TrackPadGlowName = "spr_trackPad_glow";
    private const string SterringOuterName = "sterring_outer";
    private const string HeadingDisplayName = "Heading Display";

    // The five hide targets + their recorded at-rest active state.
    private static GameObject _elevationMarks;
    private static GameObject _elevationMarksSprite;
    private static GameObject _effects;
    private static GameObject _trackPadGlow;
    private static GameObject _sterringOuter;
    private static readonly Dictionary<GameObject, bool> _origActive = new Dictionary<GameObject, bool>();

    // The heading number (Heading Display) and its text component.
    private static GameObject _headingDisplay;
    private static Graphic _headingText;
    private static string _headingTextKind = "?";

    private static TextMeshProUGUI _headingTmp;

    // v0.2.223: the heading number's CanvasRenderer, cached at
    // discovery. The SetMesh prefix used to read the native
    // canvasRenderer property on EVERY CanvasRenderer.SetMesh
    // game-wide just to compare it; a field read is the same
    // comparison for free. Cleared with _headingTmp, set with it.
    private static CanvasRenderer _headingCanvasRenderer;

    // The SOURCE chain the SetMesh prefix pins. FieldInfos are resolved
    // by NAME from the decompile (tmp-text-Assembly-CSharp.txt):
    // m_fontColor32 / m_fontColorGradient / m_textInfo are TMP_Text
    // fields; meshInfo lives on TMP_TextInfo, colors32 on its element
    // struct. Cached after the first search; a miss just disables
    // that pin/read.
    private static System.Reflection.FieldInfo _fontColor32Field;
    private static System.Reflection.FieldInfo _fontColorGradientField;
    private static System.Reflection.FieldInfo _textInfoField;
    private static System.Reflection.FieldInfo _meshInfoField;
    private static System.Reflection.FieldInfo _meshInfoColorsField;
    private static bool _sourceFieldsSearched;
    private static Color32 _fontColor32AtRest = new Color32(255, 255, 255, 255);
    private static Color _gradTLAtRest = Color.white;
    private static Color _gradTRAtRest = Color.white;
    private static Color _gradBLAtRest = Color.white;
    private static Color _gradBRAtRest = Color.white;
    private static bool _font32PinWarned;
    private static bool _gradientPinWarned;
    private static bool _meshInfoPinWarned;

    private static bool _setMeshPinWarned;

    private static bool _discovered;
    private static bool _applied; // true = hidden + SetMesh fix armed (toggle ON state applied)

    // Called once per helm console, from CreateJoystickFace, right
    // after the template is found. Never throws — a missing target is
    // logged and skipped, and Discover failure must never block the
    // clone's creation. Nothing is hidden here; Tick() applies on
    // toggle change.
    internal static void Discover(Transform templateRoot, Transform templatePad)
    {
        _discovered = false;
        _applied = false;
        _headingText = null;
        _headingTmp = null;
        _headingCanvasRenderer = null;
        _fontColor32Field = null;
        _fontColorGradientField = null;
        _textInfoField = null;
        _meshInfoField = null;
        _meshInfoColorsField = null;
        _sourceFieldsSearched = false;
        _fontColor32AtRest = new Color32(255, 255, 255, 255);
        _gradTLAtRest = Color.white;
        _gradTRAtRest = Color.white;
        _gradBLAtRest = Color.white;
        _gradBRAtRest = Color.white;
        _font32PinWarned = false;
        _gradientPinWarned = false;
        _meshInfoPinWarned = false;
        _setMeshPinWarned = false;
        _headingDisplay = null;
        _origActive.Clear();
        try
        {
            if (templateRoot == null)
            {
                RollPatch.LogLine("orig trackpad: discover skipped — template root is null.");
                return;
            }
            Transform bg = FindChild(templateRoot, TrackPadBackgroundName);
            _elevationMarks = FindDirect(templateRoot, ElevationMarksName);
            _elevationMarksSprite = bg != null ? FindDirect(bg, ElevationMarksSpriteName) : null;
            _effects = templatePad != null ? FindDirect(templatePad, EffectsName) : null;
            _trackPadGlow = bg != null ? FindDirect(bg, TrackPadGlowName) : null;
            Transform outer = FindChild(templateRoot, SterringOuterName);
            _sterringOuter = outer != null ? outer.gameObject : null;
            _headingDisplay = bg != null ? FindDirect(bg, HeadingDisplayName) : null;
            CacheTarget(_elevationMarks, "ElevationMarks (scrolling -60..60 numbers + scales)");
            CacheTarget(_elevationMarksSprite, "spr_elevationMarks (readout graphic navigationPuckElevationLines)");
            CacheTarget(_effects, "effects (press glow subtree)");
            CacheTarget(_trackPadGlow, "spr_trackPad_glow (hover glow)");
            CacheTarget(_sterringOuter, "sterring_outer (fade-in outer frame)");
            FindHeadingText();
            _discovered = true;
            RollPatch.LogLine("orig trackpad: discovered — targets found: ElevationMarks=" + Describe(_elevationMarks)
                + ", spr_elevationMarks=" + Describe(_elevationMarksSprite)
                + ", effects=" + Describe(_effects)
                + ", spr_trackPad_glow=" + Describe(_trackPadGlow)
                + ", sterring_outer=" + Describe(_sterringOuter)
                + ", heading text=" + (_headingText != null ? _headingTextKind + " '" + TextOf(_headingText) + "'" : "NOT FOUND") + ".");
        }
        catch (Exception e)
        {
            RollPatch.LogLine("orig trackpad: discover failed: " + e.Message + " — the original keeps its vanilla display.");
            _discovered = false;
        }
    }

    // Called every frame from HelmJoystick.Tick(). Applies on toggle
    // change only (like ApplyVisibility): toggle ON hides the five
    // targets + arms the number pin; toggle OFF restores every target
    // to its recorded activeSelf + disarms the pin.
    internal static void Tick()
    {
        if (!_discovered) return;
        try
        {
            bool want = Flight3D.Enabled;
            if (want == _applied) return;
            _applied = want;
            if (want)
            {
                foreach (var kv in _origActive)
                {
                    try { if (kv.Key != null) kv.Key.SetActive(false); } catch { }
                }
                RollPatch.LogLine("orig trackpad: applied (toggle ON — elevation numbers + glow hidden on the ORIGINAL joystick; heading number SetMesh fix armed).");
            }
            else
            {
                foreach (var kv in _origActive)
                {
                    try { if (kv.Key != null) kv.Key.SetActive(kv.Value); } catch { }
                }
                RestoreSourceAtRest();
                RollPatch.LogLine("orig trackpad: restored (toggle OFF — original joystick fully vanilla: elevation numbers + glow back, number SetMesh fix off).");
            }
        }
        catch (Exception e)
        {
            RollPatch.LogLine("orig trackpad: tick failed: " + e.Message);
        }
    }

    private static string Col32(Color32 c)
    {
        return "(" + (c.r / 255f).ToString("F2") + ", " + (c.g / 255f).ToString("F2") + ", " + (c.b / 255f).ToString("F2") + ", " + (c.a / 255f).ToString("F2") + ")";
    }

    // v0.2.60 — field lookup by NAME, walking the type hierarchy:
    // the names come from the decompile
    // (tmp-text-Assembly-CSharp.txt), so obfuscation cannot break them.
    private static System.Reflection.FieldInfo FindSourceField(Type start, string name)
    {
        Type t = start;
        while (t != null)
        {
            var f = t.GetField(name, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
            if (f != null) return f;
            t = t.BaseType;
        }
        return null;
    }

    private static void EnsureSourceFields()
    {
        if (_sourceFieldsSearched) return;
        _sourceFieldsSearched = true;
        if (_headingTmp == null) return;
        try
        {
            Type t = _headingTmp.GetType();
            _fontColor32Field = FindSourceField(t, "m_fontColor32");
            _fontColorGradientField = FindSourceField(t, "m_fontColorGradient");
            _textInfoField = FindSourceField(t, "m_textInfo");
        }
        catch { }
    }

    private static Color GradientCorner(Type gradType, object grad, string name)
    {
        try
        {
            var f = gradType.GetField(name, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
            if (f == null) return Color.white;
            object v = f.GetValue(grad);
            if (v is Color) return (Color)v;
        }
        catch { }
        return Color.white;
    }

    private static void SetGradientCorner(Type gradType, object grad, string name, Color value)
    {
        try
        {
            var f = gradType.GetField(name, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
            if (f != null) f.SetValue(grad, value);
        }
        catch { }
    }

    // v0.2.60 — record the source colors at rest (Discover runs with
    // the toggle OFF, no hover): the serialized Color32 and the four
    // gradient corners. A dark recording is almost certainly a
    // mid-hover Discover, so it pins to pure white instead.
    // Also logs the meshInfo length, so the log proves whether
    // this text uses sub-meshes (length > 1).
    private static void RecordSourceAtRest()
    {
        try
        {
            if (_headingTmp == null) return;
            EnsureSourceFields();
            _fontColor32AtRest = new Color32(255, 255, 255, 255);
            if (_fontColor32Field != null)
            {
                object v = _fontColor32Field.GetValue(_headingTmp);
                if (v is Color32) _fontColor32AtRest = (Color32)v;
            }
            if ((_fontColor32AtRest.r + _fontColor32AtRest.g + _fontColor32AtRest.b) / 3 < 217)
            {
                RollPatch.LogLine("orig trackpad: WARNING — m_fontColor32 recorded dark at rest (" + Col32(_fontColor32AtRest) + "); Discover likely ran mid-hover, so the pin uses pure white instead.");
                _fontColor32AtRest = new Color32(255, 255, 255, 255);
            }
            _gradTLAtRest = Color.white;
            _gradTRAtRest = Color.white;
            _gradBLAtRest = Color.white;
            _gradBRAtRest = Color.white;
            if (_fontColorGradientField != null)
            {
                object grad = _fontColorGradientField.GetValue(_headingTmp);
                if (grad != null)
                {
                    Type gt = grad.GetType();
                    _gradTLAtRest = GradientCorner(gt, grad, "topLeft");
                    _gradTRAtRest = GradientCorner(gt, grad, "topRight");
                    _gradBLAtRest = GradientCorner(gt, grad, "bottomLeft");
                    _gradBRAtRest = GradientCorner(gt, grad, "bottomRight");
                }
            }
            RollPatch.LogLine("orig trackpad: source colors at rest — font32=" + Col32(_fontColor32AtRest) + ", gradient TL=" + Col(_gradTLAtRest) + " TR=" + Col(_gradTRAtRest) + " BL=" + Col(_gradBLAtRest) + " BR=" + Col(_gradBRAtRest) + ", meshInfo=" + MeshInfoSummary() + ".");
        }
        catch (Exception e)
        {
            RollPatch.LogLine("orig trackpad: source at-rest record failed: " + e.Message);
        }
    }

    private static bool TryGetMeshInfo(out Array meshInfo)
    {
        meshInfo = null;
        if (_headingTmp == null) return false;
        EnsureSourceFields();
        if (_textInfoField == null) return false;
        object textInfo = _textInfoField.GetValue(_headingTmp);
        if (textInfo == null) return false;
        if (_meshInfoField == null)
        {
            _meshInfoField = FindSourceField(textInfo.GetType(), "meshInfo");
            if (_meshInfoField == null) return false;
        }
        meshInfo = _meshInfoField.GetValue(textInfo) as Array;
        return meshInfo != null;
    }

    private static Color32[] MeshInfoColors(Array meshInfo, int i)
    {
        object elem = meshInfo.GetValue(i);
        if (elem == null) return null;
        if (_meshInfoColorsField == null)
            _meshInfoColorsField = FindSourceField(elem.GetType(), "colors32");
        if (_meshInfoColorsField == null) return null;
        return _meshInfoColorsField.GetValue(elem) as Color32[];
    }

    private static string MeshInfoSummary()
    {
        try
        {
            Array meshInfo;
            if (!TryGetMeshInfo(out meshInfo) || meshInfo == null) return "?";
            string first = "?";
            if (meshInfo.Length > 0)
            {
                Color32[] cols = MeshInfoColors(meshInfo, 0);
                if (cols != null && cols.Length > 0) first = Col32(cols[0]);
            }
            return "len=" + meshInfo.Length + " mi0=" + first;
        }
        catch { return "?"; }
    }

    // v0.2.60 — pin the serialized color (m_fontColor32) to its
    // at-rest value. This is the field the Animator's hover clip
    // binds to (it is THE serialized color,
    // [FormerlySerializedAs("m_fontColor")]); the m_fontColor mirror
    // our TMP pin reads is only synced by the property setter, which
    // the animation stream bypasses. Write-on-difference only.
    private static void PinFontColor32(string phase)
    {
        if (_headingTmp == null) return;
        try
        {
            EnsureSourceFields();
            if (_fontColor32Field == null) return;
            object v = _fontColor32Field.GetValue(_headingTmp);
            if (!(v is Color32)) return;
            Color32 c = (Color32)v;
            if (c.r != _fontColor32AtRest.r || c.g != _fontColor32AtRest.g || c.b != _fontColor32AtRest.b || c.a != _fontColor32AtRest.a)
            {
                _fontColor32Field.SetValue(_headingTmp, _fontColor32AtRest);
                if (!_font32PinWarned)
                {
                    _font32PinWarned = true;
                    RollPatch.LogLine("orig trackpad: heading number FONT32 pin fired (" + phase + ") — m_fontColor32 was " + Col32(c) + "; pinned to " + Col32(_fontColor32AtRest) + ". (The darkening IS the serialized color32: the Animator writes it, the m_fontColor mirror never sees it.)");
                }
                return;
            }
        }
        catch (Exception e)
        {
            RollPatch.LogLine("orig trackpad: FONT32 pin failed (" + phase + "): " + e.Message);
        }
        return;
    }

    // v0.2.60 — pin the vertex-gradient corners to their at-rest
    // values. The mesh generation multiplies each vertex color by the
    // gradient corner (TMP_Text lines 3269-3272), so dark corners
    // darken the number even with a white font color. The corners are
    // serialized struct fields, animatable by the hover clip.
    private static void PinGradient(string phase)
    {
        if (_headingTmp == null) return;
        try
        {
            EnsureSourceFields();
            if (_fontColorGradientField == null) return;
            object grad = _fontColorGradientField.GetValue(_headingTmp);
            if (grad == null) return;
            Type gt = grad.GetType();
            string[] names = { "topLeft", "topRight", "bottomLeft", "bottomRight" };
            Color[] rest = { _gradTLAtRest, _gradTRAtRest, _gradBLAtRest, _gradBRAtRest };
            bool dirty = false;
            string firstDark = "?";
            for (int k = 0; k < 4; k++)
            {
                var cf = gt.GetField(names[k], System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
                if (cf == null) continue;
                object cv = cf.GetValue(grad);
                if (!(cv is Color)) continue;
                if ((Color)cv != rest[k]) { dirty = true; if (firstDark == "?") firstDark = names[k] + "=" + Col((Color)cv); }
            }
            if (!dirty) return;
            for (int k = 0; k < 4; k++)
                SetGradientCorner(gt, grad, names[k], rest[k]);
            _fontColorGradientField.SetValue(_headingTmp, grad);
            if (!_gradientPinWarned)
            {
                _gradientPinWarned = true;
                RollPatch.LogLine("orig trackpad: heading number GRADIENT pin fired (" + phase + ") — a gradient corner was dark (" + firstDark + "); pinned all four to at-rest. (The darkening IS the vertex gradient: the mesh is generated from font color x gradient corners.)");
            }
            return;
        }
        catch (Exception e)
        {
            RollPatch.LogLine("orig trackpad: GRADIENT pin failed (" + phase + "): " + e.Message);
        }
        return;
    }

    // v0.2.60 — pin the meshInfo colors (the upload source) to white
    // for EVERY material. The mesh upload (KEMIOHHBJGA) copies
    // meshInfo[i].colors32 into the Mesh on every rebuild — main mesh
    // (i=0) AND every sub-mesh (i>0) — so this is the one pin that
    // covers sub-meshes too. Write-on-difference only.
    private static void PinMeshInfoColors(string phase)
    {
        try
        {
            Array meshInfo;
            if (!TryGetMeshInfo(out meshInfo) || meshInfo == null || meshInfo.Length == 0) return;
            Color32 white32 = new Color32(255, 255, 255, 255);
            bool anyDirty = false;
            string firstDark = "?";
            for (int i = 0; i < meshInfo.Length; i++)
            {
                Color32[] cols = MeshInfoColors(meshInfo, i);
                if (cols == null) continue;
                for (int j = 0; j < cols.Length; j++)
                {
                    if (cols[j].r != 255 || cols[j].g != 255 || cols[j].b != 255 || cols[j].a != 255)
                    {
                        anyDirty = true;
                        if (firstDark == "?") firstDark = "mi[" + i + "] vert" + j + "=" + Col32(cols[j]);
                        break;
                    }
                }
                if (anyDirty) break;
            }
            if (!anyDirty) return;
            for (int i = 0; i < meshInfo.Length; i++)
            {
                Color32[] cols = MeshInfoColors(meshInfo, i);
                if (cols == null) continue;
                for (int j = 0; j < cols.Length; j++) cols[j] = white32;
            }
            if (!_meshInfoPinWarned)
            {
                _meshInfoPinWarned = true;
                RollPatch.LogLine("orig trackpad: heading number MESHINFO pin fired (" + phase + ") — upload-source vertex colors were dark (" + firstDark + "); overwrote all materials to white. (The mesh upload copies meshInfo into the Mesh on every rebuild, so the mesh pin alone cannot hold.)");
            }
            return;
        }
        catch (Exception e)
        {
            RollPatch.LogLine("orig trackpad: MESHINFO pin failed (" + phase + "): " + e.Message);
        }
        return;
    }

    // v0.2.65 — final defense against the heading-value flicker. When
    // ConsoleHelm updates the displayed number, TMP queues a new mesh that
    // can be submitted after willRenderCanvases. Intercept only that one
    // known CanvasRenderer's SetMesh call and whiten the incoming mesh before
    // Unity submits it. This is intentionally a prefix: a postfix is too
    // late because SetMesh is the native render submission. Every other UI
    // renderer returns at the first condition, and toggle OFF does likewise.
    internal static void CanvasRenderer_SetMesh_Prefix(CanvasRenderer __instance, Mesh mesh)
    {
        if (!_applied || _headingTmp == null || __instance == null || mesh == null) return;
        try
        {
            if (!ReferenceEquals(__instance, _headingCanvasRenderer)) return;

            // Keep the source fields white too. The incoming mesh is the
            // authoritative object for this particular native submission.
            PinFontColor32("CanvasRenderer.SetMesh");
            PinGradient("CanvasRenderer.SetMesh");
            PinMeshInfoColors("CanvasRenderer.SetMesh");

            Color32[] colors = mesh.colors32;
            if (colors == null || colors.Length == 0) return;
            bool dirty = false;
            for (int i = 0; i < colors.Length; i++)
            {
                if (colors[i].r != 255 || colors[i].g != 255 || colors[i].b != 255 || colors[i].a != 255) { dirty = true; break; }
            }
            if (!dirty) return;
            for (int i = 0; i < colors.Length; i++) colors[i] = new Color32(255, 255, 255, 255);
            mesh.colors32 = colors;
            if (!_setMeshPinWarned)
            {
                _setMeshPinWarned = true;
                RollPatch.LogLine("orig trackpad: heading number SETMESH prefix fired — dark mesh whitened immediately before Heading Display's CanvasRenderer submission. This covers ConsoleHelm heading-value rebuilds; 3D MOVEMENT only.");
            }
        }
        catch (Exception e)
        {
            RollPatch.LogLine("orig trackpad: heading number SETMESH prefix failed: " + e.Message);
        }
    }

    // v0.2.60 — restore the source colors to their recorded at-rest
    // values (toggle OFF: the pins stop, vanilla resumes — the
    // Animator re-writes the dark values on the next hover, and the
    // next rebuild regenerates from them). MeshInfo/mesh regenerate
    // on their own at the next text change.
    private static void RestoreSourceAtRest()
    {
        try
        {
            if (_headingTmp == null) return;
            EnsureSourceFields();
            if (_fontColor32Field != null) _fontColor32Field.SetValue(_headingTmp, _fontColor32AtRest);
            if (_fontColorGradientField != null)
            {
                object grad = _fontColorGradientField.GetValue(_headingTmp);
                if (grad != null)
                {
                    Type gt = grad.GetType();
                    SetGradientCorner(gt, grad, "topLeft", _gradTLAtRest);
                    SetGradientCorner(gt, grad, "topRight", _gradTRAtRest);
                    SetGradientCorner(gt, grad, "bottomLeft", _gradBLAtRest);
                    SetGradientCorner(gt, grad, "bottomRight", _gradBRAtRest);
                    _fontColorGradientField.SetValue(_headingTmp, grad);
                }
            }
        }
        catch { }
    }

    // Called first in ClearJoystick(): restore the original's display
    // to its recorded state, disarm the pin, drop all cached refs.
    // The scene objects are gone with the console, so restore-then-null
    // is safe (destroyed refs are no-ops inside try/catch).
    internal static void Clear()
    {
        try
        {
            if (_discovered && _applied)
            {
                foreach (var kv in _origActive)
                {
                    try { if (kv.Key != null) kv.Key.SetActive(kv.Value); } catch { }
                }
            }
        }
        catch { }
        _elevationMarks = null;
        _elevationMarksSprite = null;
        _effects = null;
        _trackPadGlow = null;
        _sterringOuter = null;
        _headingDisplay = null;
        _headingText = null;
        _headingTmp = null;
        _headingCanvasRenderer = null;
        _fontColor32Field = null;
        _fontColorGradientField = null;
        _textInfoField = null;
        _meshInfoField = null;
        _meshInfoColorsField = null;
        _sourceFieldsSearched = false;
        _font32PinWarned = false;
        _gradientPinWarned = false;
        _meshInfoPinWarned = false;
        _setMeshPinWarned = false;
        _origActive.Clear();
        _discovered = false;
        _applied = false;
    }

    private static void CacheTarget(GameObject go, string what)
    {
        if (go == null)
        {
            RollPatch.LogLine("orig trackpad: target NOT FOUND — " + what + " (skipped; the rest still apply).");
            return;
        }
        try { _origActive[go] = go.activeSelf; } catch { _origActive[go] = true; }
        RollPatch.LogLine("orig trackpad: target cached — " + what + " (was active=" + _origActive[go] + ").");
    }

    // Find the heading number's text component: UI.Text or TMP, at or
    // under Heading Display. Prefer the one whose text is numeric
    // (the "175"); log every text component found, so the log proves
    // which type the game uses here.
    private static void FindHeadingText()
    {
        if (_headingDisplay == null)
        {
            RollPatch.LogLine("orig trackpad: heading text not searched — Heading Display not found under TrackPad_background.");
            return;
        }
        try
        {
            var candidates = new List<Graphic>();
            foreach (var t in _headingDisplay.GetComponentsInChildren<Text>(true))
            {
                if (t == null) continue;
                candidates.Add(t);
                RollPatch.LogLine("orig trackpad: Heading Display has UI.Text '" + t.gameObject.name + "' = '" + t.text + "' color=" + Col(t.color) + ".");
            }
            foreach (var t in _headingDisplay.GetComponentsInChildren<TextMeshProUGUI>(true))
            {
                if (t == null) continue;
                candidates.Add(t);
                RollPatch.LogLine("orig trackpad: Heading Display has TMP_Text '" + t.gameObject.name + "' = '" + TmpText(t) + "' color=" + Col(t.color) + ".");
            }
            foreach (var g in candidates)
            {
                string txt = TextOf(g);
                if (!string.IsNullOrEmpty(txt) && IsNumeric(txt))
                {
                    _headingText = g;
                    _headingTextKind = g.GetType().Name;
                    break;
                }
            }
            if (_headingText == null && candidates.Count > 0) _headingText = candidates[0];
            if (_headingText == null)
            {
                RollPatch.LogLine("orig trackpad: heading text NOT FOUND — no Text/TMP component at or under Heading Display; the number-darkening fix is skipped (numbers + glow still apply).");
                return;
            }
            _headingTextKind = _headingText.GetType().Name;
            _headingTmp = _headingText as TextMeshProUGUI;
            _headingCanvasRenderer = null;
            if (_headingTmp != null)
            {
                try { _headingCanvasRenderer = _headingTmp.canvasRenderer; } catch { _headingCanvasRenderer = null; }
            }
            RecordSourceAtRest();
            RollPatch.LogLine("orig trackpad: heading number target — " + _headingTextKind + " '" + _headingText.gameObject.name + "' = '" + TextOf(_headingText) + "'.");
        }
        catch (Exception e)
        {
            RollPatch.LogLine("orig trackpad: heading text search failed: " + e.Message);
        }
    }

    private static Transform FindChild(Transform parent, string name)
    {
        if (parent == null) return null;
        foreach (var t in parent.GetComponentsInChildren<Transform>(true))
        {
            if (t != null && t.name == name) return t;
        }
        return null;
    }

    private static GameObject FindDirect(Transform parent, string name)
    {
        if (parent == null) return null;
        Transform child = parent.Find(name);
        return child != null ? child.gameObject : null;
    }

    private static string Describe(GameObject go)
    {
        return go != null ? go.name : "NOT FOUND";
    }

    private static string TextOf(Graphic g)
    {
        try
        {
            var t = g as Text;
            if (t != null) return t.text;
            var tmp = g as TextMeshProUGUI;
            if (tmp != null) return TmpText(tmp);
        }
        catch { }
        return "?";
    }

    // This TMP build obfuscates the `text` property as OIKALDNFGKE
    // (v0.2.27/v0.2.39 notes); SetText is the only public API. Read
    // it the same way BriefingToggle.cs does, via Traverse.
    private static string TmpText(TextMeshProUGUI tmp)
    {
        try { return Traverse.Create(tmp).Property("OIKALDNFGKE").GetValue<string>(); }
        catch { return "?"; }
    }

    private static bool IsNumeric(string s)
    {
        if (string.IsNullOrEmpty(s)) return false;
        foreach (char c in s.Trim())
        {
            if (!(char.IsDigit(c) || c == '-' || c == '+' || c == '.' || c == ' ')) return false;
        }
        return true;
    }

    private static string Col(Color c)
    {
        return "(" + c.r.ToString("F2") + ", " + c.g.ToString("F2") + ", " + c.b.ToString("F2") + ", " + c.a.ToString("F2") + ")";
    }
}
}
