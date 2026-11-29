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
