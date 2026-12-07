using System.Collections.Generic;
using UnityEngine;

namespace NEKOLOGICAL.nLineRenderer
{
    internal class LineMeshBuilder
    {
        const float Width = 1f;
        const float Half = Width * 0.5f;
        const float MiterLimit = 3f;
        const float ArcStep = 15f;

        readonly List<Vector3> vertices = new();
        readonly List<Vector3> normals = new();
        readonly List<Vector2> uvs = new();
        readonly List<int> triangles = new();

        public void Build(Vector3[] positions, Mesh mesh)
        {
            mesh.Clear();
            if (positions.Length < 2)
            {
                return;
            }

            vertices.Clear();
            normals.Clear();
            uvs.Clear();
            triangles.Clear();

            int last = positions.Length - 1;
            int previousRight = 0;
            int previousLeft = 0;
            float distance = 0f;
            for (int i = 0; i <= last; i++)
            {
                Vector3 position = positions[i];
                if (i > 0)
                {
                    distance += Vector3.Distance(positions[i - 1], position);
                }

                var (inRight, inLeft, outRight, outLeft) = i == 0 ? AddEnd(position, positions[1] - position, distance)
                    : i == last ? AddEnd(position, position - positions[i - 1], distance)
                    : AddCorner(positions[i - 1], position, positions[i + 1], distance);

                if (i > 0)
                {
                    AddTriangle(previousRight, previousLeft, inRight);
                    AddTriangle(previousLeft, inLeft, inRight);
                }
                previousRight = outRight;
                previousLeft = outLeft;
            }

            mesh.SetVertices(vertices);
            mesh.SetNormals(normals);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(triangles, 0);
        }

        (int inRight, int inLeft, int outRight, int outLeft) AddEnd(Vector3 position, Vector3 direction, float distance)
        {
            Vector3 right = Vector3.Cross(direction, Vector3.forward).normalized * Half;
            int r = AddVertex(position + right, distance, 0f);
            int l = AddVertex(position - right, distance, 1f);
            return (r, l, r, l);
        }

        (int inRight, int inLeft, int outRight, int outLeft) AddCorner(Vector3 previous, Vector3 position, Vector3 next, float distance)
        {
            Vector3 inDirection = (position - previous).normalized;
            Vector3 outDirection = (next - position).normalized;
            bool turnsLeft = Vector3.Dot(Vector3.Cross(inDirection, outDirection), Vector3.forward) >= 0f;
            float side = turnsLeft ? 1f : -1f;
            Vector3 outerIn = Vector3.Cross(inDirection, Vector3.forward).normalized * side;
            Vector3 outerOut = Vector3.Cross(outDirection, Vector3.forward).normalized * side;

            float angle = Vector3.SignedAngle(outerIn, outerOut, Vector3.forward);
            float scale = Mathf.Min(1f / Mathf.Cos(angle * 0.5f * Mathf.Deg2Rad), MiterLimit);
            Vector3 corner = position - (outerIn + outerOut).normalized * (Half * scale);
            float innerV = turnsLeft ? 1f : 0f;
            // The inner corner sits off the corner point along each segment, so each segment gets its own copy
            // with u measured along that segment; otherwise the whole segment's texture shears.
            int innerIn = AddVertex(corner, distance + Vector3.Dot(corner - position, inDirection), innerV);
            int innerOut = AddVertex(corner, distance + Vector3.Dot(corner - position, outDirection), innerV);
            // The arc fans out from the corner point itself so v grows with the distance from the centerline
            // and the edges keep their thickness around the arc.
            int center = AddVertex(position, distance, 0.5f);

            int steps = Mathf.CeilToInt(Mathf.Abs(angle) / ArcStep);
            int firstArc = vertices.Count;
            for (int k = 0; k <= steps; k++)
            {
                float t = steps == 0 ? 0f : (float)k / steps;
                AddVertex(position + Quaternion.AngleAxis(angle * t, Vector3.forward) * outerIn * Half, distance, turnsLeft ? 0f : 1f);
                if (k > 0)
                {
                    if (turnsLeft)
                    {
                        AddTriangle(center, firstArc + k, firstArc + k - 1);
                    }
                    else
                    {
                        AddTriangle(center, firstArc + k - 1, firstArc + k);
                    }
                }
            }

            int lastArc = firstArc + steps;
            if (turnsLeft)
            {
                AddTriangle(innerIn, center, firstArc);
                AddTriangle(innerOut, lastArc, center);
                return (firstArc, innerIn, lastArc, innerOut);
            }

            AddTriangle(innerIn, firstArc, center);
            AddTriangle(innerOut, center, lastArc);
            return (innerIn, firstArc, innerOut, lastArc);
        }

        int AddVertex(Vector3 vertex, float u, float v)
        {
            vertices.Add(vertex);
            normals.Add(Vector3.back);
            uvs.Add(new Vector2(u, v));
            return vertices.Count - 1;
        }

        void AddTriangle(int a, int b, int c)
        {
            triangles.Add(a);
            triangles.Add(b);
            triangles.Add(c);
        }
    }
}
