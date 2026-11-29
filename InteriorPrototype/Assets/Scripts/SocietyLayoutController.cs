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
