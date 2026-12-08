using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace NEKOLOGICAL.nLineRenderer
{
    internal class LineMeshBuilder
    {
        const float MaxTurn = 179f;

        readonly List<Vector3> vertices = new();
        readonly List<Vector3> normals = new();
        readonly List<Vector2> uvs = new();
        readonly List<Color> colors = new();
        readonly List<int> triangles = new();
        readonly List<float> miterHalfAngles = new();
        readonly List<float> miterOffsets = new();
        readonly List<float> innerOffsets = new();
        readonly List<int> turns = new();
        List<Vector3> positions;
        List<Color> inColors;
        List<Color> outColors;
        List<Vector3> pointNormals;
        List<bool> corners;
        float half;
        int angleDivisions;

        // Each point's normal is the side its face shows; the width spreads across it.
        public void Build(LinePath path, float width, int angleDivisions, Mesh mesh)
        {
            mesh.Clear();
            positions = path.Positions;
            inColors = path.InColors;
            outColors = path.OutColors;
            pointNormals = path.Normals;
            corners = path.Corners;
            if (positions.Count < 2)
            {
                return;
            }

            vertices.Clear();
            normals.Clear();
            uvs.Clear();
            colors.Clear();
            triangles.Clear();
            half = width * 0.5f;
            this.angleDivisions = angleDivisions;
            MeasureCorners();

            int last = positions.Count - 1;
            var (startRight, startLeft) = AddPair(positions[0], positions[1] - positions[0], pointNormals[0], 0f, outColors[0]);
            var knots = AddKnots(1, 0f);
            AddQuad(startRight, startLeft, knots.startRight, knots.startLeft, -1);
            float distance = 0f;
            for (int i = 1; i <= last; i++)
            {
                if (knots.startRight != knots.endRight)
                {
                    AddQuad(knots.startRight, knots.startLeft, knots.endRight, knots.endLeft, -1);
                }

                distance += Vector3.Distance(positions[i - 1], positions[i]);
                if (i == last)
                {
                    var (right, left) = AddPair(positions[i], positions[i] - positions[i - 1], pointNormals[i], distance, inColors[i]);
                    AddQuad(knots.endRight, knots.endLeft, right, left, -1);
                    break;
                }

                var next = AddKnots(i + 1, distance);
                AddCorner(i, distance, knots.endRight, knots.endLeft, next.startRight, next.startLeft);
                knots = next;
            }

            // 16-bit indices would wrap around past this many vertices.
            mesh.indexFormat = vertices.Count > ushort.MaxValue ? IndexFormat.UInt32 : IndexFormat.UInt16;
            mesh.SetVertices(vertices);
            mesh.SetNormals(normals);
            mesh.SetUVs(0, uvs);
            mesh.SetColors(colors);
            mesh.SetTriangles(triangles, 0);
        }

        (int right, int left) AddPair(Vector3 position, Vector3 direction, Vector3 normal, float distance, Color color)
        {
            Vector3 right = Vector3.Cross(normal, direction).normalized * half;
            return (AddVertex(position + right, normal, distance, 0f, color), AddVertex(position - right, normal, distance, 1f, color));
        }

        // The inner edge has no length at a corner, so the inner corner takes the point's color and u, and the change the
        // centerline makes around the corner is caught up on the inner edge between it and a knot at twice its offset;
        // between the knots both edges follow the centerline exactly. When the knots of both ends do not fit on the segment
        // they merge into one, and its ends slide along each edge towards where the catch-up spreads evenly over that edge.
        (int startRight, int startLeft, int endRight, int endLeft) AddKnots(int end, float distance)
        {
            Vector3 start = positions[end - 1];
            Vector3 segment = positions[end] - start;
            float length = segment.magnitude;
            Vector3 direction = segment / length;

            float startOffset = innerOffsets[end - 1];
            float endOffset = innerOffsets[end];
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
            if (spread > 0f)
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
            Vector3 inDirection = (position - positions[i - 1]).normalized;
            Vector3 outDirection = (positions[i + 1] - position).normalized;
            bool turnsLeft = turns[i] > 0;
            float side = turnsLeft ? 1f : -1f;
            Vector3 outerIn = Vector3.Cross(normal, inDirection).normalized * side;
            Vector3 outerOut = Vector3.Cross(normal, outDirection).normalized * side;
            float angle = Vector3.SignedAngle(outerIn, outerOut, -normal);

            float innerOffset = innerOffsets[i];
            float halfAngle = Mathf.Abs(angle) * 0.5f * Mathf.Deg2Rad;
            // Taken from the same angle as the offset, so a nearly straight corner cannot pair an offset with a zero sine.
            float innerDistance = innerOffset > 0f ? innerOffset / Mathf.Sin(miterHalfAngles[i]) : half;
            Vector3 innerPosition = position - (outerIn + outerOut).normalized * innerDistance;
            float innerV = turnsLeft ? 1f : 0f;
            bool split = inColors[i] != outColors[i];
            int innerIn = AddVertex(innerPosition, normal, distance, innerV, inColors[i]);
            int innerOut = split ? AddVertex(innerPosition, normal, distance, innerV, outColors[i]) : innerIn;
            // The arc fans out from the corner point itself so v grows with the distance from the centerline
            // and the edges keep their thickness around the arc.
            int centerIn = AddVertex(position, normal, distance, 0.5f, inColors[i]);
            int centerOut = split ? AddVertex(position, normal, distance, 0.5f, outColors[i]) : centerIn;

            int outerInKnot = turnsLeft ? inRight : inLeft;
            int outerOutKnot = turnsLeft ? outRight : outLeft;
            float inCatch = distance - uvs[outerInKnot].x;
            float outCatch = uvs[outerOutKnot].x - distance;
            float halfArc = half * halfAngle;
            float inOuter = Vector3.Dot(position - vertices[outerInKnot], inDirection) + halfArc;
            float outOuter = Vector3.Dot(vertices[outerOutKnot] - position, outDirection) + halfArc;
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
            int firstArc = vertices.Count;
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
            innerOffsets.Clear();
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
                innerOffsets.Add(InnerOffset(i));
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

        int AddVertex(Vector3 vertex, Vector3 normal, float u, float v, Color color)
        {
            vertices.Add(vertex);
            normals.Add(normal);
            uvs.Add(new Vector2(u, v));
            colors.Add(color);
            return vertices.Count - 1;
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
            triangles.Add(a);
            triangles.Add(b);
            triangles.Add(c);
        }
    }
}
