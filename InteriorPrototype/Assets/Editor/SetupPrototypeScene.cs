using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

public static class SetupPrototypeScene
{
    [MenuItem("Tools/Setup Prototype Room")]
    public static void CreatePrototypeRoomScene()
    {
        // Create a new empty scene
        Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

        // Add Main Camera
        GameObject cameraObj = new GameObject("Main Camera");
        Camera camera = cameraObj.AddComponent<Camera>();
        cameraObj.tag = "MainCamera";
        cameraObj.AddComponent<AudioListener>();
        camera.clearFlags = CameraClearFlags.SolidColor;
        camera.backgroundColor = new Color(0.12f, 0.15f, 0.18f);
        cameraObj.transform.position = new Vector3(0, 5, -10);
        cameraObj.transform.LookAt(Vector3.zero);

        // Add Directional Light configured for crisp interior shadows
        GameObject lightObj = new GameObject("Directional Light");
        Light light = lightObj.AddComponent<Light>();
        light.type = LightType.Directional;
        light.intensity = 2.0f;
        light.shadows = LightShadows.Soft;
        light.shadowStrength = 1.0f;
        light.shadowBias = 0.02f;
        light.shadowNormalBias = 0.08f;
        light.shadowNearPlane = 0.1f;
        lightObj.transform.rotation = Quaternion.Euler(50f, -30f, 0f);

        // Add InteriorApp GameObject
        GameObject appObj = new GameObject("InteriorApp");
        appObj.transform.position = Vector3.zero;
        appObj.transform.rotation = Quaternion.identity;
        appObj.transform.localScale = Vector3.one;
        appObj.AddComponent<InteriorPrototype>();
        appObj.AddComponent<FloorPlanEditor>();

        // Ensure Scenes folder exists
        if (!AssetDatabase.IsValidFolder("Assets/Scenes"))
        {
            AssetDatabase.CreateFolder("Assets", "Scenes");
        }

        // Save scene as PrototypeRoom.unity
        string scenePath = "Assets/Scenes/PrototypeRoom.unity";
        EditorSceneManager.SaveScene(scene, scenePath);
        Debug.Log("Successfully created and saved scene: " + scenePath);

        // Set in EditorBuildSettings
        EditorBuildSettingsScene[] scenes = new EditorBuildSettingsScene[]
        {
            new EditorBuildSettingsScene(scenePath, true)
        };
        EditorBuildSettings.scenes = scenes;
        AssetDatabase.SaveAssets();
    }
}
