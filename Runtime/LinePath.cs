using System.Collections.Generic;
using UnityEngine;

namespace NEKOLOGICAL.nLineRenderer
{
    internal class LinePath
    {
        const float MinStep = 1e-5f;

        public readonly List<Vector3> Positions = new();
        // The color on each side of a point; they differ only where the color steps.
        public readonly List<Color> InColors = new();
        public readonly List<Color> OutColors = new();
        public readonly List<Vector3> Normals = new();
        // Whether each point is a sharp corner the mesh may round.
        public readonly List<bool> Corners = new();
        public readonly List<float> Times = new();

        public void Build(LinePoint[] points, float lengthDivisions)
        {
            Positions.Clear();
            InColors.Clear();
            OutColors.Clear();
            Normals.Clear();
            Corners.Clear();
            Times.Clear();
            int last = points.Length - 1;
            for (int i = 0; i < last; i++)
            {
                LinePoint point = points[i];
                LinePoint next = points[i + 1];
                bool fixedColor = next.colorMode == LineColorMode.Fixed;
                AddPoint(point.position, point.color, fixedColor ? next.color : point.color, point.time, point.positionMode == LinePositionMode.Linear);
                if (point.positionMode == LinePositionMode.Linear && next.positionMode == LinePositionMode.Linear)
                {
                    continue;
                }

                float duration = next.time - point.time;
                Vector3 start = point.position;
                Vector3 end = next.position;
                Vector3 startTangent = OutTangent(points, i) * duration;
                Vector3 endTangent = InTangent(points, i + 1) * duration;

                // The Bezier control polygon is never shorter than the curve, so sampling by it never falls short.
                float length = (startTangent / 3f).magnitude + (end - endTangent / 3f - start - startTangent / 3f).magnitude + (endTangent / 3f).magnitude;
                int steps = Mathf.Max(1, Mathf.CeilToInt(length * lengthDivisions));
                for (int s = 1; s < steps; s++)
                {
                    float t = (float)s / steps;
                    Color color = fixedColor ? next.color : Color.Lerp(point.color, next.color, t);
                    AddPoint(Hermite(start, startTangent, end, endTangent, t), color, color, point.time + duration * t, false);
                }
            }
            if (last >= 0)
            {
                AddPoint(points[last].position, points[last].color, points[last].color, points[last].time, points[last].positionMode == LinePositionMode.Linear);
            }
        }

        void AddPoint(Vector3 position, Color inColor, Color outColor, float time, bool corner)
        {
            // Points this close would make a segment without a direction; the later one's color carries on.
            if (Positions.Count > 0 && (position - Positions[Positions.Count - 1]).sqrMagnitude < MinStep * MinStep)
            {
                OutColors[OutColors.Count - 1] = outColor;
                return;
            }
            Positions.Add(position);
            InColors.Add(inColor);
            OutColors.Add(outColor);
            Normals.Add(Vector3.back);
            Corners.Add(corner);
            Times.Add(time);
        }

        // For an orthographic viewer, viewer is the direction towards it.
        public void Face(Vector3 viewer, bool orthographic)
        {
            for (int i = 0; i < Positions.Count; i++)
            {
                Normals[i] = orthographic ? viewer : (viewer - Positions[i]).normalized;
            }
        }

        // Per component, like AnimationCurve keys: a Curve point takes the mean of its neighbouring slopes,
        // a Linear point points each side straight at its neighbour.
        internal static Vector3 InTangent(LinePoint[] points, int i)
        {
            if (points[i].positionMode == LinePositionMode.Linear || i == points.Length - 1)
            {
                return Slope(points, i - 1);
            }
            return (Slope(points, i - 1) + Slope(points, i)) * 0.5f;
        }

        internal static Vector3 OutTangent(LinePoint[] points, int i)
        {
            if (points[i].positionMode == LinePositionMode.Linear || i == 0)
            {
                return Slope(points, i);
            }
            return (Slope(points, i - 1) + Slope(points, i)) * 0.5f;
        }

        static Vector3 Slope(LinePoint[] points, int i) => (points[i + 1].position - points[i].position) / (points[i + 1].time - points[i].time);

        static Vector3 Hermite(Vector3 start, Vector3 startTangent, Vector3 end, Vector3 endTangent, float t)
        {
            float t2 = t * t;
            float t3 = t2 * t;
            return (2f * t3 - 3f * t2 + 1f) * start + (t3 - 2f * t2 + t) * startTangent
                + (-2f * t3 + 3f * t2) * end + (t3 - t2) * endTangent;
        }
    }
}
