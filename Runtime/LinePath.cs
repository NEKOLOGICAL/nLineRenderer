using System;
using Unity.Collections;
using UnityEngine;

namespace NEKOLOGICAL.nLineRenderer
{
    internal struct LinePath : IDisposable
    {
        const float MinStep = 1e-5f;

        public NativeArray<LinePoint> Points;
        public float LengthDivisions;
        // Only these can be corners the mesh rounds; the points a curve is sampled into are not.
        public int LinearPoints;
        public NativeArray<Vector3> Positions;
        // The color on each side of a point; they differ only where the color steps.
        public NativeArray<Color> InColors;
        public NativeArray<Color> OutColors;
        public NativeArray<Vector3> Normals;
        // Whether each point is a sharp corner the mesh may round.
        public NativeArray<bool> Corners;
        public NativeArray<float> Times;
        NativeArray<int> count;
        int added;

        public int Count => count[0];

        // Copies the points in, with room for every point the curve can be sampled into.
        public void SetPoints(LinePoint[] points, float lengthDivisions)
        {
            if (Points.IsCreated && Points.Length == points.Length)
            {
                Points.CopyFrom(points);
            }
            else
            {
                NativeArrays.Free(ref Points);
                Points = new NativeArray<LinePoint>(points, Allocator.Persistent);
            }
            LengthDivisions = lengthDivisions;
            LinearPoints = 0;
            foreach (LinePoint point in points)
            {
                if (point.positionMode == LinePositionMode.Linear)
                {
                    LinearPoints++;
                }
            }
            int samples = points.Length;
            for (int i = 0; i < points.Length - 1; i++)
            {
                samples += Steps(Points, i, lengthDivisions, out _, out _) - 1;
            }
            NativeArrays.Reserve(ref Positions, samples);
            NativeArrays.Reserve(ref InColors, samples);
            NativeArrays.Reserve(ref OutColors, samples);
            NativeArrays.Reserve(ref Normals, samples);
            NativeArrays.Reserve(ref Corners, samples);
            NativeArrays.Reserve(ref Times, samples);
            NativeArrays.Reserve(ref count, 1);
        }

        public void Build()
        {
            added = 0;
            int last = Points.Length - 1;
            for (int i = 0; i < last; i++)
            {
                LinePoint point = Points[i];
                LinePoint next = Points[i + 1];
                bool fixedColor = next.colorMode == LineColorMode.Fixed;
                AddPoint(point.position, point.color, fixedColor ? next.color : point.color, point.time, point.positionMode == LinePositionMode.Linear);
                int steps = Steps(Points, i, LengthDivisions, out Vector3 startTangent, out Vector3 endTangent);
                float duration = next.time - point.time;
                for (int s = 1; s < steps; s++)
                {
                    float t = (float)s / steps;
                    Color color = fixedColor ? next.color : Color.Lerp(point.color, next.color, t);
                    AddPoint(Hermite(point.position, startTangent, next.position, endTangent, t), color, color, point.time + duration * t, false);
                }
            }
            if (last >= 0)
            {
                AddPoint(Points[last].position, Points[last].color, Points[last].color, Points[last].time, Points[last].positionMode == LinePositionMode.Linear);
            }
            count[0] = added;
        }

        void AddPoint(Vector3 position, Color inColor, Color outColor, float time, bool corner)
        {
            // Points this close would make a segment without a direction; the later one's color carries on.
            if (added > 0 && (position - Positions[added - 1]).sqrMagnitude < MinStep * MinStep)
            {
                OutColors[added - 1] = outColor;
                return;
            }
            Positions[added] = position;
            InColors[added] = inColor;
            OutColors[added] = outColor;
            Normals[added] = Vector3.back;
            Corners[added] = corner;
            Times[added] = time;
            added++;
        }

        // For an orthographic viewer, viewer is the direction towards it.
        public void Face(Vector3 viewer, bool orthographic)
        {
            for (int i = 0; i < Count; i++)
            {
                Normals[i] = orthographic ? viewer : (viewer - Positions[i]).normalized;
            }
        }

        public void Dispose()
        {
            NativeArrays.Free(ref Points);
            NativeArrays.Free(ref Positions);
            NativeArrays.Free(ref InColors);
            NativeArrays.Free(ref OutColors);
            NativeArrays.Free(ref Normals);
            NativeArrays.Free(ref Corners);
            NativeArrays.Free(ref Times);
            NativeArrays.Free(ref count);
        }

        // How many pieces segment i is sampled into: one when it is straight. The tangents are scaled to its duration.
        static int Steps(NativeArray<LinePoint> points, int i, float lengthDivisions, out Vector3 startTangent, out Vector3 endTangent)
        {
            LinePoint point = points[i];
            LinePoint next = points[i + 1];
            startTangent = default;
            endTangent = default;
            if (point.positionMode == LinePositionMode.Linear && next.positionMode == LinePositionMode.Linear)
            {
                return 1;
            }
            float duration = next.time - point.time;
            startTangent = OutTangent(points, i) * duration;
            endTangent = InTangent(points, i + 1) * duration;
            // The Bezier control polygon is never shorter than the curve, so sampling by it never falls short.
            float length = (startTangent / 3f).magnitude + (next.position - endTangent / 3f - point.position - startTangent / 3f).magnitude + (endTangent / 3f).magnitude;
            return Mathf.Max(1, Mathf.CeilToInt(length * lengthDivisions));
        }

        // Per component, like AnimationCurve keys: a Curve point takes the mean of its neighbouring slopes,
        // a Linear point points each side straight at its neighbour.
        internal static Vector3 InTangent(NativeArray<LinePoint> points, int i)
        {
            if (points[i].positionMode == LinePositionMode.Linear || i == points.Length - 1)
            {
                return Slope(points, i - 1);
            }
            return (Slope(points, i - 1) + Slope(points, i)) * 0.5f;
        }

        internal static Vector3 OutTangent(NativeArray<LinePoint> points, int i)
        {
            if (points[i].positionMode == LinePositionMode.Linear || i == 0)
            {
                return Slope(points, i);
            }
            return (Slope(points, i - 1) + Slope(points, i)) * 0.5f;
        }

        static Vector3 Slope(NativeArray<LinePoint> points, int i) => (points[i + 1].position - points[i].position) / (points[i + 1].time - points[i].time);

        static Vector3 Hermite(Vector3 start, Vector3 startTangent, Vector3 end, Vector3 endTangent, float t)
        {
            float t2 = t * t;
            float t3 = t2 * t;
            return (2f * t3 - 3f * t2 + 1f) * start + (t3 - 2f * t2 + t) * startTangent
                + (-2f * t3 + 3f * t2) * end + (t3 - t2) * endTangent;
        }
    }
}
