using System.Collections.Generic;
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

    internal class LineMeshBuilder
    {
        const float MaxTurn = 179f;

        public readonly List<LineVertex> Vertices = new();
        public readonly List<int> Triangles = new();
        public readonly List<(LinePart part, int index)> Owners = new();
        // Along the centerline to each point.
        public readonly List<float> Distances = new();
        // Per point, for its corner: where the inner corner sits along each segment, the direction in, the outer side
        // before the turn, the angle turned and the inner corner itself. The ends have none.
        public readonly List<float> InnerOffsets = new();
        public readonly List<Vector3> InDirections = new();
        public readonly List<Vector3> OuterIns = new();
        public readonly List<float> TurnAngles = new();
        public readonly List<Vector3> InnerCorners = new();
        public Bounds Bounds { get; private set; }

        readonly List<float> miterHalfAngles = new();
        readonly List<float> miterOffsets = new();
        readonly List<int> turns = new();
        (LinePart part, int index) owner;
        List<Vector3> positions;
        List<Color> inColors;
        List<Color> outColors;
        List<Vector3> pointNormals;
        List<bool> corners;
        float half;
        int angleDivisions;

        // Each point's normal is the side its face shows; the width spreads across it.
        public void Build(LinePath path, float width, int angleDivisions)
        {
            positions = path.Positions;
            inColors = path.InColors;
            outColors = path.OutColors;
            pointNormals = path.Normals;
            corners = path.Corners;
            Vertices.Clear();
            Triangles.Clear();
            Owners.Clear();
            if (positions.Count < 2)
            {
                return;
            }

            half = width * 0.5f;
            this.angleDivisions = angleDivisions;
            MeasureCorners();

            int last = positions.Count - 1;
            Distances.Clear();
            Distances.Add(0f);
            for (int i = 1; i <= last; i++)
            {
                Distances.Add(Distances[i - 1] + Vector3.Distance(positions[i - 1], positions[i]));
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
            foreach (LineVertex vertex in Vertices)
            {
                min = Vector3.Min(min, vertex.position);
                max = Vector3.Max(max, vertex.position);
            }
            Bounds = new Bounds((min + max) * 0.5f, max - min);
        }

        // The inner edge has no length at a corner, so the inner corner takes the point's color and u, and the change the
        // centerline makes around the corner is caught up on the inner edge between it and a knot at twice its offset;
        // between the knots both edges follow the centerline exactly. When the knots of both ends do not fit on the segment
        // they merge into one, and its ends slide along each edge towards where the catch-up spreads evenly over that edge.
        (int startRight, int startLeft, int endRight, int endLeft) AddKnots(int end, float distance)
        {
            owner = (LinePart.Segment, end - 1);
            Vector3 start = positions[end - 1];
            Vector3 segment = positions[end] - start;
            float length = segment.magnitude;
            Vector3 direction = segment / length;

            float startOffset = InnerOffsets[end - 1];
            float endOffset = InnerOffsets[end];
            float sum = startOffset + endOffset;
            float scale = sum > 0f ? Mathf.Min(2f, length / sum) : 2f;
            float spread = sum > 0f ? Mathf.Clamp01(2f - length / sum) : 0f;
            int startTurn = turns[end - 1];
            int endTurn = turns[end];
            float rightFrom = startTurn < 0 ? startOffset : 0f;
            float rightTo = endTurn < 0 ? length - endOffset : length;
            float leftFrom = startTurn > 0 ? startOffset : 0f;
            float leftTo = endTurn > 0 ? length - endOffset : length;

            (int, int) AddKnot(float at)
            {
                float t = at / length;
                float rightAt = Mathf.Lerp(at, Mathf.Lerp(rightFrom, rightTo, t), spread);
                float leftAt = Mathf.Lerp(at, Mathf.Lerp(leftFrom, leftTo, t), spread);
                Color color = Color.Lerp(outColors[end - 1], inColors[end], t);
                Vector3 normal = Vector3.Slerp(pointNormals[end - 1], pointNormals[end], t);
                Vector3 right = Vector3.Cross(normal, direction).normalized * half;
                return (AddVertex(start + direction * rightAt + right, normal, distance + at, 0f, color),
                    AddVertex(start + direction * leftAt - right, normal, distance + at, 1f, color));
            }

            var (startRight, startLeft) = AddKnot(startOffset * scale);
            if (spread > 0f && end < positions.Count - 1)
            {
                return (startRight, startLeft, startRight, startLeft);
            }
            var (endRight, endLeft) = AddKnot(length - endOffset * scale);
            return (startRight, startLeft, endRight, endLeft);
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
            owner = (LinePart.InnerCorner, i);
            int innerIn = AddVertex(innerPosition, normal, distance, innerV, inColors[i]);
            int innerOut = split ? AddVertex(innerPosition, normal, distance, innerV, outColors[i]) : innerIn;
            owner = (LinePart.Corner, i);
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
            int divisions = corners[i] ? angleDivisions : 0;
            int steps = divisions > 0 ? 2 * Mathf.CeilToInt(Mathf.Abs(angle) / 180f * divisions)
                : angle != 0f ? 1 : 0;
            // A cut corner gets a vertex in the middle of its cut, for the color to step at.
            bool chord = split && steps == 1;
            if (chord)
            {
                steps = 2;
            }
            int middle = steps / 2;
            int firstArc = Vertices.Count;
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
                    ? (outerIn + Quaternion.AngleAxis(angle, -normal) * outerIn) * (half * 0.5f)
                    : Quaternion.AngleAxis(angle * t, -normal) * outerIn * half;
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
            miterHalfAngles.Clear();
            miterOffsets.Clear();
            InnerOffsets.Clear();
            turns.Clear();
            int last = positions.Count - 1;
            for (int i = 0; i <= last; i++)
            {
                bool end = i == 0 || i == last;
                float halfAngle = end ? 0f : MiterHalfAngle(i);
                miterHalfAngles.Add(halfAngle);
                miterOffsets.Add(end ? 0f : half * Mathf.Tan(halfAngle));
                turns.Add(end ? 0 : Turn(i));
            }
            for (int i = 0; i <= last; i++)
            {
                InnerOffsets.Add(InnerOffset(i));
            }

            InDirections.Clear();
            OuterIns.Clear();
            TurnAngles.Clear();
            InnerCorners.Clear();
            for (int i = 0; i <= last; i++)
            {
                if (i == 0 || i == last)
                {
                    InDirections.Add(Vector3.zero);
                    OuterIns.Add(Vector3.zero);
                    TurnAngles.Add(0f);
                    InnerCorners.Add(positions[i]);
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
                InDirections.Add(inDirection);
                OuterIns.Add(outerIn);
                TurnAngles.Add(Vector3.SignedAngle(outerIn, outerOut, -normal));
                InnerCorners.Add(positions[i] - (outerIn + outerOut).normalized * innerDistance);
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
            Vertices.Add(new LineVertex { position = position, normal = normal, color = color, uv = new Vector2(u, v) });
            Owners.Add(owner);
            return Vertices.Count - 1;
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
            Triangles.Add(a);
            Triangles.Add(b);
            Triangles.Add(c);
        }
    }
}
