using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// The pond's water surface: a height-field wave simulation (the classic
/// two-buffer ripple algorithm) running on the CPU, drawn as a grid mesh whose
/// vertices rise and fall with the waves.
///
/// Because the heights live on the CPU, the petals can ask for the water
/// height and slope under them every frame (SampleHeight / SampleSlope).
/// That is what makes them bob, tilt and get pushed by ripples instead of
/// looking pasted on top of the water.
///
/// The hand disturbs the water too:
///   moving hand  -> a wake (a trough dragged along the hand's path)
///   closing fist -> the water dips under the palm (stronger the faster you close)
///   opening hand -> a splash ring (stronger the faster you open)
/// </summary>
[DefaultExecutionOrder(-50)]
[RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
public class WaterSurface : MonoBehaviour
{
    public static WaterSurface Instance { get; private set; }

    [Header("Size (centered on this object, flat on the XZ plane)")]
    public Vector2 size = new Vector2(22f, 14f);
    [Tooltip("Simulation cells along the X axis. Z follows the aspect ratio.")]
    [Range(64, 256)] public int resolution = 176;

    [Header("Wave simulation")]
    [Tooltip("Simulation steps per second. Higher = faster ripples.")]
    [Range(20f, 120f)] public float stepsPerSecond = 60f;
    [Tooltip("How much of each wave survives one step. Lower = ripples die out sooner.")]
    [Range(0.95f, 0.999f)] public float damping = 0.986f;
    [Tooltip("Cells near the border that soak up waves so they don't bounce back.")]
    [Range(0, 24)] public int spongeCells = 10;
    [Tooltip("Largest height a ripple may reach (keeps big splashes stable).")]
    public float maxRippleHeight = 0.15f;

    [Header("Gentle ambient swell")]
    public float swellHeight = 0.018f;
    public float swellSpeed = 0.6f;

    [Header("Rain-like idle drops (keeps the pond alive)")]
    [Range(0f, 3f)] public float idleDropsPerSecond = 0.35f;
    public float idleDropHeight = 0.02f;

    [Header("Hand -> water")]
    public HandGestureInput hand;
    [Tooltip("Hand speed (units/sec) at which the wake starts.")]
    public float wakeStartSpeed = 1.2f;
    [Tooltip("Hand speed at which the wake is at full depth.")]
    public float wakeFullSpeed = 9f;
    public float wakeRadius = 0.55f;
    public float wakeDepth = 0.012f;
    public float fistRadius = 1.1f;
    [Tooltip("How far the water dips per (closing speed)^2.")]
    public float fistDip = 0.008f;
    public float splashRadius = 0.9f;
    [Tooltip("How high the splash rises per (opening speed)^2.")]
    public float splashHeight = 0.008f;

    [Header("Look")]
    [Tooltip("Ripple height that shows as full 'crest' brightness in the shader.")]
    public float crestHeight = 0.06f;
    public Material waterMaterial;

    // Simulation buffers.
    int nx, nz;
    float dx, dz;
    float[] current, previous, sponge;
    float accumulator;

    // Mesh buffers.
    Mesh mesh;
    Vector3[] vertices;
    Vector3[] normals;
    Color32[] colors;

    Vector3 lastHandPosition;
    bool hadHand;

    public int CellsX => nx;
    public int CellsZ => nz;

    void Awake()
    {
        Instance = this;
        BuildSimulation();
        BuildMesh();
        SetUpMaterial();
    }

    void OnDestroy()
    {
        if (Instance == this) Instance = null;
        if (mesh != null) Destroy(mesh);
    }

    void BuildSimulation()
    {
        nx = Mathf.Max(16, resolution);
        nz = Mathf.Max(16, Mathf.RoundToInt(resolution * size.y / size.x));
        dx = size.x / (nx - 1);
        dz = size.y / (nz - 1);

        current = new float[nx * nz];
        previous = new float[nx * nz];
        sponge = new float[nx * nz];

        // Damping multiplier that falls off toward the edges, so waves fade instead of reflecting.
        for (int z = 0; z < nz; z++)
        {
            for (int x = 0; x < nx; x++)
            {
                int edge = Mathf.Min(Mathf.Min(x, nx - 1 - x), Mathf.Min(z, nz - 1 - z));
                float t = spongeCells > 0 ? Mathf.Clamp01(edge / (float)spongeCells) : 1f;
                sponge[z * nx + x] = Mathf.Lerp(0.85f, 1f, t * t);
            }
        }
    }

    void BuildMesh()
    {
        mesh = new Mesh { name = "Water Surface" };
        mesh.indexFormat = IndexFormat.UInt32;
        mesh.MarkDynamic();

        vertices = new Vector3[nx * nz];
        normals = new Vector3[nx * nz];
        colors = new Color32[nx * nz];
        var uvs = new Vector2[nx * nz];

        for (int z = 0; z < nz; z++)
        {
            for (int x = 0; x < nx; x++)
            {
                int i = z * nx + x;
                vertices[i] = new Vector3(-size.x * 0.5f + x * dx, 0f, -size.y * 0.5f + z * dz);
                normals[i] = Vector3.up;
                uvs[i] = new Vector2(x / (float)(nx - 1), z / (float)(nz - 1));
                colors[i] = new Color32(0, 0, 0, 255);
            }
        }

        var triangles = new int[(nx - 1) * (nz - 1) * 6];
        int t = 0;
        for (int z = 0; z < nz - 1; z++)
        {
            for (int x = 0; x < nx - 1; x++)
            {
                int i = z * nx + x;
                triangles[t++] = i;
                triangles[t++] = i + nx;
                triangles[t++] = i + 1;
                triangles[t++] = i + 1;
                triangles[t++] = i + nx;
                triangles[t++] = i + nx + 1;
            }
        }

        mesh.SetVertices(vertices);
        mesh.SetNormals(normals);
        mesh.SetColors(colors);
        mesh.SetUVs(0, uvs);
        mesh.SetTriangles(triangles, 0);
        // Generous bounds so the waves never get culled.
        mesh.bounds = new Bounds(Vector3.zero, new Vector3(size.x, 2f, size.y));

        GetComponent<MeshFilter>().sharedMesh = mesh;
    }

    void SetUpMaterial()
    {
        var meshRenderer = GetComponent<MeshRenderer>();
        meshRenderer.shadowCastingMode = ShadowCastingMode.Off;
        meshRenderer.receiveShadows = true;

        Material material = waterMaterial;
        if (material == null || material.shader == null || !material.shader.isSupported)
        {
            Debug.LogWarning("Petal Pond: the custom water shader isn't available, using URP Lit instead.");
            material = PondMaterials.CreateTransparentLit(new Color(0.16f, 0.38f, 0.42f, 0.6f), 0.95f);
        }
        meshRenderer.sharedMaterial = material;
    }

    void Update()
    {
        float dt = Time.deltaTime;
        if (dt <= 0f) return;

        ApplyHand(dt);
        ApplyIdleDrops(dt);

        // Fixed-rate simulation steps so ripples move at the same speed at any frame rate.
        accumulator += dt;
        float stepTime = 1f / stepsPerSecond;
        int steps = 0;
        while (accumulator >= stepTime && steps < 4)
        {
            Step();
            accumulator -= stepTime;
            steps++;
        }
        if (steps == 4) accumulator = 0f;

        UpdateMesh();
    }

    // One step of the ripple algorithm: each cell becomes the average of its
    // neighbours (times two) minus its own previous value, then loses a little energy.
    void Step()
    {
        float d = damping;
        float limit = maxRippleHeight;
        for (int z = 1; z < nz - 1; z++)
        {
            int row = z * nx;
            for (int x = 1; x < nx - 1; x++)
            {
                int i = row + x;
                float next = (current[i - 1] + current[i + 1] + current[i - nx] + current[i + nx]) * 0.5f - previous[i];
                next *= d * sponge[i];
                if (next > limit) next = limit;
                else if (next < -limit) next = -limit;
                previous[i] = next;
            }
        }
        float[] swap = current;
        current = previous;
        previous = swap;
    }

    void ApplyHand(float dt)
    {
        if (hand == null || !hand.IsActive)
        {
            hadHand = false;
            return;
        }

        Vector3 position = hand.Position;
        if (!hadHand) lastHandPosition = position;

        // Wake: a trough dragged along the path, deeper the faster the hand moves.
        float speed = hand.Velocity.magnitude;
        float wake = Mathf.InverseLerp(wakeStartSpeed, wakeFullSpeed, speed);
        if (wake > 0f)
            DisturbSegment(lastHandPosition, position, wakeRadius, -wakeDepth * wake * Mathf.Min(dt * 60f, 2f));

        // Fist: the water dips under the palm while the hand closes.
        float closing = Mathf.Max(0f, -hand.OpenRate);
        if (closing > 0.05f)
            Disturb(position, fistRadius, -fistDip * closing * closing * dt);

        // Opening: a splash ring, stronger the faster the hand opens.
        float opening = Mathf.Max(0f, hand.OpenRate);
        if (opening > 0.05f)
            Disturb(position, splashRadius, splashHeight * opening * opening * dt);

        lastHandPosition = position;
        hadHand = true;
    }

    void ApplyIdleDrops(float dt)
    {
        if (idleDropsPerSecond <= 0f) return;
        if (Random.value < idleDropsPerSecond * dt)
        {
            Vector3 c = transform.position;
            var p = new Vector3(
                c.x + Random.Range(-0.45f, 0.45f) * size.x,
                c.y,
                c.z + Random.Range(-0.45f, 0.45f) * size.y);
            Disturb(p, Random.Range(0.15f, 0.3f), -idleDropHeight);
        }
    }

    // Swell waves: sin(kx*x + kz*z + w*t). Splitting each into an X part and a
    // Z part (sin(a+b) = sin a cos b + cos a sin b) lets the mesh update reuse
    // per-column and per-row values instead of calling sin/cos per vertex.
    static readonly float[] SwellKx = { 0.21f, -0.11f, 0.37f };
    static readonly float[] SwellKz = { 0.13f, 0.27f, -0.05f };
    static readonly float[] SwellW = { 1.3f, 0.9f, 1.7f };
    static readonly float[] SwellAmp = { 1f, 0.7f, 0.35f };
    float[] columnSin, columnCos, rowSin, rowCos;

    void UpdateMesh()
    {
        float time = Time.time;
        float inv2dx = 1f / (2f * dx);
        float inv2dz = 1f / (2f * dz);
        float crestScale = crestHeight > 0f ? 255f / crestHeight : 0f;
        Vector3 c = transform.position;

        if (columnSin == null || columnSin.Length != 3 * nx)
        {
            columnSin = new float[3 * nx]; columnCos = new float[3 * nx];
            rowSin = new float[3 * nz]; rowCos = new float[3 * nz];
        }
        float s = swellSpeed * time;
        for (int k = 0; k < 3; k++)
        {
            for (int x = 0; x < nx; x++)
            {
                float a = SwellKx[k] * (c.x + vertices[x].x);
                columnSin[k * nx + x] = Mathf.Sin(a); columnCos[k * nx + x] = Mathf.Cos(a);
            }
            for (int z = 0; z < nz; z++)
            {
                float b = SwellKz[k] * (c.z + vertices[z * nx].z) + SwellW[k] * s;
                rowSin[k * nz + z] = Mathf.Sin(b); rowCos[k * nz + z] = Mathf.Cos(b);
            }
        }
        float h0 = swellHeight;

        for (int z = 0; z < nz; z++)
        {
            int zm = z > 0 ? z - 1 : z;
            int zp = z < nz - 1 ? z + 1 : z;
            for (int x = 0; x < nx; x++)
            {
                int i = z * nx + x;
                int xm = x > 0 ? x - 1 : x;
                int xp = x < nx - 1 ? x + 1 : x;

                float swell = 0f, swellDx = 0f, swellDz = 0f;
                for (int k = 0; k < 3; k++)
                {
                    float sa = columnSin[k * nx + x], ca = columnCos[k * nx + x];
                    float sb = rowSin[k * nz + z], cb = rowCos[k * nz + z];
                    float sinTotal = sa * cb + ca * sb;   // sin(a + b)
                    float cosTotal = ca * cb - sa * sb;   // cos(a + b)
                    float amp = h0 * SwellAmp[k];
                    swell += amp * sinTotal;
                    swellDx += amp * SwellKx[k] * cosTotal;
                    swellDz += amp * SwellKz[k] * cosTotal;
                }

                float h = current[i];
                vertices[i].y = h + swell;

                float slopeX = (current[z * nx + xp] - current[z * nx + xm]) * inv2dx + swellDx;
                float slopeZ = (current[zp * nx + x] - current[zm * nx + x]) * inv2dz + swellDz;
                normals[i] = new Vector3(-slopeX, 1f, -slopeZ).normalized;

                // Red channel = how disturbed this spot is (crest highlight in the shader).
                byte crest = (byte)Mathf.Min(255f, Mathf.Abs(h) * crestScale);
                colors[i] = new Color32(crest, 0, 0, 255);
            }
        }

        mesh.SetVertices(vertices);
        mesh.SetNormals(normals);
        mesh.SetColors(colors);
    }

    // A slow, low swell made of a few sine waves, so the surface is never perfectly flat.
    void Swell(float x, float z, float t, out float height, out float dX, out float dZ)
    {
        float s = swellSpeed * t;
        height = 0f; dX = 0f; dZ = 0f;
        for (int k = 0; k < 3; k++)
        {
            float angle = SwellKx[k] * x + SwellKz[k] * z + SwellW[k] * s;
            float amp = swellHeight * SwellAmp[k];
            float cos = Mathf.Cos(angle);
            height += amp * Mathf.Sin(angle);
            dX += amp * SwellKx[k] * cos;
            dZ += amp * SwellKz[k] * cos;
        }
    }

    // ---------- Disturbing the water ----------

    /// <summary>Raises (positive) or pushes down (negative) the water around a point.</summary>
    public void Disturb(Vector3 worldPosition, float radius, float amount)
    {
        if (current == null || radius <= 0f || amount == 0f) return;
        Vector3 c = transform.position;
        float fx = (worldPosition.x - c.x + size.x * 0.5f) / dx;
        float fz = (worldPosition.z - c.z + size.y * 0.5f) / dz;
        int rx = Mathf.CeilToInt(radius / dx);
        int rz = Mathf.CeilToInt(radius / dz);
        int x0 = Mathf.Max(1, Mathf.FloorToInt(fx) - rx), x1 = Mathf.Min(nx - 2, Mathf.CeilToInt(fx) + rx);
        int z0 = Mathf.Max(1, Mathf.FloorToInt(fz) - rz), z1 = Mathf.Min(nz - 2, Mathf.CeilToInt(fz) + rz);
        float r2 = radius * radius;

        for (int z = z0; z <= z1; z++)
        {
            float oz = (z - fz) * dz;
            for (int x = x0; x <= x1; x++)
            {
                float ox = (x - fx) * dx;
                float d2 = ox * ox + oz * oz;
                if (d2 >= r2) continue;
                float falloff = 1f - d2 / r2;
                current[z * nx + x] += amount * falloff * falloff;
            }
        }
    }

    /// <summary>Disturbs the water along a line (used for the hand's wake).</summary>
    public void DisturbSegment(Vector3 from, Vector3 to, float radius, float amount)
    {
        Vector3 delta = to - from;
        delta.y = 0f;
        float length = delta.magnitude;
        int samples = Mathf.Clamp(Mathf.CeilToInt(length / (radius * 0.5f)), 1, 40);
        float perSample = amount / samples;
        for (int k = 0; k < samples; k++)
        {
            float t = (k + 0.5f) / samples;
            Disturb(from + delta * t, radius, perSample);
        }
    }

    // ---------- Sampling (used by the petals) ----------

    /// <summary>Water height (world Y) at a world position, including the swell.</summary>
    public float SampleHeight(Vector3 worldPosition)
    {
        Swell(worldPosition.x, worldPosition.z, Time.time, out float swell, out _, out _);
        return transform.position.y + SampleRipple(worldPosition.x, worldPosition.z) + swell;
    }

    /// <summary>Slope of the water (dHeight/dX, dHeight/dZ) at a world position.</summary>
    public Vector2 SampleSlope(Vector3 worldPosition)
    {
        float x = worldPosition.x, z = worldPosition.z;
        float hx = (SampleRipple(x + dx, z) - SampleRipple(x - dx, z)) / (2f * dx);
        float hz = (SampleRipple(x, z + dz) - SampleRipple(x, z - dz)) / (2f * dz);
        Swell(x, z, Time.time, out _, out float sx, out float sz);
        return new Vector2(hx + sx, hz + sz);
    }

    /// <summary>Slope of the ripples only (no swell): used to push petals off wave crests.</summary>
    public Vector2 SampleRippleSlope(Vector3 worldPosition)
    {
        float x = worldPosition.x, z = worldPosition.z;
        float hx = (SampleRipple(x + dx, z) - SampleRipple(x - dx, z)) / (2f * dx);
        float hz = (SampleRipple(x, z + dz) - SampleRipple(x, z - dz)) / (2f * dz);
        return new Vector2(hx, hz);
    }

    // Bilinear lookup into the ripple simulation.
    float SampleRipple(float worldX, float worldZ)
    {
        if (current == null) return 0f;
        Vector3 c = transform.position;
        float fx = (worldX - c.x + size.x * 0.5f) / dx;
        float fz = (worldZ - c.z + size.y * 0.5f) / dz;
        if (fx < 0f || fz < 0f || fx > nx - 1.001f || fz > nz - 1.001f) return 0f;
        int x = (int)fx, z = (int)fz;
        float tx = fx - x, tz = fz - z;
        int i = z * nx + x;
        float a = Mathf.Lerp(current[i], current[i + 1], tx);
        float b = Mathf.Lerp(current[i + nx], current[i + nx + 1], tx);
        return Mathf.Lerp(a, b, tz);
    }

    void OnDrawGizmosSelected()
    {
        Gizmos.color = new Color(0.3f, 0.8f, 1f);
        Gizmos.DrawWireCube(transform.position, new Vector3(size.x, 0.01f, size.y));
    }
}
