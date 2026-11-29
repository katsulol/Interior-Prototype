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
