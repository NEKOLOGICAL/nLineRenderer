using System;
using System.Collections.Generic;
using UnityEngine;

namespace NEKOLOGICAL.nLineRenderer
{
    [ExecuteAlways]
    [RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
    public class NLineRenderer : MonoBehaviour
    {
        const float Width = 1f;
        const float MiterLimit = 3f;
        const float ArcStep = 15f;

        [SerializeField] Vector3[] positions = { Vector3.zero, Vector3.forward };

        Mesh mesh;
        bool dirty;
        readonly List<Vector3> vertices = new();
        readonly List<Vector3> normals = new();
        readonly List<Vector2> uvs = new();
        readonly List<int> triangles = new();

        public int positionCount
        {
            get => positions.Length;
            set
            {
                Array.Resize(ref positions, value);
                dirty = true;
            }
        }

        public Vector3 GetPosition(int index) => positions[index];

        public void SetPosition(int index, Vector3 position)
        {
            positions[index] = position;
            dirty = true;
        }

        public int GetPositions(Vector3[] positions)
        {
            int count = Math.Min(positions.Length, this.positions.Length);
            Array.Copy(this.positions, positions, count);
            return count;
        }

        public void SetPositions(Vector3[] positions)
        {
            Array.Copy(positions, this.positions, Math.Min(positions.Length, this.positions.Length));
            dirty = true;
        }

        void OnEnable()
        {
            mesh = new Mesh { name = "nLineRenderer", hideFlags = HideFlags.DontSave };
            GetComponent<MeshFilter>().sharedMesh = mesh;
            dirty = true;
        }

        void OnDisable()
        {
            if (Application.isPlaying)
            {
                Destroy(mesh);
            }
            else
            {
                DestroyImmediate(mesh);
            }
        }

        void OnValidate() => dirty = true;

        void LateUpdate()
        {
            if (dirty)
            {
                Rebuild();
            }
        }

        void Rebuild()
        {
            dirty = false;
            mesh.Clear();
            if (positions.Length < 2)
            {
                return;
            }

            vertices.Clear();
            normals.Clear();
            uvs.Clear();
            triangles.Clear();

            const float half = Width * 0.5f;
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
                int inRight, inLeft, outRight, outLeft;

                if (i == 0 || i == last)
                {
                    Vector3 direction = i == 0 ? positions[1] - position : position - positions[i - 1];
                    Vector3 right = Vector3.Cross(direction, Vector3.forward).normalized * half;
                    inRight = outRight = AddVertex(position + right, distance, 0f);
                    inLeft = outLeft = AddVertex(position - right, distance, 1f);
                }
                else
                {
                    Vector3 inDirection = (position - positions[i - 1]).normalized;
                    Vector3 outDirection = (positions[i + 1] - position).normalized;
                    bool turnsLeft = Vector3.Dot(Vector3.Cross(inDirection, outDirection), Vector3.forward) >= 0f;
                    float side = turnsLeft ? 1f : -1f;
                    Vector3 outerIn = Vector3.Cross(inDirection, Vector3.forward).normalized * side;
                    Vector3 outerOut = Vector3.Cross(outDirection, Vector3.forward).normalized * side;

                    float angle = Vector3.SignedAngle(outerIn, outerOut, Vector3.forward);
                    float scale = Mathf.Min(1f / Mathf.Cos(angle * 0.5f * Mathf.Deg2Rad), MiterLimit);
                    Vector3 corner = position - (outerIn + outerOut).normalized * (half * scale);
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
                        AddVertex(position + Quaternion.AngleAxis(angle * t, Vector3.forward) * outerIn * half, distance, turnsLeft ? 0f : 1f);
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
                        inLeft = innerIn;
                        outLeft = innerOut;
                        inRight = firstArc;
                        outRight = lastArc;
                    }
                    else
                    {
                        AddTriangle(innerIn, firstArc, center);
                        AddTriangle(innerOut, center, lastArc);
                        inRight = innerIn;
                        outRight = innerOut;
                        inLeft = firstArc;
                        outLeft = lastArc;
                    }
                }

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

        void OnDrawGizmosSelected()
        {
            Gizmos.matrix = transform.localToWorldMatrix;
            Gizmos.color = Color.cyan;
            for (int i = 1; i < positions.Length; i++)
            {
                Gizmos.DrawLine(positions[i - 1], positions[i]);
            }
        }
    }
}
