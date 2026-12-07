using System;
using UnityEngine;

namespace NEKOLOGICAL.nLineRenderer
{
    [ExecuteAlways]
    [RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
    public class NLineRenderer : MonoBehaviour
    {
        [SerializeField] float lineWidth = 1f;
        [SerializeField] Vector3[] positions = { Vector3.zero, Vector3.forward };
        [SerializeField] Color[] colors = { Color.white, Color.white };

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

        public int positionCount
        {
            get => positions.Length;
            set
            {
                Array.Resize(ref positions, value);
                ResizeColors();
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

        void ResizeColors()
        {
            int oldLength = colors.Length;
            if (oldLength == positions.Length)
            {
                return;
            }
            Array.Resize(ref colors, positions.Length);
            for (int i = oldLength; i < colors.Length; i++)
            {
                colors[i] = Color.white;
            }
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
            ResizeColors();
            dirty = true;
        }

        void LateUpdate()
        {
            if (dirty)
            {
                dirty = false;
                builder.Build(positions, colors, lineWidth, mesh);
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
        }
    }
}
