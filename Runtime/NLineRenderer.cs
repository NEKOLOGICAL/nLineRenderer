using System;
using UnityEngine;

namespace NEKOLOGICAL.nLineRenderer
{
    [ExecuteAlways]
    [RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
    public class NLineRenderer : MonoBehaviour
    {
        [SerializeField] Vector3[] positions = { Vector3.zero, Vector3.forward };

        readonly LineMeshBuilder builder = new();
        Mesh mesh;
        bool dirty;

        public int positionCount
        {
            get => positions.Length;
            set
            {
                Array.Resize(ref positions, value);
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

        void OnValidate() => dirty = true;

        void LateUpdate()
        {
            if (dirty)
            {
                dirty = false;
                builder.Build(positions, mesh);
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
