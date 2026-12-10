using System;
using Unity.Collections;
using Unity.Jobs;
using UnityEngine;
using UnityEngine.Rendering;

namespace NEKOLOGICAL.nLineRenderer
{
    [ExecuteAlways]
    [RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
    public class NLineRenderer : MonoBehaviour
    {
        [SerializeField] float m_Width = 1f;
        [SerializeField, Min(0f)] float m_LengthDivisions = 4f;
        [SerializeField, Range(0, 24)] int m_AngleDivisions = 6;
        [SerializeField] LinePoint[] m_Points =
        {
            new(Vector3.zero, Color.white, 0f),
            new(Vector3.right, Color.white, 1f),
        };
        [SerializeField] LineFacing m_Facing;
        [SerializeField] Camera m_Camera;
        [SerializeField] LineFadeMode m_FadeMode;
        [SerializeField, Range(0f, 1f)] float m_VisibleStart;
        [SerializeField, Range(0f, 1f)] float m_VisibleEnd = 1f;
        [SerializeField, Range(0f, 1f)] float m_FadeIn;
        [SerializeField, Range(0f, 1f)] float m_FadeOut;

        LinePath path;
        LineMeshBuilder builder;
        LineCutter cutter;
        // The last job, kept for what it was set to do once it is done.
        LineJob job;
        JobHandle running;
        bool scheduled;
        Mesh mesh;
        LineMesh lineMesh;
        // Points changed: the curve is sampled again. dirty: the mesh is built again from the samples. fadeDirty: only
        // the visible part of the mesh is cut again.
        bool pointsDirty;
        bool dirty;
        bool fadeDirty;
        Vector3 facedViewer;
        bool facedOrthographic;
        bool warnedLargeMesh;
        // A segment with a Curve end is shaped by its time, so the line is not drawn until that time rises.
        bool timesInvalid;
        bool warnedTimes;
        int validatedCount;

        public float width
        {
            get => m_Width;
            set
            {
                m_Width = value;
                dirty = true;
            }
        }

        // How many pieces a curved segment is split into per unit of length; 0 joins its points with straight lines.
        public float lengthDivisions
        {
            get => m_LengthDivisions;
            set
            {
                m_LengthDivisions = Mathf.Max(0f, value);
                pointsDirty = true;
            }
        }

        // How many pieces rounded corners are split into per 90 degrees of turn; 0 cuts corners off straight.
        // Only corners at Linear points are rounded; a curve is already smooth elsewhere.
        public int angleDivisions
        {
            get => m_AngleDivisions;
            set
            {
                m_AngleDivisions = Mathf.Max(0, value);
                dirty = true;
            }
        }

        public LineFacing facing
        {
            get => m_Facing;
            set
            {
                m_Facing = value;
                dirty = true;
            }
        }

        // Used by LineFacing.Camera; null means Camera.main.
        public Camera facingCamera
        {
            get => m_Camera;
            set => m_Camera = value;
        }

        public LineFadeMode fadeMode
        {
            get => m_FadeMode;
            set
            {
                m_FadeMode = value;
                fadeDirty = true;
            }
        }

        // All four run from 0 at the start of the line to 1 at its end, measured as fadeMode says.
        public void SetFade(float start, float end, float fadeIn, float fadeOut)
        {
            m_VisibleStart = start;
            m_VisibleEnd = end;
            m_FadeIn = fadeIn;
            m_FadeOut = fadeOut;
            fadeDirty = true;
        }

        public void GetFade(out float start, out float end, out float fadeIn, out float fadeOut)
        {
            start = m_VisibleStart;
            end = m_VisibleEnd;
            fadeIn = m_FadeIn;
            fadeOut = m_FadeOut;
        }

        public int positionCount
        {
            get => m_Points.Length;
            set
            {
                int oldCount = m_Points.Length;
                Array.Resize(ref m_Points, value);
                for (int i = oldCount; i < value; i++)
                {
                    m_Points[i] = new LinePoint(Vector3.zero, Color.white, 0f);
                }
                RaiseTimes();
                pointsDirty = true;
            }
        }

        public LinePoint GetPoint(int index) => m_Points[index];

        public void SetPoint(int index, LinePoint point)
        {
            m_Points[index] = point;
            pointsDirty = true;
        }

        public int GetPoints(LinePoint[] points)
        {
            int count = Math.Min(points.Length, m_Points.Length);
            Array.Copy(m_Points, points, count);
            return count;
        }

        public void SetPoints(LinePoint[] points)
        {
            Array.Copy(points, m_Points, Math.Min(points.Length, m_Points.Length));
            pointsDirty = true;
        }

        public Vector3 GetPosition(int index) => m_Points[index].position;

        public void SetPosition(int index, Vector3 position)
        {
            m_Points[index].position = position;
            pointsDirty = true;
        }

        public int GetPositions(Vector3[] positions)
        {
            int count = Math.Min(positions.Length, m_Points.Length);
            for (int i = 0; i < count; i++)
            {
                positions[i] = m_Points[i].position;
            }
            return count;
        }

        public void SetPositions(Vector3[] positions)
        {
            int count = Math.Min(positions.Length, m_Points.Length);
            for (int i = 0; i < count; i++)
            {
                m_Points[i].position = positions[i];
            }
            pointsDirty = true;
        }

        public Color GetColor(int index) => m_Points[index].color;

        public void SetColor(int index, Color color)
        {
            m_Points[index].color = color;
            pointsDirty = true;
        }

        public int GetColors(Color[] colors)
        {
            int count = Math.Min(colors.Length, m_Points.Length);
            for (int i = 0; i < count; i++)
            {
                colors[i] = m_Points[i].color;
            }
            return count;
        }

        public void SetColors(Color[] colors)
        {
            int count = Math.Min(colors.Length, m_Points.Length);
            for (int i = 0; i < count; i++)
            {
                m_Points[i].color = colors[i];
            }
            pointsDirty = true;
        }

        public float GetTime(int index) => m_Points[index].time;

        public void SetTime(int index, float time)
        {
            m_Points[index].time = time;
            pointsDirty = true;
        }

        public int GetTimes(float[] times)
        {
            int count = Math.Min(times.Length, m_Points.Length);
            for (int i = 0; i < count; i++)
            {
                times[i] = m_Points[i].time;
            }
            return count;
        }

        public void SetTimes(float[] times)
        {
            int count = Math.Min(times.Length, m_Points.Length);
            for (int i = 0; i < count; i++)
            {
                m_Points[i].time = times[i];
            }
            pointsDirty = true;
        }

        public LinePositionMode GetPositionMode(int index) => m_Points[index].positionMode;

        public void SetPositionMode(int index, LinePositionMode positionMode)
        {
            m_Points[index].positionMode = positionMode;
            pointsDirty = true;
        }

        public int GetPositionModes(LinePositionMode[] positionModes)
        {
            int count = Math.Min(positionModes.Length, m_Points.Length);
            for (int i = 0; i < count; i++)
            {
                positionModes[i] = m_Points[i].positionMode;
            }
            return count;
        }

        public void SetPositionModes(LinePositionMode[] positionModes)
        {
            int count = Math.Min(positionModes.Length, m_Points.Length);
            for (int i = 0; i < count; i++)
            {
                m_Points[i].positionMode = positionModes[i];
            }
            pointsDirty = true;
        }

        public LineColorMode GetColorMode(int index) => m_Points[index].colorMode;

        public void SetColorMode(int index, LineColorMode colorMode)
        {
            m_Points[index].colorMode = colorMode;
            pointsDirty = true;
        }

        public int GetColorModes(LineColorMode[] colorModes)
        {
            int count = Math.Min(colorModes.Length, m_Points.Length);
            for (int i = 0; i < count; i++)
            {
                colorModes[i] = m_Points[i].colorMode;
            }
            return count;
        }

        public void SetColorModes(LineColorMode[] colorModes)
        {
            int count = Math.Min(colorModes.Length, m_Points.Length);
            for (int i = 0; i < count; i++)
            {
                m_Points[i].colorMode = colorModes[i];
            }
            pointsDirty = true;
        }

        // A point added to the list copies its neighbour's time, which would leave a segment no time to pass, so each
        // point that does not come after the one before it is moved to one after it.
        void RaiseTimes()
        {
            for (int i = 1; i < m_Points.Length; i++)
            {
                if (m_Points[i].time <= m_Points[i - 1].time)
                {
                    m_Points[i].time = m_Points[i - 1].time + 1f;
                }
            }
            validatedCount = m_Points.Length;
        }

        void OnEnable()
        {
            mesh = new Mesh { name = "nLineRenderer", hideFlags = HideFlags.DontSave };
            mesh.MarkDynamic();
            lineMesh = new LineMesh(mesh);
            GetComponent<MeshFilter>().sharedMesh = mesh;
            pointsDirty = true;
            Camera.onPreCull += OnCameraPreCull;
            RenderPipelineManager.beginCameraRendering += OnBeginCameraRendering;
        }

        void OnDisable()
        {
            Camera.onPreCull -= OnCameraPreCull;
            RenderPipelineManager.beginCameraRendering -= OnBeginCameraRendering;
            running.Complete();
            scheduled = false;
            path.Dispose();
            builder.Dispose();
            cutter.Dispose();
            if (Application.isPlaying)
            {
                Destroy(mesh);
            }
            else
            {
                DestroyImmediate(mesh);
            }
        }

        // Only when points were added or removed, so a time being typed in is not pushed around on the way.
        void OnValidate()
        {
            if (m_Points.Length != validatedCount)
            {
                RaiseTimes();
            }
            pointsDirty = true;
        }

        // The line is built on a worker from here, while the rest of the frame goes on, and taken in before it is drawn.
        void LateUpdate()
        {
            if (m_Facing == LineFacing.Camera)
            {
                Camera camera = m_Camera != null ? m_Camera : Camera.main;
                if (camera != null)
                {
                    Face(camera, false);
                }
            }
            else if (m_Facing == LineFacing.TransformZ)
            {
                Refresh(Vector3.back, true, false);
            }
        }

        // Each camera sees a View line from where it is, so it is built for that camera there and then.
        void OnCameraPreCull(Camera camera)
        {
            if (m_Facing == LineFacing.View)
            {
                Face(camera, true);
            }
            else
            {
                Finish();
            }
        }

        void OnBeginCameraRendering(ScriptableRenderContext context, Camera camera) => OnCameraPreCull(camera);

        void Face(Camera camera, bool now)
        {
            bool orthographic = camera.orthographic;
            Vector3 viewer = orthographic
                ? transform.InverseTransformVector(-camera.transform.forward).normalized
                : transform.InverseTransformPoint(camera.transform.position);
            Refresh(viewer, orthographic, now);
        }

        // The mesh is built again only when the line or the viewer relative to it changed, so a still camera costs nothing.
        // For an orthographic viewer, viewer is the direction towards it.
        void Refresh(Vector3 viewer, bool orthographic, bool now)
        {
            Finish();
            if (pointsDirty)
            {
                timesInvalid = !TimesRise();
                if (timesInvalid)
                {
                    pointsDirty = false;
                    lineMesh.Clear();
                    if (!warnedTimes)
                    {
                        warnedTimes = true;
                        Debug.LogWarning("nLineRenderer: a segment with a Curve point at either end must end at a greater Time than it starts, so the line is not drawn.", this);
                    }
                }
                else
                {
                    warnedTimes = false;
                }
            }
            if (timesInvalid)
            {
                return;
            }
            bool build = dirty || pointsDirty || viewer != facedViewer || orthographic != facedOrthographic;
            if (!build && !fadeDirty)
            {
                return;
            }
            fadeDirty = false;
            bool whole = m_VisibleStart <= 0f && m_VisibleEnd >= 1f && m_FadeIn <= 0f && m_FadeOut <= 0f;
            bool hidden = m_VisibleStart >= m_VisibleEnd;
            job = new LineJob
            {
                Build = build,
                Sample = pointsDirty,
                Viewer = viewer,
                Orthographic = orthographic,
                Cut = !whole && !hidden,
                Mode = m_FadeMode,
                Start = m_VisibleStart,
                End = m_VisibleEnd,
                FadeIn = m_FadeIn,
                FadeOut = m_FadeOut,
            };
            if (build)
            {
                if (pointsDirty)
                {
                    pointsDirty = false;
                    path.SetPoints(m_Points, m_LengthDivisions);
                }
                dirty = false;
                facedViewer = viewer;
                facedOrthographic = orthographic;
                builder.Width = m_Width;
                builder.AngleDivisions = m_AngleDivisions;
                builder.Reserve(path);
            }
            cutter.Reserve(path, builder, job.Cut);
            job.Path = path;
            job.Builder = builder;
            job.Cutter = cutter;
            if (now || !build && !job.Cut)
            {
                job.Run();
                Apply();
                return;
            }
            // The workers are not woken here, as waking them for each line costs more than its job; the first wait before
            // drawing sends every line's job to them at once.
            running = job.Schedule();
            scheduled = true;
        }

        bool TimesRise()
        {
            for (int i = 1; i < m_Points.Length; i++)
            {
                bool curved = m_Points[i - 1].positionMode == LinePositionMode.Curve || m_Points[i].positionMode == LinePositionMode.Curve;
                if (curved && m_Points[i].time <= m_Points[i - 1].time)
                {
                    return false;
                }
            }
            return true;
        }

        void Finish()
        {
            if (!scheduled)
            {
                return;
            }
            scheduled = false;
            running.Complete();
            Apply();
        }

        void Apply()
        {
            if (job.Cut && cutter.Overflowed)
            {
                cutter.Grow();
                LineJob again = job;
                again.Build = false;
                again.Cutter = cutter;
                again.Run();
            }
            int count = builder.VertexCount;
            if (job.Build)
            {
                if (count == 0)
                {
                    lineMesh.Clear();
                }
                else
                {
                    lineMesh.SetVertices(builder.Vertices.GetSubArray(0, count));
                }
                if (count > ushort.MaxValue && !warnedLargeMesh)
                {
                    warnedLargeMesh = true;
                    Debug.LogWarning($"nLineRenderer: {count} vertices are more than 16-bit indices can hold, so 32-bit indices are used. Lower Length Divisions or split the line if this is not intended.", this);
                }
            }
            if (count == 0)
            {
                return;
            }
            if (job.Start >= job.End)
            {
                lineMesh.SetIndices(builder.Triangles.GetSubArray(0, 0), count, builder.Bounds);
                return;
            }
            if (!job.Cut)
            {
                lineMesh.SetIndices(builder.Triangles.GetSubArray(0, builder.IndexCount), count, builder.Bounds);
                return;
            }
            int cutCount = cutter.CutVertexCount;
            lineMesh.SetCutVertices(builder.Vertices.GetSubArray(0, count), cutter.CutVertices.GetSubArray(0, cutCount));
            lineMesh.SetIndices(cutter.DrawnIndices.GetSubArray(0, cutter.DrawnIndexCount), count + cutCount, builder.Bounds);
        }

        void OnDrawGizmosSelected()
        {
            Gizmos.matrix = transform.localToWorldMatrix;
            Gizmos.color = Color.cyan;
            for (int i = 1; i < m_Points.Length; i++)
            {
                Gizmos.DrawLine(m_Points[i - 1].position, m_Points[i].position);
            }

            if (!TimesRise())
            {
                return;
            }
            // The Bezier control points of each curved segment, like the key handles of the curve editor.
            Gizmos.color = Color.yellow;
            float handleSize = m_Width * 0.1f;
            using var points = new NativeArray<LinePoint>(m_Points, Allocator.Temp);
            for (int i = 0; i < m_Points.Length - 1; i++)
            {
                if (m_Points[i].positionMode == LinePositionMode.Linear && m_Points[i + 1].positionMode == LinePositionMode.Linear)
                {
                    continue;
                }
                float third = (m_Points[i + 1].time - m_Points[i].time) / 3f;
                Vector3 outHandle = m_Points[i].position + LinePath.OutTangent(points, i) * third;
                Vector3 inHandle = m_Points[i + 1].position - LinePath.InTangent(points, i + 1) * third;
                Gizmos.DrawLine(m_Points[i].position, outHandle);
                Gizmos.DrawWireSphere(outHandle, handleSize);
                Gizmos.DrawLine(m_Points[i + 1].position, inHandle);
                Gizmos.DrawWireSphere(inHandle, handleSize);
            }
        }
    }
}
