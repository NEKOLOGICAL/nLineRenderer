using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using UnityEngine;
using UnityEngine.Rendering;

namespace NEKOLOGICAL.nLineRenderer
{
    internal class LineMeshBuilder
    {
        const float MaxTurn = 179f;
        const MeshUpdateFlags UpdateFlags = MeshUpdateFlags.DontValidateIndices | MeshUpdateFlags.DontRecalculateBounds;

        // What a vertex was made for: a segment by its first point, or a corner, whose inner corner every cut around it
        // passes through.
        enum Part : byte
        {
            Segment,
            Corner,
            InnerCorner,
        }

        [StructLayout(LayoutKind.Sequential)]
        struct Vertex
        {
            public Vector3 position;
            public Vector3 normal;
            public Color color;
            public Vector2 uv;
        }

        static readonly VertexAttributeDescriptor[] Layout =
        {
            new(VertexAttribute.Position),
            new(VertexAttribute.Normal),
            new(VertexAttribute.Color, VertexAttributeFormat.Float32, 4),
            new(VertexAttribute.TexCoord0, VertexAttributeFormat.Float32, 2),
        };

        readonly List<Vertex> vertices = new();
        readonly List<int> triangles = new();
        readonly List<float> distances = new();
        readonly List<float> miterHalfAngles = new();
        readonly List<float> miterOffsets = new();
        readonly List<float> innerOffsets = new();
        readonly List<int> turns = new();
        readonly List<Vector3> inDirections = new();
        readonly List<Vector3> outerIns = new();
        readonly List<float> turnAngles = new();
        readonly List<Vector3> innerCorners = new();
        readonly List<(Part part, int index)> owners = new();
        (Part part, int index) owner;
        List<Vector3> positions;
        List<Color> inColors;
        List<Color> outColors;
        List<Vector3> pointNormals;
        List<bool> corners;
        List<float> times;
        float half;
        int angleDivisions;
        Bounds bounds;
        int allocated;
        int indicesAllocated;
        IndexFormat indexFormat;
        readonly List<ushort> shortIndices = new();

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

        readonly List<Vertex> cut = new();
        readonly List<int> drawn = new();
        readonly float[] breaks = new float[4];
        readonly Vector3[] breakPoints = new Vector3[4];
        readonly Vector3[] breakDirections = new Vector3[4];
        // The corner a cut turns about, or -1, and how far through its turn it is.
        readonly int[] breakCorners = new int[4];
        readonly float[] breakTurns = new float[4];
        readonly Vertex[] polygon = new Vertex[8];
        readonly Vertex[] clipped = new Vertex[8];
        readonly float[] polygonMeasures = new float[8];
        readonly float[] clippedMeasures = new float[8];
        float fadeStart;
        float fadeEnd;
        float fadeInLength;
        float fadeOutLength;

        public int VertexCount => vertices.Count;

        // Each point's normal is the side its face shows; the width spreads across it.
        public void Build(LinePath path, float width, int angleDivisions, Mesh mesh)
        {
            positions = path.Positions;
            inColors = path.InColors;
            outColors = path.OutColors;
            pointNormals = path.Normals;
            corners = path.Corners;
            times = path.Times;
            vertices.Clear();
            triangles.Clear();
            owners.Clear();
            measured = false;
            if (positions.Count < 2)
            {
                mesh.Clear();
                allocated = 0;
                indicesAllocated = 0;
                return;
            }

            half = width * 0.5f;
            this.angleDivisions = angleDivisions;
            MeasureCorners();

            int last = positions.Count - 1;
            distances.Clear();
            distances.Add(0f);
            for (int i = 1; i <= last; i++)
            {
                distances.Add(distances[i - 1] + Vector3.Distance(positions[i - 1], positions[i]));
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

                var next = AddKnots(i + 1, distances[i]);
                AddCorner(i, distances[i], knots.endRight, knots.endLeft, next.startRight, next.startLeft);
                knots = next;
            }

            Vector3 min = vertices[0].position;
            Vector3 max = min;
            foreach (Vertex vertex in vertices)
            {
                min = Vector3.Min(min, vertex.position);
                max = Vector3.Max(max, vertex.position);
            }
            bounds.SetMinMax(min, max);
            Allocate(mesh, vertices.Count);
            mesh.SetVertexBufferData(vertices, 0, 0, vertices.Count, 0, UpdateFlags);
        }

        // Draws the part of the line between start and end. Triangles wholly inside it are drawn as they are; those the cut
        // at the start, the end or an end of a fade crosses, or that a fade falls on, are cut there and the pieces drawn from
        // vertices kept after the line's own.
        public void Fade(LineFadeMode mode, float start, float end, float fadeIn, float fadeOut, Mesh mesh)
        {
            if (vertices.Count == 0)
            {
                return;
            }
            if (start <= 0f && end >= 1f && fadeIn <= 0f && fadeOut <= 0f)
            {
                SetIndices(mesh, triangles, vertices.Count);
                return;
            }

            drawn.Clear();
            cut.Clear();
            if (start < end)
            {
                Measure(mode);
                Cut(start, end, fadeIn, fadeOut);
            }
            if (cut.Count > 0)
            {
                if (Allocate(mesh, vertices.Count + cut.Count))
                {
                    mesh.SetVertexBufferData(vertices, 0, 0, vertices.Count, 0, UpdateFlags);
                }
                mesh.SetVertexBufferData(cut, 0, vertices.Count, cut.Count, 0, UpdateFlags);
            }
            SetIndices(mesh, drawn, vertices.Count + cut.Count);
        }

        // The buffers only grow, as reallocating one every frame costs far more than writing into it.
        bool Allocate(Mesh mesh, int count)
        {
            if (count <= allocated)
            {
                return false;
            }
            allocated = Mathf.Max(count, Mathf.Min(allocated * 2, ushort.MaxValue));
            mesh.SetVertexBufferParams(allocated, Layout);
            // 16-bit indices would wrap around past this many vertices.
            IndexFormat format = allocated > ushort.MaxValue ? IndexFormat.UInt32 : IndexFormat.UInt16;
            if (format != indexFormat)
            {
                indexFormat = format;
                indicesAllocated = 0;
            }
            return true;
        }

        void SetIndices(Mesh mesh, List<int> indices, int vertexCount)
        {
            int count = indices.Count;
            if (count > indicesAllocated)
            {
                indicesAllocated = Mathf.Max(count, indicesAllocated * 2);
                mesh.SetIndexBufferParams(indicesAllocated, indexFormat);
                mesh.subMeshCount = 1;
            }
            if (indexFormat == IndexFormat.UInt16)
            {
                shortIndices.Clear();
                foreach (int index in indices)
                {
                    shortIndices.Add((ushort)index);
                }
                mesh.SetIndexBufferData(shortIndices, 0, 0, count, UpdateFlags);
            }
            else
            {
                mesh.SetIndexBufferData(indices, 0, 0, count, UpdateFlags);
            }
            mesh.SetSubMesh(0, new SubMeshDescriptor(0, count) { bounds = bounds, vertexCount = vertexCount }, UpdateFlags);
            mesh.bounds = bounds;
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
            for (int v = 0; v < vertices.Count; v++)
            {
                var (part, index) = owners[v];
                float from, to;
                if (part == Part.InnerCorner)
                {
                    from = distances[index] - innerOffsets[index];
                    to = distances[index] + innerOffsets[index];
                }
                else
                {
                    from = to = part == Part.Corner ? PassAround(vertices[v].position, index) : PassAlong(vertices[v].position, index);
                }
                measureFroms.Add(MeasureAt(from));
                measureTos.Add(MeasureAt(to));
                measures.Add(MeasureAt((from + to) * 0.5f));
            }

            int count = triangles.Count / 3;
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
            Vector3 middle = Quaternion.AngleAxis(turnAngles[i] * 0.5f, axis) * outerIns[i];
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
                forward = Quaternion.AngleAxis(turnAngles[corner] * turn, -pointNormals[corner]) * inDirections[corner];
                return;
            }
            corner = -1;
            turn = 0f;
            forward = (positions[j + 1] - positions[j]).normalized;
            point = positions[j] + forward * (distance - distances[j]);
        }

        float MeasureAt(float distance)
        {
            int last = distances.Count - 1;
            if (measuredMode == LineFadeMode.Length)
            {
                return distances[last] > 0f ? distance / distances[last] : 0f;
            }
            float span = times[last] - times[0];
            return span > 0f ? (Interpolate(distances, times, distance) - times[0]) / span : 0f;
        }

        float DistanceAt(float measure)
        {
            int last = distances.Count - 1;
            if (measuredMode == LineFadeMode.Length)
            {
                return measure * distances[last];
            }
            return Interpolate(times, distances, Mathf.LerpUnclamped(times[0], times[last], measure));
        }

        // Each point has a distance and a time, both rising; between two points they run evenly together.
        static float Interpolate(List<float> keys, List<float> values, float key)
        {
            int j = Segment(keys, key);
            float span = keys[j + 1] - keys[j];
            return Mathf.LerpUnclamped(values[j], values[j + 1], span > 0f ? (key - keys[j]) / span : 0f);
        }

        // The segment whose keys hold key, or the first or last one when it is outside them.
        static int Segment(List<float> keys, float key)
        {
            int low = 0;
            int high = keys.Count - 1;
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

        void Cut(float start, float end, float fadeIn, float fadeOut)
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
            int count = triangles.Count / 3;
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
            drawn.Add(triangles[t * 3]);
            drawn.Add(triangles[t * 3 + 1]);
            drawn.Add(triangles[t * 3 + 2]);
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
                if (owners[index].part == Part.InnerCorner)
                {
                    innerCorner = index;
                }
            }
            int count = 3;
            Vertex[] piece = polygon;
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
                    Vertex[] target = piece == polygon ? clipped : polygon;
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
            int first = vertices.Count + cut.Count;
            for (int corner = 0; corner < count; corner++)
            {
                Vertex vertex = piece[corner];
                bool atInnerCorner = innerCorner >= 0 && vertex.position == vertices[innerCorner].position;
                vertex.color.a *= Alpha(atInnerCorner ? innerMeasure : pieceMeasures[corner]);
                cut.Add(vertex);
            }
            for (int corner = 1; corner < count - 1; corner++)
            {
                drawn.Add(first);
                drawn.Add(first + corner);
                drawn.Add(first + corner + 1);
            }
        }

        // A cut turning about an inner corner is a ray out from it, but clipping takes the whole line it lies on. Past a
        // quarter turn the half of that line on the inner side reaches back into the line, so a piece that has the inner
        // corner as a vertex is only clipped when the ray itself runs into it. Otherwise it is wholly behind the cut (-1) or
        // ahead of it (1), as its other vertices are turned less or more than the cut about the inner corner; 0 is to clip.
        int WholeSide(Vertex[] piece, int count, int k)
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
        static int Clip(Vertex[] source, float[] sourceMeasures, int count, Vertex[] target, float[] targetMeasures, Vector3 point, Vector3 forward, float at)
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

        static Vertex Lerp(Vertex a, Vertex b, float t) => new()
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

        // The inner edge has no length at a corner, so the inner corner takes the point's color and u, and the change the
        // centerline makes around the corner is caught up on the inner edge between it and a knot at twice its offset;
        // between the knots both edges follow the centerline exactly. When the knots of both ends do not fit on the segment
        // they merge into one, and its ends slide along each edge towards where the catch-up spreads evenly over that edge.
        (int startRight, int startLeft, int endRight, int endLeft) AddKnots(int end, float distance)
        {
            owner = (Part.Segment, end - 1);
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
            Vector3 inDirection = inDirections[i];
            Vector3 outDirection = (positions[i + 1] - position).normalized;
            bool turnsLeft = turns[i] > 0;
            Vector3 outerIn = outerIns[i];
            float angle = turnAngles[i];

            float halfAngle = Mathf.Abs(angle) * 0.5f * Mathf.Deg2Rad;
            Vector3 innerPosition = innerCorners[i];
            float innerV = turnsLeft ? 1f : 0f;
            bool split = inColors[i] != outColors[i];
            owner = (Part.InnerCorner, i);
            int innerIn = AddVertex(innerPosition, normal, distance, innerV, inColors[i]);
            int innerOut = split ? AddVertex(innerPosition, normal, distance, innerV, outColors[i]) : innerIn;
            owner = (Part.Corner, i);
            // The arc fans out from the corner point itself so v grows with the distance from the centerline
            // and the edges keep their thickness around the arc.
            int centerIn = AddVertex(position, normal, distance, 0.5f, inColors[i]);
            int centerOut = split ? AddVertex(position, normal, distance, 0.5f, outColors[i]) : centerIn;

            int outerInKnot = turnsLeft ? inRight : inLeft;
            int outerOutKnot = turnsLeft ? outRight : outLeft;
            float inCatch = distance - vertices[outerInKnot].uv.x;
            float outCatch = vertices[outerOutKnot].uv.x - distance;
            float halfArc = half * halfAngle;
            float inOuter = Vector3.Dot(position - vertices[outerInKnot].position, inDirection) + halfArc;
            float outOuter = Vector3.Dot(vertices[outerOutKnot].position - position, outDirection) + halfArc;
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

            inDirections.Clear();
            outerIns.Clear();
            turnAngles.Clear();
            innerCorners.Clear();
            for (int i = 0; i <= last; i++)
            {
                if (i == 0 || i == last)
                {
                    inDirections.Add(Vector3.zero);
                    outerIns.Add(Vector3.zero);
                    turnAngles.Add(0f);
                    innerCorners.Add(positions[i]);
                    continue;
                }
                Vector3 normal = pointNormals[i];
                Vector3 inDirection = (positions[i] - positions[i - 1]).normalized;
                Vector3 outDirection = (positions[i + 1] - positions[i]).normalized;
                float side = turns[i] > 0 ? 1f : -1f;
                Vector3 outerIn = Vector3.Cross(normal, inDirection).normalized * side;
                Vector3 outerOut = Vector3.Cross(normal, outDirection).normalized * side;
                // Taken from the same angle as the offset, so a nearly straight corner cannot pair an offset with a zero sine.
                float innerDistance = innerOffsets[i] > 0f ? innerOffsets[i] / Mathf.Sin(miterHalfAngles[i]) : half;
                inDirections.Add(inDirection);
                outerIns.Add(outerIn);
                turnAngles.Add(Vector3.SignedAngle(outerIn, outerOut, -normal));
                innerCorners.Add(positions[i] - (outerIn + outerOut).normalized * innerDistance);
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
            vertices.Add(new Vertex { position = position, normal = normal, color = color, uv = new Vector2(u, v) });
            owners.Add(owner);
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
