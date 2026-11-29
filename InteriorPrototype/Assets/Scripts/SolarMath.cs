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
