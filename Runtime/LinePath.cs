using System.Collections.Generic;
using UnityEngine;

namespace NEKOLOGICAL.nLineRenderer
{
    internal class LinePath
    {
        const float MaxTurn = 15f;

        public readonly List<Vector3> Positions = new();
        public readonly List<Color> Colors = new();

        public void Build(Vector3[] positions, Color[] colors, float[] times, LineInterpolation interpolation)
        {
            Positions.Clear();
            Colors.Clear();
            int last = positions.Length - 1;
            if (interpolation == LineInterpolation.Linear || last < 1)
            {
                for (int i = 0; i <= last; i++)
                {
                    Positions.Add(positions[i]);
                    Colors.Add(colors[i]);
                }
                return;
            }

            for (int i = 0; i < last; i++)
            {
                float duration = times[i + 1] - times[i];
                Vector3 start = positions[i];
                Vector3 end = positions[i + 1];
                Vector3 startTangent = Tangent(positions, times, i) * duration;
                Vector3 endTangent = Tangent(positions, times, i + 1) * duration;

                // The turn of the Bezier control polygon bounds the turn of the curve, so it sets how finely to sample.
                Vector3 control0 = startTangent / 3f;
                Vector3 control1 = end - endTangent / 3f - (start + control0);
                Vector3 control2 = endTangent / 3f;
                float turn = Vector3.Angle(control0, control1) + Vector3.Angle(control1, control2);
                int steps = Mathf.Max(1, Mathf.CeilToInt(turn / MaxTurn));
                for (int s = 0; s < steps; s++)
                {
                    float t = (float)s / steps;
                    Positions.Add(Hermite(start, startTangent, end, endTangent, t));
                    Colors.Add(Color.Lerp(colors[i], colors[i + 1], t));
                }
            }
            Positions.Add(positions[last]);
            Colors.Add(colors[last]);
        }

        // Per component, like keys added to an AnimationCurve with AddKey.
        static Vector3 Tangent(Vector3[] positions, float[] times, int i)
        {
            int last = positions.Length - 1;
            if (i == 0)
            {
                return (positions[1] - positions[0]) / (times[1] - times[0]);
            }
            if (i == last)
            {
                return (positions[last] - positions[last - 1]) / (times[last] - times[last - 1]);
            }
            Vector3 inSlope = (positions[i] - positions[i - 1]) / (times[i] - times[i - 1]);
            Vector3 outSlope = (positions[i + 1] - positions[i]) / (times[i + 1] - times[i]);
            return (inSlope + outSlope) * 0.5f;
        }

        static Vector3 Hermite(Vector3 start, Vector3 startTangent, Vector3 end, Vector3 endTangent, float t)
        {
            float t2 = t * t;
            float t3 = t2 * t;
            return (2f * t3 - 3f * t2 + 1f) * start + (t3 - 2f * t2 + t) * startTangent
                + (-2f * t3 + 3f * t2) * end + (t3 - t2) * endTangent;
        }
    }
}
