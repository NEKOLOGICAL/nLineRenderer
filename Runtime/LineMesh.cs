using System.Collections.Generic;
using System.Runtime.InteropServices;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Rendering;

namespace NEKOLOGICAL.nLineRenderer
{
    [StructLayout(LayoutKind.Sequential)]
    internal struct LineVertex
    {
        public Vector3 position;
        public Vector3 normal;
        public Color color;
        public Vector2 uv;
    }

    // Writes vertices and the triangles to draw into the mesh. The buffers only grow, as reallocating one every frame costs
    // far more than writing into it.
    internal class LineMesh
    {
        const MeshUpdateFlags UpdateFlags = MeshUpdateFlags.DontValidateIndices | MeshUpdateFlags.DontRecalculateBounds;

        static readonly VertexAttributeDescriptor[] Layout =
        {
            new(VertexAttribute.Position),
            new(VertexAttribute.Normal),
            new(VertexAttribute.Color, VertexAttributeFormat.Float32, 4),
            new(VertexAttribute.TexCoord0, VertexAttributeFormat.Float32, 2),
        };

        readonly Mesh mesh;
        readonly List<ushort> shortIndices = new();
        int allocated;
        int indicesAllocated;
        IndexFormat indexFormat;

        public LineMesh(Mesh mesh) => this.mesh = mesh;

        public void Clear()
        {
            mesh.Clear();
            allocated = 0;
            indicesAllocated = 0;
        }

        public void SetVertices(NativeArray<LineVertex> line)
        {
            Allocate(line.Length);
            mesh.SetVertexBufferData(line, 0, 0, line.Length, 0, UpdateFlags);
        }

        // The cut vertices go after the line's own, which are written again only when the buffer had to grow.
        public void SetCutVertices(NativeArray<LineVertex> line, List<LineVertex> cut)
        {
            if (cut.Count == 0)
            {
                return;
            }
            if (Allocate(line.Length + cut.Count))
            {
                mesh.SetVertexBufferData(line, 0, 0, line.Length, 0, UpdateFlags);
            }
            mesh.SetVertexBufferData(cut, 0, line.Length, cut.Count, 0, UpdateFlags);
        }

        public void SetIndices(NativeArray<int> indices, int vertexCount, Bounds bounds)
        {
            int count = indices.Length;
            AllocateIndices(count);
            if (indexFormat == IndexFormat.UInt16)
            {
                shortIndices.Clear();
                foreach (int index in indices)
                {
                    shortIndices.Add((ushort)index);
                }
                mesh.SetIndexBufferData(shortIndices, 0, 0, count, UpdateFlags);
            }
            else
            {
                mesh.SetIndexBufferData(indices, 0, 0, count, UpdateFlags);
            }
            SetSubMesh(count, vertexCount, bounds);
        }

        public void SetIndices(List<int> indices, int vertexCount, Bounds bounds)
        {
            int count = indices.Count;
            AllocateIndices(count);
            if (indexFormat == IndexFormat.UInt16)
            {
                shortIndices.Clear();
                foreach (int index in indices)
                {
                    shortIndices.Add((ushort)index);
                }
                mesh.SetIndexBufferData(shortIndices, 0, 0, count, UpdateFlags);
            }
            else
            {
                mesh.SetIndexBufferData(indices, 0, 0, count, UpdateFlags);
            }
            SetSubMesh(count, vertexCount, bounds);
        }

        void AllocateIndices(int count)
        {
            if (count > indicesAllocated)
            {
                indicesAllocated = Mathf.Max(count, indicesAllocated * 2);
                mesh.SetIndexBufferParams(indicesAllocated, indexFormat);
                mesh.subMeshCount = 1;
            }
        }

        void SetSubMesh(int count, int vertexCount, Bounds bounds)
        {
            mesh.SetSubMesh(0, new SubMeshDescriptor(0, count) { bounds = bounds, vertexCount = vertexCount }, UpdateFlags);
            mesh.bounds = bounds;
        }

        bool Allocate(int count)
        {
            if (count <= allocated)
            {
                return false;
            }
            allocated = Mathf.Max(count, Mathf.Min(allocated * 2, ushort.MaxValue));
            mesh.SetVertexBufferParams(allocated, Layout);
            // 16-bit indices would wrap around past this many vertices.
            IndexFormat format = allocated > ushort.MaxValue ? IndexFormat.UInt32 : IndexFormat.UInt16;
            if (format != indexFormat)
            {
                indexFormat = format;
                indicesAllocated = 0;
            }
            return true;
        }
    }
}
