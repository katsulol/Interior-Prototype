using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.Networking;

public class OsmBuilding
{
    public long osmId;
    public string name;
    public string buildingType;
    public List<Vector2> footprintXZ = new List<Vector2>();
    public float? taggedHeightMeters;
    public int? taggedLevels;
    public int estimatedFloors;
    public float estimatedHeightMeters;
    public bool isHeightEstimated;

    public string DisplayName
    {
        get
        {
            string label = string.IsNullOrWhiteSpace(name)
                ? $"OSM Building #{osmId}"
                : name.Trim();
            return $"{label} ({estimatedFloors}F)";
        }
    }
}

public class OsmArea
{
    public long osmId;
    public string kind; // "Park" or "Water"
    public string name;
    public List<Vector2> polygonXZ = new List<Vector2>();
}

public class OsmRoad
{
    public long osmId;
    public string highwayType;
    public float widthMeters;
    public List<Vector2> pointsXZ = new List<Vector2>();
}

public class OsmContextDataset
{
    public double originLat;
    public double originLon;
    public float radiusMeters;
    public string sourceLabel;
    public bool fromCache;
    public List<OsmBuilding> buildings = new List<OsmBuilding>();
    public List<OsmArea> areas = new List<OsmArea>();
    public List<OsmRoad> roads = new List<OsmRoad>();
}

public class NominatimPlace
{
    public string displayName;
    public double lat;
    public double lon;
}

public static class OsmDataClient
{
    public const string UserAgent = "InteriorPrototypeUnity/1.0";
    public const int RequestTimeoutSeconds = 25;
    public const float DefaultFloorHeightMeters = 3.1f;

    private static readonly string[] OverpassEndpoints =
    {
        "https://overpass-api.de/api/interpreter",
        "https://overpass.kumi.systems/api/interpreter"
    };

    private static readonly HashSet<string> ParkLeisureTypes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "park", "garden", "playground", "pitch"
    };

    private static readonly HashSet<string> ParkLanduseTypes = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "grass", "recreation_ground", "meadow", "forest"
    };

    public static string GetCacheFilePath(double lat, double lon, float radiusMeters)
    {
        string dir = Path.Combine(Application.persistentDataPath, "GeoCache");
        string fileName = string.Format(
            CultureInfo.InvariantCulture,
            "osm_{0:F4}_{1:F4}_{2}m.json",
            lat,
            lon,
            Mathf.RoundToInt(radiusMeters));
        return Path.Combine(dir, fileName);
    }

    public static string BuildOverpassQuery(double lat, double lon, float radiusMeters)
    {
        int r = Mathf.Clamp(Mathf.RoundToInt(radiusMeters), 50, 1000);
        string latStr = lat.ToString("F6", CultureInfo.InvariantCulture);
        string lonStr = lon.ToString("F6", CultureInfo.InvariantCulture);

        return
            "[out:json][timeout:25];\n" +
            "(\n" +
            $"  way[\"building\"](around:{r},{latStr},{lonStr});\n" +
            $"  relation[\"building\"](around:{r},{latStr},{lonStr});\n" +
            $"  way[\"leisure\"~\"park|garden|playground|pitch\"](around:{r},{latStr},{lonStr});\n" +
            $"  way[\"landuse\"~\"grass|recreation_ground|meadow|forest\"](around:{r},{latStr},{lonStr});\n" +
            $"  way[\"natural\"~\"water|wood\"](around:{r},{latStr},{lonStr});\n" +
            $"  way[\"highway\"~\"primary|secondary|tertiary|residential|service|footway\"](around:{r},{latStr},{lonStr});\n" +
            ");\n" +
            "out body;\n" +
            ">;\n" +
            "out skel qt;";
    }

    public static IEnumerator FetchOsmContext(
        double lat,
        double lon,
        float radiusMeters,
        bool forceRefresh,
        Action<OsmContextDataset> onSuccess,
        Action<string> onError)
    {
        string cachePath = GetCacheFilePath(lat, lon, radiusMeters);

        if (!forceRefresh && File.Exists(cachePath))
        {
            try
            {
                string cachedJson = File.ReadAllText(cachePath, Encoding.UTF8);
                if (!string.IsNullOrWhiteSpace(cachedJson))
                {
                    OsmContextDataset cachedDataset = ParseOverpassJson(
                        cachedJson, lat, lon, radiusMeters, "GeoCache", fromCache: true);
                    if (cachedDataset != null)
                    {
                        onSuccess?.Invoke(cachedDataset);
                        yield break;
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[OsmDataClient] Cache read failed ({cachePath}): {ex.Message}. Falling back to network.");
            }
        }

        string query = BuildOverpassQuery(lat, lon, radiusMeters);
        byte[] bodyBytes = Encoding.UTF8.GetBytes("data=" + UnityWebRequest.EscapeURL(query));
        string lastError = "Overpass request failed.";

        for (int i = 0; i < OverpassEndpoints.Length; i++)
        {
            string endpoint = OverpassEndpoints[i];
            using (UnityWebRequest req = new UnityWebRequest(endpoint, UnityWebRequest.kHttpVerbPOST))
            {
                req.uploadHandler = new UploadHandlerRaw(bodyBytes);
                req.downloadHandler = new DownloadHandlerBuffer();
                req.timeout = RequestTimeoutSeconds;
                req.SetRequestHeader("Content-Type", "application/x-www-form-urlencoded");
                req.SetRequestHeader("User-Agent", UserAgent);
                req.SetRequestHeader("Accept", "application/json");

                yield return req.SendWebRequest();

                if (req.result != UnityWebRequest.Result.Success)
                {
                    lastError = $"Overpass ({endpoint}) failed [{req.responseCode}]: {req.error}";
                    continue;
                }

                string rawJson = req.downloadHandler != null ? req.downloadHandler.text : null;
                if (string.IsNullOrWhiteSpace(rawJson))
                {
                    lastError = $"Overpass ({endpoint}) returned an empty response.";
                    continue;
                }

                try
                {
                    OsmContextDataset dataset = ParseOverpassJson(
                        rawJson, lat, lon, radiusMeters, "Overpass", fromCache: false);
                    if (dataset != null)
                    {
                        TryWriteCache(cachePath, rawJson);
                        onSuccess?.Invoke(dataset);
                        yield break;
                    }

                    lastError = $"Overpass ({endpoint}) returned invalid JSON.";
                }
                catch (Exception ex)
                {
                    lastError = $"Overpass ({endpoint}) parse error: {ex.Message}";
                }
            }
        }

        onError?.Invoke(lastError);
    }

    public static IEnumerator SearchPlace(
        string query,
        Action<List<NominatimPlace>> onSuccess,
        Action<string> onError)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            onError?.Invoke("Search query is empty.");
            yield break;
        }

        string encoded = UnityWebRequest.EscapeURL(query.Trim());
        string[] urls =
        {
            $"https://nominatim.openstreetmap.org/search?format=json&limit=5&countrycodes=in&q={encoded}",
            $"https://nominatim.openstreetmap.org/search?format=json&limit=5&q={encoded}"
        };

        string lastError = "Nominatim search failed.";

        for (int i = 0; i < urls.Length; i++)
        {
            using (UnityWebRequest req = UnityWebRequest.Get(urls[i]))
            {
                req.timeout = RequestTimeoutSeconds;
                req.SetRequestHeader("User-Agent", UserAgent);
                req.SetRequestHeader("Accept", "application/json");

                yield return req.SendWebRequest();

                if (req.result != UnityWebRequest.Result.Success)
                {
                    lastError = $"Nominatim request failed [{req.responseCode}]: {req.error}";
                    if (i == urls.Length - 1)
                    {
                        onError?.Invoke(lastError);
                        yield break;
                    }
                    continue;
                }

                try
                {
                    string raw = req.downloadHandler != null ? req.downloadHandler.text : "[]";
                    List<NominatimPlace> places = ParseNominatimJson(raw);
                    if (places.Count > 0 || i == urls.Length - 1)
                    {
                        onSuccess?.Invoke(places);
                        yield break;
                    }
                }
                catch (Exception ex)
                {
                    lastError = $"Nominatim parse error: {ex.Message}";
                    if (i == urls.Length - 1)
                    {
                        onError?.Invoke(lastError);
                        yield break;
                    }
                }
            }
        }

        onError?.Invoke(lastError);
    }

    public static OsmContextDataset LoadOfflineSample(string sampleName)
    {
        if (string.IsNullOrWhiteSpace(sampleName))
            return null;

        string key = sampleName.Trim();
        string resourcePath;
        double originLat;
        double originLon;
        float radiusMeters = 250f;
        string sourceLabel;

        if (key.Equals("PuneBaner", StringComparison.OrdinalIgnoreCase) ||
            key.Equals("sample_pune_baner", StringComparison.OrdinalIgnoreCase))
        {
            resourcePath = "GeoSamples/sample_pune_baner";
            originLat = 18.5590;
            originLon = 73.7868;
            sourceLabel = "Pune Baner (Offline Sample)";
        }
        else if (key.Equals("BengaluruWhitefield", StringComparison.OrdinalIgnoreCase) ||
                 key.Equals("sample_bengaluru_whitefield", StringComparison.OrdinalIgnoreCase))
        {
            resourcePath = "GeoSamples/sample_bengaluru_whitefield";
            originLat = 12.9698;
            originLon = 77.7500;
            sourceLabel = "Bengaluru Whitefield (Offline Sample)";
        }
        else
        {
            Debug.LogWarning($"[OsmDataClient] Unknown offline sample '{sampleName}'. Supported: PuneBaner, BengaluruWhitefield.");
            return null;
        }

        TextAsset asset = Resources.Load<TextAsset>(resourcePath);
        if (asset == null)
        {
            Debug.LogWarning($"[OsmDataClient] Offline sample resource not found at Resources/{resourcePath}.json");
            return null;
        }

        return ParseOverpassJson(asset.text, originLat, originLon, radiusMeters, sourceLabel, fromCache: true);
    }

    public static OsmContextDataset ParseOverpassJson(
        string rawJson,
        double originLat,
        double originLon,
        float radiusMeters,
        string sourceLabel,
        bool fromCache)
    {
        var dataset = new OsmContextDataset
        {
            originLat = originLat,
            originLon = originLon,
            radiusMeters = radiusMeters,
            sourceLabel = string.IsNullOrEmpty(sourceLabel) ? "OSM" : sourceLabel,
            fromCache = fromCache
        };

        if (string.IsNullOrWhiteSpace(rawJson))
            return dataset;

        JObject root = JObject.Parse(rawJson);
        JArray elements = root["elements"] as JArray;
        if (elements == null || elements.Count == 0)
            return dataset;

        var nodes = new Dictionary<long, (double lat, double lon)>(elements.Count);
        var wayNodeIds = new Dictionary<long, List<long>>();
        var taggedWays = new List<JObject>();
        var taggedRelations = new List<JObject>();

        for (int i = 0; i < elements.Count; i++)
        {
            JObject el = elements[i] as JObject;
            if (el == null)
                continue;

            string type = el.Value<string>("type");
            if (string.Equals(type, "node", StringComparison.Ordinal))
            {
                JToken idTok = el["id"];
                JToken latTok = el["lat"];
                JToken lonTok = el["lon"];
                if (idTok != null && latTok != null && lonTok != null)
                {
                    nodes[idTok.Value<long>()] = (latTok.Value<double>(), lonTok.Value<double>());
                }
            }
            else if (string.Equals(type, "way", StringComparison.Ordinal))
            {
                JToken idTok = el["id"];
                JArray nds = el["nodes"] as JArray;
                if (idTok != null && nds != null && nds.Count > 0)
                {
                    var list = new List<long>(nds.Count);
                    for (int n = 0; n < nds.Count; n++)
                        list.Add(nds[n].Value<long>());
                    wayNodeIds[idTok.Value<long>()] = list;
                }

                if (el["tags"] is JObject)
                    taggedWays.Add(el);
            }
            else if (string.Equals(type, "relation", StringComparison.Ordinal))
            {
                if (el["tags"] is JObject)
                    taggedRelations.Add(el);
            }
        }

        var usedBuildingIds = new HashSet<long>();
        var relationOuterWayIds = new HashSet<long>();

        // 1. Parse building relations (multipolygons) first so member outer ways are not duplicated.
        for (int i = 0; i < taggedRelations.Count; i++)
        {
            JObject rel = taggedRelations[i];
            JObject tags = rel["tags"] as JObject;
            if (tags == null)
                continue;

            string buildingTag = GetTag(tags, "building");
            if (string.IsNullOrEmpty(buildingTag) || buildingTag.Equals("no", StringComparison.OrdinalIgnoreCase))
                continue;

            long relId = rel.Value<long>("id");
            if (usedBuildingIds.Contains(relId))
                continue;

            JArray members = rel["members"] as JArray;
            if (members == null || members.Count == 0)
                continue;

            var outerSegments = new List<List<long>>();
            var memberWayIds = new List<long>();

            for (int m = 0; m < members.Count; m++)
            {
                JObject mem = members[m] as JObject;
                if (mem == null)
                    continue;
                if (!string.Equals(mem.Value<string>("type"), "way", StringComparison.Ordinal))
                    continue;

                string role = mem.Value<string>("role");
                if (!string.IsNullOrEmpty(role) && !string.Equals(role, "outer", StringComparison.OrdinalIgnoreCase))
                    continue;

                long refId = mem.Value<long>("ref");
                if (wayNodeIds.TryGetValue(refId, out List<long> seg) && seg.Count >= 2)
                {
                    outerSegments.Add(seg);
                    memberWayIds.Add(refId);
                }
            }

            List<Vector2> footprint = BuildLargestOuterPolygon(outerSegments, nodes, originLat, originLon);
            if (footprint == null || footprint.Count < 3 || GeoMath.PolygonArea(footprint) < 4f)
                continue;

            OsmBuilding building = CreateBuilding(relId, tags, buildingTag, footprint);
            dataset.buildings.Add(building);
            usedBuildingIds.Add(relId);

            for (int w = 0; w < memberWayIds.Count; w++)
                relationOuterWayIds.Add(memberWayIds[w]);
        }

        // 2. Parse tagged ways (buildings, parks, water, roads).
        for (int i = 0; i < taggedWays.Count; i++)
        {
            JObject way = taggedWays[i];
            JObject tags = way["tags"] as JObject;
            if (tags == null)
                continue;

            long wayId = way.Value<long>("id");
            if (!wayNodeIds.TryGetValue(wayId, out List<long> nds) || nds.Count < 2)
                continue;

            string buildingTag = GetTag(tags, "building");
            if (!string.IsNullOrEmpty(buildingTag) && !buildingTag.Equals("no", StringComparison.OrdinalIgnoreCase))
            {
                if (usedBuildingIds.Contains(wayId) || relationOuterWayIds.Contains(wayId))
                    continue;

                List<Vector2> footprint = NodesToPolygonXZ(nds, nodes, originLat, originLon);
                if (footprint.Count >= 3 && GeoMath.PolygonArea(footprint) >= 4f)
                {
                    dataset.buildings.Add(CreateBuilding(wayId, tags, buildingTag, footprint));
                    usedBuildingIds.Add(wayId);
                }
                continue;
            }

            string naturalTag = GetTag(tags, "natural");
            if (string.Equals(naturalTag, "water", StringComparison.OrdinalIgnoreCase))
            {
                List<Vector2> poly = NodesToPolygonXZ(nds, nodes, originLat, originLon);
                if (poly.Count >= 3 && GeoMath.PolygonArea(poly) >= 4f)
                {
                    dataset.areas.Add(new OsmArea
                    {
                        osmId = wayId,
                        kind = "Water",
                        name = GetTag(tags, "name") ?? string.Empty,
                        polygonXZ = poly
                    });
                }
                continue;
            }

            string leisureTag = GetTag(tags, "leisure");
            string landuseTag = GetTag(tags, "landuse");
            bool isPark =
                (!string.IsNullOrEmpty(leisureTag) && ParkLeisureTypes.Contains(leisureTag)) ||
                (!string.IsNullOrEmpty(landuseTag) && ParkLanduseTypes.Contains(landuseTag)) ||
                string.Equals(naturalTag, "wood", StringComparison.OrdinalIgnoreCase);

            if (isPark)
            {
                List<Vector2> poly = NodesToPolygonXZ(nds, nodes, originLat, originLon);
                if (poly.Count >= 3 && GeoMath.PolygonArea(poly) >= 4f)
                {
                    dataset.areas.Add(new OsmArea
                    {
                        osmId = wayId,
                        kind = "Park",
                        name = GetTag(tags, "name") ?? string.Empty,
                        polygonXZ = poly
                    });
                }
                continue;
            }

            string highwayTag = GetTag(tags, "highway");
            if (!string.IsNullOrEmpty(highwayTag))
            {
                List<Vector2> pts = NodesToPolylineXZ(nds, nodes, originLat, originLon);
                if (pts.Count >= 2)
                {
                    dataset.roads.Add(new OsmRoad
                    {
                        osmId = wayId,
                        highwayType = highwayTag.ToLowerInvariant(),
                        widthMeters = GetRoadWidthMeters(highwayTag),
                        pointsXZ = pts
                    });
                }
            }
        }

        return dataset;
    }

    private static OsmBuilding CreateBuilding(long osmId, JObject tags, string buildingType, List<Vector2> footprintXZ)
    {
        float? taggedHeight = TryParseHeightMeters(GetTag(tags, "height"));
        int? taggedLevels = TryParseLevels(GetTag(tags, "building:levels"));

        int estimatedFloors;
        float estimatedHeightMeters;
        bool isHeightEstimated;

        if (taggedHeight.HasValue && taggedHeight.Value > 1.5f)
        {
            // Priority 1: explicit OSM height tag
            estimatedHeightMeters = taggedHeight.Value;
            estimatedFloors = Mathf.Max(1, Mathf.RoundToInt(estimatedHeightMeters / DefaultFloorHeightMeters));
            isHeightEstimated = false;
        }
        else if (taggedLevels.HasValue && taggedLevels.Value >= 1)
        {
            // Priority 2: explicit OSM building:levels tag
            estimatedFloors = taggedLevels.Value;
            estimatedHeightMeters = estimatedFloors * DefaultFloorHeightMeters;
            isHeightEstimated = false;
        }
        else
        {
            // Priority 3: Smart Indian height heuristic
            float areaSqm = GeoMath.PolygonArea(footprintXZ);
            EstimateIndianBuildingHeight(buildingType, areaSqm, out estimatedFloors, out estimatedHeightMeters);
            isHeightEstimated = true;
        }

        return new OsmBuilding
        {
            osmId = osmId,
            name = GetTag(tags, "name") ?? string.Empty,
            buildingType = string.IsNullOrWhiteSpace(buildingType) ? "yes" : buildingType.Trim().ToLowerInvariant(),
            footprintXZ = footprintXZ,
            taggedHeightMeters = taggedHeight,
            taggedLevels = taggedLevels,
            estimatedFloors = estimatedFloors,
            estimatedHeightMeters = estimatedHeightMeters,
            isHeightEstimated = isHeightEstimated
        };
    }

    private static void EstimateIndianBuildingHeight(
        string buildingType,
        float footprintAreaSqm,
        out int floors,
        out float heightMeters)
    {
        string type = string.IsNullOrWhiteSpace(buildingType)
            ? "yes"
            : buildingType.Trim().ToLowerInvariant();

        if (type == "apartments" || type == "tower")
        {
            if (footprintAreaSqm > 450f)
            {
                floors = 10;
                heightMeters = 31.0f;
            }
            else
            {
                floors = 5;
                heightMeters = 15.5f;
            }
        }
        else if (type == "commercial" || type == "office" || type == "retail")
        {
            floors = 5;
            heightMeters = 17.5f;
        }
        else if (type == "house" || type == "detached" || type == "villa")
        {
            floors = 2;
            heightMeters = 6.5f;
        }
        else
        {
            floors = 3;
            heightMeters = 9.5f;
        }
    }

    public static float GetRoadWidthMeters(string highwayType)
    {
        if (string.IsNullOrWhiteSpace(highwayType))
            return 5.0f;

        switch (highwayType.Trim().ToLowerInvariant())
        {
            case "primary":
                return 10.0f;
            case "secondary":
                return 8.0f;
            case "tertiary":
                return 7.0f;
            case "residential":
                return 5.5f;
            case "service":
                return 4.0f;
            case "footway":
                return 2.0f;
            default:
                return 5.0f;
        }
    }

    private static float? TryParseHeightMeters(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return null;

        string s = raw.Trim().ToLowerInvariant();
        bool isFeet = false;

        if (s.EndsWith("meters", StringComparison.Ordinal))
            s = s.Substring(0, s.Length - 6).Trim();
        else if (s.EndsWith("metres", StringComparison.Ordinal))
            s = s.Substring(0, s.Length - 6).Trim();
        else if (s.EndsWith("m", StringComparison.Ordinal))
            s = s.Substring(0, s.Length - 1).Trim();
        else if (s.EndsWith("ft", StringComparison.Ordinal))
        {
            s = s.Substring(0, s.Length - 2).Trim();
            isFeet = true;
        }

        if (float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out float value) &&
            !float.IsNaN(value) && !float.IsInfinity(value) && value > 0f)
        {
            return isFeet ? value * 0.3048f : value;
        }

        return null;
    }

    private static int? TryParseLevels(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return null;

        string s = raw.Trim();
        if (int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out int intVal) && intVal > 0)
            return intVal;

        if (float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out float floatVal) &&
            !float.IsNaN(floatVal) && !float.IsInfinity(floatVal) && floatVal >= 1f)
            return Mathf.RoundToInt(floatVal);

        return null;
    }

    private static string GetTag(JObject tags, string key)
    {
        JToken tok = tags[key];
        return tok != null && tok.Type != JTokenType.Null ? tok.ToString() : null;
    }

    private static List<Vector2> NodesToPolygonXZ(
        List<long> nodeIds,
        Dictionary<long, (double lat, double lon)> nodes,
        double originLat,
        double originLon)
    {
        var pts = new List<Vector2>(nodeIds.Count);
        for (int i = 0; i < nodeIds.Count; i++)
        {
            if (nodes.TryGetValue(nodeIds[i], out var coord))
                pts.Add(GeoMath.LatLonToLocalXZ(coord.lat, coord.lon, originLat, originLon));
        }

        if (pts.Count > 1 && (pts[0] - pts[pts.Count - 1]).sqrMagnitude < 1e-4f)
            pts.RemoveAt(pts.Count - 1);

        return pts;
    }

    private static List<Vector2> NodesToPolylineXZ(
        List<long> nodeIds,
        Dictionary<long, (double lat, double lon)> nodes,
        double originLat,
        double originLon)
    {
        var pts = new List<Vector2>(nodeIds.Count);
        for (int i = 0; i < nodeIds.Count; i++)
        {
            if (nodes.TryGetValue(nodeIds[i], out var coord))
                pts.Add(GeoMath.LatLonToLocalXZ(coord.lat, coord.lon, originLat, originLon));
        }
        return pts;
    }

    private static List<Vector2> BuildLargestOuterPolygon(
        List<List<long>> segments,
        Dictionary<long, (double lat, double lon)> nodes,
        double originLat,
        double originLon)
    {
        if (segments == null || segments.Count == 0)
            return null;

        List<List<long>> rings = StitchOuterRings(segments);
        List<Vector2> bestPoly = null;
        float bestArea = 0f;

        for (int i = 0; i < rings.Count; i++)
        {
            List<Vector2> poly = NodesToPolygonXZ(rings[i], nodes, originLat, originLon);
            if (poly.Count < 3)
                continue;

            float area = GeoMath.PolygonArea(poly);
            if (area > bestArea)
            {
                bestArea = area;
                bestPoly = poly;
            }
        }

        return bestPoly;
    }

    private static List<List<long>> StitchOuterRings(List<List<long>> segments)
    {
        var rings = new List<List<long>>();
        var remaining = new List<List<long>>(segments.Count);

        for (int i = 0; i < segments.Count; i++)
        {
            List<long> seg = segments[i];
            if (seg == null || seg.Count < 2)
                continue;

            if (seg[0] == seg[seg.Count - 1] && seg.Count >= 4)
            {
                rings.Add(new List<long>(seg));
            }
            else
            {
                remaining.Add(new List<long>(seg));
            }
        }

        while (remaining.Count > 0)
        {
            List<long> chain = remaining[0];
            remaining.RemoveAt(0);

            bool extended = true;
            while (extended && chain[0] != chain[chain.Count - 1])
            {
                extended = false;
                long endNode = chain[chain.Count - 1];
                long startNode = chain[0];

                for (int i = 0; i < remaining.Count; i++)
                {
                    List<long> candidate = remaining[i];
                    long cStart = candidate[0];
                    long cEnd = candidate[candidate.Count - 1];

                    if (cStart == endNode)
                    {
                        for (int k = 1; k < candidate.Count; k++)
                            chain.Add(candidate[k]);
                        remaining.RemoveAt(i);
                        extended = true;
                        break;
                    }
                    if (cEnd == endNode)
                    {
                        for (int k = candidate.Count - 2; k >= 0; k--)
                            chain.Add(candidate[k]);
                        remaining.RemoveAt(i);
                        extended = true;
                        break;
                    }
                    if (cEnd == startNode)
                    {
                        var merged = new List<long>(candidate.Count + chain.Count - 1);
                        merged.AddRange(candidate);
                        for (int k = 1; k < chain.Count; k++)
                            merged.Add(chain[k]);
                        chain = merged;
                        remaining.RemoveAt(i);
                        extended = true;
                        break;
                    }
                    if (cStart == startNode)
                    {
                        var merged = new List<long>(candidate.Count + chain.Count - 1);
                        for (int k = candidate.Count - 1; k >= 1; k--)
                            merged.Add(candidate[k]);
                        merged.AddRange(chain);
                        chain = merged;
                        remaining.RemoveAt(i);
                        extended = true;
                        break;
                    }
                }
            }

            if (chain.Count >= 3)
                rings.Add(chain);
        }

        return rings;
    }

    private static List<NominatimPlace> ParseNominatimJson(string rawJson)
    {
        var results = new List<NominatimPlace>();
        if (string.IsNullOrWhiteSpace(rawJson))
            return results;

        JArray arr = JArray.Parse(rawJson);
        for (int i = 0; i < arr.Count; i++)
        {
            JObject item = arr[i] as JObject;
            if (item == null)
                continue;

            string display = item.Value<string>("display_name");
            string latStr = item.Value<string>("lat");
            string lonStr = item.Value<string>("lon");

            if (double.TryParse(latStr, NumberStyles.Float, CultureInfo.InvariantCulture, out double lat) &&
                double.TryParse(lonStr, NumberStyles.Float, CultureInfo.InvariantCulture, out double lon))
            {
                results.Add(new NominatimPlace
                {
                    displayName = string.IsNullOrWhiteSpace(display)
                        ? string.Format(CultureInfo.InvariantCulture, "{0:F4}, {1:F4}", lat, lon)
                        : display,
                    lat = lat,
                    lon = lon
                });
            }
        }

        return results;
    }

    private static void TryWriteCache(string cachePath, string rawJson)
    {
        try
        {
            string dir = Path.GetDirectoryName(cachePath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                Directory.CreateDirectory(dir);
            File.WriteAllText(cachePath, rawJson, Encoding.UTF8);
        }
        catch (Exception ex)
        {
            Debug.LogWarning($"[OsmDataClient] Failed to write disk cache ({cachePath}): {ex.Message}");
        }
    }
}
