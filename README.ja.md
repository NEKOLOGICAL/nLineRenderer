# nLineRenderer

日本語 | [English](README.md)

点を結んだ帯を描くコンポーネントです。Unity の [Line Renderer](https://docs.unity3d.com/ja/2021.2/Manual/class-LineRenderer.html) と同じ感覚で使え、その使いにくかった点を解消しています。

## Line Renderer との違い

| Line Renderer | nLineRenderer |
|---|---|
| 色は線全体にかける Gradient で指定し、キー数に上限がある | 色を点ごとに持つ。色数の制限なし |
| 急な角で帯が尖ったり、裏返って細くなったりする | 角でも幅を保つ。角を丸めることもできる |
| 点の間は直線だけ。曲線は自分で点を打つ必要がある | 点ごとに直線か曲線かを選べる。曲線は AnimationCurve と同じように点を通る |
| 線の一部だけを見せるには、Gradient のアルファキーを毎回作り直す | 見せる範囲とフェードを値で渡すだけ |

## はじめに

nLineRendererを導入するには、次の手順に従います。

1. Package Manager の **Add package from git URL** に次を入力します。

   ```
   https://github.com/NEKOLOGICAL/nLineRenderer.git#v0.1.0
   ```

2. GameObject に **NLineRenderer** を追加します。MeshFilter と MeshRenderer が一緒に追加されます。
3. MeshRenderer にマテリアルを設定します。
4. Points に点を追加し、位置と色を設定します。

## マテリアル

描画は一緒に追加される MeshRenderer が行うので、マテリアルもそこに設定します。点の色は頂点カラーとして渡すため、色を出すには頂点カラーを使うシェーダーが必要です。`Sprites/Default` や Particles 系のシェーダーが使えます。

## プロパティ

### Line

| プロパティ | 機能 |
|---|---|
| Width | 帯の幅です。 |
| Length Divisions | 曲線の区間を、長さ 1 あたりいくつに分けて描くかです。0 にすると点の間を直線で結びます。 |
| Angle Divisions | 角を丸めるとき、90 度あたりいくつに分けるかです。0 にすると角をまっすぐ切り落とします。丸めるのは Linear の点の角だけです。 |

### Points

線が通る点のリストです。位置は GameObject のローカル座標です。各点は次の項目を持ちます。

| プロパティ | 機能 |
|---|---|
| Position | 点の位置です。 |
| Color | 点の色です。 |
| Color Mode | その点で終わる区間の色の付け方です。 |
| &emsp;Blend | 前の点の色からこの点の色へ、なめらかに変わります。 |
| &emsp;Fixed | 区間全体がこの点の色になります。Gradient の Fixed モードと同じです。 |
| Position Mode | 点の前後の線の通り方です。 |
| &emsp;Linear | 隣の点へまっすぐ向かい、ここで折れ曲がります。 |
| &emsp;Curve | AnimationCurve のキーのように、なめらかに通り抜けます。 |
| Time | 曲線の時間軸上での位置で、AnimationCurve におけるキーの time にあたります。点の間をどれだけの速さで通るかが決まります。前の点より大きくしてください。 |

### Facing

| プロパティ | 機能 |
|---|---|
| Facing | 帯の面をどちらに向けるかです。 |
| &emsp;TransformZ | Transform の -Z 方向を向きます。Line Renderer の LineAlignment.TransformZ と同じです。 |
| &emsp;Camera | 指定したカメラを向きます。カメラが動いたときだけ作り直します。 |
| &emsp;View | 描画中のカメラを向きます。カメラごとに作り直すので、複数のカメラから見ても正しく向きます。Line Renderer の LineAlignment.View と同じです。 |
| Camera | Facing が Camera のときに向くカメラです。空なら Main Camera を向きます。 |

### Fade

線のどこからどこまでを見せるかと、その端のフェードです。値はすべて線の始点を 0、終点を 1 とした位置です。

| プロパティ | 機能 |
|---|---|
| Fade Mode | 0 から 1 の位置を何で測るかです。 |
| &emsp;Point | 点の Time で測ります。点の時間に合わせて見せたいときに使います。 |
| &emsp;Length | 線の長さで測ります。 |
| Visible Start | 見せる範囲の始まりです。 |
| Visible End | 見せる範囲の終わりです。 |
| Fade In | 範囲の始まりから、この長さをかけて透明から不透明にします。 |
| Fade Out | 範囲の終わりまで、この長さをかけて不透明から透明にします。 |

## スクリプトから使う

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

| メンバー | 機能 |
|---|---|
| `width`, `lengthDivisions`, `angleDivisions`, `facing`, `facingCamera`, `fadeMode` | Inspector の同名の項目です。 |
| `positionCount` | 点の数です。増やした点は白で追加されます。 |
| `GetPoint`, `SetPoint`, `GetPoints`, `SetPoints` | 点の全項目を、一点ずつまたは配列でまとめて読み書きします。 |
| `GetPosition(s)`, `SetPosition(s)` など | 点の項目を一つだけ読み書きします。Color, Time, PositionMode, ColorMode にも同じものがあります。 |
| `SetFade`, `GetFade` | 見せる範囲とフェードをまとめて読み書きします。 |

## 動作環境

Unity 2022.3 以降。Built-in と URP で確認しています。

## ライセンス

[MIT](LICENSE.md)
