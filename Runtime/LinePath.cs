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

        readonly List<Vector3> samplePositions = new();
        readonly List<Color> sampleInColors = new();
        readonly List<Color> sampleOutColors = new();
        readonly List<float> sampleTimes = new();
        readonly List<bool> sampleCorners = new();
        readonly List<float> sampleMeasures = new();
        float fadeStart;
        float fadeEnd;
        float fadeInLength;
        float fadeOutLength;

        public void Build(LinePoint[] points, float lengthDivisions)
        {
            samplePositions.Clear();
            sampleInColors.Clear();
            sampleOutColors.Clear();
            sampleTimes.Clear();
            sampleCorners.Clear();
            int last = points.Length - 1;
            for (int i = 0; i < last; i++)
            {
                LinePoint point = points[i];
                LinePoint next = points[i + 1];
                bool fixedColor = next.colorMode == LineColorMode.Fixed;
                AddSample(point.position, point.color, fixedColor ? next.color : point.color, point.time, point.positionMode == LinePositionMode.Linear);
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
                    AddSample(Hermite(start, startTangent, end, endTangent, t), color, color, point.time + duration * t, false);
                }
            }
            if (last >= 0)
            {
                AddSample(points[last].position, points[last].color, points[last].color, points[last].time, points[last].positionMode == LinePositionMode.Linear);
            }
        }

        // Keeps the part of the path between start and end, with vertices placed exactly where it is cut and where the fades
        // begin and end, and fades the alpha in and out there.
        public void Fade(LineFadeMode mode, float start, float end, float fadeIn, float fadeOut)
        {
            Positions.Clear();
            InColors.Clear();
            OutColors.Clear();
            Normals.Clear();
            Corners.Clear();
            if (samplePositions.Count == 0 || start > end)
            {
                return;
            }
            Measure(mode);
            fadeStart = start;
            fadeEnd = end;
            fadeInLength = fadeIn;
            fadeOutLength = fadeOut;
            float fadeInEnd = Mathf.Min(start + fadeIn, end);
            float fadeOutStart = Mathf.Max(end - fadeOut, start);
            float firstBreak = Mathf.Min(fadeInEnd, fadeOutStart);
            float secondBreak = Mathf.Max(fadeInEnd, fadeOutStart);

            for (int i = 0; i < samplePositions.Count; i++)
            {
                float measure = sampleMeasures[i];
                if (i > 0)
                {
                    float previous = sampleMeasures[i - 1];
                    AddBreak(i, previous, measure, start);
                    AddBreak(i, previous, measure, firstBreak);
                    AddBreak(i, previous, measure, secondBreak);
                    AddBreak(i, previous, measure, end);
                }
                if (measure >= start && measure <= end)
                {
                    AddVertex(samplePositions[i], sampleInColors[i], sampleOutColors[i], measure, sampleCorners[i]);
                }
            }
        }

        void Measure(LineFadeMode mode)
        {
            sampleMeasures.Clear();
            int last = samplePositions.Count - 1;
            if (mode == LineFadeMode.Point)
            {
                float first = sampleTimes[0];
                float span = sampleTimes[last] - first;
                for (int i = 0; i <= last; i++)
                {
                    sampleMeasures.Add(span > 0f ? (sampleTimes[i] - first) / span : 0f);
                }
                return;
            }

            float length = 0f;
            sampleMeasures.Add(0f);
            for (int i = 1; i <= last; i++)
            {
                length += Vector3.Distance(samplePositions[i - 1], samplePositions[i]);
                sampleMeasures.Add(length);
            }
            for (int i = 1; i <= last; i++)
            {
                sampleMeasures[i] = length > 0f ? sampleMeasures[i] / length : 0f;
            }
        }

        void AddBreak(int i, float previous, float measure, float at)
        {
            if (previous < at && at < measure)
            {
                float t = (at - previous) / (measure - previous);
                Color color = Color.Lerp(sampleOutColors[i - 1], sampleInColors[i], t);
                AddVertex(Vector3.Lerp(samplePositions[i - 1], samplePositions[i], t), color, color, at, false);
            }
        }

        void AddVertex(Vector3 position, Color inColor, Color outColor, float measure, bool corner)
        {
            float alpha = 1f;
            if (fadeInLength > 0f)
            {
                alpha *= Mathf.Clamp01((measure - fadeStart) / fadeInLength);
            }
            if (fadeOutLength > 0f)
            {
                alpha *= Mathf.Clamp01((fadeEnd - measure) / fadeOutLength);
            }
            inColor.a *= alpha;
            outColor.a *= alpha;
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
        }

        // For an orthographic viewer, viewer is the direction towards it.
        public void Face(Vector3 viewer, bool orthographic)
        {
            for (int i = 0; i < Positions.Count; i++)
            {
                Normals[i] = orthographic ? viewer : (viewer - Positions[i]).normalized;
            }
        }

        void AddSample(Vector3 position, Color inColor, Color outColor, float time, bool corner)
        {
            samplePositions.Add(position);
            sampleInColors.Add(inColor);
            sampleOutColors.Add(outColor);
            sampleTimes.Add(time);
            sampleCorners.Add(corner);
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
