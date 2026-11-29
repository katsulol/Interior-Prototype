using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Result of a daily direct-sunlight and obstruction audit for the active floor.
/// </summary>
public class SunlightAuditResult
{
    public float totalDirectSunHours;
    public float unobstructedPossibleHours;
    public string primaryBlockerName = "None";
    public string primaryBlockedRange = "";
    public string summaryText = "";
    public int samplePointCount;
}

/// <summary>
/// Pure static raycast utility that sweeps SolarMath across the day (06:00–18:30)
/// from exterior openings and balconies on the active floor against Layer 2 (Ignore Raycast)
/// shadow-obstruction colliders from TowerStacker and SocietyLayoutController.
/// </summary>
public static class SunlightAuditUtility
{
    /// <summary>
    /// Layer 2 ("Ignore Raycast") holds TowerStacker upper-floor overhang and SocietyLayoutController massing colliders.
    /// </summary>
    public const int ObstructionLayerMask = 1 << 2;

    const float SweepStartHour = 6.0f;
    const float SweepEndHour = 18.5f;
    const float MinSolarElevationDeg = 5.0f;
    const float MinFacadeDot = 0.05f;
    const float RayOriginOffsetMeters = 0.25f;
    const float MaxRayDistanceMeters = 400.0f;

    struct BlockerStats
    {
        public int count;
        public float minHour;
        public float maxHour;
    }

    /// <summary>
    /// Collects exterior sample points and outward facade normals for the active floor.
    /// Falls back to default room front window (+Z) and back door (-Z) when no custom openings/balconies exist.
    /// </summary>
    public static List<(Vector3 pos, Vector3 outwardNormal)> CollectSamplePoints(
        FloorPlanEditor.Plan activePlan,
        float fallbackW = 8f,
        float fallbackD = 6f)
    {
        var points = new List<(Vector3 pos, Vector3 outwardNormal)>();

        if (activePlan != null && activePlan.walls != null && activePlan.walls.Count > 0)
        {
            for (int i = 0; i < activePlan.walls.Count; i++)
            {
                var wall = activePlan.walls[i];
                if (wall == null || wall.openings == null || wall.openings.Count == 0)
                    continue;

                Vector2 delta = wall.b - wall.a;
                float length = delta.magnitude;
                if (length < 0.05f)
                    continue;

                Vector2 wallDir = delta / length;
                Vector2 perp = new Vector2(-wallDir.y, wallDir.x);

                for (int j = 0; j < wall.openings.Count; j++)
                {
                    var o = wall.openings[j];
                    if (o == null) continue;

                    Vector2 mid2D = wall.a + wallDir * o.center;
                    Vector2 outward2D = Vector2.Dot(perp, mid2D) >= 0f ? perp : -perp;

                    Vector3 pos = new Vector3(mid2D.x, o.sill + o.height * 0.5f, mid2D.y);
                    Vector3 outward = new Vector3(outward2D.x, 0f, outward2D.y).normalized;
                    points.Add((pos, outward));
                }
            }

            if (activePlan.balconies != null)
            {
                for (int i = 0; i < activePlan.balconies.Count; i++)
                {
                    var b = activePlan.balconies[i];
                    if (b == null || string.IsNullOrEmpty(b.hostWallId))
                        continue;

                    FloorPlanEditor.Wall host = null;
                    for (int w = 0; w < activePlan.walls.Count; w++)
                    {
                        if (activePlan.walls[w] != null && activePlan.walls[w].id == b.hostWallId)
                        {
                            host = activePlan.walls[w];
                            break;
                        }
                    }

                    if (host == null) continue;

                    Vector2 hostDelta = host.b - host.a;
                    if (hostDelta.sqrMagnitude < 1e-4f) continue;

                    Vector2 wallDir = hostDelta.normalized;
                    float outwardSign = b.outwardSign >= 0 ? 1f : -1f;
                    Vector2 wallNormal = new Vector2(-wallDir.y, wallDir.x) * outwardSign;

                    Vector2 attachPt = host.a + wallDir * b.offsetAlongWall;
                    Vector2 balconyCenter = attachPt + wallDir * (b.width * 0.5f) + wallNormal * (b.depth * 0.5f);

                    Vector3 pos = new Vector3(balconyCenter.x, b.elevation + 1.0f, balconyCenter.y);
                    Vector3 outward = new Vector3(wallNormal.x, 0f, wallNormal.y).normalized;
                    points.Add((pos, outward));
                }
            }
        }

        if (points.Count == 0)
        {
            float halfD = Mathf.Max(0.5f, (float.IsFinite(fallbackD) ? fallbackD : 6f) * 0.5f);
            points.Add((new Vector3(0f, 1.6f, halfD + 0.05f), Vector3.forward));
            points.Add((new Vector3(0f, 1.05f, -halfD - 0.05f), Vector3.back));
        }

        return points;
    }

    /// <summary>
    /// Evaluates total direct sunlight hours and primary shadow obstruction for the active floor
    /// without mutating scene lighting or transforms.
    /// </summary>
    public static SunlightAuditResult EvaluateActiveFloorSunlight(
        SunlightController sun,
        FloorPlanEditor.Plan activePlan = null,
        float fallbackW = 8f,
        float fallbackD = 6f,
        int activeFloorIndex = 0,
        int totalFloors = 1,
        float stepMinutes = 30f)
    {
        totalFloors = Mathf.Max(1, totalFloors);
        activeFloorIndex = Mathf.Clamp(activeFloorIndex, 0, totalFloors - 1);
        stepMinutes = Mathf.Clamp(float.IsFinite(stepMinutes) ? stepMinutes : 30f, 5f, 120f);
        float stepHours = stepMinutes / 60f;

        var samples = CollectSamplePoints(activePlan, fallbackW, fallbackD);
        var result = new SunlightAuditResult
        {
            samplePointCount = samples.Count
        };

        // Ensure recently shifted tower/society colliders are reflected in same-frame physics queries.
        Physics.SyncTransforms();

        float lat = 18.5204f;
        float lon = 73.8567f;
        float tz = 5.5f;
        int doy = 172;
        float northOffset = 0f;

        if (sun != null)
        {
            var state = sun.ExportState();
            if (state != null)
            {
                lat = state.latitude;
                lon = state.longitude;
                tz = state.timezoneOffsetHours;
                doy = state.dayOfYear;
                northOffset = state.northOffsetDegrees;
            }
        }

        var blockers = new Dictionary<string, BlockerStats>();

        for (float hour = SweepStartHour; hour <= SweepEndHour + 1e-4f; hour += stepHours)
        {
            var solar = SolarMath.Calculate(lat, lon, tz, doy, hour, northOffset);
            if (solar.elevationDeg <= MinSolarElevationDeg)
                continue;

            Vector3 sunDir = solar.sunDirection;
            bool anySunFacing = false;
            bool anyClear = false;
            string slotBlocker = null;

            for (int i = 0; i < samples.Count; i++)
            {
                var sample = samples[i];
                if (Vector3.Dot(sample.outwardNormal, sunDir) <= MinFacadeDot)
                    continue;

                anySunFacing = true;
                Vector3 origin = sample.pos + sample.outwardNormal * RayOriginOffsetMeters;

                if (Physics.Raycast(origin, sunDir, out RaycastHit hit, MaxRayDistanceMeters, ObstructionLayerMask, QueryTriggerInteraction.Ignore))
                {
                    if (slotBlocker == null)
                    {
                        slotBlocker = (hit.collider != null && !string.IsNullOrEmpty(hit.collider.gameObject.name))
                            ? hit.collider.gameObject.name
                            : "Obstruction";
                    }
                }
                else
                {
                    anyClear = true;
                    break;
                }
            }

            if (!anySunFacing)
                continue;

            result.unobstructedPossibleHours += stepHours;

            if (anyClear)
            {
                result.totalDirectSunHours += stepHours;
            }
            else if (!string.IsNullOrEmpty(slotBlocker))
            {
                if (blockers.TryGetValue(slotBlocker, out var stats))
                {
                    stats.count++;
                    if (hour < stats.minHour) stats.minHour = hour;
                    if (hour > stats.maxHour) stats.maxHour = hour;
                    blockers[slotBlocker] = stats;
                }
                else
                {
                    blockers[slotBlocker] = new BlockerStats
                    {
                        count = 1,
                        minHour = hour,
                        maxHour = hour
                    };
                }
            }
        }

        string primaryName = null;
        BlockerStats primaryStats = default;

        foreach (var kvp in blockers)
        {
            if (primaryName == null
                || kvp.Value.count > primaryStats.count
                || (kvp.Value.count == primaryStats.count && kvp.Value.minHour < primaryStats.minHour))
            {
                primaryName = kvp.Key;
                primaryStats = kvp.Value;
            }
        }

        if (primaryName != null)
        {
            string startStr = FormatHours(primaryStats.minHour);
            string endStr = FormatHours(primaryStats.maxHour + stepHours);
            result.primaryBlockerName = primaryName;
            result.primaryBlockedRange = $"{startStr}\u2013{endStr}";
            result.summaryText = $"Floor {activeFloorIndex + 1}/{totalFloors} \u00B7 {result.totalDirectSunHours:F1} hrs direct sun (Blocked by {result.primaryBlockerName}: {result.primaryBlockedRange})";
        }
        else
        {
            result.primaryBlockerName = "None";
            result.primaryBlockedRange = "";
            result.summaryText = $"Floor {activeFloorIndex + 1}/{totalFloors} \u00B7 {result.totalDirectSunHours:F1} hrs direct sun (Unobstructed)";
        }

        return result;
    }

    static string FormatHours(float hours)
    {
        int totalMinutes = Mathf.RoundToInt(Mathf.Clamp(hours, 0f, 24f) * 60f);
        int h = totalMinutes / 60;
        int m = totalMinutes % 60;
        return $"{h:00}:{m:00}";
    }
}
