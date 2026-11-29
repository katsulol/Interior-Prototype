using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

// Partial extension: do NOT attach this file as another component.
public partial class InteriorPrototype
{
    [Serializable]
    public class SiteEnvironmentData
    {
        // Phase 1: Real Sunlight
        public float latitude = 18.5204f;       // Default: Pune, India
        public float longitude = 73.8567f;
        public float timezoneOffsetHours = 5.5f; // IST (UTC+5:30)
        public int dayOfYear = 172;             // June 21 (Summer Solstice)
        public float timeOfDayHours = 9.5f;     // 09:30 AM
        public float northOffsetDegrees = 0f;   // 0° means +Z in Unity = True North
        public string cityPreset = "Pune";

        // Phase 2: Indoor Lighting & Walkthrough Defaults
        public bool indoorLightsMasterOn = true;
        public float indoorLightKelvin = 3200f;
        public float walkthroughEyeHeight = 1.60f;
        public float indoorAmbientMultiplier = 1f;

        // Phase 3: Tower Stacker & Society Massing
        public int totalFloors = 1;
        public int activeFloorIndex = 0;        // 0-based (0 = Ground / 1st floor)
        public float floorToFloorHeight = 3.0f;
        public string societyPreset = "ClearPlot";

        // Phase 4: 250m Map Surroundings
        public bool surroundingsEnabled = false;
        public float surroundingsRadiusMeters = 250f;
        public string geoMapStyle = "CleanMap";
        public string geoLocationLabel = "";
    }

    [Serializable]
    public class OsmBuildingOverride
    {
        public long osmId;
        public int floors;
        public bool hidden;
    }

    [Serializable] public class SurfaceState { public string id; public Color color; }
    [Serializable] public class ProjectData
    {
        public int version = 4;
        public FloorPlanEditor.Plan layout;
        public List<ItemData> items = new List<ItemData>();
        public List<SurfaceState> surfaces = new List<SurfaceState>();
        public SiteEnvironmentData environment = new SiteEnvironmentData();
        public List<SocietyLayoutController.SocietyBuildingData> societyBuildings = new List<SocietyLayoutController.SocietyBuildingData>();
        public List<OsmBuildingOverride> osmOverrides = new List<OsmBuildingOverride>();
    }
    FloorPlanEditor.Plan activeLayout;
    readonly List<string> undoStates = new List<string>();
    readonly List<string> redoStates = new List<string>();
    string lastState;
    bool historyReady;
    public bool isDirty;
    float lastAutosaveTime;
    const int HistoryLimit = 50;
    string FullProjectPath => Path.Combine(Application.persistentDataPath, "interior-project-v4.json");
    string LegacyV3ProjectPath => Path.Combine(Application.persistentDataPath, "interior-project-v3.json");
    string AutosavePath => Path.Combine(Application.persistentDataPath, "interior-project-v4.autosave.json");

    public static void EnsureLayoutIds(FloorPlanEditor.Plan plan)
    {
        if (plan == null) return;
        var ids = new HashSet<string>();
        if (plan.walls != null)
        {
            foreach (var w in plan.walls)
            {
                if (w == null) continue;
                if (string.IsNullOrEmpty(w.id) || !ids.Add(w.id)) { w.id = Guid.NewGuid().ToString("N"); ids.Add(w.id); }
                if (w.openings == null) continue;
                foreach (var o in w.openings)
                {
                    if (o == null) throw new Exception("Null opening in layout.");
                    if (string.IsNullOrEmpty(o.id) || !ids.Add(o.id)) { o.id = Guid.NewGuid().ToString("N"); ids.Add(o.id); }
                }
            }
        }
        if (plan.floorAreas != null)
        {
            foreach (var fa in plan.floorAreas)
            {
                if (fa == null) continue;
                if (string.IsNullOrEmpty(fa.id) || !ids.Add(fa.id)) { fa.id = Guid.NewGuid().ToString("N"); ids.Add(fa.id); }
            }
        }
        if (plan.balconies != null)
        {
            foreach (var b in plan.balconies)
            {
                if (b == null) continue;
                if (string.IsNullOrEmpty(b.id) || !ids.Add(b.id)) { b.id = Guid.NewGuid().ToString("N"); ids.Add(b.id); }
                if (b.railing != null && (string.IsNullOrEmpty(b.railing.id) || !ids.Add(b.railing.id)))
                {
                    b.railing.id = Guid.NewGuid().ToString("N"); ids.Add(b.railing.id);
                }
            }
        }
    }

    bool HasCustomLayout(FloorPlanEditor.Plan p) => p != null && ((p.walls != null && p.walls.Count > 0) || (p.balconies != null && p.balconies.Count > 0) || (p.floorAreas != null && p.floorAreas.Count > 1));

    public string CaptureProject()
    {
        var sun = GetComponent<SunlightController>();
        var lc = GetLightingController();
        var wt = GetWalkthroughController();
        var ts = GetTowerStacker();
        var soc = GetSocietyController();
        var geo = GetGeoContextController();
        var env = sun != null ? sun.ExportState() : new SiteEnvironmentData();
        if (lc != null)
        {
            env.indoorLightsMasterOn = lc.MasterLightsOn;
            env.indoorLightKelvin = lc.ColorTemperatureKelvin;
            env.indoorAmbientMultiplier = lc.GlobalLightMultiplier;
        }
        if (wt != null)
        {
            env.walkthroughEyeHeight = wt.EyeHeight;
        }
        if (ts != null)
        {
            env.totalFloors = ts.TotalFloors;
            env.activeFloorIndex = ts.ActiveFloorIndex;
            env.floorToFloorHeight = ts.FloorToFloorHeight;
        }
        if (soc != null)
        {
            env.societyPreset = soc.ActivePreset;
        }
        if (geo != null)
        {
            env.surroundingsEnabled = geo.IsGeoActive;
            env.surroundingsRadiusMeters = geo.CurrentRadiusMeters;
            env.geoMapStyle = geo.CurrentMapStyle;
            env.geoLocationLabel = geo.CurrentLabel;
        }
        var state = new ProjectData
        {
            layout = HasCustomLayout(activeLayout) ? activeLayout : null,
            environment = env,
            societyBuildings = soc != null ? soc.ExportBuildings() : new List<SocietyLayoutController.SocietyBuildingData>(),
            osmOverrides = geo != null ? geo.ExportOverrides() : new List<OsmBuildingOverride>()
        };
        var ids = new HashSet<string>();
        foreach (var it in items)
        {
            if (string.IsNullOrEmpty(it.data.id) || !ids.Add(it.data.id)) { it.data.id = Guid.NewGuid().ToString("N"); ids.Add(it.data.id); }
            state.items.Add(Copy(it.data));
        }
        foreach (var face in wallFaces)
        {
            if (face != null) state.surfaces.Add(new SurfaceState { id = face.gameObject.name, color = face.sharedMaterial.color });
        }
        return JsonUtility.ToJson(state);
    }

    void InitializeProjectHistory()
    {
        lastState = CaptureProject();
        historyReady = true;
        lastAutosaveTime = Time.realtimeSinceStartup;
        isDirty = false;
    }

    public void CommitProjectState()
    {
        if (!historyReady || planEditing) return;
        string current = CaptureProject();
        if (current == lastState) return;
        undoStates.Add(lastState);
        if (undoStates.Count > HistoryLimit) undoStates.RemoveAt(0);
        redoStates.Clear();
        lastState = current;
        isDirty = true;
    }

    void LateUpdateProject()
    {
        if (!historyReady || planEditing) return;
        bool ctrl = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl) || Input.GetKey(KeyCode.LeftCommand) || Input.GetKey(KeyCode.RightCommand);
        bool shift = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);

        if (ctrl && shift && Input.GetKeyDown(KeyCode.Z)) { RedoProject(); return; }
        if (ctrl && Input.GetKeyDown(KeyCode.Z)) { UndoProject(); return; }
        if (ctrl && Input.GetKeyDown(KeyCode.Y)) { RedoProject(); return; }
        if (ctrl && Input.GetKeyDown(KeyCode.S)) { SaveFullProject(); return; }

        // Periodic background autosave every 60 seconds when dirty and not actively moving
        if (isDirty && moving == null && Time.realtimeSinceStartup - lastAutosaveTime > 60f)
        {
            AutosaveProject();
        }
    }

    void AutosaveProject()
    {
        try
        {
            lastAutosaveTime = Time.realtimeSinceStartup;
            string json = CaptureProject();
            File.WriteAllText(AutosavePath, json);
            Debug.Log("Autosaved project to: " + AutosavePath);
        }
        catch (Exception e)
        {
            Debug.LogWarning("Autosave failed: " + e.Message);
        }
    }

    static bool Finite(Vector3 v) => float.IsFinite(v.x) && float.IsFinite(v.y) && float.IsFinite(v.z);
    static bool Finite(Color c) => float.IsFinite(c.r) && float.IsFinite(c.g) && float.IsFinite(c.b) && float.IsFinite(c.a);

    static float SanitizeFinite(float value, float fallback, float min, float max)
    {
        if (!float.IsFinite(value)) return fallback;
        return Mathf.Clamp(value, min, max);
    }

    static void SanitizeEnvironment(SiteEnvironmentData env)
    {
        var def = new SiteEnvironmentData();
        env.latitude = SanitizeFinite(env.latitude, def.latitude, -89f, 89f);
        env.longitude = SanitizeFinite(env.longitude, def.longitude, -180f, 180f);
        env.timezoneOffsetHours = SanitizeFinite(env.timezoneOffsetHours, def.timezoneOffsetHours, -12f, 14f);
        env.dayOfYear = Mathf.Clamp(env.dayOfYear, 1, 365);
        env.timeOfDayHours = SanitizeFinite(env.timeOfDayHours, def.timeOfDayHours, 0f, 24f);
        env.northOffsetDegrees = float.IsFinite(env.northOffsetDegrees) ? Mathf.Repeat(env.northOffsetDegrees, 360f) : def.northOffsetDegrees;
        if (string.IsNullOrEmpty(env.cityPreset)) env.cityPreset = def.cityPreset;
        env.indoorLightKelvin = (!float.IsFinite(env.indoorLightKelvin) || env.indoorLightKelvin <= 0f)
            ? def.indoorLightKelvin
            : Mathf.Clamp(env.indoorLightKelvin, 2200f, 6500f);
        env.walkthroughEyeHeight = (!float.IsFinite(env.walkthroughEyeHeight) || env.walkthroughEyeHeight <= 0f)
            ? def.walkthroughEyeHeight
            : Mathf.Clamp(env.walkthroughEyeHeight, 1.45f, 1.85f);
        env.indoorAmbientMultiplier = SanitizeFinite(env.indoorAmbientMultiplier, def.indoorAmbientMultiplier, 0f, 2f);
        env.totalFloors = Mathf.Clamp(env.totalFloors, 1, 40);
        env.activeFloorIndex = Mathf.Clamp(env.activeFloorIndex, 0, env.totalFloors - 1);
        env.floorToFloorHeight = (!float.IsFinite(env.floorToFloorHeight) || env.floorToFloorHeight <= 0f)
            ? def.floorToFloorHeight
            : Mathf.Clamp(env.floorToFloorHeight, 2.6f, 4.5f);
        if (string.IsNullOrEmpty(env.societyPreset)) env.societyPreset = def.societyPreset;
        env.surroundingsRadiusMeters = SanitizeFinite(env.surroundingsRadiusMeters, def.surroundingsRadiusMeters, 10f, 2000f);
        if (string.IsNullOrEmpty(env.geoMapStyle)) env.geoMapStyle = def.geoMapStyle;
        if (env.geoLocationLabel == null) env.geoLocationLabel = "";
    }

    public ProjectData ParseProject(string json, bool validateLayout = true)
    {
        var state = JsonUtility.FromJson<ProjectData>(json);
        if (state == null || (state.version != 3 && state.version != 4) || state.items == null || state.surfaces == null) throw new Exception("Unsupported or incomplete project file.");
        if (state.environment == null) state.environment = new SiteEnvironmentData();
        SanitizeEnvironment(state.environment);
        if (state.societyBuildings == null) state.societyBuildings = new List<SocietyLayoutController.SocietyBuildingData>();
        for (int i = state.societyBuildings.Count - 1; i >= 0; i--)
        {
            var b = state.societyBuildings[i];
            if (b == null) { state.societyBuildings.RemoveAt(i); continue; }
            if (string.IsNullOrEmpty(b.id)) b.id = Guid.NewGuid().ToString("N");
            if (string.IsNullOrEmpty(b.label)) b.label = "Tower";
            if (string.IsNullOrEmpty(b.kind)) b.kind = "Tower";
            b.offsetXZ = new Vector2(
                SanitizeFinite(b.offsetXZ.x, 0f, -500f, 500f),
                SanitizeFinite(b.offsetXZ.y, 0f, -500f, 500f));
            b.width = SanitizeFinite(b.width, 20f, 2f, 200f);
            b.depth = SanitizeFinite(b.depth, 16f, 2f, 200f);
            b.floors = Mathf.Clamp(b.floors, 1, 60);
            b.floorHeight = SanitizeFinite(b.floorHeight, 3.0f, 2.4f, 6.0f);
            b.rotationY = float.IsFinite(b.rotationY) ? Mathf.Repeat(b.rotationY, 360f) : 0f;
            if (!Finite(b.color)) b.color = new Color(0.86f, 0.83f, 0.78f);
        }
        if (state.osmOverrides == null) state.osmOverrides = new List<OsmBuildingOverride>();
        for (int i = state.osmOverrides.Count - 1; i >= 0; i--)
        {
            var ov = state.osmOverrides[i];
            if (ov == null || ov.osmId == 0) { state.osmOverrides.RemoveAt(i); continue; }
            ov.floors = Mathf.Clamp(ov.floors, 1, 80);
        }
        if (state.layout != null)
        {
            if (state.layout.floorAreas == null) state.layout.floorAreas = new List<FloorPlanEditor.FloorArea>();
            if (state.layout.balconies == null) state.layout.balconies = new List<FloorPlanEditor.BalconyData>();
            EnsureLayoutIds(state.layout);
        }
        if (validateLayout && HasCustomLayout(state.layout))
        {
            var editor = GetComponent<FloorPlanEditor>();
            if (editor != null && state.layout.walls != null && state.layout.walls.Count > 0) editor.ValidateExternal(state.layout);
        }
        var ids = new HashSet<string>();
        foreach (var d in state.items)
        {
            if (d == null || !Finite(d.position) || !Finite(d.color) || !float.IsFinite(d.rotation) || !float.IsFinite(d.intensity) || !float.IsFinite(d.range) || d.intensity < 0 || d.range <= 0) throw new Exception("Invalid furniture or lighting data.");
            if (string.IsNullOrEmpty(d.kind) || !IsKnownKind(d.kind)) throw new Exception("Unknown furniture type: " + d.kind);
            if (string.IsNullOrEmpty(d.id) || !ids.Add(d.id)) { d.id = Guid.NewGuid().ToString("N"); ids.Add(d.id); }
        }
        foreach (var s in state.surfaces) if (s == null || string.IsNullOrEmpty(s.id) || !Finite(s.color)) throw new Exception("Invalid surface data.");
        return state;
    }

    public static bool IsKnownKind(string kind)
    {
        switch (kind)
        {
            case "Sofa":
            case "3-Seater Sofa":
            case "L-Sectional Sofa":
            case "Loveseat":
            case "Daybed Lounger":
            case "Bed":
            case "Double Bed":
            case "Single Bed":
            case "Bunk Bed":
            case "Chair":
            case "Dining Chair":
            case "Office Chair":
            case "Lounge Armchair":
            case "Bar Stool":
            case "Table":
            case "Dining Table":
            case "Coffee Table":
            case "Round Bistro Table":
            case "Office Desk":
            case "Floor lamp":
            case "Arc Floor Lamp":
            case "Ceiling light":
            case "Carpet":
            case "Round carpet":
            case "Runner rug":
            case "Painting":
            case "Mirror":
            case "Wall clock":
            case "Wall panel":
                return true;
            default:
                return false;
        }
    }

    bool LayoutMatches(FloorPlanEditor.Plan a, FloorPlanEditor.Plan b)
    {
        bool aCustom = HasCustomLayout(a);
        bool bCustom = HasCustomLayout(b);
        if (!aCustom && !bCustom) return true;
        if (aCustom != bCustom) return false;

        // Plan overall dimensions & specifications
        if (Mathf.Abs(a.width - b.width) > 0.005f || Mathf.Abs(a.depth - b.depth) > 0.005f || Mathf.Abs(a.height - b.height) > 0.005f || Mathf.Abs(a.thickness - b.thickness) > 0.005f)
            return false;

        // Wall comparison: match walls by ID
        if (a.walls.Count != b.walls.Count) return false;
        var bWallMap = new Dictionary<string, FloorPlanEditor.Wall>();
        for (int i = 0; i < b.walls.Count; i++)
        {
            var bw = b.walls[i];
            if (bw != null && !string.IsNullOrEmpty(bw.id)) bWallMap[bw.id] = bw;
        }
        if (bWallMap.Count != a.walls.Count) return false;

        for (int i = 0; i < a.walls.Count; i++)
        {
            var aw = a.walls[i];
            if (aw == null || string.IsNullOrEmpty(aw.id)) return false;
            if (!bWallMap.TryGetValue(aw.id, out var bw)) return false;

            // Geometry: endpoints
            if (Vector2.Distance(aw.a, bw.a) > 0.005f || Vector2.Distance(aw.b, bw.b) > 0.005f) return false;

            // Openings: compare by ID
            if (aw.openings.Count != bw.openings.Count) return false;
            var bOpenMap = new Dictionary<string, FloorPlanEditor.Opening>();
            for (int j = 0; j < bw.openings.Count; j++)
            {
                var bo = bw.openings[j];
                if (bo != null && !string.IsNullOrEmpty(bo.id)) bOpenMap[bo.id] = bo;
            }
            if (bOpenMap.Count != aw.openings.Count) return false;

            for (int j = 0; j < aw.openings.Count; j++)
            {
                var ao = aw.openings[j];
                if (ao == null || string.IsNullOrEmpty(ao.id)) return false;
                if (!bOpenMap.TryGetValue(ao.id, out var bo)) return false;

                if (Mathf.Abs(ao.center - bo.center) > 0.005f ||
                    Mathf.Abs(ao.width - bo.width) > 0.005f ||
                    Mathf.Abs(ao.height - bo.height) > 0.005f ||
                    Mathf.Abs(ao.sill - bo.sill) > 0.005f)
                    return false;
            }
        }

        // Floor areas comparison by ID
        int aAreaCount = a.floorAreas != null ? a.floorAreas.Count : 0;
        int bAreaCount = b.floorAreas != null ? b.floorAreas.Count : 0;
        if (aAreaCount != bAreaCount) return false;
        if (aAreaCount > 0)
        {
            var bAreaMap = new Dictionary<string, FloorPlanEditor.FloorArea>();
            for (int i = 0; i < b.floorAreas.Count; i++)
            {
                var fa = b.floorAreas[i];
                if (fa != null && !string.IsNullOrEmpty(fa.id)) bAreaMap[fa.id] = fa;
            }
            if (bAreaMap.Count != aAreaCount) return false;

            for (int i = 0; i < a.floorAreas.Count; i++)
            {
                var af = a.floorAreas[i];
                if (af == null || !bAreaMap.TryGetValue(af.id, out var bf)) return false;
                if (af.type != bf.type ||
                    Mathf.Abs(af.rect.x - bf.rect.x) > 0.005f ||
                    Mathf.Abs(af.rect.y - bf.rect.y) > 0.005f ||
                    Mathf.Abs(af.rect.width - bf.rect.width) > 0.005f ||
                    Mathf.Abs(af.rect.height - bf.rect.height) > 0.005f ||
                    Mathf.Abs(af.elevation - bf.elevation) > 0.005f ||
                    Mathf.Abs(af.slabThickness - bf.slabThickness) > 0.005f)
                    return false;
            }
        }

        // Balconies comparison by ID
        int aBalcCount = a.balconies != null ? a.balconies.Count : 0;
        int bBalcCount = b.balconies != null ? b.balconies.Count : 0;
        if (aBalcCount != bBalcCount) return false;
        if (aBalcCount > 0)
        {
            var bBalcMap = new Dictionary<string, FloorPlanEditor.BalconyData>();
            for (int i = 0; i < b.balconies.Count; i++)
            {
                var bb = b.balconies[i];
                if (bb != null && !string.IsNullOrEmpty(bb.id)) bBalcMap[bb.id] = bb;
            }
            if (bBalcMap.Count != aBalcCount) return false;

            for (int i = 0; i < a.balconies.Count; i++)
            {
                var ab = a.balconies[i];
                if (ab == null || !bBalcMap.TryGetValue(ab.id, out var bb)) return false;
                if (ab.hostWallId != bb.hostWallId ||
                    Mathf.Abs(ab.offsetAlongWall - bb.offsetAlongWall) > 0.005f ||
                    Mathf.Abs(ab.width - bb.width) > 0.005f ||
                    Mathf.Abs(ab.depth - bb.depth) > 0.005f ||
                    Mathf.Abs(ab.elevation - bb.elevation) > 0.005f ||
                    Mathf.Abs(ab.slabThickness - bb.slabThickness) > 0.005f ||
                    ab.outwardSign != bb.outwardSign)
                    return false;

                if ((ab.railing == null) != (bb.railing == null)) return false;
                if (ab.railing != null && bb.railing != null)
                {
                    if (ab.railing.style != bb.railing.style ||
                        ab.railing.hasLeft != bb.railing.hasLeft ||
                        ab.railing.hasFront != bb.railing.hasFront ||
                        ab.railing.hasRight != bb.railing.hasRight ||
                        Mathf.Abs(ab.railing.height - bb.railing.height) > 0.005f)
                        return false;
                }
            }
        }

        return true;
    }

    void ClearProjectObjects()
    {
        CancelMove();
        foreach (var it in items) { it.root.SetActive(false); Destroy(it.root); }
        items.Clear(); selected = null;
        foreach (var g in building) if (g != null) { g.SetActive(false); Destroy(g); }
        building.Clear(); walls.Clear(); wallFaces.Clear(); ceilingRenderers.Clear();
        foreach (var mat in ownedMaterials) if (mat != null) Destroy(mat);
        ownedMaterials.Clear();
    }

    public void RestoreProject(ProjectData state)
    {
        // Preserve camera position and angles so undo never jerks the viewport
        Vector3 savedTargetFocus = targetFocus;
        float savedTargetYaw = targetYaw, savedTargetPitch = targetPitch, savedTargetDistance = targetDistance;

        bool layoutChanged = !LayoutMatches(state.layout, activeLayout);
        if (layoutChanged)
        {
            ClearProjectObjects();
            if (HasCustomLayout(state.layout))
            {
                GeneratePlanInternal(state.layout);
            }
            else
            {
                activeLayout = null; Width = 8; Depth = 6; Height = 2.8f;
                var old = new HashSet<Transform>(); foreach (Transform t in transform) old.Add(t);
                BuildRoom(); foreach (Transform t in transform) if (!old.Contains(t)) building.Add(t.gameObject);
                for (int i = 0; i < wallFaces.Count; i++) wallFaces[i].gameObject.name = "sample-face-" + i;
            }
            var editor = GetComponent<FloorPlanEditor>(); if (editor != null) editor.AdoptLayout(activeLayout);
        }
        else
        {
            // Layout is identical: keep architecture, only respawn furniture
            CancelMove();
            foreach (var it in items) { it.root.SetActive(false); Destroy(it.root); }
            items.Clear(); selected = null;
        }

        // Apply surface colors
        var paint = new Dictionary<string, Color>(); foreach (var s in state.surfaces) paint[s.id] = s.color;
        foreach (var face in wallFaces)
        {
            if (face != null && paint.TryGetValue(face.gameObject.name, out var c))
            {
                face.sharedMaterial.color = c;
            }
        }

        // Respawn furniture
        foreach (var d in state.items) Spawn(Copy(d));

        // Restore site environment / sunlight / indoor lighting / walkthrough eye height without snapping camera
        var sun = GetComponent<SunlightController>();
        if (sun != null && state.environment != null)
        {
            sun.ImportState(state.environment);
        }
        var lc = GetLightingController();
        if (lc != null)
        {
            if (state.environment != null)
            {
                lc.SetMasterLightsOn(state.environment.indoorLightsMasterOn);
                lc.SetColorTemperatureKelvin(state.environment.indoorLightKelvin);
                lc.SetGlobalLightMultiplier(state.environment.indoorAmbientMultiplier);
            }
            lc.RefreshAllLamps();
        }
        var wt = GetWalkthroughController();
        if (wt != null && state.environment != null)
        {
            wt.SetEyeHeight(state.environment.walkthroughEyeHeight);
        }
        var ts = GetTowerStacker();
        if (ts != null && state.environment != null)
        {
            ts.SetTowerConfig(state.environment.totalFloors, state.environment.activeFloorIndex, state.environment.floorToFloorHeight);
            ts.ApplyVisibilityForMode(CurrentCameraMode);
        }
        var soc = GetSocietyController();
        if (soc != null)
        {
            string presetName = state.environment != null ? state.environment.societyPreset : "ClearPlot";
            if (state.societyBuildings != null && state.societyBuildings.Count > 0)
            {
                soc.ImportBuildings(state.societyBuildings, presetName);
            }
            else
            {
                soc.ApplySocietyPreset(presetName);
            }
            if (ts != null) soc.SyncGroundElevation(ts.GroundElevationY);
        }
        var geo = GetGeoContextController();
        if (geo != null && state.environment != null)
        {
            geo.SetMapGroundStyle(state.environment.geoMapStyle);
            if (state.environment.surroundingsEnabled)
            {
                geo.ImportOverrides(state.osmOverrides);
                if (GeoContextController.IsOfflineSampleName(state.environment.geoLocationLabel))
                {
                    geo.LoadOfflineSample(state.environment.geoLocationLabel);
                }
                else
                {
                    geo.LoadLocation(
                        state.environment.latitude,
                        state.environment.longitude,
                        state.environment.surroundingsRadiusMeters,
                        state.environment.geoLocationLabel);
                }
            }
            else if (geo.IsGeoActive)
            {
                geo.ClearGeoContext();
            }
        }

        wallsVisible = true;
        paintMode = false;
        lastState = CaptureProject();

        // Restore camera targets
        targetFocus = savedTargetFocus;
        targetYaw = savedTargetYaw;
        targetPitch = savedTargetPitch;
        targetDistance = savedTargetDistance;
    }

    public void UndoProject()
    {
        if (planEditing) return;
        if (moving != null) { CancelMove(); message = "Placement cancelled."; return; }
        if (undoStates.Count == 0)
        {
            message = "Nothing to undo.";
            var ui = GetComponent<EditorUIManager>();
            if (ui != null) ui.ShowToast(message);
            return;
        }
        try
        {
            int lastIdx = undoStates.Count - 1;
            string target = undoStates[lastIdx];
            var state = ParseProject(target, validateLayout: false);
            string current = lastState;
            RestoreProject(state);
            undoStates.RemoveAt(lastIdx);
            redoStates.Add(current);
            message = "Undo complete.";
            isDirty = true;
            var ui = GetComponent<EditorUIManager>();
            if (ui != null) ui.ShowToast(message);
        }
        catch (Exception e)
        {
            Debug.LogError("Undo failed: " + e);
            message = "Undo failed: " + e.Message;
            var ui = GetComponent<EditorUIManager>();
            if (ui != null) ui.ShowToast(message);
        }
    }

    public void RedoProject()
    {
        if (planEditing || moving != null) return;
        if (redoStates.Count == 0)
        {
            message = "Nothing to redo.";
            var ui = GetComponent<EditorUIManager>();
            if (ui != null) ui.ShowToast(message);
            return;
        }
        try
        {
            int lastIdx = redoStates.Count - 1;
            string target = redoStates[lastIdx];
            var state = ParseProject(target, validateLayout: false);
            string current = lastState;
            RestoreProject(state);
            redoStates.RemoveAt(lastIdx);
            undoStates.Add(current);
            message = "Redo complete.";
            isDirty = true;
            var ui = GetComponent<EditorUIManager>();
            if (ui != null) ui.ShowToast(message);
        }
        catch (Exception e)
        {
            Debug.LogError("Redo failed: " + e);
            message = "Redo failed: " + e.Message;
            var ui = GetComponent<EditorUIManager>();
            if (ui != null) ui.ShowToast(message);
        }
    }

    public void SaveFullProject()
    {
        if (moving != null) { message = "Finish or cancel placement before saving."; return; }
        try
        {
            string json = CaptureProject(); ParseProject(json, validateLayout: true);
            string temporary = FullProjectPath + ".tmp";
            File.WriteAllText(temporary, json);
            if (File.Exists(FullProjectPath)) File.Copy(FullProjectPath, FullProjectPath + ".bak", true);
            File.Copy(temporary, FullProjectPath, true); File.Delete(temporary);
            message = "Full project saved. File path printed in Console.";
            Debug.Log(FullProjectPath);
            isDirty = false;
        }
        catch (Exception e) { message = "Save failed: " + e.Message; }
    }

    public void LoadFullProject()
    {
        if (moving != null) { message = "Finish or cancel placement before loading."; return; }
        try
        {
            string loadPath = File.Exists(FullProjectPath) ? FullProjectPath : LegacyV3ProjectPath;
            if (!File.Exists(loadPath)) { message = "No saved project found yet."; return; }
            var state = ParseProject(File.ReadAllText(loadPath), validateLayout: true);
            RestoreProject(state); undoStates.Clear(); redoStates.Clear();
            message = "Full project restored. Undo history starts here.";
            isDirty = false;
        }
        catch (Exception e) { message = "Load failed: " + e.Message; }
    }

    public void ResetProjectHistory()
    {
        undoStates.Clear();
        redoStates.Clear();
        lastState = CaptureProject();
        historyReady = true;
        isDirty = false;
    }
}
