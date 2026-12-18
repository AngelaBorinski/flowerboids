using System.IO;
using Mediapipe.Unity.Sample.Holistic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Builds the Petal Pond scene, its textures and materials.
/// Runs automatically the first time the project is opened (if the scene
/// doesn't exist yet) and is available any time from the menu:
///   Petal Pond > Rebuild Scene
/// </summary>
[InitializeOnLoad]
public static class PetalPondSetup
{
    const string Root = "Assets/PetalPond";
    const string ScenePath = Root + "/PetalPond.unity";
    const string TexturesFolder = Root + "/Textures";
    const string MaterialsFolder = Root + "/Materials";
    const string HolisticConfigPath = "Assets/MediaPipeUnity/Samples/Scenes/Legacy/Holistic/holistic_cpu.txt";
    const string CheckedKey = "PetalPond.SetupChecked";

    static int attempts;

    static PetalPondSetup()
    {
        EditorApplication.delayCall += FirstRun;
    }

    static void FirstRun()
    {
        if (Application.isBatchMode || SessionState.GetBool(CheckedKey, false)) return;
        if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling || EditorApplication.isUpdating)
        {
            Retry();
            return;
        }

        // Wait until the MediaPipe config and our shaders have been imported.
        bool ready = AssetDatabase.LoadAssetAtPath<TextAsset>(HolisticConfigPath) != null
                     && Shader.Find("PetalPond/Water") != null
                     && Shader.Find("Universal Render Pipeline/Lit") != null;
        if (!ready)
        {
            Retry();
            return;
        }

        SessionState.SetBool(CheckedKey, true);
        if (!File.Exists(ScenePath))
        {
            BuildScene();
            return;
        }

        var active = EditorSceneManager.GetActiveScene();
        if (string.IsNullOrEmpty(active.path) && !active.isDirty)
            EditorSceneManager.OpenScene(ScenePath);
    }

    static void Retry()
    {
        if (++attempts > 200) return;
        EditorApplication.delayCall += FirstRun;
    }

    [MenuItem("Petal Pond/Open Scene", priority = 0)]
    static void OpenSceneMenu()
    {
        if (!File.Exists(ScenePath)) { BuildScene(); return; }
        if (EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
            EditorSceneManager.OpenScene(ScenePath);
    }

    [MenuItem("Petal Pond/Rebuild Scene", priority = 1)]
    static void RebuildMenu()
    {
        if (File.Exists(ScenePath) && !EditorUtility.DisplayDialog("Rebuild Petal Pond?",
                "This recreates the scene, materials and textures with their default settings. Changes you made in the scene will be lost.",
                "Rebuild", "Cancel"))
            return;
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        BuildScene();
    }

    public static void BuildScene()
    {
        Directory.CreateDirectory(TexturesFolder);
        Directory.CreateDirectory(MaterialsFolder);
        AssetDatabase.Refresh();

        // ---------- Textures ----------
        Texture2D petalTexture = SaveTexture(PondMaterials.CreatePetalTexture(), TexturesFolder + "/Petal.png", TextureWrapMode.Clamp);
        Texture2D bedTexture = SaveTexture(PondMaterials.CreateBedTexture(), TexturesFolder + "/PondBed.png", TextureWrapMode.Repeat);

        // ---------- Materials ----------
        var litShader = Shader.Find("Universal Render Pipeline/Lit");

        Material water = CreateMaterial(MaterialsFolder + "/Water.mat", Shader.Find("PetalPond/Water"));

        Material[] petals =
        {
            CreatePetalMaterial(litShader, "Petal Pale", new Color(1.00f, 0.95f, 0.96f), petalTexture),
            CreatePetalMaterial(litShader, "Petal Blush", new Color(1.00f, 0.86f, 0.90f), petalTexture),
            CreatePetalMaterial(litShader, "Petal Pink", new Color(0.98f, 0.77f, 0.85f), petalTexture),
        };

        Material bed = CreateMaterial(MaterialsFolder + "/Pond Bed.mat", litShader);
        PondMaterials.ConfigureLit(bed, new Color(0.85f, 0.88f, 0.85f), bedTexture, 0.15f, false);
        bed.SetTextureScale("_BaseMap", new Vector2(5f, 3.2f));
        bed.SetFloat("_EnvironmentReflections", 0f);
        bed.EnableKeyword("_ENVIRONMENTREFLECTIONS_OFF");
        EditorUtility.SetDirty(bed);

        Material ring = CreateMaterial(MaterialsFolder + "/Hand Ring.mat", Shader.Find("PetalPond/SoftUnlit"));
        ring.SetColor("_BaseColor", Color.white);
        EditorUtility.SetDirty(ring);

        AssetDatabase.SaveAssets();

        // ---------- Scene ----------
        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

        RenderSettings.ambientMode = AmbientMode.Trilight;
        RenderSettings.ambientSkyColor = new Color(0.62f, 0.70f, 0.78f);
        RenderSettings.ambientEquatorColor = new Color(0.52f, 0.56f, 0.58f);
        RenderSettings.ambientGroundColor = new Color(0.28f, 0.28f, 0.26f);
        RenderSettings.fog = false;

        // Camera: high above the pond, tilted so the water shows a little perspective.
        var cameraObject = new GameObject("Main Camera");
        cameraObject.tag = "MainCamera";
        var camera = cameraObject.AddComponent<Camera>();
        cameraObject.AddComponent<AudioListener>();
        camera.transform.SetPositionAndRotation(new Vector3(0f, 13f, -3.5f), Quaternion.Euler(75f, 0f, 0f));
        camera.fieldOfView = 40f;
        camera.nearClipPlane = 0.1f;
        camera.farClipPlane = 60f;
        camera.clearFlags = CameraClearFlags.SolidColor;
        camera.backgroundColor = new Color(0.06f, 0.11f, 0.12f);

        // Sun: low enough that petal shadows land visibly offset on the pond bed.
        var sunObject = new GameObject("Sun");
        var sun = sunObject.AddComponent<Light>();
        sun.type = LightType.Directional;
        sun.color = new Color(1f, 0.95f, 0.86f);
        sun.intensity = 1.15f;
        sun.shadows = LightShadows.Soft;
        sun.shadowStrength = 0.8f;
        sunObject.transform.rotation = Quaternion.Euler(50f, -40f, 0f);

        // Pond floor below the water.
        var bedObject = GameObject.CreatePrimitive(PrimitiveType.Plane);
        bedObject.name = "Pond Bed";
        Object.DestroyImmediate(bedObject.GetComponent<Collider>());
        bedObject.transform.position = new Vector3(0f, -0.55f, 0f);
        bedObject.transform.localScale = new Vector3(2.8f, 1f, 1.9f);
        var bedRenderer = bedObject.GetComponent<MeshRenderer>();
        bedRenderer.sharedMaterial = bed;
        bedRenderer.shadowCastingMode = ShadowCastingMode.Off;
        bedRenderer.receiveShadows = true;

        // MediaPipe: webcam -> holistic graph (same setup as the IMDM 327 gesture samples).
        var mediaPipeObject = new GameObject("MediaPipe");
        var graph = mediaPipeObject.AddComponent<HolisticTrackingGraph>();
        graph.modelComplexity = HolisticTrackingGraph.ModelComplexity.Lite;
        graph.refineFaceLandmarks = false;
        graph.smoothLandmarks = true;
        graph.enableSegmentation = false;
        graph.smoothSegmentation = false;
        var graphSettings = new SerializedObject(graph);
        graphSettings.FindProperty("_cpuConfig").objectReferenceValue = AssetDatabase.LoadAssetAtPath<TextAsset>(HolisticConfigPath);
        graphSettings.FindProperty("_timeoutMicrosec").longValue = 100000;
        graphSettings.ApplyModifiedPropertiesWithoutUndo();

        var input = mediaPipeObject.AddComponent<MediaPipeInput>();
        input.graphRunner = graph;
        input.cameraIndex = 0;
        input.showCamera = true;
        input.mirrorX = true;

        var hand = mediaPipeObject.AddComponent<HandGestureInput>();
        hand.graphRunner = graph;
        hand.viewCamera = camera;
        hand.waterHeight = 0f;
        hand.mirrorX = true;

        // Water.
        var waterObject = new GameObject("Water");
        waterObject.AddComponent<MeshFilter>();
        waterObject.AddComponent<MeshRenderer>();
        var waterSurface = waterObject.AddComponent<WaterSurface>();
        waterSurface.size = new Vector2(24f, 15f);
        waterSurface.resolution = 192;
        waterSurface.waterMaterial = water;
        waterSurface.hand = hand;

        // Petals.
        var petalObject = new GameObject("Petals");
        var boids = petalObject.AddComponent<PetalBoids>();
        boids.water = waterSurface;
        boids.hand = hand;
        boids.petalMaterials = petals;
        boids.petalCount = 2900;
        boids.area = new Vector2(23f, 14f);

        // Hand ring.
        var ringObject = new GameObject("Hand Ring");
        var line = ringObject.AddComponent<LineRenderer>();
        line.sharedMaterial = ring;
        var handRing = ringObject.AddComponent<HandRing>();
        handRing.hand = hand;
        handRing.water = waterSurface;

        // On-screen panel.
        var hudObject = new GameObject("HUD");
        var hud = hudObject.AddComponent<PondHud>();
        hud.hand = hand;
        hud.petals = boids;

        EditorSceneManager.SaveScene(scene, ScenePath);
        EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };
        AssetDatabase.SaveAssets();

        Selection.activeGameObject = petalObject;
        Debug.Log("Petal Pond: scene built at " + ScenePath + ". Press Play, then show your hand to the webcam (or use the mouse).");
    }

    static Material CreatePetalMaterial(Shader shader, string name, Color tint, Texture2D texture)
    {
        Material material = CreateMaterial(MaterialsFolder + "/" + name + ".mat", shader);
        PondMaterials.ConfigureLit(material, tint, texture, 0.42f, true);
        // A faint glow in the petal's own color reads like light passing through a thin petal.
        material.EnableKeyword("_EMISSION");
        material.SetColor("_EmissionColor", tint * 0.12f);
        material.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None;
        material.SetFloat("_EnvironmentReflections", 0f);
        material.EnableKeyword("_ENVIRONMENTREFLECTIONS_OFF");
        EditorUtility.SetDirty(material);
        return material;
    }

    static Material CreateMaterial(string path, Shader shader)
    {
        var existing = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (existing != null)
        {
            existing.shader = shader;
            return existing;
        }
        var material = new Material(shader);
        AssetDatabase.CreateAsset(material, path);
        return material;
    }

    static Texture2D SaveTexture(Texture2D texture, string path, TextureWrapMode wrap)
    {
        File.WriteAllBytes(path, texture.EncodeToPNG());
        Object.DestroyImmediate(texture);
        AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);

        var importer = (TextureImporter)AssetImporter.GetAtPath(path);
        importer.textureType = TextureImporterType.Default;
        importer.sRGBTexture = true;
        importer.mipmapEnabled = true;
        importer.wrapMode = wrap;
        importer.anisoLevel = 4;
        importer.alphaSource = TextureImporterAlphaSource.None;
        importer.SaveAndReimport();
        return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
    }
}
