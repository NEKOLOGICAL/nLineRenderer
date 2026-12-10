using System;
using System.Collections.Generic;
using Unity.Collections;
using UnityEngine;

namespace NEKOLOGICAL.nLineRenderer
{
    // Cuts out the part of a built line between two measures, with the alpha faded in and out at its ends.
    internal class LineCutter
    {
        // Pieces cut from the line's triangles, numbered after the line's own vertices.
        public readonly List<LineVertex> CutVertices = new();
        // The line's triangles drawn as they are, then the pieces.
        public readonly List<int> DrawnIndices = new();

        NativeArray<Vector3> positions;
        NativeArray<Vector3> pointNormals;
        NativeArray<float> times;
        NativeArray<LineVertex> vertices;
        NativeArray<int> triangles;
        NativeArray<LineOwner> owners;
        NativeArray<float> distances;
        NativeArray<float> innerOffsets;
        NativeArray<Vector3> inDirections;
        NativeArray<Vector3> outerIns;
        NativeArray<float> turnAngles;
        NativeArray<Vector3> innerCorners;

        // The line is cut across: square on a straight part, and around a corner turning about its inner corner, from square
        // to the segment before to square to the one after, while the measure runs over the stretch of the centerline
        // between where the inner corner sits on each. For each vertex, the measure at which the cut passes it (a span for an
        // inner corner, which every cut around its corner passes through) and the one its alpha is taken at; for each
        // triangle the span of that, with the triangles sorted by where they begin. Worked out once the line is first cut,
        // as a line drawn whole needs none of it.
        readonly List<float> measureFroms = new();
        readonly List<float> measureTos = new();
        readonly List<float> measures = new();
        float[] triangleStarts = Array.Empty<float>();
        float[] triangleEnds = Array.Empty<float>();
        int[] order = Array.Empty<int>();
        float longestTriangle;
        bool measured;
        LineFadeMode measuredMode;

        readonly float[] breaks = new float[4];
        readonly Vector3[] breakPoints = new Vector3[4];
        readonly Vector3[] breakDirections = new Vector3[4];
        // The corner a cut turns about, or -1, and how far through its turn it is.
        readonly int[] breakCorners = new int[4];
        readonly float[] breakTurns = new float[4];
        readonly LineVertex[] polygon = new LineVertex[8];
        readonly LineVertex[] clipped = new LineVertex[8];
        readonly float[] polygonMeasures = new float[8];
        readonly float[] clippedMeasures = new float[8];
        float fadeStart;
        float fadeEnd;
        float fadeInLength;
        float fadeOutLength;

        // Once the line is built again, what was worked out for it is out of date.
        public void Reset() => measured = false;

        // Triangles wholly inside the part between start and end are drawn as they are; those the cut at the start, the
        // end or an end of a fade crosses, or that a fade falls on, are cut there.
        public void Cut(LinePath path, LineMeshBuilder line, LineFadeMode mode, float start, float end, float fadeIn, float fadeOut)
        {
            int points = path.Count;
            positions = path.Positions.GetSubArray(0, points);
            pointNormals = path.Normals.GetSubArray(0, points);
            times = path.Times.GetSubArray(0, points);
            vertices = line.Vertices.GetSubArray(0, line.VertexCount);
            triangles = line.Triangles.GetSubArray(0, line.IndexCount);
            owners = line.Owners.GetSubArray(0, line.VertexCount);
            distances = line.Distances.GetSubArray(0, points);
            innerOffsets = line.InnerOffsets.GetSubArray(0, points);
            inDirections = line.InDirections.GetSubArray(0, points);
            outerIns = line.OuterIns.GetSubArray(0, points);
            turnAngles = line.TurnAngles.GetSubArray(0, points);
            innerCorners = line.InnerCorners.GetSubArray(0, points);
            DrawnIndices.Clear();
            CutVertices.Clear();
            if (start < end)
            {
                Measure(mode);
                CutRange(start, end, fadeIn, fadeOut);
            }
        }

        void Measure(LineFadeMode mode)
        {
            if (measured && measuredMode == mode)
            {
                return;
            }
            measured = true;
            measuredMode = mode;

            measureFroms.Clear();
            measureTos.Clear();
            measures.Clear();
            for (int v = 0; v < vertices.Length; v++)
            {
                var (part, index) = owners[v];
                float from, to;
                if (part == LinePart.InnerCorner)
                {
                    from = distances[index] - innerOffsets[index];
                    to = distances[index] + innerOffsets[index];
                }
                else
                {
                    from = to = part == LinePart.Corner ? PassAround(vertices[v].position, index) : PassAlong(vertices[v].position, index);
                }
                measureFroms.Add(MeasureAt(from));
                measureTos.Add(MeasureAt(to));
                measures.Add(MeasureAt((from + to) * 0.5f));
            }

            int count = triangles.Length / 3;
            if (order.Length < count)
            {
                triangleStarts = new float[count];
                triangleEnds = new float[count];
                order = new int[count];
            }
            longestTriangle = 0f;
            for (int t = 0; t < count; t++)
            {
                int a = triangles[t * 3];
                int b = triangles[t * 3 + 1];
                int c = triangles[t * 3 + 2];
                triangleStarts[t] = Mathf.Min(measureFroms[a], Mathf.Min(measureFroms[b], measureFroms[c]));
                triangleEnds[t] = Mathf.Max(measureTos[a], Mathf.Max(measureTos[b], measureTos[c]));
                order[t] = t;
                longestTriangle = Mathf.Max(longestTriangle, triangleEnds[t] - triangleStarts[t]);
            }
            Array.Sort(triangleStarts, order, 0, count);
        }

        // Where along the centerline the cut passes a point of segment j, which may be in a corner at either end.
        float PassAlong(Vector3 position, int j)
        {
            Vector3 segment = positions[j + 1] - positions[j];
            float length = segment.magnitude;
            float along = Vector3.Dot(position - positions[j], segment / length);
            if (along < innerOffsets[j])
            {
                return PassAround(position, j);
            }
            if (along > length - innerOffsets[j + 1])
            {
                return PassAround(position, j + 1);
            }
            return distances[j] + along;
        }

        float PassAround(Vector3 position, int i)
        {
            float offset = innerOffsets[i];
            if (offset == 0f || turnAngles[i] == 0f)
            {
                return distances[i];
            }
            return distances[i] + offset * (2f * Mathf.Clamp01(TurnAbout(position, i)) - 1f);
        }

        // How far through corner i's turn the direction from its inner corner to a point is: 0 square to the segment before,
        // 1 square to the one after. Taken from the middle of the turn, so directions far either side do not wrap around.
        float TurnAbout(Vector3 position, int i)
        {
            Vector3 axis = -pointNormals[i];
            Vector3 middle = LineMeshBuilder.Rotate(outerIns[i], axis, turnAngles[i] * 0.5f);
            return Vector3.SignedAngle(middle, position - innerCorners[i], axis) / turnAngles[i] + 0.5f;
        }

        // The cut at a distance along the centerline, as a point on it and the direction it faces forward; around a corner,
        // also the corner and how far through its turn the cut is.
        void CutAt(float distance, out Vector3 point, out Vector3 forward, out int corner, out float turn)
        {
            int j = Segment(distances, distance);
            corner = distance < distances[j] + innerOffsets[j] ? j : distance > distances[j + 1] - innerOffsets[j + 1] ? j + 1 : -1;
            if (corner >= 0 && innerOffsets[corner] > 0f)
            {
                turn = (distance - distances[corner] + innerOffsets[corner]) / (2f * innerOffsets[corner]);
                point = innerCorners[corner];
                forward = LineMeshBuilder.Rotate(inDirections[corner], -pointNormals[corner], turnAngles[corner] * turn);
                return;
            }
            corner = -1;
            turn = 0f;
            forward = (positions[j + 1] - positions[j]).normalized;
            point = positions[j] + forward * (distance - distances[j]);
        }

        float MeasureAt(float distance)
        {
            int last = distances.Length - 1;
            if (measuredMode == LineFadeMode.Length)
            {
                return distances[last] > 0f ? distance / distances[last] : 0f;
            }
            float span = times[last] - times[0];
            return span > 0f ? (Interpolate(distances, times, distance) - times[0]) / span : 0f;
        }

        float DistanceAt(float measure)
        {
            int last = distances.Length - 1;
            if (measuredMode == LineFadeMode.Length)
            {
                return measure * distances[last];
            }
            return Interpolate(times, distances, Mathf.LerpUnclamped(times[0], times[last], measure));
        }

        // Each point has a distance and a time, both rising; between two points they run evenly together.
        static float Interpolate(NativeArray<float> keys, NativeArray<float> values, float key)
        {
            int j = Segment(keys, key);
            float span = keys[j + 1] - keys[j];
            return Mathf.LerpUnclamped(values[j], values[j + 1], span > 0f ? (key - keys[j]) / span : 0f);
        }

        // The segment whose keys hold key, or the first or last one when it is outside them.
        static int Segment(NativeArray<float> keys, float key)
        {
            int low = 0;
            int high = keys.Length - 1;
            while (high - low > 1)
            {
                int middle = (low + high) / 2;
                if (keys[middle] <= key)
                {
                    low = middle;
                }
                else
                {
                    high = middle;
                }
            }
            return low;
        }

        void CutRange(float start, float end, float fadeIn, float fadeOut)
        {
            fadeStart = start;
            fadeEnd = end;
            fadeInLength = fadeIn;
            fadeOutLength = fadeOut;
            float fadeInEnd = Mathf.Min(start + fadeIn, end);
            float fadeOutStart = Mathf.Max(end - fadeOut, start);
            breaks[0] = start;
            breaks[1] = Mathf.Min(fadeInEnd, fadeOutStart);
            breaks[2] = Mathf.Max(fadeInEnd, fadeOutStart);
            breaks[3] = end;
            for (int k = 0; k < 4; k++)
            {
                CutAt(DistanceAt(breaks[k]), out breakPoints[k], out breakDirections[k], out breakCorners[k], out breakTurns[k]);
            }
            // Between these the alpha is untouched, so triangles there are drawn as they are.
            float solidStart = fadeIn > 0f ? fadeInEnd : start;
            float solidEnd = fadeOut > 0f ? fadeOutStart : end;

            // No triangle that begins before first reaches start, and none that begins after stop reaches end. A triangle
            // beginning between solidFirst and solidLast ends before solidEnd, so the whole run of them is drawn as it is.
            int count = triangles.Length / 3;
            int first = FirstStartAtOrAfter(start - longestTriangle, count);
            int stop = FirstStartAtOrAfter(end, count, true);
            int solidFirst = first;
            int solidLast = first;
            if (solidStart < solidEnd)
            {
                solidFirst = FirstStartAtOrAfter(solidStart, count);
                solidLast = Mathf.Max(solidFirst, FirstStartAtOrAfter(solidEnd - longestTriangle, count, true));
            }
            for (int i = first; i < solidFirst; i++)
            {
                CutTriangle(i, solidStart, solidEnd);
            }
            for (int i = solidFirst; i < solidLast; i++)
            {
                DrawTriangle(order[i]);
            }
            for (int i = solidLast; i < stop; i++)
            {
                CutTriangle(i, solidStart, solidEnd);
            }
        }

        int FirstStartAtOrAfter(float measure, int count, bool after = false)
        {
            int low = 0;
            int high = count;
            while (low < high)
            {
                int middle = (low + high) / 2;
                if (after ? triangleStarts[middle] <= measure : triangleStarts[middle] < measure)
                {
                    low = middle + 1;
                }
                else
                {
                    high = middle;
                }
            }
            return low;
        }

        void DrawTriangle(int t)
        {
            DrawnIndices.Add(triangles[t * 3]);
            DrawnIndices.Add(triangles[t * 3 + 1]);
            DrawnIndices.Add(triangles[t * 3 + 2]);
        }

        void CutTriangle(int i, float solidStart, float solidEnd)
        {
            int t = order[i];
            float low = triangleStarts[i];
            float high = triangleEnds[t];
            if (high <= fadeStart || low >= fadeEnd)
            {
                return;
            }
            if (low >= solidStart && high <= solidEnd)
            {
                DrawTriangle(t);
                return;
            }
            for (int k = 0; k < 3; k++)
            {
                if (breaks[k] < breaks[k + 1] && high > breaks[k] && low < breaks[k + 1])
                {
                    AddPiece(t, low, high, k);
                }
            }
        }

        // The piece of a triangle between two cuts, faded and drawn as a fan. low and high are the triangle's own span.
        void AddPiece(int t, float low, float high, int k)
        {
            int innerCorner = -1;
            for (int corner = 0; corner < 3; corner++)
            {
                int index = triangles[t * 3 + corner];
                polygon[corner] = vertices[index];
                polygonMeasures[corner] = measures[index];
                if (owners[index].part == LinePart.InnerCorner)
                {
                    innerCorner = index;
                }
            }
            int count = 3;
            LineVertex[] piece = polygon;
            float[] pieceMeasures = polygonMeasures;
            if (low < breaks[k])
            {
                int side = WholeSide(piece, count, k);
                if (side < 0)
                {
                    return;
                }
                if (side == 0)
                {
                    count = Clip(piece, pieceMeasures, count, clipped, clippedMeasures, breakPoints[k], breakDirections[k], breaks[k]);
                    piece = clipped;
                    pieceMeasures = clippedMeasures;
                }
            }
            if (high > breaks[k + 1])
            {
                int side = WholeSide(piece, count, k + 1);
                if (side > 0)
                {
                    return;
                }
                if (side == 0)
                {
                    LineVertex[] target = piece == polygon ? clipped : polygon;
                    float[] targetMeasures = piece == polygon ? clippedMeasures : polygonMeasures;
                    count = Clip(piece, pieceMeasures, count, target, targetMeasures, breakPoints[k + 1], -breakDirections[k + 1], breaks[k + 1]);
                    piece = target;
                    pieceMeasures = targetMeasures;
                }
            }
            if (count < 3)
            {
                return;
            }

            // An inner corner lies on every cut around its corner, so no one alpha fits it; it takes the one of the rest of
            // its piece.
            float innerMeasure = 0f;
            if (innerCorner >= 0)
            {
                int others = 0;
                for (int corner = 0; corner < count; corner++)
                {
                    if (piece[corner].position != vertices[innerCorner].position)
                    {
                        innerMeasure += pieceMeasures[corner];
                        others++;
                    }
                }
                innerMeasure = Mathf.Clamp(others > 0 ? innerMeasure / others : measures[innerCorner], measureFroms[innerCorner], measureTos[innerCorner]);
            }
            int first = vertices.Length + CutVertices.Count;
            for (int corner = 0; corner < count; corner++)
            {
                LineVertex vertex = piece[corner];
                bool atInnerCorner = innerCorner >= 0 && vertex.position == vertices[innerCorner].position;
                vertex.color.a *= Alpha(atInnerCorner ? innerMeasure : pieceMeasures[corner]);
                CutVertices.Add(vertex);
            }
            for (int corner = 1; corner < count - 1; corner++)
            {
                DrawnIndices.Add(first);
                DrawnIndices.Add(first + corner);
                DrawnIndices.Add(first + corner + 1);
            }
        }

        // A cut turning about an inner corner is a ray out from it, but clipping takes the whole line it lies on. Past a
        // quarter turn the half of that line on the inner side reaches back into the line, so a piece that has the inner
        // corner as a vertex is only clipped when the ray itself runs into it. Otherwise it is wholly behind the cut (-1) or
        // ahead of it (1), as its other vertices are turned less or more than the cut about the inner corner; 0 is to clip.
        int WholeSide(LineVertex[] piece, int count, int k)
        {
            int i = breakCorners[k];
            if (i < 0)
            {
                return 0;
            }
            Vector3 innerCorner = innerCorners[i];
            bool hasInnerCorner = false;
            bool behind = false;
            bool ahead = false;
            for (int corner = 0; corner < count; corner++)
            {
                Vector3 position = piece[corner].position;
                if (position == innerCorner)
                {
                    hasInnerCorner = true;
                    continue;
                }
                float turn = TurnAbout(position, i);
                behind |= turn < breakTurns[k];
                ahead |= turn > breakTurns[k];
            }
            if (!hasInnerCorner || behind == ahead)
            {
                return 0;
            }
            return ahead ? 1 : -1;
        }

        // Keeps the part of the polygon on the side of the cut its forward faces. A vertex on the cut takes the cut's measure,
        // as an inner corner the cut turns about does.
        static int Clip(LineVertex[] source, float[] sourceMeasures, int count, LineVertex[] target, float[] targetMeasures, Vector3 point, Vector3 forward, float at)
        {
            int kept = 0;
            for (int k = 0; k < count; k++)
            {
                int next = k + 1 == count ? 0 : k + 1;
                float here = Vector3.Dot(source[k].position - point, forward);
                float there = Vector3.Dot(source[next].position - point, forward);
                if (here >= 0f)
                {
                    target[kept] = source[k];
                    targetMeasures[kept++] = here == 0f ? at : sourceMeasures[k];
                }
                if (here >= 0f != there >= 0f)
                {
                    target[kept] = Lerp(source[k], source[next], here / (here - there));
                    targetMeasures[kept++] = at;
                }
            }
            return kept;
        }

        static LineVertex Lerp(LineVertex a, LineVertex b, float t) => new()
        {
            position = Vector3.Lerp(a.position, b.position, t),
            normal = Vector3.Lerp(a.normal, b.normal, t).normalized,
            color = Color.Lerp(a.color, b.color, t),
            uv = Vector2.Lerp(a.uv, b.uv, t),
        };

        float Alpha(float measure)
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
            return alpha;
        }
    }
}
