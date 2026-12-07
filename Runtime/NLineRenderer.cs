using System;
using UnityEngine;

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

    [ExecuteAlways]
    [RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
    public class NLineRenderer : MonoBehaviour
    {
        [SerializeField] float lineWidth = 1f;
        [SerializeField, Min(0f)] float lineLengthDivisions = 4f;
        [SerializeField, Range(0, 24)] int lineAngleDivisions = 6;
        [SerializeField] Vector3[] positions = { Vector3.zero, Vector3.forward };
        [SerializeField] Color[] colors = { Color.white, Color.white };
        [SerializeField] float[] times = { 0f, 1f };
        [SerializeField] LineInterpolation[] modes = { LineInterpolation.Linear, LineInterpolation.Linear };
        [SerializeField] LineFadeMode lineFadeMode;
        [SerializeField, Range(0f, 1f)] float visibleStart;
        [SerializeField, Range(0f, 1f)] float visibleEnd = 1f;
        [SerializeField, Range(0f, 1f)] float fadeIn;
        [SerializeField, Range(0f, 1f)] float fadeOut;

        readonly LinePath path = new();
        readonly LineMeshBuilder builder = new();
        Mesh mesh;
        bool dirty;

        public float width
        {
            get => lineWidth;
            set
            {
                lineWidth = value;
                dirty = true;
            }
        }

        // How many pieces a curved segment is split into per unit of length; 0 joins its points with straight lines.
        public float lengthDivisions
        {
            get => lineLengthDivisions;
            set
            {
                lineLengthDivisions = Mathf.Max(0f, value);
                dirty = true;
            }
        }

        // How many pieces rounded corners are split into per 90 degrees of turn; 0 cuts corners off straight.
        // Only corners at Linear points are rounded; a curve is already smooth elsewhere.
        public int angleDivisions
        {
            get => lineAngleDivisions;
            set
            {
                lineAngleDivisions = Mathf.Max(0, value);
                dirty = true;
            }
        }

        public LineFadeMode fadeMode
        {
            get => lineFadeMode;
            set
            {
                lineFadeMode = value;
                dirty = true;
            }
        }

        // All four run from 0 at the start of the line to 1 at its end, measured as fadeMode says.
        public void SetFade(float start, float end, float fadeIn, float fadeOut)
        {
            visibleStart = start;
            visibleEnd = end;
            this.fadeIn = fadeIn;
            this.fadeOut = fadeOut;
            dirty = true;
        }

        public int positionCount
        {
            get => positions.Length;
            set
            {
                Array.Resize(ref positions, value);
                ResizePointData();
                dirty = true;
            }
        }

        public Vector3 GetPosition(int index) => positions[index];

        public void SetPosition(int index, Vector3 position)
        {
            positions[index] = position;
            dirty = true;
        }

        public int GetPositions(Vector3[] positions)
        {
            int count = Math.Min(positions.Length, this.positions.Length);
            Array.Copy(this.positions, positions, count);
            return count;
        }

        public void SetPositions(Vector3[] positions)
        {
            Array.Copy(positions, this.positions, Math.Min(positions.Length, this.positions.Length));
            dirty = true;
        }

        public Color GetColor(int index) => colors[index];

        public void SetColor(int index, Color color)
        {
            colors[index] = color;
            dirty = true;
        }

        public int GetColors(Color[] colors)
        {
            int count = Math.Min(colors.Length, this.colors.Length);
            Array.Copy(this.colors, colors, count);
            return count;
        }

        public void SetColors(Color[] colors)
        {
            Array.Copy(colors, this.colors, Math.Min(colors.Length, this.colors.Length));
            dirty = true;
        }

        public float GetTime(int index) => times[index];

        public void SetTime(int index, float time)
        {
            times[index] = time;
            dirty = true;
        }

        public int GetTimes(float[] times)
        {
            int count = Math.Min(times.Length, this.times.Length);
            Array.Copy(this.times, times, count);
            return count;
        }

        public void SetTimes(float[] times)
        {
            Array.Copy(times, this.times, Math.Min(times.Length, this.times.Length));
            dirty = true;
        }

        public LineInterpolation GetMode(int index) => modes[index];

        public void SetMode(int index, LineInterpolation mode)
        {
            modes[index] = mode;
            dirty = true;
        }

        public int GetModes(LineInterpolation[] modes)
        {
            int count = Math.Min(modes.Length, this.modes.Length);
            Array.Copy(this.modes, modes, count);
            return count;
        }

        public void SetModes(LineInterpolation[] modes)
        {
            Array.Copy(modes, this.modes, Math.Min(modes.Length, this.modes.Length));
            dirty = true;
        }

        // New points get white and the time after the last one, so a line set up by positions alone runs 0, 1, 2, ...
        void ResizePointData()
        {
            int oldColors = colors.Length;
            Array.Resize(ref colors, positions.Length);
            for (int i = oldColors; i < colors.Length; i++)
            {
                colors[i] = Color.white;
            }

            int oldTimes = times.Length;
            Array.Resize(ref times, positions.Length);
            for (int i = oldTimes; i < times.Length; i++)
            {
                times[i] = i == 0 ? 0f : times[i - 1] + 1f;
            }

            Array.Resize(ref modes, positions.Length);
        }

        void OnEnable()
        {
            mesh = new Mesh { name = "nLineRenderer", hideFlags = HideFlags.DontSave };
            GetComponent<MeshFilter>().sharedMesh = mesh;
            dirty = true;
        }

        void OnDisable()
        {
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
            if (dirty)
            {
                dirty = false;
                path.Build(positions, colors, times, modes, lineLengthDivisions);
                path.Fade(lineFadeMode, visibleStart, visibleEnd, fadeIn, fadeOut);
                builder.Build(path.Positions, path.Colors, path.Corners, lineWidth, lineAngleDivisions, mesh);
            }
        }

        void OnDrawGizmosSelected()
        {
            Gizmos.matrix = transform.localToWorldMatrix;
            Gizmos.color = Color.cyan;
            for (int i = 1; i < positions.Length; i++)
            {
                Gizmos.DrawLine(positions[i - 1], positions[i]);
            }

            // The Bezier control points of each curved segment, like the key handles of the curve editor.
            Gizmos.color = Color.yellow;
            float handleSize = lineWidth * 0.1f;
            for (int i = 0; i < positions.Length - 1; i++)
            {
                if (modes[i] == LineInterpolation.Linear && modes[i + 1] == LineInterpolation.Linear)
                {
                    continue;
                }
                float third = (times[i + 1] - times[i]) / 3f;
                Vector3 outHandle = positions[i] + LinePath.OutTangent(positions, times, modes, i) * third;
                Vector3 inHandle = positions[i + 1] - LinePath.InTangent(positions, times, modes, i + 1) * third;
                Gizmos.DrawLine(positions[i], outHandle);
                Gizmos.DrawWireSphere(outHandle, handleSize);
                Gizmos.DrawLine(positions[i + 1], inHandle);
                Gizmos.DrawWireSphere(inHandle, handleSize);
            }
        }
    }
}
