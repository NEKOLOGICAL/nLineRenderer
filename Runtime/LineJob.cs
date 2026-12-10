using Unity.Collections;
using Unity.Jobs;
using UnityEngine;

namespace NEKOLOGICAL.nLineRenderer
{
    // Builds the whole line's mesh when it changed, sampling the curve again when its points did, and cuts out the part
    // of it to draw unless it is drawn whole.
    internal struct LineJob : IJob
    {
        public LinePath Path;
        public LineMeshBuilder Builder;
        public LineCutter Cutter;
        public bool Build;
        public bool Sample;
        public Vector3 Viewer;
        public bool Orthographic;
        public bool Cut;
        public LineFadeMode Mode;
        public float Start;
        public float End;
        public float FadeIn;
        public float FadeOut;

        public void Execute()
        {
            if (Build)
            {
                if (Sample)
                {
                    Path.Build();
                }
                Path.Face(Viewer, Orthographic);
                Builder.Build(Path);
                Cutter.Reset();
            }
            if (Cut)
            {
                Cutter.Cut(Path, Builder, Mode, Start, End, FadeIn, FadeOut);
            }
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
