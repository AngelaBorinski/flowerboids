using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;

/// Cherry blossom petals floating on the pond, simulated as a Boids system.
///
/// Every petal follows Reynolds' three rules with its neighbours:
///   Separation (here a soft "spread pressure") - keeps petals evenly scattered
///   Alignment  - nearby petals drift the same way, like they share a current
///   Cohesion   - pulls petals into clumps (weak at rest, strong under a fist)
/// plus a slow noise current, the slope of the water (ripples push petals),
/// and soft pond walls.
///
/// The hand reshapes those rules in real time:
///   Waving     - the palm sweeps petals aside and leaves a wake of fading
///                repulsion points, so a petal-free trail opens behind the hand
///                and slowly refills as spread pressure takes over again.
///   Fist       - closing pulls petals toward the palm; the pull grows with the
///                square of the closing speed, so a slow close drifts them
///                together and a fast one snaps them in. While the fist is held,
///                separation drops and cohesion rises near the hand so they stay bunched.
///   Opening    - opening pushes petals outward, again scaled by speed squared:
///                a slow open lets the bunch relax, a fast flash bursts it.
///   No hand    - spread pressure plus a long-range "fill the gaps" drift (petals
///                move from crowded areas toward empty ones) gradually restore
///                the evenly scattered rest state.
///
/// Petals ride the water: each frame they take the water height and slope under
/// them, tilt with the surface, rock gently and spin slowly as they drift.
/// 

public class PetalBoids : MonoBehaviour
{
    [Header("References")]
    public WaterSurface water;
    public HandGestureInput hand;
    [Tooltip("Petal materials. Petals are split evenly between them for color variety.")]
    public Material[] petalMaterials;

    [Header("Petals")]
    [Range(200, 6000)] public int petalCount = 2600;
    [Tooltip("Petal length in world units.")]
    public float petalSize = 1f;
    [Range(0f, 0.6f)] public float sizeVariation = 0.5f;
    [Tooltip("Area the petals live in (X by Z), centered on the water.")]
    public Vector2 area = new Vector2(21f, 13f);
    public bool castShadows = true;

    [Header("Boids: rest state (evenly scattered)")]
    [Tooltip("Petals closer than this push each other apart. About 1.5x the average spacing.")]
    public float spreadRadius = 0.5f;
    public float spreadStrength = 2.4f;
    [Tooltip("Radius for alignment and cohesion.")]
    public float neighborRadius = 0.9f;
    [Range(0f, 3f)] public float alignmentWeight = 0.35f;
    [Range(0f, 3f)] public float cohesionWeight = 0.05f;

    [Header("Boids: filling gaps (long-range spread)")]
    [Tooltip("Petals drift from crowded areas toward empty ones, so trails and holes refill and the pond returns to an even scatter.")]
    public float fillStrength = 1.4f;
    [Tooltip("Size of the density cells used to find crowded and empty areas.")]
    public float fillCellSize = 0.7f;

    [Header("Motion")]
    [Tooltip("Water drag: how quickly petals lose speed (per second).")]
    public float drag = 1.3f;
    public float maxSpeed = 1.1f;
    [Tooltip("Speed limit while the hand is actively pushing petals.")]
    public float pushedMaxSpeed = 7f;
    [Tooltip("How strongly ripples push petals down their slope.")]
    public float rippleSlopeForce = 30f;
    [Header("Slow current (noise flow field)")]
    public float currentStrength = 0.14f;
    public float currentScale = 0.12f;
    public float currentChange = 0.04f;
    [Header("Pond edges")]
    public float wallMargin = 0.8f;
    public float wallStrength = 3f;

    [Header("Hand: waving (wake trail)")]
    [Tooltip("Hand speed (units/sec) where the wake starts.")]
    public float wakeStartSpeed = 1.5f;
    [Tooltip("Hand speed where the wake reaches full strength.")]
    public float wakeFullSpeed = 9f;
    public float wakeRadius = 0.95f;
    public float wakeStrength = 7f;
    [Tooltip("Seconds the trail is held open before petals drift back in.")]
    public float wakeLifetime = 2.6f;
    [Tooltip("Petals right under the moving palm get swept along this much.")]
    public float sweepRadius = 1.0f;
    public float sweepStrength = 2.2f;

    [Header("Hand: closing into a fist (gather)")]
    public float gatherRadius = 2.8f;
    [Tooltip("Pull strength = Gather Gain x (closing speed ^ Speed Exponent).")]
    public float gatherGain = 0.8f;
    [Tooltip("How quickly the gather pull fades (per second).")]
    public float gatherDecay = 2.2f;
    [Tooltip("Gentle pull toward a held fist so the bunch stays together.")]
    public float holdStrength = 0.45f;
    [Range(0f, 1f), Tooltip("Spread pressure under a held fist (fraction of normal).")]
    public float holdSpreadFactor = 0.2f;
    [Tooltip("Extra cohesion under a held fist.")]
    public float holdCohesionBoost = 4f;

    [Header("Hand: opening (scatter)")]
    public float scatterRadius = 3.4f;
    [Tooltip("Push strength = Scatter Gain x (opening speed ^ Speed Exponent).")]
    public float scatterGain = 0.85f;
    [Tooltip("How quickly the scatter push fades (per second).")]
    public float scatterDecay = 4f;

    [Header("Hand: speed response")]
    [Tooltip("2 = a hand moving twice as fast has twice the total effect (a slow motion is gentle, a fast one snaps). 1 = same total effect at any speed.")]
    [Range(1f, 3f)] public float speedExponent = 2f;

    [Header("Floating look")]
    [Tooltip("Height of the petal's center above the water surface.")]
    public float floatOffset = 0.003f;
    [Range(0f, 1f), Tooltip("How much petals tilt to follow the waves.")]
    public float tiltFollow = 0.85f;
    [Tooltip("Degrees petals rock on calm water.")]
    public float rockAngle = 4f;
    [Tooltip("Extra rocking on disturbed water.")]
    public float rockFromWaves = 10f;
    [Tooltip("Base spin in degrees per second (random per petal).")]
    public float spinSpeed = 18f;

    [Header("Live values (read-only)")]
    [SerializeField] float gatherPull;
    [SerializeField] float scatterPush;
    [SerializeField] int wakePointsActive;

    public float GatherPull => gatherPull;
    public float ScatterPush => scatterPush;
    public int WakePoints => wakePointsActive;

    // Petal state.
    Vector2[] position, velocity, nextVelocity;
    float[] yaw, spin, phase, scale, layer;
    Vector3 center;

    // Spatial grid for neighbour lookups.
    int gridX, gridZ;
    float cellSize;
    int[] cellOf, cellCount, cellStart, sorted;

    // Coarse density map for gap filling.
    int densityX, densityZ;
    float[] density, densityTemp, densityGradX, densityGradZ;

    // Hand effects.
    Vector2 gatherCenter, scatterCenter;
    const int MaxWake = 160;
    readonly Vector2[] wakePosition = new Vector2[MaxWake];
    readonly float[] wakeTime = new float[MaxWake];
    readonly float[] wakePower = new float[MaxWake];
    int wakeHead;
    // Active wake points gathered each frame (so petals only check live ones).
    readonly Vector2[] liveWakePosition = new Vector2[MaxWake];
    readonly float[] liveWakeStrength = new float[MaxWake];
    readonly float[] liveWakeAge = new float[MaxWake];
    Vector2 wakeMin, wakeMax;
    Vector2 lastWakeDrop;
    bool wakeDropping;

    // Rendering.
    Mesh petalMesh;
    Matrix4x4[][] matrices;
    int[] groupCount;
    RenderParams[] renderParams;
    const int BatchSize = 1023;

    void Start()
    {
        if (water == null) water = WaterSurface.Instance;
        center = water != null ? water.transform.position : transform.position;

        position = new Vector2[petalCount];
        velocity = new Vector2[petalCount];
        nextVelocity = new Vector2[petalCount];
        yaw = new float[petalCount];
        spin = new float[petalCount];
        phase = new float[petalCount];
        scale = new float[petalCount];
        layer = new float[petalCount];

        for (int i = 0; i < petalCount; i++)
        {
            yaw[i] = Random.Range(0f, 360f);
            spin[i] = Random.Range(0.3f, 1f) * (Random.value < 0.5f ? -1f : 1f);
            phase[i] = Random.Range(0f, 100f);
            scale[i] = petalSize * (1f + Random.Range(-sizeVariation, sizeVariation));
            layer[i] = (i % 7) * 0.0012f; // tiny height offsets so overlapping petals don't flicker
        }
        ScatterEvenly();

        BuildGrid();
        SetUpRendering();
    }

    void OnDestroy()
    {
        if (petalMesh != null) Destroy(petalMesh);
    }

    /// <summary>Places petals on a jittered grid: the calm, evenly scattered state.</summary>
    public void ScatterEvenly()
    {
        float aspect = area.x / area.y;
        int columns = Mathf.CeilToInt(Mathf.Sqrt(petalCount * aspect));
        int rows = Mathf.CeilToInt(petalCount / (float)columns);
        float sx = area.x / columns, sz = area.y / rows;
        for (int i = 0; i < petalCount; i++)
        {
            int c = i % columns, r = i / columns;
            position[i] = new Vector2(
                center.x - area.x * 0.5f + (c + 0.5f + Random.Range(-0.4f, 0.4f)) * sx,
                center.z - area.y * 0.5f + (r + 0.5f + Random.Range(-0.4f, 0.4f)) * sz);
            velocity[i] = Random.insideUnitCircle * 0.1f;
        }
    }

    void BuildGrid()
    {
        cellSize = Mathf.Max(neighborRadius, spreadRadius, 0.1f);
        gridX = Mathf.Max(1, Mathf.CeilToInt(area.x / cellSize));
        gridZ = Mathf.Max(1, Mathf.CeilToInt(area.y / cellSize));
        fillCellSize = Mathf.Max(0.2f, fillCellSize);
        densityX = Mathf.Max(2, Mathf.CeilToInt(area.x / fillCellSize));
        densityZ = Mathf.Max(2, Mathf.CeilToInt(area.y / fillCellSize));
        density = new float[densityX * densityZ];
        densityTemp = new float[densityX * densityZ];
        densityGradX = new float[densityX * densityZ];
        densityGradZ = new float[densityX * densityZ];

        cellOf = new int[petalCount];
        cellCount = new int[gridX * gridZ];
        cellStart = new int[gridX * gridZ];
        sorted = new int[petalCount];
    }

    void SetUpRendering()
    {
        petalMesh = PetalMeshBuilder.Create();

        if (petalMaterials == null || petalMaterials.Length == 0 || petalMaterials[0] == null)
        {
            Debug.LogWarning("Petal Pond: no petal materials assigned, creating defaults.");
            var texture = PondMaterials.CreatePetalTexture();
            petalMaterials = new[]
            {
                PondMaterials.CreateLit(new Color(1f, 0.93f, 0.95f), texture, 0.35f, true),
                PondMaterials.CreateLit(new Color(1f, 0.84f, 0.89f), texture, 0.35f, true),
                PondMaterials.CreateLit(new Color(0.98f, 0.76f, 0.84f), texture, 0.35f, true),
            };
        }

        int groups = petalMaterials.Length;
        matrices = new Matrix4x4[groups][];
        groupCount = new int[groups];
        renderParams = new RenderParams[groups];
        int perGroup = Mathf.CeilToInt(petalCount / (float)groups);
        var bounds = new Bounds(center, new Vector3(area.x + 2f, 4f, area.y + 2f));

        for (int g = 0; g < groups; g++)
        {
            matrices[g] = new Matrix4x4[perGroup];
            var material = petalMaterials[g];
            if (material != null) material.enableInstancing = true;
            renderParams[g] = new RenderParams(material)
            {
                worldBounds = bounds,
                shadowCastingMode = castShadows ? ShadowCastingMode.On : ShadowCastingMode.Off,
                receiveShadows = true,
                layer = gameObject.layer,
            };
        }
    }

    void Update()
    {
        float dt = Mathf.Min(Time.deltaTime, 1f / 30f);
        if (dt <= 0f) return;

        if (Keyboard.current != null && Keyboard.current.rKey.wasPressedThisFrame) ScatterEvenly();

        UpdateHandEffects(dt);
        GatherLiveWake();
        FillGrid();
        BuildDensity();
        Simulate(dt);
        Draw();
    }

    // ---------- Hand ----------

    bool handActive;
    Vector2 handPos, handVel;
    float closedness, handSpeed;

    void UpdateHandEffects(float dt)
    {
        // Pull and push fade over time; new gestures refresh them.
        gatherPull = Mathf.Max(0f, gatherPull - gatherPull * gatherDecay * dt - 0.02f * dt);
        scatterPush = Mathf.Max(0f, scatterPush - scatterPush * scatterDecay * dt - 0.02f * dt);

        float now = Time.time;
        wakePointsActive = 0;
        for (int k = 0; k < MaxWake; k++)
        {
            if (wakeTime[k] <= 0f) continue;
            if (now - wakeTime[k] > wakeLifetime) wakeTime[k] = 0f;
            else wakePointsActive++;
        }

        handActive = hand != null && hand.IsActive;
        if (!handActive)
        {
            wakeDropping = false;
            closedness = 0f;
            return;
        }

        handPos = new Vector2(hand.Position.x, hand.Position.z);
        handVel = new Vector2(hand.Velocity.x, hand.Velocity.z);
        handSpeed = handVel.magnitude;
        closedness = 1f - hand.Openness;

        // Closing: pull strength proportional to how fast the hand closes.
        float closing = Mathf.Max(0f, -hand.OpenRate);
        if (closing > 0.1f)
        {
            float pull = gatherGain * Mathf.Pow(closing, speedExponent);
            if (pull > gatherPull) gatherPull = pull;
            gatherCenter = handPos;
        }
        else if (gatherPull > 0f)
        {
            gatherCenter = Vector2.Lerp(gatherCenter, handPos, 1f - Mathf.Exp(-6f * dt));
        }

        // Opening: push strength proportional to how fast the hand opens.
        float opening = Mathf.Max(0f, hand.OpenRate);
        if (opening > 0.1f)
        {
            float push = scatterGain * Mathf.Pow(opening, speedExponent);
            if (push > scatterPush) { scatterPush = push; scatterCenter = handPos; }
        }

        // Waving: drop evenly spaced wake points along the path, stronger for faster hands.
        float wake = Mathf.InverseLerp(wakeStartSpeed, wakeFullSpeed, handSpeed);
        if (wake > 0f)
        {
            if (!wakeDropping) { lastWakeDrop = handPos; wakeDropping = true; }
            float spacing = wakeRadius * 0.3f;
            Vector2 toHand = handPos - lastWakeDrop;
            float distance = toHand.magnitude;
            int guard = 0;
            while (distance >= spacing && guard++ < 40)
            {
                lastWakeDrop += toHand / distance * spacing;
                wakePosition[wakeHead] = lastWakeDrop;
                wakeTime[wakeHead] = now;
                wakePower[wakeHead] = Mathf.Lerp(0.4f, 1f, wake);
                wakeHead = (wakeHead + 1) % MaxWake;
                toHand = handPos - lastWakeDrop;
                distance = toHand.magnitude;
            }
        }
        else
        {
            wakeDropping = false;
        }
    }

    // Collects live wake points and their bounding box once per frame.
    void GatherLiveWake()
    {
        float now = Time.time;
        int count = 0;
        wakeMin = new Vector2(float.MaxValue, float.MaxValue);
        wakeMax = new Vector2(float.MinValue, float.MinValue);
        for (int k = 0; k < MaxWake; k++)
        {
            if (wakeTime[k] <= 0f) continue;
            float age = (now - wakeTime[k]) / wakeLifetime;
            if (age >= 1f) continue;
            Vector2 w = wakePosition[k];
            liveWakePosition[count] = w;
            liveWakeAge[count] = age;
            liveWakeStrength[count] = wakeStrength * wakePower[k] * (1f - age) * (1f - age);
            count++;
            if (w.x < wakeMin.x) wakeMin.x = w.x;
            if (w.y < wakeMin.y) wakeMin.y = w.y;
            if (w.x > wakeMax.x) wakeMax.x = w.x;
            if (w.y > wakeMax.y) wakeMax.y = w.y;
        }
        wakePointsActive = count;
        wakeMin -= new Vector2(wakeRadius, wakeRadius);
        wakeMax += new Vector2(wakeRadius, wakeRadius);
    }

    // ---------- Neighbour grid ----------

    int CellIndex(Vector2 p)
    {
        int cx = Mathf.Clamp((int)((p.x - (center.x - area.x * 0.5f)) / cellSize), 0, gridX - 1);
        int cz = Mathf.Clamp((int)((p.y - (center.z - area.y * 0.5f)) / cellSize), 0, gridZ - 1);
        return cz * gridX + cx;
    }

    void FillGrid()
    {
        System.Array.Clear(cellCount, 0, cellCount.Length);
        for (int i = 0; i < petalCount; i++)
        {
            int c = CellIndex(position[i]);
            cellOf[i] = c;
            cellCount[c]++;
        }
        int running = 0;
        for (int c = 0; c < cellCount.Length; c++)
        {
            cellStart[c] = running;
            running += cellCount[c];
            cellCount[c] = 0;
        }
        for (int i = 0; i < petalCount; i++)
        {
            int c = cellOf[i];
            sorted[cellStart[c] + cellCount[c]] = i;
            cellCount[c]++;
        }
    }

    // ---------- Density map (gap filling) ----------

    void BuildDensity()
    {
        System.Array.Clear(density, 0, density.Length);
        float x0 = center.x - area.x * 0.5f, z0 = center.z - area.y * 0.5f;
        float cellW = area.x / densityX, cellH = area.y / densityZ;
        for (int i = 0; i < petalCount; i++)
        {
            int cx = Mathf.Clamp((int)((position[i].x - x0) / cellW), 0, densityX - 1);
            int cz = Mathf.Clamp((int)((position[i].y - z0) / cellH), 0, densityZ - 1);
            density[cz * densityX + cx] += 1f;
        }

        // Normalize so 1 = the average density, then blur twice to smooth it out.
        float average = petalCount / (float)(densityX * densityZ);
        for (int k = 0; k < density.Length; k++) density[k] /= average;
        for (int pass = 0; pass < 2; pass++) { Blur(density, densityTemp, true); Blur(densityTemp, density, false); }

        // Gradient (points toward more crowded areas).
        for (int z = 0; z < densityZ; z++)
        {
            int zm = Mathf.Max(z - 1, 0), zp = Mathf.Min(z + 1, densityZ - 1);
            for (int x = 0; x < densityX; x++)
            {
                int xm = Mathf.Max(x - 1, 0), xp = Mathf.Min(x + 1, densityX - 1);
                int k = z * densityX + x;
                densityGradX[k] = (density[z * densityX + xp] - density[z * densityX + xm]) / ((xp - xm) * cellW);
                densityGradZ[k] = (density[zp * densityX + x] - density[zm * densityX + x]) / ((zp - zm) * cellH);
            }
        }
    }

    // 3-tap box blur along X or Z, clamping at the edges.
    void Blur(float[] source, float[] target, bool alongX)
    {
        for (int z = 0; z < densityZ; z++)
        {
            for (int x = 0; x < densityX; x++)
            {
                float sum;
                if (alongX)
                    sum = source[z * densityX + Mathf.Max(x - 1, 0)] + source[z * densityX + x] + source[z * densityX + Mathf.Min(x + 1, densityX - 1)];
                else
                    sum = source[Mathf.Max(z - 1, 0) * densityX + x] + source[z * densityX + x] + source[Mathf.Min(z + 1, densityZ - 1) * densityX + x];
                target[z * densityX + x] = sum / 3f;
            }
        }
    }

    Vector2 SampleDensityGradient(Vector2 p)
    {
        float cellW = area.x / densityX, cellH = area.y / densityZ;
        float fx = (p.x - (center.x - area.x * 0.5f)) / cellW - 0.5f;
        float fz = (p.y - (center.z - area.y * 0.5f)) / cellH - 0.5f;
        fx = Mathf.Clamp(fx, 0f, densityX - 1.001f);
        fz = Mathf.Clamp(fz, 0f, densityZ - 1.001f);
        int x = (int)fx, z = (int)fz;
        float tx = fx - x, tz = fz - z;
        int x1 = Mathf.Min(x + 1, densityX - 1), z1 = Mathf.Min(z + 1, densityZ - 1);
        int a = z * densityX + x, b = z * densityX + x1, c = z1 * densityX + x, d = z1 * densityX + x1;
        float gx = Mathf.Lerp(Mathf.Lerp(densityGradX[a], densityGradX[b], tx), Mathf.Lerp(densityGradX[c], densityGradX[d], tx), tz);
        float gz = Mathf.Lerp(Mathf.Lerp(densityGradZ[a], densityGradZ[b], tx), Mathf.Lerp(densityGradZ[c], densityGradZ[d], tx), tz);
        return new Vector2(gx, gz);
    }

    // ---------- Simulation ----------

    void Simulate(float dt)
    {
        float now = Time.time;
        float spreadR2 = spreadRadius * spreadRadius;
        float neighborR2 = neighborRadius * neighborRadius;
        float wakeR2 = wakeRadius * wakeRadius;
        float halfX = area.x * 0.5f, halfZ = area.y * 0.5f;
        float flowT = now * currentChange;
        float dragFactor = Mathf.Exp(-drag * dt);

        for (int i = 0; i < petalCount; i++)
        {
            Vector2 p = position[i];
            Vector2 v = velocity[i];

            // Hand influence on this petal: 1 under the palm, fading to 0 at Gather Radius.
            float handInfluence = 0f;
            Vector2 toPalm = Vector2.zero;
            float palmDistance = 0f;
            if (handActive)
            {
                toPalm = handPos - p;
                palmDistance = toPalm.magnitude;
                handInfluence = Mathf.Clamp01(1f - palmDistance / gatherRadius);
            }

            // A held fist lowers separation and raises cohesion near the hand.
            float hold = closedness * handInfluence;
            float spreadK = spreadStrength * Mathf.Lerp(1f, holdSpreadFactor, hold);
            float cohesionK = cohesionWeight * (1f + holdCohesionBoost * hold);

            // --- The three Boids rules, using the neighbour grid ---
            Vector2 separation = Vector2.zero;
            Vector2 sumVelocity = Vector2.zero;
            Vector2 sumPosition = Vector2.zero;
            int neighbors = 0;

            int cell = cellOf[i];
            int cx = cell % gridX, cz = cell / gridX;
            for (int oz = -1; oz <= 1; oz++)
            {
                int z = cz + oz;
                if (z < 0 || z >= gridZ) continue;
                for (int ox = -1; ox <= 1; ox++)
                {
                    int x = cx + ox;
                    if (x < 0 || x >= gridX) continue;
                    int c = z * gridX + x;
                    int end = cellStart[c] + cellCount[c];
                    for (int s = cellStart[c]; s < end; s++)
                    {
                        int j = sorted[s];
                        if (j == i) continue;
                        Vector2 d = position[j] - p;
                        float d2 = d.x * d.x + d.y * d.y;
                        if (d2 > neighborR2) continue;

                        sumVelocity += velocity[j];
                        sumPosition += position[j];
                        neighbors++;

                        if (d2 < spreadR2 && d2 > 1e-8f)
                        {
                            float dist = Mathf.Sqrt(d2);
                            float w = 1f - dist / spreadRadius;
                            separation -= d / dist * (w * w);
                        }
                    }
                }
            }

            Vector2 accel = separation * spreadK;

            // Gap filling: drift down the density slope (off while a fist holds the bunch).
            accel -= SampleDensityGradient(p) * (fillStrength * (1f - hold));
            if (neighbors > 0)
            {
                Vector2 averageVelocity = sumVelocity / neighbors;
                Vector2 averagePosition = sumPosition / neighbors;
                accel += (averageVelocity - v) * alignmentWeight;   // alignment
                accel += (averagePosition - p) * cohesionK;          // cohesion
            }

            // --- The water ---
            var world = new Vector3(p.x, center.y, p.y);
            if (water != null)
            {
                Vector2 slope = water.SampleRippleSlope(world);
                accel -= slope * rippleSlopeForce;   // slide off wave crests
            }
            float n = Mathf.PerlinNoise(p.x * currentScale + flowT, p.y * currentScale - flowT * 0.7f);
            float angle = n * Mathf.PI * 4f;
            accel += new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * currentStrength;

            // --- Pond edges ---
            float ex = p.x - center.x, ez = p.y - center.z;
            if (ex > halfX - wallMargin) accel.x -= (ex - (halfX - wallMargin)) * wallStrength;
            else if (ex < -halfX + wallMargin) accel.x -= (ex + (halfX - wallMargin)) * wallStrength;
            if (ez > halfZ - wallMargin) accel.y -= (ez - (halfZ - wallMargin)) * wallStrength;
            else if (ez < -halfZ + wallMargin) accel.y -= (ez + (halfZ - wallMargin)) * wallStrength;

            // --- The hand ---
            bool pushed = false;
            if (handActive)
            {
                // Held fist: gentle pull toward the palm keeps the bunch together.
                if (hold > 0.01f && palmDistance > 1e-4f)
                    accel += toPalm / palmDistance * (holdStrength * hold * Mathf.Min(palmDistance, 1f));

                // Moving palm sweeps nearby petals along and out to the sides.
                if (handSpeed > wakeStartSpeed && palmDistance < sweepRadius)
                {
                    float f = 1f - palmDistance / sweepRadius;
                    Vector2 outward = palmDistance > 1e-4f ? -toPalm / palmDistance : Vector2.zero;
                    accel += (handVel * 0.6f + outward * handSpeed) * (sweepStrength * f * f);
                    pushed = true;
                }
            }

            // Gather pull (after a fist closes), strongest mid-range, gentle at the center.
            if (gatherPull > 0.01f)
            {
                Vector2 toGather = gatherCenter - p;
                float d = toGather.magnitude;
                if (d < gatherRadius && d > 1e-4f)
                {
                    float f = (1f - d / gatherRadius) * Mathf.Clamp01(d / 0.6f);
                    accel += toGather / d * (gatherPull * f);
                    pushed = true;
                }
            }

            // Scatter push (after the hand opens).
            if (scatterPush > 0.01f)
            {
                Vector2 away = p - scatterCenter;
                float d = away.magnitude;
                if (d < scatterRadius)
                {
                    Vector2 direction = d > 1e-4f ? away / d : Random.insideUnitCircle.normalized;
                    accel += direction * (scatterPush * (1f - d / scatterRadius));
                    pushed = true;
                }
            }

            // Wake: recent points along the hand's path hold a trail open, fading with age.
            if (wakePointsActive > 0 && p.x > wakeMin.x && p.x < wakeMax.x && p.y > wakeMin.y && p.y < wakeMax.y)
            {
                for (int k = 0; k < wakePointsActive; k++)
                {
                    Vector2 away = p - liveWakePosition[k];
                    float d2 = away.x * away.x + away.y * away.y;
                    if (d2 > wakeR2) continue;
                    float d = Mathf.Sqrt(d2);
                    Vector2 direction = d > 1e-4f ? away / d : Random.insideUnitCircle.normalized;
                    accel += direction * (liveWakeStrength[k] * (1f - d / wakeRadius));
                    if (liveWakeAge[k] < 0.3f) pushed = true;
                }
            }

            // --- Integrate ---
            v += accel * dt;
            v *= dragFactor;

            float speed = v.magnitude;
            float limit = pushed ? pushedMaxSpeed : maxSpeed;
            if (speed > limit)
            {
                // A pushed petal is capped; a coasting one eases back to normal speed.
                float target = pushed ? limit : Mathf.Lerp(speed, limit, 1f - Mathf.Exp(-2.5f * dt));
                v *= target / speed;
            }
            nextVelocity[i] = v;
        }

        for (int i = 0; i < petalCount; i++)
        {
            velocity[i] = nextVelocity[i];
            Vector2 p = position[i] + velocity[i] * dt;
            // Hard stop at the pond's edge.
            p.x = Mathf.Clamp(p.x, center.x - halfX, center.x + halfX);
            p.y = Mathf.Clamp(p.y, center.z - halfZ, center.z + halfZ);
            position[i] = p;

            // Petals spin slowly, faster while they're moving.
            float speed = velocity[i].magnitude;
            yaw[i] += spin[i] * spinSpeed * (0.4f + speed * 1.5f) * dt;
        }
    }

    // ---------- Drawing ----------

    void Draw()
    {
        int groups = matrices.Length;
        for (int g = 0; g < groups; g++) groupCount[g] = 0;

        float time = Time.time;
        for (int i = 0; i < petalCount; i++)
        {
            Vector2 p = position[i];
            var world = new Vector3(p.x, center.y, p.y);

            float height = center.y;
            Vector2 slope = Vector2.zero;
            if (water != null)
            {
                height = water.SampleHeight(world);
                slope = water.SampleSlope(world);
            }

            // Tilt with the water surface.
            Vector3 surfaceNormal = new Vector3(-slope.x, 1f, -slope.y).normalized;
            Vector3 up = Vector3.Slerp(Vector3.up, surfaceNormal, tiltFollow);

            // Gentle rocking, stronger on disturbed water.
            float agitation = Mathf.Clamp01(slope.magnitude * 8f);
            float rock = rockAngle + rockFromWaves * agitation;
            float t = time * 1.7f + phase[i];
            var wobble = Quaternion.Euler(Mathf.Sin(t) * rock, 0f, Mathf.Sin(t * 1.31f + 1.7f) * rock);

            Quaternion rotation = Quaternion.FromToRotation(Vector3.up, up)
                                * Quaternion.AngleAxis(yaw[i], Vector3.up)
                                * wobble;

            var petalPosition = new Vector3(p.x, height + floatOffset + layer[i], p.y);
            int group = i % groups;
            matrices[group][groupCount[group]++] = Matrix4x4.TRS(petalPosition, rotation, Vector3.one * scale[i]);
        }

        for (int g = 0; g < groups; g++)
        {
            if (renderParams[g].material == null) continue;
            int count = groupCount[g];
            for (int start = 0; start < count; start += BatchSize)
            {
                int batch = Mathf.Min(BatchSize, count - start);
                Graphics.RenderMeshInstanced(renderParams[g], petalMesh, 0, matrices[g], batch, start);
            }
        }
    }

    void OnDrawGizmosSelected()
    {
        Gizmos.color = new Color(1f, 0.6f, 0.8f);
        Vector3 c = water != null ? water.transform.position : transform.position;
        Gizmos.DrawWireCube(c, new Vector3(area.x, 0.01f, area.y));
    }
}
