using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using UnityEngine;

/// <summary>
/// Pure static geospatial math, coordinate projection, Slippy-Map tile math,
/// location input parsing, and 2D polygon geometry helpers.
/// Coordinate convention: Unity +X = True East, +Z = True North (Vector2.x = X, Vector2.y = Z).
/// </summary>
public static class GeoMath
{
    public const double EarthRadiusMeters = 6378137.0;

    private const double DegToRad = Math.PI / 180.0;
    private const double RadToDeg = 180.0 / Math.PI;
    private const double MaxMercatorLat = 85.05112878;

    private static readonly Regex Bang3d4dRegex = new Regex(
        @"!3d([+-]?\d+(?:\.\d+)?)!4d([+-]?\d+(?:\.\d+)?)",
        RegexOptions.Compiled);

    private static readonly Regex AtLatLonRegex = new Regex(
        @"@([+-]?\d+(?:\.\d+)?)\s*,\s*([+-]?\d+(?:\.\d+)?)",
        RegexOptions.Compiled);

    private static readonly Regex QueryLatLonRegex = new Regex(
        @"(?:[?&](?:q|ll|query|center)=)([+-]?\d+(?:\.\d+)?)(?:\s*,\s*|\s+|\+)([+-]?\d+(?:\.\d+)?)",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly Regex PlainCoordsRegex = new Regex(
        @"^\s*([+-]?\d+(?:\.\d+)?)(?:\s*,\s*|\s+)([+-]?\d+(?:\.\d+)?)\s*$",
        RegexOptions.Compiled);

    /// <summary>
    /// Projects WGS84 (lat, lon) to local tangent-plane meters relative to (originLat, originLon).
    /// East = +X (Vector2.x), North = +Z (Vector2.y).
    /// </summary>
    public static Vector2 LatLonToLocalXZ(double lat, double lon, double originLat, double originLon)
    {
        double dLat = (lat - originLat) * DegToRad;
        double dLon = (lon - originLon) * DegToRad;
        double cosOriginLat = Math.Cos(originLat * DegToRad);

        float x = (float)(dLon * cosOriginLat * EarthRadiusMeters);
        float z = (float)(dLat * EarthRadiusMeters);
        return new Vector2(x, z);
    }

    /// <summary>
    /// Inverse of LatLonToLocalXZ. Converts local meters (X=East, Z=North) back to WGS84 (lat, lon).
    /// </summary>
    public static (double lat, double lon) LocalXZToLatLon(Vector2 localXZ, double originLat, double originLon)
    {
        double dLat = (localXZ.y / EarthRadiusMeters) * RadToDeg;
        double cosOriginLat = Math.Cos(originLat * DegToRad);
        double dLon = Math.Abs(cosOriginLat) > 1e-12
            ? (localXZ.x / (EarthRadiusMeters * cosOriginLat)) * RadToDeg
            : 0.0;

        return (originLat + dLat, originLon + dLon);
    }

    /// <summary>
    /// Parses plain coordinates ("18.5590, 73.7868" or "18.5590 73.7868") and Google Maps URLs
    /// (!3dlat!4dlon, @lat,lon, ?q=lat,lon, ll=lat,lon).
    /// Validates lat in [-89, 89], lon in [-180, 180], finite.
    /// </summary>
    public static bool TryParseLocationInput(string input, out double lat, out double lon)
    {
        lat = 0.0;
        lon = 0.0;

        if (string.IsNullOrWhiteSpace(input))
            return false;

        string trimmed = input.Trim();
        string normalized = trimmed;
        if (normalized.IndexOf('%') >= 0)
        {
            try
            {
                normalized = Uri.UnescapeDataString(normalized);
            }
            catch (UriFormatException)
            {
                // Keep original string if malformed percent-encoding.
            }
        }

        // Prefer exact pin coordinates (!3d...!4d...) over viewport center (@lat,lon) when both appear in a Google Maps URL.
        if (TryExtractMatch(Bang3d4dRegex, normalized, out lat, out lon))
            return true;

        if (TryExtractMatch(AtLatLonRegex, normalized, out lat, out lon))
            return true;

        if (TryExtractMatch(QueryLatLonRegex, normalized, out lat, out lon))
            return true;

        if (TryExtractMatch(PlainCoordsRegex, normalized, out lat, out lon))
            return true;

        return false;
    }

    /// <summary>
    /// Converts WGS84 (lat, lon) to Web Mercator Slippy-Map tile coordinates (tileX, tileY) at the given zoom level.
    /// </summary>
    public static (int tileX, int tileY) LatLonToTileXY(double lat, double lon, int zoom)
    {
        int clampedZoom = Math.Max(0, Math.Min(22, zoom));
        double n = Math.Pow(2.0, clampedZoom);
        int maxTile = Math.Max(0, (int)n - 1);

        double clampedLat = Math.Max(-MaxMercatorLat, Math.Min(MaxMercatorLat, lat));
        double latRad = clampedLat * DegToRad;

        int tileX = (int)Math.Floor((lon + 180.0) / 360.0 * n);
        int tileY = (int)Math.Floor((1.0 - Math.Log(Math.Tan(latRad) + 1.0 / Math.Cos(latRad)) / Math.PI) / 2.0 * n);

        tileX = Math.Max(0, Math.Min(maxTile, tileX));
        tileY = Math.Max(0, Math.Min(maxTile, tileY));
        return (tileX, tileY);
    }

    /// <summary>
    /// Returns the geographic bounds (northLat, southLat, westLon, eastLon) of a Slippy-Map tile.
    /// </summary>
    public static (double northLat, double southLat, double westLon, double eastLon) TileXYToBounds(int tileX, int tileY, int zoom)
    {
        int clampedZoom = Math.Max(0, Math.Min(22, zoom));
        double n = Math.Pow(2.0, clampedZoom);

        double westLon = tileX / n * 360.0 - 180.0;
        double eastLon = (tileX + 1) / n * 360.0 - 180.0;
        double northLat = TileYToLat(tileY, n);
        double southLat = TileYToLat(tileY + 1, n);

        return (northLat, southLat, westLon, eastLon);
    }

    /// <summary>
    /// Returns the Unity local XZ Rect(xMin, zMin, width, height) of a Slippy-Map tile,
    /// aligned to the exact meter with LatLonToLocalXZ.
    /// </summary>
    public static Rect TileBoundsToLocalRect(int tileX, int tileY, int zoom, double originLat, double originLon)
    {
        var (northLat, southLat, westLon, eastLon) = TileXYToBounds(tileX, tileY, zoom);
        Vector2 sw = LatLonToLocalXZ(southLat, westLon, originLat, originLon);
        Vector2 ne = LatLonToLocalXZ(northLat, eastLon, originLat, originLon);

        float xMin = Mathf.Min(sw.x, ne.x);
        float zMin = Mathf.Min(sw.y, ne.y);
        float width = Mathf.Abs(ne.x - sw.x);
        float height = Mathf.Abs(ne.y - sw.y);
        return new Rect(xMin, zMin, width, height);
    }

    /// <summary>
    /// Signed 2D area via shoelace formula. Positive for CCW polygons in the XZ plane.
    /// </summary>
    public static float SignedArea2D(IReadOnlyList<Vector2> poly)
    {
        if (poly == null || poly.Count < 3)
            return 0f;

        double sum = 0.0;
        int count = poly.Count;
        for (int i = 0; i < count; i++)
        {
            Vector2 a = poly[i];
            Vector2 b = poly[(i + 1) % count];
            sum += (double)a.x * b.y - (double)b.x * a.y;
        }

        return (float)(0.5 * sum);
    }

    /// <summary>
    /// Unsigned area of a 2D polygon in square meters.
    /// </summary>
    public static float PolygonArea(IReadOnlyList<Vector2> poly)
    {
        return Mathf.Abs(SignedArea2D(poly));
    }

    /// <summary>
    /// Area-weighted centroid of a 2D polygon (falls back to vertex average if degenerate).
    /// </summary>
    public static Vector2 PolygonCentroid(IReadOnlyList<Vector2> poly)
    {
        if (poly == null || poly.Count == 0)
            return Vector2.zero;

        int count = poly.Count;
        if (count < 3)
        {
            Vector2 sum = Vector2.zero;
            for (int i = 0; i < count; i++)
                sum += poly[i];
            return sum / count;
        }

        double signedArea2 = 0.0;
        double cx = 0.0;
        double cy = 0.0;
        for (int i = 0; i < count; i++)
        {
            Vector2 a = poly[i];
            Vector2 b = poly[(i + 1) % count];
            double cross = (double)a.x * b.y - (double)b.x * a.y;
            signedArea2 += cross;
            cx += ((double)a.x + b.x) * cross;
            cy += ((double)a.y + b.y) * cross;
        }

        if (Math.Abs(signedArea2) < 1e-8)
        {
            Vector2 avg = Vector2.zero;
            for (int i = 0; i < count; i++)
                avg += poly[i];
            return avg / count;
        }

        double inv = 1.0 / (3.0 * signedArea2);
        return new Vector2((float)(cx * inv), (float)(cy * inv));
    }

    /// <summary>
    /// Ray-casting point-in-polygon test in 2D.
    /// </summary>
    public static bool PointInPolygon(Vector2 pt, IReadOnlyList<Vector2> poly)
    {
        if (poly == null || poly.Count < 3)
            return false;

        bool inside = false;
        int count = poly.Count;
        for (int i = 0, j = count - 1; i < count; j = i++)
        {
            Vector2 a = poly[i];
            Vector2 b = poly[j];
            bool straddlesY = (a.y > pt.y) != (b.y > pt.y);
            if (straddlesY)
            {
                float xIntersect = (b.x - a.x) * (pt.y - a.y) / (b.y - a.y) + a.x;
                if (pt.x < xIntersect)
                    inside = !inside;
            }
        }

        return inside;
    }

    /// <summary>
    /// Exact 2D polygon vs axis-aligned Rect overlap test:
    /// AABB quick reject, vertex-in-rect, rect-corner-in-polygon, and edge-edge intersection.
    /// </summary>
    public static bool PolygonOverlapsRect(IReadOnlyList<Vector2> poly, Rect plotRect)
    {
        if (poly == null || poly.Count < 3)
            return false;

        int count = poly.Count;
        float minX = float.PositiveInfinity;
        float maxX = float.NegativeInfinity;
        float minY = float.PositiveInfinity;
        float maxY = float.NegativeInfinity;

        for (int i = 0; i < count; i++)
        {
            Vector2 p = poly[i];
            if (p.x < minX) minX = p.x;
            if (p.x > maxX) maxX = p.x;
            if (p.y < minY) minY = p.y;
            if (p.y > maxY) maxY = p.y;
        }

        // 1. AABB quick reject
        if (maxX < plotRect.xMin || minX > plotRect.xMax ||
            maxY < plotRect.yMin || minY > plotRect.yMax)
        {
            return false;
        }

        // 2. Any polygon vertex inside or on boundary of rect
        for (int i = 0; i < count; i++)
        {
            Vector2 p = poly[i];
            if (p.x >= plotRect.xMin && p.x <= plotRect.xMax &&
                p.y >= plotRect.yMin && p.y <= plotRect.yMax)
            {
                return true;
            }
        }

        // 3. Any rect corner inside polygon
        Vector2 c0 = new Vector2(plotRect.xMin, plotRect.yMin);
        Vector2 c1 = new Vector2(plotRect.xMax, plotRect.yMin);
        Vector2 c2 = new Vector2(plotRect.xMax, plotRect.yMax);
        Vector2 c3 = new Vector2(plotRect.xMin, plotRect.yMax);

        if (PointInPolygon(c0, poly) || PointInPolygon(c1, poly) ||
            PointInPolygon(c2, poly) || PointInPolygon(c3, poly))
        {
            return true;
        }

        // 4. Any polygon edge intersects any rect edge
        for (int i = 0; i < count; i++)
        {
            Vector2 a = poly[i];
            Vector2 b = poly[(i + 1) % count];
            if (SegmentsIntersect(a, b, c0, c1) ||
                SegmentsIntersect(a, b, c1, c2) ||
                SegmentsIntersect(a, b, c2, c3) ||
                SegmentsIntersect(a, b, c3, c0))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Estimates UTC timezone offset in hours. Snaps India bounds (lat 6..37, lon 68..98) to IST (+5.5h),
    /// otherwise rounds longitude/15 to the nearest 0.5h.
    /// </summary>
    public static float EstimateTimezoneOffsetHours(double lat, double lon)
    {
        if (lat >= 6.0 && lat <= 37.0 && lon >= 68.0 && lon <= 98.0)
            return 5.5f;

        return Mathf.Round((float)(lon / 15.0) * 2f) / 2f;
    }

    private static bool TryExtractMatch(Regex regex, string input, out double lat, out double lon)
    {
        lat = 0.0;
        lon = 0.0;

        Match match = regex.Match(input);
        if (!match.Success)
            return false;

        if (!double.TryParse(match.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double parsedLat) ||
            !double.TryParse(match.Groups[2].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double parsedLon))
        {
            return false;
        }

        if (!IsValidLatLon(parsedLat, parsedLon))
            return false;

        lat = parsedLat;
        lon = parsedLon;
        return true;
    }

    private static bool IsValidLatLon(double lat, double lon)
    {
        return !double.IsNaN(lat) && !double.IsInfinity(lat) &&
               !double.IsNaN(lon) && !double.IsInfinity(lon) &&
               lat >= -89.0 && lat <= 89.0 &&
               lon >= -180.0 && lon <= 180.0;
    }

    private static double TileYToLat(int tileY, double n)
    {
        double mercator = Math.PI * (1.0 - 2.0 * tileY / n);
        return Math.Atan(Math.Sinh(mercator)) * RadToDeg;
    }

    private static bool SegmentsIntersect(Vector2 p1, Vector2 p2, Vector2 p3, Vector2 p4)
    {
        float d1 = Cross2D(p4 - p3, p1 - p3);
        float d2 = Cross2D(p4 - p3, p2 - p3);
        float d3 = Cross2D(p2 - p1, p3 - p1);
        float d4 = Cross2D(p2 - p1, p4 - p1);

        if (((d1 > 0f && d2 < 0f) || (d1 < 0f && d2 > 0f)) &&
            ((d3 > 0f && d4 < 0f) || (d3 < 0f && d4 > 0f)))
        {
            return true;
        }

        const float eps = 1e-6f;
        if (Mathf.Abs(d1) <= eps && OnSegment(p3, p4, p1)) return true;
        if (Mathf.Abs(d2) <= eps && OnSegment(p3, p4, p2)) return true;
        if (Mathf.Abs(d3) <= eps && OnSegment(p1, p2, p3)) return true;
        if (Mathf.Abs(d4) <= eps && OnSegment(p1, p2, p4)) return true;

        return false;
    }

    private static float Cross2D(Vector2 a, Vector2 b)
    {
        return a.x * b.y - a.y * b.x;
    }

    private static bool OnSegment(Vector2 a, Vector2 b, Vector2 p)
    {
        return p.x >= Mathf.Min(a.x, b.x) - 1e-6f && p.x <= Mathf.Max(a.x, b.x) + 1e-6f &&
               p.y >= Mathf.Min(a.y, b.y) - 1e-6f && p.y <= Mathf.Max(a.y, b.y) + 1e-6f;
    }
}
