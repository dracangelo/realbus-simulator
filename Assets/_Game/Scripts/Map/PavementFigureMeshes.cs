using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Low-poly people for the pavement crowd. Each figure is one mesh of a dozen
/// boxes (about 150 triangles) whose colours come from a small palette texture,
/// so every person in the street shares one material and is drawn instanced.
///
/// Walking is a flipbook: three baked poses (left stride, legs passing, right
/// stride) swapped on the renderer as the figure covers ground. That costs one
/// mesh reference change per step instead of a skinned rig per person, which is
/// what makes a crowd of a hundred affordable on a phone.
/// </summary>
public static class PavementFigureMeshes
{
    public enum Pose { StrideLeft = 0, Passing = 1, StrideRight = 2 }
    public const int PoseCount = 3;
    /// <summary>Ground covered by one step at a height scale of 1.</summary>
    public const float StepLength = 0.72f;
    public const float LegSwingDegrees = 26f;
    public const float ArmSwingDegrees = 20f;

    public struct Outfit
    {
        public int skin, hair, top, bottom, shoes, bag;
        public bool skirt, shortSleeves, cap, backpack, uniform;
    }

    // ── Palette ─────────────────────────────────────────────────────────────
    const int SwatchPixels = 4;
    const int SwatchColumns = 8;

    static readonly Color[] Palette =
    {
        // 0-3 skin
        new Color(.27f, .17f, .11f), new Color(.36f, .23f, .15f), new Color(.45f, .30f, .20f), new Color(.21f, .13f, .09f),
        // 4-5 hair
        new Color(.06f, .05f, .05f), new Color(.15f, .11f, .08f),
        // 6-8 shoes
        new Color(.08f, .08f, .08f), new Color(.30f, .20f, .12f), new Color(.85f, .85f, .82f),
        // 9-22 tops
        new Color(.92f, .92f, .90f), new Color(.40f, .62f, .85f), new Color(.75f, .14f, .14f), new Color(.12f, .18f, .38f),
        new Color(.45f, .10f, .16f), new Color(.92f, .75f, .15f), new Color(.15f, .50f, .28f), new Color(.12f, .12f, .13f),
        new Color(.52f, .53f, .55f), new Color(.95f, .48f, .12f), new Color(.62f, .25f, .55f), new Color(.10f, .55f, .62f),
        new Color(.85f, .55f, .62f), new Color(.70f, .62f, .45f),
        // 23-28 trousers
        new Color(.10f, .10f, .12f), new Color(.14f, .18f, .30f), new Color(.55f, .48f, .34f), new Color(.38f, .39f, .42f),
        new Color(.20f, .32f, .52f), new Color(.30f, .24f, .18f),
        // 29-34 skirts and dresses (kitenge brights)
        new Color(.80f, .25f, .10f), new Color(.10f, .42f, .58f), new Color(.88f, .70f, .10f), new Color(.45f, .12f, .40f),
        new Color(.18f, .48f, .22f), new Color(.70f, .12f, .22f),
        // 35-38 school uniform: green jumper, maroon jumper, grey shorts, white shirt collar
        new Color(.12f, .38f, .20f), new Color(.42f, .10f, .14f), new Color(.45f, .46f, .48f), new Color(.95f, .95f, .95f),
        // 39-41 bags
        new Color(.18f, .18f, .20f), new Color(.55f, .30f, .12f), new Color(.20f, .30f, .55f),
    };

    const int SkinFirst = 0, SkinCount = 4;
    const int HairFirst = 4, HairCount = 2;
    const int ShoeFirst = 6, ShoeCount = 3;
    const int TopFirst = 9, TopCount = 14;
    const int TrouserFirst = 23, TrouserCount = 6;
    const int SkirtFirst = 29, SkirtCount = 6;
    const int UniformGreen = 35, UniformMaroon = 36, UniformShorts = 37;
    const int BagFirst = 39, BagCount = 3;

    public static int PaletteSize => Palette.Length;

    /// <summary>Texture coordinate at the centre of a palette swatch.</summary>
    public static Vector2 SwatchUv(int index)
    {
        int rows = Mathf.CeilToInt(Palette.Length / (float)SwatchColumns);
        int column = index % SwatchColumns, row = index / SwatchColumns;
        return new Vector2((column + .5f) / SwatchColumns, (row + .5f) / rows);
    }

    public static Texture2D BuildPaletteTexture()
    {
        int rows = Mathf.CeilToInt(Palette.Length / (float)SwatchColumns);
        var texture = new Texture2D(SwatchColumns * SwatchPixels, rows * SwatchPixels, TextureFormat.RGBA32, false)
        {
            name = "PavementCrowdPalette",
            filterMode = FilterMode.Point,
            wrapMode = TextureWrapMode.Clamp
        };
        var pixels = new Color[texture.width * texture.height];
        for (int i = 0; i < pixels.Length; i++) pixels[i] = Color.magenta;
        for (int index = 0; index < Palette.Length; index++)
        {
            int column = index % SwatchColumns, row = index / SwatchColumns;
            for (int y = 0; y < SwatchPixels; y++)
            for (int x = 0; x < SwatchPixels; x++)
                pixels[(row * SwatchPixels + y) * texture.width + column * SwatchPixels + x] = Palette[index];
        }
        texture.SetPixels(pixels);
        texture.Apply(false, true);
        return texture;
    }

    // ── Outfits ─────────────────────────────────────────────────────────────
    /// <summary>
    /// A deterministic outfit for a seed. A third of adults wear a skirt or dress,
    /// some carry a backpack, some wear a cap; pupils wear a school jumper.
    /// </summary>
    public static Outfit OutfitFor(uint seed, bool pupil)
    {
        uint h = StreetscapePolicy.Mix(seed * 2654435761u + 17u);
        var outfit = new Outfit
        {
            skin = SkinFirst + (int)(h % SkinCount),
            hair = HairFirst + (int)(h / 7 % HairCount),
            shoes = ShoeFirst + (int)(h / 13 % ShoeCount),
            bag = BagFirst + (int)(h / 17 % BagCount),
        };
        if (pupil)
        {
            outfit.uniform = true;
            outfit.top = h / 19 % 2 == 0 ? UniformGreen : UniformMaroon;
            outfit.skirt = h / 23 % 2 == 0;
            outfit.bottom = outfit.skirt ? outfit.top : UniformShorts;
            outfit.backpack = true;
            outfit.shoes = ShoeFirst;
            return outfit;
        }
        outfit.top = TopFirst + (int)(h / 29 % TopCount);
        outfit.skirt = h / 31 % 3 == 0;
        outfit.bottom = outfit.skirt ? SkirtFirst + (int)(h / 37 % SkirtCount) : TrouserFirst + (int)(h / 41 % TrouserCount);
        outfit.shortSleeves = h / 43 % 2 == 0;
        outfit.cap = !outfit.skirt && h / 47 % 4 == 0;
        outfit.backpack = h / 53 % 5 == 0;
        return outfit;
    }

    /// <summary>
    /// Which pose a walker shows after covering <paramref name="steps"/> steps:
    /// left stride, passing, right stride, passing.
    /// </summary>
    public static Pose PoseForSteps(float steps)
    {
        int quarter = Mathf.FloorToInt(Mathf.Repeat(steps, 2f) * 2f);
        switch (quarter)
        {
            case 0: return Pose.StrideLeft;
            case 2: return Pose.StrideRight;
            default: return Pose.Passing;
        }
    }

    // ── Mesh ────────────────────────────────────────────────────────────────
    sealed class Builder
    {
        public readonly List<Vector3> vertices = new List<Vector3>(320);
        public readonly List<Vector3> normals = new List<Vector3>(320);
        public readonly List<Vector2> uvs = new List<Vector2>(320);
        public readonly List<int> triangles = new List<int>(480);

        /// <summary>Adds a box of <paramref name="size"/> centred at <paramref name="centre"/>, turned about <paramref name="pivot"/>.</summary>
        public void Box(Vector3 centre, Vector3 size, int swatch, Vector3 pivot, Quaternion turn)
        {
            Vector2 uv = SwatchUv(swatch);
            Vector3 h = size * .5f;
            for (int face = 0; face < 6; face++)
            {
                Vector3 n, u, v;
                switch (face)
                {
                    case 0: n = Vector3.right; u = Vector3.forward; v = Vector3.up; break;
                    case 1: n = Vector3.left; u = Vector3.back; v = Vector3.up; break;
                    case 2: n = Vector3.up; u = Vector3.right; v = Vector3.forward; break;
                    case 3: n = Vector3.down; u = Vector3.right; v = Vector3.back; break;
                    case 4: n = Vector3.forward; u = Vector3.left; v = Vector3.up; break;
                    default: n = Vector3.back; u = Vector3.right; v = Vector3.up; break;
                }
                Vector3 faceCentre = centre + Vector3.Scale(n, h);
                Vector3 du = Vector3.Scale(u, h), dv = Vector3.Scale(v, h);
                int start = vertices.Count;
                vertices.Add(pivot + turn * (faceCentre - du - dv - pivot));
                vertices.Add(pivot + turn * (faceCentre + du - dv - pivot));
                vertices.Add(pivot + turn * (faceCentre + du + dv - pivot));
                vertices.Add(pivot + turn * (faceCentre - du + dv - pivot));
                Vector3 turned = turn * n;
                for (int i = 0; i < 4; i++) { normals.Add(turned); uvs.Add(uv); }
                // Clockwise seen from outside, Unity's front face.
                triangles.Add(start); triangles.Add(start + 2); triangles.Add(start + 1);
                triangles.Add(start); triangles.Add(start + 3); triangles.Add(start + 2);
            }
        }

        public void Box(Vector3 centre, Vector3 size, int swatch) => Box(centre, size, swatch, centre, Quaternion.identity);
    }

    /// <summary>
    /// Builds one figure, 1.70 m tall at scale 1, feet on the origin, facing +Z.
    /// </summary>
    public static Mesh Build(Outfit outfit, Pose pose)
    {
        var b = new Builder();
        float legSwing = pose == Pose.StrideLeft ? LegSwingDegrees : pose == Pose.StrideRight ? -LegSwingDegrees : 0f;
        float armSwing = -legSwing / LegSwingDegrees * ArmSwingDegrees;

        const float hip = .88f, shoulder = 1.40f;
        int legColour = outfit.skirt ? outfit.skin : outfit.bottom;
        // A pupil in shorts shows bare legs below the knee; the box stays one colour, so use skin.
        if (outfit.uniform && !outfit.skirt) legColour = outfit.skin;
        for (int side = -1; side <= 1; side += 2)
        {
            float swing = side < 0 ? legSwing : -legSwing;
            var turn = Quaternion.Euler(swing, 0f, 0f);
            var pivot = new Vector3(side * .09f, hip, 0f);
            b.Box(new Vector3(side * .09f, hip - .40f, 0f), new Vector3(.15f, .80f, .16f), legColour, pivot, turn);
            b.Box(new Vector3(side * .09f, .045f, .04f), new Vector3(.14f, .09f, .26f), outfit.shoes, pivot, turn);
        }

        if (outfit.skirt)
            b.Box(new Vector3(0f, .66f, 0f), new Vector3(.40f, .50f, .27f), outfit.bottom);
        else if (outfit.uniform)
            b.Box(new Vector3(0f, .76f, 0f), new Vector3(.36f, .26f, .22f), outfit.bottom);

        b.Box(new Vector3(0f, 1.16f, 0f), new Vector3(.38f, .56f, .22f), outfit.top);

        for (int side = -1; side <= 1; side += 2)
        {
            float swing = side < 0 ? armSwing : -armSwing;
            var turn = Quaternion.Euler(swing, 0f, 0f);
            var pivot = new Vector3(side * .245f, shoulder, 0f);
            int sleeve = outfit.shortSleeves ? outfit.skin : outfit.top;
            b.Box(new Vector3(side * .245f, shoulder - .27f, 0f), new Vector3(.10f, .56f, .11f), sleeve, pivot, turn);
            b.Box(new Vector3(side * .245f, shoulder - .60f, 0f), new Vector3(.09f, .11f, .10f), outfit.skin, pivot, turn);
        }

        b.Box(new Vector3(0f, 1.585f, .01f), new Vector3(.19f, .23f, .21f), outfit.skin);
        if (outfit.cap)
        {
            b.Box(new Vector3(0f, 1.72f, 0f), new Vector3(.21f, .06f, .23f), outfit.top);
            b.Box(new Vector3(0f, 1.70f, .15f), new Vector3(.19f, .02f, .10f), outfit.top);
        }
        else
        {
            b.Box(new Vector3(0f, 1.715f, -.01f), new Vector3(.20f, .05f, .22f), outfit.hair);
        }

        if (outfit.backpack)
            b.Box(new Vector3(0f, 1.20f, -.17f), new Vector3(.28f, .34f, .12f), outfit.bag);

        // A stride lifts both feet as the legs swing from the hip; the body drops
        // instead, so the lowest point of every pose stands on the footway.
        float lowest = float.MaxValue;
        foreach (var v in b.vertices) lowest = Mathf.Min(lowest, v.y);
        for (int i = 0; i < b.vertices.Count; i++) b.vertices[i] -= new Vector3(0f, lowest, 0f);

        var mesh = new Mesh { name = $"PavementFigure_{pose}" };
        mesh.SetVertices(b.vertices);
        mesh.SetNormals(b.normals);
        mesh.SetUVs(0, b.uvs);
        mesh.SetTriangles(b.triangles, 0);
        mesh.RecalculateBounds();
        mesh.UploadMeshData(true);
        return mesh;
    }
}
