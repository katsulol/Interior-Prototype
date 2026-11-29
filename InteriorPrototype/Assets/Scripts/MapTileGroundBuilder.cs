using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.Rendering;

/// <summary>
/// Headless MonoBehaviour that builds an aligned map/satellite or matte clay ground plane
/// at y = 0.01m under a parent root, stitching a 5x5 slippy-map tile grid with PNG disk caching
/// and an opaque radial horizon fade to #E2DFD7 for crisp URP shadow reception.
/// </summary>
public class MapTileGroundBuilder : MonoBehaviour
{
    public const string StyleCleanMap = "CleanMap";
    public const string StyleSatellite = "Satellite";
    public const string StyleClayOnly = "ClayOnly";

    public static readonly string[] SupportedStyles = { StyleCleanMap, StyleSatellite, StyleClayOnly };

    const float GroundY = 0.01f;
    const int GridHalfExtent = 2; // 5x5 grid: -2..+2
    const int GridSize = GridHalfExtent * 2 + 1;
    const int TilePixelSize = 256;
    const int MaxConcurrentRequests = 5;
    const int RequestTimeoutSeconds = 10;
    const int ClayDiscSegments = 64;
    const string UserAgentHeader = "InteriorPrototypeUnity/1.0";

    static readonly Color MatteClayColor = new Color(0xE2 / 255f, 0xDF / 255f, 0xD7 / 255f, 1f);
    static readonly Color32 MatteClayColor32 = new Color32(0xE2, 0xDF, 0xD7, 0xFF);

    static readonly int BaseMapId = Shader.PropertyToID("_BaseMap");
    static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
    static readonly int SmoothnessId = Shader.PropertyToID("_Smoothness");
    static readonly int MetallicId = Shader.PropertyToID("_Metallic");

    public string CurrentStyle { get; private set; } = StyleCleanMap;
    public bool IsLoading { get; private set; }

    GameObject groundObject;
    Mesh groundMesh;
    Material groundMaterial;
    Texture2D stitchedTexture;
    Coroutine activeCoroutine;
    int buildGeneration;

    struct TileSlot
    {
        public int GridCol; // 0 = Westmost, 4 = Eastmost
        public int GridRow; // 0 = Southmost, 4 = Northmost
        public int TileX;
        public int TileY;
        public string CachePath;
        public string Url;
    }

    void OnDestroy()
    {
        ClearGround();
    }

    public void BuildGround(
        Transform parentRoot,
        double originLat,
        double originLon,
        float radiusMeters,
        string style,
        Action<string> onComplete = null)
    {
        string normalizedStyle = NormalizeStyle(style);
        CurrentStyle = normalizedStyle;
        float clampedRadius = float.IsFinite(radiusMeters) ? Mathf.Clamp(radiusMeters, 50f, 1000f) : 250f;
        Transform targetParent = parentRoot != null ? parentRoot : transform;

        StopActiveLoad();
        int generation = ++buildGeneration;

        if (string.Equals(normalizedStyle, StyleClayOnly, StringComparison.Ordinal))
        {
            IsLoading = false;
            BuildClayDisc(targetParent, clampedRadius);
            onComplete?.Invoke(CurrentStyle);
            return;
        }

        // Place matte clay disc immediately so ground receives shadows while tiles load.
        BuildClayDisc(targetParent, clampedRadius);

        if (!Application.isPlaying || !isActiveAndEnabled)
        {
            // Synchronous fallback (cache-only) when coroutines cannot tick (e.g. Edit Mode or inactive GO).
            BuildTilesSynchronouslyFromCache(targetParent, originLat, originLon, clampedRadius, normalizedStyle);
            IsLoading = false;
            onComplete?.Invoke(CurrentStyle);
            return;
        }

        IsLoading = true;
        activeCoroutine = StartCoroutine(BuildTilesCoroutine(
            generation,
            targetParent,
            originLat,
            originLon,
            clampedRadius,
            normalizedStyle,
            onComplete));
    }

    public void ClearGround()
    {
        buildGeneration++;
        StopActiveLoad();
        IsLoading = false;
        DestroyVisuals();
    }

    void StopActiveLoad()
    {
        if (activeCoroutine != null)
        {
            StopCoroutine(activeCoroutine);
            activeCoroutine = null;
        }
    }

    void DestroyVisuals()
    {
        if (groundObject != null)
        {
            SafeDestroy(groundObject);
            groundObject = null;
        }

        if (groundMesh != null)
        {
            SafeDestroy(groundMesh);
            groundMesh = null;
        }

        if (groundMaterial != null)
        {
            SafeDestroy(groundMaterial);
            groundMaterial = null;
        }

        if (stitchedTexture != null)
        {
            SafeDestroy(stitchedTexture);
            stitchedTexture = null;
        }
    }

    IEnumerator BuildTilesCoroutine(
        int generation,
        Transform parentRoot,
        double originLat,
        double originLon,
        float radiusMeters,
        string style,
        Action<string> onComplete)
    {
        int zoom = radiusMeters >= 200f ? 17 : 18;
        List<TileSlot> slots = BuildTileGrid(originLat, originLon, zoom, style, out Rect unionRect);

        int stitchedSize = GridSize * TilePixelSize;
        Color32[] stitchedPixels = CreateFilledBuffer(stitchedSize * stitchedSize, MatteClayColor32);
        var pendingDownloads = new List<TileSlot>();

        Texture2D decodeTex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
        UnityWebRequest[] activeRequests = null;
        try
        {
            for (int i = 0; i < slots.Count; i++)
            {
                TileSlot slot = slots[i];
                if (TryLoadCachedTile(slot.CachePath, decodeTex))
                {
                    BlitTileIntoStitched(decodeTex, stitchedPixels, stitchedSize, slot.GridCol, slot.GridRow);
                }
                else
                {
                    pendingDownloads.Add(slot);
                }
            }

            // Download missing tiles in small polite parallel batches.
            int nextIndex = 0;
            while (nextIndex < pendingDownloads.Count)
            {
                if (generation != buildGeneration)
                {
                    yield break;
                }

                int batchCount = Mathf.Min(MaxConcurrentRequests, pendingDownloads.Count - nextIndex);
                activeRequests = new UnityWebRequest[batchCount];
                var ops = new UnityWebRequestAsyncOperation[batchCount];
                var batchSlots = new TileSlot[batchCount];

                for (int b = 0; b < batchCount; b++)
                {
                    TileSlot slot = pendingDownloads[nextIndex + b];
                    batchSlots[b] = slot;

                    UnityWebRequest req = UnityWebRequest.Get(slot.Url);
                    req.SetRequestHeader("User-Agent", UserAgentHeader);
                    req.timeout = RequestTimeoutSeconds;
                    activeRequests[b] = req;
                    ops[b] = req.SendWebRequest();
                }

                nextIndex += batchCount;

                while (true)
                {
                    if (generation != buildGeneration)
                    {
                        yield break;
                    }

                    bool allDone = true;
                    for (int b = 0; b < batchCount; b++)
                    {
                        if (!ops[b].isDone)
                        {
                            allDone = false;
                            break;
                        }
                    }

                    if (allDone)
                    {
                        break;
                    }

                    yield return null;
                }

                for (int b = 0; b < batchCount; b++)
                {
                    UnityWebRequest req = activeRequests[b];
                    TileSlot slot = batchSlots[b];

                    if (req != null &&
                        req.result == UnityWebRequest.Result.Success &&
                        req.downloadHandler != null &&
                        req.downloadHandler.data != null &&
                        req.downloadHandler.data.Length > 0)
                    {
                        byte[] bytes = req.downloadHandler.data;
                        TryWriteCacheFile(slot.CachePath, bytes);

                        if (ImageConversion.LoadImage(decodeTex, bytes, false))
                        {
                            BlitTileIntoStitched(decodeTex, stitchedPixels, stitchedSize, slot.GridCol, slot.GridRow);
                        }
                    }

                    req?.Dispose();
                    activeRequests[b] = null;
                }

                activeRequests = null;
            }
        }
        finally
        {
            DisposeRequests(activeRequests);
            SafeDestroy(decodeTex);
        }

        if (generation != buildGeneration || parentRoot == null)
        {
            if (generation == buildGeneration)
            {
                activeCoroutine = null;
                IsLoading = false;
            }
            yield break;
        }

        ApplyRadialHorizonFade(stitchedPixels, stitchedSize, unionRect, radiusMeters);
        BuildTexturedQuad(parentRoot, unionRect, stitchedPixels, stitchedSize, style);

        activeCoroutine = null;
        IsLoading = false;
        onComplete?.Invoke(CurrentStyle);
    }

    void BuildTilesSynchronouslyFromCache(
        Transform parentRoot,
        double originLat,
        double originLon,
        float radiusMeters,
        string style)
    {
        int zoom = radiusMeters >= 200f ? 17 : 18;
        List<TileSlot> slots = BuildTileGrid(originLat, originLon, zoom, style, out Rect unionRect);

        int stitchedSize = GridSize * TilePixelSize;
        Color32[] stitchedPixels = CreateFilledBuffer(stitchedSize * stitchedSize, MatteClayColor32);

        Texture2D decodeTex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
        bool anyCached = false;
        try
        {
            for (int i = 0; i < slots.Count; i++)
            {
                if (TryLoadCachedTile(slots[i].CachePath, decodeTex))
                {
                    BlitTileIntoStitched(decodeTex, stitchedPixels, stitchedSize, slots[i].GridCol, slots[i].GridRow);
                    anyCached = true;
                }
            }
        }
        finally
        {
            SafeDestroy(decodeTex);
        }

        if (!anyCached)
        {
            return;
        }

        ApplyRadialHorizonFade(stitchedPixels, stitchedSize, unionRect, radiusMeters);
        BuildTexturedQuad(parentRoot, unionRect, stitchedPixels, stitchedSize, style);
    }

    List<TileSlot> BuildTileGrid(
        double originLat,
        double originLon,
        int zoom,
        string style,
        out Rect unionRect)
    {
        (int centerX, int centerY) = GeoMath.LatLonToTileXY(originLat, originLon, zoom);
        int maxTiles = 1 << zoom;
        string cacheDir = Path.Combine(Application.persistentDataPath, "GeoCache", "Tiles", style);

        var slots = new List<TileSlot>(GridSize * GridSize);
        float minX = float.PositiveInfinity;
        float minZ = float.PositiveInfinity;
        float maxX = float.NegativeInfinity;
        float maxZ = float.NegativeInfinity;

        for (int dy = -GridHalfExtent; dy <= GridHalfExtent; dy++)
        {
            int tileY = Mathf.Clamp(centerY + dy, 0, maxTiles - 1);
            // Slippy Y increases southward; Unity texture row 0 is southmost (dy = +GridHalfExtent).
            int gridRow = GridHalfExtent - dy;

            for (int dx = -GridHalfExtent; dx <= GridHalfExtent; dx++)
            {
                int tileX = ((centerX + dx) % maxTiles + maxTiles) % maxTiles;
                int gridCol = dx + GridHalfExtent;

                Rect tileRect = GeoMath.TileBoundsToLocalRect(tileX, tileY, zoom, originLat, originLon);
                if (tileRect.xMin < minX) minX = tileRect.xMin;
                if (tileRect.yMin < minZ) minZ = tileRect.yMin;
                if (tileRect.xMax > maxX) maxX = tileRect.xMax;
                if (tileRect.yMax > maxZ) maxZ = tileRect.yMax;

                slots.Add(new TileSlot
                {
                    GridCol = gridCol,
                    GridRow = gridRow,
                    TileX = tileX,
                    TileY = tileY,
                    CachePath = Path.Combine(cacheDir, $"{zoom}_{tileX}_{tileY}.png"),
                    Url = BuildTileUrl(style, zoom, tileX, tileY)
                });
            }
        }

        unionRect = Rect.MinMaxRect(minX, minZ, maxX, maxZ);
        return slots;
    }

    void BuildTexturedQuad(
        Transform parentRoot,
        Rect unionRect,
        Color32[] pixels,
        int texSize,
        string style)
    {
        DestroyVisuals();

        stitchedTexture = new Texture2D(texSize, texSize, TextureFormat.RGBA32, true)
        {
            name = $"MapTileGround_{style}",
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Bilinear,
            anisoLevel = 8
        };
        stitchedTexture.SetPixels32(pixels);
        stitchedTexture.Apply(updateMipmaps: true, makeNoLongerReadable: true);

        groundMesh = CreateQuadMesh(unionRect, GroundY);
        groundMaterial = CreateUrpLitMaterial(Color.white, stitchedTexture);
        groundObject = CreateGroundObject(parentRoot, $"GeoMapGround_{style}", groundMesh, groundMaterial);
    }

    void BuildClayDisc(Transform parentRoot, float radiusMeters)
    {
        DestroyVisuals();

        groundMesh = CreateDiscMesh(radiusMeters, GroundY, ClayDiscSegments);
        groundMaterial = CreateUrpLitMaterial(MatteClayColor, null);
        groundObject = CreateGroundObject(parentRoot, "GeoMapGround_ClayOnly", groundMesh, groundMaterial);
    }

    static GameObject CreateGroundObject(Transform parentRoot, string name, Mesh mesh, Material material)
    {
        var go = new GameObject(name);
        if (parentRoot != null)
        {
            go.transform.SetParent(parentRoot, false);
        }
        go.transform.localPosition = Vector3.zero;
        go.transform.localRotation = Quaternion.identity;
        go.transform.localScale = Vector3.one;

        var mf = go.AddComponent<MeshFilter>();
        mf.sharedMesh = mesh;

        var mr = go.AddComponent<MeshRenderer>();
        mr.sharedMaterial = material;
        mr.shadowCastingMode = ShadowCastingMode.Off;
        mr.receiveShadows = true;

        return go;
    }

    static Mesh CreateQuadMesh(Rect rect, float y)
    {
        var mesh = new Mesh { name = "GeoMapGroundQuad" };
        mesh.vertices = new[]
        {
            new Vector3(rect.xMin, y, rect.yMin),
            new Vector3(rect.xMin, y, rect.yMax),
            new Vector3(rect.xMax, y, rect.yMax),
            new Vector3(rect.xMax, y, rect.yMin)
        };
        mesh.normals = new[]
        {
            Vector3.up,
            Vector3.up,
            Vector3.up,
            Vector3.up
        };
        mesh.uv = new[]
        {
            new Vector2(0f, 0f),
            new Vector2(0f, 1f),
            new Vector2(1f, 1f),
            new Vector2(1f, 0f)
        };
        mesh.triangles = new[] { 0, 1, 2, 0, 2, 3 };
        mesh.RecalculateBounds();
        return mesh;
    }

    static Mesh CreateDiscMesh(float radius, float y, int segments)
    {
        var mesh = new Mesh { name = "GeoMapGroundClayDisc" };
        var verts = new Vector3[segments + 1];
        var normals = new Vector3[segments + 1];
        var uvs = new Vector2[segments + 1];
        var tris = new int[segments * 3];

        verts[0] = new Vector3(0f, y, 0f);
        normals[0] = Vector3.up;
        uvs[0] = new Vector2(0.5f, 0.5f);

        float step = Mathf.PI * 2f / segments;
        for (int i = 0; i < segments; i++)
        {
            // Clockwise angle from +Z so triangle (0, i+1, next) faces +Y in Unity's left-handed coords.
            float angle = i * step;
            float sin = Mathf.Sin(angle);
            float cos = Mathf.Cos(angle);

            verts[i + 1] = new Vector3(sin * radius, y, cos * radius);
            normals[i + 1] = Vector3.up;
            uvs[i + 1] = new Vector2(0.5f + sin * 0.5f, 0.5f + cos * 0.5f);

            int next = (i + 1) % segments + 1;
            int ti = i * 3;
            tris[ti] = 0;
            tris[ti + 1] = i + 1;
            tris[ti + 2] = next;
        }

        mesh.vertices = verts;
        mesh.normals = normals;
        mesh.uv = uvs;
        mesh.triangles = tris;
        mesh.RecalculateBounds();
        return mesh;
    }

    static Material CreateUrpLitMaterial(Color baseColor, Texture2D baseMap)
    {
        Shader shader = Shader.Find("Universal Render Pipeline/Lit");
        if (shader == null)
        {
            shader = Shader.Find("Standard");
        }

        var mat = new Material(shader)
        {
            name = baseMap != null ? $"Mat_{baseMap.name}" : "Mat_GeoMapGroundClay"
        };

        if (mat.HasProperty(BaseColorId)) mat.SetColor(BaseColorId, baseColor);
        mat.color = baseColor;

        if (baseMap != null)
        {
            if (mat.HasProperty(BaseMapId)) mat.SetTexture(BaseMapId, baseMap);
            mat.mainTexture = baseMap;
        }

        if (mat.HasProperty(SmoothnessId)) mat.SetFloat(SmoothnessId, 0.08f);
        if (mat.HasProperty(MetallicId)) mat.SetFloat(MetallicId, 0f);
        return mat;
    }

    static void ApplyRadialHorizonFade(Color32[] pixels, int texSize, Rect unionRect, float radiusMeters)
    {
        float outerRadius = Mathf.Max(radiusMeters, 10f);
        float innerRadius = outerRadius * 0.88f;
        float invFadeBand = 1f / Mathf.Max(outerRadius - innerRadius, 0.001f);
        float invSize = 1f / texSize;

        byte clayR = MatteClayColor32.r;
        byte clayG = MatteClayColor32.g;
        byte clayB = MatteClayColor32.b;

        for (int py = 0; py < texSize; py++)
        {
            float v = (py + 0.5f) * invSize;
            float localZ = Mathf.Lerp(unionRect.yMin, unionRect.yMax, v);
            float z2 = localZ * localZ;
            int rowOffset = py * texSize;

            for (int px = 0; px < texSize; px++)
            {
                float u = (px + 0.5f) * invSize;
                float localX = Mathf.Lerp(unionRect.xMin, unionRect.xMax, u);
                float dist = Mathf.Sqrt(localX * localX + z2);

                if (dist <= innerRadius)
                {
                    continue;
                }

                int idx = rowOffset + px;
                if (dist >= outerRadius)
                {
                    pixels[idx] = MatteClayColor32;
                }
                else
                {
                    float t = (dist - innerRadius) * invFadeBand;
                    t = t * t * (3f - 2f * t); // Smoothstep

                    Color32 src = pixels[idx];
                    pixels[idx] = new Color32(
                        (byte)Mathf.RoundToInt(src.r + (clayR - src.r) * t),
                        (byte)Mathf.RoundToInt(src.g + (clayG - src.g) * t),
                        (byte)Mathf.RoundToInt(src.b + (clayB - src.b) * t),
                        255);
                }
            }
        }
    }

    static void BlitTileIntoStitched(
        Texture2D tileTex,
        Color32[] stitched,
        int stitchedSize,
        int gridCol,
        int gridRow)
    {
        int srcW = tileTex.width;
        int srcH = tileTex.height;
        if (srcW <= 0 || srcH <= 0)
        {
            return;
        }

        Color32[] srcPixels = tileTex.GetPixels32();
        int dstOffsetX = gridCol * TilePixelSize;
        int dstOffsetY = gridRow * TilePixelSize;

        if (srcW == TilePixelSize && srcH == TilePixelSize)
        {
            for (int y = 0; y < TilePixelSize; y++)
            {
                int srcRowStart = y * TilePixelSize;
                int dstRowStart = (dstOffsetY + y) * stitchedSize + dstOffsetX;
                Array.Copy(srcPixels, srcRowStart, stitched, dstRowStart, TilePixelSize);
            }
        }
        else
        {
            for (int y = 0; y < TilePixelSize; y++)
            {
                int sy = Mathf.Clamp((int)((y + 0.5f) * srcH / TilePixelSize), 0, srcH - 1);
                int srcRowStart = sy * srcW;
                int dstRowStart = (dstOffsetY + y) * stitchedSize + dstOffsetX;

                for (int x = 0; x < TilePixelSize; x++)
                {
                    int sx = Mathf.Clamp((int)((x + 0.5f) * srcW / TilePixelSize), 0, srcW - 1);
                    stitched[dstRowStart + x] = srcPixels[srcRowStart + sx];
                }
            }
        }
    }

    static bool TryLoadCachedTile(string cachePath, Texture2D decodeTex)
    {
        if (string.IsNullOrEmpty(cachePath) || !File.Exists(cachePath))
        {
            return false;
        }

        try
        {
            byte[] bytes = File.ReadAllBytes(cachePath);
            if (bytes == null || bytes.Length == 0)
            {
                return false;
            }
            return ImageConversion.LoadImage(decodeTex, bytes, false);
        }
        catch
        {
            return false;
        }
    }

    static void TryWriteCacheFile(string cachePath, byte[] bytes)
    {
        if (string.IsNullOrEmpty(cachePath) || bytes == null || bytes.Length == 0)
        {
            return;
        }

        try
        {
            string dir = Path.GetDirectoryName(cachePath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }
            File.WriteAllBytes(cachePath, bytes);
        }
        catch
        {
            // Ignore disk cache write failures silently so offline/restricted environments remain clean.
        }
    }

    static string BuildTileUrl(string style, int zoom, int tileX, int tileY)
    {
        if (string.Equals(style, StyleSatellite, StringComparison.Ordinal))
        {
            return $"https://server.arcgisonline.com/ArcGIS/rest/services/World_Imagery/MapServer/tile/{zoom}/{tileY}/{tileX}";
        }

        return $"https://basemaps.cartocdn.com/light_all/{zoom}/{tileX}/{tileY}.png";
    }

    static string NormalizeStyle(string style)
    {
        if (string.IsNullOrWhiteSpace(style))
        {
            return StyleCleanMap;
        }

        string trimmed = style.Trim();
        for (int i = 0; i < SupportedStyles.Length; i++)
        {
            if (string.Equals(SupportedStyles[i], trimmed, StringComparison.OrdinalIgnoreCase))
            {
                return SupportedStyles[i];
            }
        }

        return StyleCleanMap;
    }

    static Color32[] CreateFilledBuffer(int length, Color32 fill)
    {
        var buffer = new Color32[length];
        for (int i = 0; i < length; i++)
        {
            buffer[i] = fill;
        }
        return buffer;
    }

    static void DisposeRequests(UnityWebRequest[] requests)
    {
        if (requests == null) return;
        for (int i = 0; i < requests.Length; i++)
        {
            requests[i]?.Dispose();
        }
    }

    static void SafeDestroy(UnityEngine.Object obj)
    {
        if (obj == null) return;
        if (Application.isPlaying)
        {
            Destroy(obj);
        }
        else
        {
            DestroyImmediate(obj);
        }
    }
}
