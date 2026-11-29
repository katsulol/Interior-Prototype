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
