using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// A row of five-point stars drawn as shapes. The HUD fonts have no ★/☆ glyphs
/// (TextMeshPro draws them as missing-glyph boxes), so a rating written as text
/// came out as "□□□□□".
/// </summary>
// Graphic does not add a CanvasRenderer itself; without one nothing is drawn
// when the component is added from code.
[RequireComponent(typeof(CanvasRenderer))]
public class StarRatingGraphic : MaskableGraphic
{
    [SerializeField, Range(0, 5)] int litStars;
    public int starCount = 5;
    public Color litColor = new Color(1f, 0.84f, 0.3f);
    public Color unlitColor = new Color(1f, 1f, 1f, 0.16f);
    [Range(0.1f, 0.9f)] public float innerRadiusRatio = 0.42f;

    public int LitStars => litStars;

    public void SetLitStars(int value)
    {
        value = Mathf.Clamp(value, 0, Mathf.Max(0, starCount));
        if (value == litStars) return;
        litStars = value;
        SetVerticesDirty();
    }

    protected override void OnPopulateMesh(VertexHelper vh)
    {
        vh.Clear();
        Rect rect = GetPixelAdjustedRect();
        int count = Mathf.Max(1, starCount);
        float cell = rect.width / count;
        float radius = Mathf.Min(cell, rect.height) * 0.46f;
        for (int i = 0; i < count; i++)
        {
            var centre = new Vector2(rect.xMin + cell * (i + 0.5f), rect.center.y);
            AddStar(vh, centre, radius, radius * innerRadiusRatio, (i < litStars ? litColor : unlitColor) * color);
        }
    }

    /// <summary>A five-point star as a fan of ten triangles around its centre, point up.</summary>
    public static void AddStar(VertexHelper vh, Vector2 centre, float outer, float inner, Color color)
    {
        int centreIndex = vh.currentVertCount;
        vh.AddVert(centre, color, Vector4.zero);
        for (int i = 0; i < 10; i++)
        {
            float angle = Mathf.PI * 0.5f + i * Mathf.PI / 5f;
            float r = i % 2 == 0 ? outer : inner;
            vh.AddVert(centre + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * r, color, Vector4.zero);
        }
        for (int i = 0; i < 10; i++)
            vh.AddTriangle(centreIndex, centreIndex + 1 + i, centreIndex + 1 + (i + 1) % 10);
    }
}
