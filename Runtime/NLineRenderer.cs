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

    [ExecuteAlways]
    [RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
    public class NLineRenderer : MonoBehaviour
    {
        [SerializeField] float m_Width = 1f;
        [SerializeField, Min(0f)] float m_LengthDivisions = 4f;
        [SerializeField, Range(0, 24)] int m_AngleDivisions = 6;
        [SerializeField] Vector3[] m_Positions = { Vector3.zero, Vector3.forward };
        [SerializeField] Color[] m_Colors = { Color.white, Color.white };
        [SerializeField] float[] m_Times = { 0f, 1f };
        [SerializeField] LineInterpolation[] m_Modes = { LineInterpolation.Linear, LineInterpolation.Linear };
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
            get => m_Positions.Length;
            set
            {
                Array.Resize(ref m_Positions, value);
                ResizePointData();
                dirty = true;
            }
        }

        public Vector3 GetPosition(int index) => m_Positions[index];

        public void SetPosition(int index, Vector3 position)
        {
            m_Positions[index] = position;
            dirty = true;
        }

        public int GetPositions(Vector3[] positions)
        {
            int count = Math.Min(positions.Length, m_Positions.Length);
            Array.Copy(m_Positions, positions, count);
            return count;
        }

        public void SetPositions(Vector3[] positions)
        {
            Array.Copy(positions, m_Positions, Math.Min(positions.Length, m_Positions.Length));
            dirty = true;
        }

        public Color GetColor(int index) => m_Colors[index];

        public void SetColor(int index, Color color)
        {
            m_Colors[index] = color;
            dirty = true;
        }

        public int GetColors(Color[] colors)
        {
            int count = Math.Min(colors.Length, m_Colors.Length);
            Array.Copy(m_Colors, colors, count);
            return count;
        }

        public void SetColors(Color[] colors)
        {
            Array.Copy(colors, m_Colors, Math.Min(colors.Length, m_Colors.Length));
            dirty = true;
        }

        public float GetTime(int index) => m_Times[index];

        public void SetTime(int index, float time)
        {
            m_Times[index] = time;
            dirty = true;
        }

        public int GetTimes(float[] times)
        {
            int count = Math.Min(times.Length, m_Times.Length);
            Array.Copy(m_Times, times, count);
            return count;
        }

        public void SetTimes(float[] times)
        {
            Array.Copy(times, m_Times, Math.Min(times.Length, m_Times.Length));
            dirty = true;
        }

        public LineInterpolation GetMode(int index) => m_Modes[index];

        public void SetMode(int index, LineInterpolation mode)
        {
            m_Modes[index] = mode;
            dirty = true;
        }

        public int GetModes(LineInterpolation[] modes)
        {
            int count = Math.Min(modes.Length, m_Modes.Length);
            Array.Copy(m_Modes, modes, count);
            return count;
        }

        public void SetModes(LineInterpolation[] modes)
        {
            Array.Copy(modes, m_Modes, Math.Min(modes.Length, m_Modes.Length));
            dirty = true;
        }

        // New points get white and the time after the last one, so a line set up by positions alone runs 0, 1, 2, ...
        void ResizePointData()
        {
            int oldColors = m_Colors.Length;
            Array.Resize(ref m_Colors, m_Positions.Length);
            for (int i = oldColors; i < m_Colors.Length; i++)
            {
                m_Colors[i] = Color.white;
            }

            int oldTimes = m_Times.Length;
            Array.Resize(ref m_Times, m_Positions.Length);
            for (int i = oldTimes; i < m_Times.Length; i++)
            {
                m_Times[i] = i == 0 ? 0f : m_Times[i - 1] + 1f;
            }

            Array.Resize(ref m_Modes, m_Positions.Length);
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

        void OnValidate()
        {
            ResizePointData();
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
            path.Build(m_Positions, m_Colors, m_Times, m_Modes, m_LengthDivisions);
            path.Fade(m_FadeMode, m_VisibleStart, m_VisibleEnd, m_FadeIn, m_FadeOut);
        }

        void BuildMesh() => builder.Build(path.Positions, path.Colors, path.Normals, path.Corners, m_Width, m_AngleDivisions, mesh);

        void OnDrawGizmosSelected()
        {
            Gizmos.matrix = transform.localToWorldMatrix;
            Gizmos.color = Color.cyan;
            for (int i = 1; i < m_Positions.Length; i++)
            {
                Gizmos.DrawLine(m_Positions[i - 1], m_Positions[i]);
            }

            // The Bezier control points of each curved segment, like the key handles of the curve editor.
            Gizmos.color = Color.yellow;
            float handleSize = m_Width * 0.1f;
            for (int i = 0; i < m_Positions.Length - 1; i++)
            {
                if (m_Modes[i] == LineInterpolation.Linear && m_Modes[i + 1] == LineInterpolation.Linear)
                {
                    continue;
                }
                float third = (m_Times[i + 1] - m_Times[i]) / 3f;
                Vector3 outHandle = m_Positions[i] + LinePath.OutTangent(m_Positions, m_Times, m_Modes, i) * third;
                Vector3 inHandle = m_Positions[i + 1] - LinePath.InTangent(m_Positions, m_Times, m_Modes, i + 1) * third;
                Gizmos.DrawLine(m_Positions[i], outHandle);
                Gizmos.DrawWireSphere(outHandle, handleSize);
                Gizmos.DrawLine(m_Positions[i + 1], inHandle);
                Gizmos.DrawWireSphere(inHandle, handleSize);
            }
        }
    }
}
