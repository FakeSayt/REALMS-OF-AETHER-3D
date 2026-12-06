using RealmsOfAether.Client.Castle;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace RealmsOfAether.Editor
{
    public static class CastlePrototypeSceneBuilder
    {
        private const string ScenePath = "Assets/Scenes/CastlePrototype.unity";
        private const string MaterialsPath = "Assets/Materials";

        [MenuItem("REALMS OF AETHER/Generate Castle Prototype Scene")]
        public static void GenerateScene()
        {
            EnsureFolder("Assets", "Scenes");
            EnsureFolder("Assets", "Materials");

            var stone = GetOrCreateMaterial(
                $"{MaterialsPath}/CastleStone.mat",
                new Color(0.39f, 0.41f, 0.44f));
            var roof = GetOrCreateMaterial(
                $"{MaterialsPath}/CastleRoof.mat",
                new Color(0.31f, 0.12f, 0.10f));
            var ground = GetOrCreateMaterial(
                $"{MaterialsPath}/Ground.mat",
                new Color(0.19f, 0.29f, 0.22f));
            var path = GetOrCreateMaterial(
                $"{MaterialsPath}/Road.mat",
                new Color(0.43f, 0.37f, 0.29f));

            var scene = EditorSceneManager.NewScene(
                NewSceneSetup.EmptyScene,
                NewSceneMode.Single);

            CreateDirectionalLight();
            CreatePrimitive("Ground", PrimitiveType.Cube,
                new Vector3(0f, -0.55f, 0f),
                new Vector3(45f, 1f, 45f), ground);

            CreatePrimitive("Castle Keep", PrimitiveType.Cube,
                new Vector3(0f, 2f, 0f),
                new Vector3(5.5f, 4f, 5.5f), stone);

            CreatePrimitive("Central Tower", PrimitiveType.Cylinder,
                new Vector3(0f, 4.4f, 0f),
                new Vector3(1.55f, 3f, 1.55f), stone);

            CreatePrimitive("Central Tower Roof", PrimitiveType.Cylinder,
                new Vector3(0f, 7.55f, 0f),
                new Vector3(2f, 1.2f, 2f), roof);

            CreateTower("North West Tower", -2.7f, 2.7f, stone, roof);
            CreateTower("North East Tower", 2.7f, 2.7f, stone, roof);
            CreateTower("South West Tower", -2.7f, -2.7f, stone, roof);
            CreateTower("South East Tower", 2.7f, -2.7f, stone, roof);

            CreatePrimitive("Front Road", PrimitiveType.Cube,
                new Vector3(0f, -0.02f, -9f),
                new Vector3(3.2f, 0.08f, 16f), path);

            var cameraObject = new GameObject("Main Camera");
            cameraObject.tag = "MainCamera";
            var camera = cameraObject.AddComponent<Camera>();
            camera.fieldOfView = 48f;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.10f, 0.14f, 0.20f);
            cameraObject.AddComponent<AudioListener>();
            cameraObject.AddComponent<CastleCameraController>();
            cameraObject.AddComponent<CastlePrototypeHud>();

            cameraObject.transform.position = new Vector3(0f, 10f, -18f);
            cameraObject.transform.rotation = Quaternion.Euler(25f, 0f, 0f);

            EditorSceneManager.SaveScene(scene, ScenePath);
            EditorBuildSettings.scenes = new[]
            {
                new EditorBuildSettingsScene(ScenePath, true)
            };

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Selection.activeGameObject = cameraObject;

            Debug.Log($"Castle prototype scene created: {ScenePath}");
        }

        private static void CreateTower(
            string name,
            float x,
            float z,
            Material stone,
            Material roof)
        {
            CreatePrimitive(name, PrimitiveType.Cylinder,
                new Vector3(x, 2.15f, z),
                new Vector3(1.05f, 2.15f, 1.05f), stone);

            CreatePrimitive($"{name} Roof", PrimitiveType.Cylinder,
                new Vector3(x, 4.55f, z),
                new Vector3(1.5f, 0.9f, 1.5f), roof);
        }

        private static GameObject CreatePrimitive(
            string name,
            PrimitiveType type,
            Vector3 position,
            Vector3 scale,
            Material material)
        {
            var instance = GameObject.CreatePrimitive(type);
            instance.name = name;
            instance.transform.position = position;
            instance.transform.localScale = scale;

            var renderer = instance.GetComponent<Renderer>();
            if (renderer != null)
            {
                renderer.sharedMaterial = material;
            }

            return instance;
        }

        private static void CreateDirectionalLight()
        {
            var lightObject = new GameObject("Sun");
            var light = lightObject.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1.15f;
            lightObject.transform.rotation = Quaternion.Euler(48f, -32f, 0f);
        }

        private static Material GetOrCreateMaterial(string assetPath, Color color)
        {
            var existing = AssetDatabase.LoadAssetAtPath<Material>(assetPath);
            if (existing != null)
            {
                return existing;
            }

            var shader = Shader.Find("Standard");
            if (shader == null)
            {
                shader = Shader.Find("Universal Render Pipeline/Lit");
            }

            if (shader == null)
            {
                throw new System.InvalidOperationException(
                    "No supported Standard or URP Lit shader was found.");
            }

            var material = new Material(shader)
            {
                color = color
            };

            AssetDatabase.CreateAsset(material, assetPath);
            return material;
        }

        private static void EnsureFolder(string parent, string folderName)
        {
            var path = $"{parent}/{folderName}";
            if (!AssetDatabase.IsValidFolder(path))
            {
                AssetDatabase.CreateFolder(parent, folderName);
            }
        }
    }
}
