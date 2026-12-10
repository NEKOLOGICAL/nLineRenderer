using System;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using UnityEngine;

namespace NEKOLOGICAL.nLineRenderer
{
    // Cuts out the part of a built line between two measures, with the alpha faded in and out at its ends.
    internal struct LineCutter : IDisposable
    {
        struct Break
        {
            public float at;
            public Vector3 point;
            public Vector3 forward;
            // The corner the cut turns about, or -1, and how far through its turn it is.
            public int corner;
            public float turn;
        }

        // Pieces cut from the line's triangles, numbered after the line's own vertices.
        public NativeArray<LineVertex> CutVertices;
        // The line's triangles drawn as they are, then the pieces.
        public NativeArray<int> DrawnIndices;

        // The path's and the line's arrays, which a job holds already; two holds of one array would be taken for aliasing.
        [NativeDisableContainerSafetyRestriction] NativeArray<Vector3> positions;
        [NativeDisableContainerSafetyRestriction] NativeArray<Vector3> pointNormals;
        [NativeDisableContainerSafetyRestriction] NativeArray<float> times;
        [NativeDisableContainerSafetyRestriction] NativeArray<LineVertex> vertices;
        [NativeDisableContainerSafetyRestriction] NativeArray<int> triangles;
        [NativeDisableContainerSafetyRestriction] NativeArray<LineOwner> owners;
        [NativeDisableContainerSafetyRestriction] NativeArray<float> distances;
        [NativeDisableContainerSafetyRestriction] NativeArray<float> innerOffsets;
        [NativeDisableContainerSafetyRestriction] NativeArray<Vector3> inDirections;
        [NativeDisableContainerSafetyRestriction] NativeArray<Vector3> outerIns;
        [NativeDisableContainerSafetyRestriction] NativeArray<float> turnAngles;
        [NativeDisableContainerSafetyRestriction] NativeArray<Vector3> innerCorners;

        // The line is cut across: square on a straight part, and around a corner turning about its inner corner, from square
        // to the segment before to square to the one after, while the measure runs over the stretch of the centerline
        // between where the inner corner sits on each. For each vertex, the measure at which the cut passes it (a span for an
        // inner corner, which every cut around its corner passes through) and the one its alpha is taken at; for each
        // triangle the span of that, with the triangles sorted by where they begin. Worked out once the line is first cut,
        // as a line drawn whole needs none of it.
        NativeArray<float> measureFroms;
        NativeArray<float> measureTos;
        NativeArray<float> measures;
        NativeArray<float> triangleStarts;
        NativeArray<float> triangleEnds;
        NativeArray<int> order;
        NativeArray<float> longestTriangle;
        // The counts of cut vertices and drawn indices as a cut leaves them, whether the line is measured, and its mode.
        NativeArray<int> counts;
        NativeArray<Break> breaks;
        float fadeStart;
        float fadeEnd;
        float fadeInLength;
        float fadeOutLength;
        int cutCount;
        int drawnCount;

        public int CutVertexCount => counts[0];
        public int DrawnIndexCount => counts[1];
        // The pieces are counted on past the room for them, to be cut again with as much room as they need.
        public bool Overflowed => CutVertexCount > CutVertices.Length || DrawnIndexCount > DrawnIndices.Length;

        // A job needs all its arrays, so a line that is not cut gets empty ones.
        public void Reserve(LinePath path, LineMeshBuilder line, bool cut)
        {
            positions = path.Positions;
            pointNormals = path.Normals;
            times = path.Times;
            vertices = line.Vertices;
            triangles = line.Triangles;
            owners = line.Owners;
            distances = line.Distances;
            innerOffsets = line.InnerOffsets;
            inDirections = line.InDirections;
            outerIns = line.OuterIns;
            turnAngles = line.TurnAngles;
            innerCorners = line.InnerCorners;
            int vertexRoom = cut ? vertices.Length : 0;
            int triangleRoom = cut ? triangles.Length / 3 : 0;
            NativeArrays.Reserve(ref measureFroms, vertexRoom);
            NativeArrays.Reserve(ref measureTos, vertexRoom);
            NativeArrays.Reserve(ref measures, vertexRoom);
            NativeArrays.Reserve(ref triangleStarts, triangleRoom);
            NativeArrays.Reserve(ref triangleEnds, triangleRoom);
            NativeArrays.Reserve(ref order, triangleRoom);
            NativeArrays.Reserve(ref longestTriangle, 1);
            NativeArrays.Reserve(ref counts, 4);
            NativeArrays.Reserve(ref breaks, 4);
            // Only the triangles at the cuts are cut, so the pieces are few next to the line.
            NativeArrays.Reserve(ref CutVertices, cut ? 256 : 0);
            NativeArrays.Reserve(ref DrawnIndices, cut ? triangles.Length + 256 : 0);
        }

        public void Grow()
        {
            NativeArrays.Reserve(ref CutVertices, CutVertexCount * 2);
            NativeArrays.Reserve(ref DrawnIndices, DrawnIndexCount * 2);
        }

        // Once the line is built again, what was worked out for it is out of date.
        public void Reset() => counts[2] = 0;

        // Triangles wholly inside the part between start and end are drawn as they are; those the cut at the start, the
        // end or an end of a fade crosses, or that a fade falls on, are cut there.
        public void Cut(LinePath path, LineMeshBuilder line, LineFadeMode mode, float start, float end, float fadeIn, float fadeOut)
        {
            Use(path, line);
            cutCount = 0;
            drawnCount = 0;
            if (start < end && vertices.Length > 0)
            {
                Measure(mode);
                CutRange(start, end, fadeIn, fadeOut);
            }
            counts[0] = cutCount;
            counts[1] = drawnCount;
        }

        void Use(LinePath path, LineMeshBuilder line)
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
        }

        public void Dispose()
        {
            NativeArrays.Free(ref CutVertices);
            NativeArrays.Free(ref DrawnIndices);
            NativeArrays.Free(ref measureFroms);
            NativeArrays.Free(ref measureTos);
            NativeArrays.Free(ref measures);
            NativeArrays.Free(ref triangleStarts);
            NativeArrays.Free(ref triangleEnds);
            NativeArrays.Free(ref order);
            NativeArrays.Free(ref longestTriangle);
            NativeArrays.Free(ref counts);
            NativeArrays.Free(ref breaks);
        }

        LineFadeMode MeasuredMode => (LineFadeMode)counts[3];

        void Measure(LineFadeMode mode)
        {
            if (counts[2] == 1 && MeasuredMode == mode)
            {
                return;
            }
            counts[2] = 1;
            counts[3] = (int)mode;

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
                measureFroms[v] = MeasureAt(from);
                measureTos[v] = MeasureAt(to);
                measures[v] = MeasureAt((from + to) * 0.5f);
            }

            int count = triangles.Length / 3;
            float longest = 0f;
            for (int t = 0; t < count; t++)
            {
                int a = triangles[t * 3];
                int b = triangles[t * 3 + 1];
                int c = triangles[t * 3 + 2];
                triangleStarts[t] = Mathf.Min(measureFroms[a], Mathf.Min(measureFroms[b], measureFroms[c]));
                triangleEnds[t] = Mathf.Max(measureTos[a], Mathf.Max(measureTos[b], measureTos[c]));
                order[t] = t;
                longest = Mathf.Max(longest, triangleEnds[t] - triangleStarts[t]);
            }
            longestTriangle[0] = longest;
            SortTriangles(count);
        }

        // The triangles are made along the line, so they come nearly in order and an insertion sort has little to move.
        void SortTriangles(int count)
        {
            for (int i = 1; i < count; i++)
            {
                float start = triangleStarts[i];
                int t = order[i];
                int j = i - 1;
                while (j >= 0 && triangleStarts[j] > start)
                {
                    triangleStarts[j + 1] = triangleStarts[j];
                    order[j + 1] = order[j];
                    j--;
                }
                triangleStarts[j + 1] = start;
                order[j + 1] = t;
            }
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

        // The cut at a distance along the centerline.
        Break CutAt(float distance)
        {
            int j = Segment(distances, distance);
            int corner = distance < distances[j] + innerOffsets[j] ? j : distance > distances[j + 1] - innerOffsets[j + 1] ? j + 1 : -1;
            if (corner >= 0 && innerOffsets[corner] > 0f)
            {
                float turn = (distance - distances[corner] + innerOffsets[corner]) / (2f * innerOffsets[corner]);
                return new Break
                {
                    point = innerCorners[corner],
                    forward = LineMeshBuilder.Rotate(inDirections[corner], -pointNormals[corner], turnAngles[corner] * turn),
                    corner = corner,
                    turn = turn,
                };
            }
            Vector3 forward = (positions[j + 1] - positions[j]).normalized;
            return new Break { point = positions[j] + forward * (distance - distances[j]), forward = forward, corner = -1 };
        }

        float MeasureAt(float distance)
        {
            int last = distances.Length - 1;
            if (MeasuredMode == LineFadeMode.Length)
            {
                return distances[last] > 0f ? distance / distances[last] : 0f;
            }
            float span = times[last] - times[0];
            return span > 0f ? (Interpolate(distances, times, distance) - times[0]) / span : 0f;
        }

        float DistanceAt(float measure)
        {
            int last = distances.Length - 1;
            if (MeasuredMode == LineFadeMode.Length)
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
            SetBreak(0, start);
            SetBreak(1, Mathf.Min(fadeInEnd, fadeOutStart));
            SetBreak(2, Mathf.Max(fadeInEnd, fadeOutStart));
            SetBreak(3, end);
            // Between these the alpha is untouched, so triangles there are drawn as they are.
            float solidStart = fadeIn > 0f ? fadeInEnd : start;
            float solidEnd = fadeOut > 0f ? fadeOutStart : end;

            // No triangle that begins before first reaches start, and none that begins after stop reaches end. A triangle
            // beginning between solidFirst and solidLast ends before solidEnd, so the whole run of them is drawn as it is.
            int count = triangles.Length / 3;
            float longest = longestTriangle[0];
            int first = FirstStartAtOrAfter(start - longest, count);
            int stop = FirstStartAtOrAfter(end, count, true);
            int solidFirst = first;
            int solidLast = first;
            if (solidStart < solidEnd)
            {
                solidFirst = FirstStartAtOrAfter(solidStart, count);
                solidLast = Mathf.Max(solidFirst, FirstStartAtOrAfter(solidEnd - longest, count, true));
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

        void SetBreak(int k, float at)
        {
            Break cut = CutAt(DistanceAt(at));
            cut.at = at;
            breaks[k] = cut;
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
            Draw(triangles[t * 3]);
            Draw(triangles[t * 3 + 1]);
            Draw(triangles[t * 3 + 2]);
        }

        void Draw(int index)
        {
            if (drawnCount < DrawnIndices.Length)
            {
                DrawnIndices[drawnCount] = index;
            }
            drawnCount++;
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
                if (breaks[k].at < breaks[k + 1].at && high > breaks[k].at && low < breaks[k + 1].at)
                {
                    AddPiece(t, low, high, k);
                }
            }
        }

        // The piece of a triangle between two cuts, faded and drawn as a fan. low and high are the triangle's own span.
        void AddPiece(int t, float low, float high, int k)
        {
            Span<LineVertex> polygon = stackalloc LineVertex[8];
            Span<LineVertex> clipped = stackalloc LineVertex[8];
            Span<float> polygonMeasures = stackalloc float[8];
            Span<float> clippedMeasures = stackalloc float[8];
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
            // Each clip goes from one buffer into the other.
            bool inPolygon = true;
            if (low < breaks[k].at)
            {
                int side = WholeSide(polygon, count, k);
                if (side < 0)
                {
                    return;
                }
                if (side == 0)
                {
                    count = Clip(polygon, polygonMeasures, count, clipped, clippedMeasures, breaks[k], 1f);
                    inPolygon = false;
                }
            }
            if (high > breaks[k + 1].at)
            {
                int side = WholeSide(inPolygon ? polygon : clipped, count, k + 1);
                if (side > 0)
                {
                    return;
                }
                if (side == 0)
                {
                    count = inPolygon
                        ? Clip(polygon, polygonMeasures, count, clipped, clippedMeasures, breaks[k + 1], -1f)
                        : Clip(clipped, clippedMeasures, count, polygon, polygonMeasures, breaks[k + 1], -1f);
                    inPolygon = !inPolygon;
                }
            }
            if (count < 3)
            {
                return;
            }
            Span<LineVertex> piece = inPolygon ? polygon : clipped;
            Span<float> pieceMeasures = inPolygon ? polygonMeasures : clippedMeasures;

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
            int first = vertices.Length + cutCount;
            for (int corner = 0; corner < count; corner++)
            {
                LineVertex vertex = piece[corner];
                bool atInnerCorner = innerCorner >= 0 && vertex.position == vertices[innerCorner].position;
                vertex.color.a *= Alpha(atInnerCorner ? innerMeasure : pieceMeasures[corner]);
                if (cutCount < CutVertices.Length)
                {
                    CutVertices[cutCount] = vertex;
                }
                cutCount++;
            }
            for (int corner = 1; corner < count - 1; corner++)
            {
                Draw(first);
                Draw(first + corner);
                Draw(first + corner + 1);
            }
        }

        // A cut turning about an inner corner is a ray out from it, but clipping takes the whole line it lies on. Past a
        // quarter turn the half of that line on the inner side reaches back into the line, so a piece that has the inner
        // corner as a vertex is only clipped when the ray itself runs into it. Otherwise it is wholly behind the cut (-1) or
        // ahead of it (1), as its other vertices are turned less or more than the cut about the inner corner; 0 is to clip.
        int WholeSide(ReadOnlySpan<LineVertex> piece, int count, int k)
        {
            Break cut = breaks[k];
            int i = cut.corner;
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
                behind |= turn < cut.turn;
                ahead |= turn > cut.turn;
            }
            if (!hasInnerCorner || behind == ahead)
            {
                return 0;
            }
            return ahead ? 1 : -1;
        }

        // Keeps the part of the polygon on the side of the cut its forward, times side, faces. A vertex on the cut takes the
        // cut's measure, as an inner corner the cut turns about does.
        static int Clip(ReadOnlySpan<LineVertex> source, ReadOnlySpan<float> sourceMeasures, int count, Span<LineVertex> target, Span<float> targetMeasures, Break cut, float side)
        {
            Vector3 forward = cut.forward * side;
            int kept = 0;
            for (int k = 0; k < count; k++)
            {
                int next = k + 1 == count ? 0 : k + 1;
                float here = Vector3.Dot(source[k].position - cut.point, forward);
                float there = Vector3.Dot(source[next].position - cut.point, forward);
                if (here >= 0f)
                {
                    target[kept] = source[k];
                    targetMeasures[kept++] = here == 0f ? cut.at : sourceMeasures[k];
                }
                if (here >= 0f != there >= 0f)
                {
                    target[kept] = Lerp(source[k], source[next], here / (here - there));
                    targetMeasures[kept++] = cut.at;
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
