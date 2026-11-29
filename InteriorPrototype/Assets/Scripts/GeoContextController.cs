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
