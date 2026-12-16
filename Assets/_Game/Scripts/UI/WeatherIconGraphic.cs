using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// A small weather icon drawn as vector shapes. The HUD fonts have no weather
/// symbols (☀ ☁ ☂ render as missing-glyph boxes in TextMeshPro), so the icon is
/// built from circles, bars and triangles instead and stays crisp at any size.
/// </summary>
// Graphic does not add a CanvasRenderer itself; without one nothing is drawn
// when the component is added from code.
[RequireComponent(typeof(CanvasRenderer))]
public class WeatherIconGraphic : MaskableGraphic
{
    public enum Glyph { Sun, Moon, SunCloud, MoonCloud, Cloud, Wind, Fog, Drizzle, Rain, HeavyRain, Storm, Snow }

    [SerializeField] Glyph glyph = Glyph.Sun;
    public Color sunColor = new Color(1f, 0.76f, 0.24f);
    public Color moonColor = new Color(0.86f, 0.89f, 0.97f);
    public Color cloudColor = new Color(0.82f, 0.85f, 0.9f);
    public Color rainColor = new Color(0.42f, 0.68f, 0.98f);
    public Color boltColor = new Color(1f, 0.84f, 0.3f);

    public Glyph CurrentGlyph => glyph;

    public void SetGlyph(Glyph value)
    {
        if (glyph == value) return;
        glyph = value;
        SetVerticesDirty();
    }

    /// <summary>The icon for a weather state, with the moon in place of the sun after dark.</summary>
    public static Glyph GlyphFor(WeatherState state, bool night)
    {
        switch (state)
        {
            case WeatherState.Clear: return night ? Glyph.Moon : Glyph.Sun;
            case WeatherState.PartlyCloudy: return night ? Glyph.MoonCloud : Glyph.SunCloud;
            case WeatherState.Overcast: return Glyph.Cloud;
            case WeatherState.Windy: return Glyph.Wind;
            case WeatherState.Fog: return Glyph.Fog;
            case WeatherState.Drizzle: return Glyph.Drizzle;
            case WeatherState.LightRain: return Glyph.Rain;
            case WeatherState.HeavyRain: return Glyph.HeavyRain;
            case WeatherState.Thunderstorm: return Glyph.Storm;
            case WeatherState.Snow:
            case WeatherState.Blizzard: return Glyph.Snow;
            default: return night ? Glyph.Moon : Glyph.Sun;
        }
    }

    protected override void OnPopulateMesh(VertexHelper vh)
    {
        vh.Clear();
        Build(vh, glyph, GetPixelAdjustedRect(), this);
    }

    /// <summary>
    /// Fills <paramref name="vh"/> with the icon, centred in <paramref name="rect"/>
    /// and drawn on a unit square that fits inside it. Public so the shapes can be
    /// checked without a canvas.
    /// </summary>
    public static void Build(VertexHelper vh, Glyph glyph, Rect rect, WeatherIconGraphic palette)
    {
        var p = new Painter(vh, rect, palette != null ? palette.color : Color.white);
        Color sun = palette != null ? palette.sunColor : Color.yellow;
        Color moon = palette != null ? palette.moonColor : Color.white;
        Color cloud = palette != null ? palette.cloudColor : Color.grey;
        Color rain = palette != null ? palette.rainColor : Color.blue;
        Color bolt = palette != null ? palette.boltColor : Color.yellow;

        switch (glyph)
        {
            case Glyph.Sun:
                Sun(p, Vector2.zero, 0.17f, 0.25f, 0.37f, sun);
                break;
            case Glyph.Moon:
                Moon(p, Vector2.zero, 0.3f, moon);
                break;
            case Glyph.SunCloud:
                Sun(p, new Vector2(0.13f, 0.14f), 0.12f, 0.18f, 0.27f, sun);
                Cloud(p, new Vector2(-0.04f, -0.08f), 0.85f, cloud);
                break;
            case Glyph.MoonCloud:
                Moon(p, new Vector2(0.14f, 0.15f), 0.2f, moon);
                Cloud(p, new Vector2(-0.04f, -0.08f), 0.85f, cloud);
                break;
            case Glyph.Cloud:
                Cloud(p, Vector2.zero, 1.05f, cloud);
                break;
            case Glyph.Wind:
                p.Bar(new Vector2(-0.36f, 0.14f), new Vector2(0.22f, 0.14f), 0.06f, cloud);
                p.Bar(new Vector2(-0.30f, 0f), new Vector2(0.36f, 0f), 0.06f, cloud);
                p.Bar(new Vector2(-0.36f, -0.14f), new Vector2(0.12f, -0.14f), 0.06f, cloud);
                p.Circle(new Vector2(0.22f, 0.19f), 0.05f, cloud);
                p.Circle(new Vector2(0.12f, -0.19f), 0.05f, cloud);
                break;
            case Glyph.Fog:
                Cloud(p, new Vector2(0f, 0.14f), 0.75f, cloud);
                p.Bar(new Vector2(-0.34f, -0.12f), new Vector2(0.30f, -0.12f), 0.055f, cloud);
                p.Bar(new Vector2(-0.24f, -0.25f), new Vector2(0.36f, -0.25f), 0.055f, cloud);
                break;
            case Glyph.Drizzle:
                Cloud(p, new Vector2(0f, 0.1f), 0.9f, cloud);
                for (int i = 0; i < 3; i++) p.Circle(new Vector2(-0.14f + i * 0.14f, -0.26f + (i % 2) * 0.05f), 0.035f, rain);
                break;
            case Glyph.Rain:
                Cloud(p, new Vector2(0f, 0.1f), 0.9f, cloud);
                Drops(p, 3, 0.14f, 0.045f, rain);
                break;
            case Glyph.HeavyRain:
                Cloud(p, new Vector2(0f, 0.1f), 0.9f, cloud);
                Drops(p, 4, 0.11f, 0.05f, rain);
                break;
            case Glyph.Storm:
                Cloud(p, new Vector2(0f, 0.1f), 0.9f, cloud);
                p.Triangle(new Vector2(0.06f, -0.06f), new Vector2(-0.09f, -0.26f), new Vector2(0.03f, -0.24f), bolt);
                p.Triangle(new Vector2(-0.03f, -0.2f), new Vector2(0.09f, -0.2f), new Vector2(-0.06f, -0.44f), bolt);
                break;
            case Glyph.Snow:
                Cloud(p, new Vector2(0f, 0.1f), 0.9f, cloud);
                for (int i = 0; i < 3; i++) Flake(p, new Vector2(-0.15f + i * 0.15f, -0.27f + (i % 2) * 0.06f), 0.055f, moon);
                break;
        }
    }

    static void Sun(Painter p, Vector2 c, float radius, float rayIn, float rayOut, Color color)
    {
        p.Circle(c, radius, color);
        for (int i = 0; i < 8; i++)
        {
            float a = i * Mathf.PI / 4f;
            var dir = new Vector2(Mathf.Cos(a), Mathf.Sin(a));
            p.Bar(c + dir * rayIn, c + dir * rayOut, radius * 0.34f, color);
        }
    }

    /// <summary>A crescent: the strip between a half circle and a narrower half ellipse inside it.</summary>
    static void Moon(Painter p, Vector2 c, float radius, Color color)
    {
        const int steps = 16;
        for (int i = 0; i < steps; i++)
        {
            float a0 = Mathf.Lerp(Mathf.PI * 0.5f, Mathf.PI * 1.5f, i / (float)steps);
            float a1 = Mathf.Lerp(Mathf.PI * 0.5f, Mathf.PI * 1.5f, (i + 1) / (float)steps);
            Vector2 o0 = c + new Vector2(Mathf.Cos(a0), Mathf.Sin(a0)) * radius;
            Vector2 o1 = c + new Vector2(Mathf.Cos(a1), Mathf.Sin(a1)) * radius;
            Vector2 i0 = c + new Vector2(Mathf.Cos(a0) * radius * 0.3f, Mathf.Sin(a0) * radius);
            Vector2 i1 = c + new Vector2(Mathf.Cos(a1) * radius * 0.3f, Mathf.Sin(a1) * radius);
            p.Quad(o0, o1, i1, i0, color);
        }
    }

    static void Cloud(Painter p, Vector2 c, float scale, Color color)
    {
        p.Circle(c + new Vector2(-0.18f, -0.02f) * scale, 0.15f * scale, color);
        p.Circle(c + new Vector2(0.02f, 0.07f) * scale, 0.21f * scale, color);
        p.Circle(c + new Vector2(0.2f, -0.03f) * scale, 0.14f * scale, color);
        p.Quad(c + new Vector2(-0.18f, -0.17f) * scale, c + new Vector2(0.2f, -0.17f) * scale,
               c + new Vector2(0.2f, -0.02f) * scale, c + new Vector2(-0.18f, -0.02f) * scale, color);
    }

    static void Drops(Painter p, int count, float spacing, float thickness, Color color)
    {
        float start = -spacing * (count - 1) * 0.5f;
        for (int i = 0; i < count; i++)
        {
            float x = start + i * spacing;
            p.Bar(new Vector2(x + 0.04f, -0.14f), new Vector2(x - 0.03f, -0.36f), thickness, color);
        }
    }

    static void Flake(Painter p, Vector2 c, float r, Color color)
    {
        for (int i = 0; i < 3; i++)
        {
            float a = i * Mathf.PI / 3f + Mathf.PI / 2f;
            var d = new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * r;
            p.Bar(c - d, c + d, r * 0.45f, color);
        }
    }

    /// <summary>Maps the icon's unit square (-0.5..0.5) into the rect and writes triangles.</summary>
    struct Painter
    {
        readonly VertexHelper vh;
        readonly Vector2 centre;
        readonly float size;
        readonly Color tint;

        public Painter(VertexHelper vh, Rect rect, Color tint)
        {
            this.vh = vh;
            centre = rect.center;
            size = Mathf.Min(rect.width, rect.height);
            this.tint = tint;
        }

        Vector2 Map(Vector2 unit) => centre + unit * size;

        int Vert(Vector2 unit, Color color)
        {
            int index = vh.currentVertCount;
            vh.AddVert(Map(unit), color * tint, Vector4.zero);
            return index;
        }

        public void Triangle(Vector2 a, Vector2 b, Vector2 c, Color color)
            => vh.AddTriangle(Vert(a, color), Vert(b, color), Vert(c, color));

        public void Quad(Vector2 a, Vector2 b, Vector2 c, Vector2 d, Color color)
        {
            int i0 = Vert(a, color), i1 = Vert(b, color), i2 = Vert(c, color), i3 = Vert(d, color);
            vh.AddTriangle(i0, i1, i2);
            vh.AddTriangle(i0, i2, i3);
        }

        public void Circle(Vector2 c, float radius, Color color, int segments = 20)
        {
            int centreIndex = Vert(c, color);
            int first = vh.currentVertCount;
            for (int i = 0; i < segments; i++)
            {
                float a = i * Mathf.PI * 2f / segments;
                Vert(c + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * radius, color);
            }
            for (int i = 0; i < segments; i++)
                vh.AddTriangle(centreIndex, first + i, first + (i + 1) % segments);
        }

        /// <summary>A bar with round ends, from <paramref name="a"/> to <paramref name="b"/>.</summary>
        public void Bar(Vector2 a, Vector2 b, float thickness, Color color)
        {
            Vector2 along = b - a;
            if (along.sqrMagnitude < 1e-8f) { Circle(a, thickness * 0.5f, color, 10); return; }
            Vector2 side = new Vector2(-along.y, along.x).normalized * thickness * 0.5f;
            Quad(a - side, b - side, b + side, a + side, color);
            Circle(a, thickness * 0.5f, color, 10);
            Circle(b, thickness * 0.5f, color, 10);
        }
    }
}
