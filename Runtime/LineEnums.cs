namespace NEKOLOGICAL.nLineRenderer
{
    public enum LineInterpolation
    {
        Linear,
        Curve,
    }

    public enum LineColorMode
    {
        // Blends from the previous point's color.
        Blend,
        // Takes this point's color all the way, like Gradient's Fixed mode.
        Fixed,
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
}
