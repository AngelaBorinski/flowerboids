using UnityEngine;
using UnityEngine.InputSystem;


/// A small on-screen panel showing what the hand is doing and how it is
/// changing the Boids (handy for the demo video). Press H to hide it.
/// Keys: R = scatter petals evenly again, H = hide/show this panel
/// 
public class PondHud : MonoBehaviour
{
    public HandGestureInput hand;
    public PetalBoids petals;
    public bool show = true;

    GUIStyle label, title;
    Texture2D barBack, barFill;

    void Update()
    {
        if (Keyboard.current != null && Keyboard.current.hKey.wasPressedThisFrame) show = !show; //hide panel is hkey pressed
    }

    void OnGUI()
    {
        if (!show) return;

        if (label == null)
        {
            label = new GUIStyle(GUI.skin.label) { fontSize = 13 };
            label.normal.textColor = new Color(1f, 1f, 1f, 0.92f);
            title = new GUIStyle(label) { fontSize = 15, fontStyle = FontStyle.Bold };
            barBack = MakeTexture(new Color(1f, 1f, 1f, 0.18f));
            barFill = MakeTexture(new Color(1f, 0.75f, 0.85f, 0.9f));
            //create new GUIStyle to display the title with a larger font size and bold style, and create textures for the bar background and fill
        }

        const float width = 300f, height = 190f;
        var box = new Rect(12f, UnityEngine.Screen.height - height - 12f, width, height);
        GUI.color = new Color(0f, 0f, 0f, 0.45f);
        GUI.DrawTexture(box, Texture2D.whiteTexture);
        GUI.color = Color.white;

        float x = box.x + 12f, y = box.y + 8f;
        GUI.Label(new Rect(x, y, width, 22f), "Petal Pond", title);
        y += 24f;

        string source = hand == null ? "no hand input"
            : !hand.IsActive ? "no hand in view"
            : hand.FromMediaPipe ? "MediaPipe hand" : "mouse (hold = fist, Shift = fast)";
        GUI.Label(new Rect(x, y, width, 20f), "Input: " + source, label);
        y += 22f;
        //displays information about hand positioning, openess, rate, and speed from MediaPipe

        float openness = hand != null && hand.IsActive ? hand.Openness : 1f;
        Bar(new Rect(x, y, width - 24f, 16f), openness, "Openness " + openness.ToString("0.00"));
        y += 22f;

        if (hand != null && hand.IsActive && hand.FromMediaPipe)
        {
            GUI.Label(new Rect(x, y, width, 20f), $"Raw ratio {hand.RawRatio:0.00}  (calibrate on MediaPipe object)", label);
            y += 20f;
        }

        float rate = hand != null && hand.IsActive ? hand.OpenRate : 0f;
        float speed = hand != null && hand.IsActive ? hand.Velocity.magnitude : 0f;
        GUI.Label(new Rect(x, y, width, 20f), $"Open/close speed {rate,6:0.0}/s    Hand speed {speed,4:0.0}", label);
        y += 20f;

        if (petals != null)
        {
            GUI.Label(new Rect(x, y, width, 20f), $"Gather pull {petals.GatherPull,5:0.0}   Scatter push {petals.ScatterPush,5:0.0}", label);
            y += 20f;
            GUI.Label(new Rect(x, y, width, 20f), $"Wake points {petals.WakePoints}", label);
            y += 20f;
        }
        GUI.Label(new Rect(x, y, width, 20f), "R: re-scatter petals    H: hide panel", label);
    }

    void Bar(Rect rect, float value, string text)
    {
        GUI.DrawTexture(rect, barBack);
        GUI.DrawTexture(new Rect(rect.x, rect.y, rect.width * Mathf.Clamp01(value), rect.height), barFill);
        GUI.Label(new Rect(rect.x + 6f, rect.y - 2f, rect.width, rect.height + 4f), text, label);
    }

    static Texture2D MakeTexture(Color color)
    {
        var texture = new Texture2D(1, 1);
        texture.SetPixel(0, 0, color);
        texture.Apply();
        return texture;
    }
}
