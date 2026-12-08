using System;
using UnityEngine;

namespace NEKOLOGICAL.nLineRenderer
{
    [Serializable]
    public struct LinePoint
    {
        public Vector3 position;
        public LinePositionMode positionMode;
        public Color color;
        // How the segment that ends at this point is colored.
        public LineColorMode colorMode;
        // Where the point sits on the curve's own axis, like a key's time in AnimationCurve; it sets how fast the curve
        // passes through. Must rise from point to point.
        public float time;

        public LinePoint(Vector3 position, Color color, float time,
            LinePositionMode positionMode = LinePositionMode.Linear, LineColorMode colorMode = LineColorMode.Blend)
        {
            this.position = position;
            this.positionMode = positionMode;
            this.color = color;
            this.colorMode = colorMode;
            this.time = time;
        }
    }
}
