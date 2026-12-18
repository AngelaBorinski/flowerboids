using UnityEngine;

/// A soft ring on the water that shows where the hand is and how open it is:
/// wide when the hand is open, tight when it closes into a fist.

[RequireComponent(typeof(LineRenderer))]
public class HandRing : MonoBehaviour
{
    public HandGestureInput hand;
    public WaterSurface water;
    public float openRadius = 0.75f;
    public float fistRadius = 0.25f;
    public float lineWidth = 0.035f;
    public Color color = new Color(1f, 0.95f, 0.97f, 0.55f);
    [Range(16, 128)] public int segments = 64;

    LineRenderer line;
    float visibility;

    void Awake()
    {
        line = GetComponent<LineRenderer>();
        line.useWorldSpace = true;
        line.loop = true;
        line.positionCount = segments;
        line.widthMultiplier = lineWidth;
        line.numCapVertices = 0;
        line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        line.receiveShadows = false;
        if (line.sharedMaterial == null) line.sharedMaterial = PondMaterials.CreateUnlitTransparent(Color.white);
    }

    void LateUpdate()
    {
        bool active = hand != null && hand.IsActive;
        visibility = Mathf.MoveTowards(visibility, active ? 1f : 0f, Time.deltaTime * 4f);
        line.enabled = visibility > 0.001f;
        if (!line.enabled) return;

        Vector3 center = hand.Position;
        float radius = Mathf.Lerp(fistRadius, openRadius, hand.Openness);
        if (line.positionCount != segments) line.positionCount = segments;

        for (int i = 0; i < segments; i++)
        {
            float angle = i / (float)segments * Mathf.PI * 2f;
            var p = new Vector3(center.x + Mathf.Cos(angle) * radius, 0f, center.z + Mathf.Sin(angle) * radius);
            p.y = (water != null ? water.SampleHeight(p) : center.y) + 0.03f;
            line.SetPosition(i, p);
        }

        Color c = color;
        c.a *= visibility;
        line.startColor = c;
        line.endColor = c;
    }
}
