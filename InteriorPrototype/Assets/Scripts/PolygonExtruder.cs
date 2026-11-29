using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Pure static 2D polygon cleaning, ear-clipping triangulation, and procedural 3D mesh builders
/// for extruded buildings, flat parks/water areas, and road ribbons.
/// </summary>
public static class PolygonExtruder
{
    private const float CollinearSinThreshold = 1e-3f;
    private const float MaxRoadMiterScale = 2.5f;

    /// <summary>
    /// Cleans a raw 2D XZ polygon: removes non-finite points, duplicate closing vertex,
    /// near-zero segments, and collinear vertices, then normalizes winding to CCW (SignedArea2D > 0).
    /// </summary>
    public static List<Vector2> CleanPolygon(IReadOnlyList<Vector2> rawPoints, float minSegmentLength = 0.15f)
    {
        var result = new List<Vector2>();
        if (rawPoints == null || rawPoints.Count < 3)
            return result;

        float minSegSq = Mathf.Max(1e-6f, minSegmentLength * minSegmentLength);

        // 1. Copy finite points, skipping consecutive near-duplicates
        for (int i = 0; i < rawPoints.Count; i++)
        {
            Vector2 p = rawPoints[i];
            if (!IsFinite(p))
                continue;

            if (result.Count == 0 || (p - result[result.Count - 1]).sqrMagnitude >= minSegSq)
                result.Add(p);
        }

        // 2. Remove duplicate closing vertex (wrap-around)
        while (result.Count > 1 && (result[result.Count - 1] - result[0]).sqrMagnitude < minSegSq)
            result.RemoveAt(result.Count - 1);

        if (result.Count < 3)
        {
            result.Clear();
            return result;
        }

        // 3. Iteratively remove collinear or spike vertices and any newly formed short segments
        bool changed = true;
        int guard = 0;
        while (changed && result.Count >= 3 && guard < 16)
        {
            changed = false;
            guard++;

            for (int i = result.Count - 1; i >= 0 && result.Count >= 3; i--)
            {
                int count = result.Count;
                Vector2 prev = result[(i - 1 + count) % count];
                Vector2 curr = result[i];
                Vector2 next = result[(i + 1) % count];

                Vector2 e1 = curr - prev;
                Vector2 e2 = next - curr;
                float len1Sq = e1.sqrMagnitude;
                float len2Sq = e2.sqrMagnitude;

                if (len1Sq < minSegSq || len2Sq < minSegSq)
                {
                    result.RemoveAt(i);
                    changed = true;
                    continue;
                }

                float cross = Mathf.Abs(Cross2D(e1, e2));
                float denom = Mathf.Sqrt(len1Sq * len2Sq);
                if (denom <= 1e-8f || cross <= CollinearSinThreshold * denom)
                {
                    result.RemoveAt(i);
                    changed = true;
                }
            }
        }

        if (result.Count < 3)
        {
            result.Clear();
            return result;
        }

        // 4. Ensure CCW winding (SignedArea2D > 0)
        float area = GeoMath.SignedArea2D(result);
        if (Mathf.Abs(area) < 1e-5f)
        {
            result.Clear();
            return result;
        }

        if (area < 0f)
            result.Reverse();

        return result;
    }

    /// <summary>
    /// 2D Ear-Clipping triangulator for simple polygons (including concave L/U/T shapes).
    /// Returns 3 * (N - 2) triangle indices in CCW 2D order, with safe fallback for degenerate inputs.
    /// </summary>
    public static int[] Triangulate(IReadOnlyList<Vector2> ccwPoints)
    {
        if (ccwPoints == null || ccwPoints.Count < 3)
            return Array.Empty<int>();

        int n = ccwPoints.Count;
        if (n == 3)
            return new[] { 0, 1, 2 };

        var indices = new List<int>(n);
        bool isCcw = GeoMath.SignedArea2D(ccwPoints) >= 0f;
        if (isCcw)
        {
            for (int i = 0; i < n; i++)
                indices.Add(i);
        }
        else
        {
            for (int i = n - 1; i >= 0; i--)
                indices.Add(i);
        }

        var triangles = new List<int>((n - 2) * 3);
        int maxIterations = n * n + n;
        int iterations = 0;

        while (indices.Count > 3 && iterations < maxIterations)
        {
            iterations++;
            bool earFound = false;
            int count = indices.Count;

            for (int i = 0; i < count; i++)
            {
                int prevIdx = indices[(i - 1 + count) % count];
                int currIdx = indices[i];
                int nextIdx = indices[(i + 1) % count];

                Vector2 a = ccwPoints[prevIdx];
                Vector2 b = ccwPoints[currIdx];
                Vector2 c = ccwPoints[nextIdx];

                if (!IsConvexCCW(a, b, c, 1e-6f))
                    continue;

                if (ContainsAnyOtherVertex(ccwPoints, indices, prevIdx, currIdx, nextIdx, a, b, c))
                    continue;

                triangles.Add(prevIdx);
                triangles.Add(currIdx);
                triangles.Add(nextIdx);
                indices.RemoveAt(i);
                earFound = true;
                break;
            }

            if (earFound)
                continue;

            // Relaxed pass for nearly collinear or grazing vertices
            int bestIndex = -1;
            float bestScore = float.PositiveInfinity;
            for (int i = 0; i < count; i++)
            {
                int prevIdx = indices[(i - 1 + count) % count];
                int currIdx = indices[i];
                int nextIdx = indices[(i + 1) % count];

                Vector2 a = ccwPoints[prevIdx];
                Vector2 b = ccwPoints[currIdx];
                Vector2 c = ccwPoints[nextIdx];

                float cross = Cross2D(b - a, c - a);
                if (cross < -1e-4f)
                    continue;

                if (!ContainsAnyOtherVertex(ccwPoints, indices, prevIdx, currIdx, nextIdx, a, b, c))
                {
                    bestIndex = i;
                    break;
                }

                float absCross = Mathf.Abs(cross);
                if (absCross < bestScore)
                {
                    bestScore = absCross;
                    bestIndex = i;
                }
            }

            if (bestIndex >= 0)
            {
                int prevIdx = indices[(bestIndex - 1 + count) % count];
                int currIdx = indices[bestIndex];
                int nextIdx = indices[(bestIndex + 1) % count];
                triangles.Add(prevIdx);
                triangles.Add(currIdx);
                triangles.Add(nextIdx);
                indices.RemoveAt(bestIndex);
            }
            else
            {
                // Degenerate/self-intersecting fallback: fan remaining indices so output stays valid
                for (int i = 1; i < indices.Count - 1; i++)
                {
                    triangles.Add(indices[0]);
                    triangles.Add(indices[i]);
                    triangles.Add(indices[i + 1]);
                }
                indices.Clear();
                break;
            }
        }

        if (indices.Count == 3)
        {
            triangles.Add(indices[0]);
            triangles.Add(indices[1]);
            triangles.Add(indices[2]);
        }

        return triangles.ToArray();
    }

    /// <summary>
    /// Builds an extruded 3D prism mesh with a flat roof cap (upward normals, uv = xz * 0.1f)
    /// and crisp split-normal side quads (outward normals, u = dist * 0.1f, v = y * 0.1f).
    /// </summary>
    public static Mesh BuildExtrudedPrism(IReadOnlyList<Vector2> footprintXZ, float height, float baseY = 0f)
    {
        List<Vector2> clean = CleanPolygon(footprintXZ);
        if (clean.Count < 3)
            return null;

        int[] roofTris2D = Triangulate(clean);
        if (roofTris2D.Length < 3)
            return null;

        float safeHeight = float.IsNaN(height) || float.IsInfinity(height) ? 3f : Mathf.Max(0.1f, height);
        float safeBaseY = float.IsNaN(baseY) || float.IsInfinity(baseY) ? 0f : baseY;
        float topY = safeBaseY + safeHeight;

        int n = clean.Count;
        int totalVerts = n + n * 4;
        int totalIndices = roofTris2D.Length + n * 6;

        var vertices = new Vector3[totalVerts];
        var normals = new Vector3[totalVerts];
        var uvs = new Vector2[totalVerts];
        var triangles = new int[totalIndices];

        // Roof cap vertices (indices 0..n-1)
        for (int i = 0; i < n; i++)
        {
            Vector2 p = clean[i];
            vertices[i] = new Vector3(p.x, topY, p.y);
            normals[i] = Vector3.up;
            uvs[i] = new Vector2(p.x * 0.1f, p.y * 0.1f);
        }

        // Flip 2D CCW triangles to Unity left-handed CW-from-above (+Y normal)
        int triCursor = 0;
        for (int i = 0; i < roofTris2D.Length; i += 3)
        {
            triangles[triCursor++] = roofTris2D[i];
            triangles[triCursor++] = roofTris2D[i + 2];
            triangles[triCursor++] = roofTris2D[i + 1];
        }

        // Split-normal side wall quads
        int vertCursor = n;
        float dist = 0f;
        for (int i = 0; i < n; i++)
        {
            Vector2 p0 = clean[i];
            Vector2 p1 = clean[(i + 1) % n];
            Vector2 edge = p1 - p0;
            float segLen = edge.magnitude;

            Vector3 outward = segLen > 1e-6f
                ? new Vector3(edge.y / segLen, 0f, -edge.x / segLen)
                : Vector3.forward;

            float u0 = dist * 0.1f;
            float u1 = (dist + segLen) * 0.1f;
            float v0 = safeBaseY * 0.1f;
            float v1 = topY * 0.1f;

            int b0 = vertCursor;
            int b1 = vertCursor + 1;
            int t1 = vertCursor + 2;
            int t0 = vertCursor + 3;

            vertices[b0] = new Vector3(p0.x, safeBaseY, p0.y);
            vertices[b1] = new Vector3(p1.x, safeBaseY, p1.y);
            vertices[t1] = new Vector3(p1.x, topY, p1.y);
            vertices[t0] = new Vector3(p0.x, topY, p0.y);

            normals[b0] = outward;
            normals[b1] = outward;
            normals[t1] = outward;
            normals[t0] = outward;

            uvs[b0] = new Vector2(u0, v0);
            uvs[b1] = new Vector2(u1, v0);
            uvs[t1] = new Vector2(u1, v1);
            uvs[t0] = new Vector2(u0, v1);

            triangles[triCursor++] = b0;
            triangles[triCursor++] = t0;
            triangles[triCursor++] = t1;

            triangles[triCursor++] = b0;
            triangles[triCursor++] = t1;
            triangles[triCursor++] = b1;

            vertCursor += 4;
            dist += segLen;
        }

        var mesh = new Mesh
        {
            name = "ExtrudedPrism",
            indexFormat = totalVerts > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16
        };
        mesh.vertices = vertices;
        mesh.normals = normals;
        mesh.uv = uvs;
        mesh.triangles = triangles;
        mesh.RecalculateBounds();
        return mesh;
    }

    /// <summary>
    /// Builds an upward-facing flat triangulated polygon mesh at y = yOffset (for parks, water, plazas).
    /// </summary>
    public static Mesh BuildFlatAreaMesh(IReadOnlyList<Vector2> polyXZ, float yOffset = 0.05f)
    {
        List<Vector2> clean = CleanPolygon(polyXZ);
        if (clean.Count < 3)
            return null;

        int[] tris2D = Triangulate(clean);
        if (tris2D.Length < 3)
            return null;

        float safeY = float.IsNaN(yOffset) || float.IsInfinity(yOffset) ? 0.05f : yOffset;
        int n = clean.Count;

        var vertices = new Vector3[n];
        var normals = new Vector3[n];
        var uvs = new Vector2[n];
        var triangles = new int[tris2D.Length];

        for (int i = 0; i < n; i++)
        {
            Vector2 p = clean[i];
            vertices[i] = new Vector3(p.x, safeY, p.y);
            normals[i] = Vector3.up;
            uvs[i] = new Vector2(p.x * 0.1f, p.y * 0.1f);
        }

        for (int i = 0; i < tris2D.Length; i += 3)
        {
            triangles[i] = tris2D[i];
            triangles[i + 1] = tris2D[i + 2];
            triangles[i + 2] = tris2D[i + 1];
        }

        var mesh = new Mesh
        {
            name = "FlatAreaMesh",
            indexFormat = n > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16
        };
        mesh.vertices = vertices;
        mesh.normals = normals;
        mesh.uv = uvs;
        mesh.triangles = triangles;
        mesh.RecalculateBounds();
        return mesh;
    }

    /// <summary>
    /// Builds an upward-facing miter-clamped quad ribbon along an XZ polyline (for roads and walkways).
    /// </summary>
    public static Mesh BuildRoadRibbonMesh(IReadOnlyList<Vector2> polylineXZ, float width, float yOffset = 0.03f)
    {
        if (polylineXZ == null || polylineXZ.Count < 2 || width <= 0.01f ||
            float.IsNaN(width) || float.IsInfinity(width))
        {
            return null;
        }

        var pts = new List<Vector2>(polylineXZ.Count);
        for (int i = 0; i < polylineXZ.Count; i++)
        {
            Vector2 p = polylineXZ[i];
            if (!IsFinite(p))
                continue;

            if (pts.Count == 0 || (p - pts[pts.Count - 1]).sqrMagnitude >= 0.0025f)
                pts.Add(p);
        }

        if (pts.Count < 2)
            return null;

        float safeY = float.IsNaN(yOffset) || float.IsInfinity(yOffset) ? 0.03f : yOffset;
        float halfWidth = width * 0.5f;
        int n = pts.Count;

        var vertices = new Vector3[n * 2];
        var normals = new Vector3[n * 2];
        var uvs = new Vector2[n * 2];
        var triangles = new int[(n - 1) * 6];

        float dist = 0f;
        for (int i = 0; i < n; i++)
        {
            if (i > 0)
                dist += (pts[i] - pts[i - 1]).magnitude;

            Vector2 offset;
            if (i == 0)
            {
                Vector2 dir = (pts[1] - pts[0]).normalized;
                offset = new Vector2(-dir.y, dir.x) * halfWidth;
            }
            else if (i == n - 1)
            {
                Vector2 dir = (pts[n - 1] - pts[n - 2]).normalized;
                offset = new Vector2(-dir.y, dir.x) * halfWidth;
            }
            else
            {
                Vector2 dirIn = (pts[i] - pts[i - 1]).normalized;
                Vector2 dirOut = (pts[i + 1] - pts[i]).normalized;
                Vector2 leftIn = new Vector2(-dirIn.y, dirIn.x);
                Vector2 leftOut = new Vector2(-dirOut.y, dirOut.x);

                Vector2 miter = leftIn + leftOut;
                if (miter.sqrMagnitude < 1e-4f)
                {
                    offset = leftOut * halfWidth;
                }
                else
                {
                    miter.Normalize();
                    float denom = Vector2.Dot(miter, leftOut);
                    float scale = denom > 0.1f ? Mathf.Min(1f / denom, MaxRoadMiterScale) : MaxRoadMiterScale;
                    offset = miter * (halfWidth * scale);
                }
            }

            Vector2 leftPt = pts[i] + offset;
            Vector2 rightPt = pts[i] - offset;

            int leftIdx = i * 2;
            int rightIdx = leftIdx + 1;

            vertices[leftIdx] = new Vector3(leftPt.x, safeY, leftPt.y);
            vertices[rightIdx] = new Vector3(rightPt.x, safeY, rightPt.y);

            normals[leftIdx] = Vector3.up;
            normals[rightIdx] = Vector3.up;

            uvs[leftIdx] = new Vector2(0f, dist * 0.1f);
            uvs[rightIdx] = new Vector2(width * 0.1f, dist * 0.1f);
        }

        int triCursor = 0;
        for (int i = 0; i < n - 1; i++)
        {
            int l0 = i * 2;
            int r0 = l0 + 1;
            int l1 = l0 + 2;
            int r1 = l0 + 3;

            triangles[triCursor++] = l0;
            triangles[triCursor++] = l1;
            triangles[triCursor++] = r1;

            triangles[triCursor++] = l0;
            triangles[triCursor++] = r1;
            triangles[triCursor++] = r0;
        }

        var mesh = new Mesh
        {
            name = "RoadRibbonMesh",
            indexFormat = vertices.Length > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16
        };
        mesh.vertices = vertices;
        mesh.normals = normals;
        mesh.uv = uvs;
        mesh.triangles = triangles;
        mesh.RecalculateBounds();
        return mesh;
    }

    private static bool IsFinite(Vector2 p)
    {
        return !float.IsNaN(p.x) && !float.IsInfinity(p.x) &&
               !float.IsNaN(p.y) && !float.IsInfinity(p.y);
    }

    private static float Cross2D(Vector2 a, Vector2 b)
    {
        return a.x * b.y - a.y * b.x;
    }

    private static bool IsConvexCCW(Vector2 a, Vector2 b, Vector2 c, float epsilon)
    {
        return Cross2D(b - a, c - a) > epsilon;
    }

    private static bool ContainsAnyOtherVertex(
        IReadOnlyList<Vector2> pts,
        List<int> activeIndices,
        int prevIdx,
        int currIdx,
        int nextIdx,
        Vector2 a,
        Vector2 b,
        Vector2 c)
    {
        for (int j = 0; j < activeIndices.Count; j++)
        {
            int idx = activeIndices[j];
            if (idx == prevIdx || idx == currIdx || idx == nextIdx)
                continue;

            Vector2 p = pts[idx];
            // Ignore coincident duplicate vertices
            if ((p - a).sqrMagnitude < 1e-8f ||
                (p - b).sqrMagnitude < 1e-8f ||
                (p - c).sqrMagnitude < 1e-8f)
            {
                continue;
            }

            if (PointInTriangleCCW(p, a, b, c))
                return true;
        }

        return false;
    }

    private static bool PointInTriangleCCW(Vector2 p, Vector2 a, Vector2 b, Vector2 c)
    {
        const float eps = -1e-5f;
        float c1 = Cross2D(b - a, p - a);
        float c2 = Cross2D(c - b, p - b);
        float c3 = Cross2D(a - c, p - c);
        return c1 >= eps && c2 >= eps && c3 >= eps;
    }
}
