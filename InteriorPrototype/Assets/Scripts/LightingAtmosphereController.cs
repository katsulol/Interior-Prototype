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
