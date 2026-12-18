using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Builds the procedural textures (petal, riverbed, soft dot) and fallback
/// URP materials. The editor setup saves the textures as PNGs; the runtime
/// only calls these if a material or texture is missing.
/// </summary>
public static class PondMaterials
{
    const string LitShader = "Universal Render Pipeline/Lit";

    // ---------- Materials ----------

    public static Material CreateLit(Color color, Texture texture, float smoothness, bool twoSided)
    {
        var shader = Shader.Find(LitShader);
        var material = new Material(shader);
        ConfigureLit(material, color, texture, smoothness, twoSided);
        return material;
    }

    /// <summary>Sets up a URP Lit material as an opaque surface.</summary>
    public static void ConfigureLit(Material material, Color color, Texture texture, float smoothness, bool twoSided)
    {
        material.SetColor("_BaseColor", color);
        if (texture != null) material.SetTexture("_BaseMap", texture);
        material.SetFloat("_Smoothness", smoothness);
        material.SetFloat("_Metallic", 0f);
        material.SetFloat("_Cull", twoSided ? (float)CullMode.Off : (float)CullMode.Back);
        material.enableInstancing = true;
    }

    /// <summary>A see-through URP Lit material (used only if the custom water shader fails).</summary>
    public static Material CreateTransparentLit(Color color, float smoothness)
    {
        var material = new Material(Shader.Find(LitShader));
        material.SetColor("_BaseColor", color);
        material.SetFloat("_Smoothness", smoothness);
        material.SetFloat("_Metallic", 0f);
        material.SetFloat("_Surface", 1f); // Transparent
        material.SetFloat("_Blend", 0f);   // Alpha
        material.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
        material.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
        material.SetFloat("_SrcBlendAlpha", (float)BlendMode.One);
        material.SetFloat("_DstBlendAlpha", (float)BlendMode.OneMinusSrcAlpha);
        material.SetFloat("_ZWrite", 0f);
        material.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        material.SetOverrideTag("RenderType", "Transparent");
        material.renderQueue = (int)RenderQueue.Transparent;
        material.SetShaderPassEnabled("ShadowCaster", false);
        return material;
    }

    /// <summary>Unlit, alpha-blended color (for the hand ring).</summary>
    public static Material CreateUnlitTransparent(Color color)
    {
        var shader = Shader.Find("PetalPond/SoftUnlit");
        if (shader == null || !shader.isSupported) shader = Shader.Find("Sprites/Default");
        var material = new Material(shader);
        material.color = color;
        if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", color);
        return material;
    }

    // ---------- Petal texture ----------

    /// <summary>
    /// A cherry blossom petal: creamy white at the base, blushing pink toward
    /// the tip and edges, with faint veins fanning out from the base.
    /// U runs across the petal, V from base (0) to tip (1).
    /// </summary>
    public static Texture2D CreatePetalTexture(int width = 128, int height = 256)
    {
        var texture = new Texture2D(width, height, TextureFormat.RGBA32, true);
        texture.name = "Petal";
        texture.wrapMode = TextureWrapMode.Clamp;
        var pixels = new Color32[width * height];

        var baseColor = new Color(1.00f, 0.97f, 0.90f);
        var middleColor = new Color(1.00f, 0.90f, 0.93f);
        var tipColor = new Color(0.97f, 0.66f, 0.78f);
        var veinColor = new Color(0.93f, 0.62f, 0.74f);

        for (int y = 0; y < height; y++)
        {
            float v = (y + 0.5f) / height;
            for (int x = 0; x < width; x++)
            {
                float u = (x + 0.5f) / width;
                float across = Mathf.Abs(u - 0.5f) * 2f; // 0 at the midline, 1 at the edge

                Color c = v < 0.45f
                    ? Color.Lerp(baseColor, middleColor, Smooth(0.05f, 0.45f, v))
                    : Color.Lerp(middleColor, tipColor, Smooth(0.45f, 1.0f, v) * 0.85f);

                // Edges blush pinker.
                c = Color.Lerp(c, tipColor, Smooth(0.55f, 1f, across) * 0.45f);

                // Veins fan out from the base.
                float angle = Mathf.Atan2((u - 0.5f) * 0.8f, v + 0.08f);
                float vein = Mathf.Pow(Mathf.Abs(Mathf.Sin(angle * 18f)), 18f);
                vein *= Smooth(0.08f, 0.35f, v) * (1f - Smooth(0.75f, 0.98f, v)) * 0.35f;
                c = Color.Lerp(c, veinColor, vein);

                // A soft greenish-yellow spot where the petal attached to the flower.
                float stem = 1f - Smooth(0f, 0.08f, v + across * 0.03f);
                c = Color.Lerp(c, new Color(0.92f, 0.88f, 0.62f), stem * 0.6f);

                c.a = 1f;
                pixels[y * width + x] = c;
            }
        }
        texture.SetPixels32(pixels);
        texture.Apply(true);
        return texture;
    }

    // ---------- Riverbed texture ----------

    /// <summary>
    /// A tileable pond floor: dark silt with scattered rounded pebbles and
    /// patches of moss, kept dark so the pink petals stand out.
    /// </summary>
    public static Texture2D CreateBedTexture(int size = 512, int seed = 7)
    {
        var texture = new Texture2D(size, size, TextureFormat.RGBA32, true);
        texture.name = "Pond Bed";
        texture.wrapMode = TextureWrapMode.Repeat;
        var pixels = new Color[size * size];
        var random = new System.Random(seed);

        var silt = new Color(0.20f, 0.22f, 0.18f);
        var moss = new Color(0.16f, 0.26f, 0.15f);
        var sand = new Color(0.33f, 0.31f, 0.24f);

        // Silt and moss from periodic noise so the texture tiles seamlessly.
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float u = x / (float)size, v = y / (float)size;
                float n = TileNoise(u, v, 4, 11) * 0.55f + TileNoise(u, v, 12, 23) * 0.3f + TileNoise(u, v, 32, 37) * 0.15f;
                float m = TileNoise(u, v, 3, 51);
                Color c = Color.Lerp(silt, sand, Mathf.Clamp01(n * 1.3f - 0.25f));
                c = Color.Lerp(c, moss, Smooth(0.55f, 0.75f, m) * 0.8f);
                pixels[y * size + x] = c;
            }
        }

        // Pebbles: soft-edged, slightly shaded ellipses, wrapped at the borders.
        int pebbles = size * size / 1400;
        for (int k = 0; k < pebbles; k++)
        {
            float cx = (float)random.NextDouble() * size;
            float cy = (float)random.NextDouble() * size;
            float r = Mathf.Lerp(size * 0.008f, size * 0.03f, Mathf.Pow((float)random.NextDouble(), 2f));
            float stretch = Mathf.Lerp(0.7f, 1.3f, (float)random.NextDouble());
            float tone = (float)random.NextDouble();
            var stone = Color.Lerp(new Color(0.30f, 0.29f, 0.27f), new Color(0.45f, 0.42f, 0.36f), tone);
            int reach = Mathf.CeilToInt(r * 1.4f);
            for (int oy = -reach; oy <= reach; oy++)
            {
                for (int ox = -reach; ox <= reach; ox++)
                {
                    float ex = ox / (r * stretch), ey = oy / (r / stretch);
                    float d = Mathf.Sqrt(ex * ex + ey * ey);
                    if (d > 1.15f) continue;
                    int px = ((int)cx + ox) % size; if (px < 0) px += size;
                    int py = ((int)cy + oy) % size; if (py < 0) py += size;
                    int i = py * size + px;
                    float coverage = 1f - Smooth(0.85f, 1.15f, d);
                    // Light from the upper left, a dark rim like a contact shadow.
                    float shade = 1f + 0.25f * (-ex - ey) * 0.5f * (1f - d);
                    Color c = stone * shade;
                    c = Color.Lerp(c, c * 0.55f, Smooth(0.75f, 1f, d));
                    pixels[i] = Color.Lerp(pixels[i], c, coverage);
                }
            }
        }

        texture.SetPixels(pixels);
        texture.Apply(true);
        return texture;
    }

    // Smooth, tileable value noise: a lattice of `cells` that wraps at 1.
    static float TileNoise(float u, float v, int cells, int seed)
    {
        float x = u * cells, y = v * cells;
        int x0 = Mathf.FloorToInt(x), y0 = Mathf.FloorToInt(y);
        float tx = x - x0, ty = y - y0;
        tx = tx * tx * (3f - 2f * tx);
        ty = ty * ty * (3f - 2f * ty);
        float a = Hash(x0, y0, cells, seed), b = Hash(x0 + 1, y0, cells, seed);
        float c = Hash(x0, y0 + 1, cells, seed), d = Hash(x0 + 1, y0 + 1, cells, seed);
        return Mathf.Lerp(Mathf.Lerp(a, b, tx), Mathf.Lerp(c, d, tx), ty);
    }

    static float Hash(int x, int y, int period, int seed)
    {
        x = ((x % period) + period) % period;
        y = ((y % period) + period) % period;
        unchecked
        {
            uint h = (uint)(x * 374761393 + y * 668265263 + seed * 982451653);
            h = (h ^ (h >> 13)) * 1274126177u;
            h ^= h >> 16;
            return (h & 0xFFFFFF) / (float)0xFFFFFF;
        }
    }

    static float Smooth(float edge0, float edge1, float x)
    {
        float t = Mathf.Clamp01((x - edge0) / (edge1 - edge0));
        return t * t * (3f - 2f * t);
    }
}
