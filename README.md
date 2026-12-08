# nLineRenderer

[日本語](README.ja.md) | English

A component that draws a band through a list of points. It is used much like Unity's [Line Renderer](https://docs.unity3d.com/Manual/class-LineRenderer.html), without the parts that made that one hard to use.

## Differences from Line Renderer

| Line Renderer | nLineRenderer |
|---|---|
| Colors come from one Gradient over the whole line, with a limited number of keys | Each point has its own color, with no limit on how many |
| The band spikes at sharp corners, or flips over and thins out | Corners keep their width, and can be rounded |
| Points are joined by straight lines only; a curve takes many points of your own | Each point is straight or curved; curves pass through the points like an AnimationCurve |
| Showing part of a line means rebuilding the Gradient's alpha keys each time | Pass the visible range and its fades as values |

## Getting started

To add nLineRenderer, follow these steps.

1. In the Package Manager, choose **Add package from git URL** and enter:

   ```
   https://github.com/NEKOLOGICAL/nLineRenderer.git#v0.1.0
   ```

2. Add **NLineRenderer** to a GameObject. A MeshFilter and a MeshRenderer are added with it.
3. Set a material on the MeshRenderer.
4. Add points under Points, and set their positions and colors.

## Materials

The MeshRenderer added with the component does the drawing, so the material is set there. Point colors are passed as vertex colors, so the shader must use vertex colors for them to show. `Sprites/Default` and the Particles shaders work.

## Properties

### Line

| Property | Function |
|---|---|
| Width | The width of the band. |
| Length Divisions | How many pieces a curved segment is split into per unit of length. 0 joins the points with straight lines. |
| Angle Divisions | How many pieces a rounded corner is split into per 90 degrees. 0 cuts corners off straight. Only corners at Linear points are rounded. |

### Points

The points the line passes through, in the GameObject's local space. Each point has the following.

| Property | Function |
|---|---|
| Position | Where the point is. |
| Color | The point's color. |
| Color Mode | How the segment that ends at this point is colored. |
| &emsp;Blend | Changes smoothly from the previous point's color to this one's. |
| &emsp;Fixed | The whole segment takes this point's color, like Gradient's Fixed mode. |
| Position Mode | How the line passes through the point. |
| &emsp;Linear | Runs straight to each neighbour, turning sharply here. |
| &emsp;Curve | Passes through smoothly, like a key of an AnimationCurve. |
| Time | Where the point sits on the curve's time axis, like a key's time in an AnimationCurve. It sets how fast the line runs between points. Must be greater than the previous point's. |

### Facing

| Property | Function |
|---|---|
| Facing | Which way the face of the band turns. |
| &emsp;TransformZ | Faces the Transform's -Z. The same as Line Renderer's LineAlignment.TransformZ. |
| &emsp;Camera | Faces the given camera. Rebuilt only when the camera moves. |
| &emsp;View | Faces the camera rendering it. Rebuilt for each camera, so it faces every camera that sees it. The same as Line Renderer's LineAlignment.View. |
| Camera | The camera to face when Facing is Camera. If empty, the Main Camera is used. |

### Fade

Which part of the line is shown, and how its ends fade. All values are positions from 0 at the start of the line to 1 at its end.

| Property | Function |
|---|---|
| Fade Mode | What the positions from 0 to 1 are measured by. |
| &emsp;Point | By the points' Time. Use it to show the line in step with the points' times. |
| &emsp;Length | By the length of the line. |
| Visible Start | Where the visible part starts. |
| Visible End | Where the visible part ends. |
| Fade In | Over this length from the start of the visible part, the line fades from transparent to opaque. |
| Fade Out | Over this length up to the end of the visible part, the line fades from opaque to transparent. |

## Scripting

```csharp
using NEKOLOGICAL.nLineRenderer;
using UnityEngine;

public class Example : MonoBehaviour
{
    [SerializeField] NLineRenderer line;

    void Start()
    {
        line.positionCount = 3;
        line.SetPoints(new[]
        {
            new LinePoint(new Vector3(0, 0, 0), Color.red, 0f, LinePositionMode.Curve),
            new LinePoint(new Vector3(1, 1, 0), Color.green, 1f, LinePositionMode.Curve),
            new LinePoint(new Vector3(2, 0, 0), Color.blue, 2f, LinePositionMode.Curve, LineColorMode.Fixed),
        });
    }

    void Update()
    {
        float t = Mathf.Repeat(Time.time * 0.5f, 1f);
        line.SetFade(t, Mathf.Min(1f, t + 0.3f), 0.05f, 0.05f);
    }
}
```

| Member | Function |
|---|---|
| `width`, `lengthDivisions`, `angleDivisions`, `facing`, `facingCamera`, `fadeMode` | The Inspector items of the same names. |
| `positionCount` | The number of points. Points added by raising it are white. |
| `GetPoint`, `SetPoint`, `GetPoints`, `SetPoints` | Read or write whole points, one at a time or as an array. |
| `GetPosition(s)`, `SetPosition(s)` and the like | Read or write one item of the points. Color, Time, PositionMode and ColorMode have the same. |
| `SetFade`, `GetFade` | Read or write the visible range and fades together. |

## Requirements

Unity 2022.3 or later. Checked with the Built-in Render Pipeline and URP.

## License

[MIT](LICENSE.md)
