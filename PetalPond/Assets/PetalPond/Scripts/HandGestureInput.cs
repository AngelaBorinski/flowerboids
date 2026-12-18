using Mediapipe;
using Mediapipe.Unity;
using Mediapipe.Unity.Sample.Holistic;
using UnityEngine;
using UnityEngine.InputSystem;


/// Turns MediaPipe hand landmarks into four continuous values:
///   Position  - where the palm points on the water (world space)
///   Velocity  - how fast and which way the palm moves across the water
///   Openness  - 0 = fist, 1 = fully open hand
///   OpenRate  - how fast openness changes per second
///               (positive = opening, negative = closing into a fist)
///
/// It listens to the HolisticTrackingGraph that MediaPipeInput feeds with the
/// webcam (the same setup as the IMDM 327 gesture samples).
///
/// With no hand in view and Mouse Fallback on, the mouse stands in for the hand:
/// hold the left button to close the fist, release to open it.
/// Hold Shift while pressing/releasing for a fast close/open.


[DefaultExecutionOrder(-100)]
public class HandGestureInput : MonoBehaviour
{
    [Header("MediaPipe")]
    public HolisticTrackingGraph graphRunner;
    [Tooltip("Match 'Mirror X' on MediaPipeInput so moving your hand right moves the cursor right.")]
    public bool mirrorX = true;
    [Tooltip("Webcam width / height (MediaPipeInput uses 640 x 480).")]
    public float cameraAspect = 640f / 480f;
    [Tooltip("Seconds without a new hand frame before the hand counts as lost.")]
    public float lostTimeout = 0.3f;

    [Header("Projection onto the water")]
    public Camera viewCamera;
    [Tooltip("World height of the water surface.")]
    public float waterHeight = 0f;

    [Header("Openness calibration (watch Raw Ratio in Play mode)")]
    [Tooltip("Raw Ratio when you make a fist. Raise it if a fist doesn't reach 0.")]
    public float closedRatio = 1.05f;
    [Tooltip("Raw Ratio with your hand spread open. Lower it if an open hand doesn't reach 1.")]
    public float openRatio = 1.85f;

    [Header("Smoothing (higher = steadier but laggier)")]
    [UnityEngine.Range(0f, 0.95f)] public float positionSmoothing = 0.55f;
    [UnityEngine.Range(0f, 0.95f)] public float opennessSmoothing = 0.45f;

    [Header("Mouse fallback (for testing without a webcam)")]
    public bool mouseFallback = true;
    [Tooltip("Openness change per second when pressing/releasing the mouse button.")]
    public float mouseSlowRate = 2.5f;
    [Tooltip("Openness change per second when holding Shift (a fast fist / fast flash).")]
    public float mouseFastRate = 12f;

    [Header("Live values (read-only)")]
    [SerializeField] bool isActive;
    [SerializeField] bool fromMediaPipe;
    [SerializeField] Vector3 position;
    [SerializeField] Vector3 velocity;
    [SerializeField, UnityEngine.Range(0f, 1f)] float openness = 1f;
    [SerializeField] float openRate;
    [SerializeField] float rawRatio;

    public bool IsActive => isActive;
    public bool FromMediaPipe => fromMediaPipe;
    public Vector3 Position => position;
    public Vector3 Velocity => velocity;
    public float Openness => openness;
    public float OpenRate => openRate;
    public float RawRatio => rawRatio;

    // Data handed over from MediaPipe's worker thread.
    readonly object dataLock = new object();
    Vector2 leftPalm, rightPalm;
    float leftRatio, rightRatio;
    double lastLeftTime = -1, lastRightTime = -1;
    double now;
    bool subscribed;

    Vector3 previousPosition;
    float previousOpenness = 1f;
    bool hadHandLastFrame;
    float mouseOpenness = 1f;

    void OnEnable()
    {
        if (graphRunner == null) graphRunner = FindFirstObjectByType<HolisticTrackingGraph>();
        if (viewCamera == null) viewCamera = Camera.main;
    }

    void OnDisable()
    {
        if (subscribed && graphRunner != null)
        {
            try
            {
                graphRunner.OnLeftHandLandmarksOutput -= HandleLeft;
                graphRunner.OnRightHandLandmarksOutput -= HandleRight;
            }
            catch (System.NullReferenceException) { }
        }
        subscribed = false;
    }

    void TrySubscribe()
    {
        if (subscribed || graphRunner == null) return;
        try
        {
            graphRunner.OnLeftHandLandmarksOutput += HandleLeft;
            graphRunner.OnRightHandLandmarksOutput += HandleRight;
            subscribed = true;
        }
        catch (System.NullReferenceException)
        {
            // The graph isn't running yet; try again next frame.
        }
    }

    void HandleLeft(object sender, OutputStream<NormalizedLandmarkList>.OutputEventArgs e) => Handle(e, true);
    void HandleRight(object sender, OutputStream<NormalizedLandmarkList>.OutputEventArgs e) => Handle(e, false);

    // Runs on MediaPipe's thread: only copy numbers here, no Unity API calls.
    void Handle(OutputStream<NormalizedLandmarkList>.OutputEventArgs e, bool left)
    {
        var list = e.packet == null ? null : e.packet.Get(NormalizedLandmarkList.Parser);
        if (list == null || list.Landmark.Count < 21) return;
        var lm = list.Landmark;

        // Palm center = average of the wrist (0) and the four knuckles (5, 9, 13, 17).
        Vector2 palm = (Raw(lm[0]) + Raw(lm[5]) + Raw(lm[9]) + Raw(lm[13]) + Raw(lm[17])) / 5f;

        // Openness ratio = average wrist-to-fingertip distance / palm length.
        // Dividing by the palm length keeps it the same near or far from the camera.
        Vector2 wrist = Scaled(lm[0]);
        float palmLength = Vector2.Distance(wrist, Scaled(lm[9]));
        if (palmLength < 1e-4f) return;
        float tips = Vector2.Distance(wrist, Scaled(lm[8]))
                   + Vector2.Distance(wrist, Scaled(lm[12]))
                   + Vector2.Distance(wrist, Scaled(lm[16]))
                   + Vector2.Distance(wrist, Scaled(lm[20]));
        float ratio = tips / 4f / palmLength;

        lock (dataLock)
        {
            if (left) { leftPalm = palm; leftRatio = ratio; lastLeftTime = now; }
            else { rightPalm = palm; rightRatio = ratio; lastRightTime = now; }
        }
    }

    static Vector2 Raw(NormalizedLandmark l) => new Vector2(l.X, l.Y);
    // x and y are normalized separately, so stretch x by the aspect ratio for true distances.
    Vector2 Scaled(NormalizedLandmark l) => new Vector2(l.X * cameraAspect, l.Y);

    void Update()
    {
        TrySubscribe();
        float dt = Mathf.Max(Time.deltaTime, 1e-4f);

        bool handSeen = false;
        Vector2 palm = default;
        float ratio = 0f;
        lock (dataLock)
        {
            now = Time.realtimeSinceStartupAsDouble;
            bool leftOk = lastLeftTime >= 0 && now - lastLeftTime < lostTimeout;
            bool rightOk = lastRightTime >= 0 && now - lastRightTime < lostTimeout;
            // Use whichever hand updated most recently.
            if (rightOk && (!leftOk || lastRightTime >= lastLeftTime)) { handSeen = true; palm = rightPalm; ratio = rightRatio; }
            else if (leftOk) { handSeen = true; palm = leftPalm; ratio = leftRatio; }
        }

        Vector3 targetPosition;
        float targetOpenness;

        if (handSeen)
        {
            fromMediaPipe = true;
            rawRatio = ratio;
            // Image y runs top-down; viewport y runs bottom-up.
            var viewport = new Vector2(mirrorX ? 1f - palm.x : palm.x, 1f - palm.y);
            targetPosition = ViewportToWater(viewport);
            targetOpenness = Mathf.InverseLerp(closedRatio, openRatio, ratio);
        }
        else if (mouseFallback && Mouse.current != null)
        {
            fromMediaPipe = false;
            Vector2 mouse = Mouse.current.position.ReadValue();
            var viewport = new Vector2(mouse.x / UnityEngine.Screen.width, mouse.y / UnityEngine.Screen.height);
            targetPosition = ViewportToWater(viewport);

            bool held = Mouse.current.leftButton.isPressed;
            bool fast = Keyboard.current != null && Keyboard.current.shiftKey.isPressed;
            float rate = fast ? mouseFastRate : mouseSlowRate;
            mouseOpenness = Mathf.MoveTowards(mouseOpenness, held ? 0f : 1f, rate * dt);
            targetOpenness = mouseOpenness;
        }
        else
        {
            isActive = false;
            hadHandLastFrame = false;
            velocity = Vector3.zero;
            openRate = 0f;
            return;
        }

        if (!hadHandLastFrame)
        {
            // A hand that just appeared: don't treat the jump from "nowhere" as a fast wave or flash.
            position = previousPosition = targetPosition;
            openness = previousOpenness = targetOpenness;
        }
        else
        {
            // Frame-rate-independent exponential smoothing to calm landmark jitter.
            float kp = 1f - Mathf.Pow(positionSmoothing, dt * 60f);
            float ko = 1f - Mathf.Pow(opennessSmoothing, dt * 60f);
            position = Vector3.Lerp(position, targetPosition, kp);
            openness = Mathf.Lerp(openness, targetOpenness, ko);
        }

        Vector3 move = position - previousPosition;
        move.y = 0f;
        // Lightly smooth the derived rates too, so one noisy frame doesn't fire a burst.
        velocity = Vector3.Lerp(velocity, move / dt, 0.5f);
        openRate = Mathf.Lerp(openRate, (openness - previousOpenness) / dt, 0.5f);

        previousPosition = position;
        previousOpenness = openness;
        hadHandLastFrame = true;
        isActive = true;
    }

    // Casts a ray from the camera through the screen point onto the water plane.
    Vector3 ViewportToWater(Vector2 viewport)
    {
        if (viewCamera == null) viewCamera = Camera.main;
        if (viewCamera == null) return new Vector3(0f, waterHeight, 0f);
        Ray ray = viewCamera.ViewportPointToRay(new Vector3(viewport.x, viewport.y, 0f));
        var plane = new UnityEngine.Plane(Vector3.up, new Vector3(0f, waterHeight, 0f));
        return plane.Raycast(ray, out float distance) ? ray.GetPoint(distance) : new Vector3(0f, waterHeight, 0f);
    }
}
