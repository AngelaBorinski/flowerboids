using UnityEngine;

/// <summary>
/// Builds a cherry blossom petal mesh: narrow at the base, wide and rounded
/// at the tip with the little V-shaped notch sakura petals have, and cupped
/// so the edges curl up off the water. Length is 1 unit along +Z, centered
/// on the origin; the petal faces +Y.
/// </summary>
public static class PetalMeshBuilder
{
    public static Mesh Create(float cup = 0.12f, float tipLift = 0.06f, int rows = 14, int columns = 10)
    {
        var mesh = new Mesh { name = "Cherry Petal" };
        int vertexCount = (rows + 1) * (columns + 1);
        var vertices = new Vector3[vertexCount];
        var uvs = new Vector2[vertexCount];

        for (int r = 0; r <= rows; r++)
        {
            float u = r / (float)rows; // 0 = base, 1 = tip
            for (int c = 0; c <= columns; c++)
            {
                float v = c / (float)columns * 2f - 1f; // -1 .. 1 across
                float a = Mathf.Abs(v);

                // Width grows quickly from the base and stays wide toward the tip.
                float halfWidth = 0.36f * Mathf.Pow(u, 0.55f) * (1f - 0.18f * u * u);

                // Columns away from the middle are shorter (rounded tip),
                // and the middle is pulled in to form the notch.
                float length = 1f - 0.30f * a * a;
                length -= 0.11f * Mathf.Pow(Mathf.Max(0f, 1f - a / 0.32f), 2f);

                float x = v * halfWidth;
                float z = -0.5f + u * length;

                // Cup: edges curl up; the tip lifts slightly.
                float y = cup * a * a * Mathf.Sqrt(u) + tipLift * u * u * u;

                int i = r * (columns + 1) + c;
                vertices[i] = new Vector3(x, y, z);
                uvs[i] = new Vector2(c / (float)columns, u);
            }
        }

        var triangles = new int[rows * columns * 6];
        int t = 0;
        for (int r = 0; r < rows; r++)
        {
            for (int c = 0; c < columns; c++)
            {
                int i = r * (columns + 1) + c;
                int up = i + columns + 1;
                // Wound so the front face points up (+Y).
                triangles[t++] = i;
                triangles[t++] = up;
                triangles[t++] = i + 1;
                triangles[t++] = i + 1;
                triangles[t++] = up;
                triangles[t++] = up + 1;
            }
        }

        mesh.vertices = vertices;
        mesh.uv = uvs;
        mesh.triangles = triangles;
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        return mesh;
    }
}
