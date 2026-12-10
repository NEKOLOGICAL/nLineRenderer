using Unity.Collections;
using Unity.Jobs;
using UnityEngine;

namespace NEKOLOGICAL.nLineRenderer
{
    // Samples the curve when its points changed, faces it and builds the whole line's mesh.
    internal struct LineBuildJob : IJob
    {
        public LinePath Path;
        public LineMeshBuilder Builder;
        public bool Sample;
        public Vector3 Viewer;
        public bool Orthographic;

        public void Execute()
        {
            if (Sample)
            {
                Path.Build();
            }
            Path.Face(Viewer, Orthographic);
            Builder.Build(Path);
        }
    }

    internal static class NativeArrays
    {
        // Arrays only grow, and only between jobs.
        public static void Reserve<T>(ref NativeArray<T> array, int length) where T : struct
        {
            if (array.IsCreated && array.Length >= length)
            {
                return;
            }
            Free(ref array);
            array = new NativeArray<T>(length, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
        }

        public static void Free<T>(ref NativeArray<T> array) where T : struct
        {
            if (array.IsCreated)
            {
                array.Dispose();
            }
        }
    }
}
