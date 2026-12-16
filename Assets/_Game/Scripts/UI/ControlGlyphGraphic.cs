using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Drawn control symbols for the HUD: indicator arrows and the hazard triangle.
/// The fonts have no arrow or triangle glyphs, so they are drawn as geometry.
/// </summary>
[RequireComponent(typeof(CanvasRenderer))]
public class ControlGlyphGraphic : MaskableGraphic
{
    public enum Glyph { ArrowLeft, ArrowRight, Hazard }
    public Glyph glyph;

    public void SetGlyph(Glyph value) { glyph = value; SetVerticesDirty(); }

    protected override void OnPopulateMesh(VertexHelper vh)
    {
        vh.Clear();
        Rect r = GetPixelAdjustedRect();
        float s = Mathf.Min(r.width, r.height);
        Vector2 c = r.center;
        if (glyph == Glyph.Hazard)
        {
            // Outlined triangle: an outer one with the inner cut out as a band of quads.
            Vector2[] outer = Triangle(c, s * 0.5f);
            Vector2[] inner = Triangle(c + new Vector2(0f, -s * 0.03f), s * 0.28f);
            for (int i = 0; i < 3; i++)
            {
                int j = (i + 1) % 3;
                Quad(vh, outer[i], outer[j], inner[j], inner[i]);
            }
            return;
        }
        float dir = glyph == Glyph.ArrowRight ? 1f : -1f;
        float half = s * 0.42f;
        // Head.
        Vector2 tip = c + new Vector2(dir * half, 0f);
        Vector2 headBase = c + new Vector2(dir * half * 0.05f, 0f);
        int start = vh.currentVertCount;
        vh.AddVert(tip, color, Vector2.zero);
        vh.AddVert(headBase + new Vector2(0f, half * 0.75f), color, Vector2.zero);
        vh.AddVert(headBase - new Vector2(0f, half * 0.75f), color, Vector2.zero);
        vh.AddTriangle(start, start + 1, start + 2);
        // Shaft.
        float shaft = half * 0.3f;
        Vector2 tail = c - new Vector2(dir * half, 0f);
        Quad(vh, tail + new Vector2(0f, shaft), headBase + new Vector2(0f, shaft), headBase - new Vector2(0f, shaft), tail - new Vector2(0f, shaft));
    }

    static Vector2[] Triangle(Vector2 centre, float radius)
    {
        var points = new Vector2[3];
        for (int i = 0; i < 3; i++)
        {
            float angle = Mathf.Deg2Rad * (90f + i * 120f);
            points[i] = centre + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * radius + new Vector2(0f, -radius * 0.15f);
        }
        return points;
    }

    void Quad(VertexHelper vh, Vector2 a, Vector2 b, Vector2 c, Vector2 d)
    {
        int start = vh.currentVertCount;
        vh.AddVert(a, color, Vector2.zero);
        vh.AddVert(b, color, Vector2.zero);
        vh.AddVert(c, color, Vector2.zero);
        vh.AddVert(d, color, Vector2.zero);
        vh.AddTriangle(start, start + 1, start + 2);
        vh.AddTriangle(start, start + 2, start + 3);
    }
}
