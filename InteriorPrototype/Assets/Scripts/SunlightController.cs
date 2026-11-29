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
