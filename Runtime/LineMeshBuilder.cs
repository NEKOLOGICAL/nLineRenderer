using System;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using UnityEngine;

namespace NEKOLOGICAL.nLineRenderer
{
    // What a vertex was made for: a segment by its first point, or a corner, whose inner corner every cut around it passes
    // through.
    internal enum LinePart : byte
    {
        Segment,
        Corner,
        InnerCorner,
    }

    internal struct LineOwner
    {
        public LinePart part;
        public int index;

        public LineOwner(LinePart part, int index)
        {
            this.part = part;
            this.index = index;
        }

        public void Deconstruct(out LinePart part, out int index)
        {
            part = this.part;
            index = this.index;
        }
    }

    internal struct LineMeshBuilder : IDisposable
    {
        const float MaxTurn = 179f;

        public float Width;
        public int AngleDivisions;
        public NativeArray<LineVertex> Vertices;
        public NativeArray<int> Triangles;
        public NativeArray<LineOwner> Owners;
        // Along the centerline to each point.
        public NativeArray<float> Distances;
        // Per point, for its corner: where the inner corner sits along each segment, the direction in, the outer side
        // before the turn, the angle turned and the inner corner itself. The ends have none.
        public NativeArray<float> InnerOffsets;
        public NativeArray<Vector3> InDirections;
        public NativeArray<Vector3> OuterIns;
        public NativeArray<float> TurnAngles;
        public NativeArray<Vector3> InnerCorners;

        NativeArray<float> miterHalfAngles;
        NativeArray<float> miterOffsets;
        NativeArray<int> turns;
        // The vertex and index counts and the bounds, as a build leaves them.
        NativeArray<int> counts;
        NativeArray<Bounds> bounds;
        LineOwner owner;
        // The path's arrays, which a job holds already; two holds of one array would be taken for aliasing.
        [NativeDisableContainerSafetyRestriction] NativeArray<Vector3> positions;
        [NativeDisableContainerSafetyRestriction] NativeArray<Color> inColors;
        [NativeDisableContainerSafetyRestriction] NativeArray<Color> outColors;
        [NativeDisableContainerSafetyRestriction] NativeArray<Vector3> pointNormals;
        [NativeDisableContainerSafetyRestriction] NativeArray<bool> corners;
        float half;
        int vertexCount;
        int indexCount;

        public int VertexCount => counts[0];
        public int IndexCount => counts[1];
        public Bounds Bounds => bounds[0];

        // Room for a line of as many points as the path has room for: a segment makes up to two knots, and a corner up to
        // its arc and six more vertices and as many triangles. Only a Linear point's corner is rounded; any other has an arc
        // of up to two steps.
        public void Reserve(LinePath path)
        {
            positions = path.Positions;
            inColors = path.InColors;
            outColors = path.OutColors;
            pointNormals = path.Normals;
            corners = path.Corners;
            int points = path.Positions.Length;
            int segments = Mathf.Max(points - 1, 0);
            int cornerCount = Mathf.Max(points - 2, 0);
            int rounded = Mathf.Min(path.LinearPoints, cornerCount);
            int arcs = cornerCount * 2 + rounded * (2 * Mathf.Max(AngleDivisions, 1) - 2);
            NativeArrays.Reserve(ref Vertices, segments * 4 + cornerCount * 6 + arcs);
            NativeArrays.Reserve(ref Owners, Vertices.Length);
            NativeArrays.Reserve(ref Triangles, (segments * 2 + cornerCount * 6 + arcs) * 3);
            NativeArrays.Reserve(ref Distances, points);
            NativeArrays.Reserve(ref InnerOffsets, points);
            NativeArrays.Reserve(ref InDirections, points);
            NativeArrays.Reserve(ref OuterIns, points);
            NativeArrays.Reserve(ref TurnAngles, points);
            NativeArrays.Reserve(ref InnerCorners, points);
            NativeArrays.Reserve(ref miterHalfAngles, points);
            NativeArrays.Reserve(ref miterOffsets, points);
            NativeArrays.Reserve(ref turns, points);
            NativeArrays.Reserve(ref counts, 2);
            NativeArrays.Reserve(ref bounds, 1);
        }

        // Each point's normal is the side its face shows; the width spreads across it.
        public void Build(LinePath path)
        {
            int count = path.Count;
            positions = path.Positions.GetSubArray(0, count);
            inColors = path.InColors.GetSubArray(0, count);
            outColors = path.OutColors.GetSubArray(0, count);
            pointNormals = path.Normals.GetSubArray(0, count);
            corners = path.Corners.GetSubArray(0, count);
            vertexCount = 0;
            indexCount = 0;
            if (count >= 2)
            {
                AddLine();
            }
            counts[0] = vertexCount;
            counts[1] = indexCount;
        }

        void AddLine()
        {
            half = Width * 0.5f;
            MeasureCorners();

            int last = positions.Length - 1;
            Distances[0] = 0f;
            for (int i = 1; i <= last; i++)
            {
                Distances[i] = Distances[i - 1] + Vector3.Distance(positions[i - 1], positions[i]);
            }

            // The ends of the line have no corner to catch up on, so their knots are the ends themselves.
            var knots = AddKnots(1, 0f);
            for (int i = 1; i <= last; i++)
            {
                if (knots.startRight != knots.endRight)
                {
                    AddQuad(knots.startRight, knots.startLeft, knots.endRight, knots.endLeft, -1);
                }

                if (i == last)
                {
                    break;
                }

                var next = AddKnots(i + 1, Distances[i]);
                AddCorner(i, Distances[i], knots.endRight, knots.endLeft, next.startRight, next.startLeft);
                knots = next;
            }

            Vector3 min = Vertices[0].position;
            Vector3 max = min;
            for (int v = 1; v < vertexCount; v++)
            {
                min = Vector3.Min(min, Vertices[v].position);
                max = Vector3.Max(max, Vertices[v].position);
            }
            bounds[0] = new Bounds((min + max) * 0.5f, max - min);
        }

        public void Dispose()
        {
            NativeArrays.Free(ref Vertices);
            NativeArrays.Free(ref Triangles);
            NativeArrays.Free(ref Owners);
            NativeArrays.Free(ref Distances);
            NativeArrays.Free(ref InnerOffsets);
            NativeArrays.Free(ref InDirections);
            NativeArrays.Free(ref OuterIns);
            NativeArrays.Free(ref TurnAngles);
            NativeArrays.Free(ref InnerCorners);
            NativeArrays.Free(ref miterHalfAngles);
            NativeArrays.Free(ref miterOffsets);
            NativeArrays.Free(ref turns);
            NativeArrays.Free(ref counts);
            NativeArrays.Free(ref bounds);
        }

        // The inner edge has no length at a corner, so the inner corner takes the point's color and u, and the change the
        // centerline makes around the corner is caught up on the inner edge between it and a knot at twice its offset;
        // between the knots both edges follow the centerline exactly. When the knots of both ends do not fit on the segment
        // they merge into one, and its ends slide along each edge towards where the catch-up spreads evenly over that edge.
        (int startRight, int startLeft, int endRight, int endLeft) AddKnots(int end, float distance)
        {
            owner = new LineOwner(LinePart.Segment, end - 1);
            float length = Vector3.Distance(positions[end - 1], positions[end]);
            float startOffset = InnerOffsets[end - 1];
            float endOffset = InnerOffsets[end];
            float sum = startOffset + endOffset;
            float scale = sum > 0f ? Mathf.Min(2f, length / sum) : 2f;
            float spread = sum > 0f ? Mathf.Clamp01(2f - length / sum) : 0f;

            var (startRight, startLeft) = AddKnot(end, distance, startOffset * scale, spread);
            if (spread > 0f && end < positions.Length - 1)
            {
                return (startRight, startLeft, startRight, startLeft);
            }
            var (endRight, endLeft) = AddKnot(end, distance, length - endOffset * scale, spread);
            return (startRight, startLeft, endRight, endLeft);
        }

        (int right, int left) AddKnot(int end, float distance, float at, float spread)
        {
            Vector3 start = positions[end - 1];
            Vector3 segment = positions[end] - start;
            float length = segment.magnitude;
            Vector3 direction = segment / length;
            float startOffset = InnerOffsets[end - 1];
            float endOffset = InnerOffsets[end];
            float rightFrom = turns[end - 1] < 0 ? startOffset : 0f;
            float rightTo = turns[end] < 0 ? length - endOffset : length;
            float leftFrom = turns[end - 1] > 0 ? startOffset : 0f;
            float leftTo = turns[end] > 0 ? length - endOffset : length;

            float t = at / length;
            float rightAt = Mathf.Lerp(at, Mathf.Lerp(rightFrom, rightTo, t), spread);
            float leftAt = Mathf.Lerp(at, Mathf.Lerp(leftFrom, leftTo, t), spread);
            Color color = Color.Lerp(outColors[end - 1], inColors[end], t);
            Vector3 normal = Slerp(pointNormals[end - 1], pointNormals[end], t);
            Vector3 right = Vector3.Cross(normal, direction).normalized * half;
            return (AddVertex(start + direction * rightAt + right, normal, distance + at, 0f, color),
                AddVertex(start + direction * leftAt - right, normal, distance + at, 1f, color));
        }

        // Only the line from the inner corner through the point takes the point's color and u. On each side of it, each edge
        // runs evenly from there to the knot, so the outer edge also spreads the arc over its neighbouring straight part.
        // Where the color steps at the point, that line is where it steps, so each side gets its own copy of its vertices.
        void AddCorner(int i, float distance, int inRight, int inLeft, int outRight, int outLeft)
        {
            Vector3 position = positions[i];
            Vector3 normal = pointNormals[i];
            Vector3 inDirection = InDirections[i];
            Vector3 outDirection = (positions[i + 1] - position).normalized;
            bool turnsLeft = turns[i] > 0;
            Vector3 outerIn = OuterIns[i];
            float angle = TurnAngles[i];

            float halfAngle = Mathf.Abs(angle) * 0.5f * Mathf.Deg2Rad;
            Vector3 innerPosition = InnerCorners[i];
            float innerV = turnsLeft ? 1f : 0f;
            bool split = inColors[i] != outColors[i];
            owner = new LineOwner(LinePart.InnerCorner, i);
            int innerIn = AddVertex(innerPosition, normal, distance, innerV, inColors[i]);
            int innerOut = split ? AddVertex(innerPosition, normal, distance, innerV, outColors[i]) : innerIn;
            owner = new LineOwner(LinePart.Corner, i);
            // The arc fans out from the corner point itself so v grows with the distance from the centerline
            // and the edges keep their thickness around the arc.
            int centerIn = AddVertex(position, normal, distance, 0.5f, inColors[i]);
            int centerOut = split ? AddVertex(position, normal, distance, 0.5f, outColors[i]) : centerIn;

            int outerInKnot = turnsLeft ? inRight : inLeft;
            int outerOutKnot = turnsLeft ? outRight : outLeft;
            float inCatch = distance - Vertices[outerInKnot].uv.x;
            float outCatch = Vertices[outerOutKnot].uv.x - distance;
            float halfArc = half * halfAngle;
            float inOuter = Vector3.Dot(position - Vertices[outerInKnot].position, inDirection) + halfArc;
            float outOuter = Vector3.Dot(Vertices[outerOutKnot].position - position, outDirection) + halfArc;
            float inLength = Vector3.Distance(positions[i - 1], position);
            float outLength = Vector3.Distance(position, positions[i + 1]);

            // An even count puts a vertex on the middle of the arc, where the point's color is exact.
            int divisions = corners[i] ? AngleDivisions : 0;
            int steps = divisions > 0 ? 2 * Mathf.CeilToInt(Mathf.Abs(angle) / 180f * divisions)
                : angle != 0f ? 1 : 0;
            // A cut corner gets a vertex in the middle of its cut, for the color to step at.
            bool chord = split && steps == 1;
            if (chord)
            {
                steps = 2;
            }
            int middle = steps / 2;
            int firstArc = vertexCount;
            int ArcIn(int k) => firstArc + (split && k > middle ? k + 1 : k);
            int ArcOut(int k) => firstArc + (split && k >= middle ? k + 1 : k);
            for (int k = 0; k <= steps; k++)
            {
                float t = steps == 0 ? 0.5f : (float)k / steps;
                float fromMiddle = (t * 2f - 1f) * halfArc;
                float offset = fromMiddle < 0f ? inCatch * fromMiddle / inOuter : fromMiddle > 0f ? outCatch * fromMiddle / outOuter : 0f;
                Color color = offset < 0f ? Color.Lerp(outColors[i - 1], inColors[i], 1f + offset / inLength)
                    : Color.Lerp(outColors[i], inColors[i + 1], offset / outLength);
                Vector3 arc = chord && k == 1
                    ? (outerIn + Rotate(outerIn, -normal, angle)) * (half * 0.5f)
                    : Rotate(outerIn, -normal, angle * t) * half;
                float v = turnsLeft ? 0f : 1f;
                if (split && k == middle)
                {
                    AddVertex(position + arc, normal, distance + offset, v, inColors[i]);
                }
                AddVertex(position + arc, normal, distance + offset, v, color);
                if (k > 0)
                {
                    bool inSide = k <= middle;
                    int center = inSide ? centerIn : centerOut;
                    int previous = inSide ? ArcIn(k - 1) : ArcOut(k - 1);
                    int current = inSide ? ArcIn(k) : ArcOut(k);
                    if (turnsLeft)
                    {
                        AddTriangle(center, current, previous);
                    }
                    else
                    {
                        AddTriangle(center, previous, current);
                    }
                }
            }

            int firstArcIn = ArcIn(0);
            int lastArc = ArcOut(steps);
            if (turnsLeft)
            {
                AddQuad(inRight, inLeft, firstArcIn, innerIn, innerIn);
                AddTriangle(innerIn, centerIn, firstArcIn);
                AddTriangle(innerOut, lastArc, centerOut);
                AddQuad(lastArc, innerOut, outRight, outLeft, innerOut);
                return;
            }

            AddQuad(inRight, inLeft, innerIn, firstArcIn, innerIn);
            AddTriangle(innerIn, firstArcIn, centerIn);
            AddTriangle(innerOut, centerOut, lastArc);
            AddQuad(innerOut, lastArc, outRight, outLeft, innerOut);
        }

        // Each corner is needed by the segments on both sides of it and by the corner itself, so it is worked out once here.
        void MeasureCorners()
        {
            int last = positions.Length - 1;
            for (int i = 0; i <= last; i++)
            {
                bool end = i == 0 || i == last;
                float halfAngle = end ? 0f : MiterHalfAngle(i);
                miterHalfAngles[i] = halfAngle;
                miterOffsets[i] = end ? 0f : half * Mathf.Tan(halfAngle);
                turns[i] = end ? 0 : Turn(i);
            }
            for (int i = 0; i <= last; i++)
            {
                InnerOffsets[i] = InnerOffset(i);
            }

            for (int i = 0; i <= last; i++)
            {
                if (i == 0 || i == last)
                {
                    InDirections[i] = Vector3.zero;
                    OuterIns[i] = Vector3.zero;
                    TurnAngles[i] = 0f;
                    InnerCorners[i] = positions[i];
                    continue;
                }
                Vector3 normal = pointNormals[i];
                Vector3 inDirection = (positions[i] - positions[i - 1]).normalized;
                Vector3 outDirection = (positions[i + 1] - positions[i]).normalized;
                float side = turns[i] > 0 ? 1f : -1f;
                Vector3 outerIn = Vector3.Cross(normal, inDirection).normalized * side;
                Vector3 outerOut = Vector3.Cross(normal, outDirection).normalized * side;
                // Taken from the same angle as the offset, so a nearly straight corner cannot pair an offset with a zero sine.
                float innerDistance = InnerOffsets[i] > 0f ? InnerOffsets[i] / Mathf.Sin(miterHalfAngles[i]) : half;
                InDirections[i] = inDirection;
                OuterIns[i] = outerIn;
                TurnAngles[i] = Vector3.SignedAngle(outerIn, outerOut, -normal);
                InnerCorners[i] = positions[i] - (outerIn + outerOut).normalized * innerDistance;
            }
        }

        // Where the inner edges meet, measured along the segments, shrunk in proportion with the neighbouring corners
        // when together they would not fit on a segment.
        float InnerOffset(int i)
        {
            float offset = miterOffsets[i];
            if (offset == 0f)
            {
                return 0f;
            }
            float inFit = Vector3.Distance(positions[i - 1], positions[i]) / (miterOffsets[i - 1] + offset);
            float outFit = Vector3.Distance(positions[i], positions[i + 1]) / (offset + miterOffsets[i + 1]);
            return offset * Mathf.Min(1f, Mathf.Min(inFit, outFit));
        }

        float MiterHalfAngle(int i)
        {
            float turn = Vector3.Angle(positions[i] - positions[i - 1], positions[i + 1] - positions[i]);
            return Mathf.Min(turn, MaxTurn) * 0.5f * Mathf.Deg2Rad;
        }

        int Turn(int i)
        {
            Vector3 cross = Vector3.Cross(positions[i] - positions[i - 1], positions[i + 1] - positions[i]);
            return Vector3.Dot(cross, pointNormals[i]) <= 0f ? 1 : -1;
        }

        int AddVertex(Vector3 position, Vector3 normal, float u, float v, Color color)
        {
            Vertices[vertexCount] = new LineVertex { position = position, normal = normal, color = color, uv = new Vector2(u, v) };
            Owners[vertexCount] = owner;
            return vertexCount++;
        }

        // A quad next to an inner corner can be concave there, so it is split from that corner to stay front-facing.
        void AddQuad(int right0, int left0, int right1, int left1, int pivot)
        {
            if (pivot == right0 || pivot == left1)
            {
                AddTriangle(right0, left0, left1);
                AddTriangle(right0, left1, right1);
                return;
            }
            AddTriangle(right0, left0, right1);
            AddTriangle(left0, left1, right1);
        }

        void AddTriangle(int a, int b, int c)
        {
            Triangles[indexCount++] = a;
            Triangles[indexCount++] = b;
            Triangles[indexCount++] = c;
        }

        // Unity's own Vector3.Slerp and Quaternion.AngleAxis are native calls, which Burst cannot compile.
        internal static Vector3 Rotate(Vector3 vector, Vector3 axis, float degrees)
        {
            float radians = degrees * Mathf.Deg2Rad;
            float cos = Mathf.Cos(radians);
            float sin = Mathf.Sin(radians);
            return vector * cos + Vector3.Cross(axis, vector) * sin + axis * (Vector3.Dot(axis, vector) * (1f - cos));
        }

        // For unit vectors. Opposite ones have no one way between them, and take the nearer.
        static Vector3 Slerp(Vector3 from, Vector3 to, float t)
        {
            float dot = Mathf.Clamp(Vector3.Dot(from, to), -1f, 1f);
            Vector3 across = to - from * dot;
            if (across.sqrMagnitude < 1e-12f)
            {
                return t < 0.5f ? from : to;
            }
            float angle = Mathf.Acos(dot) * t;
            return from * Mathf.Cos(angle) + across.normalized * Mathf.Sin(angle);
        }
    }
}
