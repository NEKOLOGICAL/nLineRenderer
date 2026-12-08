using System;
using UnityEngine;

namespace NEKOLOGICAL.nLineRenderer
{
    [Serializable]
    public struct LinePoint
    {
        public Vector3 position;
        public Color color;
        // Where the point sits on the curve's own axis, like a key's time in AnimationCurve; it sets how fast the curve
        // passes through. Must rise from point to point.
        public float time;
        public LineInterpolation mode;
        // How the segment that ends at this point is colored.
        public LineColorMode colorMode;

        public LinePoint(Vector3 position, Color color, float time, LineInterpolation mode, LineColorMode colorMode = LineColorMode.Blend)
        {
            this.position = position;
            this.color = color;
            this.time = time;
            this.mode = mode;
            this.colorMode = colorMode;
        }
    }
}
