# Complete Project Scripts Archive
Last updated: 2026-11-30 00:16:12

## Table of Contents
1. [Assets/Scripts/InteriorPrototype.cs](#1-assetsscriptsinteriorprototypecs)
2. [Assets/Scripts/InteriorPrototype.Project.cs](#2-assetsscriptsinteriorprototypeprojectcs)
3. [Assets/Scripts/SolarMath.cs](#3-assetsscriptssolarmathcs)
4. [Assets/Scripts/SunlightController.cs](#4-assetsscriptssunlightcontrollercs)
5. [Assets/Scripts/WalkthroughController.cs](#5-assetsscriptswalkthroughcontrollercs)
6. [Assets/Scripts/LightingAtmosphereController.cs](#6-assetsscriptslightingatmospherecontrollercs)
7. [Assets/Scripts/TowerStacker.cs](#7-assetsscriptstowerstackercs)
8. [Assets/Scripts/SocietyLayoutController.cs](#8-assetsscriptssocietylayoutcontrollercs)
9. [Assets/Scripts/SunlightAuditUtility.cs](#9-assetsscriptssunlightauditutilitycs)
10. [Assets/Scripts/EditorUIManager.cs](#10-assetsscriptseditoruimanagercs)
11. [Assets/Scripts/FloorPlanEditor.cs](#11-assetsscriptsfloorplaneditorcs)
12. [Assets/Editor/SetupPrototypeScene.cs](#12-assetseditorsetupprototypescenecs)
13. [Assets/Editor/Phase1VerifyTools.cs](#13-assetseditorphase1verifytoolscs)
14. [Assets/Editor/Phase2VerifyTools.cs](#14-assetseditorphase2verifytoolscs)
15. [Assets/Editor/Phase3VerifyTools.cs](#15-assetseditorphase3verifytoolscs)
16. [Assets/Scripts/GeoMath.cs](#16-assetsscriptsgeomathcs)
17. [Assets/Scripts/PolygonExtruder.cs](#17-assetsscriptspolygonextrudercs)
18. [Assets/Scripts/OsmDataClient.cs](#18-assetsscriptsosmdataclientcs)
19. [Assets/Scripts/MapTileGroundBuilder.cs](#19-assetsscriptsmaptilegroundbuildercs)
20. [Assets/Scripts/GeoContextController.cs](#20-assetsscriptsgeocontextcontrollercs)
21. [Assets/Editor/Phase4VerifyTools.cs](#21-assetseditorphase4verifytoolscs)

---

## 1. Assets/Scripts/InteriorPrototype.cs
```csharp
using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

// Attach to an empty GameObject in a new Unity 3D scene.
// Uses legacy input: set Active Input Handling to Both or Input Manager (Old).
public partial class InteriorPrototype : MonoBehaviour
{
    public enum SurfaceCategory
    {
        Floor,
        Wall,
        Railing,
        Furniture,
        Preview,
        Ceiling
    }

    public enum CeilingRenderMode
    {
        ShadowsOnly,
        Visible,
        Off
    }

    public enum CameraMode
    {
        Orbit,
        TopDown,
        Walkthrough,
        TowerOverview
    }

    public CameraMode CurrentCameraMode { get; private set; } = CameraMode.Orbit;
    public bool IsWalkthroughActive => CurrentCameraMode == CameraMode.Walkthrough;
    public bool IsTowerOverviewActive => CurrentCameraMode == CameraMode.TowerOverview;
    public event Action<CameraMode> OnCameraModeChanged;
    public event Action OnArchitectureRebuilt;
    public event Action<OsmBuildingHandle> OnSurroundingBuildingSelected;

    public class SurfaceClassifier : MonoBehaviour
    {
        public SurfaceCategory category = SurfaceCategory.Floor;
        public string surfaceId;
        public float elevation;
        public Rect bounds; // For Floor surface
    }

    [Serializable] public class ItemData
    {
        public string id = Guid.NewGuid().ToString("N");
        public string kind;
        public Vector3 position;
        public float rotation;
        public Color color = Color.white;
        public float intensity = 2f;
        public float range = 8f;
        public bool enabled = true;
        public string supportingSurfaceId;
    }
    [Serializable] public class SaveData
    {
        public int version = 1;
        public List<ItemData> items = new List<ItemData>();
        public List<Color> wallColors = new List<Color>();
    }
    public class Item
    {
        public ItemData data;
        public GameObject root;
        public Light light;
    }
    readonly List<Item> items = new List<Item>();
    readonly List<Renderer> wallFaces = new List<Renderer>();
    readonly List<GameObject> walls = new List<GameObject>();
    readonly List<Renderer> ceilingRenderers = new List<Renderer>();
    CeilingRenderMode ceilingMode = CeilingRenderMode.ShadowsOnly;
    readonly List<Material> ownedMaterials = new List<Material>();
    Color[] palette => LightingAtmosphereController.TropicalPaletteColors;
    WalkthroughController walkthroughController;
    LightingAtmosphereController lightingController;
    TowerStacker towerStacker;
    SocietyLayoutController societyController;
    GeoContextController geoContextController;
    bool towerOverviewLeftDown;
    Vector2 towerOverviewLeftDownPos;
    bool savedWallsVisible = true;
    CeilingRenderMode savedCeilingMode = CeilingRenderMode.ShadowsOnly;
    bool savedTopDown;
    int lastCameraModeSwitchFrame = -1;
    Camera cam;
    Material baseMaterial;
    Item selected, moving;
    ItemData beforeMove;
    bool newPlacement, paintMode, wallsVisible = true, topDown;
    bool spaceHoldTopDown;
    Color activeColor;

    // Modern uGUI switch (Phase 4B)
    public bool useUGUI = true;

    // Smooth Camera Targets and Velocities
    Vector3 targetFocus = new Vector3(0, 1, 0), currentFocus = new Vector3(0, 1, 0), focusVelocity;
    float targetYaw = 35f, currentYaw = 35f, yawVelocity;
    float targetPitch = 48f, currentPitch = 48f, pitchVelocity;
    float targetDistance = 12f, currentDistance = 12f, distanceVelocity;

    // Snapping & Offset
    readonly float[] posSnapOptions = { 0f, 0.05f, 0.1f, 0.25f, 0.5f };
    readonly string[] posSnapLabels = { "Off", "0.05m", "0.1m", "0.25m", "0.5m" };
    int posSnapIndex = 2; // Default 0.1m
    readonly float[] rotSnapOptions = { 5f, 15f, 45f, 90f };
    readonly string[] rotSnapLabels = { "5°", "15°", "45°", "90°" };
    int rotSnapIndex = 1; // Default 15°
    Vector3 grabOffset = Vector3.zero;

    // Visual selection and validation
    GameObject selectionBox;
    string placementReason = "";
    bool placementValid = true;

    string message = "Choose furniture or click an existing item.";
    float Width = 8, Depth = 6, Height = 2.8f;
    const float Panel = 300;
    public bool planEditing;
    readonly List<GameObject> building = new List<GameObject>();

    public void GeneratePlan(FloorPlanEditor.Plan plan)
    {
        GeneratePlanInternal(plan);
        ResetProjectHistory();
    }

    public void GeneratePlanInternal(FloorPlanEditor.Plan plan)
    {
        activeLayout = JsonUtility.FromJson<FloorPlanEditor.Plan>(JsonUtility.ToJson(plan));
        CancelMove();
        foreach (var it in items) Destroy(it.root);
        items.Clear(); selected = null;
        foreach (var g in building) if (g != null) Destroy(g);
        building.Clear(); walls.Clear(); wallFaces.Clear(); ceilingRenderers.Clear();
        Width = plan.width; Depth = plan.depth; Height = plan.height;
        var previous = new HashSet<Transform>(); foreach (Transform t in transform) previous.Add(t);

        // Ensure floorAreas list exists and contains at least one primary area
        if (plan.floorAreas == null) plan.floorAreas = new List<FloorPlanEditor.FloorArea>();
        if (plan.floorAreas.Count == 0)
        {
            plan.floorAreas.Add(new FloorPlanEditor.FloorArea
            {
                id = "main_floor_area",
                type = "Interior",
                rect = new Rect(-Width / 2f, -Depth / 2f, Width, Depth),
                elevation = 0f,
                slabThickness = 0.2f,
                finishColor = new Color(.56f, .44f, .32f)
            });
        }

        // 1. Build Floor Areas
        foreach (var fa in plan.floorAreas)
        {
            Vector3 slabPos = new Vector3(fa.rect.center.x, fa.elevation - fa.slabThickness * 0.5f, fa.rect.center.y);
            Vector3 slabSize = new Vector3(fa.rect.width, fa.slabThickness, fa.rect.height);
            Box("Floor_" + fa.type, transform, slabPos, slabSize, fa.finishColor, true, SurfaceCategory.Floor, fa.id, fa.elevation, fa.rect);
        }

        // 2. Build Walls & Openings
        foreach (var wall in plan.walls)
        {
            Vector2 delta = wall.b - wall.a; float length = delta.magnitude;
            if (length < .05f) continue;
            var openings = new List<FloorPlanEditor.Opening>(wall.openings);
            openings.Sort((a, b) => a.center.CompareTo(b.center));
            float cursor = 0;
            Action<float, float, float, float> segment = (start, end, bottom, top) =>
            {
                if (end - start < .001f || top - bottom < .001f) return;
                Vector2 p = wall.a + delta.normalized * ((start + end) / 2);
                int index = walls.Count;
                Wall(Vector3.zero, new Vector3(end - start, top - bottom, plan.thickness), true, wall.id);
                var root = walls[index]; root.transform.localPosition = new Vector3(p.x, (bottom + top) / 2, p.y);
                root.transform.localRotation = Quaternion.Euler(0, -Mathf.Atan2(delta.y, delta.x) * Mathf.Rad2Deg, 0);
                string key = wall.id + ":" + start.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + ":" + end.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + ":" + bottom.ToString("R", System.Globalization.CultureInfo.InvariantCulture);
                wallFaces[wallFaces.Count - 2].gameObject.name = key + ":sideA";
                wallFaces[wallFaces.Count - 1].gameObject.name = key + ":sideB";
            };
            foreach (var o in openings)
            {
                float left = o.center - o.width / 2, right = o.center + o.width / 2;
                segment(cursor, left, 0, plan.height);
                segment(left, right, 0, o.sill);
                segment(left, right, o.sill + o.height, plan.height);
                cursor = right;
            }
            segment(cursor, length, 0, plan.height);
        }

        // 3. Build Balconies & Railings
        BuildBalconies(plan);

        // 4. Build Ceiling Slabs (Interior floor areas ONLY — never over Balcony/Terrace/Patio)
        foreach (var fa in plan.floorAreas)
        {
            if (fa == null || fa.type != "Interior") continue;
            Vector3 ceilPos = new Vector3(fa.rect.center.x, fa.elevation + plan.height + 0.1f, fa.rect.center.y);
            Vector3 ceilSize = new Vector3(fa.rect.width + plan.thickness, 0.2f, fa.rect.height + plan.thickness);
            var ceilObj = Box("Ceiling_" + fa.id, transform, ceilPos, ceilSize, new Color(0.95f, 0.94f, 0.91f), false, SurfaceCategory.Ceiling, "ceiling_" + fa.id, fa.elevation + plan.height, fa.rect);
            var r = ceilObj.GetComponent<Renderer>();
            if (r != null) ceilingRenderers.Add(r);
        }
        ApplyCeilingRenderMode();

        foreach (Transform t in transform) if (!previous.Contains(t)) building.Add(t.gameObject);
        wallsVisible = true;
        targetFocus = new Vector3(0, 1, 0);
        targetDistance = Mathf.Max(Width, Depth) * 1.5f;
        message = "Layout generated. Ready to decorate.";
        NotifyArchitectureRebuilt();
    }

    void BuildBalconies(FloorPlanEditor.Plan plan)
    {
        if (plan == null || plan.balconies == null || plan.balconies.Count == 0) return;

        foreach (var b in plan.balconies)
        {
            if (b == null || string.IsNullOrEmpty(b.hostWallId)) continue;
            var host = plan.walls != null ? plan.walls.Find(w => w.id == b.hostWallId) : null;
            if (host == null) continue;

            Vector2 wallDir = (host.b - host.a).normalized;
            Vector2 wallNormal = new Vector2(-wallDir.y, wallDir.x) * b.outwardSign;

            Vector2 attachPt = host.a + wallDir * b.offsetAlongWall;
            Vector2 balconyCenter = attachPt + wallDir * (b.width * 0.5f) + wallNormal * (b.depth * 0.5f);

            // Balcony root local coordinate system:
            // Local +X = along wallDir (host.b - host.a)
            // Local +Z = along wallNormal (outward perpendicular into the exterior)
            // Local Y = up
            Vector3 worldForward = new Vector3(wallNormal.x, 0, wallNormal.y);
            Vector3 worldRight = new Vector3(wallDir.x, 0, wallDir.y);
            Quaternion balcRot = Quaternion.LookRotation(worldForward, Vector3.up);

            var balconyRoot = new GameObject("Balcony_" + b.id);
            balconyRoot.transform.SetParent(transform, false);
            balconyRoot.transform.localPosition = new Vector3(balconyCenter.x, b.elevation, balconyCenter.y);
            balconyRoot.transform.localRotation = balcRot;

            // Register floor area bounds in plan coordinates
            Rect floorRect = new Rect(balconyCenter.x - b.width * 0.5f, balconyCenter.y - b.depth * 0.5f, b.width, b.depth);
            if (string.IsNullOrEmpty(b.floorAreaId)) b.floorAreaId = Guid.NewGuid().ToString("N");

            var fa = plan.floorAreas != null ? plan.floorAreas.Find(f => f.id == b.floorAreaId) : null;
            if (fa == null)
            {
                fa = new FloorPlanEditor.FloorArea
                {
                    id = b.floorAreaId,
                    type = "Balcony",
                    rect = floorRect,
                    elevation = b.elevation,
                    slabThickness = b.slabThickness,
                    finishColor = new Color(0.50f, 0.48f, 0.45f)
                };
                if (plan.floorAreas == null) plan.floorAreas = new List<FloorPlanEditor.FloorArea>();
                plan.floorAreas.Add(fa);
            }
            else
            {
                fa.rect = floorRect;
                fa.elevation = b.elevation;
                fa.slabThickness = b.slabThickness;
            }

            // Balcony slab: width along local X, slabThickness along Y, depth along local Z
            Box("BalconySlab", balconyRoot.transform,
                new Vector3(0, -b.slabThickness * 0.5f, 0),
                new Vector3(b.width, b.slabThickness, b.depth),
                fa.finishColor, true, SurfaceCategory.Floor, b.floorAreaId, b.elevation, floorRect);

            // Balcony Railings:
            // Host wall is at local Z = -hd (attached to house; NO railing here)
            // Far exterior edge is at local Z = +hd (front railing)
            // Left exposed edge is at local X = -hw (spans along Z from -hd to +hd)
            // Right exposed edge is at local X = +hw (spans along Z from -hd to +hd)
            if (b.railing != null)
            {
                float rh = b.railing.height;
                float hw = b.width * 0.5f;
                float hd = b.depth * 0.5f;

                // Left exposed edge (x = -hw, spans along z from -hd to +hd)
                if (b.railing.hasLeft)
                {
                    BuildRailingEdge(balconyRoot.transform, new Vector3(-hw, 0, 0), b.depth, rh, b.railing.style, alongLocalX: false);
                }

                // Front exposed edge (z = +hd, spans along x from -hw to +hw, away from house)
                if (b.railing.hasFront)
                {
                    BuildRailingEdge(balconyRoot.transform, new Vector3(0, 0, hd), b.width, rh, b.railing.style, alongLocalX: true);
                }

                // Right exposed edge (x = +hw, spans along z from -hd to +hd)
                if (b.railing.hasRight)
                {
                    BuildRailingEdge(balconyRoot.transform, new Vector3(hw, 0, 0), b.depth, rh, b.railing.style, alongLocalX: false);
                }
            }
        }
    }

    void BuildRailingEdge(Transform parent, Vector3 centerOffset, float length, float height, string style, bool alongLocalX)
    {
        var edgeObj = new GameObject("RailingEdge");
        edgeObj.transform.SetParent(parent, false);
        edgeObj.transform.localPosition = centerOffset;

        float postThick = 0.05f;
        Color railMetal = new Color(0.18f, 0.20f, 0.24f);
        Color glassTint = new Color(0.75f, 0.88f, 0.98f, 0.55f);

        // Top handrail
        Vector3 railSize = alongLocalX ? new Vector3(length, 0.04f, 0.05f) : new Vector3(0.05f, 0.04f, length);
        Box("Handrail", edgeObj.transform, new Vector3(0, height - 0.02f, 0), railSize, railMetal, true, SurfaceCategory.Railing);

        // Corner posts at ends
        float halfLen = length * 0.5f;
        Vector3 post1Pos = alongLocalX ? new Vector3(-halfLen + postThick * 0.5f, height * 0.5f, 0) : new Vector3(0, height * 0.5f, -halfLen + postThick * 0.5f);
        Vector3 post2Pos = alongLocalX ? new Vector3(halfLen - postThick * 0.5f, height * 0.5f, 0) : new Vector3(0, height * 0.5f, halfLen - postThick * 0.5f);
        Vector3 postSize = new Vector3(postThick, height, postThick);

        Box("Post", edgeObj.transform, post1Pos, postSize, railMetal, true, SurfaceCategory.Railing);
        Box("Post", edgeObj.transform, post2Pos, postSize, railMetal, true, SurfaceCategory.Railing);

        // Style in-fills
        if (style == "Glass")
        {
            Vector3 glassSize = alongLocalX ? new Vector3(length - postThick * 2f, height - 0.10f, 0.02f) : new Vector3(0.02f, height - 0.10f, length - postThick * 2f);
            Box("GlassPanel", edgeObj.transform, new Vector3(0, (height - 0.10f) * 0.5f + 0.04f, 0), glassSize, glassTint, true, SurfaceCategory.Railing);
        }
        else if (style == "Horizontal bars")
        {
            int numBars = 3;
            float stepY = (height - 0.15f) / (numBars + 1);
            for (int i = 1; i <= numBars; i++)
            {
                float barY = 0.06f + i * stepY;
                Vector3 barSize = alongLocalX ? new Vector3(length - postThick * 2f, 0.02f, 0.02f) : new Vector3(0.02f, 0.02f, length - postThick * 2f);
                Box("Bar", edgeObj.transform, new Vector3(0, barY, 0), barSize, railMetal, true, SurfaceCategory.Railing);
            }
        }
        else
        {
            // "Vertical bars"
            int numPickets = Mathf.Max(2, Mathf.RoundToInt(length / 0.14f));
            float step = (length - postThick * 2f) / (numPickets + 1);
            float picketH = height - 0.06f;

            for (int i = 1; i <= numPickets; i++)
            {
                float pDist = -halfLen + postThick + i * step;
                Vector3 pPos = alongLocalX ? new Vector3(pDist, picketH * 0.5f + 0.02f, 0) : new Vector3(0, picketH * 0.5f + 0.02f, pDist);
                Box("Picket", edgeObj.transform, pPos, new Vector3(0.02f, picketH, 0.02f), railMetal, true, SurfaceCategory.Railing);
            }
        }
    }

    string SavePath => Path.Combine(Application.persistentDataPath, "interior-prototype.json");

    void Start()
    {
        Shader shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null) shader = Shader.Find("Standard");
        if (shader == null) { Debug.LogError("No supported Lit shader found."); enabled = false; return; }
        baseMaterial = new Material(shader);
        activeColor = palette[0];
        cam = Camera.main;
        if (cam == null) { var c = new GameObject("Editor Camera"); cam = c.AddComponent<Camera>(); c.tag = "MainCamera"; c.AddComponent<AudioListener>(); }
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = new Color(.12f, .15f, .18f);
        cam.nearClipPlane = .05f;
        cam.farClipPlane = 1000f;
        RenderSettings.ambientLight = new Color(.4f, .4f, .4f);

        currentFocus = targetFocus;
        currentYaw = targetYaw;
        currentPitch = targetPitch;
        currentDistance = targetDistance;

        var existing = new HashSet<Transform>(); foreach (Transform t in transform) existing.Add(t);
        BuildRoom();
        foreach (Transform t in transform) if (!existing.Contains(t)) building.Add(t.gameObject);
        for (int i = 0; i < wallFaces.Count; i++) wallFaces[i].gameObject.name = "sample-face-" + i;

        // Attach headless real-sunlight, indoor lighting, walkthrough, tower, and society controllers before initial history snapshot
        if (GetComponent<SunlightController>() == null)
        {
            gameObject.AddComponent<SunlightController>();
        }
        lightingController = GetComponent<LightingAtmosphereController>();
        if (lightingController == null)
        {
            lightingController = gameObject.AddComponent<LightingAtmosphereController>();
        }
        walkthroughController = GetComponent<WalkthroughController>();
        if (walkthroughController == null)
        {
            walkthroughController = gameObject.AddComponent<WalkthroughController>();
        }
        towerStacker = GetComponent<TowerStacker>();
        if (towerStacker == null)
        {
            towerStacker = gameObject.AddComponent<TowerStacker>();
        }
        societyController = GetComponent<SocietyLayoutController>();
        if (societyController == null)
        {
            societyController = gameObject.AddComponent<SocietyLayoutController>();
        }
        if (GetComponent<MapTileGroundBuilder>() == null)
        {
            gameObject.AddComponent<MapTileGroundBuilder>();
        }
        geoContextController = GetComponent<GeoContextController>();
        if (geoContextController == null)
        {
            geoContextController = gameObject.AddComponent<GeoContextController>();
        }

        OnCameraModeChanged += HandleCameraModeChanged;
        towerStacker.RebuildFromActivePlan(GetActivePlan(), Width, Depth, Height);
        towerStacker.ApplyVisibilityForMode(CurrentCameraMode);
        ApplyUrpShadowProfile(CurrentCameraMode);

        InitializeProjectHistory();

        // Initialize modern uGUI manager if not already present
        if (GetComponent<EditorUIManager>() == null)
        {
            gameObject.AddComponent<EditorUIManager>();
        }
    }

    void EnsureBaseMaterial()
    {
        if (baseMaterial != null) return;
        Shader shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null) shader = Shader.Find("Standard");
        if (shader == null) shader = Shader.Find("Diffuse");
        if (shader != null) baseMaterial = new Material(shader);
    }

    GameObject Box(string name, Transform parent, Vector3 pos, Vector3 size, Color color, bool collider = true, SurfaceCategory category = SurfaceCategory.Floor, string surfaceId = null, float elevation = 0f, Rect bounds = default)
    {
        EnsureBaseMaterial();
        var g = GameObject.CreatePrimitive(PrimitiveType.Cube);
        g.name = name; g.transform.SetParent(parent, false);
        g.transform.localPosition = pos; g.transform.localScale = size;
        var mat = baseMaterial != null ? new Material(baseMaterial) : new Material(Shader.Find("Standard"));
        mat.color = color; ownedMaterials.Add(mat);
        g.GetComponent<Renderer>().sharedMaterial = mat;
        if (!collider) g.GetComponent<Collider>().enabled = false;

        var classifier = g.AddComponent<SurfaceClassifier>();
        classifier.category = category;
        classifier.surfaceId = surfaceId ?? Guid.NewGuid().ToString("N");
        classifier.elevation = elevation;
        classifier.bounds = bounds;

        return g;
    }

    void Wall(Vector3 pos, Vector3 size, bool alongX, string wallId = null)
    {
        var root = new GameObject("Wall section"); root.transform.SetParent(transform, false); walls.Add(root);
        var core = Box("Wall core", root.transform, pos, size, palette[0], true, SurfaceCategory.Wall, wallId);
        var coreRenderer = core.GetComponent<Renderer>();
        if (coreRenderer != null) coreRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.TwoSided;
        for (int side = -1; side <= 1; side += 2)
        {
            var p = pos; var s = size;
            if (alongX) { p.z += side * (size.z / 2 + .006f); s.z = .01f; }
            else { p.x += side * (size.x / 2 + .006f); s.x = .01f; }
            wallFaces.Add(Box("Paintable wall face", root.transform, p, s, palette[0], true, SurfaceCategory.Wall, wallId).GetComponent<Renderer>());
        }
    }

    void BuildRoom()
    {
        Box("Floor", transform, new Vector3(0, -.1f, 0), new Vector3(Width, .2f, Depth), new Color(.56f, .44f, .32f), true, SurfaceCategory.Floor, "default_interior_floor", 0f, new Rect(-Width / 2, -Depth / 2, Width, Depth));
        Wall(new Vector3(-4, 1.4f, 0), new Vector3(.15f, Height, 6), false, "default_wall_left");
        Wall(new Vector3(4, 1.4f, 0), new Vector3(.15f, Height, 6), false, "default_wall_right");
        Wall(new Vector3(-2.25f, 1.4f, -3), new Vector3(3.5f, Height, .15f), true, "default_wall_back_left");
        Wall(new Vector3(2.25f, 1.4f, -3), new Vector3(3.5f, Height, .15f), true, "default_wall_back_right");
        Wall(new Vector3(0, 2.45f, -3), new Vector3(1, .7f, .15f), true, "default_wall_back_top");
        Wall(new Vector3(-2.5f, 1.4f, 3), new Vector3(3, Height, .15f), true, "default_wall_front_left");
        Wall(new Vector3(2.5f, 1.4f, 3), new Vector3(3, Height, .15f), true, "default_wall_front_right");
        Wall(new Vector3(0, .5f, 3), new Vector3(2, 1, .15f), true, "default_wall_front_bottom");
        Wall(new Vector3(0, 2.5f, 3), new Vector3(2, .6f, .15f), true, "default_wall_front_top");
        Box("Window lower frame", transform, new Vector3(0, 1.03f, 3), new Vector3(2, .06f, .18f), Color.white, true, SurfaceCategory.Wall);
        Box("Window upper frame", transform, new Vector3(0, 2.17f, 3), new Vector3(2, .06f, .18f), Color.white, true, SurfaceCategory.Wall);
        for (int s = -1; s <= 1; s += 2) Box("Window side frame", transform, new Vector3(s * .97f, 1.6f, 3), new Vector3(.06f, 1.2f, .18f), Color.white, true, SurfaceCategory.Wall);

        var ceilObj = Box("Ceiling", transform, new Vector3(0, Height + 0.1f, 0), new Vector3(Width + 0.15f, 0.2f, Depth + 0.15f), new Color(0.95f, 0.94f, 0.91f), false, SurfaceCategory.Ceiling, "default_interior_ceiling", Height, new Rect(-Width / 2f, -Depth / 2f, Width, Depth));
        var ceilRenderer = ceilObj.GetComponent<Renderer>();
        if (ceilRenderer != null) ceilingRenderers.Add(ceilRenderer);
        ApplyCeilingRenderMode();
        NotifyArchitectureRebuilt();
    }

    void NotifyArchitectureRebuilt()
    {
        if (towerStacker != null)
        {
            towerStacker.RebuildFromActivePlan(GetActivePlan(), Width, Depth, Height);
            towerStacker.ApplyVisibilityForMode(CurrentCameraMode);
        }
        if (geoContextController != null)
        {
            geoContextController.ReapplyPlotClipping();
        }
        OnArchitectureRebuilt?.Invoke();
    }

    void HandleCameraModeChanged(CameraMode mode)
    {
        if (towerStacker != null)
        {
            towerStacker.ApplyVisibilityForMode(mode);
        }
        ApplyUrpShadowProfile(mode);
    }

    public void ApplyUrpShadowProfile(CameraMode mode)
    {
        var urp = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
        if (urp == null) return;
        if (mode == CameraMode.TowerOverview)
        {
            urp.shadowDistance = 350f;
            urp.cascade4Split = new Vector3(0.08f, 0.25f, 0.55f);
        }
        else
        {
            urp.shadowDistance = 180f;
            urp.cascade4Split = new Vector3(0.04f, 0.14f, 0.38f);
        }
    }

    static readonly Color SoftWhite = new Color(0.96f, 0.96f, 0.98f, 1f);
    static readonly Color WoodLegCol = new Color(0.24f, 0.18f, 0.14f, 1f);
    static readonly Color MetalCol = new Color(0.22f, 0.24f, 0.28f, 1f);

    public static bool IsWallMounted(string kind) => kind == "Painting" || kind == "Mirror" || kind == "Wall clock" || kind == "Wall panel";
    public static bool IsFloorCovering(string kind) => kind == "Carpet" || kind == "Round carpet" || kind == "Runner rug";
    public static bool IsLight(string kind) => kind == "Ceiling light" || kind == "Floor lamp" || kind == "Arc Floor Lamp";

    Item Spawn(ItemData d)
    {
        var it = new Item { data = d, root = new GameObject(d.kind) };
        it.root.transform.SetParent(transform, false);
        Vector3 size = Footprint(d.kind);

        if (IsLight(d.kind))
        {
            BuildLight(it, d, size);
        }
        else if (IsFloorCovering(d.kind))
        {
            BuildCarpet(it, d, size);
        }
        else if (IsWallMounted(d.kind))
        {
            BuildWallDecor(it, d, size);
        }
        else if (d.kind.Contains("Sofa") || d.kind == "Loveseat" || d.kind.Contains("Lounger"))
        {
            BuildSofa(it, d, size);
        }
        else if (d.kind.Contains("Bed"))
        {
            BuildBed(it, d, size);
        }
        else if (d.kind.Contains("Chair") || d.kind.Contains("Stool") || d.kind.Contains("Armchair"))
        {
            BuildChair(it, d, size);
        }
        else if (d.kind.Contains("Table") || d.kind.Contains("Desk"))
        {
            BuildTable(it, d, size);
        }
        else
        {
            Box("Body", it.root.transform, new Vector3(0, size.y / 2f, 0), size, d.color);
        }

        items.Add(it);
        var sc = it.root.AddComponent<SurfaceClassifier>();
        sc.category = SurfaceCategory.Furniture;
        sc.surfaceId = d.id;
        Apply(it);
        GetLightingController()?.RefreshAllLamps();
        return it;
    }

    void BuildSofa(Item it, ItemData d, Vector3 size)
    {
        var t = it.root.transform;
        if (d.kind == "L-Sectional Sofa")
        {
            Box("Body", t, new Vector3(-0.35f, 0.15f, 0), new Vector3(1.7f, 0.3f, 0.9f), d.color);
            Box("Back", t, new Vector3(-0.35f, 0.52f, -0.38f), new Vector3(1.7f, 0.44f, 0.14f), d.color);
            Box("ArmL", t, new Vector3(-1.12f, 0.42f, 0), new Vector3(0.16f, 0.35f, 0.9f), d.color);

            Box("Body", t, new Vector3(0.85f, 0.15f, 0.45f), new Vector3(0.7f, 0.3f, 1.8f), d.color);
            Box("ArmR", t, new Vector3(1.12f, 0.42f, 0.45f), new Vector3(0.16f, 0.35f, 1.8f), d.color);

            Box("SoftCushion", t, new Vector3(-0.7f, 0.35f, 0.05f), new Vector3(0.65f, 0.12f, 0.65f), SoftWhite, false);
            Box("SoftCushion", t, new Vector3(0f, 0.35f, 0.05f), new Vector3(0.65f, 0.12f, 0.65f), SoftWhite, false);
            Box("SoftCushion", t, new Vector3(0.85f, 0.35f, 0.45f), new Vector3(0.65f, 0.12f, 1.4f), SoftWhite, false);

            Box("SoftCushion", t, new Vector3(-0.7f, 0.56f, -0.31f), new Vector3(0.62f, 0.32f, 0.12f), SoftWhite, false);
            Box("SoftCushion", t, new Vector3(0f, 0.56f, -0.31f), new Vector3(0.62f, 0.32f, 0.12f), SoftWhite, false);
        }
        else if (d.kind == "Loveseat")
        {
            Box("Body", t, new Vector3(0, 0.16f, 0), new Vector3(size.x, 0.32f, size.z), d.color);
            Box("Back", t, new Vector3(0, 0.52f, -size.z * 0.5f + 0.08f), new Vector3(size.x, 0.45f, 0.16f), d.color);
            Box("ArmL", t, new Vector3(-size.x * 0.5f + 0.08f, 0.44f, 0), new Vector3(0.16f, 0.36f, size.z), d.color);
            Box("ArmR", t, new Vector3(size.x * 0.5f - 0.08f, 0.44f, 0), new Vector3(0.16f, 0.36f, size.z), d.color);

            float cw = (size.x - 0.34f) * 0.5f;
            Box("SoftCushion", t, new Vector3(-cw * 0.52f, 0.38f, 0.06f), new Vector3(cw * 0.94f, 0.13f, size.z * 0.72f), SoftWhite, false);
            Box("SoftCushion", t, new Vector3(cw * 0.52f, 0.38f, 0.06f), new Vector3(cw * 0.94f, 0.13f, size.z * 0.72f), SoftWhite, false);
            Box("SoftCushion", t, new Vector3(-cw * 0.52f, 0.56f, -size.z * 0.5f + 0.17f), new Vector3(cw * 0.92f, 0.32f, 0.12f), SoftWhite, false);
            Box("SoftCushion", t, new Vector3(cw * 0.52f, 0.56f, -size.z * 0.5f + 0.17f), new Vector3(cw * 0.92f, 0.32f, 0.12f), SoftWhite, false);
        }
        else if (d.kind == "Daybed Lounger")
        {
            Box("Body", t, new Vector3(0, 0.10f, 0), new Vector3(size.x, 0.20f, size.z), d.color);
            for (int sx = -1; sx <= 1; sx += 2)
                for (int sz = -1; sz <= 1; sz += 2)
                    Box("Leg", t, new Vector3(sx * (size.x * 0.45f), 0.04f, sz * (size.z * 0.42f)), new Vector3(0.06f, 0.08f, 0.06f), WoodLegCol, false);

            Box("SoftCushion", t, new Vector3(0, 0.28f, 0), new Vector3(size.x * 0.96f, 0.16f, size.z * 0.92f), SoftWhite, false);
            Box("Pillow", t, new Vector3(-size.x * 0.5f + 0.22f, 0.44f, 0), new Vector3(0.24f, 0.18f, size.z * 0.85f), SoftWhite, false);
        }
        else
        {
            // Standard 3-Seater Sofa ("Sofa" or "3-Seater Sofa")
            Box("Body", t, new Vector3(0, 0.16f, 0), new Vector3(size.x, 0.32f, size.z), d.color);
            Box("Back", t, new Vector3(0, 0.54f, -size.z * 0.5f + 0.08f), new Vector3(size.x, 0.46f, 0.16f), d.color);
            Box("ArmL", t, new Vector3(-size.x * 0.5f + 0.08f, 0.44f, 0), new Vector3(0.16f, 0.36f, size.z), d.color);
            Box("ArmR", t, new Vector3(size.x * 0.5f - 0.08f, 0.44f, 0), new Vector3(0.16f, 0.36f, size.z), d.color);

            for (int sx = -1; sx <= 1; sx += 2)
                for (int sz = -1; sz <= 1; sz += 2)
                    Box("Leg", t, new Vector3(sx * (size.x * 0.46f), 0.05f, sz * (size.z * 0.42f)), new Vector3(0.06f, 0.10f, 0.06f), WoodLegCol, false);

            float cw = (size.x - 0.34f) / 3f;
            for (int i = 0; i < 3; i++)
            {
                float cx = -cw + i * cw;
                Box("SoftCushion", t, new Vector3(cx, 0.38f, 0.06f), new Vector3(cw * 0.94f, 0.13f, size.z * 0.72f), SoftWhite, false);
                Box("SoftCushion", t, new Vector3(cx, 0.58f, -size.z * 0.5f + 0.18f), new Vector3(cw * 0.92f, 0.34f, 0.12f), SoftWhite, false);
            }
        }
    }

    void BuildBed(Item it, ItemData d, Vector3 size)
    {
        var t = it.root.transform;
        if (d.kind == "Single Bed")
        {
            Box("Headboard", t, new Vector3(0, size.y * 0.5f, size.z * 0.5f - 0.05f), new Vector3(size.x, size.y, 0.10f), d.color);
            Box("Body", t, new Vector3(0, 0.18f, 0), new Vector3(size.x, 0.34f, size.z - 0.10f), d.color);
            Box("Mattress", t, new Vector3(0, 0.42f, -0.05f), new Vector3(size.x * 0.92f, 0.22f, size.z * 0.88f), SoftWhite, false);
            Box("Pillow", t, new Vector3(0, 0.57f, size.z * 0.32f), new Vector3(size.x * 0.65f, 0.12f, 0.36f), SoftWhite, false);
        }
        else if (d.kind == "Bunk Bed")
        {
            float postH = size.y;
            for (int sx = -1; sx <= 1; sx += 2)
                for (int sz = -1; sz <= 1; sz += 2)
                    Box("Post", t, new Vector3(sx * (size.x * 0.46f), postH * 0.5f, sz * (size.z * 0.46f)), new Vector3(0.08f, postH, 0.08f), d.color);

            Box("Body", t, new Vector3(0, 0.28f, 0), new Vector3(size.x * 0.92f, 0.18f, size.z * 0.92f), d.color);
            Box("Mattress", t, new Vector3(0, 0.42f, 0), new Vector3(size.x * 0.86f, 0.16f, size.z * 0.86f), SoftWhite, false);
            Box("Pillow", t, new Vector3(0, 0.54f, size.z * 0.32f), new Vector3(size.x * 0.65f, 0.10f, 0.34f), SoftWhite, false);

            Box("Body", t, new Vector3(0, 1.25f, 0), new Vector3(size.x * 0.92f, 0.18f, size.z * 0.92f), d.color);
            Box("Mattress", t, new Vector3(0, 1.39f, 0), new Vector3(size.x * 0.86f, 0.16f, size.z * 0.86f), SoftWhite, false);
            Box("Pillow", t, new Vector3(0, 1.51f, size.z * 0.32f), new Vector3(size.x * 0.65f, 0.10f, 0.34f), SoftWhite, false);

            for (int r = 0; r < 5; r++)
                Box("Ladder", t, new Vector3(size.x * 0.46f, 0.35f + r * 0.25f, 0), new Vector3(0.04f, 0.04f, 0.42f), WoodLegCol, false);
        }
        else
        {
            // Double Bed ("Bed" or "Double Bed")
            Box("Headboard", t, new Vector3(0, size.y * 0.52f, size.z * 0.5f - 0.05f), new Vector3(size.x, size.y, 0.10f), d.color);
            Box("Body", t, new Vector3(0, 0.18f, 0), new Vector3(size.x, 0.34f, size.z - 0.10f), d.color);
            for (int sx = -1; sx <= 1; sx += 2)
                for (int sz = -1; sz <= 1; sz += 2)
                    Box("Leg", t, new Vector3(sx * (size.x * 0.47f), 0.05f, sz * (size.z * 0.45f)), new Vector3(0.08f, 0.10f, 0.08f), WoodLegCol, false);

            Box("Mattress", t, new Vector3(0, 0.44f, -0.05f), new Vector3(size.x * 0.92f, 0.24f, size.z * 0.88f), SoftWhite, false);
            Box("Pillow", t, new Vector3(-0.42f, 0.60f, size.z * 0.32f), new Vector3(0.65f, 0.12f, 0.38f), SoftWhite, false);
            Box("Pillow", t, new Vector3(0.42f, 0.60f, size.z * 0.32f), new Vector3(0.65f, 0.12f, 0.38f), SoftWhite, false);
            Box("Throw", t, new Vector3(0, 0.58f, -size.z * 0.32f), new Vector3(size.x * 0.93f, 0.05f, 0.55f), d.color, false);
        }
    }

    void BuildChair(Item it, ItemData d, Vector3 size)
    {
        var t = it.root.transform;
        if (d.kind == "Office Chair")
        {
            Box("Base", t, new Vector3(0, 0.04f, 0), new Vector3(0.55f, 0.04f, 0.55f), MetalCol);
            Box("Piston", t, new Vector3(0, 0.24f, 0), new Vector3(0.08f, 0.36f, 0.08f), MetalCol);
            Box("Body", t, new Vector3(0, 0.44f, 0), new Vector3(0.52f, 0.06f, 0.48f), d.color);
            Box("ArmL", t, new Vector3(-0.25f, 0.60f, 0.04f), new Vector3(0.06f, 0.25f, 0.35f), MetalCol);
            Box("ArmR", t, new Vector3(0.25f, 0.60f, 0.04f), new Vector3(0.06f, 0.25f, 0.35f), MetalCol);
            Box("Back", t, new Vector3(0, 0.72f, -0.22f), new Vector3(0.48f, 0.52f, 0.06f), d.color);

            Box("SoftCushion", t, new Vector3(0, 0.50f, 0.02f), new Vector3(0.44f, 0.07f, 0.42f), SoftWhite, false);
            Box("SoftCushion", t, new Vector3(0, 0.66f, -0.18f), new Vector3(0.38f, 0.22f, 0.05f), SoftWhite, false);
        }
        else if (d.kind == "Lounge Armchair")
        {
            Box("Body", t, new Vector3(0, 0.16f, 0), new Vector3(size.x, 0.30f, size.z), d.color);
            Box("Back", t, new Vector3(0, 0.56f, -size.z * 0.5f + 0.10f), new Vector3(size.x, 0.52f, 0.18f), d.color);
            Box("ArmL", t, new Vector3(-size.x * 0.5f + 0.10f, 0.46f, 0), new Vector3(0.18f, 0.36f, size.z), d.color);
            Box("ArmR", t, new Vector3(size.x * 0.5f - 0.10f, 0.46f, 0), new Vector3(0.18f, 0.36f, size.z), d.color);

            Box("SoftCushion", t, new Vector3(0, 0.38f, 0.06f), new Vector3(size.x - 0.24f, 0.16f, size.z * 0.72f), SoftWhite, false);
            Box("SoftCushion", t, new Vector3(0, 0.60f, -size.z * 0.5f + 0.22f), new Vector3(size.x - 0.24f, 0.36f, 0.14f), SoftWhite, false);
        }
        else if (d.kind == "Bar Stool")
        {
            float legH = 0.82f;
            for (int sx = -1; sx <= 1; sx += 2)
                for (int sz = -1; sz <= 1; sz += 2)
                    Box("Leg", t, new Vector3(sx * 0.16f, legH * 0.5f, sz * 0.16f), new Vector3(0.04f, legH, 0.04f), WoodLegCol, false);

            Box("Footrest", t, new Vector3(0, 0.32f, 0), new Vector3(0.36f, 0.03f, 0.36f), MetalCol, false);
            Box("Body", t, new Vector3(0, legH + 0.02f, 0), new Vector3(0.42f, 0.04f, 0.42f), d.color);
            Box("SoftCushion", t, new Vector3(0, legH + 0.07f, 0), new Vector3(0.38f, 0.07f, 0.38f), SoftWhite, false);
        }
        else
        {
            // Dining Chair ("Chair" or "Dining Chair")
            float legH = 0.44f;
            for (int sx = -1; sx <= 1; sx += 2)
                for (int sz = -1; sz <= 1; sz += 2)
                    Box("Leg", t, new Vector3(sx * 0.20f, legH * 0.5f, sz * 0.20f), new Vector3(0.04f, legH, 0.04f), WoodLegCol, false);

            Box("Body", t, new Vector3(0, legH + 0.02f, 0), new Vector3(size.x, 0.05f, size.z), d.color);
            Box("Back", t, new Vector3(0, 0.68f, -size.z * 0.5f + 0.03f), new Vector3(size.x, 0.38f, 0.05f), d.color);
            Box("SoftCushion", t, new Vector3(0, legH + 0.06f, 0.02f), new Vector3(size.x * 0.88f, 0.05f, size.z * 0.84f), SoftWhite, false);
        }
    }

    void BuildTable(Item it, ItemData d, Vector3 size)
    {
        var t = it.root.transform;
        if (d.kind == "Coffee Table")
        {
            float legH = size.y - 0.05f;
            for (int sx = -1; sx <= 1; sx += 2)
                for (int sz = -1; sz <= 1; sz += 2)
                    Box("Leg", t, new Vector3(sx * (size.x * 0.44f), legH * 0.5f, sz * (size.z * 0.42f)), new Vector3(0.05f, legH, 0.05f), WoodLegCol, false);

            Box("Shelf", t, new Vector3(0, 0.16f, 0), new Vector3(size.x * 0.88f, 0.02f, size.z * 0.84f), WoodLegCol, false);
            Box("Body", t, new Vector3(0, size.y - 0.025f, 0), new Vector3(size.x, 0.05f, size.z), d.color);
        }
        else if (d.kind == "Round Bistro Table")
        {
            Box("Base", t, new Vector3(0, 0.02f, 0), new Vector3(0.55f, 0.03f, 0.55f), MetalCol);
            Box("Pedestal", t, new Vector3(0, size.y * 0.5f, 0), new Vector3(0.09f, size.y - 0.05f, 0.09f), MetalCol);
            Box("Body", t, new Vector3(0, size.y - 0.025f, 0), new Vector3(size.x, 0.05f, size.z), d.color);
        }
        else if (d.kind == "Office Desk")
        {
            Box("Body", t, new Vector3(0, size.y - 0.025f, 0), new Vector3(size.x, 0.05f, size.z), d.color);
            Box("Leg", t, new Vector3(-size.x * 0.44f, (size.y - 0.05f) * 0.5f, -size.z * 0.38f), new Vector3(0.05f, size.y - 0.05f, 0.05f), MetalCol, false);
            Box("Leg", t, new Vector3(-size.x * 0.44f, (size.y - 0.05f) * 0.5f, size.z * 0.38f), new Vector3(0.05f, size.y - 0.05f, 0.05f), MetalCol, false);
            Box("Modesty", t, new Vector3(0, size.y * 0.55f, -size.z * 0.42f), new Vector3(size.x * 0.90f, 0.35f, 0.03f), d.color, false);
            Box("Cabinet", t, new Vector3(size.x * 0.32f, (size.y - 0.06f) * 0.5f, 0), new Vector3(0.38f, size.y - 0.06f, size.z * 0.88f), WoodLegCol, false);
        }
        else
        {
            // Dining Table ("Table" or "Dining Table")
            float legH = size.y - 0.06f;
            for (int sx = -1; sx <= 1; sx += 2)
                for (int sz = -1; sz <= 1; sz += 2)
                    Box("Leg", t, new Vector3(sx * (size.x * 0.45f), legH * 0.5f, sz * (size.z * 0.43f)), new Vector3(0.07f, legH, 0.07f), WoodLegCol, false);

            Box("Body", t, new Vector3(0, size.y - 0.03f, 0), size, d.color);
        }
    }

    void BuildLight(Item it, ItemData d, Vector3 size)
    {
        var t = it.root.transform;
        if (d.kind == "Arc Floor Lamp")
        {
            Box("Base", t, new Vector3(0, 0.03f, 0), new Vector3(0.42f, 0.05f, 0.42f), MetalCol);
            Box("Pole", t, new Vector3(0, 0.95f, -0.1f), new Vector3(0.04f, 1.85f, 0.04f), MetalCol);
            Box("Boom", t, new Vector3(0, 1.85f, 0.25f), new Vector3(0.04f, 0.04f, 0.70f), MetalCol);
            Box("Fixture", t, new Vector3(0, 1.70f, 0.60f), new Vector3(0.34f, 0.22f, 0.34f), d.color);

            var g = new GameObject("Light");
            g.transform.SetParent(t, false);
            g.transform.localPosition = new Vector3(0, 1.62f, 0.60f);
            it.light = g.AddComponent<Light>();
            it.light.type = LightType.Point;
            it.light.shadows = LightShadows.None;
        }
        else if (d.kind == "Ceiling light")
        {
            Box("Mount", t, new Vector3(0, 0.15f, 0), new Vector3(0.24f, 0.04f, 0.24f), MetalCol);
            Box("Cord", t, new Vector3(0, 0.05f, 0), new Vector3(0.02f, 0.20f, 0.02f), MetalCol);
            Box("Fixture", t, new Vector3(0, -0.06f, 0), new Vector3(0.32f, 0.18f, 0.32f), d.color);

            var g = new GameObject("Light");
            g.transform.SetParent(t, false);
            g.transform.localPosition = new Vector3(0, -0.18f, 0);
            it.light = g.AddComponent<Light>();
            it.light.type = LightType.Point;
            it.light.shadows = LightShadows.None;
        }
        else
        {
            // Standard Floor Lamp ("Floor lamp")
            Box("Base", t, new Vector3(0, 0.03f, 0), new Vector3(0.34f, 0.05f, 0.34f), MetalCol);
            Box("Pole", t, new Vector3(0, 0.85f, 0), new Vector3(0.04f, 1.65f, 0.04f), MetalCol);
            Box("Fixture", t, new Vector3(0, 1.55f, 0), new Vector3(0.32f, 0.36f, 0.32f), d.color);

            var g = new GameObject("Light");
            g.transform.SetParent(t, false);
            g.transform.localPosition = new Vector3(0, 1.55f, 0);
            it.light = g.AddComponent<Light>();
            it.light.type = LightType.Point;
            it.light.shadows = LightShadows.None;
        }
    }

    void BuildCarpet(Item it, ItemData d, Vector3 size)
    {
        float thick = 0.012f;
        if (d.kind == "Round carpet")
        {
            Box("Body", it.root.transform, new Vector3(0, thick * 0.5f, 0), new Vector3(size.x * 0.94f, thick, size.z * 0.94f), d.color);
            Color borderCol = new Color(d.color.r * 0.75f, d.color.g * 0.75f, d.color.b * 0.75f, 1f);
            Box("Border", it.root.transform, new Vector3(0, thick * 0.3f, 0), new Vector3(size.x, thick * 0.6f, size.z), borderCol, false);
            Box("CenterPattern", it.root.transform, new Vector3(0, thick * 0.6f, 0), new Vector3(size.x * 0.45f, thick * 0.4f, size.z * 0.45f), Color.white, false);
        }
        else if (d.kind == "Runner rug")
        {
            Box("Body", it.root.transform, new Vector3(0, thick * 0.5f, 0), size, d.color);
            Color fringe = new Color(0.95f, 0.94f, 0.90f);
            Box("FringeA", it.root.transform, new Vector3(0, thick * 0.4f, -size.z * 0.5f + 0.04f), new Vector3(size.x * 0.95f, thick * 0.5f, 0.08f), fringe, false);
            Box("FringeB", it.root.transform, new Vector3(0, thick * 0.4f, size.z * 0.5f - 0.04f), new Vector3(size.x * 0.95f, thick * 0.5f, 0.08f), fringe, false);
        }
        else
        {
            Box("Body", it.root.transform, new Vector3(0, thick * 0.5f, 0), size, d.color);
            Color innerCol = new Color(d.color.r * 1.15f, d.color.g * 1.15f, d.color.b * 1.15f, 1f);
            Box("InnerInlay", it.root.transform, new Vector3(0, thick * 0.6f, 0), new Vector3(size.x * 0.82f, thick * 0.3f, size.z * 0.82f), innerCol, false);
        }
    }

    void BuildWallDecor(Item it, ItemData d, Vector3 size)
    {
        float depth = size.z;
        Color darkWood = new Color(0.18f, 0.14f, 0.11f);

        if (d.kind == "Painting")
        {
            Box("Frame", it.root.transform, Vector3.zero, size, darkWood);
            Box("Canvas", it.root.transform, new Vector3(0, 0, depth * 0.35f), new Vector3(size.x - 0.12f, size.y - 0.12f, depth * 0.5f), d.color, false);
        }
        else if (d.kind == "Mirror")
        {
            Box("Frame", it.root.transform, Vector3.zero, size, new Color(0.3f, 0.3f, 0.33f));
            Color glass = new Color(0.82f, 0.90f, 0.98f);
            Box("MirrorGlass", it.root.transform, new Vector3(0, 0, depth * 0.35f), new Vector3(size.x - 0.08f, size.y - 0.08f, depth * 0.4f), glass, false);
        }
        else if (d.kind == "Wall clock")
        {
            Box("Frame", it.root.transform, Vector3.zero, size, darkWood);
            Box("Canvas", it.root.transform, new Vector3(0, 0, depth * 0.35f), new Vector3(size.x - 0.08f, size.y - 0.08f, depth * 0.4f), Color.white, false);
            Box("ClockHands", it.root.transform, new Vector3(0, 0.06f, depth * 0.65f), new Vector3(0.02f, 0.14f, 0.01f), Color.black, false);
            Box("ClockHands", it.root.transform, new Vector3(0.05f, 0, depth * 0.65f), new Vector3(0.12f, 0.02f, 0.01f), Color.black, false);
        }
        else if (d.kind == "Wall panel")
        {
            Box("Frame", it.root.transform, Vector3.zero, new Vector3(size.x, size.y, depth * 0.4f), new Color(0.12f, 0.12f, 0.14f));
            int slats = 6;
            float slatW = (size.x - 0.06f) / slats * 0.6f;
            float step = (size.x - 0.06f) / (slats - 1);
            for (int i = 0; i < slats; i++)
            {
                float sx = -size.x * 0.5f + 0.03f + i * step;
                Box("Canvas", it.root.transform, new Vector3(sx, 0, depth * 0.4f), new Vector3(slatW, size.y - 0.04f, depth * 0.5f), d.color, false);
            }
        }
    }

    public Vector3 Footprint(string kind)
    {
        switch (kind)
        {
            // Sofas
            case "Sofa":
            case "3-Seater Sofa": return new Vector3(2.1f, 0.75f, 0.9f);
            case "L-Sectional Sofa": return new Vector3(2.4f, 0.75f, 1.8f);
            case "Loveseat": return new Vector3(1.5f, 0.75f, 0.85f);
            case "Daybed Lounger": return new Vector3(2.0f, 0.45f, 0.85f);

            // Beds
            case "Bed":
            case "Double Bed": return new Vector3(1.8f, 0.92f, 2.1f);
            case "Single Bed": return new Vector3(1.1f, 0.85f, 2.0f);
            case "Bunk Bed": return new Vector3(1.1f, 1.8f, 2.0f);

            // Chairs
            case "Chair":
            case "Dining Chair": return new Vector3(0.5f, 0.85f, 0.5f);
            case "Office Chair": return new Vector3(0.6f, 0.95f, 0.6f);
            case "Lounge Armchair": return new Vector3(0.85f, 0.8f, 0.85f);
            case "Bar Stool": return new Vector3(0.45f, 0.95f, 0.45f);

            // Tables
            case "Table":
            case "Dining Table": return new Vector3(1.6f, 0.75f, 0.9f);
            case "Coffee Table": return new Vector3(1.1f, 0.45f, 0.6f);
            case "Round Bistro Table": return new Vector3(0.9f, 0.75f, 0.9f);
            case "Office Desk": return new Vector3(1.4f, 0.75f, 0.7f);

            // Lights
            case "Floor lamp": return new Vector3(0.4f, 1.7f, 0.4f);
            case "Arc Floor Lamp": return new Vector3(0.5f, 1.9f, 1.1f);
            case "Ceiling light": return new Vector3(0.4f, 0.5f, 0.4f);

            // Carpets
            case "Carpet": return new Vector3(2.4f, 0.015f, 1.6f);
            case "Round carpet": return new Vector3(1.8f, 0.015f, 1.8f);
            case "Runner rug": return new Vector3(0.8f, 0.015f, 2.4f);

            // Wall Decor
            case "Painting": return new Vector3(1.2f, 0.8f, 0.05f);
            case "Mirror": return new Vector3(0.8f, 1.2f, 0.05f);
            case "Wall clock": return new Vector3(0.5f, 0.5f, 0.05f);
            case "Wall panel": return new Vector3(1.0f, 1.8f, 0.05f);

            default: return new Vector3(0.5f, 0.5f, 0.5f);
        }
    }

    public GameObject SpawnPreviewModel(string kind, Transform parent, Color tint)
    {
        var root = new GameObject("Preview_" + kind);
        root.transform.SetParent(parent, false);
        root.transform.localPosition = Vector3.zero;
        root.transform.localRotation = Quaternion.identity;

        var dummyItem = new Item { data = new ItemData { kind = kind, color = tint }, root = root };
        Vector3 size = Footprint(kind);

        if (IsLight(kind)) BuildLight(dummyItem, dummyItem.data, size);
        else if (IsFloorCovering(kind)) BuildCarpet(dummyItem, dummyItem.data, size);
        else if (IsWallMounted(kind)) BuildWallDecor(dummyItem, dummyItem.data, size);
        else if (kind.Contains("Sofa") || kind == "Loveseat" || kind.Contains("Lounger")) BuildSofa(dummyItem, dummyItem.data, size);
        else if (kind.Contains("Bed")) BuildBed(dummyItem, dummyItem.data, size);
        else if (kind.Contains("Chair") || kind.Contains("Stool") || kind.Contains("Armchair")) BuildChair(dummyItem, dummyItem.data, size);
        else if (kind.Contains("Table") || kind.Contains("Desk")) BuildTable(dummyItem, dummyItem.data, size);
        else Box("Body", root.transform, new Vector3(0, size.y / 2f, 0), size, tint);

        Apply(dummyItem);

        float maxDim = Mathf.Max(size.x, Mathf.Max(size.y, size.z));
        float scale = 1.35f / Mathf.Max(0.5f, maxDim);
        root.transform.localScale = Vector3.one * scale;
        Vector3 centerOffset = -new Vector3(0, size.y * 0.5f, 0);
        foreach (Transform child in root.transform)
        {
            child.localPosition += centerOffset;
        }

        foreach (var col in root.GetComponentsInChildren<Collider>()) col.enabled = false;
        var sc = root.AddComponent<SurfaceClassifier>();
        sc.category = SurfaceCategory.Preview;
        return root;
    }

    void Apply(Item it)
    {
        it.root.transform.localPosition = it.data.position;
        it.root.transform.localRotation = Quaternion.Euler(0, it.data.rotation, 0);
        foreach (var r in it.root.GetComponentsInChildren<Renderer>())
        {
            if (r == null) continue;
            if (r.name == "SoftCushion" || r.name == "Pillow" || r.name == "Mattress" ||
                r.name == "MirrorGlass" || r.name == "ClockHands" ||
                r.name == "FringeA" || r.name == "FringeB" ||
                r.name == "Leg" || r.name == "Pole" || r.name == "Base" || r.name == "Pedestal" ||
                r.name == "Post" || r.name == "Ladder" || r.name == "Cord" || r.name == "Mount" ||
                r.name == "Piston" || r.name == "Footrest" || (r.name.StartsWith("Arm") && it.data.kind == "Office Chair")) continue;
            if (r.sharedMaterial != null) r.sharedMaterial.color = it.data.color;
        }
        if (it.light != null)
        {
            it.light.color = it.data.color;
            it.light.intensity = it.data.intensity;
            it.light.range = it.data.range;
            it.light.enabled = it.data.enabled;
            GetLightingController()?.RefreshAllLamps();
        }
    }

    ItemData Copy(ItemData d) => JsonUtility.FromJson<ItemData>(JsonUtility.ToJson(d));

    void BeginPlace(string kind)
    {
        CancelMove(); paintMode = false;
        moving = Spawn(new ItemData { kind = kind, color = GetAdjustedActiveColor() });
        selected = moving; newPlacement = true; grabOffset = Vector3.zero;
        message = "Move cursor into room. Click to place. R: rotate. Shift: freehand. Esc: cancel.";
    }

    void BeginMoveExisting(Item item)
    {
        paintMode = false;
        moving = item;
        beforeMove = Copy(item.data);
        newPlacement = false;
        if (IsWallMounted(item.data.kind))
        {
            grabOffset = Vector3.zero;
            message = "Moving " + item.data.kind + ". Aim at any wall to mount. Esc: cancel.";
        }
        else
        {
            if (PointerToFloorPlane(out var floorPt))
            {
                grabOffset = item.data.position - floorPt;
                grabOffset.y = 0;
            }
            else grabOffset = Vector3.zero;
            message = "Moving " + item.data.kind + ". Click to place. R: rotate. Shift: freehand. Esc: cancel.";
        }
    }

    bool PointerToFloorPlane(out Vector3 rawPoint, out SurfaceClassifier floorSurface)
    {
        var ray = cam.ScreenPointToRay(Input.mousePosition);
        RaycastHit[] hits = Physics.RaycastAll(ray, 100f);
        System.Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));

        foreach (var h in hits)
        {
            if (moving != null && h.transform.IsChildOf(moving.root.transform)) continue;
            if (selectionBox != null && h.transform.IsChildOf(selectionBox.transform)) continue;

            var sc = h.collider.GetComponent<SurfaceClassifier>() ?? h.collider.GetComponentInParent<SurfaceClassifier>();
            if (sc != null && sc.category == SurfaceCategory.Floor)
            {
                floorSurface = sc;
                rawPoint = h.point;
                return true;
            }
        }

        // Fallback to ground plane Y = 0
        var plane = new Plane(Vector3.up, Vector3.zero);
        if (plane.Raycast(ray, out float t))
        {
            rawPoint = ray.GetPoint(t);
            floorSurface = null;
            return true;
        }

        rawPoint = Vector3.zero;
        floorSurface = null;
        return false;
    }

    bool PointerToFloorPlane(out Vector3 rawPoint) => PointerToFloorPlane(out rawPoint, out _);

    Vector3 SnapPosition(Vector3 raw)
    {
        bool freehand = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
        float snap = freehand ? 0f : posSnapOptions[posSnapIndex];
        if (snap > 0.001f)
        {
            raw.x = Mathf.Round(raw.x / snap) * snap;
            raw.z = Mathf.Round(raw.z / snap) * snap;
        }
        return raw;
    }

    public List<FloorPlanEditor.FloorArea> GetRegisteredFloorAreas()
    {
        var list = new List<FloorPlanEditor.FloorArea>();
        if (activeLayout != null && activeLayout.floorAreas != null && activeLayout.floorAreas.Count > 0)
        {
            list.AddRange(activeLayout.floorAreas);
        }
        else
        {
            list.Add(new FloorPlanEditor.FloorArea
            {
                id = "default_interior_floor",
                type = "Interior",
                rect = new Rect(-Width / 2f, -Depth / 2f, Width, Depth),
                elevation = 0f,
                slabThickness = 0.2f
            });
        }
        return list;
    }

    bool Fits(Item it, Vector3 p)
    {
        if (IsWallMounted(it.data.kind))
        {
            return Mathf.Abs(p.x) <= Width / 2 + 0.15f 
                && Mathf.Abs(p.z) <= Depth / 2 + 0.15f 
                && p.y >= 0.25f 
                && p.y <= Height - 0.25f;
        }

        var s = Footprint(it.data.kind); float a = it.data.rotation * Mathf.Deg2Rad;
        float halfX = (Mathf.Abs(Mathf.Cos(a)) * s.x + Mathf.Abs(Mathf.Sin(a)) * s.z) / 2f;
        float halfZ = (Mathf.Abs(Mathf.Sin(a)) * s.x + Mathf.Abs(Mathf.Cos(a)) * s.z) / 2f;

        // Check against supporting surface or any registered floor area
        var areas = GetRegisteredFloorAreas();
        foreach (var fa in areas)
        {
            float minX = fa.rect.xMin + 0.04f;
            float maxX = fa.rect.xMax - 0.04f;
            float minZ = fa.rect.yMin + 0.04f;
            float maxZ = fa.rect.yMax - 0.04f;

            if (p.x - halfX >= minX && p.x + halfX <= maxX &&
                p.z - halfZ >= minZ && p.z + halfZ <= maxZ)
            {
                return true;
            }
        }

        return false;
    }

    bool ValidatePlacement(Item it, Vector3 p, out string reason)
    {
        bool isWall = IsWallMounted(it.data.kind);
        bool isCarpet = IsFloorCovering(it.data.kind);

        if (!Fits(it, p))
        {
            reason = isWall ? "Outside wall bounds" : "Outside floor";
            return false;
        }

        Vector3 size = Footprint(it.data.kind);
        Vector3 half = new Vector3(Mathf.Max(0.04f, size.x * 0.5f - 0.03f), Mathf.Max(0.04f, size.y * 0.5f - 0.03f), Mathf.Max(0.04f, size.z * 0.5f - 0.03f));
        Vector3 center = isWall ? p : p + Vector3.up * (size.y * 0.5f);
        Quaternion rot = Quaternion.Euler(0, it.data.rotation, 0);

        Collider[] hits = Physics.OverlapBox(center, half, rot);
        foreach (var h in hits)
        {
            if (h.transform.IsChildOf(it.root.transform)) continue;
            if (selectionBox != null && h.transform.IsChildOf(selectionBox.transform)) continue;

            var classifier = h.GetComponent<SurfaceClassifier>() ?? h.GetComponentInParent<SurfaceClassifier>();
            var cat = classifier != null ? classifier.category : (h.gameObject.name == "Floor" ? SurfaceCategory.Floor : (h.gameObject.name.Contains("Wall") ? SurfaceCategory.Wall : SurfaceCategory.Furniture));

            if (cat == SurfaceCategory.Floor || cat == SurfaceCategory.Preview) continue;

            // Railings block furniture
            if (cat == SurfaceCategory.Railing)
            {
                reason = "Blocked by railing";
                return false;
            }

            // Carpets ignore furniture - furniture can sit on carpets and carpets slide underneath
            if (isCarpet)
            {
                if (cat == SurfaceCategory.Wall)
                {
                    reason = "Intersects wall";
                    return false;
                }
                continue;
            }

            // Wall items are attached to walls, so wall colliders are expected
            if (isWall)
            {
                if (items.Exists(other => other != it && IsWallMounted(other.data.kind) && h.transform.IsChildOf(other.root.transform)))
                {
                    reason = "Overlaps another wall item";
                    return false;
                }
                continue;
            }

            // Standard furniture checks
            if (cat == SurfaceCategory.Wall)
            {
                reason = "Intersects wall";
                return false;
            }

            if (items.Exists(other => other != it && h.transform.IsChildOf(other.root.transform)))
            {
                // Furniture CAN sit on top of carpets!
                if (items.Exists(other => other != it && IsFloorCovering(other.data.kind) && h.transform.IsChildOf(other.root.transform)))
                {
                    continue;
                }
                // Wall items mounted high do not block floor furniture
                if (items.Exists(other => other != it && IsWallMounted(other.data.kind) && h.transform.IsChildOf(other.root.transform)))
                {
                    continue;
                }

                reason = "Blocked by furniture";
                return false;
            }
        }

        reason = "";
        return true;
    }

    void ApplyPlacementPreviewColor(Item it, bool valid)
    {
        Color c = valid ? new Color(0.2f, 0.95f, 0.35f, 0.75f) : new Color(0.95f, 0.2f, 0.2f, 0.75f);
        foreach (var r in it.root.GetComponentsInChildren<Renderer>())
        {
            r.sharedMaterial.color = c;
        }
    }

    void UpdateSelectionBox()
    {
        if (selected == null || moving != null)
        {
            if (selectionBox != null) selectionBox.SetActive(false);
            return;
        }
        if (selectionBox == null)
        {
            selectionBox = new GameObject("SelectionBox");
            selectionBox.transform.SetParent(transform, false);
            for (int i = 0; i < 12; i++)
            {
                var edge = GameObject.CreatePrimitive(PrimitiveType.Cube);
                edge.name = "Edge_" + i;
                edge.transform.SetParent(selectionBox.transform, false);
                edge.GetComponent<Collider>().enabled = false;
                var m = new Material(baseMaterial);
                m.color = new Color(0.1f, 0.85f, 1f); // Crisp Cyan
                edge.GetComponent<Renderer>().sharedMaterial = m;
                ownedMaterials.Add(m);
            }
        }
        selectionBox.SetActive(true);
        Vector3 size = Footprint(selected.data.kind);
        selectionBox.transform.localPosition = IsWallMounted(selected.data.kind)
            ? selected.data.position
            : selected.data.position + Vector3.up * (size.y / 2f);
        selectionBox.transform.localRotation = Quaternion.Euler(0, selected.data.rotation, 0);

        float t = 0.02f;
        float hx = size.x / 2f, hy = size.y / 2f, hz = size.z / 2f;
        Transform[] edges = new Transform[12];
        for (int i = 0; i < 12; i++) edges[i] = selectionBox.transform.GetChild(i);
        edges[0].localPosition = new Vector3(0, -hy, -hz); edges[0].localScale = new Vector3(size.x, t, t);
        edges[1].localPosition = new Vector3(0, -hy, hz); edges[1].localScale = new Vector3(size.x, t, t);
        edges[2].localPosition = new Vector3(-hx, -hy, 0); edges[2].localScale = new Vector3(t, t, size.z);
        edges[3].localPosition = new Vector3(hx, -hy, 0); edges[3].localScale = new Vector3(t, t, size.z);
        edges[4].localPosition = new Vector3(0, hy, -hz); edges[4].localScale = new Vector3(size.x, t, t);
        edges[5].localPosition = new Vector3(0, hy, hz); edges[5].localScale = new Vector3(size.x, t, t);
        edges[6].localPosition = new Vector3(-hx, hy, 0); edges[6].localScale = new Vector3(t, t, size.z);
        edges[7].localPosition = new Vector3(hx, hy, 0); edges[7].localScale = new Vector3(t, t, size.z);
        edges[8].localPosition = new Vector3(-hx, 0, -hz); edges[8].localScale = new Vector3(t, size.y, t);
        edges[9].localPosition = new Vector3(hx, 0, -hz); edges[9].localScale = new Vector3(t, size.y, t);
        edges[10].localPosition = new Vector3(-hx, 0, hz); edges[10].localScale = new Vector3(t, size.y, t);
        edges[11].localPosition = new Vector3(hx, 0, hz); edges[11].localScale = new Vector3(t, size.y, t);
    }

    bool IsAnyInputFieldFocused()
    {
        if (GUIUtility.keyboardControl != 0) return true;
        var es = EventSystem.current;
        if (es != null && es.currentSelectedGameObject != null)
        {
            if (es.currentSelectedGameObject.GetComponent<UnityEngine.UI.InputField>() != null) return true;
        }
        return false;
    }

    void SyncOrbitTopDownMode()
    {
        if (IsWalkthroughActive || IsTowerOverviewActive) return;
        CameraMode desired = topDown ? CameraMode.TopDown : CameraMode.Orbit;
        if (CurrentCameraMode != desired)
        {
            CurrentCameraMode = desired;
            OnCameraModeChanged?.Invoke(CurrentCameraMode);
        }
    }

    void Update()
    {
        if (cam == null || planEditing) return;

        if (IsWalkthroughActive)
        {
            if (Time.frameCount > lastCameraModeSwitchFrame && !IsAnyInputFieldFocused() && Input.GetKeyDown(KeyCode.V))
            {
                ExitWalkthrough();
            }
            return;
        }

        if (Time.frameCount > lastCameraModeSwitchFrame && !IsAnyInputFieldFocused() && Input.GetKeyDown(KeyCode.V))
        {
            EnterWalkthrough();
            return;
        }

        if (Input.GetKeyDown(KeyCode.Escape)) { CancelMove(); paintMode = false; }

        bool overUI = (EventSystem.current != null && EventSystem.current.IsPointerOverGameObject()) 
            || (!useUGUI && Input.mousePosition.x < Panel + 16)
            || GUIUtility.hotControl != 0;

        // Hold Space to toggle top-down camera view (disabled in TowerOverview)
        if (!IsTowerOverviewActive)
        {
            if (Input.GetKeyDown(KeyCode.Space))
            {
                topDown = !topDown;
                spaceHoldTopDown = true;
                SyncOrbitTopDownMode();
            }
            else if (Input.GetKeyUp(KeyCode.Space) && spaceHoldTopDown)
            {
                topDown = !topDown;
                spaceHoldTopDown = false;
                SyncOrbitTopDownMode();
            }
        }

        // Camera input updates target values (smoothed in LateUpdate)
        if (!overUI)
        {
            if (Input.GetMouseButton(1) && !topDown)
            {
                targetYaw += Input.GetAxis("Mouse X") * 4f;
                targetPitch = Mathf.Clamp(targetPitch - Input.GetAxis("Mouse Y") * 4f, 15f, 85f);
            }
            if (Input.GetMouseButton(2))
            {
                float panScale = Mathf.Clamp(targetDistance * 0.012f, 0.03f, IsTowerOverviewActive ? 1.5f : 0.35f);
                var right = cam.transform.right;
                var forward = Vector3.ProjectOnPlane(cam.transform.up, Vector3.up).normalized;
                targetFocus -= (right * Input.GetAxis("Mouse X") + forward * Input.GetAxis("Mouse Y")) * panScale;
            }
            float scroll = Input.mouseScrollDelta.y;
            if (Mathf.Abs(scroll) > 0.01f)
            {
                float minDist = IsTowerOverviewActive ? 15f : 2f;
                float maxDist = IsTowerOverviewActive ? 300f : 60f;
                float zoomStep = IsTowerOverviewActive ? Mathf.Max(3f, targetDistance * 0.12f) : 1.5f;
                targetDistance = Mathf.Clamp(targetDistance - scroll * zoomStep, minDist, maxDist);
            }

            // WASD Panning & Q/E Rotation
            float panSpeed = Mathf.Clamp(targetDistance * 0.6f, 4f, IsTowerOverviewActive ? 60f : 20f) * Time.deltaTime;
            Vector3 camRight = cam.transform.right;
            camRight.y = 0;
            if (camRight.sqrMagnitude > 0.001f) camRight.Normalize();

            Vector3 camFwd = Vector3.ProjectOnPlane(cam.transform.forward, Vector3.up);
            if (camFwd.sqrMagnitude < 0.001f) camFwd = Vector3.ProjectOnPlane(cam.transform.up, Vector3.up);
            if (camFwd.sqrMagnitude > 0.001f) camFwd.Normalize();

            if (Input.GetKey(KeyCode.W) || Input.GetKey(KeyCode.UpArrow)) targetFocus += camFwd * panSpeed;
            if (Input.GetKey(KeyCode.S) || Input.GetKey(KeyCode.DownArrow)) targetFocus -= camFwd * panSpeed;
            if (Input.GetKey(KeyCode.A) || Input.GetKey(KeyCode.LeftArrow)) targetFocus -= camRight * panSpeed;
            if (Input.GetKey(KeyCode.D) || Input.GetKey(KeyCode.RightArrow)) targetFocus += camRight * panSpeed;

            float rotSpeed = 75f * Time.deltaTime;
            if (Input.GetKey(KeyCode.Q)) targetYaw -= rotSpeed;
            if (Input.GetKey(KeyCode.E)) targetYaw += rotSpeed;
        }

        // Disable furniture selection, placement, and wall painting while in TowerOverview,
        // but allow click-to-select surrounding OSM buildings on Layer 2 for height overrides.
        if (IsTowerOverviewActive)
        {
            if (!overUI && Input.GetMouseButtonDown(0))
            {
                towerOverviewLeftDown = true;
                towerOverviewLeftDownPos = Input.mousePosition;
            }
            if (towerOverviewLeftDown && Input.GetMouseButtonUp(0))
            {
                towerOverviewLeftDown = false;
                if (!overUI && cam != null && Vector2.Distance(towerOverviewLeftDownPos, (Vector2)Input.mousePosition) < 6f)
                {
                    OsmBuildingHandle picked = null;
                    if (Physics.Raycast(cam.ScreenPointToRay(Input.mousePosition), out var geoHit, 600f, SunlightAuditUtility.ObstructionLayerMask, QueryTriggerInteraction.Ignore)
                        && geoHit.collider != null)
                    {
                        picked = geoHit.collider.GetComponentInParent<OsmBuildingHandle>();
                    }
                    var geo = GetGeoContextController();
                    if (geo != null) geo.SetSelectedBuilding(picked);
                    OnSurroundingBuildingSelected?.Invoke(picked);
                }
            }
            UpdateSelectionBox();
            return;
        }
        towerOverviewLeftDown = false;

        // Focus selected item with F key
        if (selected != null && Input.GetKeyDown(KeyCode.F))
        {
            targetFocus = selected.data.position + Vector3.up * 0.5f;
            message = "Focused on " + selected.data.kind + ".";
        }

        // Active placement / moving
        if (moving != null)
        {
            if (IsWallMounted(moving.data.kind))
            {
                if (!overUI)
                {
                    Ray ray = cam.ScreenPointToRay(Input.mousePosition);
                    bool hitWall = false;
                    Vector3 targetPos = moving.data.position;
                    float targetRot = moving.data.rotation;

                    RaycastHit[] hits = Physics.RaycastAll(ray, 100f);
                    System.Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));
                    foreach (var h in hits)
                    {
                        if (h.transform.IsChildOf(moving.root.transform)) continue;
                        if (selectionBox != null && h.transform.IsChildOf(selectionBox.transform)) continue;

                        bool isWall = h.collider.name.Contains("Wall") 
                            || (h.collider.transform.parent != null && h.collider.transform.parent.name.Contains("Wall"))
                            || wallFaces.Contains(h.collider.GetComponent<Renderer>());

                        if (isWall)
                        {
                            Vector3 n = h.normal;
                            n.y = 0;
                            if (n.sqrMagnitude > 0.001f)
                            {
                                n.Normalize();
                                targetRot = Quaternion.LookRotation(n, Vector3.up).eulerAngles.y;
                                targetPos = h.point + n * 0.025f;
                                targetPos.y = Mathf.Clamp(h.point.y, 0.4f, Height - 0.4f);
                                hitWall = true;
                                break;
                            }
                        }
                    }

                    if (hitWall)
                    {
                        moving.data.position = targetPos;
                        moving.data.rotation = targetRot;
                        moving.root.transform.localPosition = targetPos;
                        moving.root.transform.localRotation = Quaternion.Euler(0, targetRot, 0);

                        placementValid = ValidatePlacement(moving, targetPos, out placementReason);
                        ApplyPlacementPreviewColor(moving, placementValid);

                        message = placementValid
                            ? "Click to mount on wall. Esc: cancel."
                            : "Placement invalid: " + placementReason;

                        if (placementValid && Input.GetMouseButtonDown(0))
                        {
                            Apply(moving);
                            CommitProjectState();
                            moving = null;
                            beforeMove = null;
                            message = "Mounted on wall. Select an item to edit it.";
                        }
                    }
                    else
                    {
                        placementValid = false;
                        placementReason = "Aim cursor at a wall face";
                        ApplyPlacementPreviewColor(moving, false);
                        message = "Aim cursor at any wall to mount decor.";
                    }
                }
                UpdateSelectionBox();
                return;
            }

            // Floor items, carpets, and ceiling lights
            if (Input.GetKeyDown(KeyCode.R))
            {
                float rotStep = rotSnapOptions[rotSnapIndex];
                moving.data.rotation = (moving.data.rotation + rotStep) % 360f;
            }

            if (!overUI && PointerToFloorPlane(out var rawFloor, out var floorSurface))
            {
                Vector3 targetPos = SnapPosition(rawFloor + grabOffset);
                float baseElev = floorSurface != null ? floorSurface.elevation : 0f;
                if (moving.data.kind == "Ceiling light") targetPos.y = Height - .2f;
                else if (IsFloorCovering(moving.data.kind)) targetPos.y = baseElev + 0.006f;
                else targetPos.y = baseElev;

                moving.data.supportingSurfaceId = floorSurface != null ? floorSurface.surfaceId : null;
                moving.data.position = targetPos;
                moving.root.transform.localPosition = targetPos;
                moving.root.transform.localRotation = Quaternion.Euler(0, moving.data.rotation, 0);

                placementValid = ValidatePlacement(moving, targetPos, out placementReason);
                ApplyPlacementPreviewColor(moving, placementValid);

                message = placementValid
                    ? "Click to place. R: rotate. Shift: freehand. Esc: cancel."
                    : "Placement invalid: " + placementReason;

                if (placementValid && Input.GetMouseButtonDown(0))
                {
                    Apply(moving); // Restore original color
                    CommitProjectState();
                    moving = null;
                    beforeMove = null;
                    message = "Placed. Select an item to edit it.";
                }
            }
            UpdateSelectionBox();
            return;
        }

        // Click to select or paint
        if (!overUI && Input.GetMouseButtonDown(0) && Physics.Raycast(cam.ScreenPointToRay(Input.mousePosition), out var hit, 100))
        {
            if (paintMode)
            {
                var r = hit.collider.GetComponent<Renderer>();
                if (wallFaces.Contains(r))
                {
                    Color shadedColor = GetAdjustedActiveColor();
                    if (r.sharedMaterial.color != shadedColor)
                    {
                        r.sharedMaterial.color = shadedColor;
                        CommitProjectState();
                        message = "Wall face painted. (Ctrl+Z to undo)";
                    }
                }
                return;
            }
            selected = items.Find(i => hit.transform.IsChildOf(i.root.transform));
        }

        if (selected != null && Input.GetKeyDown(KeyCode.Delete)) RemoveSelected();
        UpdateSelectionBox();
    }

    void LateUpdate()
    {
        LateUpdateCamera();
        LateUpdateProject();
    }

    void LateUpdateCamera()
    {
        if (cam == null || IsWalkthroughActive) return;
        currentFocus = Vector3.SmoothDamp(currentFocus, targetFocus, ref focusVelocity, 0.06f);
        currentYaw = Mathf.SmoothDampAngle(currentYaw, targetYaw, ref yawVelocity, 0.08f);
        currentPitch = Mathf.SmoothDampAngle(currentPitch, targetPitch, ref pitchVelocity, 0.08f);
        currentDistance = Mathf.SmoothDamp(currentDistance, targetDistance, ref distanceVelocity, 0.12f);

        cam.orthographic = topDown;
        cam.orthographicSize = currentDistance * 0.45f;
        var rotation = Quaternion.Euler(topDown ? 90f : currentPitch, topDown ? 0f : currentYaw, 0f);
        cam.transform.SetPositionAndRotation(currentFocus - rotation * Vector3.forward * currentDistance, rotation);
    }

    void CancelMove()
    {
        if (moving == null) return;
        if (newPlacement) { items.Remove(moving); Destroy(moving.root); selected = null; }
        else { moving.data = beforeMove; Apply(moving); }
        moving = null; beforeMove = null;
    }

    void RemoveSelected()
    {
        if (selected == null) return;
        if (moving == selected) CancelMove();
        if (selected == null) return;
        items.Remove(selected); Destroy(selected.root); selected = null;
        GetLightingController()?.RefreshAllLamps();
        CommitProjectState();
    }

    void Save()
    {
        if (moving != null) { message = "Finish or cancel placement before saving."; return; }
        var data = new SaveData(); foreach (var it in items) data.items.Add(it.data);
        foreach (var r in wallFaces) data.wallColors.Add(r.sharedMaterial.color);
        try { File.WriteAllText(SavePath, JsonUtility.ToJson(data, true)); message = "Saved to persistentDataPath. Full path in Console."; Debug.Log(SavePath); }
        catch (Exception e) { message = "Save failed: " + e.Message; }
    }

    void Load()
    {
        try
        {
            if (!File.Exists(SavePath)) { message = "No saved project yet."; return; }
            var data = JsonUtility.FromJson<SaveData>(File.ReadAllText(SavePath));
            if (data == null || data.version != 1 || data.items == null || data.wallColors == null) throw new Exception("Unsupported save file.");
            CancelMove(); foreach (var it in items) Destroy(it.root); items.Clear(); selected = null;
            foreach (var d in data.items) Spawn(d);
            for (int i = 0; i < Mathf.Min(data.wallColors.Count, wallFaces.Count); i++) wallFaces[i].sharedMaterial.color = data.wallColors[i];
            message = "Project loaded.";
            CommitProjectState();
        }
        catch (Exception e) { message = "Load failed: " + e.Message; }
    }

    // Public API for Modern uGUI (Phase 4B)
    public string GetStatusMessage() => message;
    public void SetStatusMessage(string msg) => message = msg;
    public Item GetSelectedItem() => selected;
    public bool IsPlacingOrMoving() => moving != null;
    public bool GetPaintMode() => paintMode;
    public void SetPaintMode(bool enabled) { CancelMove(); paintMode = enabled; }
    public Color GetCurrentActiveColor() => activeColor;
    public void SetCurrentActiveColor(Color c) => activeColor = c;
    public Color GetAdjustedActiveColor()
    {
        var lc = GetLightingController();
        return lc != null ? lc.GetAdjustedColor(activeColor) : activeColor;
    }
    public Color[] GetPaletteColors() => palette;
    public IReadOnlyList<Item> GetAllItems() => items;
    public IReadOnlyList<SurfaceClassifier> GetFloorSurfaces()
    {
        var result = new List<SurfaceClassifier>();
        var classifiers = GetComponentsInChildren<SurfaceClassifier>(true);
        for (int i = 0; i < classifiers.Length; i++)
        {
            if (classifiers[i] != null && classifiers[i].category == SurfaceCategory.Floor)
            {
                result.Add(classifiers[i]);
            }
        }
        return result;
    }
    public WalkthroughController GetWalkthroughController()
    {
        if (walkthroughController == null) walkthroughController = GetComponent<WalkthroughController>();
        return walkthroughController;
    }
    public LightingAtmosphereController GetLightingController()
    {
        if (lightingController == null) lightingController = GetComponent<LightingAtmosphereController>();
        return lightingController;
    }
    public TowerStacker GetTowerStacker()
    {
        if (towerStacker == null) towerStacker = GetComponent<TowerStacker>();
        return towerStacker;
    }
    public SocietyLayoutController GetSocietyController()
    {
        if (societyController == null) societyController = GetComponent<SocietyLayoutController>();
        return societyController;
    }
    public GeoContextController GetGeoContextController()
    {
        if (geoContextController == null) geoContextController = GetComponent<GeoContextController>();
        return geoContextController;
    }
    public FloorPlanEditor.Plan GetActivePlan() => HasCustomLayout(activeLayout) ? activeLayout : null;
    public float GetRoomWidth() => Width;
    public float GetRoomDepth() => Depth;
    public float GetRoomHeight() => Height;

    public void EnterWalkthrough()
    {
        if (planEditing || IsWalkthroughActive || cam == null) return;
        if (IsTowerOverviewActive) ExitTowerOverview();

        CancelMove();
        paintMode = false;
        selected = null;
        if (selectionBox != null) selectionBox.SetActive(false);

        savedWallsVisible = wallsVisible;
        savedCeilingMode = ceilingMode;
        savedTopDown = topDown;
        spaceHoldTopDown = false;

        SetWallsVisible(true);
        SetCeilingRenderMode(CeilingRenderMode.Visible);

        cam.orthographic = false;
        cam.fieldOfView = 65f;

        if (walkthroughController == null)
        {
            walkthroughController = GetComponent<WalkthroughController>() ?? gameObject.AddComponent<WalkthroughController>();
        }

        Vector3 spawnPos = walkthroughController.FindBestWalkthroughSpawn(GetFloorSurfaces(), out float initialYaw);
        CurrentCameraMode = CameraMode.Walkthrough;
        lastCameraModeSwitchFrame = Time.frameCount;
        walkthroughController.Activate(cam, spawnPos, initialYaw);
        OnCameraModeChanged?.Invoke(CurrentCameraMode);
    }

    public void ExitWalkthrough()
    {
        if (!IsWalkthroughActive) return;

        if (walkthroughController != null) walkthroughController.Deactivate();

        SetWallsVisible(savedWallsVisible);
        SetCeilingRenderMode(savedCeilingMode);
        topDown = savedTopDown;

        if (cam != null)
        {
            cam.fieldOfView = 60f;
            cam.orthographic = topDown;
        }

        CurrentCameraMode = savedTopDown ? CameraMode.TopDown : CameraMode.Orbit;
        lastCameraModeSwitchFrame = Time.frameCount;
        OnCameraModeChanged?.Invoke(CurrentCameraMode);
    }

    public void ToggleWalkthrough()
    {
        if (IsWalkthroughActive) ExitWalkthrough();
        else EnterWalkthrough();
    }

    public void EnterTowerOverview()
    {
        if (planEditing || IsTowerOverviewActive || cam == null) return;
        if (IsWalkthroughActive) ExitWalkthrough();

        CancelMove();
        paintMode = false;
        selected = null;
        if (selectionBox != null) selectionBox.SetActive(false);

        savedWallsVisible = wallsVisible;
        savedCeilingMode = ceilingMode;
        savedTopDown = topDown;
        spaceHoldTopDown = false;

        SetWallsVisible(true);
        SetCeilingRenderMode(CeilingRenderMode.Visible);
        topDown = false;

        cam.orthographic = false;
        cam.fieldOfView = 60f;

        var ts = GetTowerStacker();
        int totalFloors = ts != null ? ts.TotalFloors : 1;
        int activeFloorIndex = ts != null ? ts.ActiveFloorIndex : 0;
        float floorStep = ts != null ? ts.FloorToFloorHeight : 3.0f;

        targetFocus = new Vector3(0f, (totalFloors * 0.5f - activeFloorIndex) * floorStep, 0f);
        targetDistance = Mathf.Clamp(totalFloors * 2.8f + 35f, 30f, 220f);
        targetPitch = 28f;

        CurrentCameraMode = CameraMode.TowerOverview;
        lastCameraModeSwitchFrame = Time.frameCount;
        OnCameraModeChanged?.Invoke(CurrentCameraMode);
    }

    public void ExitTowerOverview()
    {
        if (!IsTowerOverviewActive) return;

        targetFocus = new Vector3(0f, 1f, 0f);
        targetDistance = Mathf.Max(Width, Depth) * 1.5f;
        targetPitch = 48f;

        SetWallsVisible(savedWallsVisible);
        SetCeilingRenderMode(savedCeilingMode);
        topDown = savedTopDown;

        if (cam != null)
        {
            cam.orthographic = topDown;
            cam.fieldOfView = 60f;
        }

        CurrentCameraMode = savedTopDown ? CameraMode.TopDown : CameraMode.Orbit;
        lastCameraModeSwitchFrame = Time.frameCount;
        OnCameraModeChanged?.Invoke(CurrentCameraMode);
    }

    public void ToggleTowerOverview()
    {
        if (IsTowerOverviewActive) ExitTowerOverview();
        else EnterTowerOverview();
    }

    public void SetCameraMode(CameraMode mode)
    {
        switch (mode)
        {
            case CameraMode.TowerOverview:
                EnterTowerOverview();
                break;
            case CameraMode.Walkthrough:
                EnterWalkthrough();
                break;
            case CameraMode.TopDown:
                if (IsWalkthroughActive) ExitWalkthrough();
                if (IsTowerOverviewActive) ExitTowerOverview();
                SetTopDownView(true);
                break;
            case CameraMode.Orbit:
                if (IsWalkthroughActive) ExitWalkthrough();
                if (IsTowerOverviewActive) ExitTowerOverview();
                SetTopDownView(false);
                break;
        }
    }
    public int GetPositionSnapIndex() => posSnapIndex;
    public void SetPositionSnapIndex(int i) => posSnapIndex = Mathf.Clamp(i, 0, posSnapOptions.Length - 1);
    public int GetRotationSnapIndex() => rotSnapIndex;
    public void SetRotationSnapIndex(int i) => rotSnapIndex = Mathf.Clamp(i, 0, rotSnapOptions.Length - 1);
    public string[] GetPositionSnapLabels() => posSnapLabels;
    public string[] GetRotationSnapLabels() => rotSnapLabels;
    public bool GetWallsVisible() => wallsVisible;
    public void SetWallsVisible(bool visible) { wallsVisible = visible; foreach (var w in walls) w.SetActive(wallsVisible); }
    public CeilingRenderMode GetCeilingRenderMode() => ceilingMode;
    public void SetCeilingRenderMode(CeilingRenderMode mode) { ceilingMode = mode; ApplyCeilingRenderMode(); }
    public CeilingRenderMode CycleCeilingRenderMode()
    {
        CeilingRenderMode next = (CeilingRenderMode)(((int)ceilingMode + 1) % 3);
        SetCeilingRenderMode(next);
        return next;
    }
    public IReadOnlyList<Renderer> GetCeilingRenderers() => ceilingRenderers;

    void ApplyCeilingRenderMode()
    {
        for (int i = 0; i < ceilingRenderers.Count; i++)
        {
            var r = ceilingRenderers[i];
            if (r == null) continue;
            switch (ceilingMode)
            {
                case CeilingRenderMode.ShadowsOnly:
                    r.enabled = true;
                    r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.ShadowsOnly;
                    break;
                case CeilingRenderMode.Visible:
                    r.enabled = true;
                    r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
                    break;
                case CeilingRenderMode.Off:
                    r.enabled = false;
                    break;
            }
        }
    }
    public bool GetTopDownView() => topDown;
    public void SetTopDownView(bool td) { topDown = td; SyncOrbitTopDownMode(); }
    public void ResetCameraView() { targetFocus = new Vector3(0, 1, 0); targetDistance = 12f; targetYaw = 35f; targetPitch = 48f; }
    public void FocusOnSelected() { if (selected != null) targetFocus = selected.data.position + Vector3.up * 0.5f; }
    public void StartPlacingItem(string kind) => BeginPlace(kind);
    public void StartMovingSelected() { if (selected != null) BeginMoveExisting(selected); }
    public void RotateSelected()
    {
        if (selected == null) return;
        var old = selected.data.rotation;
        selected.data.rotation = (selected.data.rotation + rotSnapOptions[rotSnapIndex]) % 360f;
        if (!Fits(selected, selected.data.position)) selected.data.rotation = old;
        Apply(selected);
        CommitProjectState();
    }
    public void DuplicateSelected()
    {
        if (selected == null) return;
        paintMode = false;
        var copy = Copy(selected.data);
        copy.id = Guid.NewGuid().ToString("N");
        moving = Spawn(copy);
        selected = moving;
        newPlacement = true;
        grabOffset = Vector3.zero;
    }
    public void ApplyColorToSelected()
    {
        if (selected == null) return;
        selected.data.color = GetAdjustedActiveColor();
        Apply(selected);
        CommitProjectState();
    }
    public void DeleteSelected() => RemoveSelected();
    public void Deselect() { selected = null; }
    public void ToggleLightOnSelected()
    {
        if (selected != null && selected.light != null)
        {
            selected.data.enabled = !selected.data.enabled;
            Apply(selected);
            CommitProjectState();
        }
    }
    public void SetLightIntensity(float val)
    {
        if (selected != null && selected.light != null)
        {
            selected.data.intensity = val;
            Apply(selected);
        }
    }
    public void SetLightRange(float val)
    {
        if (selected != null && selected.light != null)
        {
            selected.data.range = val;
            Apply(selected);
        }
    }
    public void OpenFloorPlanTracing()
    {
        var editor = GetComponent<FloorPlanEditor>();
        if (editor != null) editor.SendMessage("OpenEditor", SendMessageOptions.DontRequireReceiver);
    }

    public FloorPlanEditor.Plan GetActiveLayout()
    {
        if (activeLayout == null)
        {
            activeLayout = new FloorPlanEditor.Plan
            {
                width = Width,
                depth = Depth,
                height = Height,
                thickness = 0.15f,
                walls = new List<FloorPlanEditor.Wall>
                {
                    new FloorPlanEditor.Wall { id = "default_wall_left", a = new Vector2(-Width / 2f, -Depth / 2f), b = new Vector2(-Width / 2f, Depth / 2f) },
                    new FloorPlanEditor.Wall { id = "default_wall_right", a = new Vector2(Width / 2f, -Depth / 2f), b = new Vector2(Width / 2f, Depth / 2f) },
                    new FloorPlanEditor.Wall { id = "default_wall_back", a = new Vector2(-Width / 2f, -Depth / 2f), b = new Vector2(Width / 2f, -Depth / 2f) },
                    new FloorPlanEditor.Wall { id = "default_wall_front", a = new Vector2(-Width / 2f, Depth / 2f), b = new Vector2(Width / 2f, Depth / 2f) }
                },
                floorAreas = new List<FloorPlanEditor.FloorArea>
                {
                    new FloorPlanEditor.FloorArea
                    {
                        id = "default_interior_floor",
                        type = "Interior",
                        rect = new Rect(-Width / 2f, -Depth / 2f, Width, Depth),
                        elevation = 0f,
                        slabThickness = 0.2f
                    }
                },
                balconies = new List<FloorPlanEditor.BalconyData>()
            };
        }
        return activeLayout;
    }

    public void AddOrUpdateBalcony(FloorPlanEditor.BalconyData balcony)
    {
        var layout = GetActiveLayout();
        if (layout.balconies == null) layout.balconies = new List<FloorPlanEditor.BalconyData>();
        int idx = layout.balconies.FindIndex(b => b.id == balcony.id);
        if (idx >= 0) layout.balconies[idx] = balcony;
        else layout.balconies.Add(balcony);

        GeneratePlan(layout);
    }

    public void RemoveBalcony(string balconyId)
    {
        var layout = GetActiveLayout();
        if (layout.balconies == null) return;
        int countBefore = layout.balconies.Count;
        layout.balconies.RemoveAll(b => b.id == balconyId);
        if (layout.floorAreas != null)
        {
            layout.floorAreas.RemoveAll(fa => fa.id == balconyId || fa.id == "balc_area_" + balconyId);
        }
        if (layout.balconies.Count != countBefore)
        {
            GeneratePlan(layout);
        }
    }

    Vector2 scroll;
    void OnGUI()
    {
        // When modern uGUI is active, legacy OnGUI is completely hidden
        if (baseMaterial == null || planEditing || useUGUI) return;

        GUILayout.BeginArea(new Rect(8, 8, Panel, Screen.height - 16), GUI.skin.box);
        scroll = GUILayout.BeginScrollView(scroll);

        GUILayout.Label("INTERIOR / PROTOTYPE " + (isDirty ? "• (Unsaved)" : ""));
        GUILayout.Label(Width.ToString("F1") + " × " + Depth.ToString("F1") + " metre layout");

        GUILayout.BeginHorizontal();
        if (GUILayout.Button(topDown ? "Orbit view" : "Top-down view")) { topDown = !topDown; }
        if (GUILayout.Button("Reset camera")) ResetCameraView();
        GUILayout.EndHorizontal();

        if (selected != null && GUILayout.Button("Focus on selected (F)")) FocusOnSelected();
        if (GUILayout.Button(wallsVisible ? "Hide walls" : "Show walls")) SetWallsVisible(!wallsVisible);

        GUILayout.Space(8);
        GUILayout.Label("SNAPPING");
        GUILayout.BeginHorizontal();
        GUILayout.Label("Pos:", GUILayout.Width(35));
        for (int i = 0; i < posSnapOptions.Length; i++)
        {
            if (GUILayout.Toggle(posSnapIndex == i, posSnapLabels[i], "Button")) posSnapIndex = i;
        }
        GUILayout.EndHorizontal();

        GUILayout.BeginHorizontal();
        GUILayout.Label("Rot:", GUILayout.Width(35));
        for (int i = 0; i < rotSnapOptions.Length; i++)
        {
            if (GUILayout.Toggle(rotSnapIndex == i, rotSnapLabels[i], "Button")) rotSnapIndex = i;
        }
        GUILayout.EndHorizontal();
        GUILayout.Label("Tip: Hold Shift for freehand precision");

        GUILayout.Space(8);
        GUILayout.Label("FURNITURE, RUGS & DECOR");
        foreach (string kind in new[] { "Sofa", "Bed", "Table", "Chair", "Floor lamp", "Ceiling light", "Carpet", "Round carpet", "Runner rug", "Painting", "Mirror", "Wall clock", "Wall panel" })
        {
            if (GUILayout.Button("+ " + kind)) BeginPlace(kind);
        }

        GUILayout.Space(8);
        GUILayout.Label("COLOUR PALETTE");
        GUILayout.BeginHorizontal();
        foreach (var c in palette)
        {
            GUI.backgroundColor = c;
            if (GUILayout.Button(" ", GUILayout.Width(38), GUILayout.Height(28))) activeColor = c;
        }
        GUI.backgroundColor = Color.white;
        GUILayout.EndHorizontal();

        if (GUILayout.Button(paintMode ? "Stop painting" : "Paint wall faces")) { CancelMove(); paintMode = !paintMode; }

        if (selected != null)
        {
            GUILayout.Space(8);
            GUILayout.Label("SELECTED: " + selected.data.kind);
            GUI.enabled = moving == null;
            if (GUILayout.Button("Move")) { BeginMoveExisting(selected); }
            if (GUILayout.Button("Rotate (" + rotSnapOptions[rotSnapIndex] + "°)")) RotateSelected();
            if (GUILayout.Button("Duplicate")) DuplicateSelected();
            if (GUILayout.Button("Apply selected colour")) ApplyColorToSelected();
            if (GUILayout.Button("Delete")) RemoveSelected();
            GUI.enabled = true;

            if (selected != null && selected.light != null)
            {
                bool prevLight = selected.data.enabled;
                selected.data.enabled = GUILayout.Toggle(selected.data.enabled, "Light on");
                if (selected.data.enabled != prevLight) { Apply(selected); CommitProjectState(); }

                GUILayout.Label("Intensity: " + selected.data.intensity.ToString("F1"));
                float newIntensity = GUILayout.HorizontalSlider(selected.data.intensity, 0, 10);
                if (Mathf.Abs(newIntensity - selected.data.intensity) > 0.05f) { selected.data.intensity = newIntensity; Apply(selected); }

                GUILayout.Label("Range: " + selected.data.range.ToString("F1"));
                float newRange = GUILayout.HorizontalSlider(selected.data.range, 1, 15);
                if (Mathf.Abs(newRange - selected.data.range) > 0.05f) { selected.data.range = newRange; Apply(selected); }

                if (Event.current.type == EventType.MouseUp) CommitProjectState();
            }
        }

        GUILayout.Space(8);
        if (GUILayout.Button("Save full project (Ctrl+S)")) SaveFullProject();
        if (GUILayout.Button("Load full project")) LoadFullProject();
        GUILayout.BeginHorizontal();
        if (GUILayout.Button("Undo (Ctrl+Z)")) UndoProject();
        if (GUILayout.Button("Redo (Ctrl+Y)")) RedoProject();
        GUILayout.EndHorizontal();
        if (GUILayout.Button("Import old decoration file")) Load();

        GUILayout.Space(6);
        GUILayout.Label(message);
        GUILayout.Space(4);
        GUILayout.Label("WASD: pan camera | Q/E: rotate camera\nRight drag: orbit | Middle drag: pan | Wheel: zoom\nF: focus selected | R: rotate item\nShift: freehand | Esc: cancel");
        GUILayout.EndScrollView();
        GUILayout.EndArea();
    }

    void OnDestroy()
    {
        OnCameraModeChanged -= HandleCameraModeChanged;
        foreach (var m in ownedMaterials) if (m != null) Destroy(m);
        if (baseMaterial != null) Destroy(baseMaterial);
    }
}

```

---

## 2. Assets/Scripts/InteriorPrototype.Project.cs
```csharp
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

```

---

## 3. Assets/Scripts/SolarMath.cs
```csharp
using System;
using UnityEngine;

/// <summary>
/// Pure static astronomical solar-position and photometric helper (NOAA Spencer approximation).
/// Coordinate convention: Unity +Z = True North (when northOffsetDegrees == 0), +X = East, -Z = South, -X = West.
/// </summary>
public static class SolarMath
{
    public struct SolarResult
    {
        public float elevationDeg;
        public float azimuthDeg;
        public float adjustedAzimuthDeg;
        public Vector3 sunDirection;
        public Quaternion lightRotation;
        public Color sunColor;
        public float sunIntensity;
        public Color ambientColor;
        public float ambientIntensity;
        public bool isNight;
    }

    public readonly struct CityPreset
    {
        public readonly string name;
        public readonly float latitude;
        public readonly float longitude;
        public readonly float timezoneOffsetHours;

        public CityPreset(string name, float latitude, float longitude, float timezoneOffsetHours)
        {
            this.name = name;
            this.latitude = latitude;
            this.longitude = longitude;
            this.timezoneOffsetHours = timezoneOffsetHours;
        }
    }

    public static readonly CityPreset[] CityPresets =
    {
        new CityPreset("Pune", 18.5204f, 73.8567f, 5.5f),
        new CityPreset("Mumbai", 19.0760f, 72.8777f, 5.5f),
        new CityPreset("Delhi", 28.6139f, 77.2090f, 5.5f),
        new CityPreset("Bengaluru", 12.9716f, 77.5946f, 5.5f),
        new CityPreset("Hyderabad", 17.3850f, 78.4867f, 5.5f),
        new CityPreset("Chennai", 13.0827f, 80.2707f, 5.5f)
    };

    public static readonly string[] CityNames =
    {
        "Pune",
        "Mumbai",
        "Delhi",
        "Bengaluru",
        "Hyderabad",
        "Chennai"
    };

    private static readonly Color TwilightSunColor = new Color(1.0f, 0.5333f, 0.2667f);     // #FF8844
    private static readonly Color GoldenHourSunColor = new Color(1.0f, 0.6667f, 0.4000f);   // #FFAA66
    private static readonly Color WarmIvorySunColor = new Color(1.0f, 0.9020f, 0.7608f);    // #FFE6C2
    private static readonly Color MiddaySunColor = new Color(1.0f, 0.9686f, 0.9176f);       // #FFF7EA

    private static readonly Color NightAmbientColor = new Color(0.2275f, 0.2941f, 0.4000f);   // #3A4B66
    private static readonly Color GoldenAmbientColor = new Color(0.5490f, 0.4784f, 0.4471f);  // #8C7A72
    private static readonly Color MorningAmbientColor = new Color(0.7294f, 0.7686f, 0.8235f); // #BAC4D2
    private static readonly Color MiddayAmbientColor = new Color(0.8235f, 0.8627f, 0.9098f);  // #D2DCE8

    public static bool TryGetCityPreset(string cityName, out CityPreset preset)
    {
        int idx = GetCityPresetIndex(cityName);
        if (idx >= 0)
        {
            preset = CityPresets[idx];
            return true;
        }

        preset = default;
        return false;
    }

    public static CityPreset GetCityPresetOrDefault(string cityName)
    {
        return TryGetCityPreset(cityName, out CityPreset preset) ? preset : CityPresets[0];
    }

    public static int GetCityPresetIndex(string cityName)
    {
        if (string.IsNullOrWhiteSpace(cityName))
            return -1;

        for (int i = 0; i < CityPresets.Length; i++)
        {
            if (string.Equals(CityPresets[i].name, cityName.Trim(), StringComparison.OrdinalIgnoreCase))
                return i;
        }

        return -1;
    }

    public static SolarResult Calculate(
        float latitudeDeg,
        float longitudeDeg,
        float timezoneOffsetHours,
        int dayOfYear,
        float localTimeHours,
        float northOffsetDegrees = 0f)
    {
        double latDeg = Mathf.Clamp(float.IsFinite(latitudeDeg) ? latitudeDeg : 18.5204f, -89.999f, 89.999f);
        double lonDeg = float.IsFinite(longitudeDeg) ? longitudeDeg : 73.8567f;
        double tzHours = float.IsFinite(timezoneOffsetHours) ? timezoneOffsetHours : 5.5f;
        int doy = Mathf.Clamp(dayOfYear, 1, 365);
        double localHours = float.IsFinite(localTimeHours) ? localTimeHours : 12.0;
        float northOffset = float.IsFinite(northOffsetDegrees) ? northOffsetDegrees : 0f;

        // 1. Fractional year (gamma) in radians
        double gamma = (2.0 * Math.PI / 365.0) * (doy - 1.0 + (localHours - 12.0) / 24.0);

        // 2. NOAA Spencer Equation of Time (minutes) and Solar Declination (radians)
        double eqTime = 229.18 * (
            0.000075
            + 0.001868 * Math.Cos(gamma)
            - 0.032077 * Math.Sin(gamma)
            - 0.014615 * Math.Cos(2.0 * gamma)
            - 0.040849 * Math.Sin(2.0 * gamma));

        double decl =
            0.006918
            - 0.399912 * Math.Cos(gamma)
            + 0.070257 * Math.Sin(gamma)
            - 0.006758 * Math.Cos(2.0 * gamma)
            + 0.000907 * Math.Sin(2.0 * gamma)
            - 0.002697 * Math.Cos(3.0 * gamma)
            + 0.001480 * Math.Sin(3.0 * gamma);

        // 3. True Solar Time (minutes)
        double timeOffset = eqTime + 4.0 * lonDeg - 60.0 * tzHours;
        double tst = localHours * 60.0 + timeOffset;

        // 4. Hour Angle (degrees)
        double haDeg = (tst / 4.0) - 180.0;

        // 5. Solar Elevation and Azimuth (clockwise from True North: 0=N, 90=E, 180=S, 270=W)
        const double degToRad = Math.PI / 180.0;
        const double radToDeg = 180.0 / Math.PI;

        double latRad = latDeg * degToRad;
        double haRad = haDeg * degToRad;

        double sinLat = Math.Sin(latRad);
        double cosLat = Math.Cos(latRad);
        double sinDecl = Math.Sin(decl);
        double cosDecl = Math.Cos(decl);
        double sinHa = Math.Sin(haRad);
        double cosHa = Math.Cos(haRad);

        // Local ENU unit vector toward sun (singularity-free at poles and zenith)
        double sinEl = sinLat * sinDecl + cosLat * cosDecl * cosHa;
        float clampedSinEl = Mathf.Clamp((float)sinEl, -1f, 1f);
        float elevationDeg = Mathf.Asin(clampedSinEl) * Mathf.Rad2Deg;

        double east = -cosDecl * sinHa;
        double north = sinDecl * cosLat - cosDecl * sinLat * cosHa;
        double azDegRaw = (Math.Abs(east) < 1e-9 && Math.Abs(north) < 1e-9)
            ? 0.0
            : Math.Atan2(east, north) * radToDeg;

        float azimuthDeg = Mathf.Repeat((float)azDegRaw, 360f);
        float adjustedAzimuthDeg = Mathf.Repeat(azimuthDeg + northOffset, 360f);

        // 6. Unity world direction toward sun (+Z = North, +X = East, +Y = Up)
        float elRad = elevationDeg * Mathf.Deg2Rad;
        float adjAzRad = adjustedAzimuthDeg * Mathf.Deg2Rad;
        float cosEl = Mathf.Cos(elRad);

        Vector3 sunDirection = new Vector3(
            cosEl * Mathf.Sin(adjAzRad),
            Mathf.Sin(elRad),
            cosEl * Mathf.Cos(adjAzRad));

        if (sunDirection.sqrMagnitude > 1e-8f)
            sunDirection.Normalize();
        else
            sunDirection = Vector3.up;

        // Directional light shines from sun toward origin (-sunDirection)
        Vector3 lightForward = -sunDirection;
        Vector3 upHint = Mathf.Abs(lightForward.y) > 0.9995f ? Vector3.forward : Vector3.up;
        Quaternion lightRotation = Quaternion.LookRotation(lightForward, upHint);

        // 7. Photometric appearance
        var appearance = EvaluateSunAppearance(elevationDeg);

        return new SolarResult
        {
            elevationDeg = elevationDeg,
            azimuthDeg = azimuthDeg,
            adjustedAzimuthDeg = adjustedAzimuthDeg,
            sunDirection = sunDirection,
            lightRotation = lightRotation,
            sunColor = appearance.sunColor,
            sunIntensity = appearance.sunIntensity,
            ambientColor = appearance.ambientColor,
            ambientIntensity = appearance.ambientIntensity,
            isNight = elevationDeg < -2f
        };
    }

    public static (Color sunColor, float sunIntensity, Color ambientColor, float ambientIntensity) EvaluateSunAppearance(float elevationDeg)
    {
        if (!float.IsFinite(elevationDeg) || elevationDeg < -2f)
        {
            return (TwilightSunColor, 0f, NightAmbientColor, 0.08f);
        }

        if (elevationDeg < 0f)
        {
            float t = Mathf.InverseLerp(-2f, 0f, elevationDeg);
            return (
                Color.Lerp(TwilightSunColor, GoldenHourSunColor, t),
                Mathf.Lerp(0f, 0.15f, t),
                Color.Lerp(NightAmbientColor, GoldenAmbientColor, t),
                Mathf.Lerp(0.08f, 0.16f, t));
        }

        if (elevationDeg < 12f)
        {
            float t = Mathf.InverseLerp(0f, 12f, elevationDeg);
            return (
                Color.Lerp(GoldenHourSunColor, WarmIvorySunColor, t),
                Mathf.Lerp(0.15f, 1.4f, t),
                Color.Lerp(GoldenAmbientColor, MorningAmbientColor, t),
                Mathf.Lerp(0.16f, 0.20f, t));
        }

        if (elevationDeg < 35f)
        {
            float t = Mathf.InverseLerp(12f, 35f, elevationDeg);
            return (
                Color.Lerp(WarmIvorySunColor, MiddaySunColor, t),
                Mathf.Lerp(1.4f, 2.4f, t),
                Color.Lerp(MorningAmbientColor, MiddayAmbientColor, t),
                Mathf.Lerp(0.20f, 0.24f, t));
        }

        float middayT = Mathf.InverseLerp(35f, 75f, elevationDeg);
        return (
            MiddaySunColor,
            Mathf.Lerp(2.4f, 2.8f, middayT),
            MiddayAmbientColor,
            Mathf.Lerp(0.24f, 0.28f, middayT));
    }
}

```

---

## 4. Assets/Scripts/SunlightController.cs
```csharp
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Headless MonoBehaviour driving the scene's Directional Light, ambient/sky response,
/// city/season presets, animated timelapse, and a subtle non-colliding North compass gizmo.
/// </summary>
public class SunlightController : MonoBehaviour
{
    public event Action<SolarMath.SolarResult> OnSunUpdated;

    readonly InteriorPrototype.SiteEnvironmentData state = new InteriorPrototype.SiteEnvironmentData();
    SolarMath.SolarResult currentSun;
    Light sunLight;

    bool animating;
    float animHoursPerSecond = 1.5f;

    GameObject compassRoot;
    readonly List<Material> ownedMaterials = new List<Material>();

    public SolarMath.SolarResult CurrentSun => currentSun;
    public bool IsAnimating => animating;
    public float TimeOfDayHours => state.timeOfDayHours;
    public int DayOfYear => state.dayOfYear;
    public float NorthOffsetDegrees => state.northOffsetDegrees;
    public string CityPreset => state.cityPreset;
    public Light SunLight => sunLight;

    void Awake()
    {
        EnsureSunLight();
        BuildNorthCompass();
        ApplySun();
    }

    void Update()
    {
        if (!animating) return;

        float next = state.timeOfDayHours + animHoursPerSecond * Time.deltaTime;
        if (next > 19f) next = 6f + (next - 19f);
        if (next < 6f) next = 6f;
        state.timeOfDayHours = next;
        ApplySun();
    }

    public void SetTimeOfDay(float hours)
    {
        if (!float.IsFinite(hours)) return;
        state.timeOfDayHours = Mathf.Clamp(hours, 0f, 24f);
        ApplySun();
    }

    public void StepTimeMinutes(float deltaMinutes)
    {
        if (!float.IsFinite(deltaMinutes)) return;
        float next = state.timeOfDayHours + (deltaMinutes / 60f);
        state.timeOfDayHours = Mathf.Repeat(next, 24f);
        ApplySun();
    }

    public void SetDayOfYear(int dayOfYear)
    {
        state.dayOfYear = Mathf.Clamp(dayOfYear, 1, 365);
        ApplySun();
    }

    public void SetSeasonPreset(string season)
    {
        if (string.IsNullOrEmpty(season)) return;
        switch (season.Trim().ToLowerInvariant())
        {
            case "summer":
                SetDayOfYear(172); // Jun 21
                break;
            case "equinox":
            case "spring":
            case "autumn":
                SetDayOfYear(80);  // Mar 21
                break;
            case "winter":
                SetDayOfYear(355); // Dec 21
                break;
        }
    }

    public void SetLocation(float lat, float lon, float tzOffset, string label = "Custom")
    {
        if (float.IsFinite(lat)) state.latitude = Mathf.Clamp(lat, -89f, 89f);
        if (float.IsFinite(lon)) state.longitude = Mathf.Clamp(lon, -180f, 180f);
        if (float.IsFinite(tzOffset)) state.timezoneOffsetHours = Mathf.Clamp(tzOffset, -12f, 14f);
        state.cityPreset = string.IsNullOrEmpty(label) ? "Custom" : label;
        ApplySun();
    }

    public void SetCityPreset(string cityName)
    {
        var preset = SolarMath.GetCityPresetOrDefault(cityName);
        state.latitude = preset.latitude;
        state.longitude = preset.longitude;
        state.timezoneOffsetHours = preset.timezoneOffsetHours;
        state.cityPreset = preset.name;
        ApplySun();
    }

    public void CycleCityPreset()
    {
        int idx = SolarMath.GetCityPresetIndex(state.cityPreset);
        int next = (idx + 1) % SolarMath.CityNames.Length;
        SetCityPreset(SolarMath.CityNames[next]);
    }

    public void SetNorthOffset(float degrees)
    {
        if (!float.IsFinite(degrees)) return;
        state.northOffsetDegrees = Mathf.Repeat(degrees, 360f);
        ApplySun();
    }

    public void ToggleAnimation(bool playing, float hoursPerSecond = 1.5f)
    {
        animating = playing;
        if (float.IsFinite(hoursPerSecond) && hoursPerSecond > 0f)
        {
            animHoursPerSecond = hoursPerSecond;
        }
        if (animating && (state.timeOfDayHours < 6f || state.timeOfDayHours > 19f))
        {
            state.timeOfDayHours = 6f;
            ApplySun();
        }
    }

    public InteriorPrototype.SiteEnvironmentData ExportState()
    {
        return new InteriorPrototype.SiteEnvironmentData
        {
            latitude = state.latitude,
            longitude = state.longitude,
            timezoneOffsetHours = state.timezoneOffsetHours,
            dayOfYear = state.dayOfYear,
            timeOfDayHours = state.timeOfDayHours,
            northOffsetDegrees = state.northOffsetDegrees,
            cityPreset = state.cityPreset,
            indoorAmbientMultiplier = state.indoorAmbientMultiplier,
            totalFloors = state.totalFloors,
            activeFloorIndex = state.activeFloorIndex,
            floorToFloorHeight = state.floorToFloorHeight,
            surroundingsEnabled = state.surroundingsEnabled,
            surroundingsRadiusMeters = state.surroundingsRadiusMeters
        };
    }

    public void ImportState(InteriorPrototype.SiteEnvironmentData data)
    {
        if (data == null) return;
        if (float.IsFinite(data.latitude)) state.latitude = Mathf.Clamp(data.latitude, -89f, 89f);
        if (float.IsFinite(data.longitude)) state.longitude = Mathf.Clamp(data.longitude, -180f, 180f);
        if (float.IsFinite(data.timezoneOffsetHours)) state.timezoneOffsetHours = Mathf.Clamp(data.timezoneOffsetHours, -12f, 14f);
        state.dayOfYear = Mathf.Clamp(data.dayOfYear, 1, 365);
        if (float.IsFinite(data.timeOfDayHours)) state.timeOfDayHours = Mathf.Clamp(data.timeOfDayHours, 0f, 24f);
        if (float.IsFinite(data.northOffsetDegrees)) state.northOffsetDegrees = Mathf.Repeat(data.northOffsetDegrees, 360f);
        state.cityPreset = string.IsNullOrEmpty(data.cityPreset) ? "Pune" : data.cityPreset;
        if (float.IsFinite(data.indoorAmbientMultiplier)) state.indoorAmbientMultiplier = Mathf.Clamp(data.indoorAmbientMultiplier, 0f, 4f);
        state.totalFloors = Mathf.Clamp(data.totalFloors, 1, 60);
        state.activeFloorIndex = Mathf.Clamp(data.activeFloorIndex, 0, state.totalFloors - 1);
        if (float.IsFinite(data.floorToFloorHeight)) state.floorToFloorHeight = Mathf.Clamp(data.floorToFloorHeight, 2f, 6f);
        state.surroundingsEnabled = data.surroundingsEnabled;
        if (float.IsFinite(data.surroundingsRadiusMeters)) state.surroundingsRadiusMeters = Mathf.Clamp(data.surroundingsRadiusMeters, 10f, 2000f);

        ApplySun();
    }

    void EnsureSunLight()
    {
        if (sunLight != null) return;

        var lights = FindObjectsByType<Light>();
        for (int i = 0; i < lights.Length; i++)
        {
            if (lights[i] != null && lights[i].type == LightType.Directional)
            {
                sunLight = lights[i];
                break;
            }
        }

        if (sunLight == null)
        {
            var obj = new GameObject("Sun Directional Light");
            sunLight = obj.AddComponent<Light>();
            sunLight.type = LightType.Directional;
        }

        sunLight.shadows = LightShadows.Soft;
        sunLight.shadowStrength = 1.0f;
        sunLight.shadowBias = 0.02f;
        sunLight.shadowNormalBias = 0.08f;
        sunLight.shadowNearPlane = 0.1f;
    }

    void ApplySun()
    {
        EnsureSunLight();

        currentSun = SolarMath.Calculate(
            state.latitude,
            state.longitude,
            state.timezoneOffsetHours,
            state.dayOfYear,
            state.timeOfDayHours,
            state.northOffsetDegrees);

        if (sunLight != null)
        {
            sunLight.transform.rotation = currentSun.lightRotation;
            sunLight.color = currentSun.sunColor;
            sunLight.intensity = currentSun.sunIntensity;
            sunLight.enabled = !currentSun.isNight && currentSun.sunIntensity > 0.001f;
        }

        RenderSettings.ambientMode = AmbientMode.Flat;
        RenderSettings.ambientLight = currentSun.ambientColor * (currentSun.ambientIntensity * state.indoorAmbientMultiplier);

        UpdateSkyBackground(currentSun.elevationDeg);

        if (compassRoot != null)
        {
            compassRoot.transform.localRotation = Quaternion.Euler(0f, state.northOffsetDegrees, 0f);
        }

        OnSunUpdated?.Invoke(currentSun);
    }

    void UpdateSkyBackground(float elevationDeg)
    {
        Camera cam = Camera.main;
        if (cam == null) return;

        Color nightBg = new Color(0.08f, 0.10f, 0.15f);
        Color goldenBg = new Color(0.76f, 0.67f, 0.59f);
        Color dayBg = new Color(0.77f, 0.84f, 0.91f);

        Color target;
        if (elevationDeg <= -2f)
        {
            target = nightBg;
        }
        else if (elevationDeg < 6f)
        {
            float t = Mathf.InverseLerp(-2f, 6f, elevationDeg);
            target = Color.Lerp(nightBg, goldenBg, t);
        }
        else if (elevationDeg < 25f)
        {
            float t = Mathf.InverseLerp(6f, 25f, elevationDeg);
            target = Color.Lerp(goldenBg, dayBg, t);
        }
        else
        {
            target = dayBg;
        }

        cam.backgroundColor = target;
    }

    void BuildNorthCompass()
    {
        if (compassRoot != null) return;

        compassRoot = new GameObject("NorthCompassMarker");
        compassRoot.transform.SetParent(transform, false);
        compassRoot.transform.localPosition = new Vector3(0f, 0.01f, 0f);
        compassRoot.transform.localRotation = Quaternion.Euler(0f, state.northOffsetDegrees, 0f);

        Shader shader = Shader.Find("Universal Render Pipeline/Unlit");
        if (shader == null) shader = Shader.Find("Unlit/Color");
        if (shader == null) shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null) shader = Shader.Find("Standard");

        Material northMat = new Material(shader);
        northMat.color = new Color(0.86f, 0.25f, 0.22f, 1f);
        ownedMaterials.Add(northMat);

        Material cardinalMat = new Material(shader);
        cardinalMat.color = new Color(0.55f, 0.58f, 0.64f, 1f);
        ownedMaterials.Add(cardinalMat);

        // Place compass ring just outside the default 8x6m footprint (radius 5.5m)
        float radius = 5.5f;

        // North pointer (+Z) — elongated red arrow shaft + chevron tips
        CreateCompassBar("NorthShaft", new Vector3(0f, 0f, radius + 0.35f), new Vector3(0.08f, 0.01f, 0.70f), 0f, northMat);
        CreateCompassBar("NorthTipL", new Vector3(-0.14f, 0f, radius + 0.58f), new Vector3(0.08f, 0.01f, 0.34f), 38f, northMat);
        CreateCompassBar("NorthTipR", new Vector3(0.14f, 0f, radius + 0.58f), new Vector3(0.08f, 0.01f, 0.34f), -38f, northMat);

        // Subtle East (+X), South (-Z), West (-X) tick marks
        CreateCompassBar("EastTick", new Vector3(radius + 0.20f, 0f, 0f), new Vector3(0.40f, 0.01f, 0.05f), 0f, cardinalMat);
        CreateCompassBar("SouthTick", new Vector3(0f, 0f, -(radius + 0.20f)), new Vector3(0.05f, 0.01f, 0.40f), 0f, cardinalMat);
        CreateCompassBar("WestTick", new Vector3(-(radius + 0.20f), 0f, 0f), new Vector3(0.40f, 0.01f, 0.05f), 0f, cardinalMat);
    }

    void CreateCompassBar(string partName, Vector3 localPos, Vector3 scale, float yawDeg, Material mat)
    {
        var g = GameObject.CreatePrimitive(PrimitiveType.Cube);
        g.name = partName;
        g.transform.SetParent(compassRoot.transform, false);
        g.transform.localPosition = localPos;
        g.transform.localRotation = Quaternion.Euler(0f, yawDeg, 0f);
        g.transform.localScale = scale;

        var col = g.GetComponent<Collider>();
        if (col != null) Destroy(col);

        var r = g.GetComponent<Renderer>();
        if (r != null)
        {
            r.sharedMaterial = mat;
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = false;
        }
    }

    void OnDestroy()
    {
        if (compassRoot != null) Destroy(compassRoot);
        for (int i = 0; i < ownedMaterials.Count; i++)
        {
            if (ownedMaterials[i] != null) Destroy(ownedMaterials[i]);
        }
        ownedMaterials.Clear();
    }
}

```

---

## 5. Assets/Scripts/WalkthroughController.cs
```csharp
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;

/// <summary>
/// Headless first-person walkthrough controller (zero uGUI).
/// Owns a doorway-safe CharacterController rig (radius 0.26m / diameter 0.52m),
/// unobstructed spawn search, WASD + gravity movement, dual mouse-look
/// (pointer-lock + right-drag), and pass-through sunlight/lighting hotkeys.
/// </summary>
public class WalkthroughController : MonoBehaviour
{
    public const float DefaultRadius = 0.26f;
    public const float DefaultHeight = 1.72f;
    public const float DefaultStepOffset = 0.25f;
    public const float DefaultSlopeLimit = 45f;
    public const float DefaultSkinWidth = 0.03f;
    public const float DefaultEyeHeight = 1.60f;
    public const float MinEyeHeight = 1.45f;
    public const float MaxEyeHeight = 1.85f;

    [Header("Character Dimensions (Doorway-Safe)")]
    [SerializeField] private float ccRadius = DefaultRadius;
    [SerializeField] private float ccHeight = DefaultHeight;
    [SerializeField] private float ccStepOffset = DefaultStepOffset;
    [SerializeField] private float ccSlopeLimit = DefaultSlopeLimit;
    [SerializeField] private float ccSkinWidth = DefaultSkinWidth;
    [SerializeField, Range(MinEyeHeight, MaxEyeHeight)] private float eyeHeight = DefaultEyeHeight;

    [Header("Movement & Look")]
    [SerializeField] private float walkSpeed = 2.2f;
    [SerializeField] private float sprintSpeed = 3.8f;
    [SerializeField] private float slowSpeed = 1.0f;
    [SerializeField] private float gravity = -9.81f;
    [SerializeField] private float mouseSensitivity = 2.2f;
    [SerializeField] private float minPitch = -75f;
    [SerializeField] private float maxPitch = 75f;
    [SerializeField] private float killFloorY = -2.5f;

    private InteriorPrototype app;
    private SunlightController sun;
    private LightingAtmosphereController lighting;
    private EditorUIManager uiManager;

    private GameObject playerObj;
    private CharacterController cc;
    private Camera activeCam;

    private float yaw;
    private float pitch;
    private float verticalVelocity;
    private Vector3 lastSafePosition;
    private bool rightDragging;
    private int activatedFrame = -1;

    private readonly Collider[] overlapBuffer = new Collider[32];

    public bool IsActive { get; private set; }
    public bool IsCursorLocked => Cursor.lockState == CursorLockMode.Locked;
    public CharacterController Character => cc;
    public float EyeHeight => eyeHeight;
    public float Yaw => yaw;
    public float Pitch => pitch;

    private void Awake()
    {
        CacheSiblingControllers();
        EnsurePlayerRig();
    }

    private void CacheSiblingControllers()
    {
        if (app == null) app = GetComponent<InteriorPrototype>();
        if (sun == null) sun = GetComponent<SunlightController>();
        if (lighting == null) lighting = GetComponent<LightingAtmosphereController>();
        if (uiManager == null) uiManager = GetComponent<EditorUIManager>();
    }

    private void EnsurePlayerRig()
    {
        if (playerObj != null && cc != null) return;

        if (playerObj == null)
        {
            playerObj = new GameObject("WalkthroughPlayer");
            playerObj.transform.SetParent(transform, false);
        }

        cc = playerObj.GetComponent<CharacterController>();
        if (cc == null) cc = playerObj.AddComponent<CharacterController>();

        cc.radius = ccRadius;
        cc.height = ccHeight;
        cc.center = new Vector3(0f, ccHeight * 0.5f, 0f);
        cc.stepOffset = ccStepOffset;
        cc.slopeLimit = ccSlopeLimit;
        cc.skinWidth = ccSkinWidth;
        cc.minMoveDistance = 0f;

        if (!IsActive)
        {
            playerObj.SetActive(false);
        }
    }

    public void SetEyeHeight(float meters)
    {
        if (!float.IsFinite(meters)) return;
        eyeHeight = Mathf.Clamp(meters, MinEyeHeight, MaxEyeHeight);
        if (IsActive) SyncCameraTransform();
    }

    public void Activate(Camera cam, Vector3 spawnPosition, float initialYaw = 0f)
    {
        CacheSiblingControllers();
        EnsurePlayerRig();

        activeCam = cam != null ? cam : Camera.main;
        IsActive = true;
        activatedFrame = Time.frameCount;
        rightDragging = false;

        UnlockCursor();
        playerObj.SetActive(true);
        TeleportTo(spawnPosition, initialYaw, 0f);
    }

    public void Deactivate()
    {
        UnlockCursor();
        IsActive = false;
        rightDragging = false;
        verticalVelocity = 0f;
        activeCam = null;

        if (playerObj != null)
        {
            playerObj.SetActive(false);
        }
    }

    public void TeleportTo(Vector3 position, float yawDeg, float pitchDeg = 0f)
    {
        EnsurePlayerRig();
        if (!float.IsFinite(position.x) || !float.IsFinite(position.y) || !float.IsFinite(position.z))
            position = Vector3.up * 0.02f;

        bool wasEnabled = cc.enabled;
        cc.enabled = false;
        playerObj.transform.position = position;
        cc.enabled = wasEnabled || IsActive;

        yaw = float.IsFinite(yawDeg) ? Mathf.Repeat(yawDeg, 360f) : 0f;
        pitch = float.IsFinite(pitchDeg) ? Mathf.Clamp(pitchDeg, minPitch, maxPitch) : 0f;
        verticalVelocity = 0f;
        lastSafePosition = position;

        SyncCameraTransform();
    }

    public CollisionFlags MoveStep(Vector3 worldHorizontalDelta)
    {
        EnsurePlayerRig();
        if (!playerObj.activeSelf || !cc.enabled) return CollisionFlags.None;

        Vector3 motion = new Vector3(
            float.IsFinite(worldHorizontalDelta.x) ? worldHorizontalDelta.x : 0f,
            -0.05f,
            float.IsFinite(worldHorizontalDelta.z) ? worldHorizontalDelta.z : 0f);

        CollisionFlags flags = cc.Move(motion);
        if (cc.isGrounded && playerObj.transform.position.y > -2f)
        {
            lastSafePosition = playerObj.transform.position;
        }
        SyncCameraTransform();
        return flags;
    }

    public Vector3 FindBestWalkthroughSpawn(
        IReadOnlyList<InteriorPrototype.SurfaceClassifier> floors,
        out float initialYaw)
    {
        CacheSiblingControllers();
        EnsurePlayerRig();
        Physics.SyncTransforms();

        InteriorPrototype.SurfaceClassifier bestInterior = null;
        float bestInteriorArea = -1f;
        InteriorPrototype.SurfaceClassifier bestAny = null;
        float bestAnyArea = -1f;

        if (floors != null)
        {
            for (int i = 0; i < floors.Count; i++)
            {
                var sc = floors[i];
                if (sc == null || !sc.gameObject.activeInHierarchy) continue;
                if (sc.category != InteriorPrototype.SurfaceCategory.Floor) continue;
                if (BelongsToFurnitureItem(sc.transform, out _)) continue;

                Rect r = ResolveFloorRect(sc);
                float area = r.width * r.height;
                if (area > bestAnyArea)
                {
                    bestAnyArea = area;
                    bestAny = sc;
                }

                if (!IsExteriorFloor(sc) && area > bestInteriorArea)
                {
                    bestInteriorArea = area;
                    bestInterior = sc;
                }
            }
        }

        InteriorPrototype.SurfaceClassifier chosen = bestInterior ?? bestAny;
        Rect floorRect = chosen != null ? ResolveFloorRect(chosen) : new Rect(-4f, -3f, 8f, 6f);
        float floorElev = chosen != null ? chosen.elevation : 0f;

        float spawnY = floorElev + 0.02f;
        Vector3 centerCandidate = (floorRect.width > 0.01f && floorRect.height > 0.01f)
            ? new Vector3(floorRect.center.x, spawnY, floorRect.center.y)
            : new Vector3(0f, spawnY, 0f);

        Vector3 chosenPos = centerCandidate;
        if (!IsSpawnPointClear(centerCandidate))
        {
            float margin = ccRadius + 0.10f;
            float maxRadius = Mathf.Max(4.0f, Mathf.Max(floorRect.width, floorRect.height) * 0.65f);
            bool found = false;

            for (float r = 0.4f; r <= maxRadius && !found; r += 0.4f)
            {
                for (int i = 0; i < 8; i++)
                {
                    float rad = i * 45f * Mathf.Deg2Rad;
                    float cx = centerCandidate.x + Mathf.Cos(rad) * r;
                    float cz = centerCandidate.z + Mathf.Sin(rad) * r;

                    if (cx < floorRect.xMin + margin || cx > floorRect.xMax - margin ||
                        cz < floorRect.yMin + margin || cz > floorRect.yMax - margin)
                    {
                        continue;
                    }

                    Vector3 candidate = new Vector3(cx, spawnY, cz);
                    if (IsSpawnPointClear(candidate))
                    {
                        chosenPos = candidate;
                        found = true;
                        break;
                    }
                }
            }
        }

        initialYaw = ComputeInitialYaw(chosenPos, centerCandidate);
        return chosenPos;
    }

    private Rect ResolveFloorRect(InteriorPrototype.SurfaceClassifier sc)
    {
        if (sc.bounds.width > 0.05f && sc.bounds.height > 0.05f) return sc.bounds;
        var col = sc.GetComponent<Collider>();
        if (col != null)
        {
            Bounds b = col.bounds;
            return new Rect(b.min.x, b.min.z, b.size.x, b.size.z);
        }
        return new Rect(-4f, -3f, 8f, 6f);
    }

    private static bool IsExteriorFloor(InteriorPrototype.SurfaceClassifier sc)
    {
        if (sc == null) return false;
        if (ContainsExteriorKeyword(sc.gameObject.name)) return true;
        if (ContainsExteriorKeyword(sc.surfaceId)) return true;
        if (sc.transform.parent != null && ContainsExteriorKeyword(sc.transform.parent.name)) return true;
        return false;
    }

    private static bool ContainsExteriorKeyword(string text)
    {
        if (string.IsNullOrEmpty(text)) return false;
        return text.IndexOf("balcony", StringComparison.OrdinalIgnoreCase) >= 0
            || text.IndexOf("terrace", StringComparison.OrdinalIgnoreCase) >= 0
            || text.IndexOf("patio", StringComparison.OrdinalIgnoreCase) >= 0
            || text.IndexOf("balc_area", StringComparison.OrdinalIgnoreCase) >= 0
            || text.IndexOf("exterior", StringComparison.OrdinalIgnoreCase) >= 0;
    }

    private bool IsSpawnPointClear(Vector3 feetPos)
    {
        float checkRadius = ccRadius * 0.95f;
        Vector3 p0 = feetPos + Vector3.up * (checkRadius + 0.05f);
        Vector3 p1 = feetPos + Vector3.up * (ccHeight - checkRadius);

        int count = Physics.OverlapCapsuleNonAlloc(
            p0, p1, checkRadius, overlapBuffer,
            Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);

        if (count < overlapBuffer.Length)
        {
            for (int i = 0; i < count; i++)
            {
                if (!IsIgnoredSpawnCollider(overlapBuffer[i])) return false;
            }
            return true;
        }

        Collider[] allHits = Physics.OverlapCapsule(
            p0, p1, checkRadius,
            Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);

        for (int i = 0; i < allHits.Length; i++)
        {
            if (!IsIgnoredSpawnCollider(allHits[i])) return false;
        }
        return true;
    }

    private bool BelongsToFurnitureItem(Transform t, out bool isFloorCovering)
    {
        isFloorCovering = false;
        if (t == null) return false;

        if (app != null)
        {
            var items = app.GetAllItems();
            if (items != null)
            {
                for (int i = 0; i < items.Count; i++)
                {
                    var it = items[i];
                    if (it == null || it.root == null) continue;
                    if (t == it.root.transform || t.IsChildOf(it.root.transform))
                    {
                        isFloorCovering = it.data != null && InteriorPrototype.IsFloorCovering(it.data.kind);
                        return true;
                    }
                }
            }
        }

        Transform cur = t;
        while (cur != null && cur != transform)
        {
            var sc = cur.GetComponent<InteriorPrototype.SurfaceClassifier>();
            if (sc != null && sc.category == InteriorPrototype.SurfaceCategory.Furniture)
            {
                isFloorCovering = InteriorPrototype.IsFloorCovering(cur.name);
                return true;
            }
            if (InteriorPrototype.IsFloorCovering(cur.name))
            {
                isFloorCovering = true;
                return true;
            }
            cur = cur.parent;
        }

        return false;
    }

    private bool IsIgnoredSpawnCollider(Collider col)
    {
        if (col == null || !col.enabled) return true;
        if (playerObj != null && (col.gameObject == playerObj || col.transform.IsChildOf(playerObj.transform)))
            return true;

        // Check placed furniture items FIRST: InteriorPrototype.Box() defaults child
        // furniture sub-meshes to SurfaceCategory.Floor, so we must never ignore them
        // unless the item is a floor covering (Carpet / Round carpet / Runner rug).
        if (BelongsToFurnitureItem(col.transform, out bool isFloorCovering))
        {
            return isFloorCovering;
        }

        var classifier = col.GetComponent<InteriorPrototype.SurfaceClassifier>()
            ?? col.GetComponentInParent<InteriorPrototype.SurfaceClassifier>();

        if (classifier != null)
        {
            if (classifier.category == InteriorPrototype.SurfaceCategory.Floor
                || classifier.category == InteriorPrototype.SurfaceCategory.Ceiling
                || classifier.category == InteriorPrototype.SurfaceCategory.Preview)
            {
                return true;
            }
        }

        string colName = col.gameObject.name;
        if (colName == "Floor"
            || colName.StartsWith("Floor_", StringComparison.OrdinalIgnoreCase)
            || colName == "BalconySlab")
        {
            return true;
        }

        return false;
    }

    private float ComputeInitialYaw(Vector3 spawnPos, Vector3 roomCenter)
    {
        if (TryFindPrimaryWindowPosition(out Vector3 winPos))
        {
            Vector3 toWin = winPos - spawnPos;
            toWin.y = 0f;
            if (toWin.sqrMagnitude > 0.04f)
            {
                return Mathf.Repeat(Mathf.Atan2(toWin.x, toWin.z) * Mathf.Rad2Deg, 360f);
            }
        }

        Vector3 toCenter = roomCenter - spawnPos;
        toCenter.y = 0f;
        if (toCenter.sqrMagnitude > 0.04f)
        {
            return Mathf.Repeat(Mathf.Atan2(toCenter.x, toCenter.z) * Mathf.Rad2Deg, 360f);
        }

        return 0f;
    }

    private bool TryFindPrimaryWindowPosition(out Vector3 winPos)
    {
        winPos = Vector3.zero;
        float bestWidth = -1f;

        if (app != null)
        {
            var layout = app.GetActiveLayout();
            if (layout != null && layout.walls != null)
            {
                for (int i = 0; i < layout.walls.Count; i++)
                {
                    var wall = layout.walls[i];
                    if (wall == null || wall.openings == null) continue;
                    Vector2 delta = wall.b - wall.a;
                    float len = delta.magnitude;
                    if (len < 0.05f) continue;
                    Vector2 dir = delta / len;

                    for (int j = 0; j < wall.openings.Count; j++)
                    {
                        var o = wall.openings[j];
                        if (o == null) continue;
                        if (o.sill > 0.2f && o.width > bestWidth)
                        {
                            bestWidth = o.width;
                            Vector2 p = wall.a + dir * o.center;
                            winPos = new Vector3(p.x, o.sill + o.height * 0.5f, p.y);
                        }
                    }
                }
            }
        }

        if (bestWidth > 0f) return true;

        Transform defaultWindow = transform.Find("Window lower frame");
        if (defaultWindow != null)
        {
            winPos = defaultWindow.position;
            return true;
        }

        return false;
    }

    private void Update()
    {
        if (!IsActive || cc == null || playerObj == null || !playerObj.activeSelf) return;

        bool typing = IsTypingInUI();
        bool pointerOverUI = IsPointerOverUI();

        // Exit & cursor lock/unlock handling
        if (IsCursorLocked)
        {
            if (Input.GetKeyDown(KeyCode.Tab) || Input.GetKeyDown(KeyCode.Escape))
            {
                UnlockCursor();
            }
        }
        else
        {
            if (!typing && Input.GetKeyDown(KeyCode.Escape))
            {
                app?.ExitWalkthrough();
                return;
            }

            if (!pointerOverUI && Input.GetMouseButtonDown(0))
            {
                LockCursor();
            }
        }

        if (!typing && Time.frameCount > activatedFrame && Input.GetKeyDown(KeyCode.V))
        {
            app?.ExitWalkthrough();
            return;
        }

        // Pass-through hotkeys (sunlight & artificial lights)
        if (!typing)
        {
            HandlePassThroughHotkeys();
        }

        // Dual mouse-look (pointer lock OR right-drag while unlocked)
        HandleMouseLook(pointerOverUI);

        // WASD / Arrow movement + gravity
        HandleMovement(typing);
    }

    private void LateUpdate()
    {
        if (!IsActive) return;
        SyncCameraTransform();
    }

    private void HandlePassThroughHotkeys()
    {
        CacheSiblingControllers();

        if (sun != null)
        {
            if (Input.GetKeyDown(KeyCode.LeftBracket))
            {
                sun.StepTimeMinutes(-30f);
            }
            else if (Input.GetKeyDown(KeyCode.RightBracket))
            {
                sun.StepTimeMinutes(30f);
            }

            if (Input.GetKeyDown(KeyCode.T))
            {
                sun.ToggleAnimation(!sun.IsAnimating);
            }
        }

        if (lighting != null && Input.GetKeyDown(KeyCode.L))
        {
            lighting.ToggleMasterLights();
        }
    }

    private void HandleMouseLook(bool pointerOverUI)
    {
        if (IsCursorLocked)
        {
            rightDragging = false;
            ApplyMouseDelta();
            return;
        }

        if (Input.GetMouseButtonDown(1) && !pointerOverUI)
        {
            rightDragging = true;
        }
        if (!Input.GetMouseButton(1))
        {
            rightDragging = false;
        }

        if (rightDragging)
        {
            ApplyMouseDelta();
        }
    }

    private void ApplyMouseDelta()
    {
        float mx = Input.GetAxis("Mouse X") * mouseSensitivity;
        float my = Input.GetAxis("Mouse Y") * mouseSensitivity;
        if (!float.IsFinite(mx)) mx = 0f;
        if (!float.IsFinite(my)) my = 0f;

        yaw = Mathf.Repeat(yaw + mx, 360f);
        pitch = Mathf.Clamp(pitch - my, minPitch, maxPitch);
    }

    private void HandleMovement(bool typing)
    {
        Vector3 horizontalMove = Vector3.zero;

        if (!typing)
        {
            float h = 0f;
            float v = 0f;
            if (Input.GetKey(KeyCode.D) || Input.GetKey(KeyCode.RightArrow)) h += 1f;
            if (Input.GetKey(KeyCode.A) || Input.GetKey(KeyCode.LeftArrow)) h -= 1f;
            if (Input.GetKey(KeyCode.W) || Input.GetKey(KeyCode.UpArrow)) v += 1f;
            if (Input.GetKey(KeyCode.S) || Input.GetKey(KeyCode.DownArrow)) v -= 1f;

            Vector3 inputDir = new Vector3(h, 0f, v);
            if (inputDir.sqrMagnitude > 1f) inputDir.Normalize();

            float speed = walkSpeed;
            if (Input.GetKey(KeyCode.LeftShift)) speed = sprintSpeed;
            else if (Input.GetKey(KeyCode.LeftControl)) speed = slowSpeed;

            Vector3 worldDir = Quaternion.Euler(0f, yaw, 0f) * inputDir;
            horizontalMove = worldDir * speed;
        }

        if (cc.isGrounded && verticalVelocity < 0f)
        {
            verticalVelocity = -1.5f;
        }
        verticalVelocity = Mathf.Max(verticalVelocity + gravity * Time.deltaTime, -20f);

        Vector3 motion = (horizontalMove + Vector3.up * verticalVelocity) * Time.deltaTime;
        cc.Move(motion);

        if (cc.isGrounded && playerObj.transform.position.y > -2f)
        {
            lastSafePosition = playerObj.transform.position;
        }

        if (playerObj.transform.position.y < killFloorY)
        {
            TeleportTo(lastSafePosition, yaw, pitch);
        }
    }

    private void SyncCameraTransform()
    {
        if (!IsActive || activeCam == null || playerObj == null) return;
        activeCam.transform.position = playerObj.transform.position + Vector3.up * eyeHeight;
        activeCam.transform.rotation = Quaternion.Euler(pitch, yaw, 0f);
    }

    private static void LockCursor()
    {
        Cursor.lockState = CursorLockMode.Locked;
        Cursor.visible = false;
    }

    private static void UnlockCursor()
    {
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;
    }

    private bool IsPointerOverUI()
    {
        if (EventSystem.current != null && EventSystem.current.IsPointerOverGameObject())
            return true;
        if (GUIUtility.hotControl != 0)
            return true;
        if (uiManager == null) uiManager = GetComponent<EditorUIManager>();
        if (uiManager != null && uiManager.IsPointerOverSunDevHud(Input.mousePosition))
            return true;
        return false;
    }

    private static bool IsTypingInUI()
    {
        if (EventSystem.current == null) return false;
        GameObject selected = EventSystem.current.currentSelectedGameObject;
        if (selected == null) return false;
        return selected.GetComponent("InputField") != null
            || selected.GetComponent("TMP_InputField") != null;
    }

    private void OnDisable()
    {
        if (IsActive || IsCursorLocked) UnlockCursor();
    }

    private void OnDestroy()
    {
        if (IsActive || IsCursorLocked) UnlockCursor();
        if (playerObj != null) Destroy(playerObj);
    }
}

```

---

## 6. Assets/Scripts/LightingAtmosphereController.cs
```csharp
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Headless MonoBehaviour controlling master indoor artificial lighting (power, dimmer,
/// Kelvin presets, emissive lamp fixtures, dusk/night interior ambient safeguard)
/// and the India-tuned tropical light-neutral palette + HSV shade/intensity adjuster.
/// </summary>
public class LightingAtmosphereController : MonoBehaviour
{
    public readonly struct PaletteSwatch
    {
        public readonly string name;
        public readonly Color color;

        public PaletteSwatch(string name, Color color)
        {
            this.name = name;
            this.color = color;
        }
    }

    public static readonly PaletteSwatch[] TropicalSwatches =
    {
        new PaletteSwatch("Warm Alabaster",    Hex(0xF5, 0xF1, 0xE8)),
        new PaletteSwatch("Soft Beige",        Hex(0xE6, 0xDA, 0xC8)),
        new PaletteSwatch("Sandstone Neutral", Hex(0xD8, 0xC7, 0xB2)),
        new PaletteSwatch("Light Earth Brown", Hex(0xB8, 0x9F, 0x86)),
        new PaletteSwatch("Muted Terracotta",  Hex(0xC9, 0x7E, 0x63)),
        new PaletteSwatch("Pastel Sage",       Hex(0xC7, 0xD3, 0xC5)),
        new PaletteSwatch("Mist Pastel Blue",  Hex(0xC9, 0xD7, 0xDF)),
        new PaletteSwatch("Warm Clay White",   Hex(0xEA, 0xE6, 0xDF))
    };

    public static readonly Color[] TropicalPaletteColors =
    {
        Hex(0xF5, 0xF1, 0xE8), // Warm Alabaster
        Hex(0xE6, 0xDA, 0xC8), // Soft Beige
        Hex(0xD8, 0xC7, 0xB2), // Sandstone Neutral
        Hex(0xB8, 0x9F, 0x86), // Light Earth Brown
        Hex(0xC9, 0x7E, 0x63), // Muted Terracotta
        Hex(0xC7, 0xD3, 0xC5), // Pastel Sage
        Hex(0xC9, 0xD7, 0xDF), // Mist Pastel Blue
        Hex(0xEA, 0xE6, 0xDF)  // Warm Clay White
    };

    const float MinKelvin = 2200f;
    const float MaxKelvin = 6500f;
    const float MinMultiplier = 0f;
    const float MaxMultiplier = 2f;
    const float MinLightnessOffset = -0.25f;
    const float MaxLightnessOffset = 0.25f;
    const float MinSaturationScale = 0.4f;
    const float MaxSaturationScale = 1.4f;
    const float FixtureEmissionMultiplier = 1.4f;
    const float DuskElevationThresholdDeg = 5f;
    const float NightElevationFloorDeg = -2f;
    const float DuskAmbientBounceFloor = 0.14f;

    static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");

    public event Action OnLightingChanged;

    public bool MasterLightsOn { get; private set; } = true;
    public float GlobalLightMultiplier { get; private set; } = 1.0f;
    public float ColorTemperatureKelvin { get; private set; } = 3200f;
    public string ActivePreset { get; private set; } = "Warm2700K";

    public float LightnessOffset { get; private set; }
    public float SaturationScale { get; private set; } = 1f;

    InteriorPrototype app;
    SunlightController sunController;
    bool subscribedToSun;
    bool hasSunResult;
    SolarMath.SolarResult lastSunResult;
    Color baseSunAmbient;
    bool ambientBoostActive;

    void Awake()
    {
        ResolveReferences();
    }

    void OnEnable()
    {
        ResolveReferences();
        EnsureSunSubscription();
    }

    void Start()
    {
        ResolveReferences();
        EnsureSunSubscription();
        SyncInitialSunState();
        RefreshAllLamps();
    }

    void OnDisable()
    {
        UnsubscribeSun();
    }

    void OnDestroy()
    {
        UnsubscribeSun();
    }

    public void SetMasterLightsOn(bool on)
    {
        MasterLightsOn = on;
        RefreshAllLamps();
        OnLightingChanged?.Invoke();
    }

    public void ToggleMasterLights()
    {
        SetMasterLightsOn(!MasterLightsOn);
    }

    public void SetGlobalLightMultiplier(float multiplier)
    {
        if (!float.IsFinite(multiplier)) return;
        GlobalLightMultiplier = Mathf.Clamp(multiplier, MinMultiplier, MaxMultiplier);
        ActivePreset = "Custom";
        RefreshAllLamps();
        OnLightingChanged?.Invoke();
    }

    public void SetColorTemperatureKelvin(float kelvin)
    {
        if (!float.IsFinite(kelvin)) return;
        ColorTemperatureKelvin = Mathf.Clamp(kelvin, MinKelvin, MaxKelvin);
        ActivePreset = "Custom";
        RefreshAllLamps();
        OnLightingChanged?.Invoke();
    }

    public void SetLightingPreset(string preset)
    {
        if (string.IsNullOrWhiteSpace(preset)) return;

        switch (preset.Trim().ToLowerInvariant())
        {
            case "warm2700k":
                ColorTemperatureKelvin = 2700f;
                GlobalLightMultiplier = 1.0f;
                ActivePreset = "Warm2700K";
                break;
            case "neutral4000k":
                ColorTemperatureKelvin = 4000f;
                GlobalLightMultiplier = 1.05f;
                ActivePreset = "Neutral4000K";
                break;
            case "daylight6000k":
                ColorTemperatureKelvin = 6000f;
                GlobalLightMultiplier = 1.15f;
                ActivePreset = "Daylight6000K";
                break;
            case "eveningcozy":
                ColorTemperatureKelvin = 2700f;
                GlobalLightMultiplier = 0.75f;
                ActivePreset = "EveningCozy";
                break;
            default:
                return;
        }

        RefreshAllLamps();
        OnLightingChanged?.Invoke();
    }

    public void CycleKelvinPreset()
    {
        if (string.Equals(ActivePreset, "Warm2700K", StringComparison.OrdinalIgnoreCase))
        {
            SetLightingPreset("Neutral4000K");
        }
        else if (string.Equals(ActivePreset, "Neutral4000K", StringComparison.OrdinalIgnoreCase))
        {
            SetLightingPreset("Daylight6000K");
        }
        else
        {
            SetLightingPreset("Warm2700K");
        }
    }

    public void RefreshAllLamps()
    {
        ResolveReferences();
        EnsureSunSubscription();
        SyncInitialSunState();

        Color lampColor = Mathf.CorrelatedColorTemperatureToRGB(ColorTemperatureKelvin);
        int activeLampCount = 0;

        IReadOnlyList<InteriorPrototype.Item> items = app != null ? app.GetAllItems() : null;
        if (items != null)
        {
            for (int i = 0; i < items.Count; i++)
            {
                InteriorPrototype.Item it = items[i];
                if (it == null || it.data == null || it.light == null) continue;

                bool active = MasterLightsOn && it.data.enabled;
                it.light.enabled = active;
                it.light.intensity = it.data.intensity * GlobalLightMultiplier;
                it.light.color = lampColor;
                it.light.range = it.data.range;

                if (active) activeLampCount++;

                UpdateFixtureEmission(it.root, active, lampColor);
            }
        }

        ApplyDuskAmbientSafeguard(activeLampCount, lampColor);
    }

    public static Color AdjustColorShade(Color baseColor, float lightnessOffset, float saturationScale)
    {
        float clampedLightness = float.IsFinite(lightnessOffset)
            ? Mathf.Clamp(lightnessOffset, MinLightnessOffset, MaxLightnessOffset)
            : 0f;
        float clampedSaturation = float.IsFinite(saturationScale)
            ? Mathf.Clamp(saturationScale, MinSaturationScale, MaxSaturationScale)
            : 1f;

        Color.RGBToHSV(baseColor, out float h, out float s, out float v);
        s = Mathf.Clamp01(s * clampedSaturation);
        v = Mathf.Clamp01(v + clampedLightness);

        Color adjusted = Color.HSVToRGB(h, s, v);
        adjusted.a = baseColor.a;
        return adjusted;
    }

    public void SetShadeAdjustments(float lightnessOffset, float saturationScale)
    {
        if (float.IsFinite(lightnessOffset))
        {
            LightnessOffset = Mathf.Clamp(lightnessOffset, MinLightnessOffset, MaxLightnessOffset);
        }
        if (float.IsFinite(saturationScale))
        {
            SaturationScale = Mathf.Clamp(saturationScale, MinSaturationScale, MaxSaturationScale);
        }
        OnLightingChanged?.Invoke();
    }

    public void ResetShadeAdjustments()
    {
        LightnessOffset = 0f;
        SaturationScale = 1f;
        OnLightingChanged?.Invoke();
    }

    public Color GetAdjustedColor(Color baseColor)
    {
        return AdjustColorShade(baseColor, LightnessOffset, SaturationScale);
    }

    void ResolveReferences()
    {
        if (app == null)
        {
            app = GetComponent<InteriorPrototype>();
            if (app == null) app = FindAnyObjectByType<InteriorPrototype>();
        }

        if (sunController == null)
        {
            sunController = GetComponent<SunlightController>();
            if (sunController == null) sunController = FindAnyObjectByType<SunlightController>();
        }
    }

    void EnsureSunSubscription()
    {
        if (subscribedToSun || sunController == null) return;
        sunController.OnSunUpdated += HandleSunUpdated;
        subscribedToSun = true;
    }

    void UnsubscribeSun()
    {
        if (!subscribedToSun) return;
        if (sunController != null)
        {
            sunController.OnSunUpdated -= HandleSunUpdated;
        }
        subscribedToSun = false;
    }

    void SyncInitialSunState()
    {
        if (hasSunResult || sunController == null) return;
        lastSunResult = sunController.CurrentSun;
        hasSunResult = true;
        baseSunAmbient = RenderSettings.ambientLight;
    }

    void HandleSunUpdated(SolarMath.SolarResult sun)
    {
        lastSunResult = sun;
        hasSunResult = true;
        baseSunAmbient = RenderSettings.ambientLight;
        ambientBoostActive = false;

        Color lampColor = Mathf.CorrelatedColorTemperatureToRGB(ColorTemperatureKelvin);
        int activeLampCount = CountActiveLamps();
        ApplyDuskAmbientSafeguard(activeLampCount, lampColor);
    }

    int CountActiveLamps()
    {
        if (!MasterLightsOn) return 0;
        IReadOnlyList<InteriorPrototype.Item> items = app != null ? app.GetAllItems() : null;
        if (items == null) return 0;

        int count = 0;
        for (int i = 0; i < items.Count; i++)
        {
            InteriorPrototype.Item it = items[i];
            if (it != null && it.data != null && it.light != null && it.data.enabled)
            {
                count++;
            }
        }
        return count;
    }

    void ApplyDuskAmbientSafeguard(int activeLampCount, Color lampColor)
    {
        if (!hasSunResult) return;

        if (lastSunResult.elevationDeg < DuskElevationThresholdDeg && MasterLightsOn && activeLampCount > 0)
        {
            float duskFactor = Mathf.Clamp01(Mathf.InverseLerp(
                DuskElevationThresholdDeg,
                NightElevationFloorDeg,
                lastSunResult.elevationDeg));
            Color warmFloor = lampColor * (DuskAmbientBounceFloor * duskFactor);
            Color blended = new Color(
                Mathf.Max(baseSunAmbient.r, warmFloor.r),
                Mathf.Max(baseSunAmbient.g, warmFloor.g),
                Mathf.Max(baseSunAmbient.b, warmFloor.b),
                1f);

            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = blended;
            ambientBoostActive = true;
        }
        else if (ambientBoostActive)
        {
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = baseSunAmbient;
            ambientBoostActive = false;
        }
    }

    static void UpdateFixtureEmission(GameObject root, bool active, Color lampColor)
    {
        if (root == null) return;
        Transform fixture = root.transform.Find("Fixture");
        if (fixture == null) return;
        if (!fixture.TryGetComponent<Renderer>(out Renderer rend)) return;

        Material mat = rend.sharedMaterial;
        if (mat == null) return;

        if (active)
        {
            mat.EnableKeyword("_EMISSION");
            mat.SetColor(EmissionColorId, lampColor * FixtureEmissionMultiplier);
        }
        else
        {
            mat.DisableKeyword("_EMISSION");
            mat.SetColor(EmissionColorId, Color.black);
        }
    }

    static Color Hex(byte r, byte g, byte b) => new Color(r / 255f, g / 255f, b / 255f, 1f);
}

```

---

## 7. Assets/Scripts/TowerStacker.cs
```csharp
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Headless 1-40 floor tower stacker using Relative Vertical Shifting:
/// the active floor always remains pinned at Y = 0 while other floors shift by
/// (f - ActiveFloorIndex) * FloorToFloorHeight and the ground anchor sits at GroundElevationY.
/// </summary>
public class TowerStacker : MonoBehaviour
{
    public const int MinFloors = 1;
    public const int MaxFloors = 40;
    public const float MinFloorHeight = 2.6f;
    public const float MaxFloorHeight = 4.5f;
    public const int IgnoreRaycastLayer = 2;

    static readonly Color ShellColor = new Color(0.910f, 0.890f, 0.851f, 1f);       // #E8E3D9
    static readonly Color PlinthColor = new Color(0.812f, 0.784f, 0.729f, 1f);      // #CFC8BA
    static readonly Color GlassColor = new Color(0.58f, 0.70f, 0.80f, 0.32f);
    static readonly Color HighlightColor = new Color(0.831f, 0.478f, 0.290f, 1f);   // #D47A4A

    public event Action<int, int> OnTowerChanged;

    [SerializeField, Range(MinFloors, MaxFloors)] int totalFloors = 1;
    [SerializeField] int activeFloorIndex = 0;
    [SerializeField, Range(MinFloorHeight, MaxFloorHeight)] float floorToFloorHeight = 3.0f;

    public int TotalFloors => totalFloors;
    public int ActiveFloorIndex => activeFloorIndex;
    public float FloorToFloorHeight => floorToFloorHeight;
    public float GroundElevationY => -activeFloorIndex * floorToFloorHeight - 0.2f;

    public int ShellVertexCount =>
        (opaqueShellMesh != null ? opaqueShellMesh.vertexCount : 0) +
        (glassShellMesh != null ? glassShellMesh.vertexCount : 0);

    public int ShellSubMeshCount =>
        (opaqueShellMesh != null ? opaqueShellMesh.subMeshCount : 0) +
        (glassShellMesh != null ? glassShellMesh.subMeshCount : 0);

    public int StackedFloorCount => floorSlots.Count;
    public Transform TowerRoot => towerStackRoot != null ? towerStackRoot.transform : null;

    class FloorSlot
    {
        public GameObject root;
        public MeshFilter opaqueFilter;
        public MeshRenderer opaqueRenderer;
        public GameObject glassObj;
        public MeshFilter glassFilter;
        public MeshRenderer glassRenderer;
        public int floorIndex;
    }

    GameObject towerStackRoot;
    readonly List<FloorSlot> floorSlots = new List<FloorSlot>();

    GameObject overhangObj;
    BoxCollider overhangCollider;
    GameObject roofParapetObj;
    MeshFilter roofParapetFilter;
    MeshRenderer roofParapetRenderer;
    GameObject plinthObj;
    MeshFilter plinthFilter;
    MeshRenderer plinthRenderer;
    GameObject highlightRingObj;
    MeshFilter highlightRingFilter;
    MeshRenderer highlightRingRenderer;

    Mesh opaqueShellMesh;
    Mesh glassShellMesh;
    Mesh roofParapetMesh;
    Mesh plinthMesh;
    Mesh highlightRingMesh;

    Material opaqueShellMaterial;
    Material plinthMaterial;
    Material glassMaterial;
    Material highlightRingMaterial;

    Vector2 footprintCenter = Vector2.zero;
    Vector2 footprintSize = new Vector2(8f, 6f);
    float shellWallHeight = 2.8f;
    InteriorPrototype.CameraMode currentCameraMode = InteriorPrototype.CameraMode.Orbit;

    public void SetTotalFloors(int floors)
    {
        int clamped = Mathf.Clamp(floors, MinFloors, MaxFloors);
        int clampedActive = Mathf.Clamp(activeFloorIndex, 0, clamped - 1);
        if (clamped == totalFloors && clampedActive == activeFloorIndex && towerStackRoot != null)
            return;

        totalFloors = clamped;
        activeFloorIndex = clampedActive;
        RefreshStack();
        OnTowerChanged?.Invoke(totalFloors, activeFloorIndex);
    }

    public void SetActiveFloor(int floorIndex)
    {
        int clamped = Mathf.Clamp(floorIndex, 0, Mathf.Max(0, totalFloors - 1));
        if (clamped == activeFloorIndex && towerStackRoot != null)
            return;

        activeFloorIndex = clamped;
        RefreshStack();
        OnTowerChanged?.Invoke(totalFloors, activeFloorIndex);
    }

    public void SetFloorToFloorHeight(float meters)
    {
        float clamped = Mathf.Clamp(meters, MinFloorHeight, MaxFloorHeight);
        if (Mathf.Approximately(clamped, floorToFloorHeight) && towerStackRoot != null)
            return;

        floorToFloorHeight = clamped;
        RefreshStack();
        OnTowerChanged?.Invoke(totalFloors, activeFloorIndex);
    }

    public void SetTowerConfig(int totalFloors, int activeFloorIndex, float floorToFloorHeight)
    {
        this.totalFloors = Mathf.Clamp(totalFloors, MinFloors, MaxFloors);
        this.activeFloorIndex = Mathf.Clamp(activeFloorIndex, 0, this.totalFloors - 1);
        this.floorToFloorHeight = Mathf.Clamp(floorToFloorHeight, MinFloorHeight, MaxFloorHeight);
        RefreshStack();
        OnTowerChanged?.Invoke(this.totalFloors, this.activeFloorIndex);
    }

    public void RebuildFromActivePlan(FloorPlanEditor.Plan plan, float fallbackW, float fallbackD, float fallbackH)
    {
        EnsureMaterials();

        var opaqueCombines = new List<CombineInstance>();
        var glassCombines = new List<CombineInstance>();

        GameObject tempCube = GameObject.CreatePrimitive(PrimitiveType.Cube);
        Mesh unitCubeMesh = tempCube.GetComponent<MeshFilter>().sharedMesh;

        bool hasBounds = false;
        Vector2 minXZ = new Vector2(float.MaxValue, float.MaxValue);
        Vector2 maxXZ = new Vector2(float.MinValue, float.MinValue);

        void ExpandBounds(Vector3 center, Vector3 size, Quaternion rot)
        {
            Vector3 hx = rot * new Vector3(size.x * 0.5f, 0f, 0f);
            Vector3 hz = rot * new Vector3(0f, 0f, size.z * 0.5f);
            float ex = Mathf.Abs(hx.x) + Mathf.Abs(hz.x);
            float ez = Mathf.Abs(hx.z) + Mathf.Abs(hz.z);
            minXZ.x = Mathf.Min(minXZ.x, center.x - ex);
            maxXZ.x = Mathf.Max(maxXZ.x, center.x + ex);
            minXZ.y = Mathf.Min(minXZ.y, center.z - ez);
            maxXZ.y = Mathf.Max(maxXZ.y, center.z + ez);
            hasBounds = true;
        }

        void AddBox(List<CombineInstance> target, Vector3 pos, Vector3 size, Quaternion rot, bool includeInBounds = true)
        {
            if (size.x < 0.001f || size.y < 0.001f || size.z < 0.001f) return;
            target.Add(new CombineInstance
            {
                mesh = unitCubeMesh,
                transform = Matrix4x4.TRS(pos, rot, size)
            });
            if (includeInBounds) ExpandBounds(pos, size, rot);
        }

        float w = fallbackW > 0.1f ? fallbackW : 8f;
        float d = fallbackD > 0.1f ? fallbackD : 6f;
        float h = fallbackH > 0.1f ? fallbackH : 2.8f;

        bool usePlan = plan != null &&
            ((plan.walls != null && plan.walls.Count > 0) ||
             (plan.floorAreas != null && plan.floorAreas.Count > 0));

        if (!usePlan)
        {
            shellWallHeight = h;
            BuildDefaultRoomShell(w, d, h, AddBox, opaqueCombines, glassCombines);
        }
        else
        {
            float planW = plan.width > 0.1f ? plan.width : w;
            float planD = plan.depth > 0.1f ? plan.depth : d;
            float wallH = plan.height > 0.1f ? plan.height : h;
            float wallT = plan.thickness > 0.01f ? plan.thickness : 0.15f;
            shellWallHeight = wallH;

            var balconyFloorAreaIds = new HashSet<string>();
            if (plan.balconies != null)
            {
                for (int i = 0; i < plan.balconies.Count; i++)
                {
                    var b = plan.balconies[i];
                    if (b != null && !string.IsNullOrEmpty(b.floorAreaId))
                        balconyFloorAreaIds.Add(b.floorAreaId);
                }
            }

            // 1. Floor slabs (skip balcony FloorAreas that will be built with exact balcony orientation)
            if (plan.floorAreas != null && plan.floorAreas.Count > 0)
            {
                for (int i = 0; i < plan.floorAreas.Count; i++)
                {
                    var fa = plan.floorAreas[i];
                    if (fa == null) continue;
                    if (!string.IsNullOrEmpty(fa.id) && balconyFloorAreaIds.Contains(fa.id)) continue;
                    float slabT = fa.slabThickness > 0.01f ? fa.slabThickness : 0.2f;
                    Vector3 slabPos = new Vector3(fa.rect.center.x, fa.elevation - slabT * 0.5f, fa.rect.center.y);
                    Vector3 slabSize = new Vector3(fa.rect.width, slabT, fa.rect.height);
                    AddBox(opaqueCombines, slabPos, slabSize, Quaternion.identity);
                }
            }
            else
            {
                AddBox(opaqueCombines, new Vector3(0f, -0.1f, 0f), new Vector3(planW, 0.2f, planD), Quaternion.identity);
            }

            // 2. Solid wall shells with carved door/window openings + subtle glass panes
            if (plan.walls != null)
            {
                for (int i = 0; i < plan.walls.Count; i++)
                {
                    var wall = plan.walls[i];
                    if (wall == null) continue;
                    Vector2 delta = wall.b - wall.a;
                    float length = delta.magnitude;
                    if (length < 0.05f) continue;

                    Vector2 dir = delta / length;
                    Quaternion wallRot = Quaternion.Euler(0f, -Mathf.Atan2(delta.y, delta.x) * Mathf.Rad2Deg, 0f);

                    var openings = wall.openings != null
                        ? new List<FloorPlanEditor.Opening>(wall.openings)
                        : new List<FloorPlanEditor.Opening>();
                    openings.Sort((a, b) => a.center.CompareTo(b.center));

                    void AddWallSegment(float start, float end, float bottom, float top)
                    {
                        float segLen = end - start;
                        float segH = top - bottom;
                        if (segLen < 0.005f || segH < 0.005f) return;
                        Vector2 mid = wall.a + dir * ((start + end) * 0.5f);
                        AddBox(opaqueCombines, new Vector3(mid.x, (bottom + top) * 0.5f, mid.y), new Vector3(segLen, segH, wallT), wallRot);
                    }

                    float cursor = 0f;
                    for (int oi = 0; oi < openings.Count; oi++)
                    {
                        var o = openings[oi];
                        if (o == null) continue;
                        float left = Mathf.Clamp(o.center - o.width * 0.5f, cursor, length);
                        float right = Mathf.Clamp(o.center + o.width * 0.5f, left, length);
                        float sill = Mathf.Clamp(o.sill, 0f, wallH);
                        float top = Mathf.Clamp(o.sill + o.height, sill, wallH);

                        AddWallSegment(cursor, left, 0f, wallH);
                        AddWallSegment(left, right, 0f, sill);
                        AddWallSegment(left, right, top, wallH);

                        // Subtle window/balcony glass pane inside opening
                        float openW = right - left;
                        float openH = top - sill;
                        if (openW > 0.05f && openH > 0.05f)
                        {
                            Vector2 mid = wall.a + dir * ((left + right) * 0.5f);
                            AddBox(glassCombines, new Vector3(mid.x, (sill + top) * 0.5f, mid.y), new Vector3(openW, openH, 0.025f), wallRot, includeInBounds: false);
                        }

                        cursor = right;
                    }
                    AddWallSegment(cursor, length, 0f, wallH);
                }
            }

            // 3. Balconies & simplified railing massing (handrail + parapet slab)
            if (plan.balconies != null && plan.walls != null)
            {
                for (int i = 0; i < plan.balconies.Count; i++)
                {
                    var b = plan.balconies[i];
                    if (b == null || string.IsNullOrEmpty(b.hostWallId)) continue;
                    var host = plan.walls.Find(wl => wl != null && wl.id == b.hostWallId);
                    if (host == null) continue;

                    Vector2 hostDelta = host.b - host.a;
                    if (hostDelta.sqrMagnitude < 0.0001f) continue;

                    Vector2 wallDir = hostDelta.normalized;
                    Vector2 wallNormal = new Vector2(-wallDir.y, wallDir.x) * (b.outwardSign >= 0 ? 1f : -1f);
                    Vector2 attachPt = host.a + wallDir * b.offsetAlongWall;
                    Vector2 balconyCenter = attachPt + wallDir * (b.width * 0.5f) + wallNormal * (b.depth * 0.5f);

                    Vector3 worldForward = new Vector3(wallNormal.x, 0f, wallNormal.y);
                    Quaternion balcRot = Quaternion.LookRotation(worldForward, Vector3.up);
                    Vector3 balcOrigin = new Vector3(balconyCenter.x, b.elevation, balconyCenter.y);

                    float slabT = b.slabThickness > 0.01f ? b.slabThickness : 0.2f;
                    AddBox(opaqueCombines,
                        balcOrigin + balcRot * new Vector3(0f, -slabT * 0.5f, 0f),
                        new Vector3(b.width, slabT, b.depth),
                        balcRot);

                    if (b.railing != null)
                    {
                        float rh = b.railing.height > 0.1f ? b.railing.height : 1.05f;
                        float hw = b.width * 0.5f;
                        float hd = b.depth * 0.5f;
                        bool isGlass = string.Equals(b.railing.style, "Glass", StringComparison.OrdinalIgnoreCase);

                        void AddSimplifiedRailingEdge(Vector3 localCenter, float edgeLen, bool alongLocalX)
                        {
                            if (edgeLen < 0.05f) return;
                            float railH = 0.05f;
                            float railThick = 0.06f;
                            float parapetH = Mathf.Max(0.05f, rh - railH);
                            float parapetThick = isGlass ? 0.025f : 0.06f;

                            Vector3 railSize = alongLocalX ? new Vector3(edgeLen, railH, railThick) : new Vector3(railThick, railH, edgeLen);
                            Vector3 railPos = balcOrigin + balcRot * (localCenter + new Vector3(0f, rh - railH * 0.5f, 0f));
                            AddBox(opaqueCombines, railPos, railSize, balcRot, includeInBounds: false);

                            Vector3 parapetSize = alongLocalX ? new Vector3(edgeLen, parapetH, parapetThick) : new Vector3(parapetThick, parapetH, edgeLen);
                            Vector3 parapetPos = balcOrigin + balcRot * (localCenter + new Vector3(0f, parapetH * 0.5f, 0f));
                            AddBox(isGlass ? glassCombines : opaqueCombines, parapetPos, parapetSize, balcRot, includeInBounds: false);
                        }

                        if (b.railing.hasLeft) AddSimplifiedRailingEdge(new Vector3(-hw, 0f, 0f), b.depth, alongLocalX: false);
                        if (b.railing.hasFront) AddSimplifiedRailingEdge(new Vector3(0f, 0f, hd), b.width, alongLocalX: true);
                        if (b.railing.hasRight) AddSimplifiedRailingEdge(new Vector3(hw, 0f, 0f), b.depth, alongLocalX: false);
                    }
                }
            }
        }

        if (hasBounds)
        {
            footprintCenter = (minXZ + maxXZ) * 0.5f;
            footprintSize = new Vector2(Mathf.Max(1f, maxXZ.x - minXZ.x), Mathf.Max(1f, maxXZ.y - minXZ.y));
        }
        else
        {
            footprintCenter = Vector2.zero;
            footprintSize = new Vector2(w, d);
        }

        ReplaceMesh(ref opaqueShellMesh, CombineBoxes("TowerFloorShell_Opaque", opaqueCombines));
        ReplaceMesh(ref glassShellMesh, glassCombines.Count > 0 ? CombineBoxes("TowerFloorShell_Glass", glassCombines) : null);
        ReplaceMesh(ref roofParapetMesh, BuildRoofParapetMesh(unitCubeMesh, footprintCenter, footprintSize));
        ReplaceMesh(ref plinthMesh, BuildPlinthMesh(unitCubeMesh, footprintCenter, footprintSize));
        ReplaceMesh(ref highlightRingMesh, BuildHighlightRingMesh(unitCubeMesh, footprintCenter, footprintSize));

        DestroyImmediate(tempCube);

        RefreshStack();
    }

    public void ApplyVisibilityForMode(InteriorPrototype.CameraMode mode)
    {
        currentCameraMode = mode;

        bool isInteriorEditMode =
            mode == InteriorPrototype.CameraMode.Orbit ||
            mode == InteriorPrototype.CameraMode.TopDown;
        bool isOverview = mode == InteriorPrototype.CameraMode.TowerOverview;

        for (int i = 0; i < floorSlots.Count; i++)
        {
            var slot = floorSlots[i];
            if (slot == null || slot.opaqueRenderer == null) continue;

            bool isAboveActive = slot.floorIndex > activeFloorIndex;
            if (isInteriorEditMode && isAboveActive)
            {
                slot.opaqueRenderer.enabled = true;
                slot.opaqueRenderer.shadowCastingMode = ShadowCastingMode.ShadowsOnly;
                if (slot.glassRenderer != null) slot.glassRenderer.enabled = false;
            }
            else
            {
                slot.opaqueRenderer.enabled = true;
                slot.opaqueRenderer.shadowCastingMode = ShadowCastingMode.On;
                if (slot.glassRenderer != null)
                {
                    slot.glassRenderer.enabled = glassShellMesh != null;
                    slot.glassRenderer.shadowCastingMode = ShadowCastingMode.Off;
                }
            }
        }

        if (plinthRenderer != null)
        {
            plinthRenderer.enabled = true;
            plinthRenderer.shadowCastingMode = ShadowCastingMode.On;
        }

        if (roofParapetRenderer != null)
        {
            if (isInteriorEditMode)
            {
                roofParapetRenderer.enabled = totalFloors > 1 || activeFloorIndex < totalFloors - 1;
                roofParapetRenderer.shadowCastingMode = ShadowCastingMode.ShadowsOnly;
            }
            else
            {
                roofParapetRenderer.enabled = true;
                roofParapetRenderer.shadowCastingMode = ShadowCastingMode.On;
            }
        }

        if (highlightRingRenderer != null)
        {
            highlightRingRenderer.enabled = isOverview;
            highlightRingRenderer.shadowCastingMode = ShadowCastingMode.Off;
        }
    }

    void BuildDefaultRoomShell(
        float w,
        float d,
        float h,
        Action<List<CombineInstance>, Vector3, Vector3, Quaternion, bool> addBox,
        List<CombineInstance> opaque,
        List<CombineInstance> glass)
    {
        const float t = 0.15f;
        float hw = w * 0.5f;
        float hd = d * 0.5f;

        // Floor slab
        addBox(opaque, new Vector3(0f, -0.1f, 0f), new Vector3(w, 0.2f, d), Quaternion.identity, true);

        // Left & right walls
        addBox(opaque, new Vector3(-hw, h * 0.5f, 0f), new Vector3(t, h, d), Quaternion.identity, true);
        addBox(opaque, new Vector3(hw, h * 0.5f, 0f), new Vector3(t, h, d), Quaternion.identity, true);

        // Back wall (-Z) with centered 1.0m x 2.1m door opening
        float doorW = Mathf.Min(1.0f, w * 0.5f);
        float doorH = Mathf.Min(2.1f, h);
        float backSideW = (w - doorW) * 0.5f;
        if (backSideW > 0.01f)
        {
            addBox(opaque, new Vector3(-hw + backSideW * 0.5f, h * 0.5f, -hd), new Vector3(backSideW, h, t), Quaternion.identity, true);
            addBox(opaque, new Vector3(hw - backSideW * 0.5f, h * 0.5f, -hd), new Vector3(backSideW, h, t), Quaternion.identity, true);
        }
        if (h - doorH > 0.01f)
        {
            addBox(opaque, new Vector3(0f, (doorH + h) * 0.5f, -hd), new Vector3(doorW, h - doorH, t), Quaternion.identity, true);
        }

        // Front wall (+Z) with centered 2.0m x 1.2m window (sill 1.0m)
        float winW = Mathf.Min(2.0f, w * 0.6f);
        float sillH = Mathf.Min(1.0f, h * 0.4f);
        float winTop = Mathf.Min(sillH + 1.2f, h);
        float frontSideW = (w - winW) * 0.5f;
        if (frontSideW > 0.01f)
        {
            addBox(opaque, new Vector3(-hw + frontSideW * 0.5f, h * 0.5f, hd), new Vector3(frontSideW, h, t), Quaternion.identity, true);
            addBox(opaque, new Vector3(hw - frontSideW * 0.5f, h * 0.5f, hd), new Vector3(frontSideW, h, t), Quaternion.identity, true);
        }
        if (sillH > 0.01f)
        {
            addBox(opaque, new Vector3(0f, sillH * 0.5f, hd), new Vector3(winW, sillH, t), Quaternion.identity, true);
        }
        if (h - winTop > 0.01f)
        {
            addBox(opaque, new Vector3(0f, (winTop + h) * 0.5f, hd), new Vector3(winW, h - winTop, t), Quaternion.identity, true);
        }
        if (winTop - sillH > 0.05f)
        {
            addBox(glass, new Vector3(0f, (sillH + winTop) * 0.5f, hd), new Vector3(winW, winTop - sillH, 0.025f), Quaternion.identity, false);
        }
    }

    void RefreshStack()
    {
        EnsureMaterials();
        if (opaqueShellMesh == null)
        {
            RebuildFromActivePlan(null, footprintSize.x, footprintSize.y, shellWallHeight);
            return;
        }

        EnsureRootAndAccessories();

        int neededSlots = Mathf.Max(0, totalFloors - 1);

        while (floorSlots.Count < neededSlots)
        {
            floorSlots.Add(CreateFloorSlot());
        }
        while (floorSlots.Count > neededSlots)
        {
            int last = floorSlots.Count - 1;
            var slot = floorSlots[last];
            floorSlots.RemoveAt(last);
            if (slot != null && slot.root != null)
            {
                slot.root.SetActive(false);
                slot.root.transform.SetParent(null, false);
                SafeDestroy(slot.root);
            }
        }

        int slotIdx = 0;
        for (int f = 0; f < totalFloors; f++)
        {
            if (f == activeFloorIndex) continue;

            var slot = floorSlots[slotIdx++];
            slot.floorIndex = f;
            slot.root.name = "Floor_" + (f + 1);
            slot.root.transform.localPosition = new Vector3(0f, (f - activeFloorIndex) * floorToFloorHeight, 0f);
            slot.root.transform.localRotation = Quaternion.identity;

            if (slot.opaqueFilter != null) slot.opaqueFilter.sharedMesh = opaqueShellMesh;
            if (slot.opaqueRenderer != null) slot.opaqueRenderer.sharedMaterial = opaqueShellMaterial;

            if (glassShellMesh != null)
            {
                if (slot.glassObj == null)
                {
                    slot.glassObj = new GameObject("Glass");
                    slot.glassObj.transform.SetParent(slot.root.transform, false);
                    slot.glassFilter = slot.glassObj.AddComponent<MeshFilter>();
                    slot.glassRenderer = slot.glassObj.AddComponent<MeshRenderer>();
                    slot.glassRenderer.sharedMaterial = glassMaterial;
                    slot.glassRenderer.shadowCastingMode = ShadowCastingMode.Off;
                    slot.glassRenderer.receiveShadows = false;
                }
                slot.glassFilter.sharedMesh = glassShellMesh;
                slot.glassRenderer.sharedMaterial = glassMaterial;
            }
            else if (slot.glassObj != null)
            {
                slot.glassRenderer.enabled = false;
            }
        }

        // Single lightweight BoxCollider on Layer 2 (Ignore Raycast) ONLY for upper overhang above active floor
        bool hasUpperFloor = activeFloorIndex < totalFloors - 1;
        if (overhangObj != null)
        {
            overhangObj.SetActive(hasUpperFloor);
            if (hasUpperFloor && overhangCollider != null)
            {
                overhangObj.layer = IgnoreRaycastLayer;
                overhangObj.transform.localPosition = Vector3.zero;
                overhangCollider.center = new Vector3(footprintCenter.x, floorToFloorHeight - 0.1f, footprintCenter.y);
                overhangCollider.size = new Vector3(footprintSize.x, 0.2f, footprintSize.y);
            }
        }

        // Roof Parapet above top floor (TotalFloors - 1)
        if (roofParapetObj != null)
        {
            float topFloorBaseY = (totalFloors - 1 - activeFloorIndex) * floorToFloorHeight;
            roofParapetObj.transform.localPosition = new Vector3(0f, topFloorBaseY + shellWallHeight, 0f);
            if (roofParapetFilter != null) roofParapetFilter.sharedMesh = roofParapetMesh;
            if (roofParapetRenderer != null) roofParapetRenderer.sharedMaterial = opaqueShellMaterial;
        }

        // Ground Lobby Plinth below floor 0 touching GroundElevationY
        if (plinthObj != null)
        {
            plinthObj.transform.localPosition = new Vector3(0f, GroundElevationY, 0f);
            if (plinthFilter != null) plinthFilter.sharedMesh = plinthMesh;
            if (plinthRenderer != null) plinthRenderer.sharedMaterial = plinthMaterial;
        }

        // Active Floor Highlight Ring hugging Y = 0
        if (highlightRingObj != null)
        {
            highlightRingObj.transform.localPosition = Vector3.zero;
            if (highlightRingFilter != null) highlightRingFilter.sharedMesh = highlightRingMesh;
            if (highlightRingRenderer != null) highlightRingRenderer.sharedMaterial = highlightRingMaterial;
        }

        ApplyVisibilityForMode(currentCameraMode);
    }

    FloorSlot CreateFloorSlot()
    {
        var root = new GameObject("Floor_Slot");
        root.transform.SetParent(towerStackRoot.transform, false);
        var mf = root.AddComponent<MeshFilter>();
        mf.sharedMesh = opaqueShellMesh;
        var mr = root.AddComponent<MeshRenderer>();
        mr.sharedMaterial = opaqueShellMaterial;
        mr.receiveShadows = true;

        return new FloorSlot
        {
            root = root,
            opaqueFilter = mf,
            opaqueRenderer = mr,
            floorIndex = -1
        };
    }

    void EnsureRootAndAccessories()
    {
        if (towerStackRoot == null)
        {
            towerStackRoot = new GameObject("TowerStackRoot");
            towerStackRoot.transform.SetParent(transform, false);
            towerStackRoot.transform.localPosition = Vector3.zero;
            towerStackRoot.transform.localRotation = Quaternion.identity;
        }

        if (overhangObj == null)
        {
            overhangObj = new GameObject("UpperFloorOverhang");
            overhangObj.layer = IgnoreRaycastLayer;
            overhangObj.transform.SetParent(towerStackRoot.transform, false);
            overhangCollider = overhangObj.AddComponent<BoxCollider>();
        }

        if (roofParapetObj == null)
        {
            roofParapetObj = new GameObject("RoofParapet");
            roofParapetObj.transform.SetParent(towerStackRoot.transform, false);
            roofParapetFilter = roofParapetObj.AddComponent<MeshFilter>();
            roofParapetRenderer = roofParapetObj.AddComponent<MeshRenderer>();
            roofParapetRenderer.sharedMaterial = opaqueShellMaterial;
            roofParapetRenderer.receiveShadows = true;
        }

        if (plinthObj == null)
        {
            plinthObj = new GameObject("GroundLobbyPlinth");
            plinthObj.transform.SetParent(towerStackRoot.transform, false);
            plinthFilter = plinthObj.AddComponent<MeshFilter>();
            plinthRenderer = plinthObj.AddComponent<MeshRenderer>();
            plinthRenderer.sharedMaterial = plinthMaterial;
            plinthRenderer.receiveShadows = true;
        }

        if (highlightRingObj == null)
        {
            highlightRingObj = new GameObject("ActiveFloorHighlightRing");
            highlightRingObj.transform.SetParent(towerStackRoot.transform, false);
            highlightRingFilter = highlightRingObj.AddComponent<MeshFilter>();
            highlightRingRenderer = highlightRingObj.AddComponent<MeshRenderer>();
            highlightRingRenderer.sharedMaterial = highlightRingMaterial;
            highlightRingRenderer.shadowCastingMode = ShadowCastingMode.Off;
            highlightRingRenderer.receiveShadows = false;
            highlightRingRenderer.enabled = false;
        }
    }

    void EnsureMaterials()
    {
        if (opaqueShellMaterial == null)
        {
            Shader lit = FindLitShader();
            opaqueShellMaterial = new Material(lit) { name = "TowerShell_Opaque", enableInstancing = true };
            SetColor(opaqueShellMaterial, ShellColor);
            if (opaqueShellMaterial.HasProperty("_Smoothness")) opaqueShellMaterial.SetFloat("_Smoothness", 0.15f);
            if (opaqueShellMaterial.HasProperty("_Metallic")) opaqueShellMaterial.SetFloat("_Metallic", 0f);
        }

        if (plinthMaterial == null)
        {
            Shader lit = FindLitShader();
            plinthMaterial = new Material(lit) { name = "TowerPlinth_Opaque", enableInstancing = true };
            SetColor(plinthMaterial, PlinthColor);
            if (plinthMaterial.HasProperty("_Smoothness")) plinthMaterial.SetFloat("_Smoothness", 0.12f);
            if (plinthMaterial.HasProperty("_Metallic")) plinthMaterial.SetFloat("_Metallic", 0f);
        }

        if (glassMaterial == null)
        {
            Shader lit = FindLitShader();
            glassMaterial = new Material(lit) { name = "TowerShell_Glass", enableInstancing = true };
            SetColor(glassMaterial, GlassColor);
            if (glassMaterial.HasProperty("_Surface")) glassMaterial.SetFloat("_Surface", 1f);
            if (glassMaterial.HasProperty("_Blend")) glassMaterial.SetFloat("_Blend", 0f);
            if (glassMaterial.HasProperty("_SrcBlend")) glassMaterial.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            if (glassMaterial.HasProperty("_DstBlend")) glassMaterial.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
            if (glassMaterial.HasProperty("_ZWrite")) glassMaterial.SetFloat("_ZWrite", 0f);
            if (glassMaterial.HasProperty("_Smoothness")) glassMaterial.SetFloat("_Smoothness", 0.85f);
            glassMaterial.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            glassMaterial.renderQueue = (int)RenderQueue.Transparent;
        }

        if (highlightRingMaterial == null)
        {
            Shader unlit = Shader.Find("Universal Render Pipeline/Unlit");
            if (unlit == null) unlit = Shader.Find("Unlit/Color");
            if (unlit == null) unlit = FindLitShader();
            highlightRingMaterial = new Material(unlit) { name = "TowerActiveFloor_Highlight", enableInstancing = true };
            SetColor(highlightRingMaterial, HighlightColor);
        }
    }

    static Shader FindLitShader()
    {
        Shader s = Shader.Find("Universal Render Pipeline/Lit");
        if (s == null) s = Shader.Find("Standard");
        if (s == null) s = Shader.Find("Diffuse");
        return s;
    }

    static void SetColor(Material mat, Color color)
    {
        if (mat == null) return;
        mat.color = color;
        if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", color);
    }

    static Mesh CombineBoxes(string meshName, List<CombineInstance> combines)
    {
        var mesh = new Mesh { name = meshName };
        if (combines == null || combines.Count == 0) return mesh;

        int estimatedVerts = combines.Count * 24;
        if (estimatedVerts > 65000) mesh.indexFormat = IndexFormat.UInt32;

        mesh.CombineMeshes(combines.ToArray(), true, true);
        mesh.RecalculateBounds();
        return mesh;
    }

    static Mesh BuildRoofParapetMesh(Mesh unitCube, Vector2 center, Vector2 size)
    {
        const float slabH = 0.2f;
        const float parapetH = 1.0f;
        const float parapetT = 0.2f;

        float w = size.x + 0.16f;
        float d = size.y + 0.16f;
        float hw = w * 0.5f;
        float hd = d * 0.5f;
        float parapetY = slabH + parapetH * 0.5f;

        var combines = new List<CombineInstance>(5)
        {
            // Roof cap slab
            new CombineInstance
            {
                mesh = unitCube,
                transform = Matrix4x4.TRS(new Vector3(center.x, slabH * 0.5f, center.y), Quaternion.identity, new Vector3(w, slabH, d))
            },
            // North (+Z) parapet wall
            new CombineInstance
            {
                mesh = unitCube,
                transform = Matrix4x4.TRS(new Vector3(center.x, parapetY, center.y + hd - parapetT * 0.5f), Quaternion.identity, new Vector3(w, parapetH, parapetT))
            },
            // South (-Z) parapet wall
            new CombineInstance
            {
                mesh = unitCube,
                transform = Matrix4x4.TRS(new Vector3(center.x, parapetY, center.y - hd + parapetT * 0.5f), Quaternion.identity, new Vector3(w, parapetH, parapetT))
            },
            // East (+X) parapet wall
            new CombineInstance
            {
                mesh = unitCube,
                transform = Matrix4x4.TRS(new Vector3(center.x + hw - parapetT * 0.5f, parapetY, center.y), Quaternion.identity, new Vector3(parapetT, parapetH, Mathf.Max(0.1f, d - parapetT * 2f)))
            },
            // West (-X) parapet wall
            new CombineInstance
            {
                mesh = unitCube,
                transform = Matrix4x4.TRS(new Vector3(center.x - hw + parapetT * 0.5f, parapetY, center.y), Quaternion.identity, new Vector3(parapetT, parapetH, Mathf.Max(0.1f, d - parapetT * 2f)))
            }
        };

        return CombineBoxes("TowerRoofParapet", combines);
    }

    static Mesh BuildPlinthMesh(Mesh unitCube, Vector2 center, Vector2 size)
    {
        // 0.6m podium base below floor 0 touching GroundElevationY (top sits 0.04m above ground plane to avoid Z-fighting)
        const float plinthH = 0.6f;
        const float margin = 0.8f;
        var combines = new List<CombineInstance>(1)
        {
            new CombineInstance
            {
                mesh = unitCube,
                transform = Matrix4x4.TRS(
                    new Vector3(center.x, 0.04f - plinthH * 0.5f, center.y),
                    Quaternion.identity,
                    new Vector3(size.x + margin, plinthH, size.y + margin))
            }
        };
        return CombineBoxes("TowerGroundPlinth", combines);
    }

    static Mesh BuildHighlightRingMesh(Mesh unitCube, Vector2 center, Vector2 size)
    {
        const float ringH = 0.14f;
        const float ringT = 0.09f;
        const float offset = 0.10f;

        float w = size.x + offset * 2f;
        float d = size.y + offset * 2f;
        float hw = w * 0.5f;
        float hd = d * 0.5f;

        var combines = new List<CombineInstance>(4)
        {
            new CombineInstance
            {
                mesh = unitCube,
                transform = Matrix4x4.TRS(new Vector3(center.x, 0f, center.y + hd), Quaternion.identity, new Vector3(w + ringT, ringH, ringT))
            },
            new CombineInstance
            {
                mesh = unitCube,
                transform = Matrix4x4.TRS(new Vector3(center.x, 0f, center.y - hd), Quaternion.identity, new Vector3(w + ringT, ringH, ringT))
            },
            new CombineInstance
            {
                mesh = unitCube,
                transform = Matrix4x4.TRS(new Vector3(center.x + hw, 0f, center.y), Quaternion.identity, new Vector3(ringT, ringH, d + ringT))
            },
            new CombineInstance
            {
                mesh = unitCube,
                transform = Matrix4x4.TRS(new Vector3(center.x - hw, 0f, center.y), Quaternion.identity, new Vector3(ringT, ringH, d + ringT))
            }
        };

        return CombineBoxes("TowerActiveFloorHighlight", combines);
    }

    static void ReplaceMesh(ref Mesh target, Mesh next)
    {
        if (target != null) SafeDestroy(target);
        target = next;
    }

    static void SafeDestroy(UnityEngine.Object obj)
    {
        if (obj == null) return;
        if (Application.isPlaying) Destroy(obj);
        else DestroyImmediate(obj);
    }

    void OnDestroy()
    {
        if (towerStackRoot != null) SafeDestroy(towerStackRoot);
        floorSlots.Clear();

        ReplaceMesh(ref opaqueShellMesh, null);
        ReplaceMesh(ref glassShellMesh, null);
        ReplaceMesh(ref roofParapetMesh, null);
        ReplaceMesh(ref plinthMesh, null);
        ReplaceMesh(ref highlightRingMesh, null);

        if (opaqueShellMaterial != null) SafeDestroy(opaqueShellMaterial);
        if (plinthMaterial != null) SafeDestroy(plinthMaterial);
        if (glassMaterial != null) SafeDestroy(glassMaterial);
        if (highlightRingMaterial != null) SafeDestroy(highlightRingMaterial);
    }
}

```

---

## 8. Assets/Scripts/SocietyLayoutController.cs
```csharp
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Headless MonoBehaviour managing the society ground anchor (tracked to TowerStacker.GroundElevationY),
/// architectural ground plane, landscaped park pads with low-poly trees, and neighboring tower/clubhouse
/// massing blocks with Layer 2 (Ignore Raycast) BoxColliders for SunlightAuditUtility.
/// </summary>
public class SocietyLayoutController : MonoBehaviour
{
    [Serializable]
    public class SocietyBuildingData
    {
        public string id = Guid.NewGuid().ToString("N");
        public string label = "Tower B";
        public string kind = "Tower";        // "Tower", "Clubhouse", "Park"
        public Vector2 offsetXZ;             // Meters from origin on ground plane
        public float width = 20f;
        public float depth = 16f;
        public int floors = 25;
        public float floorHeight = 3.0f;
        public float rotationY = 0f;
        public Color color = new Color(0.86f, 0.83f, 0.78f);
        public bool isPresetBuilding = false;
    }

    public static readonly string[] PresetNames = { "ClearPlot", "HighRiseSociety", "DenseUrban" };

    const int ObstructionLayer = 2; // Unity built-in "Ignore Raycast" layer
    const float DefaultGroundElevationY = -0.2f;
    const float GroundPlaneSize = 600f;
    const float GroundPlaneThickness = 0.1f;
    const float PlotPadWidth = 26f;
    const float PlotPadDepth = 22f;
    const float PlotPadHeight = 0.06f;
    const float ParkPadHeight = 0.08f;
    const int MinBuildingFloors = 1;
    const int MaxBuildingFloors = 60;

    static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
    static readonly int SmoothnessId = Shader.PropertyToID("_Smoothness");
    static readonly int MetallicId = Shader.PropertyToID("_Metallic");

    static readonly Color GroundColor = Hex(0xE2, 0xDF, 0xD7);
    static readonly Color PlotPadColor = Hex(0xD4, 0xCF, 0xC4);
    static readonly Color ParkLawnColor = Hex(0x9B, 0xB5, 0x8E);
    static readonly Color TrunkColor = Hex(0x7B, 0x66, 0x52);
    static readonly Color CrownColorA = Hex(0x7A, 0x99, 0x6C);
    static readonly Color CrownColorB = Hex(0x6D, 0x8C, 0x61);
    static readonly Color FloorBandColor = Hex(0xB8, 0xB1, 0xA4);

    public event Action OnSocietyChanged;

    public string ActivePreset { get; private set; } = "ClearPlot";
    public Transform GroundAnchor
    {
        get
        {
            EnsureGroundRoot();
            return societyGroundRoot;
        }
    }

    Transform societyGroundRoot;
    Transform buildingsRoot;
    TowerStacker towerStacker;
    bool subscribedToTower;
    bool manualPresetVisible = true;

    public bool ManualPresetVisible => manualPresetVisible;

    readonly List<SocietyBuildingData> buildings = new List<SocietyBuildingData>();
    readonly Dictionary<string, GameObject> buildingObjects = new Dictionary<string, GameObject>();
    readonly Dictionary<string, Mesh> buildingBandMeshes = new Dictionary<string, Mesh>();
    readonly Dictionary<long, Material> materialCache = new Dictionary<long, Material>();

    void Awake()
    {
        EnsureGroundRoot();
        ResolveTowerStacker();
        SyncGroundElevation(towerStacker != null ? towerStacker.GroundElevationY : DefaultGroundElevationY);
    }

    void OnEnable()
    {
        EnsureGroundRoot();
        ResolveTowerStacker();
        EnsureTowerSubscription();
        if (towerStacker != null)
        {
            SyncGroundElevation(towerStacker.GroundElevationY);
        }
    }

    void Start()
    {
        EnsureGroundRoot();
        ResolveTowerStacker();
        EnsureTowerSubscription();
        SyncGroundElevation(towerStacker != null ? towerStacker.GroundElevationY : DefaultGroundElevationY);
    }

    void OnDisable()
    {
        UnsubscribeTower();
    }

    void OnDestroy()
    {
        UnsubscribeTower();
        DestroyAllBuildingVisuals();

        foreach (var kv in materialCache)
        {
            SafeDestroy(kv.Value);
        }
        materialCache.Clear();

        if (societyGroundRoot != null)
        {
            SafeDestroy(societyGroundRoot.gameObject);
            societyGroundRoot = null;
            buildingsRoot = null;
        }
    }

    public void SyncGroundElevation(float groundY)
    {
        if (!float.IsFinite(groundY)) return;
        EnsureGroundRoot();
        Vector3 pos = societyGroundRoot.localPosition;
        if (Mathf.Approximately(pos.y, groundY)) return;
        societyGroundRoot.localPosition = new Vector3(0f, groundY, 0f);
        Physics.SyncTransforms();
    }

    public void ApplySocietyPreset(string presetName)
    {
        EnsureGroundRoot();
        string canonical = NormalizePresetName(presetName);

        ClearBuildingsInternal();
        ActivePreset = canonical;

        if (canonical == "HighRiseSociety")
        {
            AddBuildingInternal(new SocietyBuildingData
            {
                id = "preset-hrs-park",
                label = "Central Park",
                kind = "Park",
                offsetXZ = new Vector2(0f, 26f),
                width = 36f,
                depth = 28f,
                floors = 0,
                floorHeight = 3.0f,
                rotationY = 0f,
                color = ParkLawnColor,
                isPresetBuilding = true
            });
            AddBuildingInternal(new SocietyBuildingData
            {
                id = "preset-hrs-tower-b",
                label = "Tower B (East)",
                kind = "Tower",
                offsetXZ = new Vector2(28f, 6f),
                width = 20f,
                depth = 16f,
                floors = 30,
                floorHeight = 3.0f,
                rotationY = 0f,
                color = new Color(0.86f, 0.83f, 0.78f),
                isPresetBuilding = true
            });
            AddBuildingInternal(new SocietyBuildingData
            {
                id = "preset-hrs-tower-c",
                label = "Tower C (West)",
                kind = "Tower",
                offsetXZ = new Vector2(-30f, 10f),
                width = 20f,
                depth = 16f,
                floors = 35,
                floorHeight = 3.0f,
                rotationY = 0f,
                color = new Color(0.84f, 0.80f, 0.75f),
                isPresetBuilding = true
            });
            AddBuildingInternal(new SocietyBuildingData
            {
                id = "preset-hrs-tower-d",
                label = "Tower D (South-East)",
                kind = "Tower",
                offsetXZ = new Vector2(24f, -26f),
                width = 18f,
                depth = 16f,
                floors = 22,
                floorHeight = 3.0f,
                rotationY = 0f,
                color = new Color(0.87f, 0.84f, 0.79f),
                isPresetBuilding = true
            });
            AddBuildingInternal(new SocietyBuildingData
            {
                id = "preset-hrs-clubhouse",
                label = "Clubhouse",
                kind = "Clubhouse",
                offsetXZ = new Vector2(-18f, 34f),
                width = 16f,
                depth = 12f,
                floors = 3,
                floorHeight = 3.2f,
                rotationY = 0f,
                color = new Color(0.82f, 0.77f, 0.71f),
                isPresetBuilding = true
            });
        }
        else if (canonical == "DenseUrban")
        {
            AddBuildingInternal(new SocietyBuildingData
            {
                id = "preset-du-east",
                label = "East Block (28F)",
                kind = "Tower",
                offsetXZ = new Vector2(16f, 4f),
                width = 16f,
                depth = 18f,
                floors = 28,
                floorHeight = 3.0f,
                rotationY = 0f,
                color = new Color(0.84f, 0.81f, 0.76f),
                isPresetBuilding = true
            });
            AddBuildingInternal(new SocietyBuildingData
            {
                id = "preset-du-west",
                label = "West Block (32F)",
                kind = "Tower",
                offsetXZ = new Vector2(-16f, 4f),
                width = 16f,
                depth = 18f,
                floors = 32,
                floorHeight = 3.0f,
                rotationY = 0f,
                color = new Color(0.82f, 0.79f, 0.74f),
                isPresetBuilding = true
            });
            AddBuildingInternal(new SocietyBuildingData
            {
                id = "preset-du-south",
                label = "South Block (24F)",
                kind = "Tower",
                offsetXZ = new Vector2(0f, -17f),
                width = 20f,
                depth = 14f,
                floors = 24,
                floorHeight = 3.0f,
                rotationY = 0f,
                color = new Color(0.86f, 0.83f, 0.78f),
                isPresetBuilding = true
            });
            AddBuildingInternal(new SocietyBuildingData
            {
                id = "preset-du-ne",
                label = "North-East Block (20F)",
                kind = "Tower",
                offsetXZ = new Vector2(15f, 20f),
                width = 16f,
                depth = 16f,
                floors = 20,
                floorHeight = 3.0f,
                rotationY = 0f,
                color = new Color(0.85f, 0.82f, 0.77f),
                isPresetBuilding = true
            });
        }

        Physics.SyncTransforms();
        OnSocietyChanged?.Invoke();
    }

    public string CycleSocietyPreset()
    {
        int currentIndex = -1;
        for (int i = 0; i < PresetNames.Length; i++)
        {
            if (string.Equals(PresetNames[i], ActivePreset, StringComparison.OrdinalIgnoreCase))
            {
                currentIndex = i;
                break;
            }
        }

        int nextIndex = (currentIndex + 1) % PresetNames.Length;
        ApplySocietyPreset(PresetNames[nextIndex]);
        return ActivePreset;
    }

    public SocietyBuildingData AddBuilding(SocietyBuildingData data)
    {
        if (data == null) return null;
        EnsureGroundRoot();

        SocietyBuildingData stored = AddBuildingInternal(data);
        ActivePreset = "Custom";
        Physics.SyncTransforms();
        OnSocietyChanged?.Invoke();
        return CloneBuilding(stored);
    }

    public bool UpdateBuildingFloors(string id, int newFloors)
    {
        if (string.IsNullOrEmpty(id)) return false;

        int idx = FindBuildingIndex(id);
        if (idx < 0) return false;

        SocietyBuildingData entry = buildings[idx];
        if (IsParkKind(entry.kind)) return false;

        int clamped = Mathf.Clamp(newFloors, MinBuildingFloors, MaxBuildingFloors);
        entry.floors = clamped;

        DestroyBuildingVisual(entry.id);
        BuildBuildingVisual(entry);

        ActivePreset = "Custom";
        Physics.SyncTransforms();
        OnSocietyChanged?.Invoke();
        return true;
    }

    public bool RemoveBuilding(string id)
    {
        if (string.IsNullOrEmpty(id)) return false;

        int idx = FindBuildingIndex(id);
        if (idx < 0) return false;

        string removedId = buildings[idx].id;
        buildings.RemoveAt(idx);
        DestroyBuildingVisual(removedId);

        ActivePreset = buildings.Count == 0 ? "ClearPlot" : "Custom";
        Physics.SyncTransforms();
        OnSocietyChanged?.Invoke();
        return true;
    }

    public void SetManualPresetVisible(bool visible)
    {
        if (manualPresetVisible == visible) return;
        manualPresetVisible = visible;

        for (int i = 0; i < buildings.Count; i++)
        {
            var b = buildings[i];
            if (b != null && b.isPresetBuilding && buildingObjects.TryGetValue(b.id, out GameObject go) && go != null)
            {
                go.SetActive(visible);
            }
        }

        Physics.SyncTransforms();
        OnSocietyChanged?.Invoke();
    }

    public void ClearBuildings()
    {
        EnsureGroundRoot();
        ClearBuildingsInternal();
        ActivePreset = "ClearPlot";
        Physics.SyncTransforms();
        OnSocietyChanged?.Invoke();
    }

    public List<SocietyBuildingData> ExportBuildings()
    {
        var result = new List<SocietyBuildingData>(buildings.Count);
        for (int i = 0; i < buildings.Count; i++)
        {
            result.Add(CloneBuilding(buildings[i]));
        }
        return result;
    }

    public void ImportBuildings(List<SocietyBuildingData> list, string presetLabel = "Custom")
    {
        EnsureGroundRoot();
        ClearBuildingsInternal();

        if (list != null)
        {
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i] != null)
                {
                    AddBuildingInternal(list[i]);
                }
            }
        }

        ActivePreset = string.IsNullOrWhiteSpace(presetLabel) ? "Custom" : presetLabel.Trim();
        Physics.SyncTransforms();
        OnSocietyChanged?.Invoke();
    }

    void ResolveTowerStacker()
    {
        if (towerStacker != null) return;
        towerStacker = GetComponent<TowerStacker>();
        if (towerStacker == null)
        {
            towerStacker = FindAnyObjectByType<TowerStacker>();
        }
    }

    void EnsureTowerSubscription()
    {
        if (subscribedToTower || towerStacker == null) return;
        towerStacker.OnTowerChanged += HandleTowerChanged;
        subscribedToTower = true;
    }

    void UnsubscribeTower()
    {
        if (!subscribedToTower) return;
        if (towerStacker != null)
        {
            towerStacker.OnTowerChanged -= HandleTowerChanged;
        }
        subscribedToTower = false;
    }

    void HandleTowerChanged(int totalFloors, int activeFloorIndex)
    {
        if (towerStacker != null)
        {
            SyncGroundElevation(towerStacker.GroundElevationY);
        }
    }

    void EnsureGroundRoot()
    {
        if (societyGroundRoot != null) return;

        var rootGo = new GameObject("SocietyGroundRoot");
        rootGo.transform.SetParent(transform, false);
        rootGo.transform.localPosition = new Vector3(0f, DefaultGroundElevationY, 0f);
        societyGroundRoot = rootGo.transform;

        // 600m x 600m architectural ground plane (matte, receives shadows, no collider, no SurfaceClassifier)
        var groundPlane = GameObject.CreatePrimitive(PrimitiveType.Cube);
        groundPlane.name = "SocietyGroundPlane";
        groundPlane.transform.SetParent(societyGroundRoot, false);
        groundPlane.transform.localPosition = new Vector3(0f, -GroundPlaneThickness * 0.5f, 0f);
        groundPlane.transform.localScale = new Vector3(GroundPlaneSize, GroundPlaneThickness, GroundPlaneSize);
        RemoveCollider(groundPlane);
        ConfigureRenderer(groundPlane, GetSharedMaterial(GroundColor, 0.06f), ShadowCastingMode.Off, true);

        // Subtle plot pad beneath the active tower
        var plotPad = GameObject.CreatePrimitive(PrimitiveType.Cube);
        plotPad.name = "TowerPlotPad";
        plotPad.transform.SetParent(societyGroundRoot, false);
        plotPad.transform.localPosition = new Vector3(0f, PlotPadHeight * 0.5f, 0f);
        plotPad.transform.localScale = new Vector3(PlotPadWidth, PlotPadHeight, PlotPadDepth);
        RemoveCollider(plotPad);
        ConfigureRenderer(plotPad, GetSharedMaterial(PlotPadColor, 0.10f), ShadowCastingMode.Off, true);

        var buildingsGo = new GameObject("SocietyBuildings");
        buildingsGo.transform.SetParent(societyGroundRoot, false);
        buildingsRoot = buildingsGo.transform;
    }

    SocietyBuildingData AddBuildingInternal(SocietyBuildingData raw)
    {
        SocietyBuildingData data = SanitizeBuilding(raw);

        int existingIdx = FindBuildingIndex(data.id);
        if (existingIdx >= 0)
        {
            DestroyBuildingVisual(data.id);
            buildings[existingIdx] = data;
        }
        else
        {
            buildings.Add(data);
        }

        BuildBuildingVisual(data);
        return data;
    }

    void ClearBuildingsInternal()
    {
        DestroyAllBuildingVisuals();
        buildings.Clear();
    }

    void BuildBuildingVisual(SocietyBuildingData data)
    {
        EnsureGroundRoot();

        if (IsParkKind(data.kind))
        {
            BuildParkVisual(data);
        }
        else
        {
            BuildMassingVisual(data);
        }

        if (data.isPresetBuilding && !manualPresetVisible && buildingObjects.TryGetValue(data.id, out GameObject go) && go != null)
        {
            go.SetActive(false);
        }
    }

    void BuildParkVisual(SocietyBuildingData data)
    {
        var parkRoot = new GameObject(data.label);
        parkRoot.transform.SetParent(buildingsRoot, false);
        parkRoot.transform.localPosition = new Vector3(data.offsetXZ.x, 0f, data.offsetXZ.y);
        parkRoot.transform.localRotation = Quaternion.Euler(0f, data.rotationY, 0f);

        // Raised green lawn pad (no collider)
        var lawn = GameObject.CreatePrimitive(PrimitiveType.Cube);
        lawn.name = "LawnPad";
        lawn.transform.SetParent(parkRoot.transform, false);
        lawn.transform.localPosition = new Vector3(0f, ParkPadHeight * 0.5f, 0f);
        lawn.transform.localScale = new Vector3(data.width, ParkPadHeight, data.depth);
        RemoveCollider(lawn);
        Color lawnColor = data.color.a > 0.01f ? data.color : ParkLawnColor;
        ConfigureRenderer(lawn, GetSharedMaterial(lawnColor, 0.08f), ShadowCastingMode.Off, true);

        // 4-8 lightweight deterministic low-poly trees (cylinder trunk + sphere crown, no colliders)
        float area = data.width * data.depth;
        int treeCount = Mathf.Clamp(Mathf.RoundToInt(area / 140f), 4, 8);
        uint seed = HashString(data.id + "|" + data.label);

        float marginX = Mathf.Min(3.0f, data.width * 0.22f);
        float marginZ = Mathf.Min(3.0f, data.depth * 0.22f);
        float spanX = Mathf.Max(0.5f, data.width * 0.5f - marginX);
        float spanZ = Mathf.Max(0.5f, data.depth * 0.5f - marginZ);

        Material trunkMat = GetSharedMaterial(TrunkColor, 0.08f);
        Material crownMatA = GetSharedMaterial(CrownColorA, 0.10f);
        Material crownMatB = GetSharedMaterial(CrownColorB, 0.10f);

        int cols = Mathf.CeilToInt(Mathf.Sqrt(treeCount));
        int rows = Mathf.CeilToInt((float)treeCount / cols);

        for (int i = 0; i < treeCount; i++)
        {
            int col = i % cols;
            int row = i / cols;

            float u = cols > 1 ? ((col + 0.5f) / cols) * 2f - 1f : 0f;
            float v = rows > 1 ? ((row + 0.5f) / rows) * 2f - 1f : 0f;

            float jitterX = (NextFloat01(ref seed) - 0.5f) * (1.1f / Mathf.Max(1, cols));
            float jitterZ = (NextFloat01(ref seed) - 0.5f) * (1.1f / Mathf.Max(1, rows));

            float tx = Mathf.Clamp(u + jitterX, -1f, 1f) * spanX;
            float tz = Mathf.Clamp(v + jitterZ, -1f, 1f) * spanZ;

            float trunkHeight = Mathf.Lerp(2.2f, 3.2f, NextFloat01(ref seed));
            float trunkDiameter = Mathf.Lerp(0.32f, 0.44f, NextFloat01(ref seed));
            float crownDiameter = Mathf.Lerp(2.6f, 3.8f, NextFloat01(ref seed));

            var trunk = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            trunk.name = "TreeTrunk_" + (i + 1);
            trunk.transform.SetParent(parkRoot.transform, false);
            trunk.transform.localPosition = new Vector3(tx, ParkPadHeight + trunkHeight * 0.5f, tz);
            trunk.transform.localScale = new Vector3(trunkDiameter, trunkHeight * 0.5f, trunkDiameter);
            RemoveCollider(trunk);
            ConfigureRenderer(trunk, trunkMat, ShadowCastingMode.On, true);

            var crown = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            crown.name = "TreeCrown_" + (i + 1);
            crown.transform.SetParent(parkRoot.transform, false);
            crown.transform.localPosition = new Vector3(tx, ParkPadHeight + trunkHeight + crownDiameter * 0.36f, tz);
            crown.transform.localScale = new Vector3(crownDiameter, crownDiameter * 0.85f, crownDiameter);
            RemoveCollider(crown);
            ConfigureRenderer(crown, (i % 2 == 0) ? crownMatA : crownMatB, ShadowCastingMode.On, true);
        }

        buildingObjects[data.id] = parkRoot;
    }

    void BuildMassingVisual(SocietyBuildingData data)
    {
        int floors = Mathf.Clamp(data.floors, MinBuildingFloors, MaxBuildingFloors);
        float floorH = Mathf.Clamp(data.floorHeight, 2.0f, 6.0f);
        float totalHeight = floors * floorH;

        // Root holds the single Layer 2 (Ignore Raycast) BoxCollider named data.label
        var root = new GameObject(data.label);
        root.layer = ObstructionLayer;
        root.transform.SetParent(buildingsRoot, false);
        root.transform.localPosition = new Vector3(data.offsetXZ.x, 0f, data.offsetXZ.y);
        root.transform.localRotation = Quaternion.Euler(0f, data.rotationY, 0f);

        var box = root.AddComponent<BoxCollider>();
        box.center = new Vector3(0f, totalHeight * 0.5f, 0f);
        box.size = new Vector3(data.width, totalHeight, data.depth);

        // Architectural clay massing body (no collider on child)
        var body = GameObject.CreatePrimitive(PrimitiveType.Cube);
        body.name = "MassingBody";
        body.transform.SetParent(root.transform, false);
        body.transform.localPosition = new Vector3(0f, totalHeight * 0.5f, 0f);
        body.transform.localScale = new Vector3(data.width, totalHeight, data.depth);
        RemoveCollider(body);
        ConfigureRenderer(body, GetSharedMaterial(data.color, 0.14f), ShadowCastingMode.On, true);

        // Subtle horizontal floor-line bands combined into one lightweight mesh
        if (floors >= 2)
        {
            Mesh bandMesh = BuildFloorBandsMesh(data.width, data.depth, floors, floorH);
            if (bandMesh != null)
            {
                var bandsGo = new GameObject("FloorBands");
                bandsGo.transform.SetParent(root.transform, false);
                bandsGo.transform.localPosition = Vector3.zero;
                bandsGo.transform.localRotation = Quaternion.identity;

                var mf = bandsGo.AddComponent<MeshFilter>();
                mf.sharedMesh = bandMesh;

                var mr = bandsGo.AddComponent<MeshRenderer>();
                mr.sharedMaterial = GetSharedMaterial(FloorBandColor, 0.10f);
                mr.shadowCastingMode = ShadowCastingMode.Off;
                mr.receiveShadows = true;

                buildingBandMeshes[data.id] = bandMesh;
            }
        }

        buildingObjects[data.id] = root;
    }

    static Mesh BuildFloorBandsMesh(float width, float depth, int floors, float floorHeight)
    {
        // Thin protruding horizontal bands at each floor slab edge (1..floors)
        int bandCount = floors;
        float halfW = width * 0.5f + 0.04f;
        float halfD = depth * 0.5f + 0.04f;
        float bandHalfH = 0.055f;

        // 4 side quads per band = 16 verts, 24 indices per band
        var vertices = new Vector3[bandCount * 16];
        var normals = new Vector3[bandCount * 16];
        var triangles = new int[bandCount * 24];

        int v = 0;
        int t = 0;
        for (int f = 1; f <= bandCount; f++)
        {
            float yCenter = f * floorHeight;
            float y0 = yCenter - bandHalfH;
            float y1 = yCenter + bandHalfH;

            // +Z face
            AddQuad(vertices, normals, triangles, ref v, ref t,
                new Vector3(-halfW, y0, halfD), new Vector3(halfW, y0, halfD),
                new Vector3(halfW, y1, halfD), new Vector3(-halfW, y1, halfD),
                Vector3.forward);
            // -Z face
            AddQuad(vertices, normals, triangles, ref v, ref t,
                new Vector3(halfW, y0, -halfD), new Vector3(-halfW, y0, -halfD),
                new Vector3(-halfW, y1, -halfD), new Vector3(halfW, y1, -halfD),
                Vector3.back);
            // +X face
            AddQuad(vertices, normals, triangles, ref v, ref t,
                new Vector3(halfW, y0, halfD), new Vector3(halfW, y0, -halfD),
                new Vector3(halfW, y1, -halfD), new Vector3(halfW, y1, halfD),
                Vector3.right);
            // -X face
            AddQuad(vertices, normals, triangles, ref v, ref t,
                new Vector3(-halfW, y0, -halfD), new Vector3(-halfW, y0, halfD),
                new Vector3(-halfW, y1, halfD), new Vector3(-halfW, y1, -halfD),
                Vector3.left);
        }

        var mesh = new Mesh { name = "SocietyFloorBands" };
        if (vertices.Length > 65000)
        {
            mesh.indexFormat = IndexFormat.UInt32;
        }
        mesh.vertices = vertices;
        mesh.normals = normals;
        mesh.triangles = triangles;
        mesh.RecalculateBounds();
        return mesh;
    }

    static void AddQuad(
        Vector3[] verts,
        Vector3[] norms,
        int[] tris,
        ref int v,
        ref int t,
        Vector3 p0,
        Vector3 p1,
        Vector3 p2,
        Vector3 p3,
        Vector3 normal)
    {
        int start = v;
        verts[v] = p0; norms[v] = normal; v++;
        verts[v] = p1; norms[v] = normal; v++;
        verts[v] = p2; norms[v] = normal; v++;
        verts[v] = p3; norms[v] = normal; v++;

        tris[t++] = start;
        tris[t++] = start + 1;
        tris[t++] = start + 2;
        tris[t++] = start;
        tris[t++] = start + 2;
        tris[t++] = start + 3;
    }

    void DestroyBuildingVisual(string id)
    {
        if (buildingObjects.TryGetValue(id, out GameObject go))
        {
            SafeDestroy(go);
            buildingObjects.Remove(id);
        }

        if (buildingBandMeshes.TryGetValue(id, out Mesh mesh))
        {
            SafeDestroy(mesh);
            buildingBandMeshes.Remove(id);
        }
    }

    void DestroyAllBuildingVisuals()
    {
        foreach (var kv in buildingObjects)
        {
            SafeDestroy(kv.Value);
        }
        buildingObjects.Clear();

        foreach (var kv in buildingBandMeshes)
        {
            SafeDestroy(kv.Value);
        }
        buildingBandMeshes.Clear();
    }

    Material GetSharedMaterial(Color color, float smoothness)
    {
        Color32 c32 = color;
        int smoothByte = Mathf.Clamp(Mathf.RoundToInt(smoothness * 255f), 0, 255);
        long key = ((long)c32.r << 32) | ((long)c32.g << 24) | ((long)c32.b << 16) | ((long)c32.a << 8) | (long)smoothByte;

        if (materialCache.TryGetValue(key, out Material cached) && cached != null)
        {
            return cached;
        }

        Shader shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null) shader = Shader.Find("Standard");

        var mat = new Material(shader)
        {
            enableInstancing = true
        };
        if (mat.HasProperty(BaseColorId)) mat.SetColor(BaseColorId, color);
        mat.color = color;
        if (mat.HasProperty(SmoothnessId)) mat.SetFloat(SmoothnessId, smoothness);
        if (mat.HasProperty(MetallicId)) mat.SetFloat(MetallicId, 0f);

        materialCache[key] = mat;
        return mat;
    }

    static void ConfigureRenderer(GameObject go, Material mat, ShadowCastingMode shadowMode, bool receiveShadows)
    {
        var r = go.GetComponent<Renderer>();
        if (r == null) return;
        r.sharedMaterial = mat;
        r.shadowCastingMode = shadowMode;
        r.receiveShadows = receiveShadows;
    }

    static void RemoveCollider(GameObject go)
    {
        var col = go.GetComponent<Collider>();
        if (col != null) SafeDestroy(col);
    }

    static void SafeDestroy(UnityEngine.Object obj)
    {
        if (obj == null) return;
        if (Application.isPlaying)
        {
            Destroy(obj);
        }
        else
        {
            DestroyImmediate(obj);
        }
    }

    int FindBuildingIndex(string id)
    {
        for (int i = 0; i < buildings.Count; i++)
        {
            if (string.Equals(buildings[i].id, id, StringComparison.Ordinal))
            {
                return i;
            }
        }
        return -1;
    }

    static string NormalizePresetName(string presetName)
    {
        if (string.IsNullOrWhiteSpace(presetName)) return "ClearPlot";
        string trimmed = presetName.Trim();
        for (int i = 0; i < PresetNames.Length; i++)
        {
            if (string.Equals(PresetNames[i], trimmed, StringComparison.OrdinalIgnoreCase))
            {
                return PresetNames[i];
            }
        }
        return "ClearPlot";
    }

    static bool IsParkKind(string kind)
    {
        return string.Equals(kind, "Park", StringComparison.OrdinalIgnoreCase);
    }

    static SocietyBuildingData SanitizeBuilding(SocietyBuildingData src)
    {
        string kind = string.IsNullOrWhiteSpace(src.kind) ? "Tower" : src.kind.Trim();
        if (IsParkKind(kind)) kind = "Park";
        else if (string.Equals(kind, "Clubhouse", StringComparison.OrdinalIgnoreCase)) kind = "Clubhouse";
        else kind = "Tower";

        float ox = float.IsFinite(src.offsetXZ.x) ? src.offsetXZ.x : 0f;
        float oz = float.IsFinite(src.offsetXZ.y) ? src.offsetXZ.y : 0f;
        float w = float.IsFinite(src.width) ? Mathf.Clamp(src.width, 2f, 200f) : 20f;
        float d = float.IsFinite(src.depth) ? Mathf.Clamp(src.depth, 2f, 200f) : 16f;
        float fh = float.IsFinite(src.floorHeight) ? Mathf.Clamp(src.floorHeight, 2.0f, 6.0f) : 3.0f;
        float rot = float.IsFinite(src.rotationY) ? Mathf.Repeat(src.rotationY, 360f) : 0f;
        int floors = IsParkKind(kind) ? 0 : Mathf.Clamp(src.floors, MinBuildingFloors, MaxBuildingFloors);

        Color col = src.color;
        if (!float.IsFinite(col.r) || !float.IsFinite(col.g) || !float.IsFinite(col.b) || col.a <= 0.01f)
        {
            col = IsParkKind(kind) ? ParkLawnColor : new Color(0.86f, 0.83f, 0.78f);
        }
        else
        {
            col.a = 1f;
        }

        string cleanId = string.IsNullOrWhiteSpace(src.id) ? Guid.NewGuid().ToString("N") : src.id.Trim();
        bool isPreset = src.isPresetBuilding || cleanId.StartsWith("preset-", StringComparison.OrdinalIgnoreCase);

        return new SocietyBuildingData
        {
            id = cleanId,
            label = string.IsNullOrWhiteSpace(src.label) ? kind : src.label.Trim(),
            kind = kind,
            offsetXZ = new Vector2(ox, oz),
            width = w,
            depth = d,
            floors = floors,
            floorHeight = fh,
            rotationY = rot,
            color = col,
            isPresetBuilding = isPreset
        };
    }

    static SocietyBuildingData CloneBuilding(SocietyBuildingData src)
    {
        return new SocietyBuildingData
        {
            id = src.id,
            label = src.label,
            kind = src.kind,
            offsetXZ = src.offsetXZ,
            width = src.width,
            depth = src.depth,
            floors = src.floors,
            floorHeight = src.floorHeight,
            rotationY = src.rotationY,
            color = src.color,
            isPresetBuilding = src.isPresetBuilding
        };
    }

    static uint HashString(string s)
    {
        uint hash = 2166136261u;
        if (!string.IsNullOrEmpty(s))
        {
            for (int i = 0; i < s.Length; i++)
            {
                hash ^= s[i];
                hash *= 16777619u;
            }
        }
        return hash == 0u ? 1u : hash;
    }

    static float NextFloat01(ref uint state)
    {
        state ^= state << 13;
        state ^= state >> 17;
        state ^= state << 5;
        return (state & 0x00FFFFFFu) / 16777216f;
    }

    static Color Hex(byte r, byte g, byte b)
    {
        return new Color(r / 255f, g / 255f, b / 255f, 1f);
    }
}

```

---

## 9. Assets/Scripts/SunlightAuditUtility.cs
```csharp
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Result of a daily direct-sunlight and obstruction audit for the active floor.
/// </summary>
public class SunlightAuditResult
{
    public float totalDirectSunHours;
    public float unobstructedPossibleHours;
    public string primaryBlockerName = "None";
    public string primaryBlockedRange = "";
    public string summaryText = "";
    public int samplePointCount;
}

/// <summary>
/// Pure static raycast utility that sweeps SolarMath across the day (06:00–18:30)
/// from exterior openings and balconies on the active floor against Layer 2 (Ignore Raycast)
/// shadow-obstruction colliders from TowerStacker and SocietyLayoutController.
/// </summary>
public static class SunlightAuditUtility
{
    /// <summary>
    /// Layer 2 ("Ignore Raycast") holds TowerStacker upper-floor overhang and SocietyLayoutController massing colliders.
    /// </summary>
    public const int ObstructionLayerMask = 1 << 2;

    const float SweepStartHour = 6.0f;
    const float SweepEndHour = 18.5f;
    const float MinSolarElevationDeg = 5.0f;
    const float MinFacadeDot = 0.05f;
    const float RayOriginOffsetMeters = 0.25f;
    const float MaxRayDistanceMeters = 400.0f;

    struct BlockerStats
    {
        public int count;
        public float minHour;
        public float maxHour;
    }

    /// <summary>
    /// Collects exterior sample points and outward facade normals for the active floor.
    /// Falls back to default room front window (+Z) and back door (-Z) when no custom openings/balconies exist.
    /// </summary>
    public static List<(Vector3 pos, Vector3 outwardNormal)> CollectSamplePoints(
        FloorPlanEditor.Plan activePlan,
        float fallbackW = 8f,
        float fallbackD = 6f)
    {
        var points = new List<(Vector3 pos, Vector3 outwardNormal)>();

        if (activePlan != null && activePlan.walls != null && activePlan.walls.Count > 0)
        {
            for (int i = 0; i < activePlan.walls.Count; i++)
            {
                var wall = activePlan.walls[i];
                if (wall == null || wall.openings == null || wall.openings.Count == 0)
                    continue;

                Vector2 delta = wall.b - wall.a;
                float length = delta.magnitude;
                if (length < 0.05f)
                    continue;

                Vector2 wallDir = delta / length;
                Vector2 perp = new Vector2(-wallDir.y, wallDir.x);

                for (int j = 0; j < wall.openings.Count; j++)
                {
                    var o = wall.openings[j];
                    if (o == null) continue;

                    Vector2 mid2D = wall.a + wallDir * o.center;
                    Vector2 outward2D = Vector2.Dot(perp, mid2D) >= 0f ? perp : -perp;

                    Vector3 pos = new Vector3(mid2D.x, o.sill + o.height * 0.5f, mid2D.y);
                    Vector3 outward = new Vector3(outward2D.x, 0f, outward2D.y).normalized;
                    points.Add((pos, outward));
                }
            }

            if (activePlan.balconies != null)
            {
                for (int i = 0; i < activePlan.balconies.Count; i++)
                {
                    var b = activePlan.balconies[i];
                    if (b == null || string.IsNullOrEmpty(b.hostWallId))
                        continue;

                    FloorPlanEditor.Wall host = null;
                    for (int w = 0; w < activePlan.walls.Count; w++)
                    {
                        if (activePlan.walls[w] != null && activePlan.walls[w].id == b.hostWallId)
                        {
                            host = activePlan.walls[w];
                            break;
                        }
                    }

                    if (host == null) continue;

                    Vector2 hostDelta = host.b - host.a;
                    if (hostDelta.sqrMagnitude < 1e-4f) continue;

                    Vector2 wallDir = hostDelta.normalized;
                    float outwardSign = b.outwardSign >= 0 ? 1f : -1f;
                    Vector2 wallNormal = new Vector2(-wallDir.y, wallDir.x) * outwardSign;

                    Vector2 attachPt = host.a + wallDir * b.offsetAlongWall;
                    Vector2 balconyCenter = attachPt + wallDir * (b.width * 0.5f) + wallNormal * (b.depth * 0.5f);

                    Vector3 pos = new Vector3(balconyCenter.x, b.elevation + 1.0f, balconyCenter.y);
                    Vector3 outward = new Vector3(wallNormal.x, 0f, wallNormal.y).normalized;
                    points.Add((pos, outward));
                }
            }
        }

        if (points.Count == 0)
        {
            float halfD = Mathf.Max(0.5f, (float.IsFinite(fallbackD) ? fallbackD : 6f) * 0.5f);
            points.Add((new Vector3(0f, 1.6f, halfD + 0.05f), Vector3.forward));
            points.Add((new Vector3(0f, 1.05f, -halfD - 0.05f), Vector3.back));
        }

        return points;
    }

    /// <summary>
    /// Evaluates total direct sunlight hours and primary shadow obstruction for the active floor
    /// without mutating scene lighting or transforms.
    /// </summary>
    public static SunlightAuditResult EvaluateActiveFloorSunlight(
        SunlightController sun,
        FloorPlanEditor.Plan activePlan = null,
        float fallbackW = 8f,
        float fallbackD = 6f,
        int activeFloorIndex = 0,
        int totalFloors = 1,
        float stepMinutes = 30f)
    {
        totalFloors = Mathf.Max(1, totalFloors);
        activeFloorIndex = Mathf.Clamp(activeFloorIndex, 0, totalFloors - 1);
        stepMinutes = Mathf.Clamp(float.IsFinite(stepMinutes) ? stepMinutes : 30f, 5f, 120f);
        float stepHours = stepMinutes / 60f;

        var samples = CollectSamplePoints(activePlan, fallbackW, fallbackD);
        var result = new SunlightAuditResult
        {
            samplePointCount = samples.Count
        };

        // Ensure recently shifted tower/society colliders are reflected in same-frame physics queries.
        Physics.SyncTransforms();

        float lat = 18.5204f;
        float lon = 73.8567f;
        float tz = 5.5f;
        int doy = 172;
        float northOffset = 0f;

        if (sun != null)
        {
            var state = sun.ExportState();
            if (state != null)
            {
                lat = state.latitude;
                lon = state.longitude;
                tz = state.timezoneOffsetHours;
                doy = state.dayOfYear;
                northOffset = state.northOffsetDegrees;
            }
        }

        var blockers = new Dictionary<string, BlockerStats>();

        for (float hour = SweepStartHour; hour <= SweepEndHour + 1e-4f; hour += stepHours)
        {
            var solar = SolarMath.Calculate(lat, lon, tz, doy, hour, northOffset);
            if (solar.elevationDeg <= MinSolarElevationDeg)
                continue;

            Vector3 sunDir = solar.sunDirection;
            bool anySunFacing = false;
            bool anyClear = false;
            string slotBlocker = null;

            for (int i = 0; i < samples.Count; i++)
            {
                var sample = samples[i];
                if (Vector3.Dot(sample.outwardNormal, sunDir) <= MinFacadeDot)
                    continue;

                anySunFacing = true;
                Vector3 origin = sample.pos + sample.outwardNormal * RayOriginOffsetMeters;

                if (Physics.Raycast(origin, sunDir, out RaycastHit hit, MaxRayDistanceMeters, ObstructionLayerMask, QueryTriggerInteraction.Ignore))
                {
                    if (slotBlocker == null)
                    {
                        slotBlocker = (hit.collider != null && !string.IsNullOrEmpty(hit.collider.gameObject.name))
                            ? hit.collider.gameObject.name
                            : "Obstruction";
                    }
                }
                else
                {
                    anyClear = true;
                    break;
                }
            }

            if (!anySunFacing)
                continue;

            result.unobstructedPossibleHours += stepHours;

            if (anyClear)
            {
                result.totalDirectSunHours += stepHours;
            }
            else if (!string.IsNullOrEmpty(slotBlocker))
            {
                if (blockers.TryGetValue(slotBlocker, out var stats))
                {
                    stats.count++;
                    if (hour < stats.minHour) stats.minHour = hour;
                    if (hour > stats.maxHour) stats.maxHour = hour;
                    blockers[slotBlocker] = stats;
                }
                else
                {
                    blockers[slotBlocker] = new BlockerStats
                    {
                        count = 1,
                        minHour = hour,
                        maxHour = hour
                    };
                }
            }
        }

        string primaryName = null;
        BlockerStats primaryStats = default;

        foreach (var kvp in blockers)
        {
            if (primaryName == null
                || kvp.Value.count > primaryStats.count
                || (kvp.Value.count == primaryStats.count && kvp.Value.minHour < primaryStats.minHour))
            {
                primaryName = kvp.Key;
                primaryStats = kvp.Value;
            }
        }

        if (primaryName != null)
        {
            string startStr = FormatHours(primaryStats.minHour);
            string endStr = FormatHours(primaryStats.maxHour + stepHours);
            result.primaryBlockerName = primaryName;
            result.primaryBlockedRange = $"{startStr}\u2013{endStr}";
            result.summaryText = $"Floor {activeFloorIndex + 1}/{totalFloors} \u00B7 {result.totalDirectSunHours:F1} hrs direct sun (Blocked by {result.primaryBlockerName}: {result.primaryBlockedRange})";
        }
        else
        {
            result.primaryBlockerName = "None";
            result.primaryBlockedRange = "";
            result.summaryText = $"Floor {activeFloorIndex + 1}/{totalFloors} \u00B7 {result.totalDirectSunHours:F1} hrs direct sun (Unobstructed)";
        }

        return result;
    }

    static string FormatHours(float hours)
    {
        int totalMinutes = Mathf.RoundToInt(Mathf.Clamp(hours, 0f, 24f) * 60f);
        int h = totalMinutes / 60;
        int m = totalMinutes % 60;
        return $"{h:00}:{m:00}";
    }
}

```

---

## 10. Assets/Scripts/EditorUIManager.cs
```csharp
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;

[RequireComponent(typeof(InteriorPrototype))]
public class EditorUIManager : MonoBehaviour
{
    InteriorPrototype app;
    GameObject canvasObj;
    Canvas canvas;

    // Panels
    RectTransform topBar;
    RectTransform modeSidebar;
    RectTransform modeContent;
    RectTransform inspectorPanel;
    RectTransform bottomHelpBar;
    RectTransform toastBanner;

    // Top bar elements
    Text titleText;
    Text dirtyIndicator;

    // Sidebar & Modes
    enum Mode { Build, Decorate, Materials }
    Mode currentMode = Mode.Decorate;
    Button[] modeButtons = new Button[3];
    GameObject[] modeSubPanels = new GameObject[3];

    // Snapping buttons
    Button[] posSnapButtons;
    Button[] rotSnapButtons;

    // Bottom 3D Catalog Tray
    GameObject bottomCatalogTray;
    Text catalogCategoryTitle;
    Transform catalogCardsContainer;
    string activeCategory = null;
    Button[] categoryNavButtons;

    class TurntableCard
    {
        public GameObject cardObj;
        public GameObject previewModel;
        public GameObject pedestalRoot;
        public RenderTexture renderTexture;
        public Camera previewCam;
        public float baseSpinSpeed = 22f;
        public float currentSpinSpeed = 22f;
        public string variantKind;
    }
    readonly List<TurntableCard> activeCards = new List<TurntableCard>();
    GameObject previewStageRoot;

    struct VariantEntry
    {
        public string kind;
        public string displayName;
        public string sizeLabel;
        public VariantEntry(string k, string d, string s) { kind = k; displayName = d; sizeLabel = s; }
    }

    // Inspector elements
    Text inspectorTitle;
    Text inspectorPosText;
    Text inspectorRotText;
    GameObject lightControlsSection;
    Toggle lightToggle;
    Text lightStatusBadge;
    Slider intensitySlider;
    Text intensityLabel;
    Slider rangeSlider;
    Text rangeLabel;

    // Help & Toast
    Text helpText;
    Text toastText;
    float toastTimer;

    // Palette swatches & temporary Phase 2 shade controls
    Image[] paletteSwatches;
    Button paintWallButton;
    Image shadePreviewSwatch;
    Text shadePreviewLabel;
    Slider shadeLightnessSlider;
    Text shadeLightnessValue;
    Slider shadeSaturationSlider;
    Text shadeSaturationValue;

    // Minimal temporary Phase 2 Walkthrough HUD bar
    RectTransform walkthroughHudBar;
    Text walkthroughLightsBtnLabel;
    Text walkthroughKelvinBtnLabel;

    // High-contrast, sharp color theme
    static readonly Color BgTopBar = new Color(0.08f, 0.10f, 0.14f, 0.98f);
    static readonly Color BgSidebar = new Color(0.11f, 0.13f, 0.18f, 0.98f);
    static readonly Color BgPanel = new Color(0.14f, 0.17f, 0.23f, 0.98f);
    static readonly Color ButtonNormal = new Color(0.20f, 0.25f, 0.35f, 1f);
    static readonly Color ButtonActive = new Color(0.16f, 0.55f, 0.92f, 1f);
    static readonly Color ButtonDanger = new Color(0.85f, 0.24f, 0.24f, 1f);
    static readonly Color TextWhite = new Color(0.96f, 0.98f, 1f, 1f);
    static readonly Color TextMuted = new Color(0.70f, 0.76f, 0.84f, 1f);

    Font uiFont;

    // Minimal temporary Phase 1 Sunlight Dev HUD (no uGUI redesign)
    public bool showSunDevHud = true;
    bool sunHudCollapsed;
    bool sunSliderDragging;

    // Minimal temporary Phase 3 Tower & Society Dev HUD (no uGUI redesign)
    public bool showTowerDevHud = true;
    bool towerHudCollapsed;
    bool towerSliderDragging;
    string cachedSunlightSummary = "Sunlight audit pending...";
    string lastAuditKey = "";
    bool sunlightAuditDirty = true;

    // Minimal temporary Phase 4 Location & 250m Map Dev HUD (no uGUI redesign)
    public bool showGeoDevHud = true;
    bool geoHudCollapsed;
    string geoQueryInput = "";
    float geoSelectedRadius = 250f;
    OsmBuildingHandle selectedGeoBuilding;

    public Rect SunDevHudRect => IsSunDevHudVisible() ? GetSunDevHudRect() : Rect.zero;
    public Rect TowerDevHudRect => IsTowerDevHudVisible() ? GetTowerDevHudRect() : Rect.zero;
    public Rect GeoDevHudRect => IsGeoDevHudVisible() ? GetGeoDevHudRect() : Rect.zero;

    void Awake()
    {
        app = GetComponent<InteriorPrototype>();
        uiFont = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        if (uiFont == null) uiFont = Resources.GetBuiltinResource<Font>("Arial.ttf");
    }

    void Start()
    {
        EnsureEventSystem();
        BuildCanvasUI();
        if (app != null)
        {
            app.OnCameraModeChanged += OnCameraModeChanged;
            app.OnArchitectureRebuilt += MarkSunlightAuditDirty;
            app.OnSurroundingBuildingSelected += HandleSurroundingBuildingSelected;
            var ts = app.GetTowerStacker();
            if (ts != null) ts.OnTowerChanged += OnTowerOrSocietyChanged;
            var soc = app.GetSocietyController();
            if (soc != null) soc.OnSocietyChanged += MarkSunlightAuditDirty;
            var geo = app.GetGeoContextController();
            if (geo != null)
            {
                geo.OnContextLoaded += HandleGeoContextLoaded;
                geo.OnOverridesChanged += MarkSunlightAuditDirty;
            }
            OnCameraModeChanged(app.CurrentCameraMode);
        }
    }

    void EnsureEventSystem()
    {
        if (EventSystem.current == null)
        {
            var es = new GameObject("EventSystem");
            es.AddComponent<EventSystem>();
            es.AddComponent<StandaloneInputModule>();
        }
    }

    void BuildCanvasUI()
    {
        canvasObj = new GameObject("EditorCanvas");
        canvas = canvasObj.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 100;

        // Use ConstantPixelSize so text remains 100% crisp and readable regardless of window size
        var scaler = canvasObj.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ConstantPixelSize;
        scaler.scaleFactor = 1.0f;

        canvasObj.AddComponent<GraphicRaycaster>();

        BuildTopBar();
        BuildModeSidebar();
        BuildModeContentPanels();
        BuildInspectorPanel();
        BuildBottomCatalogTray();
        BuildBottomHelpBar();
        BuildToastBanner();
        BuildWalkthroughHudBar();

        SetMode(Mode.Decorate);
    }

    #region Helper Builders
    GameObject CreatePanel(string name, Transform parent, Color color)
    {
        var obj = new GameObject(name);
        obj.transform.SetParent(parent, false);
        var img = obj.AddComponent<Image>();
        img.color = color;
        img.raycastTarget = true;
        return obj;
    }

    Text CreateText(string name, Transform parent, string text, int fontSize, TextAnchor anchor, Color color, FontStyle style = FontStyle.Normal)
    {
        var obj = new GameObject(name);
        obj.transform.SetParent(parent, false);
        var t = obj.AddComponent<Text>();
        t.font = uiFont;
        t.fontSize = fontSize;
        t.fontStyle = style;
        t.text = text;
        t.alignment = anchor;
        t.color = color;
        t.raycastTarget = false;
        return t;
    }

    Button CreateButton(string name, Transform parent, string label, Action onClick, Color normalColor, int fontSize = 14)
    {
        var obj = CreatePanel(name, parent, normalColor);
        var btn = obj.AddComponent<Button>();
        var colors = btn.colors;
        colors.normalColor = normalColor;
        colors.highlightedColor = normalColor * 1.3f;
        colors.pressedColor = normalColor * 0.8f;
        btn.colors = colors;
        if (onClick != null) btn.onClick.AddListener(() => onClick());

        var t = CreateText("Label", obj.transform, label, fontSize, TextAnchor.MiddleCenter, TextWhite, FontStyle.Bold);
        var rt = t.rectTransform;
        rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one;
        rt.sizeDelta = Vector2.zero;
        return btn;
    }
    #endregion

    void BuildTopBar()
    {
        var top = CreatePanel("TopBar", canvasObj.transform, BgTopBar);
        topBar = top.GetComponent<RectTransform>();
        topBar.anchorMin = new Vector2(0, 1);
        topBar.anchorMax = new Vector2(1, 1);
        topBar.pivot = new Vector2(0.5f, 1);
        topBar.anchoredPosition = Vector2.zero;
        topBar.sizeDelta = new Vector2(0, 50);

        // Title & Dirty Dot
        titleText = CreateText("Title", top.transform, "INTERIOR PROTOTYPE", 16, TextAnchor.MiddleLeft, TextWhite, FontStyle.Bold);
        var trt = titleText.rectTransform;
        trt.anchorMin = new Vector2(0, 0); trt.anchorMax = new Vector2(0, 1);
        trt.pivot = new Vector2(0, 0.5f);
        trt.anchoredPosition = new Vector2(14, 0);
        trt.sizeDelta = new Vector2(195, 0);

        dirtyIndicator = CreateText("Dirty", top.transform, "• (Unsaved)", 14, TextAnchor.MiddleLeft, new Color(1f, 0.78f, 0.2f), FontStyle.Bold);
        var drt = dirtyIndicator.rectTransform;
        drt.anchorMin = new Vector2(0, 0); drt.anchorMax = new Vector2(0, 1);
        drt.pivot = new Vector2(0, 0.5f);
        drt.anchoredPosition = new Vector2(215, 0);
        drt.sizeDelta = new Vector2(100, 0);

        // Center Action Buttons
        float x = 320;
        Action<string, Action, float> addTopBtn = (lbl, act, w) =>
        {
            var b = CreateButton("Btn_" + lbl, top.transform, lbl, act, ButtonNormal, 13);
            var rt = b.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(0, 0.5f); rt.anchorMax = new Vector2(0, 0.5f);
            rt.pivot = new Vector2(0, 0.5f);
            rt.anchoredPosition = new Vector2(x, 0);
            rt.sizeDelta = new Vector2(w, 36);
            x += w + 6;
        };

        addTopBtn("↶ Undo", () => app.UndoProject(), 72);
        addTopBtn("↷ Redo", () => app.RedoProject(), 72);
        addTopBtn("💾 Save", () => { app.SaveFullProject(); ShowToast("Project saved successfully!"); }, 74);
        addTopBtn("📂 Load", () => { app.LoadFullProject(); ShowToast("Project restored."); }, 74);
        x += 10;
        addTopBtn("🌐 View", () => app.SetTopDownView(!app.GetTopDownView()), 70);
        addTopBtn("🎯 Reset", () => app.ResetCameraView(), 70);
        addTopBtn("🏢 Walls", () => app.SetWallsVisible(!app.GetWallsVisible()), 72);
        var walkBtn = CreateButton("Btn_Walkthrough", top.transform, "Walkthrough (V)", () => app.ToggleWalkthrough(), ButtonActive, 12);
        var wbrt = walkBtn.GetComponent<RectTransform>();
        wbrt.anchorMin = new Vector2(0, 0.5f); wbrt.anchorMax = new Vector2(0, 0.5f);
        wbrt.pivot = new Vector2(0, 0.5f);
        wbrt.anchoredPosition = new Vector2(x, 0);
        wbrt.sizeDelta = new Vector2(114, 36);
        x += 120;

        // Snapping Toolbar on Right (anchored to top-right)
        var snapContainer = CreatePanel("SnappingBar", top.transform, Color.clear);
        var srt = snapContainer.GetComponent<RectTransform>();
        srt.anchorMin = new Vector2(1, 0); srt.anchorMax = new Vector2(1, 1);
        srt.pivot = new Vector2(1, 0.5f);
        srt.anchoredPosition = new Vector2(-12, 0);
        srt.sizeDelta = new Vector2(460, 0);

        var snapLabel = CreateText("SnapLabel", snapContainer.transform, "Snap:", 13, TextAnchor.MiddleRight, TextMuted, FontStyle.Bold);
        var slrt = snapLabel.rectTransform;
        slrt.anchorMin = new Vector2(0, 0.5f); slrt.anchorMax = new Vector2(0, 0.5f);
        slrt.pivot = new Vector2(0, 0.5f);
        slrt.anchoredPosition = new Vector2(0, 0); slrt.sizeDelta = new Vector2(45, 30);

        string[] pLabels = app.GetPositionSnapLabels();
        posSnapButtons = new Button[pLabels.Length];
        float sx = 50;
        for (int i = 0; i < pLabels.Length; i++)
        {
            int idx = i;
            var b = CreateButton("Pos_" + i, snapContainer.transform, pLabels[i], () => { app.SetPositionSnapIndex(idx); UpdateSnapButtonHighlights(); }, ButtonNormal, 12);
            var rt = b.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(0, 0.5f); rt.anchorMax = new Vector2(0, 0.5f);
            rt.pivot = new Vector2(0, 0.5f);
            rt.anchoredPosition = new Vector2(sx, 0);
            rt.sizeDelta = new Vector2(46, 30);
            posSnapButtons[i] = b;
            sx += 50;
        }

        sx += 8;
        string[] rLabels = app.GetRotationSnapLabels();
        rotSnapButtons = new Button[rLabels.Length];
        for (int i = 0; i < rLabels.Length; i++)
        {
            int idx = i;
            var b = CreateButton("Rot_" + i, snapContainer.transform, rLabels[i], () => { app.SetRotationSnapIndex(idx); UpdateSnapButtonHighlights(); }, ButtonNormal, 12);
            var rt = b.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(0, 0.5f); rt.anchorMax = new Vector2(0, 0.5f);
            rt.pivot = new Vector2(0, 0.5f);
            rt.anchoredPosition = new Vector2(sx, 0);
            rt.sizeDelta = new Vector2(36, 30);
            rotSnapButtons[i] = b;
            sx += 40;
        }

        UpdateSnapButtonHighlights();
    }

    void UpdateSnapButtonHighlights()
    {
        if (posSnapButtons != null)
        {
            for (int i = 0; i < posSnapButtons.Length; i++)
            {
                var img = posSnapButtons[i].GetComponent<Image>();
                img.color = (i == app.GetPositionSnapIndex()) ? ButtonActive : ButtonNormal;
            }
        }
        if (rotSnapButtons != null)
        {
            for (int i = 0; i < rotSnapButtons.Length; i++)
            {
                var img = rotSnapButtons[i].GetComponent<Image>();
                img.color = (i == app.GetRotationSnapIndex()) ? ButtonActive : ButtonNormal;
            }
        }
    }

    void BuildModeSidebar()
    {
        var side = CreatePanel("ModeSidebar", canvasObj.transform, BgSidebar);
        modeSidebar = side.GetComponent<RectTransform>();
        modeSidebar.anchorMin = new Vector2(0, 0);
        modeSidebar.anchorMax = new Vector2(0, 1);
        modeSidebar.pivot = new Vector2(0, 1);
        modeSidebar.anchoredPosition = new Vector2(0, -50);
        modeSidebar.sizeDelta = new Vector2(100, -86);

        string[] names = { "Build", "Decorate", "Materials" };
        Mode[] modes = { Mode.Build, Mode.Decorate, Mode.Materials };

        for (int i = 0; i < names.Length; i++)
        {
            Mode m = modes[i];
            var btn = CreateButton("Mode_" + names[i], side.transform, names[i], () => SetMode(m), ButtonNormal, 14);
            var rt = btn.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(0.5f, 1); rt.anchorMax = new Vector2(0.5f, 1);
            rt.pivot = new Vector2(0.5f, 1);
            rt.anchoredPosition = new Vector2(0, -12 - i * 50);
            rt.sizeDelta = new Vector2(88, 42);
            modeButtons[i] = btn;
        }
    }

    void SetMode(Mode m)
    {
        currentMode = m;
        if (m != Mode.Decorate) CloseCatalogTray();
        for (int i = 0; i < modeButtons.Length; i++)
        {
            var img = modeButtons[i].GetComponent<Image>();
            img.color = (i == (int)m) ? ButtonActive : ButtonNormal;
            if (modeSubPanels[i] != null) modeSubPanels[i].SetActive(i == (int)m);
        }
    }

    void BuildModeContentPanels()
    {
        var panel = CreatePanel("ModeContentPanel", canvasObj.transform, BgPanel);
        modeContent = panel.GetComponent<RectTransform>();
        modeContent.anchorMin = new Vector2(0, 0);
        modeContent.anchorMax = new Vector2(0, 1);
        modeContent.pivot = new Vector2(0, 1);
        modeContent.anchoredPosition = new Vector2(100, -50);
        modeContent.sizeDelta = new Vector2(210, -86);

        // SubPanel Helper (anchored to top)
        Func<string, GameObject> createSub = (name) =>
        {
            var obj = CreatePanel(name, panel.transform, Color.clear);
            var rt = obj.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(0, 0); rt.anchorMax = new Vector2(1, 1);
            rt.pivot = new Vector2(0.5f, 1);
            rt.anchoredPosition = Vector2.zero;
            rt.sizeDelta = Vector2.zero;
            return obj;
        };

        // 1. Build SubPanel
        var buildObj = createSub("BuildSubPanel");
        modeSubPanels[0] = buildObj;

        var bh = CreateText("BuildHeader", buildObj.transform, "BUILD TOOLS", 14, TextAnchor.MiddleCenter, TextWhite, FontStyle.Bold);
        bh.rectTransform.anchorMin = new Vector2(0.5f, 1); bh.rectTransform.anchorMax = new Vector2(0.5f, 1);
        bh.rectTransform.pivot = new Vector2(0.5f, 1);
        bh.rectTransform.anchoredPosition = new Vector2(0, -16);
        bh.rectTransform.sizeDelta = new Vector2(190, 24);

        var epBtn = CreateButton("EditPlanBtn", buildObj.transform, "📐 Edit Floor Plan", () => app.OpenFloorPlanTracing(), ButtonNormal, 14);
        var eprt = epBtn.GetComponent<RectTransform>();
        eprt.anchorMin = new Vector2(0.5f, 1); eprt.anchorMax = new Vector2(0.5f, 1);
        eprt.pivot = new Vector2(0.5f, 1);
        eprt.anchoredPosition = new Vector2(0, -54); eprt.sizeDelta = new Vector2(180, 42);

        var twBtn = CreateButton("ToggleWallsBtn", buildObj.transform, "🏢 Toggle Walls", () => app.SetWallsVisible(!app.GetWallsVisible()), ButtonNormal, 14);
        var twrt = twBtn.GetComponent<RectTransform>();
        twrt.anchorMin = new Vector2(0.5f, 1); twrt.anchorMax = new Vector2(0.5f, 1);
        twrt.pivot = new Vector2(0.5f, 1);
        twrt.anchoredPosition = new Vector2(0, -106); twrt.sizeDelta = new Vector2(180, 42);

        // 2. Decorate SubPanel (Categories Menu)
        var decoObj = createSub("DecoSubPanel");
        modeSubPanels[1] = decoObj;

        var dh = CreateText("DecoHeader", decoObj.transform, "CATEGORIES", 13, TextAnchor.MiddleCenter, TextWhite, FontStyle.Bold);
        dh.rectTransform.anchorMin = new Vector2(0.5f, 1); dh.rectTransform.anchorMax = new Vector2(0.5f, 1);
        dh.rectTransform.pivot = new Vector2(0.5f, 1);
        dh.rectTransform.anchoredPosition = new Vector2(0, -14);
        dh.rectTransform.sizeDelta = new Vector2(190, 22);

        string[] catKeys = { "Sofas", "Beds", "Chairs", "Tables", "Lights", "Carpets", "Wall Decor" };
        string[] catLabels = { "🛋️  Sofas", "🛏️  Beds", "🪑  Chairs", "🪵  Tables", "💡  Lights", "🧶  Carpets", "🖼️  Wall Decor" };
        categoryNavButtons = new Button[catKeys.Length];

        for (int i = 0; i < catKeys.Length; i++)
        {
            string key = catKeys[i];
            int idx = i;
            var btn = CreateButton("Cat_" + key.Replace(" ", ""), decoObj.transform, catLabels[i], () => ToggleCategoryTray(key), ButtonNormal, 13);
            var rt = btn.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(0.5f, 1); rt.anchorMax = new Vector2(0.5f, 1);
            rt.pivot = new Vector2(0.5f, 1);
            rt.anchoredPosition = new Vector2(0, -44 - i * 46);
            rt.sizeDelta = new Vector2(182, 40);
            categoryNavButtons[i] = btn;
        }

        // 3. Materials SubPanel
        var matObj = createSub("MatSubPanel");
        modeSubPanels[2] = matObj;

        var mh = CreateText("MatHeader", matObj.transform, "COLOR PALETTE", 14, TextAnchor.MiddleCenter, TextWhite, FontStyle.Bold);
        mh.rectTransform.anchorMin = new Vector2(0.5f, 1); mh.rectTransform.anchorMax = new Vector2(0.5f, 1);
        mh.rectTransform.pivot = new Vector2(0.5f, 1);
        mh.rectTransform.anchoredPosition = new Vector2(0, -16);
        mh.rectTransform.sizeDelta = new Vector2(190, 24);

        var swatches = LightingAtmosphereController.TropicalSwatches;
        var pal = app.GetPaletteColors();
        paletteSwatches = new Image[pal.Length];
        for (int i = 0; i < pal.Length; i++)
        {
            var c = pal[i];
            string swatchName = i < swatches.Length ? swatches[i].name : ("Color " + (i + 1));
            float px = -69 + (i % 4) * 46;
            float py = -50 - (i / 4) * 42;
            var b = CreateButton("Color_" + i, matObj.transform, "", () =>
            {
                app.SetCurrentActiveColor(c);
                UpdateShadePreviewUI();
                ShowToast("Selected: " + swatchName);
            }, c);
            var rtb = b.GetComponent<RectTransform>();
            rtb.anchorMin = new Vector2(0.5f, 1); rtb.anchorMax = new Vector2(0.5f, 1);
            rtb.pivot = new Vector2(0.5f, 1);
            rtb.anchoredPosition = new Vector2(px, py);
            rtb.sizeDelta = new Vector2(40, 36);
            paletteSwatches[i] = b.GetComponent<Image>();
        }

        // Live shade preview swatch + temporary Phase 2 HSV shade sliders
        var previewObj = CreatePanel("ShadePreviewSwatch", matObj.transform, app.GetAdjustedActiveColor());
        shadePreviewSwatch = previewObj.GetComponent<Image>();
        var pvrt = previewObj.GetComponent<RectTransform>();
        pvrt.anchorMin = new Vector2(0.5f, 1); pvrt.anchorMax = new Vector2(0.5f, 1);
        pvrt.pivot = new Vector2(0.5f, 1);
        pvrt.anchoredPosition = new Vector2(0, -140);
        pvrt.sizeDelta = new Vector2(180, 24);

        shadePreviewLabel = CreateText("ShadePreviewLabel", previewObj.transform, "PREVIEW", 11, TextAnchor.MiddleCenter, new Color(0.12f, 0.14f, 0.18f, 1f), FontStyle.Bold);
        var pvlrt = shadePreviewLabel.rectTransform;
        pvlrt.anchorMin = Vector2.zero; pvlrt.anchorMax = Vector2.one;
        pvlrt.sizeDelta = Vector2.zero;

        var shadeLbl = CreateText("ShadeLightnessLbl", matObj.transform, "Shade (Light/Dark)", 11, TextAnchor.MiddleLeft, TextMuted);
        shadeLbl.rectTransform.anchorMin = new Vector2(0.5f, 1); shadeLbl.rectTransform.anchorMax = new Vector2(0.5f, 1);
        shadeLbl.rectTransform.pivot = new Vector2(0.5f, 1);
        shadeLbl.rectTransform.anchoredPosition = new Vector2(-24, -170);
        shadeLbl.rectTransform.sizeDelta = new Vector2(132, 16);

        shadeLightnessValue = CreateText("ShadeLightnessVal", matObj.transform, "+0.00", 11, TextAnchor.MiddleRight, TextWhite, FontStyle.Bold);
        shadeLightnessValue.rectTransform.anchorMin = new Vector2(0.5f, 1); shadeLightnessValue.rectTransform.anchorMax = new Vector2(0.5f, 1);
        shadeLightnessValue.rectTransform.pivot = new Vector2(0.5f, 1);
        shadeLightnessValue.rectTransform.anchoredPosition = new Vector2(66, -170);
        shadeLightnessValue.rectTransform.sizeDelta = new Vector2(48, 16);

        shadeLightnessSlider = CreateSlider("ShadeLightnessSlider", matObj.transform, -0.25f, 0.25f, 0f, (val) =>
        {
            var lc = app.GetLightingController();
            if (lc != null) lc.SetShadeAdjustments(val, lc.SaturationScale);
            UpdateShadePreviewUI();
        });
        var slsRt = shadeLightnessSlider.GetComponent<RectTransform>();
        slsRt.anchorMin = new Vector2(0.5f, 1); slsRt.anchorMax = new Vector2(0.5f, 1);
        slsRt.pivot = new Vector2(0.5f, 1);
        slsRt.anchoredPosition = new Vector2(0, -190);
        slsRt.sizeDelta = new Vector2(180, 18);

        var satLbl = CreateText("ShadeSatLbl", matObj.transform, "Intensity (Saturation)", 11, TextAnchor.MiddleLeft, TextMuted);
        satLbl.rectTransform.anchorMin = new Vector2(0.5f, 1); satLbl.rectTransform.anchorMax = new Vector2(0.5f, 1);
        satLbl.rectTransform.pivot = new Vector2(0.5f, 1);
        satLbl.rectTransform.anchoredPosition = new Vector2(-24, -214);
        satLbl.rectTransform.sizeDelta = new Vector2(132, 16);

        shadeSaturationValue = CreateText("ShadeSatVal", matObj.transform, "1.00x", 11, TextAnchor.MiddleRight, TextWhite, FontStyle.Bold);
        shadeSaturationValue.rectTransform.anchorMin = new Vector2(0.5f, 1); shadeSaturationValue.rectTransform.anchorMax = new Vector2(0.5f, 1);
        shadeSaturationValue.rectTransform.pivot = new Vector2(0.5f, 1);
        shadeSaturationValue.rectTransform.anchoredPosition = new Vector2(66, -214);
        shadeSaturationValue.rectTransform.sizeDelta = new Vector2(48, 16);

        shadeSaturationSlider = CreateSlider("ShadeSaturationSlider", matObj.transform, 0.4f, 1.4f, 1.0f, (val) =>
        {
            var lc = app.GetLightingController();
            if (lc != null) lc.SetShadeAdjustments(lc.LightnessOffset, val);
            UpdateShadePreviewUI();
        });
        var sssRt = shadeSaturationSlider.GetComponent<RectTransform>();
        sssRt.anchorMin = new Vector2(0.5f, 1); sssRt.anchorMax = new Vector2(0.5f, 1);
        sssRt.pivot = new Vector2(0.5f, 1);
        sssRt.anchoredPosition = new Vector2(0, -234);
        sssRt.sizeDelta = new Vector2(180, 18);

        var resetShadeBtn = CreateButton("ResetShadeBtn", matObj.transform, "Reset Shade", () =>
        {
            var lc = app.GetLightingController();
            if (lc != null) lc.ResetShadeAdjustments();
            UpdateShadePreviewUI();
        }, ButtonNormal, 11);
        var rsbrt = resetShadeBtn.GetComponent<RectTransform>();
        rsbrt.anchorMin = new Vector2(0.5f, 1); rsbrt.anchorMax = new Vector2(0.5f, 1);
        rsbrt.pivot = new Vector2(0.5f, 1);
        rsbrt.anchoredPosition = new Vector2(0, -258);
        rsbrt.sizeDelta = new Vector2(180, 26);

        paintWallButton = CreateButton("PaintWallBtn", matObj.transform, "🖌️ Paint Wall Faces", () =>
        {
            app.SetPaintMode(!app.GetPaintMode());
            ShowToast(app.GetPaintMode() ? "Wall painting active: Click any wall face." : "Wall painting stopped.");
        }, ButtonNormal, 14);
        var pwrt = paintWallButton.GetComponent<RectTransform>();
        pwrt.anchorMin = new Vector2(0.5f, 1); pwrt.anchorMax = new Vector2(0.5f, 1);
        pwrt.pivot = new Vector2(0.5f, 1);
        pwrt.anchoredPosition = new Vector2(0, -296); pwrt.sizeDelta = new Vector2(180, 42);

        var impBtn = CreateButton("ImportOldDeco", matObj.transform, "📂 Import Old Deco", () => { app.SendMessage("Load"); ShowToast("Imported legacy decoration file."); }, ButtonNormal, 13);
        var imprt = impBtn.GetComponent<RectTransform>();
        imprt.anchorMin = new Vector2(0.5f, 1); imprt.anchorMax = new Vector2(0.5f, 1);
        imprt.pivot = new Vector2(0.5f, 1);
        imprt.anchoredPosition = new Vector2(0, -348); imprt.sizeDelta = new Vector2(180, 38);

        UpdateShadePreviewUI();
    }

    void BuildInspectorPanel()
    {
        var panel = CreatePanel("InspectorPanel", canvasObj.transform, BgPanel);
        inspectorPanel = panel.GetComponent<RectTransform>();
        inspectorPanel.anchorMin = new Vector2(1, 0);
        inspectorPanel.anchorMax = new Vector2(1, 1);
        inspectorPanel.pivot = new Vector2(1, 1);
        inspectorPanel.anchoredPosition = new Vector2(0, -50);
        inspectorPanel.sizeDelta = new Vector2(266, -86);

        // Header Bar
        var header = CreatePanel("InspHeader", panel.transform, BgTopBar);
        var hrt = header.GetComponent<RectTransform>();
        hrt.anchorMin = new Vector2(0, 1); hrt.anchorMax = new Vector2(1, 1);
        hrt.pivot = new Vector2(0.5f, 1);
        hrt.anchoredPosition = Vector2.zero;
        hrt.sizeDelta = new Vector2(0, 38);

        var headerTitle = CreateText("InspHeadTitle", header.transform, "📋  INSPECTOR", 13, TextAnchor.MiddleLeft, TextWhite, FontStyle.Bold);
        var thrt = headerTitle.rectTransform;
        thrt.anchorMin = Vector2.zero; thrt.anchorMax = Vector2.one;
        thrt.anchoredPosition = new Vector2(12, 0);
        thrt.sizeDelta = new Vector2(-44, 0);

        var closeBtn = CreateButton("InspCloseBtn", header.transform, "✕", () => app.Deselect(), ButtonNormal, 13);
        var cbrt = closeBtn.GetComponent<RectTransform>();
        cbrt.anchorMin = new Vector2(1, 0.5f); cbrt.anchorMax = new Vector2(1, 0.5f);
        cbrt.pivot = new Vector2(1, 0.5f);
        cbrt.anchoredPosition = new Vector2(-6, 0);
        cbrt.sizeDelta = new Vector2(26, 26);

        // Scrollable Area
        var scrollObj = CreatePanel("InspScrollView", panel.transform, Color.clear);
        var scrt = scrollObj.GetComponent<RectTransform>();
        scrt.anchorMin = new Vector2(0, 0); scrt.anchorMax = new Vector2(1, 1);
        scrt.pivot = new Vector2(0.5f, 1);
        scrt.anchoredPosition = new Vector2(0, -38);
        scrt.sizeDelta = new Vector2(0, -38);

        var scrollRect = scrollObj.AddComponent<ScrollRect>();
        scrollRect.horizontal = false;
        scrollRect.vertical = true;
        scrollRect.scrollSensitivity = 30f;

        var inspScrollbar = CreateScrollbar("InspScrollbar", scrollObj.transform, 10f);
        var sbrt = inspScrollbar.GetComponent<RectTransform>();
        sbrt.anchorMin = new Vector2(1, 0); sbrt.anchorMax = new Vector2(1, 1);
        sbrt.pivot = new Vector2(1, 0.5f);
        sbrt.anchoredPosition = new Vector2(-3, 0);
        sbrt.sizeDelta = new Vector2(10, -6);

        scrollRect.verticalScrollbar = inspScrollbar;
        scrollRect.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.Permanent;

        var viewport = CreatePanel("Viewport", scrollObj.transform, Color.clear);
        var vprt = viewport.GetComponent<RectTransform>();
        vprt.anchorMin = Vector2.zero; vprt.anchorMax = Vector2.one;
        vprt.anchoredPosition = new Vector2(-7, 0);
        vprt.sizeDelta = new Vector2(-16, 0);
        viewport.AddComponent<RectMask2D>();
        scrollRect.viewport = vprt;

        var content = CreatePanel("Content", viewport.transform, Color.clear);
        var crt = content.GetComponent<RectTransform>();
        crt.anchorMin = new Vector2(0, 1); crt.anchorMax = new Vector2(1, 1);
        crt.pivot = new Vector2(0.5f, 1);
        crt.anchoredPosition = Vector2.zero;
        crt.sizeDelta = new Vector2(0, 0);
        scrollRect.content = crt;

        var vlg = content.AddComponent<VerticalLayoutGroup>();
        vlg.spacing = 8;
        vlg.padding = new RectOffset(4, 4, 6, 12);
        vlg.childControlWidth = true;
        vlg.childControlHeight = false;
        vlg.childForceExpandWidth = true;
        vlg.childForceExpandHeight = false;

        var csf = content.AddComponent<ContentSizeFitter>();
        csf.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        // --- BOX 1: ITEM INFO ---
        var boxInfo = CreatePanel("BoxInfo", content.transform, new Color(0.10f, 0.12f, 0.17f, 0.98f));
        var leInfo = boxInfo.AddComponent<LayoutElement>();
        leInfo.preferredHeight = 74f; leInfo.minHeight = 74f;

        inspectorTitle = CreateText("InspTitle", boxInfo.transform, "SELECTED ITEM", 13, TextAnchor.MiddleCenter, TextWhite, FontStyle.Bold);
        inspectorTitle.rectTransform.anchorMin = new Vector2(0, 1); inspectorTitle.rectTransform.anchorMax = new Vector2(1, 1);
        inspectorTitle.rectTransform.pivot = new Vector2(0.5f, 1);
        inspectorTitle.rectTransform.anchoredPosition = new Vector2(0, -6);
        inspectorTitle.rectTransform.sizeDelta = new Vector2(-16, 20);

        inspectorPosText = CreateText("InspPos", boxInfo.transform, "Pos: (0.00, 0.00)", 12, TextAnchor.MiddleLeft, TextMuted);
        inspectorPosText.rectTransform.anchorMin = new Vector2(0, 1); inspectorPosText.rectTransform.anchorMax = new Vector2(1, 1);
        inspectorPosText.rectTransform.pivot = new Vector2(0.5f, 1);
        inspectorPosText.rectTransform.anchoredPosition = new Vector2(12, -28);
        inspectorPosText.rectTransform.sizeDelta = new Vector2(-24, 18);

        inspectorRotText = CreateText("InspRot", boxInfo.transform, "Rot: 0°", 12, TextAnchor.MiddleLeft, TextMuted);
        inspectorRotText.rectTransform.anchorMin = new Vector2(0, 1); inspectorRotText.rectTransform.anchorMax = new Vector2(1, 1);
        inspectorRotText.rectTransform.pivot = new Vector2(0.5f, 1);
        inspectorRotText.rectTransform.anchoredPosition = new Vector2(12, -48);
        inspectorRotText.rectTransform.sizeDelta = new Vector2(-24, 18);

        // --- BOX 2: TRANSFORM & ACTIONS ---
        var boxActions = CreatePanel("BoxActions", content.transform, new Color(0.10f, 0.12f, 0.17f, 0.98f));
        var leAct = boxActions.AddComponent<LayoutElement>();
        leAct.preferredHeight = 188f; leAct.minHeight = 188f;

        var actHeader = CreateText("ActHeader", boxActions.transform, "TRANSFORM & ACTIONS", 11, TextAnchor.MiddleLeft, TextMuted, FontStyle.Bold);
        var ahrt = actHeader.rectTransform;
        ahrt.anchorMin = new Vector2(0, 1); ahrt.anchorMax = new Vector2(1, 1);
        ahrt.pivot = new Vector2(0.5f, 1);
        ahrt.anchoredPosition = new Vector2(12, -6);
        ahrt.sizeDelta = new Vector2(-24, 16);

        // Row 1: Move & Rotate
        var moveBtn = CreateButton("Insp_Move", boxActions.transform, "✥ Move", () => app.StartMovingSelected(), ButtonNormal, 12);
        var mrt = moveBtn.GetComponent<RectTransform>();
        mrt.anchorMin = new Vector2(0.5f, 1); mrt.anchorMax = new Vector2(0.5f, 1);
        mrt.pivot = new Vector2(0.5f, 1);
        mrt.anchoredPosition = new Vector2(-58, -28);
        mrt.sizeDelta = new Vector2(110, 32);

        var rotBtn = CreateButton("Insp_Rot", boxActions.transform, "↻ Rotate", () => app.RotateSelected(), ButtonNormal, 12);
        var rort = rotBtn.GetComponent<RectTransform>();
        rort.anchorMin = new Vector2(0.5f, 1); rort.anchorMax = new Vector2(0.5f, 1);
        rort.pivot = new Vector2(0.5f, 1);
        rort.anchoredPosition = new Vector2(58, -28);
        rort.sizeDelta = new Vector2(110, 32);

        // Row 2: Duplicate & Focus
        var dupBtn = CreateButton("Insp_Dup", boxActions.transform, "📑 Duplicate", () => app.DuplicateSelected(), ButtonNormal, 12);
        var drt = dupBtn.GetComponent<RectTransform>();
        drt.anchorMin = new Vector2(0.5f, 1); drt.anchorMax = new Vector2(0.5f, 1);
        drt.pivot = new Vector2(0.5f, 1);
        drt.anchoredPosition = new Vector2(-58, -64);
        drt.sizeDelta = new Vector2(110, 32);

        var focusBtn = CreateButton("Insp_Focus", boxActions.transform, "🎯 Focus (F)", () => app.FocusOnSelected(), ButtonNormal, 12);
        var frt = focusBtn.GetComponent<RectTransform>();
        frt.anchorMin = new Vector2(0.5f, 1); frt.anchorMax = new Vector2(0.5f, 1);
        frt.pivot = new Vector2(0.5f, 1);
        frt.anchoredPosition = new Vector2(58, -64);
        frt.sizeDelta = new Vector2(110, 32);

        // Row 3: Apply Active Color
        var colorBtn = CreateButton("Insp_Color", boxActions.transform, "🎨 Apply Active Color", () => app.ApplyColorToSelected(), ButtonNormal, 12);
        var crtb = colorBtn.GetComponent<RectTransform>();
        crtb.anchorMin = new Vector2(0.5f, 1); crtb.anchorMax = new Vector2(0.5f, 1);
        crtb.pivot = new Vector2(0.5f, 1);
        crtb.anchoredPosition = new Vector2(0, -102);
        crtb.sizeDelta = new Vector2(226, 32);

        // Row 4: Delete Item
        var delBtn = CreateButton("Insp_Del", boxActions.transform, "🗑️ Delete Item", () => app.DeleteSelected(), ButtonDanger, 12);
        var delrt = delBtn.GetComponent<RectTransform>();
        delrt.anchorMin = new Vector2(0.5f, 1); delrt.anchorMax = new Vector2(0.5f, 1);
        delrt.pivot = new Vector2(0.5f, 1);
        delrt.anchoredPosition = new Vector2(0, -142);
        delrt.sizeDelta = new Vector2(226, 32);

        // --- BOX 3: LIGHT SETTINGS ---
        lightControlsSection = CreatePanel("BoxLights", content.transform, new Color(0.10f, 0.12f, 0.17f, 0.98f));
        var leLight = lightControlsSection.AddComponent<LayoutElement>();
        leLight.preferredHeight = 224f; leLight.minHeight = 224f;

        var lightHeader = CreateText("LightHeader", lightControlsSection.transform, "💡 LIGHT SETTINGS", 11, TextAnchor.MiddleLeft, TextMuted, FontStyle.Bold);
        var lhrt = lightHeader.rectTransform;
        lhrt.anchorMin = new Vector2(0, 1); lhrt.anchorMax = new Vector2(1, 1);
        lhrt.pivot = new Vector2(0.5f, 1);
        lhrt.anchoredPosition = new Vector2(12, -6);
        lhrt.sizeDelta = new Vector2(-24, 16);

        // Sub-box 3A: Power Toggle Box
        var subBoxPower = CreatePanel("SubBox_Power", lightControlsSection.transform, new Color(0.07f, 0.09f, 0.13f, 0.95f));
        var sprt = subBoxPower.GetComponent<RectTransform>();
        sprt.anchorMin = new Vector2(0.5f, 1); sprt.anchorMax = new Vector2(0.5f, 1);
        sprt.pivot = new Vector2(0.5f, 1);
        sprt.anchoredPosition = new Vector2(0, -28);
        sprt.sizeDelta = new Vector2(226, 36);

        lightToggle = subBoxPower.AddComponent<Toggle>();
        var togColors = lightToggle.colors;
        togColors.normalColor = new Color(0.07f, 0.09f, 0.13f, 0.95f);
        togColors.highlightedColor = new Color(0.14f, 0.18f, 0.25f, 1f);
        togColors.pressedColor = ButtonActive;
        lightToggle.colors = togColors;
        lightToggle.targetGraphic = subBoxPower.GetComponent<Image>();

        var pwrLabel = CreateText("PowerLabel", subBoxPower.transform, "💡 Light Power", 13, TextAnchor.MiddleLeft, TextWhite, FontStyle.Bold);
        var plrt = pwrLabel.rectTransform;
        plrt.anchorMin = new Vector2(0, 0.5f); plrt.anchorMax = new Vector2(0, 0.5f);
        plrt.pivot = new Vector2(0, 0.5f);
        plrt.anchoredPosition = new Vector2(10, 0);
        plrt.sizeDelta = new Vector2(120, 24);

        lightStatusBadge = CreateText("PowerBadge", subBoxPower.transform, "● ON", 12, TextAnchor.MiddleRight, new Color(0.35f, 0.85f, 0.45f), FontStyle.Bold);
        var pbrt = lightStatusBadge.rectTransform;
        pbrt.anchorMin = new Vector2(1, 0.5f); pbrt.anchorMax = new Vector2(1, 0.5f);
        pbrt.pivot = new Vector2(1, 0.5f);
        pbrt.anchoredPosition = new Vector2(-10, 0);
        pbrt.sizeDelta = new Vector2(70, 24);

        lightToggle.onValueChanged.AddListener((val) =>
        {
            app.ToggleLightOnSelected();
            var currentSel = app.GetSelectedItem();
            bool curOn = currentSel != null && currentSel.data.enabled;
            if (lightStatusBadge != null)
            {
                lightStatusBadge.text = curOn ? "● ON" : "○ OFF";
                lightStatusBadge.color = curOn ? new Color(0.35f, 0.85f, 0.45f) : TextMuted;
            }
        });

        // Sub-box 3B: Intensity Sub-box
        var subBoxInt = CreatePanel("SubBox_Intensity", lightControlsSection.transform, new Color(0.07f, 0.09f, 0.13f, 0.95f));
        var sirt = subBoxInt.GetComponent<RectTransform>();
        sirt.anchorMin = new Vector2(0.5f, 1); sirt.anchorMax = new Vector2(0.5f, 1);
        sirt.pivot = new Vector2(0.5f, 1);
        sirt.anchoredPosition = new Vector2(0, -70);
        sirt.sizeDelta = new Vector2(226, 66);

        var intHeadLabel = CreateText("IntHead", subBoxInt.transform, "Intensity", 12, TextAnchor.MiddleLeft, TextMuted);
        var ihrt = intHeadLabel.rectTransform;
        ihrt.anchorMin = new Vector2(0, 1); ihrt.anchorMax = new Vector2(0, 1);
        ihrt.pivot = new Vector2(0, 1);
        ihrt.anchoredPosition = new Vector2(10, -6);
        ihrt.sizeDelta = new Vector2(90, 18);

        intensityLabel = CreateText("IntLabel", subBoxInt.transform, "2.0", 12, TextAnchor.MiddleRight, TextWhite, FontStyle.Bold);
        var ilrt = intensityLabel.rectTransform;
        ilrt.anchorMin = new Vector2(1, 1); ilrt.anchorMax = new Vector2(1, 1);
        ilrt.pivot = new Vector2(1, 1);
        ilrt.anchoredPosition = new Vector2(-10, -6);
        ilrt.sizeDelta = new Vector2(90, 18);

        intensitySlider = CreateSlider("IntSlider", subBoxInt.transform, 0f, 10f, 2f, (val) =>
        {
            app.SetLightIntensity(val);
            intensityLabel.text = string.Format("{0:F1}", val);
        });
        var isrt = intensitySlider.GetComponent<RectTransform>();
        isrt.anchorMin = new Vector2(0.5f, 1); isrt.anchorMax = new Vector2(0.5f, 1);
        isrt.pivot = new Vector2(0.5f, 1);
        isrt.anchoredPosition = new Vector2(0, -32);
        isrt.sizeDelta = new Vector2(206, 20);

        // Sub-box 3C: Range Sub-box
        var subBoxRng = CreatePanel("SubBox_Range", lightControlsSection.transform, new Color(0.07f, 0.09f, 0.13f, 0.95f));
        var srrt = subBoxRng.GetComponent<RectTransform>();
        srrt.anchorMin = new Vector2(0.5f, 1); srrt.anchorMax = new Vector2(0.5f, 1);
        srrt.pivot = new Vector2(0.5f, 1);
        srrt.anchoredPosition = new Vector2(0, -144);
        srrt.sizeDelta = new Vector2(226, 66);

        var rngHeadLabel = CreateText("RngHead", subBoxRng.transform, "Range", 12, TextAnchor.MiddleLeft, TextMuted);
        var rhrt = rngHeadLabel.rectTransform;
        rhrt.anchorMin = new Vector2(0, 1); rhrt.anchorMax = new Vector2(0, 1);
        rhrt.pivot = new Vector2(0, 1);
        rhrt.anchoredPosition = new Vector2(10, -6);
        rhrt.sizeDelta = new Vector2(90, 18);

        rangeLabel = CreateText("RngLabel", subBoxRng.transform, "8.0m", 12, TextAnchor.MiddleRight, TextWhite, FontStyle.Bold);
        var rlrt = rangeLabel.rectTransform;
        rlrt.anchorMin = new Vector2(1, 1); rlrt.anchorMax = new Vector2(1, 1);
        rlrt.pivot = new Vector2(1, 1);
        rlrt.anchoredPosition = new Vector2(-10, -6);
        rlrt.sizeDelta = new Vector2(90, 18);

        rangeSlider = CreateSlider("RngSlider", subBoxRng.transform, 1f, 15f, 8f, (val) =>
        {
            app.SetLightRange(val);
            rangeLabel.text = string.Format("{0:F1}m", val);
        });
        var rsrt = rangeSlider.GetComponent<RectTransform>();
        rsrt.anchorMin = new Vector2(0.5f, 1); rsrt.anchorMax = new Vector2(0.5f, 1);
        rsrt.pivot = new Vector2(0.5f, 1);
        rsrt.anchoredPosition = new Vector2(0, -32);
        rsrt.sizeDelta = new Vector2(206, 20);
    }

    Slider CreateSlider(string name, Transform parent, float minVal, float maxVal, float initialVal, Action<float> onValueChanged)
    {
        var obj = CreatePanel(name, parent, new Color(0.16f, 0.20f, 0.28f, 1f));
        var slider = obj.AddComponent<Slider>();
        slider.minValue = minVal;
        slider.maxValue = maxVal;
        slider.value = initialVal;

        var fillArea = CreatePanel("FillArea", obj.transform, Color.clear);
        var fart = fillArea.GetComponent<RectTransform>();
        fart.anchorMin = new Vector2(0, 0.2f); fart.anchorMax = new Vector2(1, 0.8f);
        fart.anchoredPosition = Vector2.zero; fart.sizeDelta = new Vector2(-16, 0);

        var fill = CreatePanel("Fill", fillArea.transform, ButtonActive);
        var frt = fill.GetComponent<RectTransform>();
        frt.sizeDelta = Vector2.zero;
        slider.fillRect = frt;

        var handleArea = CreatePanel("HandleArea", obj.transform, Color.clear);
        var hart = handleArea.GetComponent<RectTransform>();
        hart.anchorMin = Vector2.zero; hart.anchorMax = Vector2.one;
        hart.sizeDelta = new Vector2(-16, 0);

        var handle = CreatePanel("Handle", handleArea.transform, TextWhite);
        var hrt = handle.GetComponent<RectTransform>();
        hrt.sizeDelta = new Vector2(14, 0);
        slider.handleRect = hrt;
        slider.targetGraphic = handle.GetComponent<Image>();

        if (onValueChanged != null) slider.onValueChanged.AddListener(val => onValueChanged(val));
        return slider;
    }

    Scrollbar CreateScrollbar(string name, Transform parent, float width = 10f)
    {
        var barObj = CreatePanel(name, parent, new Color(0.08f, 0.10f, 0.14f, 0.95f));
        var sb = barObj.AddComponent<Scrollbar>();
        sb.direction = Scrollbar.Direction.BottomToTop;

        var areaObj = CreatePanel("SlidingArea", barObj.transform, Color.clear);
        var art = areaObj.GetComponent<RectTransform>();
        art.anchorMin = Vector2.zero; art.anchorMax = Vector2.one;
        art.sizeDelta = new Vector2(-2, -4);
        art.anchoredPosition = Vector2.zero;

        var handleObj = CreatePanel("Handle", areaObj.transform, new Color(0.28f, 0.38f, 0.52f, 1f));
        var hrt = handleObj.GetComponent<RectTransform>();
        hrt.sizeDelta = Vector2.zero;

        sb.handleRect = hrt;
        sb.targetGraphic = handleObj.GetComponent<Image>();

        var colors = sb.colors;
        colors.normalColor = new Color(0.28f, 0.38f, 0.52f, 1f);
        colors.highlightedColor = new Color(0.38f, 0.50f, 0.70f, 1f);
        colors.pressedColor = ButtonActive;
        sb.colors = colors;

        return sb;
    }

    #region Bottom 3D Catalog Tray & Turntable
    void BuildBottomCatalogTray()
    {
        var trayObj = CreatePanel("BottomCatalogTray", canvasObj.transform, new Color(0.09f, 0.11f, 0.16f, 0.98f));
        bottomCatalogTray = trayObj;
        var trt = trayObj.GetComponent<RectTransform>();
        trt.anchorMin = new Vector2(0.5f, 0);
        trt.anchorMax = new Vector2(0.5f, 0);
        trt.pivot = new Vector2(0.5f, 0);
        trt.anchoredPosition = new Vector2(0, 42); // sit right above bottom help bar (36px)
        trt.sizeDelta = new Vector2(740, 210);

        // Header bar in tray
        var headerBar = CreatePanel("TrayHeader", trayObj.transform, new Color(0.13f, 0.16f, 0.22f, 1f));
        var hrt = headerBar.GetComponent<RectTransform>();
        hrt.anchorMin = new Vector2(0, 1); hrt.anchorMax = new Vector2(1, 1);
        hrt.pivot = new Vector2(0.5f, 1);
        hrt.anchoredPosition = Vector2.zero;
        hrt.sizeDelta = new Vector2(0, 32);

        catalogCategoryTitle = CreateText("TrayTitle", headerBar.transform, "SELECT A VARIANT", 12, TextAnchor.MiddleLeft, TextWhite, FontStyle.Bold);
        var thrt = catalogCategoryTitle.rectTransform;
        thrt.anchorMin = new Vector2(0, 0); thrt.anchorMax = new Vector2(0.7f, 1);
        thrt.pivot = new Vector2(0, 0.5f);
        thrt.anchoredPosition = new Vector2(14, 0);
        thrt.sizeDelta = Vector2.zero;

        var tip = CreateText("TrayTip", headerBar.transform, "Keys 1-4: Quick-pick | Esc: Close", 11, TextAnchor.MiddleRight, TextMuted, FontStyle.Normal);
        var tiprt = tip.rectTransform;
        tiprt.anchorMin = new Vector2(0.5f, 0); tiprt.anchorMax = new Vector2(1, 1);
        tiprt.pivot = new Vector2(1, 0.5f);
        tiprt.anchoredPosition = new Vector2(-40, 0);
        tiprt.sizeDelta = Vector2.zero;

        var closeBtn = CreateButton("CloseTrayBtn", headerBar.transform, "✕", () => CloseCatalogTray(), ButtonDanger, 12);
        var crt = closeBtn.GetComponent<RectTransform>();
        crt.anchorMin = new Vector2(1, 0.5f); crt.anchorMax = new Vector2(1, 0.5f);
        crt.pivot = new Vector2(1, 0.5f);
        crt.anchoredPosition = new Vector2(-6, 0);
        crt.sizeDelta = new Vector2(26, 22);

        // Horizontal cards container
        var scrollContainer = CreatePanel("CardsContainer", trayObj.transform, Color.clear);
        catalogCardsContainer = scrollContainer.transform;
        var scrt = scrollContainer.GetComponent<RectTransform>();
        scrt.anchorMin = new Vector2(0, 0);
        scrt.anchorMax = new Vector2(1, 1);
        scrt.pivot = new Vector2(0.5f, 0.5f);
        scrt.anchoredPosition = new Vector2(0, -14);
        scrt.sizeDelta = new Vector2(-20, -42);

        trayObj.SetActive(false);
    }

    void EnsurePreviewStage()
    {
        if (previewStageRoot != null) return;

        previewStageRoot = new GameObject("TurntablePreviewStage");
        previewStageRoot.transform.position = new Vector3(800f, 800f, 800f);

        // Dedicated directional key light for preview models
        var keyLightObj = new GameObject("PreviewKeyLight");
        keyLightObj.transform.SetParent(previewStageRoot.transform, false);
        keyLightObj.transform.localRotation = Quaternion.Euler(40f, -40f, 0f);
        var keyLight = keyLightObj.AddComponent<Light>();
        keyLight.type = LightType.Directional;
        keyLight.intensity = 1.3f;
        keyLight.color = new Color(1f, 0.98f, 0.94f);

        // Soft ambient fill light
        var fillLightObj = new GameObject("PreviewFillLight");
        fillLightObj.transform.SetParent(previewStageRoot.transform, false);
        fillLightObj.transform.localRotation = Quaternion.Euler(20f, 140f, 0f);
        var fillLight = fillLightObj.AddComponent<Light>();
        fillLight.type = LightType.Directional;
        fillLight.intensity = 0.55f;
        fillLight.color = new Color(0.85f, 0.90f, 1.0f);
    }

    public void ToggleCategoryTray(string category)
    {
        if (bottomCatalogTray.activeSelf && activeCategory == category)
        {
            CloseCatalogTray();
        }
        else
        {
            OpenCategoryTray(category);
        }
    }

    public void OpenCategoryTray(string category)
    {
        CloseCatalogTray();
        activeCategory = category;
        bottomCatalogTray.SetActive(true);
        catalogCategoryTitle.text = ("✦ " + category.ToUpper() + " — CHOOSE DESIGN VARIANT").ToUpper();
        EnsurePreviewStage();

        // Highlight active category nav button
        string[] catKeys = { "Sofas", "Beds", "Chairs", "Tables", "Lights", "Carpets", "Wall Decor" };
        for (int i = 0; i < catKeys.Length; i++)
        {
            if (categoryNavButtons != null && i < categoryNavButtons.Length && categoryNavButtons[i] != null)
            {
                var img = categoryNavButtons[i].GetComponent<Image>();
                img.color = (catKeys[i] == category) ? ButtonActive : ButtonNormal;
            }
        }

        var variants = GetVariantsForCategory(category);
        if (variants == null || variants.Count == 0) return;

        int count = variants.Count;
        float cardWidth = 160f;
        float spacing = 14f;
        float totalW = count * cardWidth + (count - 1) * spacing;
        float startX = -totalW * 0.5f + cardWidth * 0.5f;

        // Resize tray dynamically if 3 or 4 cards
        var trayRt = bottomCatalogTray.GetComponent<RectTransform>();
        trayRt.sizeDelta = new Vector2(Mathf.Max(720f, totalW + 40f), 210f);

        for (int i = 0; i < count; i++)
        {
            var v = variants[i];
            float posX = startX + i * (cardWidth + spacing);
            CreateTurntableCard(v, i, posX, cardWidth);
        }
    }

    public void CloseCatalogTray()
    {
        foreach (var c in activeCards)
        {
            if (c.cardObj != null) Destroy(c.cardObj);
            if (c.pedestalRoot != null) Destroy(c.pedestalRoot);
            if (c.renderTexture != null)
            {
                c.renderTexture.Release();
                Destroy(c.renderTexture);
            }
        }
        activeCards.Clear();

        if (bottomCatalogTray != null) bottomCatalogTray.SetActive(false);
        activeCategory = null;

        if (categoryNavButtons != null)
        {
            for (int i = 0; i < categoryNavButtons.Length; i++)
            {
                if (categoryNavButtons[i] != null)
                    categoryNavButtons[i].GetComponent<Image>().color = ButtonNormal;
            }
        }
    }

    void CreateTurntableCard(VariantEntry v, int index, float posX, float cardWidth)
    {
        if (catalogCardsContainer == null && bottomCatalogTray != null)
        {
            var existingContainer = bottomCatalogTray.transform.Find("CardsContainer");
            if (existingContainer != null) catalogCardsContainer = existingContainer;
        }
        Transform parentTransform = catalogCardsContainer != null ? catalogCardsContainer : (bottomCatalogTray != null ? bottomCatalogTray.transform : canvasObj.transform);

        // UI Card Frame (160 x 165)
        var cardObj = CreatePanel("Card_" + v.kind, parentTransform, new Color(0.16f, 0.19f, 0.27f, 1f));
        var crt = cardObj.GetComponent<RectTransform>();
        crt.anchorMin = new Vector2(0.5f, 0.5f);
        crt.anchorMax = new Vector2(0.5f, 0.5f);
        crt.pivot = new Vector2(0.5f, 0.5f);
        crt.anchoredPosition = new Vector2(posX, 0);
        crt.sizeDelta = new Vector2(cardWidth, 165f);

        // Top 70% Area: 3D Turntable RenderTexture (height ~115px)
        var previewArea = CreatePanel("TurntableArea", cardObj.transform, new Color(0.09f, 0.11f, 0.15f, 1f));
        var prt = previewArea.GetComponent<RectTransform>();
        prt.anchorMin = new Vector2(0, 0.30f);
        prt.anchorMax = new Vector2(1, 1);
        prt.pivot = new Vector2(0.5f, 1);
        prt.anchoredPosition = new Vector2(0, -3);
        prt.sizeDelta = new Vector2(-6, -6);

        var rawImgObj = new GameObject("TurntableRawImg");
        rawImgObj.transform.SetParent(previewArea.transform, false);
        var rawRt = rawImgObj.AddComponent<RectTransform>();
        rawRt.anchorMin = Vector2.zero;
        rawRt.anchorMax = Vector2.one;
        rawRt.sizeDelta = Vector2.zero;
        rawRt.anchoredPosition = Vector2.zero;

        var rawImage = rawImgObj.AddComponent<RawImage>();
        var rt = new RenderTexture(150, 105, 16, RenderTextureFormat.ARGB32);
        rt.Create();
        rawImage.texture = rt;

        // Bottom 30% Area: Text Details & Button (height ~50px)
        var nameText = CreateText("ItemName", cardObj.transform, (index + 1) + ". " + v.displayName, 11, TextAnchor.MiddleCenter, TextWhite, FontStyle.Bold);
        var nrt = nameText.rectTransform;
        nrt.anchorMin = new Vector2(0, 0);
        nrt.anchorMax = new Vector2(1, 0.30f);
        nrt.pivot = new Vector2(0.5f, 0.5f);
        nrt.anchoredPosition = new Vector2(0, 7);
        nrt.sizeDelta = new Vector2(-6, 20);

        var dimText = CreateText("ItemDim", cardObj.transform, v.sizeLabel, 10, TextAnchor.MiddleCenter, TextMuted, FontStyle.Normal);
        var drt = dimText.rectTransform;
        drt.anchorMin = new Vector2(0, 0);
        drt.anchorMax = new Vector2(1, 0.30f);
        drt.pivot = new Vector2(0.5f, 0);
        drt.anchoredPosition = new Vector2(0, 3);
        drt.sizeDelta = new Vector2(-6, 14);

        // Click on whole card picks this item
        var btn = cardObj.AddComponent<Button>();
        btn.targetGraphic = cardObj.GetComponent<Image>();
        var cb = btn.colors;
        cb.normalColor = new Color(0.16f, 0.19f, 0.27f, 1f);
        cb.highlightedColor = new Color(0.24f, 0.30f, 0.42f, 1f);
        cb.pressedColor = ButtonActive;
        btn.colors = cb;

        string pickedKind = v.kind;
        btn.onClick.AddListener(() => PickVariant(pickedKind));

        // Offscreen 3D Pedestal & Camera
        EnsurePreviewStage();
        var pedestalRoot = new GameObject("Pedestal_" + v.kind);
        pedestalRoot.transform.SetParent(previewStageRoot.transform, false);
        pedestalRoot.transform.localPosition = new Vector3(index * 6f, 0f, 0f);

        // Mini turntable camera
        var camObj = new GameObject("Cam_" + v.kind);
        camObj.transform.SetParent(pedestalRoot.transform, false);
        camObj.transform.localPosition = new Vector3(0f, 0.95f, -2.1f);
        camObj.transform.localRotation = Quaternion.Euler(22f, 0f, 0f);
        var cam = camObj.AddComponent<Camera>();
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = new Color(0.09f, 0.11f, 0.15f, 1f);
        cam.targetTexture = rt;
        cam.fieldOfView = 34f;
        cam.nearClipPlane = 0.1f;
        cam.farClipPlane = 20f;

        // Preview Model instance spawned via InteriorPrototype
        if (app == null) app = GetComponent<InteriorPrototype>();
        var model = app != null ? app.SpawnPreviewModel(v.kind, pedestalRoot.transform, app.GetCurrentActiveColor()) : null;

        var card = new TurntableCard
        {
            cardObj = cardObj,
            previewModel = model,
            pedestalRoot = pedestalRoot,
            renderTexture = rt,
            previewCam = cam,
            baseSpinSpeed = 22f,
            currentSpinSpeed = 22f,
            variantKind = v.kind
        };

        // Hover effect: speed up rotation on hover
        var trigger = cardObj.AddComponent<EventTrigger>();
        var enterEntry = new EventTrigger.Entry { eventID = EventTriggerType.PointerEnter };
        enterEntry.callback.AddListener((_) => { card.currentSpinSpeed = 75f; });
        trigger.triggers.Add(enterEntry);

        var exitEntry = new EventTrigger.Entry { eventID = EventTriggerType.PointerExit };
        exitEntry.callback.AddListener((_) => { card.currentSpinSpeed = card.baseSpinSpeed; });
        trigger.triggers.Add(exitEntry);

        activeCards.Add(card);
    }

    void PickVariant(string kind)
    {
        CloseCatalogTray();
        app.StartPlacingItem(kind);
    }

    List<VariantEntry> GetVariantsForCategory(string category)
    {
        var list = new List<VariantEntry>();
        switch (category)
        {
            case "Sofas":
                list.Add(new VariantEntry("3-Seater Sofa", "3-Seater Sofa", "2.3m × 0.9m"));
                list.Add(new VariantEntry("L-Sectional Sofa", "L-Sectional", "2.6m × 1.8m"));
                list.Add(new VariantEntry("Loveseat", "Loveseat", "1.5m × 0.9m"));
                list.Add(new VariantEntry("Daybed Lounger", "Daybed Lounger", "2.0m × 0.85m"));
                break;
            case "Beds":
                list.Add(new VariantEntry("Double Bed", "Double Bed", "2.0m × 1.8m"));
                list.Add(new VariantEntry("Single Bed", "Single Bed", "2.0m × 1.1m"));
                list.Add(new VariantEntry("Bunk Bed", "Bunk Bed (2-Tier)", "2.0m × 1.1m × 1.8m"));
                break;
            case "Chairs":
                list.Add(new VariantEntry("Dining Chair", "Dining Chair", "0.55m × 0.55m"));
                list.Add(new VariantEntry("Office Chair", "Office Swivel", "0.65m × 0.65m"));
                list.Add(new VariantEntry("Lounge Armchair", "Lounge Armchair", "0.9m × 0.85m"));
                list.Add(new VariantEntry("Bar Stool", "Bar Stool", "0.45m × 0.45m × 0.85m"));
                break;
            case "Tables":
                list.Add(new VariantEntry("Dining Table", "Dining Table", "1.8m × 0.95m"));
                list.Add(new VariantEntry("Coffee Table", "Coffee Table", "1.2m × 0.65m"));
                list.Add(new VariantEntry("Round Bistro Table", "Round Bistro", "Ø 0.95m"));
                list.Add(new VariantEntry("Office Desk", "Workstation Desk", "1.5m × 0.8m"));
                break;
            case "Lights":
                list.Add(new VariantEntry("Floor lamp", "Tripod Floor Lamp", "Ø 0.55m × 1.7m"));
                list.Add(new VariantEntry("Arc Floor Lamp", "Curved Arc Lamp", "1.3m × 2.0m"));
                list.Add(new VariantEntry("Ceiling light", "Ceiling Pendant", "Ø 0.5m"));
                break;
            case "Carpets":
                list.Add(new VariantEntry("Carpet", "Area Rug (Rect)", "3.0m × 2.0m"));
                list.Add(new VariantEntry("Round carpet", "Round Rug", "Ø 2.4m"));
                list.Add(new VariantEntry("Runner rug", "Hallway Runner", "3.6m × 0.9m"));
                break;
            case "Wall Decor":
                list.Add(new VariantEntry("Painting", "Framed Canvas Art", "1.2m × 0.8m"));
                list.Add(new VariantEntry("Mirror", "Modern Wall Mirror", "0.9m × 1.3m"));
                list.Add(new VariantEntry("Wall clock", "Minimal Wall Clock", "Ø 0.55m"));
                list.Add(new VariantEntry("Wall panel", "Acoustic Slats", "1.4m × 1.8m"));
                break;
        }
        return list;
    }

    void OnDestroy()
    {
        if (app != null)
        {
            app.OnCameraModeChanged -= OnCameraModeChanged;
            app.OnArchitectureRebuilt -= MarkSunlightAuditDirty;
            app.OnSurroundingBuildingSelected -= HandleSurroundingBuildingSelected;
            var ts = app.GetTowerStacker();
            if (ts != null) ts.OnTowerChanged -= OnTowerOrSocietyChanged;
            var soc = app.GetSocietyController();
            if (soc != null) soc.OnSocietyChanged -= MarkSunlightAuditDirty;
            var geo = app.GetGeoContextController();
            if (geo != null)
            {
                geo.OnContextLoaded -= HandleGeoContextLoaded;
                geo.OnOverridesChanged -= MarkSunlightAuditDirty;
            }
        }
        CloseCatalogTray();
        if (previewStageRoot != null) Destroy(previewStageRoot);
    }

    void HandleSurroundingBuildingSelected(OsmBuildingHandle handle)
    {
        selectedGeoBuilding = handle;
    }

    void HandleGeoContextLoaded(GeoContextSummary summary)
    {
        if (summary == null) selectedGeoBuilding = null;
        sunlightAuditDirty = true;
    }

    void OnTowerOrSocietyChanged(int totalFloors, int activeFloorIndex)
    {
        sunlightAuditDirty = true;
    }

    void MarkSunlightAuditDirty()
    {
        sunlightAuditDirty = true;
    }
    #endregion

    void UpdateShadePreviewUI()
    {
        if (app == null) return;
        Color adjusted = app.GetAdjustedActiveColor();
        if (shadePreviewSwatch != null) shadePreviewSwatch.color = adjusted;
        if (shadePreviewLabel != null)
        {
            float lum = 0.299f * adjusted.r + 0.587f * adjusted.g + 0.114f * adjusted.b;
            shadePreviewLabel.color = lum > 0.55f ? new Color(0.10f, 0.12f, 0.16f, 1f) : TextWhite;
            shadePreviewLabel.text = "#" + ColorUtility.ToHtmlStringRGB(adjusted);
        }
        var lc = app.GetLightingController();
        if (lc != null)
        {
            if (shadeLightnessSlider != null) shadeLightnessSlider.SetValueWithoutNotify(lc.LightnessOffset);
            if (shadeLightnessValue != null) shadeLightnessValue.text = string.Format("{0:+0.00;-0.00;+0.00}", lc.LightnessOffset);
            if (shadeSaturationSlider != null) shadeSaturationSlider.SetValueWithoutNotify(lc.SaturationScale);
            if (shadeSaturationValue != null) shadeSaturationValue.text = string.Format("{0:0.00}x", lc.SaturationScale);
        }
    }

    void BuildWalkthroughHudBar()
    {
        var bar = CreatePanel("WalkthroughHudBar", canvasObj.transform, new Color(0.06f, 0.08f, 0.12f, 0.78f));
        walkthroughHudBar = bar.GetComponent<RectTransform>();
        walkthroughHudBar.anchorMin = new Vector2(0.5f, 1);
        walkthroughHudBar.anchorMax = new Vector2(0.5f, 1);
        walkthroughHudBar.pivot = new Vector2(0.5f, 1);
        walkthroughHudBar.anchoredPosition = new Vector2(0, -10);
        walkthroughHudBar.sizeDelta = new Vector2(960, 40);

        var hint = CreateText("WalkthroughHint", bar.transform,
            "WALKTHROUGH | WASD: Walk | Click/Right-Drag: Look | Tab: Free Cursor | [/]: Sun | L: Lights | V / Esc: Exit",
            11, TextAnchor.MiddleLeft, TextWhite, FontStyle.Normal);
        var hrt = hint.rectTransform;
        hrt.anchorMin = new Vector2(0, 0); hrt.anchorMax = new Vector2(1, 1);
        hrt.offsetMin = new Vector2(12, 0);
        hrt.offsetMax = new Vector2(-268, 0);

        var lightsBtn = CreateButton("WalkthroughLightsBtn", bar.transform, "Lights: ON", () =>
        {
            var lc = app.GetLightingController();
            if (lc != null)
            {
                lc.ToggleMasterLights();
                app.CommitProjectState();
            }
        }, ButtonNormal, 11);
        var lrt = lightsBtn.GetComponent<RectTransform>();
        lrt.anchorMin = new Vector2(1, 0.5f); lrt.anchorMax = new Vector2(1, 0.5f);
        lrt.pivot = new Vector2(1, 0.5f);
        lrt.anchoredPosition = new Vector2(-176, 0);
        lrt.sizeDelta = new Vector2(86, 28);
        walkthroughLightsBtnLabel = lightsBtn.GetComponentInChildren<Text>();

        var kelvinBtn = CreateButton("WalkthroughKelvinBtn", bar.transform, "2700K", () =>
        {
            var lc = app.GetLightingController();
            if (lc != null)
            {
                lc.CycleKelvinPreset();
                app.CommitProjectState();
            }
        }, ButtonNormal, 11);
        var krt = kelvinBtn.GetComponent<RectTransform>();
        krt.anchorMin = new Vector2(1, 0.5f); krt.anchorMax = new Vector2(1, 0.5f);
        krt.pivot = new Vector2(1, 0.5f);
        krt.anchoredPosition = new Vector2(-78, 0);
        krt.sizeDelta = new Vector2(92, 28);
        walkthroughKelvinBtnLabel = kelvinBtn.GetComponentInChildren<Text>();

        var exitBtn = CreateButton("WalkthroughExitBtn", bar.transform, "Exit", () => app.ExitWalkthrough(), ButtonDanger, 11);
        var ert = exitBtn.GetComponent<RectTransform>();
        ert.anchorMin = new Vector2(1, 0.5f); ert.anchorMax = new Vector2(1, 0.5f);
        ert.pivot = new Vector2(1, 0.5f);
        ert.anchoredPosition = new Vector2(-10, 0);
        ert.sizeDelta = new Vector2(62, 28);

        walkthroughHudBar.gameObject.SetActive(false);
    }

    void OnCameraModeChanged(InteriorPrototype.CameraMode mode)
    {
        bool wt = mode == InteriorPrototype.CameraMode.Walkthrough;
        bool overview = mode == InteriorPrototype.CameraMode.TowerOverview;
        if (wt || overview) CloseCatalogTray();
        if (topBar != null) topBar.gameObject.SetActive(!wt);
        if (modeSidebar != null) modeSidebar.gameObject.SetActive(!wt);
        if (modeContent != null) modeContent.gameObject.SetActive(!wt);
        if (bottomHelpBar != null) bottomHelpBar.gameObject.SetActive(!wt);
        if (inspectorPanel != null && (wt || overview)) inspectorPanel.gameObject.SetActive(false);
        if (walkthroughHudBar != null) walkthroughHudBar.gameObject.SetActive(wt);
    }

    void BuildBottomHelpBar()
    {
        var bar = CreatePanel("BottomHelpBar", canvasObj.transform, BgTopBar);
        bottomHelpBar = bar.GetComponent<RectTransform>();
        bottomHelpBar.anchorMin = new Vector2(0, 0);
        bottomHelpBar.anchorMax = new Vector2(1, 0);
        bottomHelpBar.pivot = new Vector2(0.5f, 0);
        bottomHelpBar.sizeDelta = new Vector2(0, 36);

        helpText = CreateText("HelpText", bar.transform, "", 13, TextAnchor.MiddleCenter, TextMuted, FontStyle.Normal);
        var hrt = helpText.rectTransform;
        hrt.anchorMin = Vector2.zero; hrt.anchorMax = Vector2.one;
        hrt.sizeDelta = Vector2.zero;
    }

    void BuildToastBanner()
    {
        var toast = CreatePanel("ToastBanner", canvasObj.transform, new Color(0.12f, 0.52f, 0.95f, 0.98f));
        toastBanner = toast.GetComponent<RectTransform>();
        toastBanner.anchorMin = new Vector2(0.5f, 1);
        toastBanner.anchorMax = new Vector2(0.5f, 1);
        toastBanner.pivot = new Vector2(0.5f, 1);
        toastBanner.anchoredPosition = new Vector2(0, -60);
        toastBanner.sizeDelta = new Vector2(340, 38);

        toastText = CreateText("ToastText", toast.transform, "", 14, TextAnchor.MiddleCenter, TextWhite, FontStyle.Bold);
        var trt = toastText.rectTransform;
        trt.anchorMin = Vector2.zero; trt.anchorMax = Vector2.one;
        trt.sizeDelta = Vector2.zero;

        toastBanner.gameObject.SetActive(false);
    }

    public void ShowToast(string message)
    {
        if (toastBanner != null && toastText != null)
        {
            toastText.text = message;
            toastBanner.gameObject.SetActive(true);
            toastTimer = 2.5f;
        }
    }

    void Update()
    {
        HandleSunlightDevHotkeys();

        if (canvasObj == null) return;

        canvasObj.SetActive(app.useUGUI && !app.planEditing);
        if (!app.useUGUI || app.planEditing) return;

        // Toast timer
        if (toastTimer > 0)
        {
            toastTimer -= Time.deltaTime;
            if (toastTimer <= 0) toastBanner.gameObject.SetActive(false);
        }

        // Dirty indicator
        if (dirtyIndicator != null)
        {
            dirtyIndicator.gameObject.SetActive(app.isDirty);
        }

        // Walkthrough HUD quick button labels
        if (app.IsWalkthroughActive)
        {
            var lc = app.GetLightingController();
            if (lc != null)
            {
                if (walkthroughLightsBtnLabel != null)
                    walkthroughLightsBtnLabel.text = lc.MasterLightsOn ? "Lights: ON" : "Lights: OFF";
                if (walkthroughKelvinBtnLabel != null)
                    walkthroughKelvinBtnLabel.text = string.Format("{0:F0}K", lc.ColorTemperatureKelvin);
            }
            if (inspectorPanel != null && inspectorPanel.gameObject.activeSelf)
                inspectorPanel.gameObject.SetActive(false);
            return;
        }

        // Paint button active state
        if (paintWallButton != null)
        {
            paintWallButton.GetComponent<Image>().color = app.GetPaintMode() ? ButtonActive : ButtonNormal;
        }

        // 3D Turntable Spin Animation & Hotkeys
        if (bottomCatalogTray != null && bottomCatalogTray.activeSelf)
        {
            float dt = Time.deltaTime;
            for (int i = 0; i < activeCards.Count; i++)
            {
                var card = activeCards[i];
                if (card.previewModel != null)
                {
                    card.previewModel.transform.Rotate(0f, card.currentSpinSpeed * dt, 0f, Space.World);
                }
            }

            // Hotkeys: Esc closes tray; 1, 2, 3, 4 picks variant quickly
            if (Input.GetKeyDown(KeyCode.Escape))
            {
                CloseCatalogTray();
            }
            else if (Input.GetKeyDown(KeyCode.Alpha1) && activeCards.Count > 0)
            {
                PickVariant(activeCards[0].variantKind);
            }
            else if (Input.GetKeyDown(KeyCode.Alpha2) && activeCards.Count > 1)
            {
                PickVariant(activeCards[1].variantKind);
            }
            else if (Input.GetKeyDown(KeyCode.Alpha3) && activeCards.Count > 2)
            {
                PickVariant(activeCards[2].variantKind);
            }
            else if (Input.GetKeyDown(KeyCode.Alpha4) && activeCards.Count > 3)
            {
                PickVariant(activeCards[3].variantKind);
            }
        }

        // Inspector panel visibility
        var sel = app.GetSelectedItem();
        if (sel != null && !app.IsPlacingOrMoving())
        {
            inspectorPanel.gameObject.SetActive(true);
            inspectorTitle.text = sel.data.kind.ToUpper();
            inspectorPosText.text = string.Format("Pos: ({0:F2}, {1:F2})", sel.data.position.x, sel.data.position.z);
            inspectorRotText.text = string.Format("Rot: {0:F0}°", sel.data.rotation);

            bool isLight = sel.light != null;
            if (lightControlsSection != null)
            {
                lightControlsSection.SetActive(isLight);
                if (isLight)
                {
                    lightToggle.SetIsOnWithoutNotify(sel.data.enabled);
                    if (lightStatusBadge != null)
                    {
                        lightStatusBadge.text = sel.data.enabled ? "● ON" : "○ OFF";
                        lightStatusBadge.color = sel.data.enabled ? new Color(0.35f, 0.85f, 0.45f) : TextMuted;
                    }
                    intensitySlider.SetValueWithoutNotify(sel.data.intensity);
                    intensityLabel.text = string.Format("{0:F1}", sel.data.intensity);
                    rangeSlider.SetValueWithoutNotify(sel.data.range);
                    rangeLabel.text = string.Format("{0:F1}m", sel.data.range);
                }
            }
        }
        else
        {
            inspectorPanel.gameObject.SetActive(false);
        }

        // Bottom Help Bar content
        if (helpText != null)
        {
            if (app.IsPlacingOrMoving())
            {
                helpText.text = app.GetStatusMessage();
            }
            else if (app.GetPaintMode())
            {
                helpText.text = "🖌️ Wall Painting Active: Click any wall face to recolor | Esc: Stop painting";
            }
            else if (sel != null)
            {
                helpText.text = "Selected " + sel.data.kind + " | F: Focus | R: Rotate | Delete: Remove | Esc: Deselect";
            }
            else
            {
                helpText.text = "WASD / Arrows: Pan | Q/E: Rotate view | Right-Drag: Orbit | Middle-Drag: Pan | Scroll: Zoom | Shift: Freehand";
            }
        }
    }

    bool IsInputFieldFocused()
    {
        if (GUIUtility.keyboardControl != 0) return true;
        var es = EventSystem.current;
        if (es != null && es.currentSelectedGameObject != null)
        {
            if (es.currentSelectedGameObject.GetComponent<InputField>() != null) return true;
        }
        return false;
    }

    void HandleSunlightDevHotkeys()
    {
        if (app == null || app.planEditing || app.IsWalkthroughActive || IsInputFieldFocused()) return;

        var sun = app.GetComponent<SunlightController>();
        bool shift = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);

        if (Input.GetKeyDown(KeyCode.LeftBracket) && sun != null)
        {
            if (shift) sun.SetNorthOffset(sun.NorthOffsetDegrees - 15f);
            else sun.StepTimeMinutes(-30f);
            app.CommitProjectState();
        }
        else if (Input.GetKeyDown(KeyCode.RightBracket) && sun != null)
        {
            if (shift) sun.SetNorthOffset(sun.NorthOffsetDegrees + 15f);
            else sun.StepTimeMinutes(30f);
            app.CommitProjectState();
        }
        else if (Input.GetKeyDown(KeyCode.T) && sun != null)
        {
            sun.ToggleAnimation(!sun.IsAnimating);
            ShowToast(sun.IsAnimating ? "Sun timelapse: Playing" : "Sun timelapse: Paused");
        }
        else if (Input.GetKeyDown(KeyCode.C))
        {
            var mode = app.CycleCeilingRenderMode();
            ShowToast("Ceiling: " + mode);
        }
        else if (Input.GetKeyDown(KeyCode.O))
        {
            app.ToggleTowerOverview();
            ShowToast(app.IsTowerOverviewActive ? "Tower Overview" : "Orbit View");
        }
        else if (Input.GetKeyDown(KeyCode.PageUp))
        {
            var ts = app.GetTowerStacker();
            if (ts != null && ts.ActiveFloorIndex < ts.TotalFloors - 1)
            {
                ts.SetActiveFloor(ts.ActiveFloorIndex + 1);
                app.CommitProjectState();
                ShowToast(string.Format("Floor {0} / {1}", ts.ActiveFloorIndex + 1, ts.TotalFloors));
            }
        }
        else if (Input.GetKeyDown(KeyCode.PageDown))
        {
            var ts = app.GetTowerStacker();
            if (ts != null && ts.ActiveFloorIndex > 0)
            {
                ts.SetActiveFloor(ts.ActiveFloorIndex - 1);
                app.CommitProjectState();
                ShowToast(string.Format("Floor {0} / {1}", ts.ActiveFloorIndex + 1, ts.TotalFloors));
            }
        }
    }

    static string FormatDayOfYear(int dayOfYear)
    {
        int clamped = Mathf.Clamp(dayOfYear, 1, 365);
        var dt = new DateTime(2025, 1, 1).AddDays(clamped - 1);
        return dt.ToString("MMM dd");
    }

    static string FormatHours(float hours)
    {
        float h = Mathf.Repeat(hours, 24f);
        int hh = Mathf.FloorToInt(h);
        int mm = Mathf.FloorToInt((h - hh) * 60f);
        return string.Format("{0:00}:{1:00}", hh, mm);
    }

    bool IsSunDevHudVisible()
    {
        if (!showSunDevHud || app == null || app.planEditing) return false;
        if (app.IsWalkthroughActive)
        {
            var wt = app.GetWalkthroughController();
            if (wt != null && wt.IsCursorLocked) return false;
        }
        return app.GetComponent<SunlightController>() != null;
    }

    Rect GetSunDevHudRect()
    {
        if (sunHudCollapsed)
            return new Rect(Screen.width - 92f, Screen.height - 72f, 80f, 24f);
        const float w = 470f;
        const float h = 92f;
        return new Rect(Screen.width - w - 12f, Screen.height - h - 44f, w, h);
    }

    bool IsTowerDevHudVisible()
    {
        if (!showTowerDevHud || app == null || app.planEditing) return false;
        if (app.IsWalkthroughActive)
        {
            var wt = app.GetWalkthroughController();
            if (wt != null && wt.IsCursorLocked) return false;
        }
        return app.GetTowerStacker() != null;
    }

    Rect GetTowerDevHudRect()
    {
        float bottomY = IsSunDevHudVisible() ? (GetSunDevHudRect().y - 8f) : (Screen.height - 44f);
        if (towerHudCollapsed)
            return new Rect(Screen.width - 116f, bottomY - 24f, 104f, 24f);
        const float w = 470f;
        const float h = 122f;
        return new Rect(Screen.width - w - 12f, bottomY - h, w, h);
    }

    bool IsGeoDevHudVisible()
    {
        if (!showGeoDevHud || app == null || app.planEditing) return false;
        if (app.IsWalkthroughActive)
        {
            var wt = app.GetWalkthroughController();
            if (wt != null && wt.IsCursorLocked) return false;
        }
        return app.GetGeoContextController() != null;
    }

    Rect GetGeoDevHudRect()
    {
        float bottomY = IsTowerDevHudVisible()
            ? (GetTowerDevHudRect().y - 8f)
            : (IsSunDevHudVisible() ? (GetSunDevHudRect().y - 8f) : (Screen.height - 44f));
        if (geoHudCollapsed)
            return new Rect(Screen.width - 116f, bottomY - 24f, 104f, 24f);
        const float w = 470f;
        bool hasSelection = selectedGeoBuilding != null && selectedGeoBuilding.gameObject.activeSelf;
        float h = hasSelection ? 176f : 138f;
        return new Rect(Screen.width - w - 12f, bottomY - h, w, h);
    }

    public bool IsPointerOverSunDevHud(Vector2 inputMousePosition)
    {
        bool sunVis = IsSunDevHudVisible();
        bool towerVis = IsTowerDevHudVisible();
        bool geoVis = IsGeoDevHudVisible();
        if (!sunVis && !towerVis && !geoVis) return false;
        if (GUIUtility.hotControl != 0) return true;
        Vector2 guiPos = new Vector2(inputMousePosition.x, Screen.height - inputMousePosition.y);
        if (sunVis && GetSunDevHudRect().Contains(guiPos)) return true;
        if (towerVis && GetTowerDevHudRect().Contains(guiPos)) return true;
        if (geoVis && GetGeoDevHudRect().Contains(guiPos)) return true;
        return false;
    }

    void RefreshCachedSunlightAuditIfNeeded(SunlightController sun, TowerStacker ts, SocietyLayoutController soc)
    {
        if (sun == null || ts == null) return;
        string preset = soc != null ? soc.ActivePreset : "ClearPlot";
        string key = string.Format("{0}|{1}|{2:F2}|{3}|{4}|{5}|{6:F1}",
            ts.TotalFloors, ts.ActiveFloorIndex, ts.FloorToFloorHeight,
            preset, sun.DayOfYear, sun.CityPreset, sun.NorthOffsetDegrees);
        if (!sunlightAuditDirty && key == lastAuditKey) return;

        lastAuditKey = key;
        sunlightAuditDirty = false;
        var audit = SunlightAuditUtility.EvaluateActiveFloorSunlight(
            sun,
            app.GetActivePlan(),
            app.GetRoomWidth(),
            app.GetRoomDepth(),
            ts.ActiveFloorIndex,
            ts.TotalFloors);
        cachedSunlightSummary = audit != null && !string.IsNullOrEmpty(audit.summaryText)
            ? audit.summaryText
            : "Sunlight audit unavailable";
    }

    void OnGUI()
    {
        bool sunVis = IsSunDevHudVisible();
        bool towerVis = IsTowerDevHudVisible();
        bool geoVis = IsGeoDevHudVisible();
        if (!sunVis && !towerVis && !geoVis) return;

        var sun = app.GetComponent<SunlightController>();
        if (sunVis && sun != null)
        {
            DrawSunDevHud(sun);
        }
        if (towerVis)
        {
            DrawTowerSocietyDevHud(sun);
        }
        if (geoVis)
        {
            DrawGeoDevHud();
        }
    }

    void DrawSunDevHud(SunlightController sun)
    {
        Rect area = GetSunDevHudRect();

        if (sunHudCollapsed)
        {
            if (GUI.Button(area, "+ Sun"))
            {
                sunHudCollapsed = false;
            }
            return;
        }

        GUILayout.BeginArea(area, GUI.skin.box);

        var cur = sun.CurrentSun;
        GUILayout.BeginHorizontal();
        GUILayout.Label(string.Format("{0} | {1} | {2} | Elev: {3:F0}° Az: {4:F0}° | N: {5:F0}° | Ceil: {6}",
            sun.CityPreset, FormatDayOfYear(sun.DayOfYear), FormatHours(sun.TimeOfDayHours),
            cur.elevationDeg, cur.azimuthDeg, sun.NorthOffsetDegrees, app.GetCeilingRenderMode()));
        if (GUILayout.Button("-", GUILayout.Width(22f))) sunHudCollapsed = true;
        GUILayout.EndHorizontal();

        GUILayout.BeginHorizontal();
        GUILayout.Label("Time", GUILayout.Width(34f));
        float newTime = GUILayout.HorizontalSlider(sun.TimeOfDayHours, 5.0f, 19.5f);
        if (Mathf.Abs(newTime - sun.TimeOfDayHours) > 0.005f)
        {
            sun.SetTimeOfDay(newTime);
            sunSliderDragging = true;
        }
        if (sunSliderDragging && Event.current.type == EventType.MouseUp)
        {
            sunSliderDragging = false;
            app.CommitProjectState();
        }
        GUILayout.EndHorizontal();

        GUILayout.BeginHorizontal();
        if (GUILayout.Button("Summer")) { sun.SetSeasonPreset("Summer"); app.CommitProjectState(); }
        if (GUILayout.Button("Equinox")) { sun.SetSeasonPreset("Equinox"); app.CommitProjectState(); }
        if (GUILayout.Button("Winter")) { sun.SetSeasonPreset("Winter"); app.CommitProjectState(); }
        if (GUILayout.Button("City")) { sun.CycleCityPreset(); app.CommitProjectState(); }
        if (GUILayout.Button("N-15°")) { sun.SetNorthOffset(sun.NorthOffsetDegrees - 15f); app.CommitProjectState(); }
        if (GUILayout.Button("N+15°")) { sun.SetNorthOffset(sun.NorthOffsetDegrees + 15f); app.CommitProjectState(); }
        if (GUILayout.Button(sun.IsAnimating ? "Pause" : "Play")) { sun.ToggleAnimation(!sun.IsAnimating); }
        if (GUILayout.Button("Ceil")) { app.CycleCeilingRenderMode(); }
        GUILayout.EndHorizontal();

        GUILayout.EndArea();
    }

    void DrawTowerSocietyDevHud(SunlightController sun)
    {
        var ts = app.GetTowerStacker();
        if (ts == null) return;
        var soc = app.GetSocietyController();

        Rect area = GetTowerDevHudRect();
        if (towerHudCollapsed)
        {
            if (GUI.Button(area, "+ Tower"))
            {
                towerHudCollapsed = false;
            }
            return;
        }

        RefreshCachedSunlightAuditIfNeeded(sun, ts, soc);

        GUILayout.BeginArea(area, GUI.skin.box);

        GUILayout.BeginHorizontal();
        GUILayout.Label(string.Format("Tower & Society | Floor {0}/{1}", ts.ActiveFloorIndex + 1, ts.TotalFloors));
        if (GUILayout.Button("1", GUILayout.Width(28f))) { ts.SetTotalFloors(1); app.CommitProjectState(); }
        if (GUILayout.Button("10", GUILayout.Width(30f))) { ts.SetTotalFloors(10); app.CommitProjectState(); }
        if (GUILayout.Button("25", GUILayout.Width(30f))) { ts.SetTotalFloors(25); app.CommitProjectState(); }
        if (GUILayout.Button("40", GUILayout.Width(30f))) { ts.SetTotalFloors(40); app.CommitProjectState(); }
        if (GUILayout.Button("-", GUILayout.Width(22f))) towerHudCollapsed = true;
        GUILayout.EndHorizontal();

        GUILayout.BeginHorizontal();
        GUILayout.Label("Floors", GUILayout.Width(42f));
        int newTotal = Mathf.RoundToInt(GUILayout.HorizontalSlider(ts.TotalFloors, TowerStacker.MinFloors, TowerStacker.MaxFloors, GUILayout.Width(135f)));
        if (newTotal != ts.TotalFloors)
        {
            ts.SetTotalFloors(newTotal);
            towerSliderDragging = true;
        }
        GUILayout.Label("Active", GUILayout.Width(42f));
        int curFloor1 = ts.ActiveFloorIndex + 1;
        int newFloor1 = Mathf.RoundToInt(GUILayout.HorizontalSlider(curFloor1, 1, Mathf.Max(1, ts.TotalFloors)));
        if (newFloor1 != curFloor1)
        {
            ts.SetActiveFloor(newFloor1 - 1);
            towerSliderDragging = true;
        }
        if (towerSliderDragging && Event.current.type == EventType.MouseUp)
        {
            towerSliderDragging = false;
            app.CommitProjectState();
        }
        GUILayout.EndHorizontal();

        GUILayout.BeginHorizontal();
        string presetLabel = soc != null ? soc.ActivePreset : "ClearPlot";
        if (GUILayout.Button("Society: " + presetLabel) && soc != null)
        {
            soc.CycleSocietyPreset();
            app.CommitProjectState();
        }
        if (GUILayout.Button(app.IsTowerOverviewActive ? "Exit Tower View (O)" : "Tower View (O)", GUILayout.Width(145f)))
        {
            app.ToggleTowerOverview();
        }
        GUILayout.EndHorizontal();

        GUILayout.Label(cachedSunlightSummary);

        GUILayout.EndArea();
    }

    void DrawGeoDevHud()
    {
        var geo = app.GetGeoContextController();
        if (geo == null) return;

        Rect area = GetGeoDevHudRect();
        if (geoHudCollapsed)
        {
            if (GUI.Button(area, "+ 250m Map"))
            {
                geoHudCollapsed = false;
            }
            return;
        }

        GUILayout.BeginArea(area, GUI.skin.box);

        GUILayout.BeginHorizontal();
        GUILayout.Label(geo.IsGeoActive
            ? string.Format("Location & {0:F0}m Map | {1}", geo.CurrentRadiusMeters, geo.CurrentLabel)
            : "Location & 250m Map");
        if (GUILayout.Button("-", GUILayout.Width(22f))) geoHudCollapsed = true;
        GUILayout.EndHorizontal();

        GUILayout.BeginHorizontal();
        geoQueryInput = GUILayout.TextField(geoQueryInput ?? "");
        if (GUILayout.Button("Load", GUILayout.Width(52f)))
        {
            geo.LoadLocationFromInput(geoQueryInput, geoSelectedRadius);
            app.CommitProjectState();
        }
        GUILayout.EndHorizontal();

        GUILayout.BeginHorizontal();
        if (GUILayout.Button("Pune Sample"))
        {
            geo.LoadOfflineSample("PuneBaner");
            app.CommitProjectState();
        }
        if (GUILayout.Button("Bengaluru Sample"))
        {
            geo.LoadOfflineSample("BengaluruWhitefield");
            app.CommitProjectState();
        }
        if (GUILayout.Button("Clear", GUILayout.Width(54f)))
        {
            geo.ClearGeoContext();
            app.CommitProjectState();
        }
        GUILayout.EndHorizontal();

        GUILayout.BeginHorizontal();
        DrawRadiusPresetButton(geo, 100f);
        DrawRadiusPresetButton(geo, 200f);
        DrawRadiusPresetButton(geo, 250f);
        DrawRadiusPresetButton(geo, 300f);
        GUILayout.Space(6f);
        DrawMapStyleButton(geo, MapTileGroundBuilder.StyleCleanMap);
        DrawMapStyleButton(geo, MapTileGroundBuilder.StyleSatellite);
        DrawMapStyleButton(geo, MapTileGroundBuilder.StyleClayOnly);
        GUILayout.EndHorizontal();

        GUILayout.Label(geo.LastStatus);

        if (selectedGeoBuilding != null && selectedGeoBuilding.gameObject.activeSelf)
        {
            GUILayout.BeginHorizontal();
            string tag = selectedGeoBuilding.isOverridden
                ? " [Edited]"
                : (selectedGeoBuilding.isHeightEstimated ? " [Est]" : "");
            GUILayout.Label(selectedGeoBuilding.displayName + tag);
            if (GUILayout.Button("-1F", GUILayout.Width(34f)))
            {
                geo.SetBuildingFloorsOverride(selectedGeoBuilding.osmId, selectedGeoBuilding.floors - 1);
                app.CommitProjectState();
            }
            if (GUILayout.Button("+1F", GUILayout.Width(34f)))
            {
                geo.SetBuildingFloorsOverride(selectedGeoBuilding.osmId, selectedGeoBuilding.floors + 1);
                app.CommitProjectState();
            }
            if (GUILayout.Button("+5F", GUILayout.Width(36f)))
            {
                geo.SetBuildingFloorsOverride(selectedGeoBuilding.osmId, selectedGeoBuilding.floors + 5);
                app.CommitProjectState();
            }
            if (GUILayout.Button("Hide Building", GUILayout.Width(90f)))
            {
                geo.SetBuildingHidden(selectedGeoBuilding.osmId, true);
                selectedGeoBuilding = null;
                app.CommitProjectState();
            }
            GUILayout.EndHorizontal();
        }

        GUILayout.EndArea();
    }

    void DrawRadiusPresetButton(GeoContextController geo, float radius)
    {
        string text = Mathf.Approximately(geoSelectedRadius, radius)
            ? $"[{radius:F0}m]"
            : $"{radius:F0}m";
        if (GUILayout.Button(text, GUILayout.Width(48f)))
        {
            geoSelectedRadius = radius;
            if (geo.IsGeoActive && !GeoContextController.IsOfflineSampleName(geo.CurrentLabel))
            {
                geo.LoadLocation(geo.CurrentLat, geo.CurrentLon, geoSelectedRadius, geo.CurrentLabel, false);
                app.CommitProjectState();
            }
        }
    }

    void DrawMapStyleButton(GeoContextController geo, string style)
    {
        bool active = string.Equals(geo.CurrentMapStyle, style, StringComparison.OrdinalIgnoreCase);
        string text = active ? $"[{style}]" : style;
        if (GUILayout.Button(text))
        {
            geo.SetMapGroundStyle(style);
            app.CommitProjectState();
        }
    }
}

```

---

## 11. Assets/Scripts/FloorPlanEditor.cs
```csharp
using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;

[RequireComponent(typeof(InteriorPrototype))]
public class FloorPlanEditor : MonoBehaviour
{
    [Serializable] public class Opening { public string id = Guid.NewGuid().ToString("N"); public float center, width = .9f, height = 2.1f, sill; }
    [Serializable] public class Wall { public string id = Guid.NewGuid().ToString("N"); public Vector2 a, b; public List<Opening> openings = new List<Opening>(); }
    [Serializable]
    public class FloorArea
    {
        public string id = Guid.NewGuid().ToString("N");
        public string type = "Interior"; // "Interior", "Balcony", "Terrace", "Patio"
        public Rect rect; // Center + size in plan coordinates (x, y, width, height)
        public float elevation = 0f;
        public float slabThickness = 0.2f;
        public Color finishColor = new Color(.56f, .44f, .32f);
    }
    [Serializable]
    public class RailingData
    {
        public string id = Guid.NewGuid().ToString("N");
        public string style = "Vertical bars"; // "Vertical bars", "Horizontal bars", "Glass"
        public bool hasLeft = true;
        public bool hasFront = true;
        public bool hasRight = true;
        public float height = 1.05f;
    }
    [Serializable]
    public class BalconyData
    {
        public string id = Guid.NewGuid().ToString("N");
        public string hostWallId;
        public float offsetAlongWall;
        public float width = 3.0f;
        public float depth = 1.8f;
        public float slabThickness = 0.2f;
        public float elevation = 0f;
        public int outwardSign = 1; // 1 or -1
        public RailingData railing = new RailingData();
        public string floorAreaId;
    }
    [Serializable]
    public class Plan
    {
        public int version = 2;
        public float width = 8, depth = 6, height = 2.8f, thickness = .15f;
        public List<Wall> walls = new List<Wall>();
        public List<FloorArea> floorAreas = new List<FloorArea>();
        public List<BalconyData> balconies = new List<BalconyData>();
    }
    public Plan plan = new Plan();
    InteriorPrototype app;
    Texture2D image;
    string imagePath = "", known = "1.0", wallHeight = "2.8", status = "Load an image, then calibrate its scale.";
    string mode = "Wall";
    float metresPerPixel = .01f;
    Vector2? first;
    int selected = -1;
    bool editing, calibrated;
    Rect canvas, imageRect;
    Vector2? calibrationEnd;
    Vector2 panelScroll;

    // Balcony interactive drawing
    int balconyStartWallIdx = -1;
    float balconyStartAlong = 0f;
    Vector2? balconyStartPt;

    // Modern uGUI References & Themes
    GameObject planCanvasObj;
    InputField imagePathInput;
    Text blueprintStatusText;
    InputField knownDistanceInput;
    Slider knownDistanceSlider;
    InputField wallHeightInput;
    Slider wallHeightSlider;
    Text scaleStatusText;
    Text dimensionsText;
    Text statusText;
    Text selectedWallText;
    GameObject selectedWallSection;
    Transform wallListContent;
    List<GameObject> wallListItems = new List<GameObject>();
    int lastWallCount = -1, lastSelected = -2;

    Button btnWallMode;
    Button btnSelectMode;
    Button btnDoorMode;
    Button btnWindowMode;
    Button btnBalconyMode;
    Button btnCalibrateMode;
    Button btnGenerate;

    static readonly Color BgTopBar = new Color(0.08f, 0.10f, 0.14f, 0.98f);
    static readonly Color BgSidebar = new Color(0.11f, 0.13f, 0.18f, 0.98f);
    static readonly Color BgPanel = new Color(0.14f, 0.17f, 0.23f, 0.98f);
    static readonly Color ButtonNormal = new Color(0.20f, 0.25f, 0.35f, 1f);
    static readonly Color ButtonActive = new Color(0.16f, 0.55f, 0.92f, 1f);
    static readonly Color ButtonSuccess = new Color(0.16f, 0.62f, 0.36f, 1f);
    static readonly Color ButtonDanger = new Color(0.85f, 0.24f, 0.24f, 1f);
    static readonly Color TextWhite = new Color(0.96f, 0.98f, 1f, 1f);
    static readonly Color TextMuted = new Color(0.70f, 0.76f, 0.84f, 1f);

    Font uiFont;

    string LayoutPath => Path.Combine(Application.persistentDataPath, "floor-layout.json");

    void Start()
    {
        app = GetComponent<InteriorPrototype>();
        EnsureFont();
        EnsureEventSystem();
    }

    void EnsureFont()
    {
        if (uiFont == null)
        {
            uiFont = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            if (uiFont == null) uiFont = Resources.GetBuiltinResource<Font>("Arial.ttf");
        }
    }

    void EnsureEventSystem()
    {
        if (EventSystem.current == null)
        {
            var es = new GameObject("EventSystem");
            es.AddComponent<EventSystem>();
            es.AddComponent<StandaloneInputModule>();
        }
    }

    void OnDestroy()
    {
        if (image != null) Destroy(image);
        if (planCanvasObj != null) Destroy(planCanvasObj);
        if (app != null) app.planEditing = false;
        foreach (var g in wallListItems) if (g != null) Destroy(g);
        wallListItems.Clear();
    }

    public void OpenEditor()
    {
        editing = true;
        if (app != null) app.planEditing = true;
        first = null;
        calibrationEnd = null;
        selected = -1;
        lastWallCount = -1;
        if (app != null && app.useUGUI)
        {
            if (planCanvasObj == null) BuildPlanUI();
            if (planCanvasObj != null) planCanvasObj.SetActive(true);

            if (string.IsNullOrEmpty(imagePath))
            {
                string sample = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "sample_floorplan.png"));
                if (File.Exists(sample)) imagePath = sample;
            }

            if (wallHeightInput != null) wallHeightInput.text = wallHeight;
            if (wallHeightSlider != null && float.TryParse(wallHeight, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float wh)) wallHeightSlider.SetValueWithoutNotify(wh);
            if (knownDistanceInput != null) knownDistanceInput.text = known;
            if (knownDistanceSlider != null && float.TryParse(known, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float kd)) knownDistanceSlider.SetValueWithoutNotify(kd);
            if (imagePathInput != null) imagePathInput.text = imagePath;
        }
    }

    public void CloseEditor()
    {
        editing = false;
        if (app != null) app.planEditing = false;
        first = null;
        calibrationEnd = null;
        selected = -1;
        balconyStartWallIdx = -1;
        balconyStartAlong = 0f;
        balconyStartPt = null;
        if (planCanvasObj != null) planCanvasObj.SetActive(false);
    }

    void OnBrowseClicked()
    {
        string p = "";
#if UNITY_EDITOR
        p = UnityEditor.EditorUtility.OpenFilePanel("Select Floor Plan Image", "", "");
#else
        p = OpenFileDialogStandalone();
#endif
        if (!string.IsNullOrEmpty(p))
        {
            imagePath = p;
            if (imagePathInput != null) imagePathInput.text = p;
            LoadImage(p);
        }
    }

    string OpenFileDialogStandalone()
    {
        try
        {
            var psi = new System.Diagnostics.ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = "-NoProfile -Command \"Add-Type -AssemblyName System.Windows.Forms; $f = New-Object System.Windows.Forms.OpenFileDialog; $f.Filter = 'Images (*.png;*.jpg;*.jpeg)|*.png;*.jpg;*.jpeg|All files (*.*)|*.*'; $f.Title = 'Select Floor Plan Image'; if ($f.ShowDialog() -eq 'OK') { Write-Output $f.FileName }\"",
                RedirectStandardOutput = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            using (var proc = System.Diagnostics.Process.Start(psi))
            {
                string output = proc.StandardOutput.ReadToEnd().Trim();
                proc.WaitForExit();
                return output;
            }
        }
        catch { return ""; }
    }

    void LoadSampleBlueprint()
    {
        string[] candidates = {
            Path.Combine(Application.dataPath, "..", "sample_floorplan.png"),
            Path.Combine(Directory.GetCurrentDirectory(), "sample_floorplan.png"),
            Path.Combine(Application.dataPath, "sample_floorplan.png"),
            Path.Combine(Application.persistentDataPath, "sample_floorplan.png"),
            "sample_floorplan.png"
        };
        foreach (var c in candidates)
        {
            try
            {
                string full = Path.GetFullPath(c);
                if (File.Exists(full))
                {
                    if (imagePathInput != null) imagePathInput.text = full;
                    LoadImage(full);
                    return;
                }
            }
            catch { }
        }
        status = "sample_floorplan.png not found in project root.";
        if (blueprintStatusText != null) { blueprintStatusText.text = "⚠️ sample_floorplan.png not found."; blueprintStatusText.color = new Color(1f, 0.4f, 0.4f); }
    }

    void LoadImage(string path)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                if (imagePathInput != null && !string.IsNullOrWhiteSpace(imagePathInput.text))
                    path = imagePathInput.text;
            }
            path = (path ?? "").Trim().Trim('"').Trim('\'');
            if (string.IsNullOrEmpty(path))
            {
                status = "Enter or browse a blueprint file path.";
                if (blueprintStatusText != null) { blueprintStatusText.text = "⚠️ Enter or browse a file path."; blueprintStatusText.color = new Color(1f, 0.4f, 0.4f); }
                return;
            }

            if (!File.Exists(path))
            {
                string c1 = Path.Combine(Directory.GetCurrentDirectory(), path);
                string c2 = Path.Combine(Application.dataPath, "..", path);
                if (File.Exists(c1)) path = Path.GetFullPath(c1);
                else if (File.Exists(c2)) path = Path.GetFullPath(c2);
            }

            if (!File.Exists(path))
            {
                status = "Image file not found: " + path;
                if (blueprintStatusText != null) { blueprintStatusText.text = "⚠️ File not found: " + Path.GetFileName(path); blueprintStatusText.color = new Color(1f, 0.4f, 0.4f); }
                return;
            }

            byte[] bytes = File.ReadAllBytes(path);
            var texture = new Texture2D(2, 2);
            if (!texture.LoadImage(bytes)) { Destroy(texture); throw new Exception("Unsupported image format. Choose PNG or JPG."); }
            if (image != null) Destroy(image);
            image = texture;
            imagePath = path;
            if (imagePathInput != null) imagePathInput.text = path;
            plan = new Plan();
            selected = -1;
            first = null;
            calibrationEnd = null;
            calibrated = false;
            mode = "Calibrate";
            lastWallCount = -1;
            status = "Blueprint loaded (" + texture.width + "×" + texture.height + "px). Pick 2 points to calibrate scale.";
            if (blueprintStatusText != null)
            {
                blueprintStatusText.text = "✓ Loaded: " + Path.GetFileName(path) + " (" + texture.width + "×" + texture.height + "px)";
                blueprintStatusText.color = new Color(0.2f, 0.95f, 0.4f);
            }
        }
        catch (Exception e)
        {
            status = "Image load failed: " + e.Message;
            if (blueprintStatusText != null) { blueprintStatusText.text = "⚠️ Load failed: " + e.Message; blueprintStatusText.color = new Color(1f, 0.4f, 0.4f); }
        }
    }

    Vector2 Pixel(Vector2 screen) => new Vector2((screen.x - imageRect.x) / imageRect.width * image.width, (screen.y - imageRect.y) / imageRect.height * image.height);
    Vector2 World(Vector2 pixel) => new Vector2((pixel.x - image.width / 2f) * metresPerPixel, (image.height / 2f - pixel.y) * metresPerPixel);
    Vector2 ScreenPoint(Vector2 world) => new Vector2(imageRect.center.x + world.x / metresPerPixel / image.width * imageRect.width, imageRect.center.y - world.y / metresPerPixel / image.height * imageRect.height);

    Vector2 Snap(Vector2 world)
    {
        foreach (var w in plan.walls)
        {
            if (Vector2.Distance(world, w.a) < .18f) return w.a;
            if (Vector2.Distance(world, w.b) < .18f) return w.b;
        }
        return new Vector2(Mathf.Round(world.x * 20) / 20, Mathf.Round(world.y * 20) / 20);
    }

    void Line(Vector2 a, Vector2 b, Color color, float thickness)
    {
        var matrix = GUI.matrix;
        var old = GUI.color;
        GUI.color = color;
        GUIUtility.RotateAroundPivot(Mathf.Atan2(b.y - a.y, b.x - a.x) * Mathf.Rad2Deg, a);
        GUI.DrawTexture(new Rect(a.x, a.y - thickness / 2, Vector2.Distance(a, b), thickness), Texture2D.whiteTexture);
        GUI.matrix = matrix;
        GUI.color = old;
    }

    void Dot(Vector2 p, Color color, float size = 8f)
    {
        var old = GUI.color;
        GUI.color = color;
        GUI.DrawTexture(new Rect(p.x - size / 2, p.y - size / 2, size, size), Texture2D.whiteTexture);
        GUI.color = old;
    }

    void Click(Vector2 point)
    {
        if (mode == "Calibrate")
        {
            if (!first.HasValue || calibrationEnd.HasValue) { first = Pixel(point); calibrationEnd = null; }
            else calibrationEnd = Pixel(point);
            return;
        }
        if (!calibrated) { status = "Calibrate the image first."; return; }
        Vector2 p = Snap(World(Pixel(point)));
        if (mode == "Wall")
        {
            if (!first.HasValue) { first = p; return; }
            if (Vector2.Distance(first.Value, p) < .1f) return;
            plan.walls.Add(new Wall { a = first.Value, b = p });
            selected = plan.walls.Count - 1;
            first = p;
            lastWallCount = -1;
            status = "Wall added. Continue clicking or press Escape to finish the chain.";
            return;
        }
        Vector2 raw = World(Pixel(point));
        if (mode == "Balcony")
        {
            if (balconyStartWallIdx < 0)
            {
                // First click must be near a wall to select host wall and start point
                float best = .4f;
                int wallIdx = -1;
                float along = 0;
                for (int i = 0; i < plan.walls.Count; i++)
                {
                    var w = plan.walls[i];
                    var d = w.b - w.a;
                    float t = Mathf.Clamp01(Vector2.Dot(raw - w.a, d) / d.sqrMagnitude);
                    float distance = Vector2.Distance(raw, w.a + t * d);
                    if (distance < best) { best = distance; wallIdx = i; along = t * d.magnitude; }
                }
                if (wallIdx < 0) { status = "Click on a host wall to start drawing balcony."; return; }

                balconyStartWallIdx = wallIdx;
                balconyStartAlong = along;
                var host = plan.walls[wallIdx];
                Vector2 dir = (host.b - host.a).normalized;
                balconyStartPt = host.a + dir * along;
                selected = wallIdx;
                status = string.Format("Balcony corner 1 anchored on Wall #{0}. Move mouse diagonally and click corner 2.", wallIdx + 1);
                return;
            }
            else
            {
                // Second click: mouse anywhere in 2D space defines diagonal corner
                var host = plan.walls[balconyStartWallIdx];
                Vector2 d = host.b - host.a;
                float wallLen = d.magnitude;
                Vector2 wallDir = d.normalized;
                Vector2 leftNormal = new Vector2(-wallDir.y, wallDir.x);

                // Projection along wall
                float along = Vector2.Dot(raw - host.a, wallDir);
                float curAlong = Mathf.Clamp(along, 0f, wallLen);
                float p1 = Mathf.Min(balconyStartAlong, curAlong);
                float p2 = Mathf.Max(balconyStartAlong, curAlong);
                float balcWidth = p2 - p1;

                if (balcWidth < 0.4f)
                {
                    status = "Balcony span along wall too short (minimum 0.4m). Click another point.";
                    return;
                }

                // Perpendicular projection for independent depth
                float perpDist = Vector2.Dot(raw - host.a, leftNormal);
                float balcDepth = Mathf.Abs(perpDist);
                if (balcDepth < 0.4f)
                {
                    status = "Balcony depth too shallow (minimum 0.4m). Move further out from wall.";
                    return;
                }

                int sign = (perpDist >= 0) ? 1 : -1;

                if (plan.balconies == null) plan.balconies = new List<BalconyData>();

                var balc = new BalconyData
                {
                    id = Guid.NewGuid().ToString("N"),
                    hostWallId = host.id,
                    offsetAlongWall = p1,
                    width = balcWidth,
                    depth = balcDepth,
                    elevation = 0f,
                    slabThickness = 0.2f,
                    outwardSign = sign,
                    railing = new RailingData { style = "Vertical bars", hasLeft = true, hasFront = true, hasRight = true, height = 1.05f }
                };
                plan.balconies.Add(balc);

                balconyStartWallIdx = -1;
                balconyStartAlong = 0f;
                balconyStartPt = null;
                lastWallCount = -1;
                status = string.Format("Balcony created ({0:F1}m span × {1:F1}m depth). You can now place doors/windows wherever desired.", balcWidth, balcDepth);
                return;
            }
        }

        float bestWall = .3f;
        selected = -1;
        float wallAlong = 0;
        for (int i = 0; i < plan.walls.Count; i++)
        {
            var w = plan.walls[i];
            var d = w.b - w.a;
            float t = Mathf.Clamp01(Vector2.Dot(raw - w.a, d) / d.sqrMagnitude);
            float distance = Vector2.Distance(raw, w.a + t * d);
            if (distance < bestWall) { bestWall = distance; selected = i; wallAlong = t * d.magnitude; }
        }
        if (selected < 0) { status = "Click closer to a wall."; return; }
        if (mode == "Door" || mode == "Window")
        {
            var w = plan.walls[selected];
            var o = new Opening { center = wallAlong, width = mode == "Door" ? .9f : 1.2f, height = mode == "Door" ? 2.1f : 1.2f, sill = mode == "Door" ? 0 : 1 };
            if (o.center - o.width / 2 < 0 || o.center + o.width / 2 > (w.b - w.a).magnitude || o.sill + o.height > plan.height) { status = "Opening does not fit this wall."; return; }
            foreach (var other in w.openings)
                if (Mathf.Abs(other.center - o.center) < (other.width + o.width) / 2 + .05f) { status = "Opening overlaps an existing opening."; return; }
            w.openings.Add(o);
            lastWallCount = -1;
            status = "Opening added. Orange = door; cyan = window.";
        }
    }

    void Calibrate()
    {
        if (!first.HasValue || !calibrationEnd.HasValue) { status = "Select two calibration points first."; return; }
        if (!float.TryParse(known, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float m) || !float.IsFinite(m) || m <= 0) { status = "Enter a positive distance in metres."; return; }
        float pixels = Vector2.Distance(first.Value, calibrationEnd.Value);
        if (pixels < 2) { status = "Calibration points are too close."; return; }
        if (plan.walls.Count > 0) { status = "Load the image again before recalibrating an existing layout."; return; }
        metresPerPixel = m / pixels;
        plan.width = image.width * metresPerPixel;
        plan.depth = image.height * metresPerPixel;
        calibrated = true;
        first = null;
        calibrationEnd = null;
        mode = "Wall";
        status = "Calibrated. Trace walls with clicks. Escape finishes a chain.";
    }

    void Validate()
    {
        if (plan == null || (plan.version != 1 && plan.version != 2) || plan.walls == null || plan.walls.Count == 0) throw new Exception("Trace at least one wall.");
        if (!float.IsFinite(plan.width) || !float.IsFinite(plan.depth) || !float.IsFinite(plan.height) || !float.IsFinite(plan.thickness) || plan.width <= 0 || plan.depth <= 0 || plan.width > 200 || plan.depth > 200 || plan.height < 2.2f || plan.height > 10 || plan.thickness < .05f || plan.thickness > 1) throw new Exception("Invalid dimensions: floor up to 200m, height 2.2–10m, thickness 0.05–1m.");
        InteriorPrototype.EnsureLayoutIds(plan);
        foreach (var w in plan.walls)
        {
            if (w == null || w.openings == null || !float.IsFinite(w.a.x) || !float.IsFinite(w.a.y) || !float.IsFinite(w.b.x) || !float.IsFinite(w.b.y)) throw new Exception("Invalid wall coordinates.");
            float length = Vector2.Distance(w.a, w.b);
            if (length < .05f || Mathf.Abs(w.a.x) > plan.width / 2 + .1f || Mathf.Abs(w.b.x) > plan.width / 2 + .1f || Mathf.Abs(w.a.y) > plan.depth / 2 + .1f || Mathf.Abs(w.b.y) > plan.depth / 2 + .1f) throw new Exception("Wall lies outside the floor or is too short.");
            float end = 0;
            w.openings.Sort((a, b) => a.center.CompareTo(b.center));
            foreach (var o in w.openings)
            {
                if (!float.IsFinite(o.center) || !float.IsFinite(o.width) || !float.IsFinite(o.height) || !float.IsFinite(o.sill) || o.width <= 0 || o.height <= 0 || o.sill < 0 || o.sill + o.height > plan.height || o.center - o.width / 2 < end || o.center + o.width / 2 > length) throw new Exception("Invalid or overlapping opening.");
                end = o.center + o.width / 2;
            }
        }
    }

    public void ValidateExternal(Plan candidate)
    {
        var previous = plan;
        try { plan = candidate; Validate(); } finally { plan = previous; }
    }

    public void AdoptLayout(Plan candidate)
    {
        if (candidate != null) plan = JsonUtility.FromJson<Plan>(JsonUtility.ToJson(candidate));
        else plan = new Plan();
        if (image != null) Destroy(image);
        image = null;
        calibrated = false;
        first = null;
        calibrationEnd = null;
        selected = -1;
        lastWallCount = -1;
        wallHeight = plan.height.ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (wallHeightInput != null) wallHeightInput.text = wallHeight;
        if (wallHeightSlider != null) wallHeightSlider.SetValueWithoutNotify(plan.height);
        status = "Project layout restored. Image is not embedded; generate without an image or load a new image to retrace.";
    }

    void Generate()
    {
        try
        {
            Validate();
            CloseEditor();
            app.GeneratePlan(plan);
        }
        catch (Exception e)
        {
            status = "Cannot generate: " + e.Message;
        }
    }

    void SaveLayout()
    {
        try
        {
            Validate();
            File.WriteAllText(LayoutPath, JsonUtility.ToJson(plan, true));
            status = "Layout saved. Path printed in Console.";
            Debug.Log(LayoutPath);
        }
        catch (Exception e)
        {
            status = "Save failed: " + e.Message;
        }
    }

    void LoadLayout()
    {
        var old = plan;
        try
        {
            plan = JsonUtility.FromJson<Plan>(File.ReadAllText(LayoutPath));
            Validate();
            if (image != null) Destroy(image);
            image = null;
            first = null;
            selected = -1;
            calibrated = false;
            lastWallCount = -1;
            wallHeight = plan.height.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (wallHeightInput != null) wallHeightInput.text = wallHeight;
            if (wallHeightSlider != null) wallHeightSlider.SetValueWithoutNotify(plan.height);
            status = "Layout loaded. Generate 3D to restore it. Source image is not embedded.";
        }
        catch (Exception e)
        {
            plan = old;
            status = "Load failed: " + e.Message;
        }
    }

    #region Modern uGUI Implementation with Sliding Bars & Accordion Containers
    GameObject CreatePanel(string name, Transform parent, Color color)
    {
        var obj = new GameObject(name);
        obj.transform.SetParent(parent, false);
        var img = obj.AddComponent<Image>();
        img.color = color;
        img.raycastTarget = true;
        return obj;
    }

    Text CreateText(string name, Transform parent, string text, int fontSize, TextAnchor anchor, Color color, FontStyle style = FontStyle.Normal)
    {
        var obj = new GameObject(name);
        obj.transform.SetParent(parent, false);
        var t = obj.AddComponent<Text>();
        t.font = uiFont;
        t.fontSize = fontSize;
        t.fontStyle = style;
        t.text = text;
        t.alignment = anchor;
        t.color = color;
        t.raycastTarget = false;
        return t;
    }

    Button CreateButton(string name, Transform parent, string label, Action onClick, Color normalColor, int fontSize = 13)
    {
        var obj = CreatePanel(name, parent, normalColor);
        var btn = obj.AddComponent<Button>();
        var colors = btn.colors;
        colors.normalColor = normalColor;
        colors.highlightedColor = normalColor * 1.3f;
        colors.pressedColor = normalColor * 0.8f;
        btn.colors = colors;
        if (onClick != null) btn.onClick.AddListener(() => onClick());

        var t = CreateText("Label", obj.transform, label, fontSize, TextAnchor.MiddleCenter, TextWhite, FontStyle.Bold);
        var trt = t.rectTransform;
        trt.anchorMin = Vector2.zero; trt.anchorMax = Vector2.one;
        trt.sizeDelta = Vector2.zero;
        return btn;
    }

    InputField CreateInputField(string name, Transform parent, string initialText, string placeholderText, Action<string> onEndEdit, int fontSize = 12)
    {
        var obj = CreatePanel(name, parent, new Color(0.18f, 0.22f, 0.30f, 1f));
        var ifield = obj.AddComponent<InputField>();

        var textObj = new GameObject("Text");
        textObj.transform.SetParent(obj.transform, false);
        var t = textObj.AddComponent<Text>();
        t.font = uiFont;
        t.fontSize = fontSize;
        t.color = TextWhite;
        t.alignment = TextAnchor.MiddleLeft;
        var trt = textObj.GetComponent<RectTransform>();
        trt.anchorMin = Vector2.zero; trt.anchorMax = Vector2.one;
        trt.anchoredPosition = new Vector2(8, 0);
        trt.sizeDelta = new Vector2(-16, -4);

        var phObj = new GameObject("Placeholder");
        phObj.transform.SetParent(obj.transform, false);
        var ph = phObj.AddComponent<Text>();
        ph.font = uiFont;
        ph.fontSize = fontSize;
        ph.fontStyle = FontStyle.Italic;
        ph.color = new Color(0.52f, 0.58f, 0.68f, 0.85f);
        ph.alignment = TextAnchor.MiddleLeft;
        ph.text = placeholderText;
        var phrt = phObj.GetComponent<RectTransform>();
        phrt.anchorMin = Vector2.zero; phrt.anchorMax = Vector2.one;
        phrt.anchoredPosition = new Vector2(8, 0);
        phrt.sizeDelta = new Vector2(-16, -4);

        ifield.textComponent = t;
        ifield.placeholder = ph;
        ifield.text = initialText;
        if (onEndEdit != null) ifield.onEndEdit.AddListener((val) => onEndEdit(val));
        ifield.onValueChanged.AddListener((val) => { imagePath = val; });
        ifield.onSubmit.AddListener((val) => { imagePath = val; LoadImage(val); });

        return ifield;
    }

    Slider CreateSlider(string name, Transform parent, float minVal, float maxVal, float initialVal, Action<float> onValueChanged)
    {
        var obj = CreatePanel(name, parent, new Color(0.16f, 0.20f, 0.28f, 1f));
        var slider = obj.AddComponent<Slider>();
        slider.minValue = minVal;
        slider.maxValue = maxVal;
        slider.value = initialVal;

        var fillArea = CreatePanel("FillArea", obj.transform, Color.clear);
        var fart = fillArea.GetComponent<RectTransform>();
        fart.anchorMin = new Vector2(0, 0.2f); fart.anchorMax = new Vector2(1, 0.8f);
        fart.anchoredPosition = Vector2.zero; fart.sizeDelta = new Vector2(-16, 0);

        var fill = CreatePanel("Fill", fillArea.transform, ButtonActive);
        var frt = fill.GetComponent<RectTransform>();
        frt.sizeDelta = Vector2.zero;
        slider.fillRect = frt;

        var handleArea = CreatePanel("HandleArea", obj.transform, Color.clear);
        var hart = handleArea.GetComponent<RectTransform>();
        hart.anchorMin = Vector2.zero; hart.anchorMax = Vector2.one;
        hart.sizeDelta = new Vector2(-16, 0);

        var handle = CreatePanel("Handle", handleArea.transform, TextWhite);
        var hrt = handle.GetComponent<RectTransform>();
        hrt.sizeDelta = new Vector2(14, 0);
        slider.handleRect = hrt;
        slider.targetGraphic = handle.GetComponent<Image>();

        if (onValueChanged != null) slider.onValueChanged.AddListener(val => onValueChanged(val));
        return slider;
    }

    Scrollbar CreateScrollbar(string name, Transform parent, float width = 12f)
    {
        var barObj = CreatePanel(name, parent, new Color(0.08f, 0.10f, 0.14f, 0.95f));
        var sb = barObj.AddComponent<Scrollbar>();
        sb.direction = Scrollbar.Direction.BottomToTop;

        var areaObj = CreatePanel("SlidingArea", barObj.transform, Color.clear);
        var art = areaObj.GetComponent<RectTransform>();
        art.anchorMin = Vector2.zero; art.anchorMax = Vector2.one;
        art.sizeDelta = new Vector2(-4, -4);
        art.anchoredPosition = Vector2.zero;

        var handleObj = CreatePanel("Handle", areaObj.transform, new Color(0.28f, 0.38f, 0.52f, 1f));
        var hrt = handleObj.GetComponent<RectTransform>();
        hrt.sizeDelta = Vector2.zero;

        sb.handleRect = hrt;
        sb.targetGraphic = handleObj.GetComponent<Image>();

        var colors = sb.colors;
        colors.normalColor = new Color(0.28f, 0.38f, 0.52f, 1f);
        colors.highlightedColor = new Color(0.38f, 0.50f, 0.70f, 1f);
        colors.pressedColor = ButtonActive;
        sb.colors = colors;

        return sb;
    }

    class CollapsibleCard
    {
        public GameObject root;
        public GameObject body;
        public Button headerBtn;
        public Text headerText;
        public LayoutElement layoutElement;
        public float bodyHeight;
        public bool isExpanded = true;
    }

    CollapsibleCard CreateCollapsibleCard(string name, Transform parent, string title, float contentHeight)
    {
        var card = new CollapsibleCard();
        card.bodyHeight = contentHeight;

        card.root = CreatePanel(name, parent, BgPanel);
        card.layoutElement = card.root.AddComponent<LayoutElement>();
        card.layoutElement.preferredHeight = 36f + contentHeight;
        card.layoutElement.minHeight = 32f;

        var vlg = card.root.AddComponent<VerticalLayoutGroup>();
        vlg.spacing = 2;
        vlg.padding = new RectOffset(4, 4, 4, 6);
        vlg.childControlWidth = true;
        vlg.childControlHeight = true;
        vlg.childForceExpandWidth = true;
        vlg.childForceExpandHeight = false;

        var headerObj = CreatePanel("HeaderBtn", card.root.transform, new Color(0.10f, 0.12f, 0.17f, 0.98f));
        var leH = headerObj.AddComponent<LayoutElement>();
        leH.preferredHeight = 28f; leH.minHeight = 28f;

        card.headerBtn = headerObj.AddComponent<Button>();
        var colors = card.headerBtn.colors;
        colors.normalColor = new Color(0.10f, 0.12f, 0.17f, 0.98f);
        colors.highlightedColor = new Color(0.18f, 0.22f, 0.30f, 1f);
        colors.pressedColor = ButtonActive;
        card.headerBtn.colors = colors;

        card.headerText = CreateText("Title", headerObj.transform, "▼  " + title, 12, TextAnchor.MiddleLeft, TextWhite, FontStyle.Bold);
        var htrt = card.headerText.rectTransform;
        htrt.anchorMin = Vector2.zero; htrt.anchorMax = Vector2.one;
        htrt.anchoredPosition = new Vector2(8, 0); htrt.sizeDelta = new Vector2(-16, 0);

        card.body = new GameObject("Body");
        card.body.transform.SetParent(card.root.transform, false);
        var brt = card.body.AddComponent<RectTransform>();
        brt.anchorMin = new Vector2(0, 1);
        brt.anchorMax = new Vector2(1, 1);
        brt.pivot = new Vector2(0.5f, 1);
        brt.anchoredPosition = Vector2.zero;
        brt.sizeDelta = new Vector2(0, contentHeight);

        var leB = card.body.AddComponent<LayoutElement>();
        leB.preferredHeight = contentHeight;
        leB.minHeight = contentHeight;

        card.headerBtn.onClick.AddListener(() =>
        {
            card.isExpanded = !card.isExpanded;
            card.body.SetActive(card.isExpanded);
            card.headerText.text = (card.isExpanded ? "▼  " : "►  ") + title;
            card.layoutElement.preferredHeight = card.isExpanded ? (36f + card.bodyHeight) : 36f;
        });

        return card;
    }

    void BuildPlanUI()
    {
        if (planCanvasObj != null) return;
        EnsureFont();
        EnsureEventSystem();

        planCanvasObj = new GameObject("FloorPlanCanvas");
        planCanvasObj.transform.SetParent(transform, false);

        var canvasComp = planCanvasObj.AddComponent<Canvas>();
        canvasComp.renderMode = RenderMode.ScreenSpaceOverlay;
        canvasComp.sortingOrder = 110;

        var scaler = planCanvasObj.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ConstantPixelSize;
        scaler.scaleFactor = 1.0f;

        planCanvasObj.AddComponent<GraphicRaycaster>();

        // Sidebar Panel
        var sidebar = CreatePanel("PlanSidebar", planCanvasObj.transform, BgSidebar);
        var srt = sidebar.GetComponent<RectTransform>();
        srt.anchorMin = new Vector2(0, 0); srt.anchorMax = new Vector2(0, 1);
        srt.pivot = new Vector2(0, 1);
        srt.anchoredPosition = Vector2.zero;
        srt.sizeDelta = new Vector2(340, 0);

        // Header
        var header = CreatePanel("PlanHeader", sidebar.transform, BgTopBar);
        var hrt = header.GetComponent<RectTransform>();
        hrt.anchorMin = new Vector2(0, 1); hrt.anchorMax = new Vector2(1, 1);
        hrt.pivot = new Vector2(0.5f, 1);
        hrt.anchoredPosition = Vector2.zero;
        hrt.sizeDelta = new Vector2(0, 48);

        var headerTitle = CreateText("HeaderTitle", header.transform, "📐 FLOOR PLAN TRACING", 14, TextAnchor.MiddleLeft, TextWhite, FontStyle.Bold);
        var htrt = headerTitle.rectTransform;
        htrt.anchorMin = new Vector2(0, 0); htrt.anchorMax = new Vector2(1, 1);
        htrt.anchoredPosition = new Vector2(14, 0); htrt.sizeDelta = new Vector2(-60, 0);

        var closeBtn = CreateButton("CloseBtn", header.transform, "✕", () => CloseEditor(), new Color(0.35f, 0.20f, 0.25f, 1f), 14);
        var cbrt = closeBtn.GetComponent<RectTransform>();
        cbrt.anchorMin = new Vector2(1, 0.5f); cbrt.anchorMax = new Vector2(1, 0.5f);
        cbrt.pivot = new Vector2(1, 0.5f);
        cbrt.anchoredPosition = new Vector2(-10, 0);
        cbrt.sizeDelta = new Vector2(30, 30);

        // Scroll Area with Master Sliding Bar
        var scrollObj = CreatePanel("PlanScrollView", sidebar.transform, Color.clear);
        var scrt = scrollObj.GetComponent<RectTransform>();
        scrt.anchorMin = new Vector2(0, 0); scrt.anchorMax = new Vector2(1, 1);
        scrt.pivot = new Vector2(0.5f, 1);
        scrt.anchoredPosition = new Vector2(0, -48);
        scrt.sizeDelta = new Vector2(0, -48);

        var scrollRect = scrollObj.AddComponent<ScrollRect>();
        scrollRect.horizontal = false;
        scrollRect.vertical = true;
        scrollRect.scrollSensitivity = 35f;

        var sidebarScrollbar = CreateScrollbar("SidebarScrollbar", scrollObj.transform, 12f);
        var sbrt = sidebarScrollbar.GetComponent<RectTransform>();
        sbrt.anchorMin = new Vector2(1, 0); sbrt.anchorMax = new Vector2(1, 1);
        sbrt.pivot = new Vector2(1, 0.5f);
        sbrt.anchoredPosition = new Vector2(-4, 0);
        sbrt.sizeDelta = new Vector2(12, -8);

        var viewport = CreatePanel("Viewport", scrollObj.transform, Color.clear);
        var vprt = viewport.GetComponent<RectTransform>();
        vprt.anchorMin = Vector2.zero; vprt.anchorMax = Vector2.one;
        vprt.anchoredPosition = new Vector2(-9, 0);
        vprt.sizeDelta = new Vector2(-22, 0);
        viewport.AddComponent<RectMask2D>();
        scrollRect.viewport = vprt;

        var content = CreatePanel("Content", viewport.transform, Color.clear);
        var crt = content.GetComponent<RectTransform>();
        crt.anchorMin = new Vector2(0, 1); crt.anchorMax = new Vector2(1, 1);
        crt.pivot = new Vector2(0.5f, 1);
        crt.anchoredPosition = Vector2.zero;
        crt.sizeDelta = new Vector2(0, 0);
        scrollRect.content = crt;

        var vlg = content.AddComponent<VerticalLayoutGroup>();
        vlg.spacing = 8;
        vlg.padding = new RectOffset(6, 6, 8, 20);
        vlg.childControlWidth = true;
        vlg.childControlHeight = true;
        vlg.childForceExpandWidth = true;
        vlg.childForceExpandHeight = false;

        var csf = content.AddComponent<ContentSizeFitter>();
        csf.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        scrollRect.verticalScrollbar = sidebarScrollbar;
        scrollRect.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.Permanent;

        // 1. Blueprint Image Container
        var cardImg = CreateCollapsibleCard("CardImage", content.transform, "1. BLUEPRINT IMAGE", 100f);

        imagePathInput = CreateInputField("ImagePathInput", cardImg.body.transform, imagePath, "Path to .png or .jpg blueprint...", val => imagePath = val, 12);
        var iprt = imagePathInput.GetComponent<RectTransform>();
        iprt.anchorMin = new Vector2(0, 1); iprt.anchorMax = new Vector2(1, 1);
        iprt.pivot = new Vector2(0.5f, 1);
        iprt.anchoredPosition = new Vector2(0, -4);
        iprt.sizeDelta = new Vector2(-12, 28);

        var btnBrowse = CreateButton("BrowseBtn", cardImg.body.transform, "📂 Browse...", () => OnBrowseClicked(), ButtonNormal, 12);
        var bbrt = btnBrowse.GetComponent<RectTransform>();
        bbrt.anchorMin = new Vector2(0, 1); bbrt.anchorMax = new Vector2(0, 1);
        bbrt.pivot = new Vector2(0, 1);
        bbrt.anchoredPosition = new Vector2(6, -38);
        bbrt.sizeDelta = new Vector2(88, 30);

        var btnLoad = CreateButton("LoadBtn", cardImg.body.transform, "Load Image", () =>
        {
            string target = (imagePathInput != null && !string.IsNullOrWhiteSpace(imagePathInput.text)) ? imagePathInput.text : imagePath;
            LoadImage(target);
        }, ButtonNormal, 12);
        var blrt = btnLoad.GetComponent<RectTransform>();
        blrt.anchorMin = new Vector2(0, 1); blrt.anchorMax = new Vector2(0, 1);
        blrt.pivot = new Vector2(0, 1);
        blrt.anchoredPosition = new Vector2(98, -38);
        blrt.sizeDelta = new Vector2(110, 30);

        var btnSample = CreateButton("SampleBtn", cardImg.body.transform, "📄 Sample", () => LoadSampleBlueprint(), new Color(0.22f, 0.44f, 0.32f, 1f), 12);
        var bsrt = btnSample.GetComponent<RectTransform>();
        bsrt.anchorMin = new Vector2(1, 1); bsrt.anchorMax = new Vector2(1, 1);
        bsrt.pivot = new Vector2(1, 1);
        bsrt.anchoredPosition = new Vector2(-6, -38);
        bsrt.sizeDelta = new Vector2(92, 30);

        blueprintStatusText = CreateText("BlueprintStatus", cardImg.body.transform, "Ready. Browse, type path, or click Sample.", 11, TextAnchor.MiddleLeft, TextMuted, FontStyle.Normal);
        var inrt = blueprintStatusText.rectTransform;
        inrt.anchorMin = new Vector2(0, 1); inrt.anchorMax = new Vector2(1, 1);
        inrt.pivot = new Vector2(0.5f, 1);
        inrt.anchoredPosition = new Vector2(6, -72);
        inrt.sizeDelta = new Vector2(-12, 24);

        // 2. Scale Calibration Container (with Distance Slider)
        var cardCalib = CreateCollapsibleCard("CardCalibration", content.transform, "2. SCALE CALIBRATION", 146f);

        scaleStatusText = CreateText("ScaleBadge", cardCalib.body.transform, "Status: Not Calibrated", 12, TextAnchor.UpperLeft, new Color(1f, 0.75f, 0.2f), FontStyle.Bold);
        var ssrt = scaleStatusText.rectTransform;
        ssrt.anchorMin = new Vector2(0, 1); ssrt.anchorMax = new Vector2(1, 1);
        ssrt.pivot = new Vector2(0, 1);
        ssrt.anchoredPosition = new Vector2(8, -4);
        ssrt.sizeDelta = new Vector2(-16, 18);

        var lblDist = CreateText("LblDist", cardCalib.body.transform, "Dist (m):", 12, TextAnchor.MiddleLeft, TextMuted, FontStyle.Normal);
        var ldrt = lblDist.rectTransform;
        ldrt.anchorMin = new Vector2(0, 1); ldrt.anchorMax = new Vector2(0, 1);
        ldrt.pivot = new Vector2(0, 1);
        ldrt.anchoredPosition = new Vector2(8, -26);
        ldrt.sizeDelta = new Vector2(65, 28);

        knownDistanceInput = CreateInputField("KnownInput", cardCalib.body.transform, known, "1.0", val =>
        {
            known = val;
            if (float.TryParse(val, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float kv))
                if (knownDistanceSlider != null) knownDistanceSlider.SetValueWithoutNotify(Mathf.Clamp(kv, 0.5f, 15f));
        }, 12);
        var kdrt = knownDistanceInput.GetComponent<RectTransform>();
        kdrt.anchorMin = new Vector2(0, 1); kdrt.anchorMax = new Vector2(0, 1);
        kdrt.pivot = new Vector2(0, 1);
        kdrt.anchoredPosition = new Vector2(76, -26);
        kdrt.sizeDelta = new Vector2(80, 28);

        var btnApplyScale = CreateButton("ApplyScaleBtn", cardCalib.body.transform, "Apply Scale", () => Calibrate(), ButtonNormal, 12);
        var asrt = btnApplyScale.GetComponent<RectTransform>();
        asrt.anchorMin = new Vector2(1, 1); asrt.anchorMax = new Vector2(1, 1);
        asrt.pivot = new Vector2(1, 1);
        asrt.anchoredPosition = new Vector2(-8, -26);
        asrt.sizeDelta = new Vector2(110, 28);

        // Distance Slider Bar
        knownDistanceSlider = CreateSlider("KnownSlider", cardCalib.body.transform, 0.5f, 15f, 1.0f, val =>
        {
            known = (Mathf.Round(val * 10f) / 10f).ToString("F1", System.Globalization.CultureInfo.InvariantCulture);
            if (knownDistanceInput != null) knownDistanceInput.text = known;
        });
        var kdsrt = knownDistanceSlider.GetComponent<RectTransform>();
        kdsrt.anchorMin = new Vector2(0, 1); kdsrt.anchorMax = new Vector2(1, 1);
        kdsrt.pivot = new Vector2(0.5f, 1);
        kdsrt.anchoredPosition = new Vector2(0, -58);
        kdsrt.sizeDelta = new Vector2(-16, 18);

        btnCalibrateMode = CreateButton("PickPointsBtn", cardCalib.body.transform, "🎯 Pick 2 Calibration Points", () =>
        {
            mode = "Calibrate";
            first = null;
            calibrationEnd = null;
            status = "Click both ends of a known distance, then apply scale.";
        }, ButtonNormal, 12);
        var cpmrt = btnCalibrateMode.GetComponent<RectTransform>();
        cpmrt.anchorMin = new Vector2(0, 1); cpmrt.anchorMax = new Vector2(1, 1);
        cpmrt.pivot = new Vector2(0.5f, 1);
        cpmrt.anchoredPosition = new Vector2(0, -82);
        cpmrt.sizeDelta = new Vector2(-16, 30);

        var calNote = CreateText("CalNote", cardCalib.body.transform, "Adjust distance above with slider bar or text.", 11, TextAnchor.MiddleLeft, TextMuted, FontStyle.Normal);
        var cnrt = calNote.rectTransform;
        cnrt.anchorMin = new Vector2(0, 1); cnrt.anchorMax = new Vector2(1, 1);
        cnrt.pivot = new Vector2(0.5f, 1);
        cnrt.anchoredPosition = new Vector2(8, -118);
        cnrt.sizeDelta = new Vector2(-16, 22);

        // 3. Wall Specifications Container (with Height Slider)
        var cardSpecs = CreateCollapsibleCard("CardSpecs", content.transform, "3. WALL SPECIFICATIONS", 92f);

        var lblHeight = CreateText("LblHeight", cardSpecs.body.transform, "Height (m):", 12, TextAnchor.MiddleLeft, TextMuted, FontStyle.Normal);
        var lhrt = lblHeight.rectTransform;
        lhrt.anchorMin = new Vector2(0, 1); lhrt.anchorMax = new Vector2(0, 1);
        lhrt.pivot = new Vector2(0, 1);
        lhrt.anchoredPosition = new Vector2(8, -4);
        lhrt.sizeDelta = new Vector2(75, 28);

        wallHeightInput = CreateInputField("HeightInput", cardSpecs.body.transform, wallHeight, "2.8", val =>
        {
            wallHeight = val;
            if (float.TryParse(val, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float h) && h >= 2.2f && h <= 10f)
            {
                plan.height = h;
                if (wallHeightSlider != null) wallHeightSlider.SetValueWithoutNotify(Mathf.Clamp(h, 2.2f, 6.0f));
            }
        }, 12);
        var whrt = wallHeightInput.GetComponent<RectTransform>();
        whrt.anchorMin = new Vector2(0, 1); whrt.anchorMax = new Vector2(0, 1);
        whrt.pivot = new Vector2(0, 1);
        whrt.anchoredPosition = new Vector2(86, -4);
        whrt.sizeDelta = new Vector2(70, 28);

        var btnApplyHeight = CreateButton("ApplyHeightBtn", cardSpecs.body.transform, "Apply Height", () =>
        {
            if (float.TryParse(wallHeight, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float h) && float.IsFinite(h) && h >= 2.2f && h <= 10f)
            {
                plan.height = h;
                status = "Wall height set to " + h.ToString("F1") + "m.";
                if (wallHeightSlider != null) wallHeightSlider.SetValueWithoutNotify(Mathf.Clamp(h, 2.2f, 6.0f));
            }
            else status = "Height must be 2.2 to 10 metres.";
        }, ButtonNormal, 12);
        var ahrt = btnApplyHeight.GetComponent<RectTransform>();
        ahrt.anchorMin = new Vector2(1, 1); ahrt.anchorMax = new Vector2(1, 1);
        ahrt.pivot = new Vector2(1, 1);
        ahrt.anchoredPosition = new Vector2(-8, -4);
        ahrt.sizeDelta = new Vector2(110, 28);

        // Wall Height Slider Bar
        wallHeightSlider = CreateSlider("HeightSlider", cardSpecs.body.transform, 2.2f, 6.0f, 2.8f, val =>
        {
            float rounded = Mathf.Round(val * 10f) / 10f;
            plan.height = rounded;
            wallHeight = rounded.ToString("F1", System.Globalization.CultureInfo.InvariantCulture);
            if (wallHeightInput != null) wallHeightInput.text = wallHeight;
        });
        var whsrt = wallHeightSlider.GetComponent<RectTransform>();
        whsrt.anchorMin = new Vector2(0, 1); whsrt.anchorMax = new Vector2(1, 1);
        whsrt.pivot = new Vector2(0.5f, 1);
        whsrt.anchoredPosition = new Vector2(0, -36);
        whsrt.sizeDelta = new Vector2(-16, 18);

        var specNote = CreateText("SpecNote", cardSpecs.body.transform, "Slide bar to adjust 3D extruded wall height (2.2m – 6.0m).", 11, TextAnchor.MiddleLeft, TextMuted, FontStyle.Normal);
        var sprt = specNote.rectTransform;
        sprt.anchorMin = new Vector2(0, 1); sprt.anchorMax = new Vector2(1, 1);
        sprt.pivot = new Vector2(0.5f, 1);
        sprt.anchoredPosition = new Vector2(8, -60);
        sprt.sizeDelta = new Vector2(-16, 26);

        // 4. Drawing Tools Container (Responsive GridLayoutGroup)
        var cardTools = CreateCollapsibleCard("CardTools", content.transform, "4. DRAWING TOOLS", 116f);

        // Grid container for tools
        var gridObj = CreatePanel("ToolsGrid", cardTools.body.transform, Color.clear);
        var grt = gridObj.GetComponent<RectTransform>();
        grt.anchorMin = new Vector2(0, 1); grt.anchorMax = new Vector2(1, 1);
        grt.pivot = new Vector2(0.5f, 1);
        grt.anchoredPosition = new Vector2(0, -4);
        grt.sizeDelta = new Vector2(-12, 68);

        var glg = gridObj.AddComponent<GridLayoutGroup>();
        glg.cellSize = new Vector2(98, 30);
        glg.spacing = new Vector2(6, 6);
        glg.startCorner = GridLayoutGroup.Corner.UpperLeft;
        glg.startAxis = GridLayoutGroup.Axis.Horizontal;
        glg.childAlignment = TextAnchor.UpperLeft;
        glg.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
        glg.constraintCount = 3;

        Action<string> setMode = (m) => { mode = m; first = null; calibrationEnd = null; balconyStartWallIdx = -1; balconyStartAlong = 0f; balconyStartPt = null; };
        btnWallMode = CreateButton("ToolWall", gridObj.transform, "🧱 Wall", () => setMode("Wall"), ButtonNormal, 11);
        btnSelectMode = CreateButton("ToolSelect", gridObj.transform, "👆 Sel", () => setMode("Select"), ButtonNormal, 11);
        btnDoorMode = CreateButton("ToolDoor", gridObj.transform, "🚪 Door", () => setMode("Door"), ButtonNormal, 11);
        btnWindowMode = CreateButton("ToolWindow", gridObj.transform, "🪟 Win", () => setMode("Window"), ButtonNormal, 11);
        btnBalconyMode = CreateButton("ToolBalcony", gridObj.transform, "🌿 Balc", () => setMode("Balcony"), ButtonNormal, 11);

        var toolsHint = CreateText("ToolsHint", cardTools.body.transform, "Door: 0.9×2.1m | Win: 1.2×1.2m | Balcony: Click wall, then click diagonal (Red)\nDraw custom width & depth balcony with assisted guide lines.", 11, TextAnchor.UpperLeft, TextMuted, FontStyle.Normal);
        var thrt = toolsHint.rectTransform;
        thrt.anchorMin = new Vector2(0, 1); thrt.anchorMax = new Vector2(1, 1);
        thrt.pivot = new Vector2(0, 1);
        thrt.anchoredPosition = new Vector2(8, -78);
        thrt.sizeDelta = new Vector2(-16, 36);

        // 5. Selection & Editing Container (with Scrollable Walls Sliding Bar)
        var cardEdit = CreateCollapsibleCard("CardEdit", content.transform, "5. SELECTION & EDITING", 192f);

        dimensionsText = CreateText("DimensionsText", cardEdit.body.transform, "Walls: 0 | Floor: 8.0 × 6.0m", 12, TextAnchor.UpperLeft, TextWhite, FontStyle.Bold);
        var dtrt = dimensionsText.rectTransform;
        dtrt.anchorMin = new Vector2(0, 1); dtrt.anchorMax = new Vector2(1, 1);
        dtrt.pivot = new Vector2(0, 1);
        dtrt.anchoredPosition = new Vector2(8, -4);
        dtrt.sizeDelta = new Vector2(-16, 18);

        selectedWallSection = CreatePanel("SelectedWallSection", cardEdit.body.transform, Color.clear);
        var swrt = selectedWallSection.GetComponent<RectTransform>();
        swrt.anchorMin = new Vector2(0, 1); swrt.anchorMax = new Vector2(1, 1);
        swrt.pivot = new Vector2(0.5f, 1);
        swrt.anchoredPosition = new Vector2(0, -24);
        swrt.sizeDelta = new Vector2(-16, 46);

        selectedWallText = CreateText("SelectedWallText", selectedWallSection.transform, "Selected Wall #1", 12, TextAnchor.UpperLeft, new Color(1f, 0.88f, 0.2f), FontStyle.Bold);
        var swtrt = selectedWallText.rectTransform;
        swtrt.anchorMin = new Vector2(0, 1); swtrt.anchorMax = new Vector2(1, 1);
        swtrt.pivot = new Vector2(0, 1);
        swtrt.anchoredPosition = new Vector2(0, 0);
        swtrt.sizeDelta = new Vector2(0, 16);

        var btnRemOpening = CreateButton("RemOpeningBtn", selectedWallSection.transform, "Remove Opening", () =>
        {
            if (selected >= 0 && selected < plan.walls.Count)
            {
                var list = plan.walls[selected].openings;
                if (list.Count > 0) { list.RemoveAt(list.Count - 1); status = "Removed last opening."; lastWallCount = -1; }
            }
        }, ButtonNormal, 11);
        var robrt = btnRemOpening.GetComponent<RectTransform>();
        robrt.anchorMin = new Vector2(0, 1); robrt.anchorMax = new Vector2(0, 1);
        robrt.pivot = new Vector2(0, 1);
        robrt.anchoredPosition = new Vector2(0, -18);
        robrt.sizeDelta = new Vector2(144, 26);

        var btnDelWall = CreateButton("DelWallBtn", selectedWallSection.transform, "🗑️ Delete Wall", () =>
        {
            if (selected >= 0 && selected < plan.walls.Count)
            {
                string wallId = plan.walls[selected].id;
                plan.walls.RemoveAt(selected);
                if (plan.balconies != null) plan.balconies.RemoveAll(b => b.hostWallId == wallId);
                selected = -1;
                first = null;
                status = "Deleted selected wall.";
                lastWallCount = -1;
            }
        }, ButtonDanger, 11);
        var dwrt = btnDelWall.GetComponent<RectTransform>();
        dwrt.anchorMin = new Vector2(1, 1); dwrt.anchorMax = new Vector2(1, 1);
        dwrt.pivot = new Vector2(1, 1);
        dwrt.anchoredPosition = new Vector2(0, -18);
        dwrt.sizeDelta = new Vector2(144, 26);

        // Scrollable Wall List with Inner Sliding Bar
        var wallScrollObj = CreatePanel("WallScrollView", cardEdit.body.transform, new Color(0.10f, 0.12f, 0.16f, 0.95f));
        var wsrt = wallScrollObj.GetComponent<RectTransform>();
        wsrt.anchorMin = new Vector2(0, 1); wsrt.anchorMax = new Vector2(1, 1);
        wsrt.pivot = new Vector2(0.5f, 1);
        wsrt.anchoredPosition = new Vector2(0, -74);
        wsrt.sizeDelta = new Vector2(-16, 82);

        var wallScrollRect = wallScrollObj.AddComponent<ScrollRect>();
        wallScrollRect.horizontal = false; wallScrollRect.vertical = true; wallScrollRect.scrollSensitivity = 20f;

        var wallScrollbar = CreateScrollbar("WallScrollbar", wallScrollObj.transform, 10f);
        var wsbrt = wallScrollbar.GetComponent<RectTransform>();
        wsbrt.anchorMin = new Vector2(1, 0); wsbrt.anchorMax = new Vector2(1, 1);
        wsbrt.pivot = new Vector2(1, 0.5f);
        wsbrt.anchoredPosition = new Vector2(-2, 0);
        wsbrt.sizeDelta = new Vector2(10, -4);

        var wallVp = CreatePanel("Viewport", wallScrollObj.transform, Color.clear);
        var wvr = wallVp.GetComponent<RectTransform>();
        wvr.anchorMin = Vector2.zero; wvr.anchorMax = Vector2.one;
        wvr.anchoredPosition = new Vector2(-6, 0);
        wvr.sizeDelta = new Vector2(-16, 0);
        wallVp.AddComponent<RectMask2D>();
        wallScrollRect.viewport = wvr;

        var wallListObj = CreatePanel("Content", wallVp.transform, Color.clear);
        wallListContent = wallListObj.transform;
        var wlcrt = wallListObj.GetComponent<RectTransform>();
        wlcrt.anchorMin = new Vector2(0, 1); wlcrt.anchorMax = new Vector2(1, 1);
        wlcrt.pivot = new Vector2(0.5f, 1);
        wlcrt.anchoredPosition = Vector2.zero;
        wlcrt.sizeDelta = new Vector2(0, 0);
        wallScrollRect.content = wlcrt;

        var wlvlg = wallListObj.AddComponent<VerticalLayoutGroup>();
        wlvlg.spacing = 3;
        wlvlg.padding = new RectOffset(2, 2, 2, 2);
        wlvlg.childControlWidth = true; wlvlg.childControlHeight = false;
        wlvlg.childForceExpandWidth = true; wlvlg.childForceExpandHeight = false;

        var wlcsf = wallListObj.AddComponent<ContentSizeFitter>();
        wlcsf.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        wallScrollRect.verticalScrollbar = wallScrollbar;
        wallScrollRect.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.Permanent;

        var btnRemLast = CreateButton("RemLastWallBtn", cardEdit.body.transform, "Undo / Remove Last Wall", () =>
        {
            if (plan.walls.Count > 0)
            {
                plan.walls.RemoveAt(plan.walls.Count - 1);
                selected = -1;
                first = null;
                status = "Removed last wall.";
                lastWallCount = -1;
            }
        }, ButtonNormal, 11);
        var rlrt = btnRemLast.GetComponent<RectTransform>();
        rlrt.anchorMin = new Vector2(0, 1); rlrt.anchorMax = new Vector2(1, 1);
        rlrt.pivot = new Vector2(0.5f, 1);
        rlrt.anchoredPosition = new Vector2(0, -162);
        rlrt.sizeDelta = new Vector2(-16, 26);

        // 6. Generation & Storage Container
        var cardGen = CreateCollapsibleCard("CardGen", content.transform, "6. GENERATION & STORAGE", 118f);

        var btnSaveJson = CreateButton("SaveJsonBtn", cardGen.body.transform, "💾 Save JSON", () => SaveLayout(), ButtonNormal, 12);
        var sjrt = btnSaveJson.GetComponent<RectTransform>();
        sjrt.anchorMin = new Vector2(0, 1); sjrt.anchorMax = new Vector2(0, 1);
        sjrt.pivot = new Vector2(0, 1);
        sjrt.anchoredPosition = new Vector2(8, -4);
        sjrt.sizeDelta = new Vector2(144, 28);

        var btnLoadJson = CreateButton("LoadJsonBtn", cardGen.body.transform, "📂 Load JSON", () => LoadLayout(), ButtonNormal, 12);
        var ljrt = btnLoadJson.GetComponent<RectTransform>();
        ljrt.anchorMin = new Vector2(1, 1); ljrt.anchorMax = new Vector2(1, 1);
        ljrt.pivot = new Vector2(1, 1);
        ljrt.anchoredPosition = new Vector2(-8, -4);
        ljrt.sizeDelta = new Vector2(144, 28);

        btnGenerate = CreateButton("GenerateBtn", cardGen.body.transform, "🚀 GENERATE 3D MODEL", () => Generate(), ButtonSuccess, 13);
        var gnrt = btnGenerate.GetComponent<RectTransform>();
        gnrt.anchorMin = new Vector2(0, 1); gnrt.anchorMax = new Vector2(1, 1);
        gnrt.pivot = new Vector2(0.5f, 1);
        gnrt.anchoredPosition = new Vector2(0, -38);
        gnrt.sizeDelta = new Vector2(-16, 38);

        var btnReturn = CreateButton("ReturnBtn", cardGen.body.transform, "↩️ Return to 3D Editor", () => CloseEditor(), ButtonNormal, 12);
        var rnrt = btnReturn.GetComponent<RectTransform>();
        rnrt.anchorMin = new Vector2(0, 1); rnrt.anchorMax = new Vector2(1, 1);
        rnrt.pivot = new Vector2(0.5f, 1);
        rnrt.anchoredPosition = new Vector2(0, -82);
        rnrt.sizeDelta = new Vector2(-16, 26);

        // 7. Status & Shortcuts Container (with Scrollable Text Sliding Bar)
        var cardStatus = CreateCollapsibleCard("CardStatus", content.transform, "STATUS & SHORTCUTS", 112f);

        var statusScrollObj = CreatePanel("StatusScrollView", cardStatus.body.transform, new Color(0.10f, 0.12f, 0.16f, 0.95f));
        var ssrrt = statusScrollObj.GetComponent<RectTransform>();
        ssrrt.anchorMin = new Vector2(0, 1); ssrrt.anchorMax = new Vector2(1, 1);
        ssrrt.pivot = new Vector2(0.5f, 1);
        ssrrt.anchoredPosition = new Vector2(0, -4);
        ssrrt.sizeDelta = new Vector2(-16, 102);

        var statusScrollRect = statusScrollObj.AddComponent<ScrollRect>();
        statusScrollRect.horizontal = false; statusScrollRect.vertical = true; statusScrollRect.scrollSensitivity = 20f;

        var statusScrollbar = CreateScrollbar("StatusScrollbar", statusScrollObj.transform, 10f);
        var stbrt = statusScrollbar.GetComponent<RectTransform>();
        stbrt.anchorMin = new Vector2(1, 0); stbrt.anchorMax = new Vector2(1, 1);
        stbrt.pivot = new Vector2(1, 0.5f);
        stbrt.anchoredPosition = new Vector2(-2, 0);
        stbrt.sizeDelta = new Vector2(10, -4);

        var statusVp = CreatePanel("Viewport", statusScrollObj.transform, Color.clear);
        var stvprt = statusVp.GetComponent<RectTransform>();
        stvprt.anchorMin = Vector2.zero; stvprt.anchorMax = Vector2.one;
        stvprt.anchoredPosition = new Vector2(-6, 0);
        stvprt.sizeDelta = new Vector2(-16, 0);
        statusVp.AddComponent<RectMask2D>();
        statusScrollRect.viewport = stvprt;

        var statusContent = CreatePanel("Content", statusVp.transform, Color.clear);
        var scnrt = statusContent.GetComponent<RectTransform>();
        scnrt.anchorMin = new Vector2(0, 1); scnrt.anchorMax = new Vector2(1, 1);
        scnrt.pivot = new Vector2(0.5f, 1);
        scnrt.anchoredPosition = Vector2.zero;
        scnrt.sizeDelta = new Vector2(0, 0);
        statusScrollRect.content = scnrt;

        var stvlg = statusContent.AddComponent<VerticalLayoutGroup>();
        stvlg.spacing = 4;
        stvlg.padding = new RectOffset(4, 4, 4, 4);
        stvlg.childControlWidth = true; stvlg.childControlHeight = true;
        stvlg.childForceExpandWidth = true; stvlg.childForceExpandHeight = false;

        var stcsf = statusContent.AddComponent<ContentSizeFitter>();
        stcsf.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        statusScrollRect.verticalScrollbar = statusScrollbar;
        statusScrollRect.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.Permanent;

        statusText = CreateText("StatusText", statusContent.transform, status, 12, TextAnchor.UpperLeft, new Color(0.35f, 0.85f, 1f), FontStyle.Bold);
        var stt_le = statusText.gameObject.AddComponent<LayoutElement>();
        stt_le.preferredHeight = 36f;

        var shortcutsText = CreateText("ShortcutsText", statusContent.transform, "• Left-click: place wall corners / openings\n• Near vertex (<0.18m): snap automatically\n• Escape: end wall chain | Right-click: cancel\n• Generate: builds 3D room into scene", 11, TextAnchor.UpperLeft, TextMuted, FontStyle.Normal);
        var sct_le = shortcutsText.gameObject.AddComponent<LayoutElement>();
        sct_le.preferredHeight = 58f;

        planCanvasObj.SetActive(false);
    }

    void RefreshWallList()
    {
        if (wallListContent == null) return;
        if (lastWallCount == plan.walls.Count && lastSelected == selected) return;
        lastWallCount = plan.walls.Count;
        lastSelected = selected;

        foreach (var g in wallListItems) if (g != null) Destroy(g);
        wallListItems.Clear();

        if (plan.walls.Count == 0)
        {
            var emptyTxt = CreateText("EmptyTxt", wallListContent, "No walls traced yet. Click on canvas to draw.", 11, TextAnchor.MiddleCenter, TextMuted, FontStyle.Italic);
            var le = emptyTxt.gameObject.AddComponent<LayoutElement>();
            le.preferredHeight = 24f;
            wallListItems.Add(emptyTxt.gameObject);
            return;
        }

        for (int i = 0; i < plan.walls.Count; i++)
        {
            int idx = i;
            var w = plan.walls[i];
            float len = Vector2.Distance(w.a, w.b);
            string label = string.Format("#{0}: {1:F1}m ({2} open)", idx + 1, len, w.openings.Count);
            Color btnCol = (idx == selected) ? ButtonActive : ButtonNormal;

            var row = CreatePanel("WallRow_" + idx, wallListContent, Color.clear);
            var rle = row.AddComponent<LayoutElement>();
            rle.preferredHeight = 22f; rle.minHeight = 22f;

            var btn = CreateButton("SelectBtn", row.transform, label, () =>
            {
                selected = idx;
                mode = "Select";
                status = "Selected wall #" + (idx + 1) + ".";
                lastSelected = -2;
            }, btnCol, 11);
            var brt = btn.GetComponent<RectTransform>();
            brt.anchorMin = new Vector2(0, 0); brt.anchorMax = new Vector2(1, 1);
            brt.anchoredPosition = new Vector2(0, 0); brt.sizeDelta = new Vector2(-28, 0);

            var delBtn = CreateButton("DelBtn", row.transform, "✕", () =>
            {
                if (idx >= 0 && idx < plan.walls.Count)
                {
                    string wallId = plan.walls[idx].id;
                    plan.walls.RemoveAt(idx);
                    if (plan.balconies != null) plan.balconies.RemoveAll(b => b.hostWallId == wallId);
                    selected = -1;
                    first = null;
                    status = "Deleted wall #" + (idx + 1) + ".";
                    lastWallCount = -1;
                }
            }, ButtonDanger, 11);
            var drt = delBtn.GetComponent<RectTransform>();
            drt.anchorMin = new Vector2(1, 0); drt.anchorMax = new Vector2(1, 1);
            drt.anchoredPosition = new Vector2(-2, 0); drt.sizeDelta = new Vector2(24, 0);

            wallListItems.Add(row);
        }
    }

    void UpdatePlanUI()
    {
        if (planCanvasObj == null || !planCanvasObj.activeSelf) return;

        Action<Button, bool> highlight = (b, act) =>
        {
            if (b != null)
            {
                var img = b.GetComponent<Image>();
                if (img != null) img.color = act ? ButtonActive : ButtonNormal;
            }
        };
        highlight(btnWallMode, mode == "Wall");
        highlight(btnSelectMode, mode == "Select");
        highlight(btnDoorMode, mode == "Door");
        highlight(btnWindowMode, mode == "Window");
        highlight(btnBalconyMode, mode == "Balcony");
        highlight(btnCalibrateMode, mode == "Calibrate");

        if (scaleStatusText != null)
        {
            if (calibrated)
            {
                scaleStatusText.text = "Calibrated: 1m = " + (1f / metresPerPixel).ToString("F0") + "px";
                scaleStatusText.color = new Color(0.2f, 0.92f, 0.4f);
            }
            else
            {
                scaleStatusText.text = "Status: Not Calibrated";
                scaleStatusText.color = new Color(1f, 0.75f, 0.2f);
            }
        }

        if (dimensionsText != null)
        {
            dimensionsText.text = "Walls: " + plan.walls.Count + " | Floor: " + plan.width.ToString("F1") + " × " + plan.depth.ToString("F1") + "m";
        }

        if (statusText != null)
        {
            statusText.text = status;
        }

        bool hasSel = selected >= 0 && selected < plan.walls.Count;
        if (selectedWallSection != null)
        {
            selectedWallSection.SetActive(hasSel);
            if (hasSel && selectedWallText != null)
            {
                var w = plan.walls[selected];
                selectedWallText.text = "Selected Wall #" + (selected + 1) + " (" + w.openings.Count + " openings)";
            }
        }

        RefreshWallList();
    }

    void Update()
    {
        if (!editing)
        {
            if (planCanvasObj != null && planCanvasObj.activeSelf) planCanvasObj.SetActive(false);
            return;
        }

        if (app != null && app.useUGUI)
        {
            if (planCanvasObj == null) BuildPlanUI();
            if (planCanvasObj != null && !planCanvasObj.activeSelf) planCanvasObj.SetActive(true);
            UpdatePlanUI();
        }
    }
    #endregion

    void OnGUI()
    {
        if (app == null) return;
        if (!editing)
        {
            if (!app.useUGUI && GUI.Button(new Rect(Screen.width - 180, 10, 170, 32), "Edit floor plan")) OpenEditor();
            return;
        }

        // Legacy IMGUI fallback
        if (!app.useUGUI)
        {
            GUI.Box(new Rect(0, 0, Screen.width, Screen.height), "");
            GUILayout.BeginArea(new Rect(10, 10, 290, Screen.height - 20), GUI.skin.box);
            panelScroll = GUILayout.BeginScrollView(panelScroll);
            GUILayout.Label("FLOOR PLAN / PART 2");
            GUILayout.Label("Local PNG/JPG file path");
            imagePath = GUILayout.TextField(imagePath);
            if (GUILayout.Button("Load image (clears tracing)")) LoadImage(imagePath);
#if UNITY_EDITOR
            if (GUILayout.Button("Browse image in Editor"))
            {
                string p = UnityEditor.EditorUtility.OpenFilePanel("Floor plan", "", "");
                if (!string.IsNullOrEmpty(p)) LoadImage(p);
            }
#endif
            GUILayout.Space(8);
            GUILayout.Label("Known distance in metres");
            known = GUILayout.TextField(known);
            if (GUILayout.Button("Pick 2 calibration points")) { mode = "Calibrate"; first = null; calibrationEnd = null; }
            if (GUILayout.Button("Apply scale")) Calibrate();
            GUILayout.Label("Wall height in metres");
            wallHeight = GUILayout.TextField(wallHeight);
            if (GUILayout.Button("Apply height"))
            {
                if (float.TryParse(wallHeight, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float h) && float.IsFinite(h) && h >= 2.2f && h <= 10) plan.height = h;
                else status = "Height must be 2.2 to 10 metres.";
            }
            GUILayout.Label("Tool: " + mode);
            foreach (string tool in new[] { "Wall", "Select", "Door", "Window", "Balcony" })
                if (GUILayout.Button(tool)) { mode = tool; first = null; calibrationEnd = null; }
            GUILayout.Label("Door: 0.9m wide, 2.1m high\nWindow: 1.2m wide/high, 1m sill\nBalcony: 2.5m wide, 1.6m deep (auto door)");
            if (selected >= 0 && selected < plan.walls.Count)
            {
                GUILayout.Label("Selected wall " + (selected + 1));
                if (GUILayout.Button("Remove last opening")) { var list = plan.walls[selected].openings; if (list.Count > 0) list.RemoveAt(list.Count - 1); }
                if (GUILayout.Button("Delete selected wall"))
                {
                    string wallId = plan.walls[selected].id;
                    plan.walls.RemoveAt(selected);
                    if (plan.balconies != null) plan.balconies.RemoveAll(b => b.hostWallId == wallId);
                    selected = -1; first = null;
                }
            }
            if (GUILayout.Button("Remove last wall") && plan.walls.Count > 0)
            {
                string wallId = plan.walls[plan.walls.Count - 1].id;
                plan.walls.RemoveAt(plan.walls.Count - 1);
                if (plan.balconies != null) plan.balconies.RemoveAll(b => b.hostWallId == wallId);
                selected = -1; first = null;
            }
            GUILayout.Space(8);
            GUILayout.Label("Walls: " + plan.walls.Count + " | Floor: " + plan.width.ToString("F1") + " × " + plan.depth.ToString("F1") + "m");
            if (GUILayout.Button("Save layout JSON")) SaveLayout();
            if (GUILayout.Button("Load layout JSON")) LoadLayout();
            GUILayout.Label("Generating clears placed furniture. Save decoration first if needed.");
            if (GUILayout.Button("Generate 3D")) Generate();
            if (GUILayout.Button("Return without generating")) CloseEditor();
            GUILayout.Label(status);
            GUILayout.Label("Image edges define the rectangular floor. Crop excess margins before loading. Wall clicks chain together; Escape ends a chain.");
            GUILayout.EndScrollView();
            GUILayout.EndArea();
        }

        // Viewport & 2D Vector Drawing
        float sidebarWidth = app.useUGUI ? 350f : 300f;
        canvas = new Rect(sidebarWidth + 10, 10, Mathf.Max(20, Screen.width - sidebarWidth - 20), Mathf.Max(20, Screen.height - 20));

        var oldColor = GUI.color;
        GUI.color = new Color(0.08f, 0.10f, 0.14f, 0.95f);
        GUI.DrawTexture(canvas, Texture2D.whiteTexture);
        GUI.color = oldColor;

        if (image == null)
        {
            var centerStyle = new GUIStyle(GUI.skin.label)
            {
                alignment = TextAnchor.MiddleCenter,
                fontSize = 15,
                fontStyle = FontStyle.Bold
            };
            centerStyle.normal.textColor = new Color(0.65f, 0.72f, 0.82f);
            GUI.Label(canvas, "No Floor Plan Image Loaded\n\nUse the sidebar on the left to browse and load a PNG or JPG blueprint,\nor click '📄 Sample' to load the sample floor plan,\nor load an existing layout JSON.", centerStyle);
            return;
        }

        float scale = Mathf.Min(canvas.width / image.width, canvas.height / image.height);
        imageRect = new Rect(canvas.center.x - image.width * scale / 2, canvas.center.y - image.height * scale / 2, image.width * scale, image.height * scale);
        GUI.DrawTexture(imageRect, image, ScaleMode.StretchToFill);

        if (calibrated)
        {
            for (int i = 0; i < plan.walls.Count; i++)
            {
                var w = plan.walls[i];
                Color wallCol = (i == selected) ? new Color(1f, 0.88f, 0.2f) : new Color(0.25f, 0.85f, 0.35f);
                Line(ScreenPoint(w.a), ScreenPoint(w.b), wallCol, 4);

                Dot(ScreenPoint(w.a), wallCol, 7);
                Dot(ScreenPoint(w.b), wallCol, 7);

                foreach (var o in w.openings)
                {
                    var dir = (w.b - w.a).normalized;
                    Color openCol = (o.sill == 0) ? new Color(1f, 0.48f, 0.1f) : new Color(0.18f, 0.82f, 1f);
                    Line(ScreenPoint(w.a + dir * (o.center - o.width / 2)), ScreenPoint(w.a + dir * (o.center + o.width / 2)), openCol, 7);
                }
            }

            if (plan.balconies != null)
            {
                foreach (var b in plan.balconies)
                {
                    if (b == null || string.IsNullOrEmpty(b.hostWallId)) continue;
                    var host = plan.walls.Find(w => w.id == b.hostWallId);
                    if (host == null) continue;

                    Vector2 wallDir = (host.b - host.a).normalized;
                    Vector2 wallNormal = new Vector2(-wallDir.y, wallDir.x) * b.outwardSign;

                    Vector2 p0 = host.a + wallDir * b.offsetAlongWall;
                    Vector2 p1 = p0 + wallDir * b.width;
                    Vector2 p2 = p1 + wallNormal * b.depth;
                    Vector2 p3 = p0 + wallNormal * b.depth;

                    // Draw balcony slab outline in Red (user specified)
                    Color balcCol = new Color(0.95f, 0.22f, 0.22f, 0.95f);
                    Line(ScreenPoint(p0), ScreenPoint(p1), balcCol, 3);
                    Line(ScreenPoint(p1), ScreenPoint(p2), balcCol, 4);
                    Line(ScreenPoint(p2), ScreenPoint(p3), balcCol, 4);
                    Line(ScreenPoint(p3), ScreenPoint(p0), balcCol, 4);

                    // Corner dots
                    Dot(ScreenPoint(p0), balcCol, 6);
                    Dot(ScreenPoint(p1), balcCol, 6);
                    Dot(ScreenPoint(p2), balcCol, 7);
                    Dot(ScreenPoint(p3), balcCol, 7);
                }
            }
        }

        var e = Event.current;
        if (first.HasValue)
        {
            if (mode == "Calibrate")
            {
                Vector2 start = imageRect.position + first.Value * scale;
                Line(start, calibrationEnd.HasValue ? imageRect.position + calibrationEnd.Value * scale : e.mousePosition, new Color(1f, 0.2f, 0.8f), 3);
                Dot(start, new Color(1f, 0.2f, 0.8f), 8);
                if (calibrationEnd.HasValue) Dot(imageRect.position + calibrationEnd.Value * scale, new Color(1f, 0.2f, 0.8f), 8);
            }
            else if (mode == "Wall")
            {
                Line(ScreenPoint(first.Value), e.mousePosition, new Color(1f, 0.88f, 0.2f), 3);
                Dot(ScreenPoint(first.Value), new Color(1f, 0.88f, 0.2f), 8);
            }
        }

        // Active Balcony Drawing Preview with Assisted Guide Lines (Color Red)
        if (mode == "Balcony" && balconyStartWallIdx >= 0 && balconyStartWallIdx < plan.walls.Count && calibrated && imageRect.Contains(e.mousePosition))
        {
            var host = plan.walls[balconyStartWallIdx];
            Vector2 curWorld = World(Pixel(e.mousePosition));
            Vector2 d = host.b - host.a;
            float wallLen = d.magnitude;
            Vector2 wallDir = d.normalized;
            Vector2 leftNormal = new Vector2(-wallDir.y, wallDir.x);

            float along = Vector2.Dot(curWorld - host.a, wallDir);
            float curAlong = Mathf.Clamp(along, 0f, wallLen);

            float p1 = Mathf.Min(balconyStartAlong, curAlong);
            float p2 = Mathf.Max(balconyStartAlong, curAlong);
            float balcWidth = Mathf.Max(0.1f, p2 - p1);

            float perpDist = Vector2.Dot(curWorld - host.a, leftNormal);
            float balcDepth = Mathf.Max(0.2f, Mathf.Abs(perpDist));
            int sign = (perpDist >= 0) ? 1 : -1;
            Vector2 wallNormal = leftNormal * sign;

            Vector2 p0 = host.a + wallDir * p1;
            Vector2 pt1 = p0 + wallDir * balcWidth;
            Vector2 pt2 = pt1 + wallNormal * balcDepth;
            Vector2 pt3 = p0 + wallNormal * balcDepth;

            Color previewRed = new Color(1f, 0.25f, 0.25f, 0.9f);
            Color assistLine = new Color(1f, 0.55f, 0.55f, 0.7f);

            // Assisted guide lines
            Line(ScreenPoint(p0), ScreenPoint(pt1), previewRed, 4);
            Line(ScreenPoint(pt1), ScreenPoint(pt2), assistLine, 3);
            Line(ScreenPoint(pt2), ScreenPoint(pt3), previewRed, 4);
            Line(ScreenPoint(pt3), ScreenPoint(p0), assistLine, 3);

            Dot(ScreenPoint(p0), previewRed, 8);
            Dot(ScreenPoint(pt1), previewRed, 8);
            Dot(ScreenPoint(pt2), previewRed, 8);
            Dot(ScreenPoint(pt3), previewRed, 8);
        }

        // Snap hover visual indicator
        if (mode == "Wall" && calibrated && imageRect.Contains(e.mousePosition))
        {
            Vector2 mouseWorld = World(Pixel(e.mousePosition));
            Vector2 snapWorld = Snap(mouseWorld);
            if (Vector2.Distance(mouseWorld, snapWorld) < 0.18f)
            {
                Dot(ScreenPoint(snapWorld), new Color(0.2f, 1f, 0.5f), 10);
            }
        }

        if (e.type == EventType.KeyDown && e.keyCode == KeyCode.Escape)
        {
            first = null;
            calibrationEnd = null;
            selected = -1;
            balconyStartWallIdx = -1;
            balconyStartAlong = 0f;
            balconyStartPt = null;
            status = "Canceled current action.";
            e.Use();
        }
        if (e.type == EventType.MouseDown && e.button == 1)
        {
            if (first.HasValue || calibrationEnd.HasValue || balconyStartWallIdx >= 0)
            {
                first = null;
                calibrationEnd = null;
                balconyStartWallIdx = -1;
                balconyStartAlong = 0f;
                balconyStartPt = null;
                status = "Canceled current action.";
                e.Use();
            }
        }
        if (e.type == EventType.MouseDown && e.button == 0 && imageRect.Contains(e.mousePosition))
        {
            if (EventSystem.current != null && EventSystem.current.IsPointerOverGameObject()) return;
            Click(e.mousePosition);
            e.Use();
        }
    }
}

```

---

## 12. Assets/Editor/SetupPrototypeScene.cs
```csharp
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

public static class SetupPrototypeScene
{
    [MenuItem("Tools/Setup Prototype Room")]
    public static void CreatePrototypeRoomScene()
    {
        // Create a new empty scene
        Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

        // Add Main Camera
        GameObject cameraObj = new GameObject("Main Camera");
        Camera camera = cameraObj.AddComponent<Camera>();
        cameraObj.tag = "MainCamera";
        cameraObj.AddComponent<AudioListener>();
        camera.clearFlags = CameraClearFlags.SolidColor;
        camera.backgroundColor = new Color(0.12f, 0.15f, 0.18f);
        cameraObj.transform.position = new Vector3(0, 5, -10);
        cameraObj.transform.LookAt(Vector3.zero);

        // Add Directional Light configured for crisp interior shadows
        GameObject lightObj = new GameObject("Directional Light");
        Light light = lightObj.AddComponent<Light>();
        light.type = LightType.Directional;
        light.intensity = 2.0f;
        light.shadows = LightShadows.Soft;
        light.shadowStrength = 1.0f;
        light.shadowBias = 0.02f;
        light.shadowNormalBias = 0.08f;
        light.shadowNearPlane = 0.1f;
        lightObj.transform.rotation = Quaternion.Euler(50f, -30f, 0f);

        // Add InteriorApp GameObject
        GameObject appObj = new GameObject("InteriorApp");
        appObj.transform.position = Vector3.zero;
        appObj.transform.rotation = Quaternion.identity;
        appObj.transform.localScale = Vector3.one;
        appObj.AddComponent<InteriorPrototype>();
        appObj.AddComponent<FloorPlanEditor>();

        // Ensure Scenes folder exists
        if (!AssetDatabase.IsValidFolder("Assets/Scenes"))
        {
            AssetDatabase.CreateFolder("Assets", "Scenes");
        }

        // Save scene as PrototypeRoom.unity
        string scenePath = "Assets/Scenes/PrototypeRoom.unity";
        EditorSceneManager.SaveScene(scene, scenePath);
        Debug.Log("Successfully created and saved scene: " + scenePath);

        // Set in EditorBuildSettings
        EditorBuildSettingsScene[] scenes = new EditorBuildSettingsScene[]
        {
            new EditorBuildSettingsScene(scenePath, true)
        };
        EditorBuildSettings.scenes = scenes;
        AssetDatabase.SaveAssets();
    }
}

```

---

## 13. Assets/Editor/Phase1VerifyTools.cs
```csharp
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

public static class Phase1VerifyTools
{
    public const string DefaultCity = "Pune";
    public const int SummerSolsticeDay = 172; // Jun 21
    public const int WinterSolsticeDay = 355; // Dec 21

    [MenuItem("Tools/Phase 1/Verify Sunlight Snapshots")]
    public static void VerifySunlightSnapshots()
    {
        var sb = new StringBuilder();
        sb.AppendLine("=== Phase 1 Verification ===");
        sb.AppendLine(RunAstronomicalSanityChecks());

        if (!Application.isPlaying)
        {
            sb.AppendLine("Enter Play Mode to run live Ceiling, Raycast, Floor Plan, Save/Load, and Snapshot checks.");
            Debug.Log(sb.ToString());
            return;
        }

        sb.AppendLine(RunCeilingAndRaycastChecks());
        sb.AppendLine(RunSaveLoadAndUndoChecks());
        sb.AppendLine(RunCustomFloorPlanCheck());

        string outDir = Path.GetFullPath(Path.Combine(Application.dataPath, "../Phase1Snapshots"));
        Directory.CreateDirectory(outDir);
        string[] states = { "0730_East", "1230_ShadowsOnly", "1230_CeilingOff", "1230_CeilingVisible", "1700_West" };
        foreach (string state in states)
        {
            sb.AppendLine(SetSnapshotState(state));
            string path = Path.Combine(outDir, state + ".png");
            ScreenCapture.CaptureScreenshot(path);
        }
        sb.AppendLine("Queued snapshots in: " + outDir);
        Debug.Log(sb.ToString());
    }

    public static string RunAstronomicalSanityChecks()
    {
        var pune = SolarMath.GetCityPresetOrDefault(DefaultCity);
        var errors = new List<string>();

        var morning = SolarMath.Calculate(pune.latitude, pune.longitude, pune.timezoneOffsetHours, SummerSolsticeDay, 7.5f, 0f);
        var middaySummer = SolarMath.Calculate(pune.latitude, pune.longitude, pune.timezoneOffsetHours, SummerSolsticeDay, 12.5f, 0f);
        var evening = SolarMath.Calculate(pune.latitude, pune.longitude, pune.timezoneOffsetHours, SummerSolsticeDay, 17.0f, 0f);
        var middayWinter = SolarMath.Calculate(pune.latitude, pune.longitude, pune.timezoneOffsetHours, WinterSolsticeDay, 12.5f, 0f);
        var rotatedNorth = SolarMath.Calculate(pune.latitude, pune.longitude, pune.timezoneOffsetHours, SummerSolsticeDay, 7.5f, 90f);

        if (morning.elevationDeg <= 0f || morning.sunDirection.x <= 0.5f)
            errors.Add($"07:30 morning sun not in East (+X): el={morning.elevationDeg:F1}, dir={morning.sunDirection}");

        if (evening.elevationDeg <= 0f || evening.sunDirection.x >= -0.5f)
            errors.Add($"17:00 evening sun not in West (-X): el={evening.elevationDeg:F1}, dir={evening.sunDirection}");

        if (middayWinter.elevationDeg >= middaySummer.elevationDeg - 20f)
            errors.Add($"Winter midday ({middayWinter.elevationDeg:F1}°) not noticeably lower than Summer ({middaySummer.elevationDeg:F1}°)");

        if (middayWinter.sunDirection.z >= -0.3f)
            errors.Add($"Winter midday sun not in South (-Z): az={middayWinter.azimuthDeg:F1}, dir={middayWinter.sunDirection}");

        float expectedAz = Mathf.Repeat(morning.azimuthDeg + 90f, 360f);
        if (Mathf.Abs(Mathf.DeltaAngle(rotatedNorth.adjustedAzimuthDeg, expectedAz)) > 0.01f)
            errors.Add($"North offset +90° mismatch: got {rotatedNorth.adjustedAzimuthDeg:F2}, expected {expectedAz:F2}");

        if (!IsFinite(morning.sunDirection) || !IsFinite(middaySummer.sunDirection) || !IsFinite(middayWinter.sunDirection))
            errors.Add("Non-finite sunDirection detected.");

        if (errors.Count > 0)
            return "FAIL [Astro]: " + string.Join("; ", errors);

        return $"PASS [Astro]: Pune N=0° | 07:30 el={morning.elevationDeg:F1}° az={morning.azimuthDeg:F1}° (+X={morning.sunDirection.x:F2}) | " +
               $"17:00 el={evening.elevationDeg:F1}° az={evening.azimuthDeg:F1}° (-X={evening.sunDirection.x:F2}) | " +
               $"Jun21 12:30 el={middaySummer.elevationDeg:F1}° vs Dec21 12:30 el={middayWinter.elevationDeg:F1}° (-Z={middayWinter.sunDirection.z:F2})";
    }

    public static string RunCeilingAndRaycastChecks()
    {
        if (!TryGetRuntime(out var app, out var sun, out string err))
            return "FAIL [Ceiling]: " + err;

        var errors = new List<string>();
        var ceilings = app.GetCeilingRenderers();
        if (ceilings == null || ceilings.Count == 0)
            errors.Add("No ceiling renderers registered in default room.");

        app.SetCeilingRenderMode(InteriorPrototype.CeilingRenderMode.ShadowsOnly);
        if (ceilings != null)
        {
            foreach (var r in ceilings)
            {
                if (r == null) { errors.Add("Null ceiling renderer."); continue; }
                if (!r.enabled || r.shadowCastingMode != ShadowCastingMode.ShadowsOnly)
                    errors.Add($"Ceiling '{r.name}' expected enabled+ShadowsOnly, got enabled={r.enabled}, mode={r.shadowCastingMode}");
                var col = r.GetComponent<Collider>();
                if (col != null && col.enabled)
                    errors.Add($"Ceiling '{r.name}' has an enabled Collider and would block Orbit raycasts.");
            }
        }

        // Raycast from above the ceiling downward to room center — must hit floor/furniture, never ceiling
        Ray downRay = new Ray(new Vector3(0f, 10f, 0f), Vector3.down);
        if (!Physics.Raycast(downRay, out RaycastHit hit, 20f))
        {
            errors.Add("Downward raycast from y=10 hit nothing (expected floor/furniture).");
        }
        else if (hit.collider.name.IndexOf("Ceiling", StringComparison.OrdinalIgnoreCase) >= 0)
        {
            errors.Add($"Raycast blocked by ceiling collider: {hit.collider.name}");
        }

        // Verify Visible and Off modes toggle cleanly
        app.SetCeilingRenderMode(InteriorPrototype.CeilingRenderMode.Visible);
        if (ceilings != null && ceilings.Count > 0 && ceilings[0].shadowCastingMode != ShadowCastingMode.On)
            errors.Add("Ceiling Visible mode did not set ShadowCastingMode.On.");

        app.SetCeilingRenderMode(InteriorPrototype.CeilingRenderMode.Off);
        if (ceilings != null && ceilings.Count > 0 && ceilings[0].enabled)
            errors.Add("Ceiling Off mode did not disable renderer.");

        app.SetCeilingRenderMode(InteriorPrototype.CeilingRenderMode.ShadowsOnly);

        if (sun.SunLight == null || sun.SunLight.shadows != LightShadows.Soft)
            errors.Add("Directional Light missing or not using Soft shadows.");

        if (errors.Count > 0)
            return "FAIL [Ceiling/Raycast]: " + string.Join("; ", errors);

        return $"PASS [Ceiling/Raycast]: {ceilings.Count} ceiling slab(s), ShadowsOnly/Visible/Off verified, zero colliders, downward ray hit '{hit.collider.name}' at y={hit.point.y:F2}.";
    }

    public static string RunSaveLoadAndUndoChecks()
    {
        if (!TryGetRuntime(out var app, out var sun, out string err))
            return "FAIL [SaveLoad]: " + err;

        var errors = new List<string>();
        string initialJson = app.CaptureProject();

        try
        {
            // 1. Test v4 save/load roundtrip with modified environment
            sun.SetCityPreset("Delhi");
            sun.SetDayOfYear(WinterSolsticeDay);
            sun.SetTimeOfDay(16.25f);
            sun.SetNorthOffset(45f);
            app.CommitProjectState();

            string v4Json = app.CaptureProject();
            var parsedV4 = app.ParseProject(v4Json, false);
            if (parsedV4.version != 4)
                errors.Add($"Expected version 4, got {parsedV4.version}");
            if (parsedV4.environment == null)
                errors.Add("Parsed v4 environment is null.");

            // Mutate away, commit for Undo test, then restore v4
            sun.SetCityPreset("Chennai");
            sun.SetTimeOfDay(8.0f);
            sun.SetNorthOffset(180f);
            app.CommitProjectState();

            // Undo should return to Delhi / 16.25 / 45°
            app.UndoProject();
            if (sun.CityPreset != "Delhi" || Mathf.Abs(sun.TimeOfDayHours - 16.25f) > 0.01f || Mathf.Abs(sun.NorthOffsetDegrees - 45f) > 0.01f)
                errors.Add($"Undo failed: got city={sun.CityPreset}, time={sun.TimeOfDayHours:F2}, north={sun.NorthOffsetDegrees:F1}");

            // Redo should return to Chennai / 8.0 / 180°
            app.RedoProject();
            if (sun.CityPreset != "Chennai" || Mathf.Abs(sun.TimeOfDayHours - 8.0f) > 0.01f || Mathf.Abs(sun.NorthOffsetDegrees - 180f) > 0.01f)
                errors.Add($"Redo failed: got city={sun.CityPreset}, time={sun.TimeOfDayHours:F2}, north={sun.NorthOffsetDegrees:F1}");

            // Direct RestoreProject(v4)
            app.RestoreProject(parsedV4);
            if (sun.CityPreset != "Delhi" || sun.DayOfYear != WinterSolsticeDay || Mathf.Abs(sun.TimeOfDayHours - 16.25f) > 0.01f || Mathf.Abs(sun.NorthOffsetDegrees - 45f) > 0.01f)
                errors.Add($"RestoreProject(v4) mismatch: city={sun.CityPreset}, doy={sun.DayOfYear}, time={sun.TimeOfDayHours:F2}, north={sun.NorthOffsetDegrees:F1}");

            // 2. Test v3 backward compatibility (no environment block)
            string v3Json = "{\"version\":3,\"items\":[],\"surfaces\":[]}";
            var parsedV3 = app.ParseProject(v3Json, false);
            if (parsedV3 == null || parsedV3.environment == null)
                errors.Add("v3 JSON failed to parse or initialize default SiteEnvironmentData.");
            else if (parsedV3.environment.cityPreset != "Pune" || parsedV3.environment.dayOfYear != 172)
                errors.Add($"v3 default environment unexpected: city={parsedV3.environment.cityPreset}, doy={parsedV3.environment.dayOfYear}");

            // 3. Test out-of-range clamping
            string badRangeJson = "{\"version\":4,\"items\":[],\"surfaces\":[],\"environment\":{\"latitude\":999,\"longitude\":999,\"timezoneOffsetHours\":99,\"dayOfYear\":-5,\"timeOfDayHours\":40,\"northOffsetDegrees\":-30,\"totalFloors\":999}}";
            var clamped = app.ParseProject(badRangeJson, false);
            if (clamped.environment.latitude > 89f || clamped.environment.dayOfYear < 1 || clamped.environment.timeOfDayHours > 24f || clamped.environment.totalFloors > 60)
                errors.Add($"Range clamping failed: lat={clamped.environment.latitude}, doy={clamped.environment.dayOfYear}, time={clamped.environment.timeOfDayHours}, floors={clamped.environment.totalFloors}");
        }
        finally
        {
            var initial = app.ParseProject(initialJson, false);
            if (initial != null) app.RestoreProject(initial);
        }

        if (errors.Count > 0)
            return "FAIL [SaveLoad/Undo]: " + string.Join("; ", errors);

        return "PASS [SaveLoad/Undo]: v4 roundtrip, Undo/Redo, v3 backward-compat, and range clamping verified.";
    }

    public static string RunCustomFloorPlanCheck()
    {
        if (!TryGetRuntime(out var app, out var sun, out string err))
            return "FAIL [CustomPlan]: " + err;

        var errors = new List<string>();
        string initialJson = app.CaptureProject();

        try
        {
            var plan = BuildSampleInteriorAndBalconyPlan();
            app.GeneratePlan(plan);

            var ceilings = app.GetCeilingRenderers();
            if (ceilings == null || ceilings.Count != 1)
                errors.Add($"Expected exactly 1 ceiling slab (for Interior only, not Balcony), got {ceilings?.Count ?? 0}.");
            else
            {
                var r = ceilings[0];
                // Interior rect is x in [-3, 3], z in [-2.5, 2.5]; Balcony is z in [2.5, 4.3].
                // Ceiling center should be near (0, ~2.9, 0) and must NOT cover balcony center z=3.4.
                if (r.bounds.max.z > 2.8f)
                    errors.Add($"Ceiling slab extends over balcony! bounds.max.z={r.bounds.max.z:F2}");
                var cCol = r.GetComponent<Collider>();
                if (cCol != null && cCol.enabled)
                    errors.Add("Custom plan ceiling has an enabled Collider.");
                if (app.GetCeilingRenderMode() == InteriorPrototype.CeilingRenderMode.ShadowsOnly &&
                    (!r.enabled || r.shadowCastingMode != ShadowCastingMode.ShadowsOnly))
                    errors.Add("Custom plan ceiling did not inherit ShadowsOnly mode.");
            }
        }
        finally
        {
            var initial = app.ParseProject(initialJson, false);
            if (initial != null) app.RestoreProject(initial);
        }

        if (errors.Count > 0)
            return "FAIL [CustomPlan]: " + string.Join("; ", errors);

        return "PASS [CustomPlan]: Interior got 1 non-colliding ShadowsOnly ceiling slab; Balcony remained open to sky.";
    }

    public static FloorPlanEditor.Plan BuildSampleInteriorAndBalconyPlan()
    {
        var plan = new FloorPlanEditor.Plan { version = 2, width = 6f, depth = 5f, height = 2.8f, thickness = 0.15f };
        var southWall = new FloorPlanEditor.Wall
        {
            a = new Vector2(-3f, -2.5f),
            b = new Vector2(3f, -2.5f),
            openings = new List<FloorPlanEditor.Opening>
            {
                new FloorPlanEditor.Opening { center = 3.0f, width = 2.0f, height = 1.4f, sill = 0.9f }
            }
        };
        var eastWall = new FloorPlanEditor.Wall
        {
            a = new Vector2(3f, -2.5f),
            b = new Vector2(3f, 2.5f),
            openings = new List<FloorPlanEditor.Opening>
            {
                new FloorPlanEditor.Opening { center = 2.5f, width = 1.8f, height = 1.4f, sill = 0.9f }
            }
        };
        var northWall = new FloorPlanEditor.Wall
        {
            a = new Vector2(3f, 2.5f),
            b = new Vector2(-3f, 2.5f),
            openings = new List<FloorPlanEditor.Opening>
            {
                new FloorPlanEditor.Opening { center = 3.0f, width = 1.6f, height = 2.1f, sill = 0f }
            }
        };
        var westWall = new FloorPlanEditor.Wall
        {
            a = new Vector2(-3f, 2.5f),
            b = new Vector2(-3f, -2.5f)
        };
        plan.walls.AddRange(new[] { southWall, eastWall, northWall, westWall });

        plan.floorAreas.Add(new FloorPlanEditor.FloorArea
        {
            type = "Interior",
            rect = new Rect(-3f, -2.5f, 6f, 5f),
            elevation = 0f,
            slabThickness = 0.2f
        });
        plan.floorAreas.Add(new FloorPlanEditor.FloorArea
        {
            type = "Balcony",
            rect = new Rect(-2f, 2.5f, 4f, 1.8f),
            elevation = 0f,
            slabThickness = 0.2f,
            finishColor = new Color(0.68f, 0.65f, 0.60f)
        });
        return plan;
    }

    public static string SetSnapshotState(string stateName)
    {
        if (!TryGetRuntime(out var app, out var sun, out string err))
            return "FAIL [Snapshot]: " + err;

        sun.ToggleAnimation(false);
        sun.SetCityPreset(DefaultCity);
        sun.SetNorthOffset(0f);

        switch (stateName)
        {
            case "0730_East":
                sun.SetDayOfYear(SummerSolsticeDay);
                sun.SetTimeOfDay(7.5f);
                app.SetCeilingRenderMode(InteriorPrototype.CeilingRenderMode.ShadowsOnly);
                break;
            case "1230_ShadowsOnly":
                sun.SetDayOfYear(SummerSolsticeDay);
                sun.SetTimeOfDay(12.5f);
                app.SetCeilingRenderMode(InteriorPrototype.CeilingRenderMode.ShadowsOnly);
                break;
            case "1230_CeilingOff":
                sun.SetDayOfYear(SummerSolsticeDay);
                sun.SetTimeOfDay(12.5f);
                app.SetCeilingRenderMode(InteriorPrototype.CeilingRenderMode.Off);
                break;
            case "1230_CeilingVisible":
                sun.SetDayOfYear(SummerSolsticeDay);
                sun.SetTimeOfDay(12.5f);
                app.SetCeilingRenderMode(InteriorPrototype.CeilingRenderMode.Visible);
                break;
            case "1700_West":
                sun.SetDayOfYear(SummerSolsticeDay);
                sun.SetTimeOfDay(17.0f);
                app.SetCeilingRenderMode(InteriorPrototype.CeilingRenderMode.ShadowsOnly);
                break;
            case "Dec21_1230_Winter":
                sun.SetDayOfYear(WinterSolsticeDay);
                sun.SetTimeOfDay(12.5f);
                app.SetCeilingRenderMode(InteriorPrototype.CeilingRenderMode.ShadowsOnly);
                break;
            case "CustomPlan_0930":
                app.GeneratePlan(BuildSampleInteriorAndBalconyPlan());
                sun.SetDayOfYear(WinterSolsticeDay);
                sun.SetTimeOfDay(9.5f);
                app.SetCeilingRenderMode(InteriorPrototype.CeilingRenderMode.ShadowsOnly);
                break;
            default:
                return "FAIL [Snapshot]: Unknown state " + stateName;
        }

        var s = sun.CurrentSun;
        return $"STATE [{stateName}]: {sun.CityPreset} doy={sun.DayOfYear} t={sun.TimeOfDayHours:F2}h el={s.elevationDeg:F1}° az={s.azimuthDeg:F1}° ceiling={app.GetCeilingRenderMode()}";
    }

    public static string RunAllPlayModeChecks()
    {
        var sb = new StringBuilder();
        sb.AppendLine(RunAstronomicalSanityChecks());
        sb.AppendLine(RunCeilingAndRaycastChecks());
        sb.AppendLine(RunSaveLoadAndUndoChecks());
        sb.AppendLine(RunCustomFloorPlanCheck());
        return sb.ToString();
    }

    static bool TryGetRuntime(out InteriorPrototype app, out SunlightController sun, out string error)
    {
        app = UnityEngine.Object.FindAnyObjectByType<InteriorPrototype>();
        sun = UnityEngine.Object.FindAnyObjectByType<SunlightController>();
        if (app == null) { error = "InteriorPrototype not found in scene."; return false; }
        if (sun == null) { error = "SunlightController not found in scene."; return false; }
        error = null;
        return true;
    }

    static bool IsFinite(Vector3 v) => float.IsFinite(v.x) && float.IsFinite(v.y) && float.IsFinite(v.z);
}

```

---

## 14. Assets/Editor/Phase2VerifyTools.cs
```csharp
using System;
using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

public static class Phase2VerifyTools
{
    public const string DefaultCity = "Pune";
    public const int SummerSolsticeDay = 172; // Jun 21

    [MenuItem("Tools/Phase 2/Verify Walkthrough & Lighting")]
    public static void VerifyWalkthroughAndLighting()
    {
        var sb = new StringBuilder();
        sb.AppendLine("=== Phase 2 Verification ===");

        if (!Application.isPlaying)
        {
            sb.AppendLine("Enter Play Mode to run live Phase 2 Walkthrough, Collision, Lighting, Palette, and Persistence checks.");
            Debug.Log(sb.ToString());
            return;
        }

        sb.AppendLine(RunAllPlayModeChecks());
        Debug.Log(sb.ToString());
    }

    public static string RunAllPlayModeChecks()
    {
        var sb = new StringBuilder();
        sb.AppendLine(RunCapsuleDimensionCheck());
        sb.AppendLine(RunModeSwitchAndNoFightCheck());
        sb.AppendLine(RunUnobstructedSpawnCheck());
        sb.AppendLine(RunDoorwayAndCollisionCheck());
        sb.AppendLine(RunSunAndIndoorLightingCheck());
        sb.AppendLine(RunPaletteShadeAndPersistenceCheck());
        return sb.ToString();
    }

    public static string RunCapsuleDimensionCheck()
    {
        if (!TryGetRuntime(out _, out _, out var wt, out _, out string err))
            return "FAIL [Capsule]: " + err;

        var errors = new List<string>();
        var cc = wt.Character;
        if (cc == null)
        {
            errors.Add("WalkthroughController.Character is null.");
        }
        else
        {
            float diameter = cc.radius * 2f;
            if (Mathf.Abs(cc.radius - 0.26f) > 0.001f)
                errors.Add($"Expected radius 0.26f, got {cc.radius:F3}f.");
            if (diameter > 0.56f)
                errors.Add($"Capsule diameter {diameter:F3}m exceeds 0.56m doorway-safe limit.");
            if (Mathf.Abs(cc.stepOffset - 0.25f) > 0.001f)
                errors.Add($"Expected stepOffset 0.25f, got {cc.stepOffset:F3}f.");
            if (Mathf.Abs(cc.height - 1.72f) > 0.01f)
                errors.Add($"Expected height 1.72f, got {cc.height:F3}f.");
            if (Mathf.Abs(cc.skinWidth - 0.03f) > 0.005f)
                errors.Add($"Expected skinWidth 0.03f, got {cc.skinWidth:F3}f.");
            if (Mathf.Abs(cc.slopeLimit - 45f) > 0.1f)
                errors.Add($"Expected slopeLimit 45f, got {cc.slopeLimit:F1}f.");
        }

        float prevEye = wt.EyeHeight;
        wt.SetEyeHeight(0.5f);
        if (Mathf.Abs(wt.EyeHeight - WalkthroughController.MinEyeHeight) > 0.001f)
            errors.Add($"EyeHeight lower clamp failed: got {wt.EyeHeight:F3}.");
        wt.SetEyeHeight(3.0f);
        if (Mathf.Abs(wt.EyeHeight - WalkthroughController.MaxEyeHeight) > 0.001f)
            errors.Add($"EyeHeight upper clamp failed: got {wt.EyeHeight:F3}.");
        wt.SetEyeHeight(prevEye);

        if (errors.Count > 0)
            return "FAIL [Capsule]: " + string.Join("; ", errors);

        return $"PASS [Capsule]: radius={cc.radius:F2}m (diameter={cc.radius * 2f:F2}m <= 0.56m), height={cc.height:F2}m, stepOffset={cc.stepOffset:F2}m, eyeHeight={wt.EyeHeight:F2}m.";
    }

    public static string RunModeSwitchAndNoFightCheck()
    {
        if (!TryGetRuntime(out var app, out _, out var wt, out _, out string err))
            return "FAIL [ModeSwitch]: " + err;

        var errors = new List<string>();
        var cam = Camera.main;
        if (cam == null) return "FAIL [ModeSwitch]: Camera.main is null.";

        bool origWalls = app.GetWallsVisible();
        var origCeiling = app.GetCeilingRenderMode();
        bool origTopDown = app.GetTopDownView();

        try
        {
            if (app.IsWalkthroughActive) app.ExitWalkthrough();

            // Set distinctive prior Orbit state
            app.SetTopDownView(false);
            app.SetWallsVisible(false);
            app.SetCeilingRenderMode(InteriorPrototype.CeilingRenderMode.ShadowsOnly);

            app.EnterWalkthrough();

            if (app.CurrentCameraMode != InteriorPrototype.CameraMode.Walkthrough || !app.IsWalkthroughActive || !wt.IsActive)
                errors.Add($"EnterWalkthrough did not activate Walkthrough mode (mode={app.CurrentCameraMode}, wt.IsActive={wt.IsActive}).");
            if (!app.GetWallsVisible())
                errors.Add("EnterWalkthrough did not force walls visible.");
            if (app.GetCeilingRenderMode() != InteriorPrototype.CeilingRenderMode.Visible)
                errors.Add($"EnterWalkthrough did not set ceiling Visible (got {app.GetCeilingRenderMode()}).");

            var ceilings = app.GetCeilingRenderers();
            if (ceilings != null && ceilings.Count > 0 && (!ceilings[0].enabled || ceilings[0].shadowCastingMode != ShadowCastingMode.On))
                errors.Add("Ceiling renderer not enabled + ShadowCastingMode.On in Walkthrough.");

            if (cam.orthographic)
                errors.Add("Camera remained orthographic in Walkthrough.");
            if (Mathf.Abs(cam.fieldOfView - 65f) > 0.1f)
                errors.Add($"Expected Walkthrough FOV 65, got {cam.fieldOfView:F1}.");

            // Check editor chrome hidden and WalkthroughHudBar visible
            var topBar = FindSceneObjectByName("TopBar");
            var sideBar = FindSceneObjectByName("ModeSidebar");
            var bottomHelp = FindSceneObjectByName("BottomHelpBar");
            var wtHud = FindSceneObjectByName("WalkthroughHudBar");
            if (topBar != null && topBar.activeInHierarchy)
                errors.Add("TopBar remained visible during Walkthrough.");
            if (sideBar != null && sideBar.activeInHierarchy)
                errors.Add("ModeSidebar remained visible during Walkthrough.");
            if (bottomHelp != null && bottomHelp.activeInHierarchy)
                errors.Add("BottomHelpBar remained visible during Walkthrough.");
            if (wtHud == null || !wtHud.activeInHierarchy)
                errors.Add("WalkthroughHudBar not active during Walkthrough.");

            // Verify Orbit camera does not fight Walkthrough camera
            Vector3 expectedCamPos = wt.Character.transform.position + Vector3.up * wt.EyeHeight;
            if (Vector3.Distance(cam.transform.position, expectedCamPos) > 0.05f)
                errors.Add($"Camera position mismatch in Walkthrough: cam={cam.transform.position}, expected={expectedCamPos}.");

            // Exit Walkthrough and verify exact restoration
            app.ExitWalkthrough();

            if (app.CurrentCameraMode != InteriorPrototype.CameraMode.Orbit || app.IsWalkthroughActive || wt.IsActive)
                errors.Add($"ExitWalkthrough did not restore Orbit mode (mode={app.CurrentCameraMode}, wt.IsActive={wt.IsActive}).");
            if (app.GetWallsVisible())
                errors.Add("ExitWalkthrough did not restore prior wallsVisible=false.");
            if (app.GetCeilingRenderMode() != InteriorPrototype.CeilingRenderMode.ShadowsOnly)
                errors.Add($"ExitWalkthrough did not restore ShadowsOnly ceiling (got {app.GetCeilingRenderMode()}).");
            if (Mathf.Abs(cam.fieldOfView - 60f) > 0.1f)
                errors.Add($"ExitWalkthrough did not restore FOV 60 (got {cam.fieldOfView:F1}).");
            if (topBar != null && !topBar.activeInHierarchy)
                errors.Add("TopBar was not restored after exiting Walkthrough.");
            if (wtHud != null && wtHud.activeInHierarchy)
                errors.Add("WalkthroughHudBar remained visible after exiting Walkthrough.");

            // Verify TopDown mode restoration roundtrip
            app.SetTopDownView(true);
            if (app.CurrentCameraMode != InteriorPrototype.CameraMode.TopDown)
                errors.Add($"SetTopDownView(true) did not set CameraMode.TopDown (got {app.CurrentCameraMode}).");
            app.EnterWalkthrough();
            app.ExitWalkthrough();
            if (app.CurrentCameraMode != InteriorPrototype.CameraMode.TopDown || !app.GetTopDownView())
                errors.Add($"ExitWalkthrough did not restore TopDown mode (mode={app.CurrentCameraMode}, topDown={app.GetTopDownView()}).");
        }
        finally
        {
            if (app.IsWalkthroughActive) app.ExitWalkthrough();
            app.SetTopDownView(origTopDown);
            app.SetWallsVisible(origWalls);
            app.SetCeilingRenderMode(origCeiling);
        }

        if (errors.Count > 0)
            return "FAIL [ModeSwitch]: " + string.Join("; ", errors);

        return "PASS [ModeSwitch]: Enter/Exit hides & restores editor chrome, walls, ShadowsOnly ceiling, FOV (65/60), Orbit & TopDown modes cleanly.";
    }

    public static string RunUnobstructedSpawnCheck()
    {
        if (!TryGetRuntime(out var app, out _, out var wt, out _, out string err))
            return "FAIL [UnobstructedSpawn]: " + err;

        var errors = new List<string>();
        string initialJson = app.CaptureProject();

        try
        {
            if (app.IsWalkthroughActive) app.ExitWalkthrough();

            // Restore default room with a large Double Bed directly at (0, 0, 0)
            var state = new InteriorPrototype.ProjectData
            {
                version = 4,
                items = new List<InteriorPrototype.ItemData>
                {
                    new InteriorPrototype.ItemData
                    {
                        kind = "Double Bed",
                        position = new Vector3(0f, 0f, 0f),
                        rotation = 0f,
                        color = LightingAtmosphereController.TropicalPaletteColors[1]
                    }
                }
            };
            app.RestoreProject(state);
            Physics.SyncTransforms();

            app.EnterWalkthrough();
            Vector3 playerPos = wt.Character.transform.position;
            float horizDist = new Vector2(playerPos.x, playerPos.z).magnitude;

            // Double Bed footprint is 1.8m x 2.1m centered at (0,0,0) -> half-extents 0.9m x 1.05m
            if (horizDist < 0.85f)
                errors.Add($"Player spawned inside Double Bed at origin! pos={playerPos}, dist={horizDist:F2}m.");

            // Check no overlap with bed colliders at spawn point
            float checkR = wt.Character.radius * 0.9f;
            Vector3 p0 = playerPos + Vector3.up * (checkR + 0.08f);
            Vector3 p1 = playerPos + Vector3.up * (wt.Character.height - checkR);
            Collider[] hits = Physics.OverlapCapsule(p0, p1, checkR, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            foreach (var h in hits)
            {
                if (h == null || h == wt.Character || h.transform.IsChildOf(wt.Character.transform)) continue;
                var sc = h.GetComponent<InteriorPrototype.SurfaceClassifier>();
                if (sc != null && (sc.category == InteriorPrototype.SurfaceCategory.Floor || sc.category == InteriorPrototype.SurfaceCategory.Ceiling))
                    continue;
                errors.Add($"Spawn capsule overlaps collider '{h.name}' at {playerPos}.");
            }
        }
        finally
        {
            if (app.IsWalkthroughActive) app.ExitWalkthrough();
            var initial = app.ParseProject(initialJson, false);
            if (initial != null) app.RestoreProject(initial);
        }

        if (errors.Count > 0)
            return "FAIL [UnobstructedSpawn]: " + string.Join("; ", errors);

        return "PASS [UnobstructedSpawn]: Double Bed at (0,0,0) avoided; player spawned at clear unobstructed floor position.";
    }

    public static string RunDoorwayAndCollisionCheck()
    {
        if (!TryGetRuntime(out var app, out _, out var wt, out _, out string err))
            return "FAIL [Collision]: " + err;

        var errors = new List<string>();
        string initialJson = app.CaptureProject();

        try
        {
            if (app.IsWalkthroughActive) app.ExitWalkthrough();

            // --- Part A: Default room 1.0m door, solid wall, carpet step-over, sofa block ---
            var defaultState = new InteriorPrototype.ProjectData
            {
                version = 4,
                items = new List<InteriorPrototype.ItemData>
                {
                    new InteriorPrototype.ItemData
                    {
                        kind = "Carpet",
                        position = new Vector3(-2.0f, 0f, 0.5f),
                        rotation = 0f,
                        color = LightingAtmosphereController.TropicalPaletteColors[2]
                    },
                    new InteriorPrototype.ItemData
                    {
                        kind = "3-Seater Sofa",
                        position = new Vector3(2.0f, 0f, 0.5f),
                        rotation = 0f,
                        color = LightingAtmosphereController.TropicalPaletteColors[3]
                    }
                }
            };
            app.RestoreProject(defaultState);
            Physics.SyncTransforms();

            app.EnterWalkthrough();

            // 1. Walk cleanly through default 1.0m door at (0, *, -3)
            wt.TeleportTo(new Vector3(0f, 0.02f, -2.0f), 180f, 0f);
            for (int i = 0; i < 15; i++) wt.MoveStep(new Vector3(0f, 0f, -0.12f));
            float zAfterDefaultDoor = wt.Character.transform.position.z;
            if (zAfterDefaultDoor > -3.35f)
                errors.Add($"Failed to glide through default 1.0m door at z=-3: stopped at z={zAfterDefaultDoor:F2}.");

            // 2. Blocked by solid back wall at (2.0, *, -3)
            wt.TeleportTo(new Vector3(2.0f, 0.02f, -2.0f), 180f, 0f);
            for (int i = 0; i < 15; i++) wt.MoveStep(new Vector3(0f, 0f, -0.12f));
            float zAgainstWall = wt.Character.transform.position.z;
            if (zAgainstWall < -2.9f)
                errors.Add($"Passed through solid wall at z=-3! pos.z={zAgainstWall:F2}.");

            // 3. Step smoothly over Carpet at (-2.0, 0, 0.5) (footprint 2.4m x 1.6m)
            wt.TeleportTo(new Vector3(-3.4f, 0.02f, 0.5f), 90f, 0f);
            for (int i = 0; i < 24; i++) wt.MoveStep(new Vector3(0.12f, 0f, 0f));
            float xAfterCarpet = wt.Character.transform.position.x;
            if (xAfterCarpet < -0.7f)
                errors.Add($"Got stuck on Carpet: stopped at x={xAfterCarpet:F2} (expected > -0.7).");

            // 4. Blocked by 3-Seater Sofa at (2.0, 0, 0.5) (footprint 2.1m x 0.9m)
            wt.TeleportTo(new Vector3(2.0f, 0.02f, -1.0f), 0f, 0f);
            for (int i = 0; i < 18; i++) wt.MoveStep(new Vector3(0f, 0f, 0.12f));
            float zAgainstSofa = wt.Character.transform.position.z;
            if (zAgainstSofa > 0.15f)
                errors.Add($"Walked through 3-Seater Sofa at z=0.5! pos.z={zAgainstSofa:F2}.");

            app.ExitWalkthrough();
        }
        finally
        {
            if (app.IsWalkthroughActive) app.ExitWalkthrough();
            var initial = app.ParseProject(initialJson, false);
            if (initial != null) app.RestoreProject(initial);
        }

        if (errors.Count > 0)
            return "FAIL [Collision-Default]: " + string.Join("; ", errors);

        return "PASS [Collision-Default]: 1.0m door, carpet step-over, solid wall block, and 3-Seater Sofa block verified.";
    }

    public static string SetupTraced09mDoorPlan()
    {
        if (!TryGetRuntime(out var app, out _, out _, out _, out string err))
            return "FAIL [TracedDoorSetup]: " + err;

        if (app.IsWalkthroughActive) app.ExitWalkthrough();
        app.GeneratePlan(BuildTraced09mDoorBalconyPlan());
        return "OK [TracedDoorSetup]: Generated traced 0.9m door + balcony plan (await 1 frame for Destroy() before walking).";
    }

    public static string VerifyTraced09mDoorWalkthrough()
    {
        if (!TryGetRuntime(out var app, out _, out var wt, out _, out string err))
            return "FAIL [Collision-09mDoor]: " + err;

        var errors = new List<string>();
        try
        {
            Physics.SyncTransforms();
            app.EnterWalkthrough();

            // 1. Walk cleanly through 0.9m door at (0, *, 2.5) onto balcony (z in [2.5, 4.3])
            wt.TeleportTo(new Vector3(0f, 0.02f, 1.5f), 0f, 0f);
            for (int i = 0; i < 16; i++) wt.MoveStep(new Vector3(0f, 0f, 0.12f));
            float zOnBalcony = wt.Character.transform.position.z;
            if (zOnBalcony < 3.05f)
                errors.Add($"Failed to glide through traced 0.9m door at z=2.5 onto balcony: stopped at z={zOnBalcony:F2}.");

            // 2. Continue walking to balcony railing at z=4.3 -> must be blocked
            for (int i = 0; i < 16; i++) wt.MoveStep(new Vector3(0f, 0f, 0.12f));
            float zAtRailing = wt.Character.transform.position.z;
            if (zAtRailing > 4.25f)
                errors.Add($"Passed through balcony railing at z=4.3! pos.z={zAtRailing:F2}.");
        }
        finally
        {
            if (app.IsWalkthroughActive) app.ExitWalkthrough();
        }

        if (errors.Count > 0)
            return "FAIL [Collision-09mDoor]: " + string.Join("; ", errors);

        return "PASS [Collision-09mDoor]: Glided cleanly through traced 0.9m door onto balcony and blocked by balcony railing.";
    }

    public static string RunSunAndIndoorLightingCheck()
    {
        if (!TryGetRuntime(out var app, out var sun, out _, out var lc, out string err))
            return "FAIL [Lighting]: " + err;

        var errors = new List<string>();
        string initialJson = app.CaptureProject();

        try
        {
            // Ensure room has lamps
            var state = BuildFurnishedDemoProject();
            app.RestoreProject(state);

            sun.ToggleAnimation(false);
            sun.SetCityPreset(DefaultCity);
            sun.SetDayOfYear(SummerSolsticeDay);
            sun.SetNorthOffset(0f);

            // 1. 09:30 AM Lights OFF
            sun.SetTimeOfDay(9.5f);
            lc.SetMasterLightsOn(false);

            if (sun.CurrentSun.elevationDeg < 20f)
                errors.Add($"09:30 AM sun elevation unexpectedly low: {sun.CurrentSun.elevationDeg:F1}°.");

            int lampCount = 0;
            foreach (var it in app.GetAllItems())
            {
                if (it.light == null) continue;
                lampCount++;
                if (it.light.enabled)
                    errors.Add($"Lamp '{it.data.kind}' stayed enabled with MasterLightsOn=false.");
                var fix = it.root != null ? it.root.transform.Find("Fixture") : null;
                if (fix != null)
                {
                    var r = fix.GetComponent<Renderer>();
                    if (r != null && r.sharedMaterial != null && r.sharedMaterial.HasProperty("_EmissionColor"))
                    {
                        Color em = r.sharedMaterial.GetColor("_EmissionColor");
                        if (em.maxColorComponent > 0.01f)
                            errors.Add($"Lamp '{it.data.kind}' fixture still emissive when OFF: {em}.");
                    }
                }
            }
            if (lampCount == 0)
                errors.Add("No lamp items found to verify indoor lighting.");

            // 2. 17:30 PM Golden Hour + Warm2700K ON + Emissive Fixture check
            sun.SetTimeOfDay(17.5f);
            lc.SetMasterLightsOn(true);
            lc.SetLightingPreset("Warm2700K");

            Color expected2700 = Mathf.CorrelatedColorTemperatureToRGB(2700f);
            int emissiveChecked = 0;
            foreach (var it in app.GetAllItems())
            {
                if (it.light == null) continue;
                if (!it.light.enabled)
                    errors.Add($"Lamp '{it.data.kind}' not enabled with MasterLightsOn=true.");
                if (Vector3.Distance(new Vector3(it.light.color.r, it.light.color.g, it.light.color.b),
                                     new Vector3(expected2700.r, expected2700.g, expected2700.b)) > 0.03f)
                    errors.Add($"Lamp '{it.data.kind}' color mismatch for 2700K.");

                var fix = it.root != null ? it.root.transform.Find("Fixture") : null;
                if (fix != null)
                {
                    var r = fix.GetComponent<Renderer>();
                    if (r != null && r.sharedMaterial != null && r.sharedMaterial.HasProperty("_EmissionColor"))
                    {
                        emissiveChecked++;
                        Color em = r.sharedMaterial.GetColor("_EmissionColor");
                        if (!r.sharedMaterial.IsKeywordEnabled("_EMISSION") || em.maxColorComponent < 0.5f)
                            errors.Add($"Lamp '{it.data.kind}' fixture emission missing when ON: kw={r.sharedMaterial.IsKeywordEnabled("_EMISSION")}, em={em}.");
                    }
                }
            }
            if (emissiveChecked == 0)
                errors.Add("No lamp Fixture renderers found to verify emissive glow.");

            // 3. 21:00 PM Night: Warm2700K vs Neutral4000K vs Daylight6000K + Dusk ambient safeguard
            sun.SetTimeOfDay(21.0f);
            if (!sun.CurrentSun.isNight)
                errors.Add($"Expected isNight=true at 21:00 PM, got el={sun.CurrentSun.elevationDeg:F1}°.");

            lc.SetLightingPreset("Warm2700K");
            Color warmCol = GetFirstLampColor(app);
            Color nightAmbientOn = RenderSettings.ambientLight;

            lc.SetLightingPreset("Neutral4000K");
            Color neutralCol = GetFirstLampColor(app);

            lc.SetLightingPreset("Daylight6000K");
            Color coolCol = GetFirstLampColor(app);

            if (warmCol.r <= warmCol.b)
                errors.Add($"Warm2700K lamp color not warm (r={warmCol.r:F2}, b={warmCol.b:F2}).");
            if (coolCol.b <= warmCol.b + 0.15f)
                errors.Add($"Daylight6000K not noticeably cooler than Warm2700K (6000K.b={coolCol.b:F2} vs 2700K.b={warmCol.b:F2}).");
            if (neutralCol.b <= warmCol.b + 0.05f || neutralCol.b >= coolCol.b)
                errors.Add($"Neutral4000K blue channel ({neutralCol.b:F2}) not between 2700K ({warmCol.b:F2}) and 6000K ({coolCol.b:F2}).");

            // Dusk ambient safeguard: ON should lift ambient above OFF
            lc.SetMasterLightsOn(false);
            Color nightAmbientOff = RenderSettings.ambientLight;
            if (nightAmbientOn.maxColorComponent < 0.10f)
                errors.Add($"Dusk ambient safeguard too dark with lights ON: max={nightAmbientOn.maxColorComponent:F3}.");
            if (nightAmbientOn.maxColorComponent <= nightAmbientOff.maxColorComponent + 0.03f)
                errors.Add($"Dusk ambient safeguard did not boost night ambient (ON={nightAmbientOn.maxColorComponent:F3}, OFF={nightAmbientOff.maxColorComponent:F3}).");
        }
        finally
        {
            var initial = app.ParseProject(initialJson, false);
            if (initial != null) app.RestoreProject(initial);
        }

        if (errors.Count > 0)
            return "FAIL [Lighting]: " + string.Join("; ", errors);

        return "PASS [Lighting]: 09:30 OFF, 17:30 Warm2700K + emissive fixtures, 21:00 2700K/4000K/6000K & dusk ambient safeguard verified.";
    }

    public static string RunPaletteShadeAndPersistenceCheck()
    {
        if (!TryGetRuntime(out var app, out _, out var wt, out var lc, out string err))
            return "FAIL [Palette/SaveLoad]: " + err;

        var errors = new List<string>();
        string initialJson = app.CaptureProject();

        try
        {
            // 1. Tropical palette check
            var palette = app.GetPaletteColors();
            if (palette == null || palette.Length != 8)
                errors.Add($"Expected 8 tropical palette colors, got {palette?.Length ?? 0}.");
            if (LightingAtmosphereController.TropicalSwatches.Length != 8)
                errors.Add($"Expected 8 TropicalSwatches, got {LightingAtmosphereController.TropicalSwatches.Length}.");

            // 2. HSV shade adjuster check
            Color beige = LightingAtmosphereController.TropicalPaletteColors[1]; // Soft Beige
            Color lighter = LightingAtmosphereController.AdjustColorShade(beige, 0.12f, 1.0f);
            Color darker = LightingAtmosphereController.AdjustColorShade(beige, -0.18f, 1.0f);
            Color vivid = LightingAtmosphereController.AdjustColorShade(beige, 0f, 1.35f);
            Color muted = LightingAtmosphereController.AdjustColorShade(beige, 0f, 0.5f);

            Color.RGBToHSV(lighter, out _, out _, out float vLight);
            Color.RGBToHSV(darker, out _, out _, out float vDark);
            Color.RGBToHSV(vivid, out _, out float sVivid, out _);
            Color.RGBToHSV(muted, out _, out float sMuted, out _);

            if (vLight <= vDark + 0.15f)
                errors.Add($"HSV lightness offset ineffective: vLight={vLight:F2}, vDark={vDark:F2}.");
            if (sVivid <= sMuted + 0.05f)
                errors.Add($"HSV saturation scale ineffective: sVivid={sVivid:F2}, sMuted={sMuted:F2}.");

            // 3. Paint two adjacent wall faces with shaded tropical colors + Undo/Redo check
            app.SetWallsVisible(true);
            app.CommitProjectState(); // Establish clean baseline in Undo history
            Renderer face0 = null, face1 = null;
            foreach (var sc in UnityEngine.Object.FindObjectsByType<InteriorPrototype.SurfaceClassifier>())
            {
                if (sc == null || !sc.gameObject.activeInHierarchy || sc.category != InteriorPrototype.SurfaceCategory.Wall) continue;
                string n = sc.gameObject.name;
                if (!n.StartsWith("sample-face-", StringComparison.Ordinal) && !n.Contains(":side")) continue;
                var r = sc.GetComponent<Renderer>();
                if (r == null || r.sharedMaterial == null) continue;
                if (face0 == null) face0 = r;
                else if (face1 == null && r.gameObject.name != face0.gameObject.name) { face1 = r; break; }
            }
            if (face0 != null && face1 != null)
            {
                string face0Name = face0.gameObject.name;
                string face1Name = face1.gameObject.name;
                Color origFace0 = face0.sharedMaterial.color;

                app.SetCurrentActiveColor(LightingAtmosphereController.TropicalPaletteColors[1]); // Soft Beige
                lc.SetShadeAdjustments(-0.12f, 1.2f);
                Color shadedBeige = app.GetAdjustedActiveColor();
                face0.sharedMaterial.color = shadedBeige;

                app.SetCurrentActiveColor(LightingAtmosphereController.TropicalPaletteColors[4]); // Muted Terracotta
                lc.SetShadeAdjustments(0.08f, 0.85f);
                Color shadedTerra = app.GetAdjustedActiveColor();
                face1.sharedMaterial.color = shadedTerra;

                app.CommitProjectState();

                // Undo should revert face0 back to origFace0
                app.UndoProject();
                var f0Undo = FindWallFaceByName(face0Name);
                if (f0Undo == null || ColorDiff(f0Undo.sharedMaterial.color, origFace0) > 0.02f)
                    errors.Add("Undo did not restore prior wall paint color.");

                // Redo should restore shadedBeige & shadedTerra
                app.RedoProject();
                var f0Redo = FindWallFaceByName(face0Name);
                var f1Redo = FindWallFaceByName(face1Name);
                if (f0Redo == null || f1Redo == null || ColorDiff(f0Redo.sharedMaterial.color, shadedBeige) > 0.02f || ColorDiff(f1Redo.sharedMaterial.color, shadedTerra) > 0.02f)
                    errors.Add("Redo did not restore shaded tropical wall paint colors.");
            }
            else
            {
                errors.Add("Could not find paintable wall faces to test Undo/Redo painting.");
            }

            // 4. Phase 2 v4 JSON Save/Load roundtrip
            lc.SetMasterLightsOn(false);
            lc.SetColorTemperatureKelvin(4200f);
            lc.SetGlobalLightMultiplier(1.35f);
            wt.SetEyeHeight(1.75f);

            string v4Json = app.CaptureProject();
            var parsedV4 = app.ParseProject(v4Json, false);
            if (parsedV4.version != 4 || parsedV4.environment == null)
                errors.Add("Captured v4 JSON invalid.");

            // Mutate away
            lc.SetMasterLightsOn(true);
            lc.SetColorTemperatureKelvin(2700f);
            lc.SetGlobalLightMultiplier(0.6f);
            wt.SetEyeHeight(1.50f);

            // Restore and verify
            app.RestoreProject(parsedV4);
            if (lc.MasterLightsOn != false)
                errors.Add($"RestoreProject failed for indoorLightsMasterOn: got {lc.MasterLightsOn}.");
            if (Mathf.Abs(lc.ColorTemperatureKelvin - 4200f) > 1f)
                errors.Add($"RestoreProject failed for indoorLightKelvin: got {lc.ColorTemperatureKelvin:F1}.");
            if (Mathf.Abs(lc.GlobalLightMultiplier - 1.35f) > 0.01f)
                errors.Add($"RestoreProject failed for indoorAmbientMultiplier: got {lc.GlobalLightMultiplier:F2}.");
            if (Mathf.Abs(wt.EyeHeight - 1.75f) > 0.01f)
                errors.Add($"RestoreProject failed for walkthroughEyeHeight: got {wt.EyeHeight:F2}.");

            // 5. Phase 1 v4 backward compatibility (Phase 2 fields absent in environment JSON)
            string phase1V4Json = "{\"version\":4,\"items\":[],\"surfaces\":[],\"environment\":{\"latitude\":18.5204,\"longitude\":73.8567,\"timezoneOffsetHours\":5.5,\"dayOfYear\":172,\"timeOfDayHours\":9.5,\"northOffsetDegrees\":0,\"cityPreset\":\"Pune\"}}";
            var parsedP1 = app.ParseProject(phase1V4Json, false);
            if (parsedP1 == null || parsedP1.environment == null)
            {
                errors.Add("Phase 1 v4 JSON failed to parse.");
            }
            else
            {
                if (!parsedP1.environment.indoorLightsMasterOn)
                    errors.Add("Phase 1 v4 compat: expected indoorLightsMasterOn=true default.");
                if (Mathf.Abs(parsedP1.environment.indoorLightKelvin - 3200f) > 1f)
                    errors.Add($"Phase 1 v4 compat: expected indoorLightKelvin=3200, got {parsedP1.environment.indoorLightKelvin:F1}.");
                if (Mathf.Abs(parsedP1.environment.walkthroughEyeHeight - 1.60f) > 0.01f)
                    errors.Add($"Phase 1 v4 compat: expected walkthroughEyeHeight=1.60, got {parsedP1.environment.walkthroughEyeHeight:F2}.");
                if (Mathf.Abs(parsedP1.environment.indoorAmbientMultiplier - 1f) > 0.01f)
                    errors.Add($"Phase 1 v4 compat: expected indoorAmbientMultiplier=1.0, got {parsedP1.environment.indoorAmbientMultiplier:F2}.");
            }

            // 6. Clamping of out-of-range Phase 2 fields
            string badRangeJson = "{\"version\":4,\"items\":[],\"surfaces\":[],\"environment\":{\"indoorLightKelvin\":99999,\"walkthroughEyeHeight\":9.5,\"indoorAmbientMultiplier\":10.0}}";
            var clamped = app.ParseProject(badRangeJson, false);
            if (clamped.environment.indoorLightKelvin > 6500f || clamped.environment.walkthroughEyeHeight > 1.85f || clamped.environment.indoorAmbientMultiplier > 2f)
                errors.Add($"Phase 2 field clamping failed: K={clamped.environment.indoorLightKelvin}, eye={clamped.environment.walkthroughEyeHeight}, mult={clamped.environment.indoorAmbientMultiplier}.");
        }
        finally
        {
            lc.ResetShadeAdjustments();
            var initial = app.ParseProject(initialJson, false);
            if (initial != null) app.RestoreProject(initial);
        }

        if (errors.Count > 0)
            return "FAIL [Palette/SaveLoad]: " + string.Join("; ", errors);

        return "PASS [Palette/SaveLoad]: 8 tropical swatches, HSV shade adjuster, Undo/Redo, v4 roundtrip, Phase 1 v4 backward-compat, and range clamping verified.";
    }

    public static string PrepareScreenshotState(string stateName)
    {
        if (!TryGetRuntime(out var app, out var sun, out var wt, out var lc, out string err))
            return "FAIL [Screenshot]: " + err;

        sun.ToggleAnimation(false);
        sun.SetCityPreset(DefaultCity);
        sun.SetDayOfYear(SummerSolsticeDay);
        sun.SetNorthOffset(0f);
        lc.ResetShadeAdjustments();

        switch (stateName)
        {
            case "0930_Morning_LightsOff":
                if (app.IsWalkthroughActive) app.ExitWalkthrough();
                app.RestoreProject(BuildFurnishedDemoProject());
                PaintDemoRoomTropical(lc);
                sun.SetTimeOfDay(9.5f);
                lc.SetMasterLightsOn(false);
                app.EnterWalkthrough();
                wt.TeleportTo(new Vector3(-1.8f, 0.02f, -1.6f), 28f, 4f);
                break;

            case "1730_GoldenHour_Warm2700K":
                if (app.IsWalkthroughActive) app.ExitWalkthrough();
                app.RestoreProject(BuildFurnishedDemoProject());
                PaintDemoRoomTropical(lc);
                sun.SetTimeOfDay(17.5f);
                lc.SetMasterLightsOn(true);
                lc.SetLightingPreset("Warm2700K");
                app.EnterWalkthrough();
                wt.TeleportTo(new Vector3(-1.8f, 0.02f, -1.6f), 28f, 4f);
                break;

            case "2100_Night_Warm2700K":
                if (app.IsWalkthroughActive) app.ExitWalkthrough();
                app.RestoreProject(BuildFurnishedDemoProject());
                PaintDemoRoomTropical(lc);
                sun.SetTimeOfDay(21.0f);
                lc.SetMasterLightsOn(true);
                lc.SetLightingPreset("Warm2700K");
                app.EnterWalkthrough();
                wt.TeleportTo(new Vector3(-1.8f, 0.02f, -1.6f), 28f, 4f);
                break;

            case "2100_Night_Neutral4000K":
                if (app.IsWalkthroughActive) app.ExitWalkthrough();
                app.RestoreProject(BuildFurnishedDemoProject());
                PaintDemoRoomTropical(lc);
                sun.SetTimeOfDay(21.0f);
                lc.SetMasterLightsOn(true);
                lc.SetLightingPreset("Neutral4000K");
                app.EnterWalkthrough();
                wt.TeleportTo(new Vector3(-1.8f, 0.02f, -1.6f), 28f, 4f);
                break;

            case "TracedPlan_09mDoor_Balcony_ShadedPaint":
                if (app.IsWalkthroughActive) app.ExitWalkthrough();
                app.GeneratePlan(BuildTraced09mDoorBalconyPlan());
                PaintTracedPlanTropical(lc);
                sun.SetTimeOfDay(10.0f);
                lc.SetMasterLightsOn(true);
                lc.SetLightingPreset("Warm2700K");
                app.EnterWalkthrough();
                wt.TeleportTo(new Vector3(-1.1f, 0.02f, -0.6f), 18f, 3f);
                break;

            default:
                return "FAIL [Screenshot]: Unknown state " + stateName;
        }

        return $"STATE [{stateName}]: mode={app.CurrentCameraMode}, t={sun.TimeOfDayHours:F2}h, el={sun.CurrentSun.elevationDeg:F1}°, lights={lc.MasterLightsOn}, K={lc.ColorTemperatureKelvin:F0}K";
    }

    public static FloorPlanEditor.Plan BuildTraced09mDoorBalconyPlan()
    {
        var plan = new FloorPlanEditor.Plan { version = 2, width = 6f, depth = 5f, height = 2.8f, thickness = 0.15f };

        var southWall = new FloorPlanEditor.Wall
        {
            id = "wall_south",
            a = new Vector2(-3f, -2.5f),
            b = new Vector2(3f, -2.5f),
            openings = new List<FloorPlanEditor.Opening>
            {
                new FloorPlanEditor.Opening { id = "win_south", center = 3.0f, width = 2.0f, height = 1.4f, sill = 0.9f }
            }
        };
        var eastWall = new FloorPlanEditor.Wall
        {
            id = "wall_east",
            a = new Vector2(3f, -2.5f),
            b = new Vector2(3f, 2.5f),
            openings = new List<FloorPlanEditor.Opening>
            {
                new FloorPlanEditor.Opening { id = "win_east", center = 2.5f, width = 1.6f, height = 1.4f, sill = 0.9f }
            }
        };
        var northWall = new FloorPlanEditor.Wall
        {
            id = "wall_north",
            a = new Vector2(-3f, 2.5f),
            b = new Vector2(3f, 2.5f),
            openings = new List<FloorPlanEditor.Opening>
            {
                // Traced 0.9m x 2.1m door onto balcony at x=0 (center=3.0 along 6m wall)
                new FloorPlanEditor.Opening { id = "door_balcony_09m", center = 3.0f, width = 0.9f, height = 2.1f, sill = 0f }
            }
        };
        var westWall = new FloorPlanEditor.Wall
        {
            id = "wall_west",
            a = new Vector2(-3f, 2.5f),
            b = new Vector2(-3f, -2.5f)
        };
        plan.walls.AddRange(new[] { southWall, eastWall, northWall, westWall });

        plan.floorAreas.Add(new FloorPlanEditor.FloorArea
        {
            id = "interior_main",
            type = "Interior",
            rect = new Rect(-3f, -2.5f, 6f, 5f),
            elevation = 0f,
            slabThickness = 0.2f
        });

        plan.balconies.Add(new FloorPlanEditor.BalconyData
        {
            id = "balcony_north",
            hostWallId = "wall_north",
            offsetAlongWall = 1.0f,
            width = 4.0f,
            depth = 1.8f,
            outwardSign = 1,
            elevation = 0f,
            slabThickness = 0.18f,
            railing = new FloorPlanEditor.RailingData
            {
                id = "railing_north",
                style = "Glass",
                height = 1.05f
            }
        });

        return plan;
    }

    static InteriorPrototype.ProjectData BuildFurnishedDemoProject()
    {
        var p = LightingAtmosphereController.TropicalPaletteColors;
        return new InteriorPrototype.ProjectData
        {
            version = 4,
            items = new List<InteriorPrototype.ItemData>
            {
                new InteriorPrototype.ItemData { kind = "3-Seater Sofa", position = new Vector3(1.6f, 0f, 1.3f), rotation = 180f, color = p[2] },
                new InteriorPrototype.ItemData { kind = "Coffee Table", position = new Vector3(1.6f, 0f, 0.0f), rotation = 0f, color = p[3] },
                new InteriorPrototype.ItemData { kind = "Carpet", position = new Vector3(1.4f, 0f, 0.2f), rotation = 0f, color = p[1] },
                new InteriorPrototype.ItemData { kind = "Lounge Armchair", position = new Vector3(-0.3f, 0f, 0.7f), rotation = 45f, color = p[4] },
                new InteriorPrototype.ItemData { kind = "Floor lamp", position = new Vector3(3.1f, 0f, 1.9f), rotation = 0f, color = p[0], intensity = 3.2f, range = 9f, enabled = true },
                new InteriorPrototype.ItemData { kind = "Arc Floor Lamp", position = new Vector3(-2.6f, 0f, 2.0f), rotation = 135f, color = p[0], intensity = 2.8f, range = 8.5f, enabled = true },
                new InteriorPrototype.ItemData { kind = "Ceiling light", position = new Vector3(0.5f, 2.75f, 0.4f), rotation = 0f, color = p[0], intensity = 3.0f, range = 10f, enabled = true }
            }
        };
    }

    static void PaintDemoRoomTropical(LightingAtmosphereController lc)
    {
        Color warmBeige = LightingAtmosphereController.AdjustColorShade(LightingAtmosphereController.TropicalPaletteColors[1], 0.02f, 0.95f);
        Color accentTerra = LightingAtmosphereController.AdjustColorShade(LightingAtmosphereController.TropicalPaletteColors[4], 0.05f, 0.85f);

        foreach (var sc in UnityEngine.Object.FindObjectsByType<InteriorPrototype.SurfaceClassifier>())
        {
            if (sc == null || sc.category != InteriorPrototype.SurfaceCategory.Wall) continue;
            if (!sc.gameObject.name.StartsWith("sample-face-", StringComparison.Ordinal)) continue;
            var r = sc.GetComponent<Renderer>();
            if (r == null || r.sharedMaterial == null) continue;
            // Accent right wall in shaded Muted Terracotta, other walls in Soft Beige
            r.sharedMaterial.color = sc.surfaceId == "default_wall_right" ? accentTerra : warmBeige;
        }
    }

    static void PaintTracedPlanTropical(LightingAtmosphereController lc)
    {
        Color lightBeige = LightingAtmosphereController.AdjustColorShade(LightingAtmosphereController.TropicalPaletteColors[1], 0.04f, 0.90f);
        Color shadedTerra = LightingAtmosphereController.AdjustColorShade(LightingAtmosphereController.TropicalPaletteColors[4], -0.04f, 0.95f);
        Color pastelSage = LightingAtmosphereController.AdjustColorShade(LightingAtmosphereController.TropicalPaletteColors[5], 0.03f, 1.0f);

        foreach (var sc in UnityEngine.Object.FindObjectsByType<InteriorPrototype.SurfaceClassifier>())
        {
            if (sc == null || sc.category != InteriorPrototype.SurfaceCategory.Wall) continue;
            if (!sc.gameObject.name.Contains(":side")) continue;
            var r = sc.GetComponent<Renderer>();
            if (r == null || r.sharedMaterial == null) continue;
            if (sc.surfaceId == "wall_east") r.sharedMaterial.color = shadedTerra;
            else if (sc.surfaceId == "wall_north") r.sharedMaterial.color = pastelSage;
            else r.sharedMaterial.color = lightBeige;
        }
    }

    static Color GetFirstLampColor(InteriorPrototype app)
    {
        foreach (var it in app.GetAllItems())
        {
            if (it.light != null) return it.light.color;
        }
        return Color.black;
    }

    static float ColorDiff(Color a, Color b)
    {
        return Mathf.Abs(a.r - b.r) + Mathf.Abs(a.g - b.g) + Mathf.Abs(a.b - b.b);
    }

    static Renderer FindWallFaceByName(string faceName)
    {
        foreach (var sc in UnityEngine.Object.FindObjectsByType<InteriorPrototype.SurfaceClassifier>())
        {
            if (sc != null && sc.gameObject.activeInHierarchy && sc.gameObject.name == faceName)
                return sc.GetComponent<Renderer>();
        }
        return null;
    }

    static GameObject FindSceneObjectByName(string name)
    {
        foreach (var tr in Resources.FindObjectsOfTypeAll<Transform>())
        {
            if (tr == null || tr.hideFlags != HideFlags.None) continue;
            if (tr.gameObject.scene.IsValid() && tr.name == name)
                return tr.gameObject;
        }
        return null;
    }

    static bool TryGetRuntime(
        out InteriorPrototype app,
        out SunlightController sun,
        out WalkthroughController wt,
        out LightingAtmosphereController lc,
        out string error)
    {
        app = UnityEngine.Object.FindAnyObjectByType<InteriorPrototype>();
        sun = UnityEngine.Object.FindAnyObjectByType<SunlightController>();
        wt = UnityEngine.Object.FindAnyObjectByType<WalkthroughController>();
        lc = UnityEngine.Object.FindAnyObjectByType<LightingAtmosphereController>();
        if (app == null) { error = "InteriorPrototype not found in scene."; return false; }
        if (sun == null) { error = "SunlightController not found in scene."; return false; }
        if (wt == null) { error = "WalkthroughController not found in scene."; return false; }
        if (lc == null) { error = "LightingAtmosphereController not found in scene."; return false; }
        error = null;
        return true;
    }
}

```

---

## 15. Assets/Editor/Phase3VerifyTools.cs
```csharp
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using Debug = UnityEngine.Debug;

public static class Phase3VerifyTools
{
    public const string DefaultCity = "Pune";
    public const int SummerSolsticeDay = 172; // Jun 21

    [MenuItem("Tools/Phase 3/Verify 40-Floor Tower & Society")]
    public static void Verify40FloorTowerAndSociety()
    {
        var sb = new StringBuilder();
        sb.AppendLine("=== Phase 3 Verification ===");

        if (!Application.isPlaying)
        {
            sb.AppendLine("Enter Play Mode to run live Phase 3 Tower, Society, Sunlight Audit, Walkthrough, TowerOverview, and Persistence checks.");
            Debug.Log(sb.ToString());
            return;
        }

        sb.AppendLine(RunAllPlayModeChecks());
        Debug.Log(sb.ToString());
    }

    public static string RunAllPlayModeChecks()
    {
        var sb = new StringBuilder();
        sb.AppendLine(Run40FloorShellAndSmoothnessCheck());
        sb.AppendLine(RunUpperFloorShadowsAndRaycastCheck());
        sb.AppendLine(RunShadowObstructionDeltaCheck());
        sb.AppendLine(RunHighFloorWalkthroughCheck());
        sb.AppendLine(RunTowerOverviewToggleCheck());
        sb.AppendLine(RunSaveLoadAndCompatCheck());
        return sb.ToString();
    }

    public static string Run40FloorShellAndSmoothnessCheck()
    {
        if (!TryGetRuntime(out var app, out _, out var tower, out var society, out _, out string err))
            return "FAIL [40FloorShell]: " + err;

        var errors = new List<string>();
        string initialJson = app.CaptureProject();
        int origTotal = tower.TotalFloors;
        int origActive = tower.ActiveFloorIndex;
        float origStep = tower.FloorToFloorHeight;
        string origPreset = society.ActivePreset;

        try
        {
            if (app.IsWalkthroughActive) app.ExitWalkthrough();
            if (app.IsTowerOverviewActive) app.ExitTowerOverview();

            int initialItemCount = app.GetAllItems().Count;
            society.ApplySocietyPreset("HighRiseSociety");
            tower.SetFloorToFloorHeight(3.0f);
            tower.SetTotalFloors(40);

            if (tower.TotalFloors != 40)
                errors.Add($"Expected TotalFloors=40, got {tower.TotalFloors}.");
            if (tower.StackedFloorCount != 39)
                errors.Add($"Expected 39 stacked shell floors, got {tower.StackedFloorCount}.");
            if (tower.ShellVertexCount <= 0)
                errors.Add($"Combined shell mesh has 0 vertices.");
            if (tower.ShellSubMeshCount < 1)
                errors.Add($"Combined shell mesh has {tower.ShellSubMeshCount} submeshes (expected >= 1).");

            // Verify ZERO SurfaceClassifier components on TowerStackRoot or societyGroundRoot
            if (tower.TowerRoot == null)
            {
                errors.Add("TowerStacker.TowerRoot is null.");
            }
            else
            {
                var towerClassifiers = tower.TowerRoot.GetComponentsInChildren<InteriorPrototype.SurfaceClassifier>(true);
                if (towerClassifiers.Length > 0)
                    errors.Add($"Found {towerClassifiers.Length} SurfaceClassifier component(s) under TowerStackRoot (expected 0).");
            }

            if (society.GroundAnchor == null)
            {
                errors.Add("SocietyLayoutController.GroundAnchor is null.");
            }
            else
            {
                var socClassifiers = society.GroundAnchor.GetComponentsInChildren<InteriorPrototype.SurfaceClassifier>(true);
                if (socClassifiers.Length > 0)
                    errors.Add($"Found {socClassifiers.Length} SurfaceClassifier component(s) under societyGroundRoot (expected 0).");
            }

            // Scrub activeFloorIndex across 0..39 and measure smoothness + invariants
            var sw = Stopwatch.StartNew();
            for (int f = 0; f < 40; f++)
            {
                tower.SetActiveFloor(f);
                float expectedGroundY = -f * tower.FloorToFloorHeight - 0.2f;
                if (Mathf.Abs(tower.GroundElevationY - expectedGroundY) > 0.001f)
                    errors.Add($"Floor {f + 1}: GroundElevationY={tower.GroundElevationY:F3}, expected {expectedGroundY:F3}.");

                if (society.GroundAnchor != null && Mathf.Abs(society.GroundAnchor.localPosition.y - expectedGroundY) > 0.005f)
                    errors.Add($"Floor {f + 1}: societyGroundRoot.y={society.GroundAnchor.localPosition.y:F3}, expected {expectedGroundY:F3}.");
            }
            sw.Stop();

            // Verify active unit floor remains pinned at Y = 0 and furniture count is NOT duplicated
            float floorY = FindActiveFloorY();
            if (!float.IsNaN(floorY) && Mathf.Abs(floorY) > 0.05f)
                errors.Add($"Active floor drifted from Y=0: got Y={floorY:F3}.");

            int afterItemCount = app.GetAllItems().Count;
            if (afterItemCount != initialItemCount)
                errors.Add($"Furniture count changed across 40-floor scrub: {initialItemCount} -> {afterItemCount}.");

            if (errors.Count > 0)
                return "FAIL [40FloorShell]: " + string.Join("; ", errors);

            return $"PASS [40FloorShell]: 40 floors (39 shells), shellVerts={tower.ShellVertexCount}, subMeshes={tower.ShellSubMeshCount}, 0 SurfaceClassifiers, 0..39 scrub={sw.ElapsedMilliseconds}ms, Y=0 pinned, items={afterItemCount}.";
        }
        finally
        {
            tower.SetTowerConfig(origTotal, origActive, origStep);
            society.ApplySocietyPreset(origPreset);
            var initial = app.ParseProject(initialJson, false);
            if (initial != null) app.RestoreProject(initial);
        }
    }

    public static string RunUpperFloorShadowsAndRaycastCheck()
    {
        if (!TryGetRuntime(out var app, out _, out var tower, out var society, out _, out string err))
            return "FAIL [ShadowsOnlyRaycast]: " + err;

        var errors = new List<string>();
        int origTotal = tower.TotalFloors;
        int origActive = tower.ActiveFloorIndex;
        float origStep = tower.FloorToFloorHeight;
        string origPreset = society.ActivePreset;

        try
        {
            if (app.IsWalkthroughActive) app.ExitWalkthrough();
            if (app.IsTowerOverviewActive) app.ExitTowerOverview();
            app.SetTopDownView(false);

            tower.SetTowerConfig(40, 9, 3.0f); // Floor 10 of 40
            tower.ApplyVisibilityForMode(InteriorPrototype.CameraMode.Orbit);
            Physics.SyncTransforms();

            if (tower.TowerRoot == null)
                return "FAIL [ShadowsOnlyRaycast]: TowerRoot is null.";

            int checkedAbove = 0;
            int checkedBelow = 0;
            foreach (Transform child in tower.TowerRoot)
            {
                if (child.name.StartsWith("Floor_", StringComparison.Ordinal))
                {
                    if (!int.TryParse(child.name.Substring(6), out int floorNum)) continue;
                    int fIdx = floorNum - 1;
                    var mr = child.GetComponent<MeshRenderer>();
                    if (mr == null)
                    {
                        errors.Add($"{child.name} missing MeshRenderer.");
                        continue;
                    }

                    if (fIdx > 9)
                    {
                        checkedAbove++;
                        if (mr.shadowCastingMode != ShadowCastingMode.ShadowsOnly)
                            errors.Add($"{child.name} (above active) expected ShadowsOnly, got {mr.shadowCastingMode}.");
                    }
                    else if (fIdx < 9)
                    {
                        checkedBelow++;
                        if (mr.shadowCastingMode != ShadowCastingMode.On)
                            errors.Add($"{child.name} (below active) expected On, got {mr.shadowCastingMode}.");
                    }
                }
                else if (child.name == "RoofParapet")
                {
                    var mr = child.GetComponent<MeshRenderer>();
                    if (mr != null && mr.shadowCastingMode != ShadowCastingMode.ShadowsOnly)
                        errors.Add($"RoofParapet expected ShadowsOnly in Orbit below top floor, got {mr.shadowCastingMode}.");
                }
                else if (child.name == "ActiveFloorHighlightRing")
                {
                    var mr = child.GetComponent<MeshRenderer>();
                    if (mr != null && mr.enabled)
                        errors.Add("ActiveFloorHighlightRing should be OFF in Orbit mode.");
                }
            }

            if (checkedAbove != 30)
                errors.Add($"Expected 30 floors above Floor 10, checked {checkedAbove}.");
            if (checkedBelow != 9)
                errors.Add($"Expected 9 floors below Floor 10, checked {checkedBelow}.");

            // Downward raycast from above (Y=50) using DefaultRaycastLayers (which ignores Layer 2)
            // Must pass unobstructed through upper Floors 11..40 and hit active Floor at Y=0
            if (Physics.Raycast(new Vector3(0f, 50f, 0f), Vector3.down, out RaycastHit hit, 100f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            {
                var sc = hit.collider.GetComponent<InteriorPrototype.SurfaceClassifier>();
                if (sc == null || sc.category != InteriorPrototype.SurfaceCategory.Floor)
                {
                    // If a piece of furniture is at (0,0,0), try an offset inside the room
                    if (Physics.Raycast(new Vector3(-2.5f, 50f, -1.5f), Vector3.down, out RaycastHit hit2, 100f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                    {
                        var sc2 = hit2.collider.GetComponent<InteriorPrototype.SurfaceClassifier>();
                        if (sc2 == null || sc2.category != InteriorPrototype.SurfaceCategory.Floor)
                            errors.Add($"Downward raycast hit '{hit2.collider.name}' (cat={sc2?.category}) at y={hit2.point.y:F2}, expected active Floor.");
                        else if (Mathf.Abs(hit2.point.y) > 0.1f)
                            errors.Add($"Active floor raycast hit y={hit2.point.y:F2}, expected ~0.");
                    }
                    else
                    {
                        errors.Add("Downward fallback raycast missed active Floor.");
                    }
                }
                else if (Mathf.Abs(hit.point.y) > 0.1f)
                {
                    errors.Add($"Active floor raycast hit y={hit.point.y:F2}, expected ~0.");
                }
            }
            else
            {
                errors.Add("Downward raycast from Y=50 missed active Floor completely.");
            }
        }
        finally
        {
            tower.SetTowerConfig(origTotal, origActive, origStep);
            society.ApplySocietyPreset(origPreset);
        }

        if (errors.Count > 0)
            return "FAIL [ShadowsOnlyRaycast]: " + string.Join("; ", errors);

        return "PASS [ShadowsOnlyRaycast]: Floor 10/40 Orbit: 30 upper floors ShadowsOnly, 9 lower floors On, HighlightRing OFF, downward raycast hits active Floor at Y=0 unobstructed.";
    }

    public static string RunShadowObstructionDeltaCheck()
    {
        if (!TryGetRuntime(out var app, out var sun, out var tower, out var society, out _, out string err))
            return "FAIL [SunAuditDelta]: " + err;

        var errors = new List<string>();
        int origTotal = tower.TotalFloors;
        int origActive = tower.ActiveFloorIndex;
        float origStep = tower.FloorToFloorHeight;
        string origPreset = society.ActivePreset;
        string origCity = sun.CityPreset;
        int origDay = sun.DayOfYear;
        float origTime = sun.TimeOfDayHours;
        float origNorth = sun.NorthOffsetDegrees;

        try
        {
            sun.ToggleAnimation(false);
            sun.SetCityPreset(DefaultCity);
            sun.SetDayOfYear(SummerSolsticeDay);
            sun.SetNorthOffset(0f);
            sun.SetTimeOfDay(9.0f);

            society.ApplySocietyPreset("HighRiseSociety");
            tower.SetTowerConfig(40, 2, 3.0f); // Floor 3 (0-based 2)
            society.SyncGroundElevation(tower.GroundElevationY);
            Physics.SyncTransforms();

            var plan = app.GetActivePlan();
            float w = app.GetRoomWidth();
            float d = app.GetRoomDepth();

            var r3 = SunlightAuditUtility.EvaluateActiveFloorSunlight(sun, plan, w, d, 2, 40, 30f);

            tower.SetActiveFloor(31); // Floor 32 (0-based 31)
            society.SyncGroundElevation(tower.GroundElevationY);
            Physics.SyncTransforms();

            var r32 = SunlightAuditUtility.EvaluateActiveFloorSunlight(sun, plan, w, d, 31, 40, 30f);

            if (r3 == null || r32 == null)
            {
                errors.Add("SunlightAuditUtility returned null result.");
            }
            else
            {
                if (r32.totalDirectSunHours <= r3.totalDirectSunHours)
                    errors.Add($"Expected Floor 32 direct sun ({r32.totalDirectSunHours:F2}h) > Floor 3 ({r3.totalDirectSunHours:F2}h).");

                if (string.IsNullOrEmpty(r3.primaryBlockerName) || r3.primaryBlockerName == "None" ||
                    r3.primaryBlockerName.IndexOf("Tower", StringComparison.OrdinalIgnoreCase) < 0)
                    errors.Add($"Expected Floor 3 primary blocker to be a neighboring Tower (e.g. Tower B), got '{r3.primaryBlockerName}'.");

                if (errors.Count == 0)
                {
                    return $"PASS [SunAuditDelta]: Floor 3={r3.totalDirectSunHours:F1}h (Blocker: {r3.primaryBlockerName} {r3.primaryBlockedRange}) < Floor 32={r32.totalDirectSunHours:F1}h (Blocker: {r32.primaryBlockerName}).";
                }
            }
        }
        finally
        {
            tower.SetTowerConfig(origTotal, origActive, origStep);
            society.ApplySocietyPreset(origPreset);
            sun.SetCityPreset(origCity);
            sun.SetDayOfYear(origDay);
            sun.SetNorthOffset(origNorth);
            sun.SetTimeOfDay(origTime);
        }

        return "FAIL [SunAuditDelta]: " + string.Join("; ", errors);
    }

    public static string RunHighFloorWalkthroughCheck()
    {
        if (!TryGetRuntime(out var app, out _, out var tower, out var society, out var wt, out string err))
            return "FAIL [HighFloorWalkthrough]: " + err;

        var errors = new List<string>();
        int origTotal = tower.TotalFloors;
        int origActive = tower.ActiveFloorIndex;
        float origStep = tower.FloorToFloorHeight;
        string origPreset = society.ActivePreset;

        try
        {
            if (app.IsWalkthroughActive) app.ExitWalkthrough();
            if (app.IsTowerOverviewActive) app.ExitTowerOverview();

            society.ApplySocietyPreset("HighRiseSociety");
            tower.SetTowerConfig(40, 24, 3.0f); // Floor 25 of 40
            society.SyncGroundElevation(tower.GroundElevationY);

            if (Mathf.Abs(tower.GroundElevationY - (-72.2f)) > 0.05f)
                errors.Add($"Expected GroundElevationY ~ -72.2m at Floor 25, got {tower.GroundElevationY:F2}m.");

            app.EnterWalkthrough();
            if (app.CurrentCameraMode != InteriorPrototype.CameraMode.Walkthrough || !wt.IsActive)
                errors.Add("Failed to enter Walkthrough mode.");

            // All stacked floors + RoofParapet must be ShadowCastingMode.On; HighlightRing OFF
            int checkedFloors = 0;
            bool checkedRoof = false;
            if (tower.TowerRoot != null)
            {
                foreach (Transform child in tower.TowerRoot)
                {
                    if (child.name.StartsWith("Floor_", StringComparison.Ordinal))
                    {
                        checkedFloors++;
                        var mr = child.GetComponent<MeshRenderer>();
                        if (mr != null && mr.shadowCastingMode != ShadowCastingMode.On)
                            errors.Add($"{child.name} expected ShadowCastingMode.On in Walkthrough, got {mr.shadowCastingMode}.");
                    }
                    else if (child.name == "RoofParapet")
                    {
                        checkedRoof = true;
                        var mr = child.GetComponent<MeshRenderer>();
                        if (mr != null && mr.shadowCastingMode != ShadowCastingMode.On)
                            errors.Add($"RoofParapet expected ShadowCastingMode.On in Walkthrough, got {mr.shadowCastingMode}.");
                    }
                    else if (child.name == "ActiveFloorHighlightRing")
                    {
                        var mr = child.GetComponent<MeshRenderer>();
                        if (mr != null && mr.enabled)
                            errors.Add("ActiveFloorHighlightRing should be OFF in Walkthrough.");
                    }
                }
            }
            if (checkedFloors != 39)
                errors.Add($"Expected 39 stacked floors checked in Walkthrough, got {checkedFloors}.");
            if (!checkedRoof)
                errors.Add("RoofParapet not found under TowerStackRoot.");

            // Verify fall-guard triggers at y < -2.5f (preserve lastSafePosition on active floor)
            if (wt.Character != null)
            {
                var cc = wt.Character;
                cc.enabled = false;
                cc.transform.position = new Vector3(0f, -3.0f, 0f);
                cc.enabled = true;

                var handleMove = typeof(WalkthroughController).GetMethod("HandleMovement", BindingFlags.Instance | BindingFlags.NonPublic);
                if (handleMove != null)
                {
                    handleMove.Invoke(wt, new object[] { true });
                    float rescuedY = cc.transform.position.y;
                    if (rescuedY < -0.5f)
                        errors.Add($"Fall-guard did not rescue player from y=-3.0f (still at y={rescuedY:F2}).");
                }
                else
                {
                    errors.Add("Could not locate WalkthroughController.HandleMovement to verify fall-guard.");
                }
            }
            else
            {
                errors.Add("WalkthroughController.Character is null.");
            }

            app.ExitWalkthrough();
            if (app.CurrentCameraMode != InteriorPrototype.CameraMode.Orbit || app.IsWalkthroughActive)
                errors.Add($"ExitWalkthrough did not return cleanly to Orbit (mode={app.CurrentCameraMode}).");
        }
        finally
        {
            if (app.IsWalkthroughActive) app.ExitWalkthrough();
            tower.SetTowerConfig(origTotal, origActive, origStep);
            society.ApplySocietyPreset(origPreset);
        }

        if (errors.Count > 0)
            return "FAIL [HighFloorWalkthrough]: " + string.Join("; ", errors);

        return "PASS [HighFloorWalkthrough]: Floor 25/40 GroundY=-72.2m, all 39 floors + RoofParapet On, HighlightRing OFF, fall-guard rescues at y<-2.5m, exited cleanly.";
    }

    public static string RunTowerOverviewToggleCheck()
    {
        if (!TryGetRuntime(out var app, out _, out var tower, out var society, out _, out string err))
            return "FAIL [TowerOverview]: " + err;

        var errors = new List<string>();
        int origTotal = tower.TotalFloors;
        int origActive = tower.ActiveFloorIndex;
        float origStep = tower.FloorToFloorHeight;
        string origPreset = society.ActivePreset;

        try
        {
            if (app.IsWalkthroughActive) app.ExitWalkthrough();
            if (app.IsTowerOverviewActive) app.ExitTowerOverview();
            app.SetTopDownView(false);

            society.ApplySocietyPreset("HighRiseSociety");
            tower.SetTowerConfig(40, 9, 3.0f); // Floor 10 of 40

            // Enter TowerOverview
            app.EnterTowerOverview();
            if (app.CurrentCameraMode != InteriorPrototype.CameraMode.TowerOverview || !app.IsTowerOverviewActive)
                errors.Add($"EnterTowerOverview failed (mode={app.CurrentCameraMode}).");

            var urp = GetActiveUrpAsset();
            if (urp == null)
                errors.Add("Active UniversalRenderPipelineAsset is null.");
            else if (Mathf.Abs(urp.shadowDistance - 350f) > 0.5f)
                errors.Add($"TowerOverview URP shadowDistance expected 350f, got {urp.shadowDistance:F1}f.");

            // Check ceiling On
            var ceilings = app.GetCeilingRenderers();
            if (ceilings != null && ceilings.Count > 0 && (!ceilings[0].enabled || ceilings[0].shadowCastingMode != ShadowCastingMode.On))
                errors.Add("Active ceiling renderer not On in TowerOverview.");

            // Check all stacked floors On & Highlight Ring On
            bool highlightOn = false;
            if (tower.TowerRoot != null)
            {
                foreach (Transform child in tower.TowerRoot)
                {
                    var mr = child.GetComponent<MeshRenderer>();
                    if (mr == null) continue;
                    if (child.name.StartsWith("Floor_", StringComparison.Ordinal) || child.name == "RoofParapet")
                    {
                        if (mr.shadowCastingMode != ShadowCastingMode.On)
                            errors.Add($"{child.name} expected ShadowCastingMode.On in TowerOverview, got {mr.shadowCastingMode}.");
                    }
                    else if (child.name == "ActiveFloorHighlightRing")
                    {
                        highlightOn = mr.enabled;
                    }
                }
            }
            if (!highlightOn)
                errors.Add("ActiveFloorHighlightRing was NOT enabled in TowerOverview.");

            // Exit TowerOverview -> Orbit at Y=0, upper floors ShadowsOnly, URP shadowDistance == 180f
            app.ExitTowerOverview();
            if (app.CurrentCameraMode != InteriorPrototype.CameraMode.Orbit || app.IsTowerOverviewActive)
                errors.Add($"ExitTowerOverview did not return to Orbit (mode={app.CurrentCameraMode}).");

            if (urp != null && Mathf.Abs(urp.shadowDistance - 180f) > 0.5f)
                errors.Add($"Orbit URP shadowDistance expected 180f after exit, got {urp.shadowDistance:F1}f.");

            if (tower.TowerRoot != null)
            {
                foreach (Transform child in tower.TowerRoot)
                {
                    var mr = child.GetComponent<MeshRenderer>();
                    if (mr == null) continue;
                    if (child.name.StartsWith("Floor_", StringComparison.Ordinal) && int.TryParse(child.name.Substring(6), out int floorNum))
                    {
                        if (floorNum - 1 > 9 && mr.shadowCastingMode != ShadowCastingMode.ShadowsOnly)
                            errors.Add($"{child.name} not restored to ShadowsOnly after exiting TowerOverview.");
                    }
                    else if (child.name == "ActiveFloorHighlightRing" && mr.enabled)
                    {
                        errors.Add("ActiveFloorHighlightRing stayed enabled after exiting TowerOverview.");
                    }
                }
            }
        }
        finally
        {
            if (app.IsTowerOverviewActive) app.ExitTowerOverview();
            tower.SetTowerConfig(origTotal, origActive, origStep);
            society.ApplySocietyPreset(origPreset);
        }

        if (errors.Count > 0)
            return "FAIL [TowerOverview]: " + string.Join("; ", errors);

        return "PASS [TowerOverview]: Enter sets all floors+ceiling On, HighlightRing On, URP shadowDistance=350m; Exit restores Orbit Y=0, upper floors ShadowsOnly, URP shadowDistance=180m.";
    }

    public static string RunSaveLoadAndCompatCheck()
    {
        if (!TryGetRuntime(out var app, out _, out var tower, out var society, out _, out string err))
            return "FAIL [SaveLoadCompat]: " + err;

        var errors = new List<string>();
        string initialJson = app.CaptureProject();

        try
        {
            if (app.IsWalkthroughActive) app.ExitWalkthrough();
            if (app.IsTowerOverviewActive) app.ExitTowerOverview();

            // 1. Save v4 JSON with 40 floors, Floor 15 (index 14), HighRiseSociety
            tower.SetTowerConfig(40, 14, 3.1f);
            society.ApplySocietyPreset("HighRiseSociety");
            var expectedBuildings = society.ExportBuildings();

            string v4Json = app.CaptureProject();
            var parsed = app.ParseProject(v4Json, false);
            if (parsed == null || parsed.version != 4 || parsed.environment == null)
            {
                errors.Add("Captured Phase 3 v4 JSON invalid.");
            }
            else
            {
                // Mutate away
                tower.SetTowerConfig(3, 0, 2.8f);
                society.ApplySocietyPreset("ClearPlot");

                // Reload
                app.RestoreProject(parsed);

                if (tower.TotalFloors != 40)
                    errors.Add($"RestoreProject TotalFloors expected 40, got {tower.TotalFloors}.");
                if (tower.ActiveFloorIndex != 14)
                    errors.Add($"RestoreProject ActiveFloorIndex expected 14, got {tower.ActiveFloorIndex}.");
                if (Mathf.Abs(tower.FloorToFloorHeight - 3.1f) > 0.01f)
                    errors.Add($"RestoreProject FloorToFloorHeight expected 3.1, got {tower.FloorToFloorHeight:F2}.");
                if (society.ActivePreset != "HighRiseSociety")
                    errors.Add($"RestoreProject societyPreset expected HighRiseSociety, got '{society.ActivePreset}'.");

                var restoredBuildings = society.ExportBuildings();
                if (restoredBuildings.Count != expectedBuildings.Count)
                    errors.Add($"RestoreProject societyBuildings count expected {expectedBuildings.Count}, got {restoredBuildings.Count}.");
            }

            // 2. Older Phase 1/2 v4 JSON (no societyBuildings, no societyPreset, no totalFloors)
            string legacyV4Json = "{\"version\":4,\"items\":[],\"surfaces\":[],\"environment\":{\"latitude\":18.5204,\"longitude\":73.8567,\"timezoneOffsetHours\":5.5,\"dayOfYear\":172,\"timeOfDayHours\":9.5,\"northOffsetDegrees\":0,\"cityPreset\":\"Pune\"}}";
            var parsedLegacy = app.ParseProject(legacyV4Json, false);
            if (parsedLegacy == null)
            {
                errors.Add("Legacy Phase 1/2 v4 JSON failed to parse.");
            }
            else
            {
                app.RestoreProject(parsedLegacy);
                if (tower.TotalFloors != 1)
                    errors.Add($"Legacy v4 compat expected TotalFloors=1, got {tower.TotalFloors}.");
                if (tower.ActiveFloorIndex != 0)
                    errors.Add($"Legacy v4 compat expected ActiveFloorIndex=0, got {tower.ActiveFloorIndex}.");
                if (society.ActivePreset != "ClearPlot")
                    errors.Add($"Legacy v4 compat expected societyPreset='ClearPlot', got '{society.ActivePreset}'.");
                if (society.ExportBuildings().Count != 0)
                    errors.Add($"Legacy v4 compat expected 0 society buildings, got {society.ExportBuildings().Count}.");
            }
        }
        finally
        {
            var initial = app.ParseProject(initialJson, false);
            if (initial != null) app.RestoreProject(initial);
        }

        if (errors.Count > 0)
            return "FAIL [SaveLoadCompat]: " + string.Join("; ", errors);

        return "PASS [SaveLoadCompat]: v4 40-floor + HighRiseSociety roundtrip exact; legacy Phase 1/2 v4 JSON restores cleanly as 1-floor ClearPlot.";
    }

    public static string PrepareScreenshotState(string stateName)
    {
        if (!TryGetRuntime(out var app, out var sun, out var tower, out var society, out var wt, out string err))
            return "FAIL [Screenshot]: " + err;

        sun.ToggleAnimation(false);
        sun.SetCityPreset(DefaultCity);
        sun.SetDayOfYear(SummerSolsticeDay);
        sun.SetNorthOffset(0f);

        switch (stateName)
        {
            case "TowerOverview_40Floors_HighRiseSociety":
                if (app.IsWalkthroughActive) app.ExitWalkthrough();
                if (app.IsTowerOverviewActive) app.ExitTowerOverview();
                app.GeneratePlan(Phase2VerifyTools.BuildTraced09mDoorBalconyPlan());
                society.ApplySocietyPreset("HighRiseSociety");
                tower.SetTowerConfig(40, 14, 3.0f); // Floor 15 highlighted
                society.SyncGroundElevation(tower.GroundElevationY);
                sun.SetTimeOfDay(9.0f);
                app.EnterTowerOverview();
                break;

            case "Orbit_Floor10_40_ShadowsOnly":
                if (app.IsWalkthroughActive) app.ExitWalkthrough();
                if (app.IsTowerOverviewActive) app.ExitTowerOverview();
                app.GeneratePlan(Phase2VerifyTools.BuildTraced09mDoorBalconyPlan());
                society.ApplySocietyPreset("HighRiseSociety");
                tower.SetTowerConfig(40, 9, 3.0f); // Floor 10 of 40
                society.SyncGroundElevation(tower.GroundElevationY);
                sun.SetTimeOfDay(10.0f);
                app.SetTopDownView(false);
                break;

            case "SunAudit_0900_Floor3_Shaded":
                if (app.IsWalkthroughActive) app.ExitWalkthrough();
                if (app.IsTowerOverviewActive) app.ExitTowerOverview();
                app.GeneratePlan(Phase2VerifyTools.BuildTraced09mDoorBalconyPlan());
                society.ApplySocietyPreset("HighRiseSociety");
                tower.SetTowerConfig(40, 2, 3.0f); // Floor 3 of 40
                society.SyncGroundElevation(tower.GroundElevationY);
                sun.SetTimeOfDay(9.0f);
                app.SetTopDownView(false);
                break;

            case "SunAudit_0900_Floor32_Sunlit":
                if (app.IsWalkthroughActive) app.ExitWalkthrough();
                if (app.IsTowerOverviewActive) app.ExitTowerOverview();
                app.GeneratePlan(Phase2VerifyTools.BuildTraced09mDoorBalconyPlan());
                society.ApplySocietyPreset("HighRiseSociety");
                tower.SetTowerConfig(40, 31, 3.0f); // Floor 32 of 40
                society.SyncGroundElevation(tower.GroundElevationY);
                sun.SetTimeOfDay(9.0f);
                app.SetTopDownView(false);
                break;

            case "Walkthrough_Floor25_40_Balcony":
                if (app.IsWalkthroughActive) app.ExitWalkthrough();
                if (app.IsTowerOverviewActive) app.ExitTowerOverview();
                app.GeneratePlan(Phase2VerifyTools.BuildTraced09mDoorBalconyPlan());
                society.ApplySocietyPreset("HighRiseSociety");
                tower.SetTowerConfig(40, 24, 3.0f); // Floor 25 of 40
                society.SyncGroundElevation(tower.GroundElevationY);
                sun.SetTimeOfDay(9.5f);
                app.EnterWalkthrough();
                wt.TeleportTo(new Vector3(-1.0f, 0.02f, 3.85f), 25f, 22f); // On north balcony looking out over Central Park & Tower B/C
                break;

            default:
                return "FAIL [Screenshot]: Unknown state " + stateName;
        }

        var audit = SunlightAuditUtility.EvaluateActiveFloorSunlight(sun, app.GetActivePlan(), app.GetRoomWidth(), app.GetRoomDepth(), tower.ActiveFloorIndex, tower.TotalFloors, 30f);
        return $"STATE [{stateName}]: mode={app.CurrentCameraMode}, floor={tower.ActiveFloorIndex + 1}/{tower.TotalFloors}, groundY={tower.GroundElevationY:F1}m, t={sun.TimeOfDayHours:F1}h, audit='{audit.summaryText}'";
    }

    static bool TryGetRuntime(
        out InteriorPrototype app,
        out SunlightController sun,
        out TowerStacker tower,
        out SocietyLayoutController society,
        out WalkthroughController wt,
        out string error)
    {
        app = UnityEngine.Object.FindAnyObjectByType<InteriorPrototype>();
        sun = UnityEngine.Object.FindAnyObjectByType<SunlightController>();
        tower = app != null ? app.GetTowerStacker() : UnityEngine.Object.FindAnyObjectByType<TowerStacker>();
        society = app != null ? app.GetSocietyController() : UnityEngine.Object.FindAnyObjectByType<SocietyLayoutController>();
        wt = UnityEngine.Object.FindAnyObjectByType<WalkthroughController>();

        if (app == null) { error = "InteriorPrototype not found in scene."; return false; }
        if (sun == null) { error = "SunlightController not found in scene."; return false; }
        if (tower == null) { error = "TowerStacker not found in scene."; return false; }
        if (society == null) { error = "SocietyLayoutController not found in scene."; return false; }
        if (wt == null) { error = "WalkthroughController not found in scene."; return false; }
        error = null;
        return true;
    }

    static float FindActiveFloorY()
    {
        foreach (var sc in UnityEngine.Object.FindObjectsByType<InteriorPrototype.SurfaceClassifier>())
        {
            if (sc != null && sc.gameObject.activeInHierarchy && sc.category == InteriorPrototype.SurfaceCategory.Floor)
            {
                var col = sc.GetComponent<Collider>();
                if (col != null) return col.bounds.max.y;
                return sc.elevation;
            }
        }
        return float.NaN;
    }

    static UniversalRenderPipelineAsset GetActiveUrpAsset()
    {
        var rp = QualitySettings.renderPipeline ?? GraphicsSettings.currentRenderPipeline;
        return rp as UniversalRenderPipelineAsset;
    }
}

```

---

## 16. Assets/Scripts/GeoMath.cs
```csharp
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using UnityEngine;

/// <summary>
/// Pure static geospatial math, coordinate projection, Slippy-Map tile math,
/// location input parsing, and 2D polygon geometry helpers.
/// Coordinate convention: Unity +X = True East, +Z = True North (Vector2.x = X, Vector2.y = Z).
/// </summary>
public static class GeoMath
{
    public const double EarthRadiusMeters = 6378137.0;

    private const double DegToRad = Math.PI / 180.0;
    private const double RadToDeg = 180.0 / Math.PI;
    private const double MaxMercatorLat = 85.05112878;

    private static readonly Regex Bang3d4dRegex = new Regex(
        @"!3d([+-]?\d+(?:\.\d+)?)!4d([+-]?\d+(?:\.\d+)?)",
        RegexOptions.Compiled);

    private static readonly Regex AtLatLonRegex = new Regex(
        @"@([+-]?\d+(?:\.\d+)?)\s*,\s*([+-]?\d+(?:\.\d+)?)",
        RegexOptions.Compiled);

    private static readonly Regex QueryLatLonRegex = new Regex(
        @"(?:[?&](?:q|ll|query|center)=)([+-]?\d+(?:\.\d+)?)(?:\s*,\s*|\s+|\+)([+-]?\d+(?:\.\d+)?)",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex PlainCoordsRegex = new Regex(
        @"^\s*([+-]?\d+(?:\.\d+)?)(?:\s*,\s*|\s+)([+-]?\d+(?:\.\d+)?)\s*$",
        RegexOptions.Compiled);

    /// <summary>
    /// Projects WGS84 (lat, lon) to local tangent-plane meters relative to (originLat, originLon).
    /// East = +X (Vector2.x), North = +Z (Vector2.y).
    /// </summary>
    public static Vector2 LatLonToLocalXZ(double lat, double lon, double originLat, double originLon)
    {
        double dLat = (lat - originLat) * DegToRad;
        double dLon = (lon - originLon) * DegToRad;
        double cosOriginLat = Math.Cos(originLat * DegToRad);

        float x = (float)(dLon * cosOriginLat * EarthRadiusMeters);
        float z = (float)(dLat * EarthRadiusMeters);
        return new Vector2(x, z);
    }

    /// <summary>
    /// Inverse of LatLonToLocalXZ. Converts local meters (X=East, Z=North) back to WGS84 (lat, lon).
    /// </summary>
    public static (double lat, double lon) LocalXZToLatLon(Vector2 localXZ, double originLat, double originLon)
    {
        double dLat = (localXZ.y / EarthRadiusMeters) * RadToDeg;
        double cosOriginLat = Math.Cos(originLat * DegToRad);
        double dLon = Math.Abs(cosOriginLat) > 1e-12
            ? (localXZ.x / (EarthRadiusMeters * cosOriginLat)) * RadToDeg
            : 0.0;

        return (originLat + dLat, originLon + dLon);
    }

    /// <summary>
    /// Parses plain coordinates ("18.5590, 73.7868" or "18.5590 73.7868") and Google Maps URLs
    /// (!3dlat!4dlon, @lat,lon, ?q=lat,lon, ll=lat,lon).
    /// Validates lat in [-89, 89], lon in [-180, 180], finite.
    /// </summary>
    public static bool TryParseLocationInput(string input, out double lat, out double lon)
    {
        lat = 0.0;
        lon = 0.0;

        if (string.IsNullOrWhiteSpace(input))
            return false;

        string trimmed = input.Trim();
        string normalized = trimmed;
        if (normalized.IndexOf('%') >= 0)
        {
            try
            {
                normalized = Uri.UnescapeDataString(normalized);
            }
            catch (UriFormatException)
            {
                // Keep original string if malformed percent-encoding.
            }
        }

        // Prefer exact pin coordinates (!3d...!4d...) over viewport center (@lat,lon) when both appear in a Google Maps URL.
        if (TryExtractMatch(Bang3d4dRegex, normalized, out lat, out lon))
            return true;

        if (TryExtractMatch(AtLatLonRegex, normalized, out lat, out lon))
            return true;

        if (TryExtractMatch(QueryLatLonRegex, normalized, out lat, out lon))
            return true;

        if (TryExtractMatch(PlainCoordsRegex, normalized, out lat, out lon))
            return true;

        return false;
    }

    /// <summary>
    /// Converts WGS84 (lat, lon) to Web Mercator Slippy-Map tile coordinates (tileX, tileY) at the given zoom level.
    /// </summary>
    public static (int tileX, int tileY) LatLonToTileXY(double lat, double lon, int zoom)
    {
        int clampedZoom = Math.Max(0, Math.Min(22, zoom));
        double n = Math.Pow(2.0, clampedZoom);
        int maxTile = Math.Max(0, (int)n - 1);

        double clampedLat = Math.Max(-MaxMercatorLat, Math.Min(MaxMercatorLat, lat));
        double latRad = clampedLat * DegToRad;

        int tileX = (int)Math.Floor((lon + 180.0) / 360.0 * n);
        int tileY = (int)Math.Floor((1.0 - Math.Log(Math.Tan(latRad) + 1.0 / Math.Cos(latRad)) / Math.PI) / 2.0 * n);

        tileX = Math.Max(0, Math.Min(maxTile, tileX));
        tileY = Math.Max(0, Math.Min(maxTile, tileY));
        return (tileX, tileY);
    }

    /// <summary>
    /// Returns the geographic bounds (northLat, southLat, westLon, eastLon) of a Slippy-Map tile.
    /// </summary>
    public static (double northLat, double southLat, double westLon, double eastLon) TileXYToBounds(int tileX, int tileY, int zoom)
    {
        int clampedZoom = Math.Max(0, Math.Min(22, zoom));
        double n = Math.Pow(2.0, clampedZoom);

        double westLon = tileX / n * 360.0 - 180.0;
        double eastLon = (tileX + 1) / n * 360.0 - 180.0;
        double northLat = TileYToLat(tileY, n);
        double southLat = TileYToLat(tileY + 1, n);

        return (northLat, southLat, westLon, eastLon);
    }

    /// <summary>
    /// Returns the Unity local XZ Rect(xMin, zMin, width, height) of a Slippy-Map tile,
    /// aligned to the exact meter with LatLonToLocalXZ.
    /// </summary>
    public static Rect TileBoundsToLocalRect(int tileX, int tileY, int zoom, double originLat, double originLon)
    {
        var (northLat, southLat, westLon, eastLon) = TileXYToBounds(tileX, tileY, zoom);
        Vector2 sw = LatLonToLocalXZ(southLat, westLon, originLat, originLon);
        Vector2 ne = LatLonToLocalXZ(northLat, eastLon, originLat, originLon);

        float xMin = Mathf.Min(sw.x, ne.x);
        float zMin = Mathf.Min(sw.y, ne.y);
        float width = Mathf.Abs(ne.x - sw.x);
        float height = Mathf.Abs(ne.y - sw.y);
        return new Rect(xMin, zMin, width, height);
    }

    /// <summary>
    /// Signed 2D area via shoelace formula. Positive for CCW polygons in the XZ plane.
    /// </summary>
    public static float SignedArea2D(IReadOnlyList<Vector2> poly)
    {
        if (poly == null || poly.Count < 3)
            return 0f;

        double sum = 0.0;
        int count = poly.Count;
        for (int i = 0; i < count; i++)
        {
            Vector2 a = poly[i];
            Vector2 b = poly[(i + 1) % count];
            sum += (double)a.x * b.y - (double)b.x * a.y;
        }

        return (float)(0.5 * sum);
    }

    /// <summary>
    /// Unsigned area of a 2D polygon in square meters.
    /// </summary>
    public static float PolygonArea(IReadOnlyList<Vector2> poly)
    {
        return Mathf.Abs(SignedArea2D(poly));
    }

    /// <summary>
    /// Area-weighted centroid of a 2D polygon (falls back to vertex average if degenerate).
    /// </summary>
    public static Vector2 PolygonCentroid(IReadOnlyList<Vector2> poly)
    {
        if (poly == null || poly.Count == 0)
            return Vector2.zero;

        int count = poly.Count;
        if (count < 3)
        {
            Vector2 sum = Vector2.zero;
            for (int i = 0; i < count; i++)
                sum += poly[i];
            return sum / count;
        }

        double signedArea2 = 0.0;
        double cx = 0.0;
        double cy = 0.0;
        for (int i = 0; i < count; i++)
        {
            Vector2 a = poly[i];
            Vector2 b = poly[(i + 1) % count];
            double cross = (double)a.x * b.y - (double)b.x * a.y;
            signedArea2 += cross;
            cx += ((double)a.x + b.x) * cross;
            cy += ((double)a.y + b.y) * cross;
        }

        if (Math.Abs(signedArea2) < 1e-8)
        {
            Vector2 avg = Vector2.zero;
            for (int i = 0; i < count; i++)
                avg += poly[i];
            return avg / count;
        }

        double inv = 1.0 / (3.0 * signedArea2);
        return new Vector2((float)(cx * inv), (float)(cy * inv));
    }

    /// <summary>
    /// Ray-casting point-in-polygon test in 2D.
    /// </summary>
    public static bool PointInPolygon(Vector2 pt, IReadOnlyList<Vector2> poly)
    {
        if (poly == null || poly.Count < 3)
            return false;

        bool inside = false;
        int count = poly.Count;
        for (int i = 0, j = count - 1; i < count; j = i++)
        {
            Vector2 a = poly[i];
            Vector2 b = poly[j];
            bool straddlesY = (a.y > pt.y) != (b.y > pt.y);
            if (straddlesY)
            {
                float xIntersect = (b.x - a.x) * (pt.y - a.y) / (b.y - a.y) + a.x;
                if (pt.x < xIntersect)
                    inside = !inside;
            }
        }

        return inside;
    }

    /// <summary>
    /// Exact 2D polygon vs axis-aligned Rect overlap test:
    /// AABB quick reject, vertex-in-rect, rect-corner-in-polygon, and edge-edge intersection.
    /// </summary>
    public static bool PolygonOverlapsRect(IReadOnlyList<Vector2> poly, Rect plotRect)
    {
        if (poly == null || poly.Count < 3)
            return false;

        int count = poly.Count;
        float minX = float.PositiveInfinity;
        float maxX = float.NegativeInfinity;
        float minY = float.PositiveInfinity;
        float maxY = float.NegativeInfinity;

        for (int i = 0; i < count; i++)
        {
            Vector2 p = poly[i];
            if (p.x < minX) minX = p.x;
            if (p.x > maxX) maxX = p.x;
            if (p.y < minY) minY = p.y;
            if (p.y > maxY) maxY = p.y;
        }

        // 1. AABB quick reject
        if (maxX < plotRect.xMin || minX > plotRect.xMax ||
            maxY < plotRect.yMin || minY > plotRect.yMax)
        {
            return false;
        }

        // 2. Any polygon vertex inside or on boundary of rect
        for (int i = 0; i < count; i++)
        {
            Vector2 p = poly[i];
            if (p.x >= plotRect.xMin && p.x <= plotRect.xMax &&
                p.y >= plotRect.yMin && p.y <= plotRect.yMax)
            {
                return true;
            }
        }

        // 3. Any rect corner inside polygon
        Vector2 c0 = new Vector2(plotRect.xMin, plotRect.yMin);
        Vector2 c1 = new Vector2(plotRect.xMax, plotRect.yMin);
        Vector2 c2 = new Vector2(plotRect.xMax, plotRect.yMax);
        Vector2 c3 = new Vector2(plotRect.xMin, plotRect.yMax);

        if (PointInPolygon(c0, poly) || PointInPolygon(c1, poly) ||
            PointInPolygon(c2, poly) || PointInPolygon(c3, poly))
        {
            return true;
        }

        // 4. Any polygon edge intersects any rect edge
        for (int i = 0; i < count; i++)
        {
            Vector2 a = poly[i];
            Vector2 b = poly[(i + 1) % count];
            if (SegmentsIntersect(a, b, c0, c1) ||
                SegmentsIntersect(a, b, c1, c2) ||
                SegmentsIntersect(a, b, c2, c3) ||
                SegmentsIntersect(a, b, c3, c0))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Estimates UTC timezone offset in hours. Snaps India bounds (lat 6..37, lon 68..98) to IST (+5.5h),
    /// otherwise rounds longitude/15 to the nearest 0.5h.
    /// </summary>
    public static float EstimateTimezoneOffsetHours(double lat, double lon)
    {
        if (lat >= 6.0 && lat <= 37.0 && lon >= 68.0 && lon <= 98.0)
            return 5.5f;

        return Mathf.Round((float)(lon / 15.0) * 2f) / 2f;
    }

    private static bool TryExtractMatch(Regex regex, string input, out double lat, out double lon)
    {
        lat = 0.0;
        lon = 0.0;

        Match match = regex.Match(input);
        if (!match.Success)
            return false;

        if (!double.TryParse(match.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double parsedLat) ||
            !double.TryParse(match.Groups[2].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double parsedLon))
        {
            return false;
        }

        if (!IsValidLatLon(parsedLat, parsedLon))
            return false;

        lat = parsedLat;
        lon = parsedLon;
        return true;
    }

    private static bool IsValidLatLon(double lat, double lon)
    {
        return !double.IsNaN(lat) && !double.IsInfinity(lat) &&
               !double.IsNaN(lon) && !double.IsInfinity(lon) &&
               lat >= -89.0 && lat <= 89.0 &&
               lon >= -180.0 && lon <= 180.0;
    }

    private static double TileYToLat(int tileY, double n)
    {
        double mercator = Math.PI * (1.0 - 2.0 * tileY / n);
        return Math.Atan(Math.Sinh(mercator)) * RadToDeg;
    }

    private static bool SegmentsIntersect(Vector2 p1, Vector2 p2, Vector2 p3, Vector2 p4)
    {
        float d1 = Cross2D(p4 - p3, p1 - p3);
        float d2 = Cross2D(p4 - p3, p2 - p3);
        float d3 = Cross2D(p2 - p1, p3 - p1);
        float d4 = Cross2D(p2 - p1, p4 - p1);

        if (((d1 > 0f && d2 < 0f) || (d1 < 0f && d2 > 0f)) &&
            ((d3 > 0f && d4 < 0f) || (d3 < 0f && d4 > 0f)))
        {
            return true;
        }

        const float eps = 1e-6f;
        if (Mathf.Abs(d1) <= eps && OnSegment(p3, p4, p1)) return true;
        if (Mathf.Abs(d2) <= eps && OnSegment(p3, p4, p2)) return true;
        if (Mathf.Abs(d3) <= eps && OnSegment(p1, p2, p3)) return true;
        if (Mathf.Abs(d4) <= eps && OnSegment(p1, p2, p4)) return true;

        return false;
    }

    private static float Cross2D(Vector2 a, Vector2 b)
    {
        return a.x * b.y - a.y * b.x;
    }

    private static bool OnSegment(Vector2 a, Vector2 b, Vector2 p)
    {
        return p.x >= Mathf.Min(a.x, b.x) - 1e-6f && p.x <= Mathf.Max(a.x, b.x) + 1e-6f &&
               p.y >= Mathf.Min(a.y, b.y) - 1e-6f && p.y <= Mathf.Max(a.y, b.y) + 1e-6f;
    }
}

```

---

## 17. Assets/Scripts/PolygonExtruder.cs
```csharp
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Pure static 2D polygon cleaning, ear-clipping triangulation, and procedural 3D mesh builders
/// for extruded buildings, flat parks/water areas, and road ribbons.
/// </summary>
public static class PolygonExtruder
{
    private const float CollinearSinThreshold = 1e-3f;
    private const float MaxRoadMiterScale = 2.5f;

    /// <summary>
    /// Cleans a raw 2D XZ polygon: removes non-finite points, duplicate closing vertex,
    /// near-zero segments, and collinear vertices, then normalizes winding to CCW (SignedArea2D > 0).
    /// </summary>
    public static List<Vector2> CleanPolygon(IReadOnlyList<Vector2> rawPoints, float minSegmentLength = 0.15f)
    {
        var result = new List<Vector2>();
        if (rawPoints == null || rawPoints.Count < 3)
            return result;

        float minSegSq = Mathf.Max(1e-6f, minSegmentLength * minSegmentLength);

        // 1. Copy finite points, skipping consecutive near-duplicates
        for (int i = 0; i < rawPoints.Count; i++)
        {
            Vector2 p = rawPoints[i];
            if (!IsFinite(p))
                continue;

            if (result.Count == 0 || (p - result[result.Count - 1]).sqrMagnitude >= minSegSq)
                result.Add(p);
        }

        // 2. Remove duplicate closing vertex (wrap-around)
        while (result.Count > 1 && (result[result.Count - 1] - result[0]).sqrMagnitude < minSegSq)
            result.RemoveAt(result.Count - 1);

        if (result.Count < 3)
        {
            result.Clear();
            return result;
        }

        // 3. Iteratively remove collinear or spike vertices and any newly formed short segments
        bool changed = true;
        int guard = 0;
        while (changed && result.Count >= 3 && guard < 16)
        {
            changed = false;
            guard++;

            for (int i = result.Count - 1; i >= 0 && result.Count >= 3; i--)
            {
                int count = result.Count;
                Vector2 prev = result[(i - 1 + count) % count];
                Vector2 curr = result[i];
                Vector2 next = result[(i + 1) % count];

                Vector2 e1 = curr - prev;
                Vector2 e2 = next - curr;
                float len1Sq = e1.sqrMagnitude;
                float len2Sq = e2.sqrMagnitude;

                if (len1Sq < minSegSq || len2Sq < minSegSq)
                {
                    result.RemoveAt(i);
                    changed = true;
                    continue;
                }

                float cross = Mathf.Abs(Cross2D(e1, e2));
                float denom = Mathf.Sqrt(len1Sq * len2Sq);
                if (denom <= 1e-8f || cross <= CollinearSinThreshold * denom)
                {
                    result.RemoveAt(i);
                    changed = true;
                }
            }
        }

        if (result.Count < 3)
        {
            result.Clear();
            return result;
        }

        // 4. Ensure CCW winding (SignedArea2D > 0)
        float area = GeoMath.SignedArea2D(result);
        if (Mathf.Abs(area) < 1e-5f)
        {
            result.Clear();
            return result;
        }

        if (area < 0f)
            result.Reverse();

        return result;
    }

    /// <summary>
    /// 2D Ear-Clipping triangulator for simple polygons (including concave L/U/T shapes).
    /// Returns 3 * (N - 2) triangle indices in CCW 2D order, with safe fallback for degenerate inputs.
    /// </summary>
    public static int[] Triangulate(IReadOnlyList<Vector2> ccwPoints)
    {
        if (ccwPoints == null || ccwPoints.Count < 3)
            return Array.Empty<int>();

        int n = ccwPoints.Count;
        if (n == 3)
            return new[] { 0, 1, 2 };

        var indices = new List<int>(n);
        bool isCcw = GeoMath.SignedArea2D(ccwPoints) >= 0f;
        if (isCcw)
        {
            for (int i = 0; i < n; i++)
                indices.Add(i);
        }
        else
        {
            for (int i = n - 1; i >= 0; i--)
                indices.Add(i);
        }

        var triangles = new List<int>((n - 2) * 3);
        int maxIterations = n * n + n;
        int iterations = 0;

        while (indices.Count > 3 && iterations < maxIterations)
        {
            iterations++;
            bool earFound = false;
            int count = indices.Count;

            for (int i = 0; i < count; i++)
            {
                int prevIdx = indices[(i - 1 + count) % count];
                int currIdx = indices[i];
                int nextIdx = indices[(i + 1) % count];

                Vector2 a = ccwPoints[prevIdx];
                Vector2 b = ccwPoints[currIdx];
                Vector2 c = ccwPoints[nextIdx];

                if (!IsConvexCCW(a, b, c, 1e-6f))
                    continue;

                if (ContainsAnyOtherVertex(ccwPoints, indices, prevIdx, currIdx, nextIdx, a, b, c))
                    continue;

                triangles.Add(prevIdx);
                triangles.Add(currIdx);
                triangles.Add(nextIdx);
                indices.RemoveAt(i);
                earFound = true;
                break;
            }

            if (earFound)
                continue;

            // Relaxed pass for nearly collinear or grazing vertices
            int bestIndex = -1;
            float bestScore = float.PositiveInfinity;
            for (int i = 0; i < count; i++)
            {
                int prevIdx = indices[(i - 1 + count) % count];
                int currIdx = indices[i];
                int nextIdx = indices[(i + 1) % count];

                Vector2 a = ccwPoints[prevIdx];
                Vector2 b = ccwPoints[currIdx];
                Vector2 c = ccwPoints[nextIdx];

                float cross = Cross2D(b - a, c - a);
                if (cross < -1e-4f)
                    continue;

                if (!ContainsAnyOtherVertex(ccwPoints, indices, prevIdx, currIdx, nextIdx, a, b, c))
                {
                    bestIndex = i;
                    break;
                }

                float absCross = Mathf.Abs(cross);
                if (absCross < bestScore)
                {
                    bestScore = absCross;
                    bestIndex = i;
                }
            }

            if (bestIndex >= 0)
            {
                int prevIdx = indices[(bestIndex - 1 + count) % count];
                int currIdx = indices[bestIndex];
                int nextIdx = indices[(bestIndex + 1) % count];
                triangles.Add(prevIdx);
                triangles.Add(currIdx);
                triangles.Add(nextIdx);
                indices.RemoveAt(bestIndex);
            }
            else
            {
                // Degenerate/self-intersecting fallback: fan remaining indices so output stays valid
                for (int i = 1; i < indices.Count - 1; i++)
                {
                    triangles.Add(indices[0]);
                    triangles.Add(indices[i]);
                    triangles.Add(indices[i + 1]);
                }
                indices.Clear();
                break;
            }
        }

        if (indices.Count == 3)
        {
            triangles.Add(indices[0]);
            triangles.Add(indices[1]);
            triangles.Add(indices[2]);
        }

        return triangles.ToArray();
    }

    /// <summary>
    /// Builds an extruded 3D prism mesh with a flat roof cap (upward normals, uv = xz * 0.1f)
    /// and crisp split-normal side quads (outward normals, u = dist * 0.1f, v = y * 0.1f).
    /// </summary>
    public static Mesh BuildExtrudedPrism(IReadOnlyList<Vector2> footprintXZ, float height, float baseY = 0f)
    {
        List<Vector2> clean = CleanPolygon(footprintXZ);
        if (clean.Count < 3)
            return null;

        int[] roofTris2D = Triangulate(clean);
        if (roofTris2D.Length < 3)
            return null;

        float safeHeight = float.IsNaN(height) || float.IsInfinity(height) ? 3f : Mathf.Max(0.1f, height);
        float safeBaseY = float.IsNaN(baseY) || float.IsInfinity(baseY) ? 0f : baseY;
        float topY = safeBaseY + safeHeight;

        int n = clean.Count;
        int totalVerts = n + n * 4;
        int totalIndices = roofTris2D.Length + n * 6;

        var vertices = new Vector3[totalVerts];
        var normals = new Vector3[totalVerts];
        var uvs = new Vector2[totalVerts];
        var triangles = new int[totalIndices];

        // Roof cap vertices (indices 0..n-1)
        for (int i = 0; i < n; i++)
        {
            Vector2 p = clean[i];
            vertices[i] = new Vector3(p.x, topY, p.y);
            normals[i] = Vector3.up;
            uvs[i] = new Vector2(p.x * 0.1f, p.y * 0.1f);
        }

        // Flip 2D CCW triangles to Unity left-handed CW-from-above (+Y normal)
        int triCursor = 0;
        for (int i = 0; i < roofTris2D.Length; i += 3)
        {
            triangles[triCursor++] = roofTris2D[i];
            triangles[triCursor++] = roofTris2D[i + 2];
            triangles[triCursor++] = roofTris2D[i + 1];
        }

        // Split-normal side wall quads
        int vertCursor = n;
        float dist = 0f;
        for (int i = 0; i < n; i++)
        {
            Vector2 p0 = clean[i];
            Vector2 p1 = clean[(i + 1) % n];
            Vector2 edge = p1 - p0;
            float segLen = edge.magnitude;

            Vector3 outward = segLen > 1e-6f
                ? new Vector3(edge.y / segLen, 0f, -edge.x / segLen)
                : Vector3.forward;

            float u0 = dist * 0.1f;
            float u1 = (dist + segLen) * 0.1f;
            float v0 = safeBaseY * 0.1f;
            float v1 = topY * 0.1f;

            int b0 = vertCursor;
            int b1 = vertCursor + 1;
            int t1 = vertCursor + 2;
            int t0 = vertCursor + 3;

            vertices[b0] = new Vector3(p0.x, safeBaseY, p0.y);
            vertices[b1] = new Vector3(p1.x, safeBaseY, p1.y);
            vertices[t1] = new Vector3(p1.x, topY, p1.y);
            vertices[t0] = new Vector3(p0.x, topY, p0.y);

            normals[b0] = outward;
            normals[b1] = outward;
            normals[t1] = outward;
            normals[t0] = outward;

            uvs[b0] = new Vector2(u0, v0);
            uvs[b1] = new Vector2(u1, v0);
            uvs[t1] = new Vector2(u1, v1);
            uvs[t0] = new Vector2(u0, v1);

            triangles[triCursor++] = b0;
            triangles[triCursor++] = t0;
            triangles[triCursor++] = t1;

            triangles[triCursor++] = b0;
            triangles[triCursor++] = t1;
            triangles[triCursor++] = b1;

            vertCursor += 4;
            dist += segLen;
        }

        var mesh = new Mesh
        {
            name = "ExtrudedPrism",
            indexFormat = totalVerts > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16
        };
        mesh.vertices = vertices;
        mesh.normals = normals;
        mesh.uv = uvs;
        mesh.triangles = triangles;
        mesh.RecalculateBounds();
        return mesh;
    }

    /// <summary>
    /// Builds an upward-facing flat triangulated polygon mesh at y = yOffset (for parks, water, plazas).
    /// </summary>
    public static Mesh BuildFlatAreaMesh(IReadOnlyList<Vector2> polyXZ, float yOffset = 0.05f)
    {
        List<Vector2> clean = CleanPolygon(polyXZ);
        if (clean.Count < 3)
            return null;

        int[] tris2D = Triangulate(clean);
        if (tris2D.Length < 3)
            return null;

        float safeY = float.IsNaN(yOffset) || float.IsInfinity(yOffset) ? 0.05f : yOffset;
        int n = clean.Count;

        var vertices = new Vector3[n];
        var normals = new Vector3[n];
        var uvs = new Vector2[n];
        var triangles = new int[tris2D.Length];

        for (int i = 0; i < n; i++)
        {
            Vector2 p = clean[i];
            vertices[i] = new Vector3(p.x, safeY, p.y);
            normals[i] = Vector3.up;
            uvs[i] = new Vector2(p.x * 0.1f, p.y * 0.1f);
        }

        for (int i = 0; i < tris2D.Length; i += 3)
        {
            triangles[i] = tris2D[i];
            triangles[i + 1] = tris2D[i + 2];
            triangles[i + 2] = tris2D[i + 1];
        }

        var mesh = new Mesh
        {
            name = "FlatAreaMesh",
            indexFormat = n > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16
        };
        mesh.vertices = vertices;
        mesh.normals = normals;
        mesh.uv = uvs;
        mesh.triangles = triangles;
        mesh.RecalculateBounds();
        return mesh;
    }

    /// <summary>
    /// Builds an upward-facing miter-clamped quad ribbon along an XZ polyline (for roads and walkways).
    /// </summary>
    public static Mesh BuildRoadRibbonMesh(IReadOnlyList<Vector2> polylineXZ, float width, float yOffset = 0.03f)
    {
        if (polylineXZ == null || polylineXZ.Count < 2 || width <= 0.01f ||
            float.IsNaN(width) || float.IsInfinity(width))
        {
            return null;
        }

        var pts = new List<Vector2>(polylineXZ.Count);
        for (int i = 0; i < polylineXZ.Count; i++)
        {
            Vector2 p = polylineXZ[i];
            if (!IsFinite(p))
                continue;

            if (pts.Count == 0 || (p - pts[pts.Count - 1]).sqrMagnitude >= 0.0025f)
                pts.Add(p);
        }

        if (pts.Count < 2)
            return null;

        float safeY = float.IsNaN(yOffset) || float.IsInfinity(yOffset) ? 0.03f : yOffset;
        float halfWidth = width * 0.5f;
        int n = pts.Count;

        var vertices = new Vector3[n * 2];
        var normals = new Vector3[n * 2];
        var uvs = new Vector2[n * 2];
        var triangles = new int[(n - 1) * 6];

        float dist = 0f;
        for (int i = 0; i < n; i++)
        {
            if (i > 0)
                dist += (pts[i] - pts[i - 1]).magnitude;

            Vector2 offset;
            if (i == 0)
            {
                Vector2 dir = (pts[1] - pts[0]).normalized;
                offset = new Vector2(-dir.y, dir.x) * halfWidth;
            }
            else if (i == n - 1)
            {
                Vector2 dir = (pts[n - 1] - pts[n - 2]).normalized;
                offset = new Vector2(-dir.y, dir.x) * halfWidth;
            }
            else
            {
                Vector2 dirIn = (pts[i] - pts[i - 1]).normalized;
                Vector2 dirOut = (pts[i + 1] - pts[i]).normalized;
                Vector2 leftIn = new Vector2(-dirIn.y, dirIn.x);
                Vector2 leftOut = new Vector2(-dirOut.y, dirOut.x);

                Vector2 miter = leftIn + leftOut;
                if (miter.sqrMagnitude < 1e-4f)
                {
                    offset = leftOut * halfWidth;
                }
                else
                {
                    miter.Normalize();
                    float denom = Vector2.Dot(miter, leftOut);
                    float scale = denom > 0.1f ? Mathf.Min(1f / denom, MaxRoadMiterScale) : MaxRoadMiterScale;
                    offset = miter * (halfWidth * scale);
                }
            }

            Vector2 leftPt = pts[i] + offset;
            Vector2 rightPt = pts[i] - offset;

            int leftIdx = i * 2;
            int rightIdx = leftIdx + 1;

            vertices[leftIdx] = new Vector3(leftPt.x, safeY, leftPt.y);
            vertices[rightIdx] = new Vector3(rightPt.x, safeY, rightPt.y);

            normals[leftIdx] = Vector3.up;
            normals[rightIdx] = Vector3.up;

            uvs[leftIdx] = new Vector2(0f, dist * 0.1f);
            uvs[rightIdx] = new Vector2(width * 0.1f, dist * 0.1f);
        }

        int triCursor = 0;
        for (int i = 0; i < n - 1; i++)
        {
            int l0 = i * 2;
            int r0 = l0 + 1;
            int l1 = l0 + 2;
            int r1 = l0 + 3;

            triangles[triCursor++] = l0;
            triangles[triCursor++] = l1;
            triangles[triCursor++] = r1;

            triangles[triCursor++] = l0;
            triangles[triCursor++] = r1;
            triangles[triCursor++] = r0;
        }

        var mesh = new Mesh
        {
            name = "RoadRibbonMesh",
            indexFormat = vertices.Length > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16
        };
        mesh.vertices = vertices;
        mesh.normals = normals;
        mesh.uv = uvs;
        mesh.triangles = triangles;
        mesh.RecalculateBounds();
        return mesh;
    }

    private static bool IsFinite(Vector2 p)
    {
        return !float.IsNaN(p.x) && !float.IsInfinity(p.x) &&
               !float.IsNaN(p.y) && !float.IsInfinity(p.y);
    }

    private static float Cross2D(Vector2 a, Vector2 b)
    {
        return a.x * b.y - a.y * b.x;
    }

    private static bool IsConvexCCW(Vector2 a, Vector2 b, Vector2 c, float epsilon)
    {
        return Cross2D(b - a, c - a) > epsilon;
    }

    private static bool ContainsAnyOtherVertex(
        IReadOnlyList<Vector2> pts,
        List<int> activeIndices,
        int prevIdx,
        int currIdx,
        int nextIdx,
        Vector2 a,
        Vector2 b,
        Vector2 c)
    {
        for (int j = 0; j < activeIndices.Count; j++)
        {
            int idx = activeIndices[j];
            if (idx == prevIdx || idx == currIdx || idx == nextIdx)
                continue;

            Vector2 p = pts[idx];
            // Ignore coincident duplicate vertices
            if ((p - a).sqrMagnitude < 1e-8f ||
                (p - b).sqrMagnitude < 1e-8f ||
                (p - c).sqrMagnitude < 1e-8f)
            {
                continue;
            }

            if (PointInTriangleCCW(p, a, b, c))
                return true;
        }

        return false;
    }

    private static bool PointInTriangleCCW(Vector2 p, Vector2 a, Vector2 b, Vector2 c)
    {
        const float eps = -1e-5f;
        float c1 = Cross2D(b - a, p - a);
        float c2 = Cross2D(c - b, p - b);
        float c3 = Cross2D(a - c, p - c);
        return c1 >= eps && c2 >= eps && c3 >= eps;
    }
}

```

---

## 18. Assets/Scripts/OsmDataClient.cs
```csharp
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.Networking;

public class OsmBuilding
{
    public long osmId;
    public string name;
    public string buildingType;
    public List<Vector2> footprintXZ = new List<Vector2>();
    public float? taggedHeightMeters;
    public int? taggedLevels;
    public int estimatedFloors;
    public float estimatedHeightMeters;
    public bool isHeightEstimated;

    public string DisplayName
    {
        get
        {
            string label = string.IsNullOrWhiteSpace(name)
                ? $"OSM Building #{osmId}"
                : name.Trim();
            return $"{label} ({estimatedFloors}F)";
        }
    }
}

public class OsmArea
{
    public long osmId;
    public string kind; // "Park" or "Water"
    public string name;
    public List<Vector2> polygonXZ = new List<Vector2>();
}

public class OsmRoad
{
    public long osmId;
    public string highwayType;
    public float widthMeters;
    public List<Vector2> pointsXZ = new List<Vector2>();
}

public class OsmContextDataset
{
    public double originLat;
    public double originLon;
    public float radiusMeters;
    public string sourceLabel;
    public bool fromCache;
    public List<OsmBuilding> buildings = new List<OsmBuilding>();
    public List<OsmArea> areas = new List<OsmArea>();
    public List<OsmRoad> roads = new List<OsmRoad>();
}

public class NominatimPlace
{
    public string displayName;
    public double lat;
    public double lon;
}

public static class OsmDataClient
{
    public const string UserAgent = "InteriorPrototypeUnity/1.0";
    public const int RequestTimeoutSeconds = 25;
    public const float DefaultFloorHeightMeters = 3.1f;

    private static readonly string[] OverpassEndpoints =
    {
        "https://overpass-api.de/api/interpreter",
        "https://overpass.kumi.systems/api/interpreter"
    };

    private static readonly HashSet<string> ParkLeisureTypes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "park", "garden", "playground", "pitch"
    };

    private static readonly HashSet<string> ParkLanduseTypes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "grass", "recreation_ground", "meadow", "forest"
    };

    public static string GetCacheFilePath(double lat, double lon, float radiusMeters)
    {
        string dir = Path.Combine(Application.persistentDataPath, "GeoCache");
        string fileName = string.Format(
            CultureInfo.InvariantCulture,
            "osm_{0:F4}_{1:F4}_{2}m.json",
            lat,
            lon,
            Mathf.RoundToInt(radiusMeters));
        return Path.Combine(dir, fileName);
    }

    public static string BuildOverpassQuery(double lat, double lon, float radiusMeters)
    {
        int r = Mathf.Clamp(Mathf.RoundToInt(radiusMeters), 50, 1000);
        string latStr = lat.ToString("F6", CultureInfo.InvariantCulture);
        string lonStr = lon.ToString("F6", CultureInfo.InvariantCulture);

        return
            "[out:json][timeout:25];\n" +
            "(\n" +
            $"  way[\"building\"](around:{r},{latStr},{lonStr});\n" +
            $"  relation[\"building\"](around:{r},{latStr},{lonStr});\n" +
            $"  way[\"leisure\"~\"park|garden|playground|pitch\"](around:{r},{latStr},{lonStr});\n" +
            $"  way[\"landuse\"~\"grass|recreation_ground|meadow|forest\"](around:{r},{latStr},{lonStr});\n" +
            $"  way[\"natural\"~\"water|wood\"](around:{r},{latStr},{lonStr});\n" +
            $"  way[\"highway\"~\"primary|secondary|tertiary|residential|service|footway\"](around:{r},{latStr},{lonStr});\n" +
            ");\n" +
            "out body;\n" +
            ">;\n" +
            "out skel qt;";
    }

    public static IEnumerator FetchOsmContext(
        double lat,
        double lon,
        float radiusMeters,
        bool forceRefresh,
        Action<OsmContextDataset> onSuccess,
        Action<string> onError)
    {
        string cachePath = GetCacheFilePath(lat, lon, radiusMeters);

        if (!forceRefresh && File.Exists(cachePath))
        {
            try
            {
                string cachedJson = File.ReadAllText(cachePath, Encoding.UTF8);
                if (!string.IsNullOrWhiteSpace(cachedJson))
                {
                    OsmContextDataset cachedDataset = ParseOverpassJson(
                        cachedJson, lat, lon, radiusMeters, "GeoCache", fromCache: true);
                    if (cachedDataset != null)
                    {
                        onSuccess?.Invoke(cachedDataset);
                        yield break;
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[OsmDataClient] Cache read failed ({cachePath}): {ex.Message}. Falling back to network.");
            }
        }

        string query = BuildOverpassQuery(lat, lon, radiusMeters);
        byte[] bodyBytes = Encoding.UTF8.GetBytes("data=" + UnityWebRequest.EscapeURL(query));
        string lastError = "Overpass request failed.";

        for (int i = 0; i < OverpassEndpoints.Length; i++)
        {
            string endpoint = OverpassEndpoints[i];
            using (UnityWebRequest req = new UnityWebRequest(endpoint, UnityWebRequest.kHttpVerbPOST))
            {
                req.uploadHandler = new UploadHandlerRaw(bodyBytes);
                req.downloadHandler = new DownloadHandlerBuffer();
                req.timeout = RequestTimeoutSeconds;
                req.SetRequestHeader("Content-Type", "application/x-www-form-urlencoded");
                req.SetRequestHeader("User-Agent", UserAgent);
                req.SetRequestHeader("Accept", "application/json");

                yield return req.SendWebRequest();

                if (req.result != UnityWebRequest.Result.Success)
                {
                    lastError = $"Overpass ({endpoint}) failed [{req.responseCode}]: {req.error}";
                    continue;
                }

                string rawJson = req.downloadHandler != null ? req.downloadHandler.text : null;
                if (string.IsNullOrWhiteSpace(rawJson))
                {
                    lastError = $"Overpass ({endpoint}) returned an empty response.";
                    continue;
                }

                try
                {
                    OsmContextDataset dataset = ParseOverpassJson(
                        rawJson, lat, lon, radiusMeters, "Overpass", fromCache: false);
                    if (dataset != null)
                    {
                        TryWriteCache(cachePath, rawJson);
                        onSuccess?.Invoke(dataset);
                        yield break;
                    }

                    lastError = $"Overpass ({endpoint}) returned invalid JSON.";
                }
                catch (Exception ex)
                {
                    lastError = $"Overpass ({endpoint}) parse error: {ex.Message}";
                }
            }
        }

        onError?.Invoke(lastError);
    }

    public static IEnumerator SearchPlace(
        string query,
        Action<List<NominatimPlace>> onSuccess,
        Action<string> onError)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            onError?.Invoke("Search query is empty.");
            yield break;
        }

        string encoded = UnityWebRequest.EscapeURL(query.Trim());
        string[] urls =
        {
            $"https://nominatim.openstreetmap.org/search?format=json&limit=5&countrycodes=in&q={encoded}",
            $"https://nominatim.openstreetmap.org/search?format=json&limit=5&q={encoded}"
        };

        string lastError = "Nominatim search failed.";

        for (int i = 0; i < urls.Length; i++)
        {
            using (UnityWebRequest req = UnityWebRequest.Get(urls[i]))
            {
                req.timeout = RequestTimeoutSeconds;
                req.SetRequestHeader("User-Agent", UserAgent);
                req.SetRequestHeader("Accept", "application/json");

                yield return req.SendWebRequest();

                if (req.result != UnityWebRequest.Result.Success)
                {
                    lastError = $"Nominatim request failed [{req.responseCode}]: {req.error}";
                    if (i == urls.Length - 1)
                    {
                        onError?.Invoke(lastError);
                        yield break;
                    }
                    continue;
                }

                try
                {
                    string raw = req.downloadHandler != null ? req.downloadHandler.text : "[]";
                    List<NominatimPlace> places = ParseNominatimJson(raw);
                    if (places.Count > 0 || i == urls.Length - 1)
                    {
                        onSuccess?.Invoke(places);
                        yield break;
                    }
                }
                catch (Exception ex)
                {
                    lastError = $"Nominatim parse error: {ex.Message}";
                    if (i == urls.Length - 1)
                    {
                        onError?.Invoke(lastError);
                        yield break;
                    }
                }
            }
        }

        onError?.Invoke(lastError);
    }

    public static OsmContextDataset LoadOfflineSample(string sampleName)
    {
        if (string.IsNullOrWhiteSpace(sampleName))
            return null;

        string key = sampleName.Trim();
        string resourcePath;
        double originLat;
        double originLon;
        float radiusMeters = 250f;
        string sourceLabel;

        if (key.Equals("PuneBaner", StringComparison.OrdinalIgnoreCase) ||
            key.Equals("sample_pune_baner", StringComparison.OrdinalIgnoreCase))
        {
            resourcePath = "GeoSamples/sample_pune_baner";
            originLat = 18.5590;
            originLon = 73.7868;
            sourceLabel = "Pune Baner (Offline Sample)";
        }
        else if (key.Equals("BengaluruWhitefield", StringComparison.OrdinalIgnoreCase) ||
                 key.Equals("sample_bengaluru_whitefield", StringComparison.OrdinalIgnoreCase))
        {
            resourcePath = "GeoSamples/sample_bengaluru_whitefield";
            originLat = 12.9698;
            originLon = 77.7500;
            sourceLabel = "Bengaluru Whitefield (Offline Sample)";
        }
        else
        {
            Debug.LogWarning($"[OsmDataClient] Unknown offline sample '{sampleName}'. Supported: PuneBaner, BengaluruWhitefield.");
            return null;
        }

        TextAsset asset = Resources.Load<TextAsset>(resourcePath);
        if (asset == null)
        {
            Debug.LogWarning($"[OsmDataClient] Offline sample resource not found at Resources/{resourcePath}.json");
            return null;
        }

        return ParseOverpassJson(asset.text, originLat, originLon, radiusMeters, sourceLabel, fromCache: true);
    }

    public static OsmContextDataset ParseOverpassJson(
        string rawJson,
        double originLat,
        double originLon,
        float radiusMeters,
        string sourceLabel,
        bool fromCache)
    {
        var dataset = new OsmContextDataset
        {
            originLat = originLat,
            originLon = originLon,
            radiusMeters = radiusMeters,
            sourceLabel = string.IsNullOrEmpty(sourceLabel) ? "OSM" : sourceLabel,
            fromCache = fromCache
        };

        if (string.IsNullOrWhiteSpace(rawJson))
            return dataset;

        JObject root = JObject.Parse(rawJson);
        JArray elements = root["elements"] as JArray;
        if (elements == null || elements.Count == 0)
            return dataset;

        var nodes = new Dictionary<long, (double lat, double lon)>(elements.Count);
        var wayNodeIds = new Dictionary<long, List<long>>();
        var taggedWays = new List<JObject>();
        var taggedRelations = new List<JObject>();

        for (int i = 0; i < elements.Count; i++)
        {
            JObject el = elements[i] as JObject;
            if (el == null)
                continue;

            string type = el.Value<string>("type");
            if (string.Equals(type, "node", StringComparison.Ordinal))
            {
                JToken idTok = el["id"];
                JToken latTok = el["lat"];
                JToken lonTok = el["lon"];
                if (idTok != null && latTok != null && lonTok != null)
                {
                    nodes[idTok.Value<long>()] = (latTok.Value<double>(), lonTok.Value<double>());
                }
            }
            else if (string.Equals(type, "way", StringComparison.Ordinal))
            {
                JToken idTok = el["id"];
                JArray nds = el["nodes"] as JArray;
                if (idTok != null && nds != null && nds.Count > 0)
                {
                    var list = new List<long>(nds.Count);
                    for (int n = 0; n < nds.Count; n++)
                        list.Add(nds[n].Value<long>());
                    wayNodeIds[idTok.Value<long>()] = list;
                }

                if (el["tags"] is JObject)
                    taggedWays.Add(el);
            }
            else if (string.Equals(type, "relation", StringComparison.Ordinal))
            {
                if (el["tags"] is JObject)
                    taggedRelations.Add(el);
            }
        }

        var usedBuildingIds = new HashSet<long>();
        var relationOuterWayIds = new HashSet<long>();

        // 1. Parse building relations (multipolygons) first so member outer ways are not duplicated.
        for (int i = 0; i < taggedRelations.Count; i++)
        {
            JObject rel = taggedRelations[i];
            JObject tags = rel["tags"] as JObject;
            if (tags == null)
                continue;

            string buildingTag = GetTag(tags, "building");
            if (string.IsNullOrEmpty(buildingTag) || buildingTag.Equals("no", StringComparison.OrdinalIgnoreCase))
                continue;

            long relId = rel.Value<long>("id");
            if (usedBuildingIds.Contains(relId))
                continue;

            JArray members = rel["members"] as JArray;
            if (members == null || members.Count == 0)
                continue;

            var outerSegments = new List<List<long>>();
            var memberWayIds = new List<long>();

            for (int m = 0; m < members.Count; m++)
            {
                JObject mem = members[m] as JObject;
                if (mem == null)
                    continue;
                if (!string.Equals(mem.Value<string>("type"), "way", StringComparison.Ordinal))
                    continue;

                string role = mem.Value<string>("role");
                if (!string.IsNullOrEmpty(role) && !string.Equals(role, "outer", StringComparison.OrdinalIgnoreCase))
                    continue;

                long refId = mem.Value<long>("ref");
                if (wayNodeIds.TryGetValue(refId, out List<long> seg) && seg.Count >= 2)
                {
                    outerSegments.Add(seg);
                    memberWayIds.Add(refId);
                }
            }

            List<Vector2> footprint = BuildLargestOuterPolygon(outerSegments, nodes, originLat, originLon);
            if (footprint == null || footprint.Count < 3 || GeoMath.PolygonArea(footprint) < 4f)
                continue;

            OsmBuilding building = CreateBuilding(relId, tags, buildingTag, footprint);
            dataset.buildings.Add(building);
            usedBuildingIds.Add(relId);

            for (int w = 0; w < memberWayIds.Count; w++)
                relationOuterWayIds.Add(memberWayIds[w]);
        }

        // 2. Parse tagged ways (buildings, parks, water, roads).
        for (int i = 0; i < taggedWays.Count; i++)
        {
            JObject way = taggedWays[i];
            JObject tags = way["tags"] as JObject;
            if (tags == null)
                continue;

            long wayId = way.Value<long>("id");
            if (!wayNodeIds.TryGetValue(wayId, out List<long> nds) || nds.Count < 2)
                continue;

            string buildingTag = GetTag(tags, "building");
            if (!string.IsNullOrEmpty(buildingTag) && !buildingTag.Equals("no", StringComparison.OrdinalIgnoreCase))
            {
                if (usedBuildingIds.Contains(wayId) || relationOuterWayIds.Contains(wayId))
                    continue;

                List<Vector2> footprint = NodesToPolygonXZ(nds, nodes, originLat, originLon);
                if (footprint.Count >= 3 && GeoMath.PolygonArea(footprint) >= 4f)
                {
                    dataset.buildings.Add(CreateBuilding(wayId, tags, buildingTag, footprint));
                    usedBuildingIds.Add(wayId);
                }
                continue;
            }

            string naturalTag = GetTag(tags, "natural");
            if (string.Equals(naturalTag, "water", StringComparison.OrdinalIgnoreCase))
            {
                List<Vector2> poly = NodesToPolygonXZ(nds, nodes, originLat, originLon);
                if (poly.Count >= 3 && GeoMath.PolygonArea(poly) >= 4f)
                {
                    dataset.areas.Add(new OsmArea
                    {
                        osmId = wayId,
                        kind = "Water",
                        name = GetTag(tags, "name") ?? string.Empty,
                        polygonXZ = poly
                    });
                }
                continue;
            }

            string leisureTag = GetTag(tags, "leisure");
            string landuseTag = GetTag(tags, "landuse");
            bool isPark =
                (!string.IsNullOrEmpty(leisureTag) && ParkLeisureTypes.Contains(leisureTag)) ||
                (!string.IsNullOrEmpty(landuseTag) && ParkLanduseTypes.Contains(landuseTag)) ||
                string.Equals(naturalTag, "wood", StringComparison.OrdinalIgnoreCase);

            if (isPark)
            {
                List<Vector2> poly = NodesToPolygonXZ(nds, nodes, originLat, originLon);
                if (poly.Count >= 3 && GeoMath.PolygonArea(poly) >= 4f)
                {
                    dataset.areas.Add(new OsmArea
                    {
                        osmId = wayId,
                        kind = "Park",
                        name = GetTag(tags, "name") ?? string.Empty,
                        polygonXZ = poly
                    });
                }
                continue;
            }

            string highwayTag = GetTag(tags, "highway");
            if (!string.IsNullOrEmpty(highwayTag))
            {
                List<Vector2> pts = NodesToPolylineXZ(nds, nodes, originLat, originLon);
                if (pts.Count >= 2)
                {
                    dataset.roads.Add(new OsmRoad
                    {
                        osmId = wayId,
                        highwayType = highwayTag.ToLowerInvariant(),
                        widthMeters = GetRoadWidthMeters(highwayTag),
                        pointsXZ = pts
                    });
                }
            }
        }

        return dataset;
    }

    private static OsmBuilding CreateBuilding(long osmId, JObject tags, string buildingType, List<Vector2> footprintXZ)
    {
        float? taggedHeight = TryParseHeightMeters(GetTag(tags, "height"));
        int? taggedLevels = TryParseLevels(GetTag(tags, "building:levels"));

        int estimatedFloors;
        float estimatedHeightMeters;
        bool isHeightEstimated;

        if (taggedHeight.HasValue && taggedHeight.Value > 1.5f)
        {
            // Priority 1: explicit OSM height tag
            estimatedHeightMeters = taggedHeight.Value;
            estimatedFloors = Mathf.Max(1, Mathf.RoundToInt(estimatedHeightMeters / DefaultFloorHeightMeters));
            isHeightEstimated = false;
        }
        else if (taggedLevels.HasValue && taggedLevels.Value >= 1)
        {
            // Priority 2: explicit OSM building:levels tag
            estimatedFloors = taggedLevels.Value;
            estimatedHeightMeters = estimatedFloors * DefaultFloorHeightMeters;
            isHeightEstimated = false;
        }
        else
        {
            // Priority 3: Smart Indian height heuristic
            float areaSqm = GeoMath.PolygonArea(footprintXZ);
            EstimateIndianBuildingHeight(buildingType, areaSqm, out estimatedFloors, out estimatedHeightMeters);
            isHeightEstimated = true;
        }

        return new OsmBuilding
        {
            osmId = osmId,
            name = GetTag(tags, "name") ?? string.Empty,
            buildingType = string.IsNullOrWhiteSpace(buildingType) ? "yes" : buildingType.Trim().ToLowerInvariant(),
            footprintXZ = footprintXZ,
            taggedHeightMeters = taggedHeight,
            taggedLevels = taggedLevels,
            estimatedFloors = estimatedFloors,
            estimatedHeightMeters = estimatedHeightMeters,
            isHeightEstimated = isHeightEstimated
        };
    }

    private static void EstimateIndianBuildingHeight(
        string buildingType,
        float footprintAreaSqm,
        out int floors,
        out float heightMeters)
    {
        string type = string.IsNullOrWhiteSpace(buildingType)
            ? "yes"
            : buildingType.Trim().ToLowerInvariant();

        if (type == "apartments" || type == "tower")
        {
            if (footprintAreaSqm > 450f)
            {
                floors = 10;
                heightMeters = 31.0f;
            }
            else
            {
                floors = 5;
                heightMeters = 15.5f;
            }
        }
        else if (type == "commercial" || type == "office" || type == "retail")
        {
            floors = 5;
            heightMeters = 17.5f;
        }
        else if (type == "house" || type == "detached" || type == "villa")
        {
            floors = 2;
            heightMeters = 6.5f;
        }
        else
        {
            floors = 3;
            heightMeters = 9.5f;
        }
    }

    public static float GetRoadWidthMeters(string highwayType)
    {
        if (string.IsNullOrWhiteSpace(highwayType))
            return 5.0f;

        switch (highwayType.Trim().ToLowerInvariant())
        {
            case "primary":
                return 10.0f;
            case "secondary":
                return 8.0f;
            case "tertiary":
                return 7.0f;
            case "residential":
                return 5.5f;
            case "service":
                return 4.0f;
            case "footway":
                return 2.0f;
            default:
                return 5.0f;
        }
    }

    private static float? TryParseHeightMeters(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return null;

        string s = raw.Trim().ToLowerInvariant();
        bool isFeet = false;

        if (s.EndsWith("meters", StringComparison.Ordinal))
            s = s.Substring(0, s.Length - 6).Trim();
        else if (s.EndsWith("metres", StringComparison.Ordinal))
            s = s.Substring(0, s.Length - 6).Trim();
        else if (s.EndsWith("m", StringComparison.Ordinal))
            s = s.Substring(0, s.Length - 1).Trim();
        else if (s.EndsWith("ft", StringComparison.Ordinal))
        {
            s = s.Substring(0, s.Length - 2).Trim();
            isFeet = true;
        }

        if (float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out float value) &&
            !float.IsNaN(value) && !float.IsInfinity(value) && value > 0f)
        {
            return isFeet ? value * 0.3048f : value;
        }

        return null;
    }

    private static int? TryParseLevels(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return null;

        string s = raw.Trim();
        if (int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out int intVal) && intVal > 0)
            return intVal;

        if (float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out float floatVal) &&
            !float.IsNaN(floatVal) && !float.IsInfinity(floatVal) && floatVal >= 1f)
            return Mathf.RoundToInt(floatVal);

        return null;
    }

    private static string GetTag(JObject tags, string key)
    {
        JToken tok = tags[key];
        return tok != null && tok.Type != JTokenType.Null ? tok.ToString() : null;
    }

    private static List<Vector2> NodesToPolygonXZ(
        List<long> nodeIds,
        Dictionary<long, (double lat, double lon)> nodes,
        double originLat,
        double originLon)
    {
        var pts = new List<Vector2>(nodeIds.Count);
        for (int i = 0; i < nodeIds.Count; i++)
        {
            if (nodes.TryGetValue(nodeIds[i], out var coord))
                pts.Add(GeoMath.LatLonToLocalXZ(coord.lat, coord.lon, originLat, originLon));
        }

        if (pts.Count > 1 && (pts[0] - pts[pts.Count - 1]).sqrMagnitude < 1e-4f)
            pts.RemoveAt(pts.Count - 1);

        return pts;
    }

    private static List<Vector2> NodesToPolylineXZ(
        List<long> nodeIds,
        Dictionary<long, (double lat, double lon)> nodes,
        double originLat,
        double originLon)
    {
        var pts = new List<Vector2>(nodeIds.Count);
        for (int i = 0; i < nodeIds.Count; i++)
        {
            if (nodes.TryGetValue(nodeIds[i], out var coord))
                pts.Add(GeoMath.LatLonToLocalXZ(coord.lat, coord.lon, originLat, originLon));
        }
        return pts;
    }

    private static List<Vector2> BuildLargestOuterPolygon(
        List<List<long>> segments,
        Dictionary<long, (double lat, double lon)> nodes,
        double originLat,
        double originLon)
    {
        if (segments == null || segments.Count == 0)
            return null;

        List<List<long>> rings = StitchOuterRings(segments);
        List<Vector2> bestPoly = null;
        float bestArea = 0f;

        for (int i = 0; i < rings.Count; i++)
        {
            List<Vector2> poly = NodesToPolygonXZ(rings[i], nodes, originLat, originLon);
            if (poly.Count < 3)
                continue;

            float area = GeoMath.PolygonArea(poly);
            if (area > bestArea)
            {
                bestArea = area;
                bestPoly = poly;
            }
        }

        return bestPoly;
    }

    private static List<List<long>> StitchOuterRings(List<List<long>> segments)
    {
        var rings = new List<List<long>>();
        var remaining = new List<List<long>>(segments.Count);

        for (int i = 0; i < segments.Count; i++)
        {
            List<long> seg = segments[i];
            if (seg == null || seg.Count < 2)
                continue;

            if (seg[0] == seg[seg.Count - 1] && seg.Count >= 4)
            {
                rings.Add(new List<long>(seg));
            }
            else
            {
                remaining.Add(new List<long>(seg));
            }
        }

        while (remaining.Count > 0)
        {
            List<long> chain = remaining[0];
            remaining.RemoveAt(0);

            bool extended = true;
            while (extended && chain[0] != chain[chain.Count - 1])
            {
                extended = false;
                long endNode = chain[chain.Count - 1];
                long startNode = chain[0];

                for (int i = 0; i < remaining.Count; i++)
                {
                    List<long> candidate = remaining[i];
                    long cStart = candidate[0];
                    long cEnd = candidate[candidate.Count - 1];

                    if (cStart == endNode)
                    {
                        for (int k = 1; k < candidate.Count; k++)
                            chain.Add(candidate[k]);
                        remaining.RemoveAt(i);
                        extended = true;
                        break;
                    }
                    if (cEnd == endNode)
                    {
                        for (int k = candidate.Count - 2; k >= 0; k--)
                            chain.Add(candidate[k]);
                        remaining.RemoveAt(i);
                        extended = true;
                        break;
                    }
                    if (cEnd == startNode)
                    {
                        var merged = new List<long>(candidate.Count + chain.Count - 1);
                        merged.AddRange(candidate);
                        for (int k = 1; k < chain.Count; k++)
                            merged.Add(chain[k]);
                        chain = merged;
                        remaining.RemoveAt(i);
                        extended = true;
                        break;
                    }
                    if (cStart == startNode)
                    {
                        var merged = new List<long>(candidate.Count + chain.Count - 1);
                        for (int k = candidate.Count - 1; k >= 1; k--)
                            merged.Add(candidate[k]);
                        merged.AddRange(chain);
                        chain = merged;
                        remaining.RemoveAt(i);
                        extended = true;
                        break;
                    }
                }
            }

            if (chain.Count >= 3)
                rings.Add(chain);
        }

        return rings;
    }

    private static List<NominatimPlace> ParseNominatimJson(string rawJson)
    {
        var results = new List<NominatimPlace>();
        if (string.IsNullOrWhiteSpace(rawJson))
            return results;

        JArray arr = JArray.Parse(rawJson);
        for (int i = 0; i < arr.Count; i++)
        {
            JObject item = arr[i] as JObject;
            if (item == null)
                continue;

            string display = item.Value<string>("display_name");
            string latStr = item.Value<string>("lat");
            string lonStr = item.Value<string>("lon");

            if (double.TryParse(latStr, NumberStyles.Float, CultureInfo.InvariantCulture, out double lat) &&
                double.TryParse(lonStr, NumberStyles.Float, CultureInfo.InvariantCulture, out double lon))
            {
                results.Add(new NominatimPlace
                {
                    displayName = string.IsNullOrWhiteSpace(display)
                        ? string.Format(CultureInfo.InvariantCulture, "{0:F4}, {1:F4}", lat, lon)
                        : display,
                    lat = lat,
                    lon = lon
                });
            }
        }

        return results;
    }

    private static void TryWriteCache(string cachePath, string rawJson)
    {
        try
        {
            string dir = Path.GetDirectoryName(cachePath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                Directory.CreateDirectory(dir);
            File.WriteAllText(cachePath, rawJson, Encoding.UTF8);
        }
        catch (Exception ex)
        {
            Debug.LogWarning($"[OsmDataClient] Failed to write disk cache ({cachePath}): {ex.Message}");
        }
    }
}

```

---

## 19. Assets/Scripts/MapTileGroundBuilder.cs
```csharp
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.Rendering;

/// <summary>
/// Headless MonoBehaviour that builds an aligned map/satellite or matte clay ground plane
/// at y = 0.01m under a parent root, stitching a 5x5 slippy-map tile grid with PNG disk caching
/// and an opaque radial horizon fade to #E2DFD7 for crisp URP shadow reception.
/// </summary>
public class MapTileGroundBuilder : MonoBehaviour
{
    public const string StyleCleanMap = "CleanMap";
    public const string StyleSatellite = "Satellite";
    public const string StyleClayOnly = "ClayOnly";

    public static readonly string[] SupportedStyles = { StyleCleanMap, StyleSatellite, StyleClayOnly };

    const float GroundY = 0.01f;
    const int GridHalfExtent = 2; // 5x5 grid: -2..+2
    const int GridSize = GridHalfExtent * 2 + 1;
    const int TilePixelSize = 256;
    const int MaxConcurrentRequests = 5;
    const int RequestTimeoutSeconds = 10;
    const int ClayDiscSegments = 64;
    const string UserAgentHeader = "InteriorPrototypeUnity/1.0";

    static readonly Color MatteClayColor = new Color(0xE2 / 255f, 0xDF / 255f, 0xD7 / 255f, 1f);
    static readonly Color32 MatteClayColor32 = new Color32(0xE2, 0xDF, 0xD7, 0xFF);

    static readonly int BaseMapId = Shader.PropertyToID("_BaseMap");
    static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
    static readonly int SmoothnessId = Shader.PropertyToID("_Smoothness");
    static readonly int MetallicId = Shader.PropertyToID("_Metallic");

    public string CurrentStyle { get; private set; } = StyleCleanMap;
    public bool IsLoading { get; private set; }

    GameObject groundObject;
    Mesh groundMesh;
    Material groundMaterial;
    Texture2D stitchedTexture;
    Coroutine activeCoroutine;
    int buildGeneration;

    struct TileSlot
    {
        public int GridCol; // 0 = Westmost, 4 = Eastmost
        public int GridRow; // 0 = Southmost, 4 = Northmost
        public int TileX;
        public int TileY;
        public string CachePath;
        public string Url;
    }

    void OnDestroy()
    {
        ClearGround();
    }

    public void BuildGround(
        Transform parentRoot,
        double originLat,
        double originLon,
        float radiusMeters,
        string style,
        Action<string> onComplete = null)
    {
        string normalizedStyle = NormalizeStyle(style);
        CurrentStyle = normalizedStyle;
        float clampedRadius = float.IsFinite(radiusMeters) ? Mathf.Clamp(radiusMeters, 50f, 1000f) : 250f;
        Transform targetParent = parentRoot != null ? parentRoot : transform;

        StopActiveLoad();
        int generation = ++buildGeneration;

        if (string.Equals(normalizedStyle, StyleClayOnly, StringComparison.Ordinal))
        {
            IsLoading = false;
            BuildClayDisc(targetParent, clampedRadius);
            onComplete?.Invoke(CurrentStyle);
            return;
        }

        // Place matte clay disc immediately so ground receives shadows while tiles load.
        BuildClayDisc(targetParent, clampedRadius);

        if (!Application.isPlaying || !isActiveAndEnabled)
        {
            // Synchronous fallback (cache-only) when coroutines cannot tick (e.g. Edit Mode or inactive GO).
            BuildTilesSynchronouslyFromCache(targetParent, originLat, originLon, clampedRadius, normalizedStyle);
            IsLoading = false;
            onComplete?.Invoke(CurrentStyle);
            return;
        }

        IsLoading = true;
        activeCoroutine = StartCoroutine(BuildTilesCoroutine(
            generation,
            targetParent,
            originLat,
            originLon,
            clampedRadius,
            normalizedStyle,
            onComplete));
    }

    public void ClearGround()
    {
        buildGeneration++;
        StopActiveLoad();
        IsLoading = false;
        DestroyVisuals();
    }

    void StopActiveLoad()
    {
        if (activeCoroutine != null)
        {
            StopCoroutine(activeCoroutine);
            activeCoroutine = null;
        }
    }

    void DestroyVisuals()
    {
        if (groundObject != null)
        {
            SafeDestroy(groundObject);
            groundObject = null;
        }

        if (groundMesh != null)
        {
            SafeDestroy(groundMesh);
            groundMesh = null;
        }

        if (groundMaterial != null)
        {
            SafeDestroy(groundMaterial);
            groundMaterial = null;
        }

        if (stitchedTexture != null)
        {
            SafeDestroy(stitchedTexture);
            stitchedTexture = null;
        }
    }

    IEnumerator BuildTilesCoroutine(
        int generation,
        Transform parentRoot,
        double originLat,
        double originLon,
        float radiusMeters,
        string style,
        Action<string> onComplete)
    {
        int zoom = radiusMeters >= 200f ? 17 : 18;
        List<TileSlot> slots = BuildTileGrid(originLat, originLon, zoom, style, out Rect unionRect);

        int stitchedSize = GridSize * TilePixelSize;
        Color32[] stitchedPixels = CreateFilledBuffer(stitchedSize * stitchedSize, MatteClayColor32);
        var pendingDownloads = new List<TileSlot>();

        Texture2D decodeTex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
        UnityWebRequest[] activeRequests = null;
        try
        {
            for (int i = 0; i < slots.Count; i++)
            {
                TileSlot slot = slots[i];
                if (TryLoadCachedTile(slot.CachePath, decodeTex))
                {
                    BlitTileIntoStitched(decodeTex, stitchedPixels, stitchedSize, slot.GridCol, slot.GridRow);
                }
                else
                {
                    pendingDownloads.Add(slot);
                }
            }

            // Download missing tiles in small polite parallel batches.
            int nextIndex = 0;
            while (nextIndex < pendingDownloads.Count)
            {
                if (generation != buildGeneration)
                {
                    yield break;
                }

                int batchCount = Mathf.Min(MaxConcurrentRequests, pendingDownloads.Count - nextIndex);
                activeRequests = new UnityWebRequest[batchCount];
                var ops = new UnityWebRequestAsyncOperation[batchCount];
                var batchSlots = new TileSlot[batchCount];

                for (int b = 0; b < batchCount; b++)
                {
                    TileSlot slot = pendingDownloads[nextIndex + b];
                    batchSlots[b] = slot;

                    UnityWebRequest req = UnityWebRequest.Get(slot.Url);
                    req.SetRequestHeader("User-Agent", UserAgentHeader);
                    req.timeout = RequestTimeoutSeconds;
                    activeRequests[b] = req;
                    ops[b] = req.SendWebRequest();
                }

                nextIndex += batchCount;

                while (true)
                {
                    if (generation != buildGeneration)
                    {
                        yield break;
                    }

                    bool allDone = true;
                    for (int b = 0; b < batchCount; b++)
                    {
                        if (!ops[b].isDone)
                        {
                            allDone = false;
                            break;
                        }
                    }

                    if (allDone)
                    {
                        break;
                    }

                    yield return null;
                }

                for (int b = 0; b < batchCount; b++)
                {
                    UnityWebRequest req = activeRequests[b];
                    TileSlot slot = batchSlots[b];

                    if (req != null &&
                        req.result == UnityWebRequest.Result.Success &&
                        req.downloadHandler != null &&
                        req.downloadHandler.data != null &&
                        req.downloadHandler.data.Length > 0)
                    {
                        byte[] bytes = req.downloadHandler.data;
                        TryWriteCacheFile(slot.CachePath, bytes);

                        if (ImageConversion.LoadImage(decodeTex, bytes, false))
                        {
                            BlitTileIntoStitched(decodeTex, stitchedPixels, stitchedSize, slot.GridCol, slot.GridRow);
                        }
                    }

                    req?.Dispose();
                    activeRequests[b] = null;
                }

                activeRequests = null;
            }
        }
        finally
        {
            DisposeRequests(activeRequests);
            SafeDestroy(decodeTex);
        }

        if (generation != buildGeneration || parentRoot == null)
        {
            if (generation == buildGeneration)
            {
                activeCoroutine = null;
                IsLoading = false;
            }
            yield break;
        }

        ApplyRadialHorizonFade(stitchedPixels, stitchedSize, unionRect, radiusMeters);
        BuildTexturedQuad(parentRoot, unionRect, stitchedPixels, stitchedSize, style);

        activeCoroutine = null;
        IsLoading = false;
        onComplete?.Invoke(CurrentStyle);
    }

    void BuildTilesSynchronouslyFromCache(
        Transform parentRoot,
        double originLat,
        double originLon,
        float radiusMeters,
        string style)
    {
        int zoom = radiusMeters >= 200f ? 17 : 18;
        List<TileSlot> slots = BuildTileGrid(originLat, originLon, zoom, style, out Rect unionRect);

        int stitchedSize = GridSize * TilePixelSize;
        Color32[] stitchedPixels = CreateFilledBuffer(stitchedSize * stitchedSize, MatteClayColor32);

        Texture2D decodeTex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
        bool anyCached = false;
        try
        {
            for (int i = 0; i < slots.Count; i++)
            {
                if (TryLoadCachedTile(slots[i].CachePath, decodeTex))
                {
                    BlitTileIntoStitched(decodeTex, stitchedPixels, stitchedSize, slots[i].GridCol, slots[i].GridRow);
                    anyCached = true;
                }
            }
        }
        finally
        {
            SafeDestroy(decodeTex);
        }

        if (!anyCached)
        {
            return;
        }

        ApplyRadialHorizonFade(stitchedPixels, stitchedSize, unionRect, radiusMeters);
        BuildTexturedQuad(parentRoot, unionRect, stitchedPixels, stitchedSize, style);
    }

    List<TileSlot> BuildTileGrid(
        double originLat,
        double originLon,
        int zoom,
        string style,
        out Rect unionRect)
    {
        (int centerX, int centerY) = GeoMath.LatLonToTileXY(originLat, originLon, zoom);
        int maxTiles = 1 << zoom;
        string cacheDir = Path.Combine(Application.persistentDataPath, "GeoCache", "Tiles", style);

        var slots = new List<TileSlot>(GridSize * GridSize);
        float minX = float.PositiveInfinity;
        float minZ = float.PositiveInfinity;
        float maxX = float.NegativeInfinity;
        float maxZ = float.NegativeInfinity;

        for (int dy = -GridHalfExtent; dy <= GridHalfExtent; dy++)
        {
            int tileY = Mathf.Clamp(centerY + dy, 0, maxTiles - 1);
            // Slippy Y increases southward; Unity texture row 0 is southmost (dy = +GridHalfExtent).
            int gridRow = GridHalfExtent - dy;

            for (int dx = -GridHalfExtent; dx <= GridHalfExtent; dx++)
            {
                int tileX = ((centerX + dx) % maxTiles + maxTiles) % maxTiles;
                int gridCol = dx + GridHalfExtent;

                Rect tileRect = GeoMath.TileBoundsToLocalRect(tileX, tileY, zoom, originLat, originLon);
                if (tileRect.xMin < minX) minX = tileRect.xMin;
                if (tileRect.yMin < minZ) minZ = tileRect.yMin;
                if (tileRect.xMax > maxX) maxX = tileRect.xMax;
                if (tileRect.yMax > maxZ) maxZ = tileRect.yMax;

                slots.Add(new TileSlot
                {
                    GridCol = gridCol,
                    GridRow = gridRow,
                    TileX = tileX,
                    TileY = tileY,
                    CachePath = Path.Combine(cacheDir, $"{zoom}_{tileX}_{tileY}.png"),
                    Url = BuildTileUrl(style, zoom, tileX, tileY)
                });
            }
        }

        unionRect = Rect.MinMaxRect(minX, minZ, maxX, maxZ);
        return slots;
    }

    void BuildTexturedQuad(
        Transform parentRoot,
        Rect unionRect,
        Color32[] pixels,
        int texSize,
        string style)
    {
        DestroyVisuals();

        stitchedTexture = new Texture2D(texSize, texSize, TextureFormat.RGBA32, true)
        {
            name = $"MapTileGround_{style}",
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Bilinear,
            anisoLevel = 8
        };
        stitchedTexture.SetPixels32(pixels);
        stitchedTexture.Apply(updateMipmaps: true, makeNoLongerReadable: true);

        groundMesh = CreateQuadMesh(unionRect, GroundY);
        groundMaterial = CreateUrpLitMaterial(Color.white, stitchedTexture);
        groundObject = CreateGroundObject(parentRoot, $"GeoMapGround_{style}", groundMesh, groundMaterial);
    }

    void BuildClayDisc(Transform parentRoot, float radiusMeters)
    {
        DestroyVisuals();

        groundMesh = CreateDiscMesh(radiusMeters, GroundY, ClayDiscSegments);
        groundMaterial = CreateUrpLitMaterial(MatteClayColor, null);
        groundObject = CreateGroundObject(parentRoot, "GeoMapGround_ClayOnly", groundMesh, groundMaterial);
    }

    static GameObject CreateGroundObject(Transform parentRoot, string name, Mesh mesh, Material material)
    {
        var go = new GameObject(name);
        if (parentRoot != null)
        {
            go.transform.SetParent(parentRoot, false);
        }
        go.transform.localPosition = Vector3.zero;
        go.transform.localRotation = Quaternion.identity;
        go.transform.localScale = Vector3.one;

        var mf = go.AddComponent<MeshFilter>();
        mf.sharedMesh = mesh;

        var mr = go.AddComponent<MeshRenderer>();
        mr.sharedMaterial = material;
        mr.shadowCastingMode = ShadowCastingMode.Off;
        mr.receiveShadows = true;

        return go;
    }

    static Mesh CreateQuadMesh(Rect rect, float y)
    {
        var mesh = new Mesh { name = "GeoMapGroundQuad" };
        mesh.vertices = new[]
        {
            new Vector3(rect.xMin, y, rect.yMin),
            new Vector3(rect.xMin, y, rect.yMax),
            new Vector3(rect.xMax, y, rect.yMax),
            new Vector3(rect.xMax, y, rect.yMin)
        };
        mesh.normals = new[]
        {
            Vector3.up,
            Vector3.up,
            Vector3.up,
            Vector3.up
        };
        mesh.uv = new[]
        {
            new Vector2(0f, 0f),
            new Vector2(0f, 1f),
            new Vector2(1f, 1f),
            new Vector2(1f, 0f)
        };
        mesh.triangles = new[] { 0, 1, 2, 0, 2, 3 };
        mesh.RecalculateBounds();
        return mesh;
    }

    static Mesh CreateDiscMesh(float radius, float y, int segments)
    {
        var mesh = new Mesh { name = "GeoMapGroundClayDisc" };
        var verts = new Vector3[segments + 1];
        var normals = new Vector3[segments + 1];
        var uvs = new Vector2[segments + 1];
        var tris = new int[segments * 3];

        verts[0] = new Vector3(0f, y, 0f);
        normals[0] = Vector3.up;
        uvs[0] = new Vector2(0.5f, 0.5f);

        float step = Mathf.PI * 2f / segments;
        for (int i = 0; i < segments; i++)
        {
            // Clockwise angle from +Z so triangle (0, i+1, next) faces +Y in Unity's left-handed coords.
            float angle = i * step;
            float sin = Mathf.Sin(angle);
            float cos = Mathf.Cos(angle);

            verts[i + 1] = new Vector3(sin * radius, y, cos * radius);
            normals[i + 1] = Vector3.up;
            uvs[i + 1] = new Vector2(0.5f + sin * 0.5f, 0.5f + cos * 0.5f);

            int next = (i + 1) % segments + 1;
            int ti = i * 3;
            tris[ti] = 0;
            tris[ti + 1] = i + 1;
            tris[ti + 2] = next;
        }

        mesh.vertices = verts;
        mesh.normals = normals;
        mesh.uv = uvs;
        mesh.triangles = tris;
        mesh.RecalculateBounds();
        return mesh;
    }

    static Material CreateUrpLitMaterial(Color baseColor, Texture2D baseMap)
    {
        Shader shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null)
        {
            shader = Shader.Find("Standard");
        }

        var mat = new Material(shader)
        {
            name = baseMap != null ? $"Mat_{baseMap.name}" : "Mat_GeoMapGroundClay"
        };

        if (mat.HasProperty(BaseColorId)) mat.SetColor(BaseColorId, baseColor);
        mat.color = baseColor;

        if (baseMap != null)
        {
            if (mat.HasProperty(BaseMapId)) mat.SetTexture(BaseMapId, baseMap);
            mat.mainTexture = baseMap;
        }

        if (mat.HasProperty(SmoothnessId)) mat.SetFloat(SmoothnessId, 0.08f);
        if (mat.HasProperty(MetallicId)) mat.SetFloat(MetallicId, 0f);
        return mat;
    }

    static void ApplyRadialHorizonFade(Color32[] pixels, int texSize, Rect unionRect, float radiusMeters)
    {
        float outerRadius = Mathf.Max(radiusMeters, 10f);
        float innerRadius = outerRadius * 0.88f;
        float invFadeBand = 1f / Mathf.Max(outerRadius - innerRadius, 0.001f);
        float invSize = 1f / texSize;

        byte clayR = MatteClayColor32.r;
        byte clayG = MatteClayColor32.g;
        byte clayB = MatteClayColor32.b;

        for (int py = 0; py < texSize; py++)
        {
            float v = (py + 0.5f) * invSize;
            float localZ = Mathf.Lerp(unionRect.yMin, unionRect.yMax, v);
            float z2 = localZ * localZ;
            int rowOffset = py * texSize;

            for (int px = 0; px < texSize; px++)
            {
                float u = (px + 0.5f) * invSize;
                float localX = Mathf.Lerp(unionRect.xMin, unionRect.xMax, u);
                float dist = Mathf.Sqrt(localX * localX + z2);

                if (dist <= innerRadius)
                {
                    continue;
                }

                int idx = rowOffset + px;
                if (dist >= outerRadius)
                {
                    pixels[idx] = MatteClayColor32;
                }
                else
                {
                    float t = (dist - innerRadius) * invFadeBand;
                    t = t * t * (3f - 2f * t); // Smoothstep

                    Color32 src = pixels[idx];
                    pixels[idx] = new Color32(
                        (byte)Mathf.RoundToInt(src.r + (clayR - src.r) * t),
                        (byte)Mathf.RoundToInt(src.g + (clayG - src.g) * t),
                        (byte)Mathf.RoundToInt(src.b + (clayB - src.b) * t),
                        255);
                }
            }
        }
    }

    static void BlitTileIntoStitched(
        Texture2D tileTex,
        Color32[] stitched,
        int stitchedSize,
        int gridCol,
        int gridRow)
    {
        int srcW = tileTex.width;
        int srcH = tileTex.height;
        if (srcW <= 0 || srcH <= 0)
        {
            return;
        }

        Color32[] srcPixels = tileTex.GetPixels32();
        int dstOffsetX = gridCol * TilePixelSize;
        int dstOffsetY = gridRow * TilePixelSize;

        if (srcW == TilePixelSize && srcH == TilePixelSize)
        {
            for (int y = 0; y < TilePixelSize; y++)
            {
                int srcRowStart = y * TilePixelSize;
                int dstRowStart = (dstOffsetY + y) * stitchedSize + dstOffsetX;
                Array.Copy(srcPixels, srcRowStart, stitched, dstRowStart, TilePixelSize);
            }
        }
        else
        {
            for (int y = 0; y < TilePixelSize; y++)
            {
                int sy = Mathf.Clamp((int)((y + 0.5f) * srcH / TilePixelSize), 0, srcH - 1);
                int srcRowStart = sy * srcW;
                int dstRowStart = (dstOffsetY + y) * stitchedSize + dstOffsetX;

                for (int x = 0; x < TilePixelSize; x++)
                {
                    int sx = Mathf.Clamp((int)((x + 0.5f) * srcW / TilePixelSize), 0, srcW - 1);
                    stitched[dstRowStart + x] = srcPixels[srcRowStart + sx];
                }
            }
        }
    }

    static bool TryLoadCachedTile(string cachePath, Texture2D decodeTex)
    {
        if (string.IsNullOrEmpty(cachePath) || !File.Exists(cachePath))
        {
            return false;
        }

        try
        {
            byte[] bytes = File.ReadAllBytes(cachePath);
            if (bytes == null || bytes.Length == 0)
            {
                return false;
            }
            return ImageConversion.LoadImage(decodeTex, bytes, false);
        }
        catch
        {
            return false;
        }
    }

    static void TryWriteCacheFile(string cachePath, byte[] bytes)
    {
        if (string.IsNullOrEmpty(cachePath) || bytes == null || bytes.Length == 0)
        {
            return;
        }

        try
        {
            string dir = Path.GetDirectoryName(cachePath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }
            File.WriteAllBytes(cachePath, bytes);
        }
        catch
        {
            // Ignore disk cache write failures silently so offline/restricted environments remain clean.
        }
    }

    static string BuildTileUrl(string style, int zoom, int tileX, int tileY)
    {
        if (string.Equals(style, StyleSatellite, StringComparison.Ordinal))
        {
            return $"https://server.arcgisonline.com/ArcGIS/rest/services/World_Imagery/MapServer/tile/{zoom}/{tileY}/{tileX}";
        }

        return $"https://basemaps.cartocdn.com/light_all/{zoom}/{tileX}/{tileY}.png";
    }

    static string NormalizeStyle(string style)
    {
        if (string.IsNullOrWhiteSpace(style))
        {
            return StyleCleanMap;
        }

        string trimmed = style.Trim();
        for (int i = 0; i < SupportedStyles.Length; i++)
        {
            if (string.Equals(SupportedStyles[i], trimmed, StringComparison.OrdinalIgnoreCase))
            {
                return SupportedStyles[i];
            }
        }

        return StyleCleanMap;
    }

    static Color32[] CreateFilledBuffer(int length, Color32 fill)
    {
        var buffer = new Color32[length];
        for (int i = 0; i < length; i++)
        {
            buffer[i] = fill;
        }
        return buffer;
    }

    static void DisposeRequests(UnityWebRequest[] requests)
    {
        if (requests == null) return;
        for (int i = 0; i < requests.Length; i++)
        {
            requests[i]?.Dispose();
        }
    }

    static void SafeDestroy(UnityEngine.Object obj)
    {
        if (obj == null) return;
        if (Application.isPlaying)
        {
            Destroy(obj);
        }
        else
        {
            DestroyImmediate(obj);
        }
    }
}

```

---

## 20. Assets/Scripts/GeoContextController.cs
```csharp
using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Thin provider interface so alternative 3D surroundings backends (e.g. Cesium / Google 3D Tiles)
/// can plug in alongside the default OpenStreetMap Overpass extrusion pipeline.
/// </summary>
public interface ISurroundingsProvider
{
    bool IsGeoActive { get; }
    double CurrentLat { get; }
    double CurrentLon { get; }
    float CurrentRadiusMeters { get; }

    void LoadLocation(double lat, double lon, float radiusMeters, string label = "Custom Pin", bool forceRefresh = false);
    void ClearGeoContext();
}

/// <summary>
/// Attached to every extruded OSM surrounding building so TowerOverview clicks can inspect,
/// override floor height, or hide individual neighboring structures.
/// </summary>
public class OsmBuildingHandle : MonoBehaviour
{
    public long osmId;
    public string baseName;
    public string displayName;
    public int floors;
    public bool isHeightEstimated;
    public bool isOverridden;
    public List<Vector2> footprintXZ;
    public MeshFilter meshFilter;
    public MeshCollider meshCollider;
    public MeshRenderer meshRenderer;
}

/// <summary>
/// Summary metadata emitted when a 250m surrounding context finishes loading.
/// </summary>
public class GeoContextSummary
{
    public int buildingCount;
    public int clippedCount;
    public int parkCount;
    public int waterCount;
    public int roadCount;
    public string label;
    public double lat;
    public double lon;
    public float radiusMeters;
    public bool fromCache;
}

/// <summary>
/// Headless MonoBehaviour orchestrating real-world 250m surroundings:
/// fetches OSM data (or loads offline samples), clips the origin plot, extrudes buildings on Layer 2
/// for SunlightAuditUtility, scatters trees in parks, drapes map/satellite ground tiles under
/// SocietyLayoutController.GroundAnchor, syncs North rotation with SunlightController, and manages
/// per-building floor/hide overrides.
/// </summary>
public class GeoContextController : MonoBehaviour, ISurroundingsProvider
{
    const int ObstructionLayer = 2; // Unity built-in "Ignore Raycast" layer (SunlightAuditUtility.ObstructionLayerMask)
    const int MinOverrideFloors = 1;
    const int MaxOverrideFloors = 80;
    const float DefaultFloorHeightMeters = OsmDataClient.DefaultFloorHeightMeters;
    const float ParkElevationY = 0.05f;
    const float WaterElevationY = 0.04f;
    const float RoadElevationY = 0.03f;
    const int MinParkTrees = 4;
    const int MaxParkTrees = 40;

    static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
    static readonly int SmoothnessId = Shader.PropertyToID("_Smoothness");
    static readonly int MetallicId = Shader.PropertyToID("_Metallic");

    static readonly Color TaggedBuildingColor = Hex(0xE6, 0xE0, 0xD6);
    static readonly Color EstimatedBuildingColor = Hex(0xD8, 0xD5, 0xCF);
    static readonly Color OverrideBuildingColor = Hex(0xD9, 0x8C, 0x6C);
    static readonly Color ParkColor = Hex(0xA3, 0xBD, 0x96);
    static readonly Color WaterColor = Hex(0x9B, 0xBA, 0xC8);
    static readonly Color RoadColor = Hex(0xCF, 0xBC, 0xB4);
    static readonly Color TrunkColor = Hex(0x7B, 0x66, 0x52);
    static readonly Color CrownColorA = Hex(0x7A, 0x99, 0x6C);
    static readonly Color CrownColorB = Hex(0x6D, 0x8C, 0x61);

    public event Action<string> OnStatusChanged;
    public event Action<GeoContextSummary> OnContextLoaded;
    public event Action OnOverridesChanged;

    public bool IsGeoActive { get; private set; }
    public double CurrentLat { get; private set; }
    public double CurrentLon { get; private set; }
    public float CurrentRadiusMeters { get; private set; } = 250f;
    public string CurrentLabel { get; private set; } = "";
    public string CurrentMapStyle { get; private set; } = MapTileGroundBuilder.StyleCleanMap;
    public string LastStatus { get; private set; } = "No real-world map loaded.";
    public GeoContextSummary LastSummary { get; private set; }
    public OsmBuildingHandle SelectedHandle { get; private set; }
    public Transform GeoContextRoot => geoContextRoot;
    public float PlotClearanceMeters = 2.0f;

    InteriorPrototype app;
    SunlightController sunlightController;
    SocietyLayoutController societyController;
    MapTileGroundBuilder groundBuilder;

    Transform geoContextRoot;
    Transform buildingsRoot;
    Transform areasRoot;
    Transform roadsRoot;

    OsmContextDataset currentDataset;
    Coroutine activeRequest;
    bool subscribedToSun;
    float lastAppliedNorthDeg = float.NaN;

    readonly Dictionary<long, OsmBuildingHandle> handlesById = new Dictionary<long, OsmBuildingHandle>();
    readonly Dictionary<long, InteriorPrototype.OsmBuildingOverride> overridesById = new Dictionary<long, InteriorPrototype.OsmBuildingOverride>();
    readonly List<Mesh> ownedMeshes = new List<Mesh>();
    readonly Dictionary<long, Material> materialCache = new Dictionary<long, Material>();

    void Awake()
    {
        ResolveDependencies();
    }

    void OnEnable()
    {
        ResolveDependencies();
        EnsureSunSubscription();
    }

    void Start()
    {
        ResolveDependencies();
        EnsureSunSubscription();
    }

    void OnDisable()
    {
        UnsubscribeSun();
    }

    void OnDestroy()
    {
        UnsubscribeSun();
        CancelActiveRequest();
        ClearSceneVisuals();

        foreach (var kv in materialCache)
        {
            SafeDestroy(kv.Value);
        }
        materialCache.Clear();

        if (geoContextRoot != null)
        {
            SafeDestroy(geoContextRoot.gameObject);
            geoContextRoot = null;
        }
    }

    public void LoadLocation(double lat, double lon, float radiusMeters, string label = "Custom Pin", bool forceRefresh = false)
    {
        if (!double.IsFinite(lat) || !double.IsFinite(lon))
        {
            EmitStatus("Invalid coordinates.");
            return;
        }

        ResolveDependencies();
        CancelActiveRequest();

        double clampedLat = Math.Max(-85.0, Math.Min(85.0, lat));
        double clampedLon = Math.Max(-180.0, Math.Min(180.0, lon));
        float clampedRadius = Mathf.Clamp(float.IsFinite(radiusMeters) ? radiusMeters : 250f, 50f, 500f);
        string resolvedLabel = string.IsNullOrWhiteSpace(label) ? $"{clampedLat:F4}, {clampedLon:F4}" : label.Trim();

        EmitStatus($"Fetching {clampedRadius:F0}m surroundings for {resolvedLabel}...");
        activeRequest = StartCoroutine(FetchLocationCoroutine(clampedLat, clampedLon, clampedRadius, resolvedLabel, forceRefresh));
    }

    public void LoadLocationFromInput(string queryOrUrl, float radiusMeters)
    {
        if (string.IsNullOrWhiteSpace(queryOrUrl))
        {
            EmitStatus("Enter a place name, lat,lon, or Google Maps URL.");
            return;
        }

        string trimmed = queryOrUrl.Trim();
        float clampedRadius = Mathf.Clamp(float.IsFinite(radiusMeters) ? radiusMeters : 250f, 50f, 500f);

        if (IsOfflineSampleName(trimmed))
        {
            LoadOfflineSample(trimmed);
            return;
        }

        if (GeoMath.TryParseLocationInput(trimmed, out double lat, out double lon))
        {
            LoadLocation(lat, lon, clampedRadius, $"{lat:F4}, {lon:F4}", false);
            return;
        }

        ResolveDependencies();
        CancelActiveRequest();
        EmitStatus($"Searching \"{trimmed}\"...");
        activeRequest = StartCoroutine(SearchAndLoadCoroutine(trimmed, clampedRadius));
    }

    public void LoadOfflineSample(string sampleName)
    {
        ResolveDependencies();
        CancelActiveRequest();

        OsmContextDataset dataset = OsmDataClient.LoadOfflineSample(sampleName);
        if (dataset == null)
        {
            EmitStatus($"Offline sample '{sampleName}' not found.");
            return;
        }

        string canonicalLabel = NormalizeSampleLabel(sampleName, dataset.sourceLabel);
        ApplyDataset(dataset, canonicalLabel, useOfflineClayFallbackWhenOffline: true);
    }

    public void SetMapGroundStyle(string style)
    {
        string normalized = NormalizeMapStyle(style);
        if (string.Equals(CurrentMapStyle, normalized, StringComparison.Ordinal))
        {
            return;
        }

        CurrentMapStyle = normalized;
        if (IsGeoActive && currentDataset != null)
        {
            UpdateRoadVisibility();
            RebuildGroundTiles();
            EmitStatus($"Map ground style: {CurrentMapStyle}");
        }
    }

    public void SetBuildingFloorsOverride(long osmId, int floors)
    {
        int clamped = Mathf.Clamp(floors, MinOverrideFloors, MaxOverrideFloors);
        if (!overridesById.TryGetValue(osmId, out var ov))
        {
            ov = new InteriorPrototype.OsmBuildingOverride { osmId = osmId, floors = clamped, hidden = false };
            overridesById[osmId] = ov;
        }
        else
        {
            ov.floors = clamped;
            ov.hidden = false;
        }

        if (handlesById.TryGetValue(osmId, out OsmBuildingHandle handle) && handle != null)
        {
            ApplyOverrideToHandle(handle, ov);
            Physics.SyncTransforms();
        }

        OnOverridesChanged?.Invoke();
    }

    public void SetBuildingHidden(long osmId, bool hidden)
    {
        if (!overridesById.TryGetValue(osmId, out var ov))
        {
            int curFloors = handlesById.TryGetValue(osmId, out var h) && h != null ? h.floors : 3;
            ov = new InteriorPrototype.OsmBuildingOverride { osmId = osmId, floors = curFloors, hidden = hidden };
            overridesById[osmId] = ov;
        }
        else
        {
            ov.hidden = hidden;
        }

        if (handlesById.TryGetValue(osmId, out OsmBuildingHandle handle) && handle != null)
        {
            handle.gameObject.SetActive(!hidden);
            if (hidden && SelectedHandle == handle)
            {
                SetSelectedBuilding(null);
            }
            Physics.SyncTransforms();
        }

        OnOverridesChanged?.Invoke();
    }

    public void SetSelectedBuilding(OsmBuildingHandle handle)
    {
        if (SelectedHandle == handle) return;

        OsmBuildingHandle previous = SelectedHandle;
        SelectedHandle = handle;

        if (previous != null)
        {
            RefreshHandleMaterial(previous);
        }
        if (SelectedHandle != null)
        {
            RefreshHandleMaterial(SelectedHandle);
        }
    }

    public void ClearGeoContext()
    {
        ResolveDependencies();
        CancelActiveRequest();

        currentDataset = null;
        SelectedHandle = null;
        IsGeoActive = false;
        CurrentLabel = "";
        LastSummary = null;
        overridesById.Clear();

        ClearSceneVisuals();

        if (societyController != null)
        {
            societyController.SetManualPresetVisible(true);
        }

        Physics.SyncTransforms();
        EmitStatus("Real-world surroundings cleared.");
        OnContextLoaded?.Invoke(null);
    }

    public void ReapplyPlotClipping()
    {
        if (!IsGeoActive || currentDataset == null) return;
        RebuildDatasetGeometry(rebuildGround: false);
    }

    public List<InteriorPrototype.OsmBuildingOverride> ExportOverrides()
    {
        var list = new List<InteriorPrototype.OsmBuildingOverride>(overridesById.Count);
        foreach (var kv in overridesById)
        {
            if (kv.Value == null) continue;
            list.Add(new InteriorPrototype.OsmBuildingOverride
            {
                osmId = kv.Value.osmId,
                floors = kv.Value.floors,
                hidden = kv.Value.hidden
            });
        }
        return list;
    }

    public void ImportOverrides(List<InteriorPrototype.OsmBuildingOverride> list)
    {
        overridesById.Clear();
        if (list != null)
        {
            for (int i = 0; i < list.Count; i++)
            {
                var ov = list[i];
                if (ov == null || ov.osmId == 0) continue;
                overridesById[ov.osmId] = new InteriorPrototype.OsmBuildingOverride
                {
                    osmId = ov.osmId,
                    floors = Mathf.Clamp(ov.floors, MinOverrideFloors, MaxOverrideFloors),
                    hidden = ov.hidden
                };
            }
        }

        if (IsGeoActive)
        {
            foreach (var kv in overridesById)
            {
                if (handlesById.TryGetValue(kv.Key, out OsmBuildingHandle handle) && handle != null)
                {
                    ApplyOverrideToHandle(handle, kv.Value);
                }
            }
            Physics.SyncTransforms();
            OnOverridesChanged?.Invoke();
        }
    }

    public bool TryGetBuildingHandle(long osmId, out OsmBuildingHandle handle)
    {
        return handlesById.TryGetValue(osmId, out handle) && handle != null;
    }

    IEnumerator FetchLocationCoroutine(double lat, double lon, float radiusMeters, string label, bool forceRefresh)
    {
        OsmContextDataset fetched = null;
        string error = null;

        yield return OsmDataClient.FetchOsmContext(
            lat,
            lon,
            radiusMeters,
            forceRefresh,
            ds => fetched = ds,
            err => error = err);

        activeRequest = null;

        if (fetched == null)
        {
            EmitStatus(string.IsNullOrEmpty(error) ? "Failed to fetch OSM surroundings." : error);
            yield break;
        }

        ApplyDataset(fetched, label, useOfflineClayFallbackWhenOffline: false);
    }

    IEnumerator SearchAndLoadCoroutine(string query, float radiusMeters)
    {
        List<NominatimPlace> results = null;
        string error = null;

        yield return OsmDataClient.SearchPlace(
            query,
            list => results = list,
            err => error = err);

        activeRequest = null;

        if (results == null || results.Count == 0)
        {
            EmitStatus(string.IsNullOrEmpty(error) ? $"No place found for \"{query}\"." : error);
            yield break;
        }

        NominatimPlace best = results[0];
        string shortLabel = ShortenPlaceLabel(best.displayName, query);
        LoadLocation(best.lat, best.lon, radiusMeters, shortLabel, false);
    }

    void ApplyDataset(OsmContextDataset dataset, string label, bool useOfflineClayFallbackWhenOffline)
    {
        EnsureGeoContextRoot();
        EnsureSunSubscription();

        currentDataset = dataset;
        CurrentLat = dataset.originLat;
        CurrentLon = dataset.originLon;
        CurrentRadiusMeters = dataset.radiusMeters;
        CurrentLabel = string.IsNullOrWhiteSpace(label) ? dataset.sourceLabel : label.Trim();
        IsGeoActive = true;

        if (societyController != null)
        {
            societyController.SetManualPresetVisible(false);
        }

        // Calibrate real solar position first so NorthOffsetDegrees and sun direction are current
        if (sunlightController != null)
        {
            float tz = GeoMath.EstimateTimezoneOffsetHours(CurrentLat, CurrentLon);
            sunlightController.SetLocation((float)CurrentLat, (float)CurrentLon, tz, CurrentLabel);
        }

        SyncNorthRotation(reapplyClippingIfChanged: false);
        RebuildDatasetGeometry(rebuildGround: true, offlineSample: useOfflineClayFallbackWhenOffline);

        string latDir = CurrentLat >= 0 ? "N" : "S";
        string cacheTag = dataset.fromCache ? " · Cached" : "";
        string status = $"Loaded {LastSummary.buildingCount} buildings, {LastSummary.parkCount} parks ({CurrentRadiusMeters:F0}m{cacheTag}) · Sun calibrated to {CurrentLabel} ({Math.Abs(CurrentLat):F2}°{latDir})";
        EmitStatus(status);
        OnContextLoaded?.Invoke(LastSummary);
    }

    void RebuildDatasetGeometry(bool rebuildGround, bool offlineSample = false)
    {
        if (currentDataset == null) return;

        EnsureGeoContextRoot();

        long selectedId = SelectedHandle != null ? SelectedHandle.osmId : 0L;
        SelectedHandle = null;

        ClearGeometryChildren();

        Rect plotRect = ComputeOriginPlotRect();
        float northDeg = sunlightController != null ? sunlightController.NorthOffsetDegrees : 0f;
        Quaternion northRot = Quaternion.Euler(0f, -northDeg, 0f);

        int builtBuildings = 0;
        int clippedBuildings = 0;
        var rotatedScratch = new List<Vector2>(32);

        if (currentDataset.buildings != null)
        {
            for (int i = 0; i < currentDataset.buildings.Count; i++)
            {
                OsmBuilding b = currentDataset.buildings[i];
                if (b == null || b.footprintXZ == null || b.footprintXZ.Count < 3)
                    continue;

                // Transform footprint into active-unit local space before origin-plot overlap test
                rotatedScratch.Clear();
                for (int p = 0; p < b.footprintXZ.Count; p++)
                {
                    Vector2 pt = b.footprintXZ[p];
                    Vector3 r = northRot * new Vector3(pt.x, 0f, pt.y);
                    rotatedScratch.Add(new Vector2(r.x, r.z));
                }

                if (GeoMath.PolygonOverlapsRect(rotatedScratch, plotRect))
                {
                    clippedBuildings++;
                    continue;
                }

                OsmBuildingHandle handle = BuildOsmBuilding(b);
                if (handle == null) continue;

                if (overridesById.TryGetValue(b.osmId, out var ov) && ov != null)
                {
                    ApplyOverrideToHandle(handle, ov);
                }

                handlesById[b.osmId] = handle;
                builtBuildings++;

                if (selectedId != 0L && b.osmId == selectedId && handle.gameObject.activeSelf)
                {
                    SelectedHandle = handle;
                    RefreshHandleMaterial(handle);
                }
            }
        }

        int parkCount = 0;
        int waterCount = 0;
        if (currentDataset.areas != null)
        {
            for (int i = 0; i < currentDataset.areas.Count; i++)
            {
                OsmArea area = currentDataset.areas[i];
                if (area == null || area.polygonXZ == null || area.polygonXZ.Count < 3)
                    continue;

                if (string.Equals(area.kind, "Water", StringComparison.OrdinalIgnoreCase))
                {
                    if (BuildAreaVisual(area, WaterElevationY, WaterColor, 0.35f, scatterTrees: false))
                    {
                        waterCount++;
                    }
                }
                else
                {
                    if (BuildAreaVisual(area, ParkElevationY, ParkColor, 0.08f, scatterTrees: true))
                    {
                        parkCount++;
                    }
                }
            }
        }

        int roadCount = 0;
        if (currentDataset.roads != null)
        {
            for (int i = 0; i < currentDataset.roads.Count; i++)
            {
                OsmRoad road = currentDataset.roads[i];
                if (road == null || road.pointsXZ == null || road.pointsXZ.Count < 2)
                    continue;

                if (BuildRoadVisual(road))
                {
                    roadCount++;
                }
            }
        }

        UpdateRoadVisibility();

        if (rebuildGround)
        {
            RebuildGroundTiles(offlineSample);
        }

        LastSummary = new GeoContextSummary
        {
            buildingCount = builtBuildings,
            clippedCount = clippedBuildings,
            parkCount = parkCount,
            waterCount = waterCount,
            roadCount = roadCount,
            label = CurrentLabel,
            lat = CurrentLat,
            lon = CurrentLon,
            radiusMeters = CurrentRadiusMeters,
            fromCache = currentDataset.fromCache
        };

        Physics.SyncTransforms();
    }

    OsmBuildingHandle BuildOsmBuilding(OsmBuilding data)
    {
        int floors = Mathf.Clamp(data.estimatedFloors, MinOverrideFloors, MaxOverrideFloors);
        float height = data.taggedHeightMeters.HasValue && data.taggedHeightMeters.Value > 1.5f
            ? data.taggedHeightMeters.Value
            : floors * DefaultFloorHeightMeters;

        Mesh mesh = PolygonExtruder.BuildExtrudedPrism(data.footprintXZ, height, 0f);
        if (mesh == null) return null;
        ownedMeshes.Add(mesh);

        string displayName = FormatBuildingDisplayName(data.name, data.osmId, floors);
        var go = new GameObject(displayName);
        go.layer = ObstructionLayer;
        go.transform.SetParent(buildingsRoot, false);

        var mf = go.AddComponent<MeshFilter>();
        mf.sharedMesh = mesh;

        var mr = go.AddComponent<MeshRenderer>();
        mr.shadowCastingMode = ShadowCastingMode.On;
        mr.receiveShadows = true;

        var mc = go.AddComponent<MeshCollider>();
        mc.convex = false;
        mc.sharedMesh = mesh;

        var handle = go.AddComponent<OsmBuildingHandle>();
        handle.osmId = data.osmId;
        handle.baseName = data.name;
        handle.displayName = displayName;
        handle.floors = floors;
        handle.isHeightEstimated = data.isHeightEstimated;
        handle.isOverridden = false;
        handle.footprintXZ = new List<Vector2>(data.footprintXZ);
        handle.meshFilter = mf;
        handle.meshCollider = mc;
        handle.meshRenderer = mr;

        RefreshHandleMaterial(handle);
        return handle;
    }

    void ApplyOverrideToHandle(OsmBuildingHandle handle, InteriorPrototype.OsmBuildingOverride ov)
    {
        if (handle == null || ov == null) return;

        int clampedFloors = Mathf.Clamp(ov.floors, MinOverrideFloors, MaxOverrideFloors);
        bool floorsChanged = handle.floors != clampedFloors;

        handle.floors = clampedFloors;
        handle.isOverridden = true;
        handle.displayName = FormatBuildingDisplayName(handle.baseName, handle.osmId, clampedFloors);
        handle.gameObject.name = handle.displayName;

        if (floorsChanged && handle.footprintXZ != null && handle.footprintXZ.Count >= 3)
        {
            float newHeight = clampedFloors * DefaultFloorHeightMeters;
            Mesh newMesh = PolygonExtruder.BuildExtrudedPrism(handle.footprintXZ, newHeight, 0f);
            if (newMesh != null)
            {
                Mesh oldMesh = handle.meshFilter != null ? handle.meshFilter.sharedMesh : null;
                if (handle.meshFilter != null) handle.meshFilter.sharedMesh = newMesh;
                if (handle.meshCollider != null)
                {
                    handle.meshCollider.sharedMesh = null;
                    handle.meshCollider.sharedMesh = newMesh;
                }
                ownedMeshes.Add(newMesh);
                if (oldMesh != null)
                {
                    ownedMeshes.Remove(oldMesh);
                    SafeDestroy(oldMesh);
                }
            }
        }

        handle.gameObject.SetActive(!ov.hidden);
        RefreshHandleMaterial(handle);
    }

    void RefreshHandleMaterial(OsmBuildingHandle handle)
    {
        if (handle == null || handle.meshRenderer == null) return;

        if (handle == SelectedHandle || handle.isOverridden)
        {
            handle.meshRenderer.sharedMaterial = GetSharedMaterial(OverrideBuildingColor, 0.16f);
        }
        else if (handle.isHeightEstimated)
        {
            handle.meshRenderer.sharedMaterial = GetSharedMaterial(EstimatedBuildingColor, 0.10f);
        }
        else
        {
            handle.meshRenderer.sharedMaterial = GetSharedMaterial(TaggedBuildingColor, 0.12f);
        }
    }

    bool BuildAreaVisual(OsmArea area, float yOffset, Color color, float smoothness, bool scatterTrees)
    {
        Mesh mesh = PolygonExtruder.BuildFlatAreaMesh(area.polygonXZ, yOffset);
        if (mesh == null) return false;
        ownedMeshes.Add(mesh);

        string goName = !string.IsNullOrWhiteSpace(area.name)
            ? area.name
            : $"{area.kind}_{area.osmId}";

        var go = new GameObject(goName);
        go.transform.SetParent(areasRoot, false);

        var mf = go.AddComponent<MeshFilter>();
        mf.sharedMesh = mesh;

        var mr = go.AddComponent<MeshRenderer>();
        mr.sharedMaterial = GetSharedMaterial(color, smoothness);
        mr.shadowCastingMode = ShadowCastingMode.Off;
        mr.receiveShadows = true;

        if (scatterTrees)
        {
            ScatterTreesInPark(go.transform, area.polygonXZ, area.osmId, yOffset);
        }

        return true;
    }

    void ScatterTreesInPark(Transform parkParent, List<Vector2> poly, long seedId, float baseY)
    {
        float areaSqm = GeoMath.PolygonArea(poly);
        if (areaSqm < 40f) return;

        int targetTrees = Mathf.Clamp(Mathf.RoundToInt(areaSqm / 120f), MinParkTrees, MaxParkTrees);

        float minX = float.MaxValue, maxX = float.MinValue;
        float minZ = float.MaxValue, maxZ = float.MinValue;
        for (int i = 0; i < poly.Count; i++)
        {
            Vector2 p = poly[i];
            if (p.x < minX) minX = p.x;
            if (p.x > maxX) maxX = p.x;
            if (p.y < minZ) minZ = p.y;
            if (p.y > maxZ) maxZ = p.y;
        }

        float spanX = maxX - minX;
        float spanZ = maxZ - minZ;
        if (spanX < 2f || spanZ < 2f) return;

        Material trunkMat = GetSharedMaterial(TrunkColor, 0.08f);
        Material crownMatA = GetSharedMaterial(CrownColorA, 0.10f);
        Material crownMatB = GetSharedMaterial(CrownColorB, 0.10f);

        uint rng = (uint)(seedId ^ (seedId >> 32) ^ 0x9E3779B9L);
        if (rng == 0u) rng = 1u;

        int placed = 0;
        int attempts = 0;
        int maxAttempts = targetTrees * 8;
        var placedPositions = new List<Vector2>(targetTrees);
        const float minTreeSpacingSq = 12.25f; // 3.5m spacing

        while (placed < targetTrees && attempts < maxAttempts)
        {
            attempts++;
            float x = minX + NextFloat01(ref rng) * spanX;
            float z = minZ + NextFloat01(ref rng) * spanZ;
            Vector2 candidate = new Vector2(x, z);

            if (!GeoMath.PointInPolygon(candidate, poly)) continue;

            bool tooClose = false;
            for (int k = 0; k < placedPositions.Count; k++)
            {
                if ((placedPositions[k] - candidate).sqrMagnitude < minTreeSpacingSq)
                {
                    tooClose = true;
                    break;
                }
            }
            if (tooClose) continue;

            placedPositions.Add(candidate);
            placed++;

            float trunkH = Mathf.Lerp(2.0f, 3.2f, NextFloat01(ref rng));
            float trunkD = Mathf.Lerp(0.30f, 0.44f, NextFloat01(ref rng));
            float crownD = Mathf.Lerp(2.4f, 3.8f, NextFloat01(ref rng));

            var trunk = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            trunk.name = "ParkTreeTrunk_" + placed;
            trunk.transform.SetParent(parkParent, false);
            trunk.transform.localPosition = new Vector3(x, baseY + trunkH * 0.5f, z);
            trunk.transform.localScale = new Vector3(trunkD, trunkH * 0.5f, trunkD);
            RemoveCollider(trunk);
            ConfigureRenderer(trunk, trunkMat, ShadowCastingMode.On, true);

            var crown = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            crown.name = "ParkTreeCrown_" + placed;
            crown.transform.SetParent(parkParent, false);
            crown.transform.localPosition = new Vector3(x, baseY + trunkH + crownD * 0.36f, z);
            crown.transform.localScale = new Vector3(crownD, crownD * 0.85f, crownD);
            RemoveCollider(crown);
            ConfigureRenderer(crown, (placed % 2 == 0) ? crownMatA : crownMatB, ShadowCastingMode.On, true);
        }
    }

    bool BuildRoadVisual(OsmRoad road)
    {
        float width = Mathf.Clamp(road.widthMeters > 0.5f ? road.widthMeters : 5.5f, 1.5f, 16f);
        Mesh mesh = PolygonExtruder.BuildRoadRibbonMesh(road.pointsXZ, width, RoadElevationY);
        if (mesh == null) return false;
        ownedMeshes.Add(mesh);

        var go = new GameObject($"Road_{road.highwayType}_{road.osmId}");
        go.transform.SetParent(roadsRoot, false);

        var mf = go.AddComponent<MeshFilter>();
        mf.sharedMesh = mesh;

        var mr = go.AddComponent<MeshRenderer>();
        mr.sharedMaterial = GetSharedMaterial(RoadColor, 0.08f);
        mr.shadowCastingMode = ShadowCastingMode.Off;
        mr.receiveShadows = true;
        return true;
    }

    void UpdateRoadVisibility()
    {
        if (roadsRoot == null) return;
        bool showRoads = !string.Equals(CurrentMapStyle, MapTileGroundBuilder.StyleSatellite, StringComparison.OrdinalIgnoreCase);
        roadsRoot.gameObject.SetActive(showRoads);
    }

    void RebuildGroundTiles(bool offlineSample = false)
    {
        if (groundBuilder == null || geoContextRoot == null) return;

        string styleToBuild = offlineSample && Application.internetReachability == NetworkReachability.NotReachable
            ? MapTileGroundBuilder.StyleClayOnly
            : CurrentMapStyle;

        groundBuilder.BuildGround(geoContextRoot, CurrentLat, CurrentLon, CurrentRadiusMeters, styleToBuild);
    }

    Rect ComputeOriginPlotRect()
    {
        float clearance = Mathf.Max(0f, PlotClearanceMeters);
        if (app == null)
        {
            return new Rect(-4f - clearance, -3f - clearance, 8f + clearance * 2f, 6f + clearance * 2f);
        }

        FloorPlanEditor.Plan plan = app.GetActivePlan();
        if (plan != null)
        {
            bool hasBounds = false;
            float minX = float.MaxValue, maxX = float.MinValue;
            float minZ = float.MaxValue, maxZ = float.MinValue;

            if (plan.floorAreas != null)
            {
                for (int i = 0; i < plan.floorAreas.Count; i++)
                {
                    var fa = plan.floorAreas[i];
                    if (fa == null) continue;
                    minX = Mathf.Min(minX, fa.rect.xMin);
                    maxX = Mathf.Max(maxX, fa.rect.xMax);
                    minZ = Mathf.Min(minZ, fa.rect.yMin);
                    maxZ = Mathf.Max(maxZ, fa.rect.yMax);
                    hasBounds = true;
                }
            }

            if (plan.walls != null)
            {
                for (int i = 0; i < plan.walls.Count; i++)
                {
                    var w = plan.walls[i];
                    if (w == null) continue;
                    minX = Mathf.Min(minX, Mathf.Min(w.a.x, w.b.x));
                    maxX = Mathf.Max(maxX, Mathf.Max(w.a.x, w.b.x));
                    minZ = Mathf.Min(minZ, Mathf.Min(w.a.y, w.b.y));
                    maxZ = Mathf.Max(maxZ, Mathf.Max(w.a.y, w.b.y));
                    hasBounds = true;
                }
            }

            if (hasBounds)
            {
                return new Rect(
                    minX - clearance,
                    minZ - clearance,
                    (maxX - minX) + clearance * 2f,
                    (maxZ - minZ) + clearance * 2f);
            }
        }

        float roomW = Mathf.Max(2f, app.GetRoomWidth());
        float roomD = Mathf.Max(2f, app.GetRoomDepth());
        return new Rect(
            -roomW * 0.5f - clearance,
            -roomD * 0.5f - clearance,
            roomW + clearance * 2f,
            roomD + clearance * 2f);
    }

    void ResolveDependencies()
    {
        if (app == null) app = GetComponent<InteriorPrototype>();
        if (sunlightController == null) sunlightController = GetComponent<SunlightController>();
        if (societyController == null) societyController = GetComponent<SocietyLayoutController>();
        if (groundBuilder == null)
        {
            groundBuilder = GetComponent<MapTileGroundBuilder>();
            if (groundBuilder == null)
            {
                groundBuilder = gameObject.AddComponent<MapTileGroundBuilder>();
            }
        }
    }

    void EnsureGeoContextRoot()
    {
        ResolveDependencies();
        Transform parent = societyController != null ? societyController.GroundAnchor : transform;

        if (geoContextRoot == null)
        {
            var rootGo = new GameObject("GeoContextRoot");
            rootGo.transform.SetParent(parent, false);
            geoContextRoot = rootGo.transform;

            buildingsRoot = CreateChildContainer("GeoBuildings", geoContextRoot);
            areasRoot = CreateChildContainer("GeoAreas", geoContextRoot);
            roadsRoot = CreateChildContainer("GeoRoads", geoContextRoot);
        }
        else if (geoContextRoot.parent != parent)
        {
            geoContextRoot.SetParent(parent, false);
        }
    }

    static Transform CreateChildContainer(string name, Transform parent)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        return go.transform;
    }

    void EnsureSunSubscription()
    {
        if (subscribedToSun || sunlightController == null) return;
        sunlightController.OnSunUpdated += HandleSunUpdated;
        subscribedToSun = true;
    }

    void UnsubscribeSun()
    {
        if (!subscribedToSun) return;
        if (sunlightController != null)
        {
            sunlightController.OnSunUpdated -= HandleSunUpdated;
        }
        subscribedToSun = false;
    }

    void HandleSunUpdated(SolarMath.SolarResult _)
    {
        SyncNorthRotation(reapplyClippingIfChanged: true);
    }

    void SyncNorthRotation(bool reapplyClippingIfChanged)
    {
        if (geoContextRoot == null || sunlightController == null) return;

        float northDeg = sunlightController.NorthOffsetDegrees;
        if (float.IsFinite(lastAppliedNorthDeg) && Mathf.Approximately(lastAppliedNorthDeg, northDeg))
        {
            return;
        }

        lastAppliedNorthDeg = northDeg;
        geoContextRoot.localRotation = Quaternion.Euler(0f, -northDeg, 0f);
        Physics.SyncTransforms();

        if (reapplyClippingIfChanged && IsGeoActive && currentDataset != null)
        {
            ReapplyPlotClipping();
        }
    }

    void CancelActiveRequest()
    {
        if (activeRequest != null)
        {
            StopCoroutine(activeRequest);
            activeRequest = null;
        }
    }

    void ClearSceneVisuals()
    {
        ClearGeometryChildren();
        if (groundBuilder != null)
        {
            groundBuilder.ClearGround();
        }
    }

    void ClearGeometryChildren()
    {
        handlesById.Clear();

        DestroyChildren(buildingsRoot);
        DestroyChildren(areasRoot);
        DestroyChildren(roadsRoot);

        for (int i = 0; i < ownedMeshes.Count; i++)
        {
            SafeDestroy(ownedMeshes[i]);
        }
        ownedMeshes.Clear();
    }

    static void DestroyChildren(Transform parent)
    {
        if (parent == null) return;
        for (int i = parent.childCount - 1; i >= 0; i--)
        {
            Transform child = parent.GetChild(i);
            child.gameObject.SetActive(false);
            child.SetParent(null);
            SafeDestroy(child.gameObject);
        }
    }

    void EmitStatus(string status)
    {
        LastStatus = status ?? "";
        OnStatusChanged?.Invoke(LastStatus);
    }

    Material GetSharedMaterial(Color color, float smoothness)
    {
        Color32 c32 = color;
        int smoothByte = Mathf.Clamp(Mathf.RoundToInt(smoothness * 255f), 0, 255);
        long key = ((long)c32.r << 32) | ((long)c32.g << 24) | ((long)c32.b << 16) | ((long)c32.a << 8) | (long)smoothByte;

        if (materialCache.TryGetValue(key, out Material cached) && cached != null)
        {
            return cached;
        }

        Shader shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null) shader = Shader.Find("Standard");

        var mat = new Material(shader)
        {
            enableInstancing = true
        };
        if (mat.HasProperty(BaseColorId)) mat.SetColor(BaseColorId, color);
        mat.color = color;
        if (mat.HasProperty(SmoothnessId)) mat.SetFloat(SmoothnessId, smoothness);
        if (mat.HasProperty(MetallicId)) mat.SetFloat(MetallicId, 0f);

        materialCache[key] = mat;
        return mat;
    }

    static string FormatBuildingDisplayName(string baseName, long osmId, int floors)
    {
        return !string.IsNullOrWhiteSpace(baseName)
            ? $"{baseName.Trim()} ({floors}F)"
            : $"OSM Building #{osmId} ({floors}F)";
    }

    static string NormalizeMapStyle(string style)
    {
        if (string.IsNullOrWhiteSpace(style)) return MapTileGroundBuilder.StyleCleanMap;
        string trimmed = style.Trim();
        if (string.Equals(trimmed, MapTileGroundBuilder.StyleSatellite, StringComparison.OrdinalIgnoreCase))
            return MapTileGroundBuilder.StyleSatellite;
        if (string.Equals(trimmed, MapTileGroundBuilder.StyleClayOnly, StringComparison.OrdinalIgnoreCase))
            return MapTileGroundBuilder.StyleClayOnly;
        return MapTileGroundBuilder.StyleCleanMap;
    }

    public static bool IsOfflineSampleName(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return false;
        string s = name.Trim();
        return string.Equals(s, "PuneBaner", StringComparison.OrdinalIgnoreCase)
            || string.Equals(s, "BengaluruWhitefield", StringComparison.OrdinalIgnoreCase)
            || string.Equals(s, "sample_pune_baner", StringComparison.OrdinalIgnoreCase)
            || string.Equals(s, "sample_bengaluru_whitefield", StringComparison.OrdinalIgnoreCase);
    }

    static string NormalizeSampleLabel(string sampleName, string fallback)
    {
        if (string.Equals(sampleName?.Trim(), "PuneBaner", StringComparison.OrdinalIgnoreCase)
            || string.Equals(sampleName?.Trim(), "sample_pune_baner", StringComparison.OrdinalIgnoreCase))
            return "PuneBaner";
        if (string.Equals(sampleName?.Trim(), "BengaluruWhitefield", StringComparison.OrdinalIgnoreCase)
            || string.Equals(sampleName?.Trim(), "sample_bengaluru_whitefield", StringComparison.OrdinalIgnoreCase))
            return "BengaluruWhitefield";
        return string.IsNullOrWhiteSpace(fallback) ? "OfflineSample" : fallback;
    }

    static string ShortenPlaceLabel(string displayName, string fallback)
    {
        if (string.IsNullOrWhiteSpace(displayName)) return fallback;
        int comma = displayName.IndexOf(',');
        if (comma > 0 && comma <= 40) return displayName.Substring(0, comma).Trim();
        return displayName.Length > 36 ? displayName.Substring(0, 36).Trim() : displayName.Trim();
    }

    static void ConfigureRenderer(GameObject go, Material mat, ShadowCastingMode shadowMode, bool receiveShadows)
    {
        var r = go.GetComponent<Renderer>();
        if (r == null) return;
        r.sharedMaterial = mat;
        r.shadowCastingMode = shadowMode;
        r.receiveShadows = receiveShadows;
    }

    static void RemoveCollider(GameObject go)
    {
        var col = go.GetComponent<Collider>();
        if (col != null) SafeDestroy(col);
    }

    static void SafeDestroy(UnityEngine.Object obj)
    {
        if (obj == null) return;
        if (Application.isPlaying) Destroy(obj);
        else DestroyImmediate(obj);
    }

    static float NextFloat01(ref uint state)
    {
        state ^= state << 13;
        state ^= state >> 17;
        state ^= state << 5;
        return (state & 0x00FFFFFFu) / 16777216f;
    }

    static Color Hex(byte r, byte g, byte b)
    {
        return new Color(r / 255f, g / 255f, b / 255f, 1f);
    }
}

```

---

## 21. Assets/Editor/Phase4VerifyTools.cs
```csharp
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;
using Debug = UnityEngine.Debug;

public static class Phase4VerifyTools
{
    public const int SummerSolsticeDay = 172; // Jun 21
    public const int WinterSolsticeDay = 355; // Dec 21
    public const double PuneBanerLat = 18.5590;
    public const double PuneBanerLon = 73.7868;
    public const double BengaluruWhitefieldLat = 12.9698;
    public const double BengaluruWhitefieldLon = 77.7500;
    public const long PuneNearEstimatedBuildingId = 401008L;
    public const long PuneSunPathEstimatedBuildingId = 401017L;

    [MenuItem("Tools/Phase 4/Verify 250m Geo Surroundings")]
    public static void Verify250mGeoSurroundings()
    {
        var sb = new StringBuilder();
        sb.AppendLine("=== Phase 4 Verification ===");
        sb.AppendLine(RunGeoMathUnitTests());
        sb.AppendLine(RunPolygonExtruderUnitTests());
        sb.AppendLine(RunDiskCachePathCheck());

        if (!Application.isPlaying)
        {
            sb.AppendLine("Enter Play Mode to run live Phase 4 Offline Sample, Click-to-Edit, North Alignment, High-Floor Walkthrough, and Save/Load checks.");
            Debug.Log(sb.ToString());
            return;
        }

        sb.AppendLine(RunAllPlayModeChecks());
        Debug.Log(sb.ToString());
    }

    public static string RunAllPlayModeChecks()
    {
        var sb = new StringBuilder();
        sb.AppendLine(RunGeoMathUnitTests());
        sb.AppendLine(RunPolygonExtruderUnitTests());
        sb.AppendLine(RunOfflineSampleCheck());
        sb.AppendLine(RunClickToEditOverrideCheck());
        sb.AppendLine(RunNorthAlignmentCheck());
        sb.AppendLine(RunHighFloorWalkthroughGeoCheck());
        sb.AppendLine(RunSaveLoadAndCompatCheck());
        sb.AppendLine(RunDiskCachePathCheck());
        return sb.ToString();
    }

    public static string RunGeoMathUnitTests()
    {
        var errors = new List<string>();

        // 1. Raw coordinates (comma and space separated)
        if (!GeoMath.TryParseLocationInput("18.5590, 73.7868", out double lat1, out double lon1) ||
            Math.Abs(lat1 - 18.5590) > 1e-4 || Math.Abs(lon1 - 73.7868) > 1e-4)
            errors.Add($"Raw comma coords parse failed: got ({lat1}, {lon1}).");

        if (!GeoMath.TryParseLocationInput("12.9698 77.7500", out double lat1b, out double lon1b) ||
            Math.Abs(lat1b - 12.9698) > 1e-4 || Math.Abs(lon1b - 77.7500) > 1e-4)
            errors.Add($"Raw space coords parse failed: got ({lat1b}, {lon1b}).");

        // 2. Google Maps @lat,lon URL
        if (!GeoMath.TryParseLocationInput("https://www.google.com/maps/@18.559,73.786,17z", out double lat2, out double lon2) ||
            Math.Abs(lat2 - 18.559) > 1e-4 || Math.Abs(lon2 - 73.786) > 1e-4)
            errors.Add($"@lat,lon URL parse failed: got ({lat2}, {lon2}).");

        // 3. ?q=lat,lon URL
        if (!GeoMath.TryParseLocationInput("https://maps.google.com/?q=12.9698,77.7500", out double lat3, out double lon3) ||
            Math.Abs(lat3 - 12.9698) > 1e-4 || Math.Abs(lon3 - 77.7500) > 1e-4)
            errors.Add($"?q=lat,lon URL parse failed: got ({lat3}, {lon3}).");

        // 4. !3d<lat>!4d<lon> URL
        string bangUrl = "https://www.google.com/maps/place/Baner/@18.5600,73.7900,17z/data=!3m1!4b1!4m6!3m5!1s0x0!8m2!3d18.5590!4d73.7868";
        if (!GeoMath.TryParseLocationInput(bangUrl, out double lat4, out double lon4) ||
            Math.Abs(lat4 - 18.5590) > 1e-4 || Math.Abs(lon4 - 73.7868) > 1e-4)
            errors.Add($"!3d!4d URL parse failed: got ({lat4}, {lon4}).");

        // 5. Out-of-range rejection
        if (GeoMath.TryParseLocationInput("95.0, 73.7868", out _, out _))
            errors.Add("Out-of-range lat=95 should fail TryParseLocationInput.");

        // 6. Round-trip LatLonToLocalXZ <-> LocalXZToLatLon at 250m (< 0.5m error)
        Vector2[] testOffsets =
        {
            new Vector2(250f, 0f),
            new Vector2(0f, 250f),
            new Vector2(176.78f, 176.78f),
            new Vector2(-176.78f, -176.78f)
        };
        float maxErr = 0f;
        for (int i = 0; i < testOffsets.Length; i++)
        {
            Vector2 orig = testOffsets[i];
            var (rtLat, rtLon) = GeoMath.LocalXZToLatLon(orig, PuneBanerLat, PuneBanerLon);
            Vector2 back = GeoMath.LatLonToLocalXZ(rtLat, rtLon, PuneBanerLat, PuneBanerLon);
            float distErr = Vector2.Distance(orig, back);
            if (distErr > maxErr) maxErr = distErr;
            if (distErr >= 0.5f)
                errors.Add($"Round-trip error at {orig} = {distErr:F4}m (>= 0.5m).");
        }

        // 7. Timezone helper sanity
        float tzPune = GeoMath.EstimateTimezoneOffsetHours(PuneBanerLat, PuneBanerLon);
        if (Mathf.Abs(tzPune - 5.5f) > 0.01f)
            errors.Add($"Expected India TZ 5.5f, got {tzPune:F2}f.");

        if (errors.Count > 0)
            return "FAIL [GeoMath]: " + string.Join("; ", errors);

        return $"PASS [GeoMath]: Parsed raw/@lat,lon/?q=/!3d!4d URLs, rejected invalid lat, 250m round-trip maxErr={maxErr:F5}m (<0.5m), India TZ={tzPune:F1}h.";
    }

    public static string RunPolygonExtruderUnitTests()
    {
        var errors = new List<string>();

        // Concave L-shaped polygon (6 vertices)
        var lShape = new List<Vector2>
        {
            new Vector2(0f, 0f),
            new Vector2(20f, 0f),
            new Vector2(20f, 8f),
            new Vector2(8f, 8f),
            new Vector2(8f, 20f),
            new Vector2(0f, 20f)
        };

        var cleaned = PolygonExtruder.CleanPolygon(lShape);
        if (cleaned.Count != 6)
            errors.Add($"CleanPolygon on L-shape expected 6 pts, got {cleaned.Count}.");

        int[] tris = PolygonExtruder.Triangulate(cleaned);
        int expectedTriCount = cleaned.Count - 2; // 4
        if (tris == null || tris.Length != expectedTriCount * 3)
            errors.Add($"Triangulate expected {expectedTriCount * 3} indices ({expectedTriCount} tris), got {(tris == null ? 0 : tris.Length)}.");

        Mesh prism = PolygonExtruder.BuildExtrudedPrism(cleaned, 30f, 0f);
        try
        {
            if (prism == null || prism.vertexCount == 0 || prism.triangles.Length == 0)
            {
                errors.Add("BuildExtrudedPrism returned empty mesh.");
            }
            else
            {
                var verts = prism.vertices;
                var norms = prism.normals;
                var uvs = prism.uv;

                int roofVertCount = 0;
                for (int i = 0; i < verts.Length; i++)
                {
                    Vector3 v = verts[i];
                    if (float.IsNaN(v.x) || float.IsNaN(v.y) || float.IsNaN(v.z))
                    {
                        errors.Add($"NaN vertex at index {i}.");
                        break;
                    }
                    if (i < norms.Length)
                    {
                        Vector3 n = norms[i];
                        if (float.IsNaN(n.x) || float.IsNaN(n.y) || float.IsNaN(n.z))
                        {
                            errors.Add($"NaN normal at index {i}.");
                            break;
                        }
                        if (Mathf.Abs(v.y - 30f) < 0.01f && n.y > 0.99f)
                            roofVertCount++;
                    }
                    if (i < uvs.Length)
                    {
                        Vector2 uv = uvs[i];
                        if (float.IsNaN(uv.x) || float.IsNaN(uv.y))
                        {
                            errors.Add($"NaN UV at index {i}.");
                            break;
                        }
                    }
                }

                if (roofVertCount < cleaned.Count)
                    errors.Add($"Expected at least {cleaned.Count} upward roof normals at y=30, got {roofVertCount}.");
            }
        }
        finally
        {
            if (prism != null) UnityEngine.Object.DestroyImmediate(prism);
        }

        if (errors.Count > 0)
            return "FAIL [PolygonExtruder]: " + string.Join("; ", errors);

        return $"PASS [PolygonExtruder]: Concave L-shape (N=6) -> {expectedTriCount} tris ({tris.Length} indices), BuildExtrudedPrism 0 NaNs, upward roof normals verified.";
    }

    public static string RunOfflineSampleCheck()
    {
        if (!TryGetRuntime(out var app, out var sun, out var tower, out var society, out var geo, out _, out string err))
            return "FAIL [OfflineSample]: " + err;

        var errors = new List<string>();
        string initialJson = app.CaptureProject();
        string origStyle = geo.CurrentMapStyle;

        try
        {
            if (app.IsWalkthroughActive) app.ExitWalkthrough();
            if (app.IsTowerOverviewActive) app.ExitTowerOverview();

            geo.SetMapGroundStyle(MapTileGroundBuilder.StyleClayOnly);
            sun.ToggleAnimation(false);
            sun.SetDayOfYear(SummerSolsticeDay);
            sun.SetNorthOffset(0f);

            tower.SetTowerConfig(35, 1, 3.0f); // Floor 2/35 so real OSM towers cast shadows on unit
            society.SyncGroundElevation(tower.GroundElevationY);

            // 1. PuneBaner
            geo.LoadOfflineSample("PuneBaner");
            Physics.SyncTransforms();

            if (!geo.IsGeoActive || geo.LastSummary == null)
            {
                errors.Add("PuneBaner failed to activate GeoContextController.");
            }
            else
            {
                var s = geo.LastSummary;
                if (s.buildingCount <= 10)
                    errors.Add($"PuneBaner expected > 10 buildings, got {s.buildingCount}.");
                if (s.parkCount < 1)
                    errors.Add($"PuneBaner expected >= 1 park, got {s.parkCount}.");
                if (s.clippedCount < 1)
                    errors.Add($"PuneBaner expected >= 1 clipped origin-plot building, got {s.clippedCount}.");

                if (geo.GeoContextRoot == null || society.GroundAnchor == null || geo.GeoContextRoot.parent != society.GroundAnchor)
                    errors.Add("GeoContextRoot is not parented directly under SocietyLayoutController.GroundAnchor.");

                // Verify zero built OSM buildings overlap active unit rect + clearance
                Rect plotRect = ComputeActivePlotRect(app, geo.PlotClearanceMeters);
                var handles = geo.GeoContextRoot != null
                    ? geo.GeoContextRoot.GetComponentsInChildren<OsmBuildingHandle>(false)
                    : Array.Empty<OsmBuildingHandle>();
                for (int i = 0; i < handles.Length; i++)
                {
                    if (handles[i].footprintXZ != null && GeoMath.PolygonOverlapsRect(handles[i].footprintXZ, plotRect))
                    {
                        errors.Add($"OSM building #{handles[i].osmId} ({handles[i].displayName}) overlaps origin plot rect {plotRect}.");
                        break;
                    }
                }

                // Verify SunlightController calibrated to Pune Baner
                var sunStatePune = sun.ExportState();
                if (Mathf.Abs(sunStatePune.latitude - (float)PuneBanerLat) > 0.02f ||
                    Mathf.Abs(sunStatePune.longitude - (float)PuneBanerLon) > 0.02f)
                    errors.Add($"SunlightController not calibrated to PuneBaner: got ({sunStatePune.latitude:F4}, {sunStatePune.longitude:F4}).");

                // Verify SunlightAuditUtility detects real OSM building shadow obstruction
                var audit = SunlightAuditUtility.EvaluateActiveFloorSunlight(
                    sun, app.GetActivePlan(), app.GetRoomWidth(), app.GetRoomDepth(),
                    tower.ActiveFloorIndex, tower.TotalFloors, 30f);

                if (audit == null || string.IsNullOrEmpty(audit.primaryBlockerName) ||
                    string.Equals(audit.primaryBlockerName, "None", StringComparison.OrdinalIgnoreCase))
                {
                    errors.Add($"SunlightAuditUtility detected no OSM obstruction in PuneBaner (hours={audit?.totalDirectSunHours:F1}, blocker='{audit?.primaryBlockerName}').");
                }

                // 2. BengaluruWhitefield
                geo.LoadOfflineSample("BengaluruWhitefield");
                Physics.SyncTransforms();
                var sb2 = geo.LastSummary;
                if (sb2 == null || sb2.buildingCount <= 10 || sb2.parkCount < 1 || sb2.clippedCount < 1)
                    errors.Add($"BengaluruWhitefield summary check failed (b={sb2?.buildingCount}, p={sb2?.parkCount}, clip={sb2?.clippedCount}).");

                var sunStateBlr = sun.ExportState();
                if (Mathf.Abs(sunStateBlr.latitude - (float)BengaluruWhitefieldLat) > 0.02f)
                    errors.Add($"SunlightController not calibrated to BengaluruWhitefield: got lat={sunStateBlr.latitude:F4}.");

                if (errors.Count == 0)
                {
                    return $"PASS [OfflineSample]: PuneBaner ({s.buildingCount} bldgs, {s.parkCount} parks, {s.clippedCount} clipped, sun=18.56N, audit='{audit.summaryText}'); BengaluruWhitefield ({sb2.buildingCount} bldgs, {sb2.parkCount} parks, {sb2.clippedCount} clipped, sun=12.97N).";
                }
            }
        }
        finally
        {
            geo.SetMapGroundStyle(origStyle);
            var initial = app.ParseProject(initialJson, false);
            if (initial != null) app.RestoreProject(initial);
        }

        return "FAIL [OfflineSample]: " + string.Join("; ", errors);
    }

    public static string RunClickToEditOverrideCheck()
    {
        if (!TryGetRuntime(out var app, out var sun, out var tower, out var society, out var geo, out _, out string err))
            return "FAIL [ClickToEdit]: " + err;

        var errors = new List<string>();
        string initialJson = app.CaptureProject();
        string origStyle = geo.CurrentMapStyle;

        try
        {
            if (app.IsWalkthroughActive) app.ExitWalkthrough();
            if (app.IsTowerOverviewActive) app.ExitTowerOverview();

            geo.SetMapGroundStyle(MapTileGroundBuilder.StyleClayOnly);
            sun.ToggleAnimation(false);
            sun.SetDayOfYear(WinterSolsticeDay);
            sun.SetNorthOffset(0f);

            tower.SetTowerConfig(35, 5, 3.0f); // Floor 6/35
            society.SyncGroundElevation(tower.GroundElevationY);

            geo.ClearGeoContext();
            geo.LoadOfflineSample("PuneBaner");
            Physics.SyncTransforms();

            if (!geo.TryGetBuildingHandle(PuneSunPathEstimatedBuildingId, out OsmBuildingHandle target))
            {
                // Fallback: pick first estimated building
                var all = geo.GeoContextRoot.GetComponentsInChildren<OsmBuildingHandle>(false);
                for (int i = 0; i < all.Length; i++)
                {
                    if (all[i].isHeightEstimated) { target = all[i]; break; }
                }
            }

            if (target == null)
                return "FAIL [ClickToEdit]: Could not find estimated OSM building in PuneBaner.";

            long targetId = target.osmId;
            int origFloors = target.floors;
            float beforeHeight = target.meshFilter != null && target.meshFilter.sharedMesh != null
                ? target.meshFilter.sharedMesh.bounds.size.y
                : 0f;

            var auditBefore = SunlightAuditUtility.EvaluateActiveFloorSunlight(
                sun, app.GetActivePlan(), app.GetRoomWidth(), app.GetRoomDepth(),
                tower.ActiveFloorIndex, tower.TotalFloors, 30f);

            // Raise to 30F
            geo.SetBuildingFloorsOverride(targetId, 30);
            Physics.SyncTransforms();

            float afterHeight = target.meshFilter != null && target.meshFilter.sharedMesh != null
                ? target.meshFilter.sharedMesh.bounds.size.y
                : 0f;

            if (target.floors != 30)
                errors.Add($"Expected handle.floors=30, got {target.floors}.");
            if (!target.isOverridden)
                errors.Add("Expected handle.isOverridden=true after SetBuildingFloorsOverride.");
            float expectedHeight = 30 * OsmDataClient.DefaultFloorHeightMeters;
            if (Mathf.Abs(afterHeight - expectedHeight) > 0.5f)
                errors.Add($"Expected mesh height ~{expectedHeight:F1}m, got {afterHeight:F1}m (before={beforeHeight:F1}m).");

            var auditAfter = SunlightAuditUtility.EvaluateActiveFloorSunlight(
                sun, app.GetActivePlan(), app.GetRoomWidth(), app.GetRoomDepth(),
                tower.ActiveFloorIndex, tower.TotalFloors, 30f);

            if (auditAfter.totalDirectSunHours >= auditBefore.totalDirectSunHours &&
                string.Equals(auditAfter.primaryBlockerName, auditBefore.primaryBlockerName, StringComparison.Ordinal))
            {
                errors.Add($"Expected raising OSM #{targetId} to 30F to change sunlight audit (before={auditBefore.totalDirectSunHours:F1}h/{auditBefore.primaryBlockerName}, after={auditAfter.totalDirectSunHours:F1}h/{auditAfter.primaryBlockerName}).");
            }

            // Test hide & unhide
            geo.SetBuildingHidden(targetId, true);
            Physics.SyncTransforms();
            if (target.gameObject.activeSelf)
                errors.Add("SetBuildingHidden(true) did not deactivate building GameObject.");

            geo.SetBuildingHidden(targetId, false);
            Physics.SyncTransforms();
            if (!target.gameObject.activeSelf)
                errors.Add("SetBuildingHidden(false) did not reactivate building GameObject.");

            if (errors.Count > 0)
                return "FAIL [ClickToEdit]: " + string.Join("; ", errors);

            return $"PASS [ClickToEdit]: OSM #{targetId} raised {origFloors}F ({beforeHeight:F1}m) -> 30F ({afterHeight:F1}m), audit {auditBefore.totalDirectSunHours:F1}h ({auditBefore.primaryBlockerName}) -> {auditAfter.totalDirectSunHours:F1}h ({auditAfter.primaryBlockerName}), hide/unhide verified.";
        }
        finally
        {
            geo.SetMapGroundStyle(origStyle);
            var initial = app.ParseProject(initialJson, false);
            if (initial != null) app.RestoreProject(initial);
        }
    }

    public static string RunNorthAlignmentCheck()
    {
        if (!TryGetRuntime(out var app, out var sun, out var tower, out var society, out var geo, out _, out string err))
            return "FAIL [NorthAlignment]: " + err;

        var errors = new List<string>();
        string initialJson = app.CaptureProject();
        string origStyle = geo.CurrentMapStyle;

        try
        {
            geo.SetMapGroundStyle(MapTileGroundBuilder.StyleClayOnly);
            geo.LoadOfflineSample("PuneBaner");

            sun.SetNorthOffset(45f);
            Quaternion expected = Quaternion.Euler(0f, -45f, 0f);
            float angleErr = geo.GeoContextRoot != null
                ? Quaternion.Angle(geo.GeoContextRoot.localRotation, expected)
                : 999f;

            if (angleErr > 0.25f)
                errors.Add($"GeoContextRoot.localRotation expected -45deg Y, got {geo.GeoContextRoot?.localRotation.eulerAngles} (err={angleErr:F2}deg).");

            float floorY = FindActiveFloorY();
            if (!float.IsNaN(floorY) && Mathf.Abs(floorY) > 0.05f)
                errors.Add($"Active floor drifted from Y=0 during North rotation: Y={floorY:F3}.");

            if (errors.Count > 0)
                return "FAIL [NorthAlignment]: " + string.Join("; ", errors);

            return $"PASS [NorthAlignment]: NorthOffset=45deg -> GeoContextRoot.localRotation={geo.GeoContextRoot.localRotation.eulerAngles.y:F1}deg (err={angleErr:F3}deg), active unit pinned at Y=0.";
        }
        finally
        {
            geo.SetMapGroundStyle(origStyle);
            var initial = app.ParseProject(initialJson, false);
            if (initial != null) app.RestoreProject(initial);
        }
    }

    public static string RunHighFloorWalkthroughGeoCheck()
    {
        if (!TryGetRuntime(out var app, out _, out var tower, out var society, out var geo, out var wt, out string err))
            return "FAIL [HighFloorWalkthroughGeo]: " + err;

        var errors = new List<string>();
        string initialJson = app.CaptureProject();
        string origStyle = geo.CurrentMapStyle;

        try
        {
            if (app.IsWalkthroughActive) app.ExitWalkthrough();
            if (app.IsTowerOverviewActive) app.ExitTowerOverview();

            geo.SetMapGroundStyle(MapTileGroundBuilder.StyleClayOnly);
            geo.LoadOfflineSample("PuneBaner");

            tower.SetTowerConfig(35, 17, 3.0f); // Floor 18 of 35
            society.SyncGroundElevation(tower.GroundElevationY);

            float expectedGroundY = -17 * 3.0f - 0.2f; // -51.2m
            if (Mathf.Abs(tower.GroundElevationY - expectedGroundY) > 0.05f)
                errors.Add($"Expected GroundElevationY ~ {expectedGroundY:F1}m, got {tower.GroundElevationY:F2}m.");

            if (society.GroundAnchor == null || Mathf.Abs(society.GroundAnchor.localPosition.y - expectedGroundY) > 0.05f)
                errors.Add($"GroundAnchor.localPosition.y expected ~{expectedGroundY:F1}m, got {society.GroundAnchor?.localPosition.y:F2}m.");

            app.EnterWalkthrough();
            if (app.CurrentCameraMode != InteriorPrototype.CameraMode.Walkthrough || !wt.IsActive)
                errors.Add("Failed to enter Walkthrough mode.");

            if (geo.GeoContextRoot == null || geo.GeoContextRoot.parent != society.GroundAnchor)
                errors.Add("GeoContextRoot not parented under GroundAnchor during Walkthrough.");
            else if (Mathf.Abs(geo.GeoContextRoot.position.y - expectedGroundY) > 0.1f)
                errors.Add($"GeoContextRoot world Y expected ~{expectedGroundY:F1}m, got {geo.GeoContextRoot.position.y:F2}m.");

            int activeBuildings = geo.GeoContextRoot != null
                ? geo.GeoContextRoot.GetComponentsInChildren<OsmBuildingHandle>(false).Length
                : 0;
            if (activeBuildings <= 10 || (geo.LastSummary != null && activeBuildings != geo.LastSummary.buildingCount))
                errors.Add($"Expected exact {geo.LastSummary?.buildingCount} active OSM buildings below Floor 18, got {activeBuildings}.");

            app.ExitWalkthrough();
            if (app.CurrentCameraMode != InteriorPrototype.CameraMode.Orbit)
                errors.Add($"Failed to exit Walkthrough cleanly (mode={app.CurrentCameraMode}).");

            if (errors.Count > 0)
                return "FAIL [HighFloorWalkthroughGeo]: " + string.Join("; ", errors);

            return $"PASS [HighFloorWalkthroughGeo]: Floor 18/35 Walkthrough active, GroundAnchor={society.GroundAnchor.localPosition.y:F1}m, GeoContextRoot worldY={geo.GeoContextRoot.position.y:F1}m, {activeBuildings} OSM buildings & {geo.LastSummary?.parkCount} parks below, exited cleanly.";
        }
        finally
        {
            if (app.IsWalkthroughActive) app.ExitWalkthrough();
            geo.SetMapGroundStyle(origStyle);
            var initial = app.ParseProject(initialJson, false);
            if (initial != null) app.RestoreProject(initial);
        }
    }

    public static string RunSaveLoadAndCompatCheck()
    {
        if (!TryGetRuntime(out var app, out var sun, out _, out _, out var geo, out _, out string err))
            return "FAIL [SaveLoadCompat]: " + err;

        var errors = new List<string>();
        string initialJson = app.CaptureProject();
        string origStyle = geo.CurrentMapStyle;

        try
        {
            if (app.IsWalkthroughActive) app.ExitWalkthrough();
            if (app.IsTowerOverviewActive) app.ExitTowerOverview();

            // 1. Save v4 JSON with PuneBaner + custom floor override + ClayOnly style
            geo.SetMapGroundStyle(MapTileGroundBuilder.StyleClayOnly);
            geo.LoadOfflineSample("PuneBaner");
            geo.SetBuildingFloorsOverride(PuneNearEstimatedBuildingId, 28);

            string v4Json = app.CaptureProject();
            var parsed = app.ParseProject(v4Json, false);
            if (parsed == null || parsed.version != 4 || parsed.environment == null)
            {
                errors.Add("Captured Phase 4 v4 JSON invalid.");
            }
            else
            {
                // Mutate away
                geo.ClearGeoContext();
                geo.SetMapGroundStyle(MapTileGroundBuilder.StyleCleanMap);
                sun.SetCityPreset("Mumbai");

                // Reload
                app.RestoreProject(parsed);

                if (!geo.IsGeoActive)
                    errors.Add("RestoreProject did not reactivate GeoContextController.");
                if (Math.Abs(geo.CurrentLat - PuneBanerLat) > 0.01 || Math.Abs(geo.CurrentLon - PuneBanerLon) > 0.01)
                    errors.Add($"RestoreProject coords mismatch: ({geo.CurrentLat:F4}, {geo.CurrentLon:F4}).");
                if (!string.Equals(geo.CurrentMapStyle, MapTileGroundBuilder.StyleClayOnly, StringComparison.Ordinal))
                    errors.Add($"RestoreProject geoMapStyle expected ClayOnly, got '{geo.CurrentMapStyle}'.");
                if (!geo.TryGetBuildingHandle(PuneNearEstimatedBuildingId, out var h) || h.floors != 28 || !h.isOverridden)
                    errors.Add($"RestoreProject did not restore OSM #{PuneNearEstimatedBuildingId} override to 28F.");
                var restoredSun = sun.ExportState();
                if (Mathf.Abs(restoredSun.latitude - (float)PuneBanerLat) > 0.02f)
                    errors.Add($"RestoreProject did not restore SunlightController lat to PuneBaner (got {restoredSun.latitude:F4}).");
            }

            // 2. Phase 1-3 v4 JSON without osmOverrides / geoMapStyle / geoLocationLabel
            string legacyV4Json = "{\"version\":4,\"items\":[],\"surfaces\":[],\"environment\":{\"latitude\":18.5204,\"longitude\":73.8567,\"timezoneOffsetHours\":5.5,\"dayOfYear\":172,\"timeOfDayHours\":9.5,\"northOffsetDegrees\":0,\"cityPreset\":\"Pune\",\"totalFloors\":10,\"activeFloorIndex\":2,\"floorToFloorHeight\":3.0,\"societyPreset\":\"ClearPlot\"}}";
            var parsedLegacy = app.ParseProject(legacyV4Json, false);
            if (parsedLegacy == null)
            {
                errors.Add("Legacy Phase 1-3 v4 JSON failed to parse.");
            }
            else
            {
                app.RestoreProject(parsedLegacy);
                if (geo.IsGeoActive)
                    errors.Add("Legacy Phase 1-3 v4 JSON should leave GeoContextController inactive.");
            }

            if (errors.Count > 0)
                return "FAIL [SaveLoadCompat]: " + string.Join("; ", errors);

            return $"PASS [SaveLoadCompat]: v4 Geo location + osmOverrides (#{PuneNearEstimatedBuildingId}=28F) + geoMapStyle + sun calibration round-tripped; legacy Phase 1-3 v4 JSON loaded cleanly.";
        }
        finally
        {
            geo.SetMapGroundStyle(origStyle);
            var initial = app.ParseProject(initialJson, false);
            if (initial != null) app.RestoreProject(initial);
        }
    }

    public static string RunDiskCachePathCheck()
    {
        var errors = new List<string>();
        string cachePath = OsmDataClient.GetCacheFilePath(PuneBanerLat, PuneBanerLon, 250f);

        if (string.IsNullOrEmpty(cachePath) || cachePath.IndexOf("GeoCache", StringComparison.OrdinalIgnoreCase) < 0)
            errors.Add($"Cache path does not contain 'GeoCache': '{cachePath}'.");

        string dir = Path.GetDirectoryName(cachePath);
        string probeFile = Path.Combine(dir ?? Application.persistentDataPath, "_phase4_probe.tmp");
        try
        {
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                Directory.CreateDirectory(dir);
            File.WriteAllText(probeFile, "ok");
            string readBack = File.ReadAllText(probeFile);
            if (readBack != "ok")
                errors.Add("Disk cache write/read mismatch.");
        }
        catch (Exception ex)
        {
            errors.Add("Disk cache write probe failed: " + ex.Message);
        }
        finally
        {
            try { if (File.Exists(probeFile)) File.Delete(probeFile); } catch { }
        }

        if (errors.Count > 0)
            return "FAIL [DiskCache]: " + string.Join("; ", errors);

        return $"PASS [DiskCache]: Cache path valid & writable ({cachePath}).";
    }

    public static string PrepareScreenshotState(string stateName)
    {
        if (!TryGetRuntime(out var app, out var sun, out var tower, out var society, out var geo, out var wt, out string err))
            return "FAIL [Screenshot]: " + err;

        sun.ToggleAnimation(false);
        sun.SetDayOfYear(SummerSolsticeDay);
        sun.SetNorthOffset(0f);

        switch (stateName)
        {
            case "TowerOverview_PuneBaner_35F":
                if (app.IsWalkthroughActive) app.ExitWalkthrough();
                if (app.IsTowerOverviewActive) app.ExitTowerOverview();
                app.GeneratePlan(Phase2VerifyTools.BuildTraced09mDoorBalconyPlan());
                geo.SetMapGroundStyle(MapTileGroundBuilder.StyleClayOnly);
                geo.LoadOfflineSample("PuneBaner");
                tower.SetTowerConfig(35, 17, 3.0f); // Floor 18/35
                society.SyncGroundElevation(tower.GroundElevationY);
                sun.SetTimeOfDay(9.0f);
                geo.SetSelectedBuilding(null);
                app.EnterTowerOverview();
                break;

            case "TowerOverview_PuneBaner_ClickEdit30F":
                if (app.IsWalkthroughActive) app.ExitWalkthrough();
                if (app.IsTowerOverviewActive) app.ExitTowerOverview();
                app.GeneratePlan(Phase2VerifyTools.BuildTraced09mDoorBalconyPlan());
                geo.SetMapGroundStyle(MapTileGroundBuilder.StyleClayOnly);
                geo.LoadOfflineSample("PuneBaner");
                tower.SetTowerConfig(35, 17, 3.0f); // Floor 18/35
                society.SyncGroundElevation(tower.GroundElevationY);
                sun.SetTimeOfDay(9.0f);
                geo.SetBuildingFloorsOverride(PuneNearEstimatedBuildingId, 30);
                if (geo.TryGetBuildingHandle(PuneNearEstimatedBuildingId, out var handle))
                {
                    geo.SetSelectedBuilding(handle);
                }
                app.EnterTowerOverview();
                break;

            case "Walkthrough_PuneBaner_Floor18_35":
                if (app.IsWalkthroughActive) app.ExitWalkthrough();
                if (app.IsTowerOverviewActive) app.ExitTowerOverview();
                app.GeneratePlan(Phase2VerifyTools.BuildTraced09mDoorBalconyPlan());
                geo.ClearGeoContext();
                geo.SetMapGroundStyle(MapTileGroundBuilder.StyleClayOnly);
                geo.LoadOfflineSample("PuneBaner");
                tower.SetTowerConfig(35, 17, 3.0f); // Floor 18/35 -> GroundAnchor ~ -51.2m
                society.SyncGroundElevation(tower.GroundElevationY);
                sun.SetTimeOfDay(9.5f);
                geo.SetSelectedBuilding(null);
                app.EnterWalkthrough();
                wt.TeleportTo(new Vector3(-1.0f, 0.02f, 3.85f), -30f, 24f);
                break;

            case "TowerOverview_BengaluruWhitefield_35F":
                if (app.IsWalkthroughActive) app.ExitWalkthrough();
                if (app.IsTowerOverviewActive) app.ExitTowerOverview();
                app.GeneratePlan(Phase2VerifyTools.BuildTraced09mDoorBalconyPlan());
                geo.SetMapGroundStyle(MapTileGroundBuilder.StyleClayOnly);
                geo.LoadOfflineSample("BengaluruWhitefield");
                tower.SetTowerConfig(35, 17, 3.0f); // Floor 18/35
                society.SyncGroundElevation(tower.GroundElevationY);
                sun.SetTimeOfDay(9.0f);
                geo.SetSelectedBuilding(null);
                app.EnterTowerOverview();
                break;

            default:
                return "FAIL [Screenshot]: Unknown state " + stateName;
        }

        Physics.SyncTransforms();
        var audit = SunlightAuditUtility.EvaluateActiveFloorSunlight(
            sun, app.GetActivePlan(), app.GetRoomWidth(), app.GetRoomDepth(),
            tower.ActiveFloorIndex, tower.TotalFloors, 30f);

        return $"STATE [{stateName}]: mode={app.CurrentCameraMode}, label='{geo.CurrentLabel}', bldgs={geo.LastSummary?.buildingCount}, parks={geo.LastSummary?.parkCount}, floor={tower.ActiveFloorIndex + 1}/{tower.TotalFloors}, groundY={tower.GroundElevationY:F1}m, audit='{audit.summaryText}'";
    }

    static Rect ComputeActivePlotRect(InteriorPrototype app, float clearance)
    {
        float halfW = app.GetRoomWidth() * 0.5f;
        float halfD = app.GetRoomDepth() * 0.5f;
        float minX = -halfW;
        float maxX = halfW;
        float minZ = -halfD;
        float maxZ = halfD;

        var plan = app.GetActivePlan();
        if (plan != null && plan.floorAreas != null && plan.floorAreas.Count > 0)
        {
            minX = float.MaxValue;
            maxX = float.MinValue;
            minZ = float.MaxValue;
            maxZ = float.MinValue;
            for (int i = 0; i < plan.floorAreas.Count; i++)
            {
                var fa = plan.floorAreas[i];
                if (fa == null) continue;
                if (fa.rect.xMin < minX) minX = fa.rect.xMin;
                if (fa.rect.xMax > maxX) maxX = fa.rect.xMax;
                if (fa.rect.yMin < minZ) minZ = fa.rect.yMin;
                if (fa.rect.yMax > maxZ) maxZ = fa.rect.yMax;
            }
        }

        return Rect.MinMaxRect(minX - clearance, minZ - clearance, maxX + clearance, maxZ + clearance);
    }

    static bool TryGetRuntime(
        out InteriorPrototype app,
        out SunlightController sun,
        out TowerStacker tower,
        out SocietyLayoutController society,
        out GeoContextController geo,
        out WalkthroughController wt,
        out string error)
    {
        app = UnityEngine.Object.FindAnyObjectByType<InteriorPrototype>();
        sun = UnityEngine.Object.FindAnyObjectByType<SunlightController>();
        tower = app != null ? app.GetTowerStacker() : UnityEngine.Object.FindAnyObjectByType<TowerStacker>();
        society = app != null ? app.GetSocietyController() : UnityEngine.Object.FindAnyObjectByType<SocietyLayoutController>();
        geo = app != null ? app.GetGeoContextController() : UnityEngine.Object.FindAnyObjectByType<GeoContextController>();
        wt = UnityEngine.Object.FindAnyObjectByType<WalkthroughController>();

        if (app == null) { error = "InteriorPrototype not found in scene."; return false; }
        if (sun == null) { error = "SunlightController not found in scene."; return false; }
        if (tower == null) { error = "TowerStacker not found in scene."; return false; }
        if (society == null) { error = "SocietyLayoutController not found in scene."; return false; }
        if (geo == null) { error = "GeoContextController not found in scene."; return false; }
        if (wt == null) { error = "WalkthroughController not found in scene."; return false; }
        error = null;
        return true;
    }

    static float FindActiveFloorY()
    {
        foreach (var sc in UnityEngine.Object.FindObjectsByType<InteriorPrototype.SurfaceClassifier>())
        {
            if (sc != null && sc.gameObject.activeInHierarchy && sc.category == InteriorPrototype.SurfaceCategory.Floor)
            {
                var col = sc.GetComponent<Collider>();
                if (col != null) return col.bounds.max.y;
                return sc.elevation;
            }
        }
        return float.NaN;
    }
}

```

---

