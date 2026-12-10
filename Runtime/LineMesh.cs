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
    // far more than writing into it. A buffer that grows gets 1.25 times the room asked for.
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
        public void SetCutVertices(NativeArray<LineVertex> line, NativeArray<LineVertex> cut)
        {
            if (cut.Length == 0)
            {
                return;
            }
            if (Allocate(line.Length + cut.Length))
            {
                mesh.SetVertexBufferData(line, 0, 0, line.Length, 0, UpdateFlags);
            }
            mesh.SetVertexBufferData(cut, 0, line.Length, cut.Length, 0, UpdateFlags);
        }

        public void SetIndices(NativeArray<int> indices, int vertexCount, Bounds bounds)
        {
            int count = indices.Length;
            if (count > indicesAllocated)
            {
                indicesAllocated = indicesAllocated == 0 ? count : count + count / 4;
                mesh.SetIndexBufferParams(indicesAllocated, indexFormat);
                mesh.subMeshCount = 1;
            }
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
            mesh.SetSubMesh(0, new SubMeshDescriptor(0, count) { bounds = bounds, vertexCount = vertexCount }, UpdateFlags);
            mesh.bounds = bounds;
        }

        bool Allocate(int count)
        {
            if (count <= allocated)
            {
                return false;
            }
            allocated = allocated == 0 ? count : Mathf.Max(count, Mathf.Min(count + count / 4, ushort.MaxValue));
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
