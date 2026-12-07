using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace NEKOLOGICAL.nLineRenderer
{
    public enum LineInterpolation
    {
        Linear,
        Curve,
    }

    public enum LineFadeMode
    {
        Point,
        Length,
    }

    public enum LineFacing
    {
        // Faces -Z of the transform, like LineRenderer's TransformZ alignment.
        TransformZ,
        // Faces the given camera, or the main one, rebuilt only when it moves.
        Camera,
        // Faces whichever camera is rendering, rebuilt for each one like LineRenderer's View alignment.
        View,
    }

    [Serializable]
    public struct LinePoint
    {
        public Vector3 position;
        public Color color;
        // Where the point sits on the curve's own axis, like a key's time in AnimationCurve; it sets how fast the curve
        // passes through. Must rise from point to point.
        public float time;
        public LineInterpolation mode;

        public LinePoint(Vector3 position, Color color, float time, LineInterpolation mode)
        {
            this.position = position;
            this.color = color;
            this.time = time;
            this.mode = mode;
        }
    }

    [ExecuteAlways]
    [RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
    public class NLineRenderer : MonoBehaviour
    {
        [SerializeField] float m_Width = 1f;
        [SerializeField, Min(0f)] float m_LengthDivisions = 4f;
        [SerializeField, Range(0, 24)] int m_AngleDivisions = 6;
        [SerializeField] LinePoint[] m_Points =
        {
            new(Vector3.zero, Color.white, 0f, LineInterpolation.Linear),
            new(Vector3.forward, Color.white, 1f, LineInterpolation.Linear),
        };
        [SerializeField] LineFacing m_Facing;
        [SerializeField] Camera m_Camera;
        [SerializeField] LineFadeMode m_FadeMode;
        [SerializeField, Range(0f, 1f)] float m_VisibleStart;
        [SerializeField, Range(0f, 1f)] float m_VisibleEnd = 1f;
        [SerializeField, Range(0f, 1f)] float m_FadeIn;
        [SerializeField, Range(0f, 1f)] float m_FadeOut;

        readonly LinePath path = new();
        readonly LineMeshBuilder builder = new();
        Mesh mesh;
        bool dirty;
        Vector3 facedViewer;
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
                dirty = true;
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

        // The camera Camera facing turns to; null means Camera.main.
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
                dirty = true;
            }
        }

        // All four run from 0 at the start of the line to 1 at its end, measured as fadeMode says.
        public void SetFade(float start, float end, float fadeIn, float fadeOut)
        {
            m_VisibleStart = start;
            m_VisibleEnd = end;
            m_FadeIn = fadeIn;
            m_FadeOut = fadeOut;
            dirty = true;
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
                    m_Points[i] = new LinePoint(Vector3.zero, Color.white, 0f, LineInterpolation.Linear);
                }
                RaiseTimes();
                dirty = true;
            }
        }

        public Vector3 GetPosition(int index) => m_Points[index].position;

        public void SetPosition(int index, Vector3 position)
        {
            m_Points[index].position = position;
            dirty = true;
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
            dirty = true;
        }

        public Color GetColor(int index) => m_Points[index].color;

        public void SetColor(int index, Color color)
        {
            m_Points[index].color = color;
            dirty = true;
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
            dirty = true;
        }

        public float GetTime(int index) => m_Points[index].time;

        public void SetTime(int index, float time)
        {
            m_Points[index].time = time;
            dirty = true;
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
            dirty = true;
        }

        public LineInterpolation GetMode(int index) => m_Points[index].mode;

        public void SetMode(int index, LineInterpolation mode)
        {
            m_Points[index].mode = mode;
            dirty = true;
        }

        public int GetModes(LineInterpolation[] modes)
        {
            int count = Math.Min(modes.Length, m_Points.Length);
            for (int i = 0; i < count; i++)
            {
                modes[i] = m_Points[i].mode;
            }
            return count;
        }

        public void SetModes(LineInterpolation[] modes)
        {
            int count = Math.Min(modes.Length, m_Points.Length);
            for (int i = 0; i < count; i++)
            {
                m_Points[i].mode = modes[i];
            }
            dirty = true;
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
            GetComponent<MeshFilter>().sharedMesh = mesh;
            dirty = true;
            Camera.onPreCull += OnCameraPreCull;
            RenderPipelineManager.beginCameraRendering += OnBeginCameraRendering;
        }

        void OnDisable()
        {
            Camera.onPreCull -= OnCameraPreCull;
            RenderPipelineManager.beginCameraRendering -= OnBeginCameraRendering;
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
            dirty = true;
        }

        void LateUpdate()
        {
            if (m_Facing == LineFacing.Camera)
            {
                Camera camera = m_Camera != null ? m_Camera : Camera.main;
                if (camera != null)
                {
                    Face(camera);
                }
            }
            else if (m_Facing == LineFacing.TransformZ && dirty)
            {
                BuildPath();
                BuildMesh();
            }
        }

        void OnCameraPreCull(Camera camera)
        {
            if (m_Facing == LineFacing.View)
            {
                Face(camera);
            }
        }

        void OnBeginCameraRendering(ScriptableRenderContext context, Camera camera) => OnCameraPreCull(camera);

        // Skipped while the camera stays put relative to the line, so a still camera costs nothing.
        void Face(Camera camera)
        {
            Vector3 viewer = transform.InverseTransformPoint(camera.transform.position);
            if (!dirty && viewer == facedViewer)
            {
                return;
            }
            if (dirty)
            {
                BuildPath();
            }
            facedViewer = viewer;
            path.Face(viewer);
            BuildMesh();
        }

        void BuildPath()
        {
            dirty = false;
            path.Build(m_Points, m_LengthDivisions);
            path.Fade(m_FadeMode, m_VisibleStart, m_VisibleEnd, m_FadeIn, m_FadeOut);
        }

        void BuildMesh() => builder.Build(path.Positions, path.Colors, path.Normals, path.Corners, m_Width, m_AngleDivisions, mesh);

        void OnDrawGizmosSelected()
        {
            Gizmos.matrix = transform.localToWorldMatrix;
            Gizmos.color = Color.cyan;
            for (int i = 1; i < m_Points.Length; i++)
            {
                Gizmos.DrawLine(m_Points[i - 1].position, m_Points[i].position);
            }

            // The Bezier control points of each curved segment, like the key handles of the curve editor.
            Gizmos.color = Color.yellow;
            float handleSize = m_Width * 0.1f;
            for (int i = 0; i < m_Points.Length - 1; i++)
            {
                if (m_Points[i].mode == LineInterpolation.Linear && m_Points[i + 1].mode == LineInterpolation.Linear)
                {
                    continue;
                }
                float third = (m_Points[i + 1].time - m_Points[i].time) / 3f;
                Vector3 outHandle = m_Points[i].position + LinePath.OutTangent(m_Points, i) * third;
                Vector3 inHandle = m_Points[i + 1].position - LinePath.InTangent(m_Points, i + 1) * third;
                Gizmos.DrawLine(m_Points[i].position, outHandle);
                Gizmos.DrawWireSphere(outHandle, handleSize);
                Gizmos.DrawLine(m_Points[i + 1].position, inHandle);
                Gizmos.DrawWireSphere(inHandle, handleSize);
            }
        }
    }
}
