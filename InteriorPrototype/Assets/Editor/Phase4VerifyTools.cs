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
