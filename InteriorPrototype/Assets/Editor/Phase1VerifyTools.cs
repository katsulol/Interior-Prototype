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
