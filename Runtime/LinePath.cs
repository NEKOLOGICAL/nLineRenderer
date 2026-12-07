using System.Collections.Generic;
using UnityEngine;

namespace NEKOLOGICAL.nLineRenderer
{
    internal class LinePath
    {
        const float MaxTurn = 15f;
        const float MinStep = 1e-5f;

        public readonly List<Vector3> Positions = new();
        public readonly List<Color> Colors = new();

        readonly List<Vector3> samplePositions = new();
        readonly List<Color> sampleColors = new();
        readonly List<float> sampleTimes = new();
        readonly List<float> sampleMeasures = new();
        float fadeStart;
        float fadeEnd;
        float fadeInLength;
        float fadeOutLength;

        public void Build(Vector3[] positions, Color[] colors, float[] times, LineInterpolation interpolation)
        {
            samplePositions.Clear();
            sampleColors.Clear();
            sampleTimes.Clear();
            int last = positions.Length - 1;
            if (interpolation == LineInterpolation.Linear || last < 1)
            {
                for (int i = 0; i <= last; i++)
                {
                    AddSample(positions[i], colors[i], times[i]);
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
                    AddSample(Hermite(start, startTangent, end, endTangent, t), Color.Lerp(colors[i], colors[i + 1], t), times[i] + duration * t);
                }
            }
            AddSample(positions[last], colors[last], times[last]);
        }

        // Keeps the part of the path between start and end, with vertices placed exactly where it is cut and where the fades
        // begin and end, and fades the alpha in and out there.
        public void Fade(LineFadeMode mode, float start, float end, float fadeIn, float fadeOut)
        {
            Positions.Clear();
            Colors.Clear();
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
                    AddVertex(samplePositions[i], sampleColors[i], measure);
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
                AddVertex(Vector3.Lerp(samplePositions[i - 1], samplePositions[i], t), Color.Lerp(sampleColors[i - 1], sampleColors[i], t), at);
            }
        }

        void AddVertex(Vector3 position, Color color, float measure)
        {
            // Points this close would make a segment without a direction.
            if (Positions.Count > 0 && (position - Positions[Positions.Count - 1]).sqrMagnitude < MinStep * MinStep)
            {
                return;
            }
            float alpha = 1f;
            if (fadeInLength > 0f)
            {
                alpha *= Mathf.Clamp01((measure - fadeStart) / fadeInLength);
            }
            if (fadeOutLength > 0f)
            {
                alpha *= Mathf.Clamp01((fadeEnd - measure) / fadeOutLength);
            }
            color.a *= alpha;
            Positions.Add(position);
            Colors.Add(color);
        }

        void AddSample(Vector3 position, Color color, float time)
        {
            samplePositions.Add(position);
            sampleColors.Add(color);
            sampleTimes.Add(time);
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
