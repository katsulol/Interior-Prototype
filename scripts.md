# Complete Project Scripts Archive
Last updated: 2026-11-29 17:03:54

## Table of Contents
1. [Assets/Scripts/InteriorPrototype.cs](#1-assetsscriptsinteriorprototypecs)
2. [Assets/Scripts/InteriorPrototype.Project.cs](#2-assetsscriptsinteriorprototypeprojectcs)
3. [Assets/Scripts/SolarMath.cs](#3-assetsscriptssolarmathcs)
4. [Assets/Scripts/SunlightController.cs](#4-assetsscriptssunlightcontrollercs)
5. [Assets/Scripts/EditorUIManager.cs](#5-assetsscriptseditoruimanagercs)
6. [Assets/Scripts/FloorPlanEditor.cs](#6-assetsscriptsfloorplaneditorcs)
7. [Assets/Editor/SetupPrototypeScene.cs](#7-assetseditorsetupprototypescenecs)
8. [Assets/Editor/Phase1VerifyTools.cs](#8-assetseditorphase1verifytoolscs)

---

## 1. Assets/Scripts/InteriorPrototype.cs
```csharp
using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.EventSystems;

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
    readonly Color[] palette = { new Color(.88f,.85f,.77f), new Color(.28f,.48f,.56f), new Color(.62f,.35f,.29f), new Color(.38f,.52f,.37f), Color.white, new Color(.2f,.22f,.26f) };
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
        cam.farClipPlane = 500;
        RenderSettings.ambientLight = new Color(.4f, .4f, .4f);

        currentFocus = targetFocus;
        currentYaw = targetYaw;
        currentPitch = targetPitch;
        currentDistance = targetDistance;

        var existing = new HashSet<Transform>(); foreach (Transform t in transform) existing.Add(t);
        BuildRoom();
        foreach (Transform t in transform) if (!existing.Contains(t)) building.Add(t.gameObject);
        for (int i = 0; i < wallFaces.Count; i++) wallFaces[i].gameObject.name = "sample-face-" + i;

        // Attach headless real-sunlight controller before initial history snapshot
        if (GetComponent<SunlightController>() == null)
        {
            gameObject.AddComponent<SunlightController>();
        }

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
        if (it.light != null) { it.light.color = it.data.color; it.light.intensity = it.data.intensity; it.light.range = it.data.range; it.light.enabled = it.data.enabled; }
    }

    ItemData Copy(ItemData d) => JsonUtility.FromJson<ItemData>(JsonUtility.ToJson(d));

    void BeginPlace(string kind)
    {
        CancelMove(); paintMode = false;
        moving = Spawn(new ItemData { kind = kind, color = activeColor });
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

    void Update()
    {
        if (cam == null || planEditing) return;
        if (Input.GetKeyDown(KeyCode.Escape)) { CancelMove(); paintMode = false; }

        bool overUI = (EventSystem.current != null && EventSystem.current.IsPointerOverGameObject()) 
            || (!useUGUI && Input.mousePosition.x < Panel + 16);

        // Hold Space to toggle top-down camera view
        if (Input.GetKeyDown(KeyCode.Space))
        {
            topDown = !topDown;
            spaceHoldTopDown = true;
        }
        else if (Input.GetKeyUp(KeyCode.Space) && spaceHoldTopDown)
        {
            topDown = !topDown;
            spaceHoldTopDown = false;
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
                float panScale = Mathf.Clamp(targetDistance * 0.012f, 0.03f, 0.35f);
                var right = cam.transform.right;
                var forward = Vector3.ProjectOnPlane(cam.transform.up, Vector3.up).normalized;
                targetFocus -= (right * Input.GetAxis("Mouse X") + forward * Input.GetAxis("Mouse Y")) * panScale;
            }
            float scroll = Input.mouseScrollDelta.y;
            if (Mathf.Abs(scroll) > 0.01f)
            {
                targetDistance = Mathf.Clamp(targetDistance - scroll * 1.5f, 2f, 40f);
            }

            // WASD Panning & Q/E Rotation
            float panSpeed = Mathf.Clamp(targetDistance * 0.6f, 4f, 20f) * Time.deltaTime;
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
                    if (r.sharedMaterial.color != activeColor)
                    {
                        r.sharedMaterial.color = activeColor;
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
        if (cam == null) return;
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
    public Color[] GetPaletteColors() => palette;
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
    public void SetTopDownView(bool td) => topDown = td;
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
        selected.data.color = activeColor;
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

        // Reserved for Phase 2 (Indoor Lighting)
        public float indoorAmbientMultiplier = 1f;

        // Reserved for Phase 3 (Tower Stacker)
        public int totalFloors = 1;
        public int activeFloorIndex = 0;        // 0-based (0 = Ground / 1st floor)
        public float floorToFloorHeight = 3.0f;

        // Reserved for Phase 4 (250m Map Surroundings)
        public bool surroundingsEnabled = false;
        public float surroundingsRadiusMeters = 250f;
    }

    [Serializable] public class SurfaceState { public string id; public Color color; }
    [Serializable] public class ProjectData
    {
        public int version = 4;
        public FloorPlanEditor.Plan layout;
        public List<ItemData> items = new List<ItemData>();
        public List<SurfaceState> surfaces = new List<SurfaceState>();
        public SiteEnvironmentData environment = new SiteEnvironmentData();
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
        var state = new ProjectData
        {
            layout = HasCustomLayout(activeLayout) ? activeLayout : null,
            environment = sun != null ? sun.ExportState() : new SiteEnvironmentData()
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
        env.indoorAmbientMultiplier = SanitizeFinite(env.indoorAmbientMultiplier, def.indoorAmbientMultiplier, 0f, 4f);
        env.totalFloors = Mathf.Clamp(env.totalFloors, 1, 60);
        env.activeFloorIndex = Mathf.Clamp(env.activeFloorIndex, 0, env.totalFloors - 1);
        env.floorToFloorHeight = SanitizeFinite(env.floorToFloorHeight, def.floorToFloorHeight, 2f, 6f);
        env.surroundingsRadiusMeters = SanitizeFinite(env.surroundingsRadiusMeters, def.surroundingsRadiusMeters, 10f, 2000f);
    }

    public ProjectData ParseProject(string json, bool validateLayout = true)
    {
        var state = JsonUtility.FromJson<ProjectData>(json);
        if (state == null || (state.version != 3 && state.version != 4) || state.items == null || state.surfaces == null) throw new Exception("Unsupported or incomplete project file.");
        if (state.environment == null) state.environment = new SiteEnvironmentData();
        SanitizeEnvironment(state.environment);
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

        // Restore site environment / sunlight without snapping camera
        var sun = GetComponent<SunlightController>();
        if (sun != null && state.environment != null)
        {
            sun.ImportState(state.environment);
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

## 5. Assets/Scripts/EditorUIManager.cs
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

    // Palette swatches
    Image[] paletteSwatches;
    Button paintWallButton;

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

        var pal = app.GetPaletteColors();
        paletteSwatches = new Image[pal.Length];
        for (int i = 0; i < pal.Length; i++)
        {
            var c = pal[i];
            float px = -54 + (i % 3) * 54;
            float py = -54 - (i / 3) * 48;
            var b = CreateButton("Color_" + i, matObj.transform, "", () => { app.SetCurrentActiveColor(c); ShowToast("Active color selected."); }, c);
            var rtb = b.GetComponent<RectTransform>();
            rtb.anchorMin = new Vector2(0.5f, 1); rtb.anchorMax = new Vector2(0.5f, 1);
            rtb.pivot = new Vector2(0.5f, 1);
            rtb.anchoredPosition = new Vector2(px, py);
            rtb.sizeDelta = new Vector2(46, 40);
            paletteSwatches[i] = b.GetComponent<Image>();
        }

        paintWallButton = CreateButton("PaintWallBtn", matObj.transform, "🖌️ Paint Wall Faces", () =>
        {
            app.SetPaintMode(!app.GetPaintMode());
            ShowToast(app.GetPaintMode() ? "Wall painting active: Click any wall face." : "Wall painting stopped.");
        }, ButtonNormal, 14);
        var pwrt = paintWallButton.GetComponent<RectTransform>();
        pwrt.anchorMin = new Vector2(0.5f, 1); pwrt.anchorMax = new Vector2(0.5f, 1);
        pwrt.pivot = new Vector2(0.5f, 1);
        pwrt.anchoredPosition = new Vector2(0, -160); pwrt.sizeDelta = new Vector2(180, 42);

        var impBtn = CreateButton("ImportOldDeco", matObj.transform, "📂 Import Old Deco", () => { app.SendMessage("Load"); ShowToast("Imported legacy decoration file."); }, ButtonNormal, 13);
        var imprt = impBtn.GetComponent<RectTransform>();
        imprt.anchorMin = new Vector2(0.5f, 1); imprt.anchorMax = new Vector2(0.5f, 1);
        imprt.pivot = new Vector2(0.5f, 1);
        imprt.anchoredPosition = new Vector2(0, -212); imprt.sizeDelta = new Vector2(180, 38);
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
        CloseCatalogTray();
        if (previewStageRoot != null) Destroy(previewStageRoot);
    }
    #endregion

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
        if (app == null || app.planEditing || IsInputFieldFocused()) return;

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

    void OnGUI()
    {
        if (!showSunDevHud || app == null || app.planEditing) return;
        var sun = app.GetComponent<SunlightController>();
        if (sun == null) return;

        if (sunHudCollapsed)
        {
            if (GUI.Button(new Rect(Screen.width - 92f, Screen.height - 72f, 80f, 24f), "+ Sun"))
            {
                sunHudCollapsed = false;
            }
            return;
        }

        const float w = 470f;
        const float h = 92f;
        Rect area = new Rect(Screen.width - w - 12f, Screen.height - h - 44f, w, h);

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
}

```

---

## 6. Assets/Scripts/FloorPlanEditor.cs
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

## 7. Assets/Editor/SetupPrototypeScene.cs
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

## 8. Assets/Editor/Phase1VerifyTools.cs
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

