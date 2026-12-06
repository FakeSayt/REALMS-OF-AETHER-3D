using RealmsOfAether.Client;
using RealmsOfAether.Client.World;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.SceneManagement;
using UnityEditor.Build.Reporting;
using System.IO;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace RealmsOfAether.Editor
{
    public static class WorldMapPrototypeSceneBuilder
    {
        private const string ScenePath = "Assets/Scenes/WorldMapPrototype.unity";
        private const string MaterialsPath = "Assets/Materials";
        private const string MeshPath = "Assets/Meshes/HexTile.asset";

        [MenuItem("REALMS OF AETHER/Generate World Map Prototype Scene")]
        public static void GenerateScene()
        {
            EnsureFolder("Assets", "Scenes");
            EnsureFolder("Assets", "Materials");
            EnsureFolder("Assets", "Meshes");

            var plains = Material("WorldPlains", new Color(0.28f, 0.43f, 0.29f));
            var forest = Material("WorldForest", new Color(0.15f, 0.31f, 0.20f));
            var mountain = Material("WorldMountain", new Color(0.40f, 0.41f, 0.42f));
            var water = Material("WorldWater", new Color(0.12f, 0.30f, 0.48f));
            var stone = Material("WorldCastleStone", new Color(0.55f, 0.55f, 0.57f));
            var roof = Material("WorldCastleRoof", new Color(0.35f, 0.15f, 0.12f));
            var monster = Material("WorldMonster", new Color(0.42f, 0.12f, 0.13f));
            var resource = Material("WorldResource", new Color(0.72f, 0.57f, 0.20f));
            var ruin = Material("WorldRuin", new Color(0.35f, 0.32f, 0.29f));

            var hexMesh = GetOrCreateHexMesh();
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var previewRoot = new GameObject("Offline Preview Map");

            for (var q = -8; q <= 8; q++)
            {
                for (var r = -8; r <= 8; r++)
                {
                    if (HexWorldLayout.Distance(0, 0, q, r) > 8) continue;
                    var terrain = TerrainFor(q, r, plains, forest, mountain, water);
                    CreateHexTile(hexMesh, terrain, q, r, previewRoot.transform);
                }
            }

            CreateCastle(stone, roof, previewRoot.transform);
            CreateMarker("Shadow Wolf Pack • Lv.1", 3, 2, monster, PrimitiveType.Capsule, 1.15f, previewRoot.transform);
            CreateMarker("Fire Golem • Lv.3", -4, 3, monster, PrimitiveType.Capsule, 1.35f, previewRoot.transform);
            CreateMarker("Food Grove", 2, -3, resource, PrimitiveType.Cylinder, 0.9f, previewRoot.transform);
            CreateMarker("Ancient Sawmill", -5, -2, resource, PrimitiveType.Cylinder, 0.9f, previewRoot.transform);
            CreateMarker("Forgotten Ruins", -8, 6, ruin, PrimitiveType.Cube, 1.15f, previewRoot.transform);

            var lightObject = new GameObject("World Sun");
            var light = lightObject.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1.15f;
            lightObject.transform.rotation = Quaternion.Euler(48f, -32f, 0f);

            var cameraObject = new GameObject("World Map Camera");
            var camera = cameraObject.AddComponent<Camera>();
            camera.fieldOfView = 48f;
            camera.nearClipPlane = 0.1f;
            camera.farClipPlane = 500f;
            cameraObject.AddComponent<AudioListener>();
            cameraObject.AddComponent<WorldMapCameraController>();
            cameraObject.transform.position = new Vector3(0f, 35f, -42f);
            cameraObject.transform.LookAt(Vector3.zero);

            var hud = new GameObject("World Map Prototype HUD");
            // Keep lifecycle callbacks disabled until every serialized dependency is assigned.
            hud.SetActive(false);
            hud.AddComponent<WorldMapPrototypeHud>();

            // Development-only account flow and server-backed map renderer.
            var accountApi = hud.AddComponent<AccountApiClient>();
            var worldApi = hud.AddComponent<WorldMapApiClient>();
            var castleApi = hud.AddComponent<CastleApiClient>();
            var immortalApi = hud.AddComponent<ImmortalApiClient>();
            var chatApi = hud.AddComponent<InGameChatApiClient>();
            var serverRenderer = hud.AddComponent<WorldMapRuntimeRenderer>();
            var marchToken = CreatePrimitive("Server March Token", PrimitiveType.Capsule,
                Vector3.up * 0.6f, new Vector3(0.55f, 0.65f, 0.55f), resource, null);
            var marchAnimator = marchToken.AddComponent<MarchJourneyAnimator>();
            var marchBinding = hud.AddComponent<WorldMapMarchBinding>();
            var accountHud = hud.AddComponent<AccountPrototypeHud>();

            SetReference(serverRenderer, "apiClient", worldApi);
            SetReference(serverRenderer, "previewRoot", previewRoot.transform);
            SetReference(serverRenderer, "plainsMaterial", plains);
            SetReference(serverRenderer, "forestMaterial", forest);
            SetReference(serverRenderer, "mountainMaterial", mountain);
            SetReference(serverRenderer, "waterMaterial", water);
            SetReference(serverRenderer, "castleMaterial", stone);
            SetReference(serverRenderer, "monsterMaterial", monster);
            SetReference(serverRenderer, "resourceMaterial", resource);
            SetReference(serverRenderer, "ruinMaterial", ruin);
            SetReference(marchBinding, "apiClient", worldApi);
            SetReference(marchBinding, "marchAnimator", marchAnimator);
            SetReference(accountHud, "accountApi", accountApi);
            SetReference(accountHud, "worldApi", worldApi);
            SetReference(accountHud, "castleApi", castleApi);
            SetReference(accountHud, "immortalApi", immortalApi);
            SetReference(accountHud, "chatApi", chatApi);
            SetReference(accountHud, "worldRenderer", serverRenderer);

            // OnEnable subscriptions now see the fully wired API clients and renderer.
            hud.SetActive(true);

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene, ScenePath);
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            EditorBuildSettings.scenes = new[]
            {
                new EditorBuildSettingsScene(ScenePath, true)
            };
            Debug.Log("World map prototype generated at " + ScenePath);
        }

        [MenuItem("REALMS OF AETHER/Build Windows Playtest")]
        public static void BuildWindowsPlaytest()
        {
            GenerateScene();

            var projectRoot = Directory.GetParent(Application.dataPath).FullName;
            var outputDirectory = Path.Combine(projectRoot, "Builds", "Windows");
            var outputPath = Path.Combine(outputDirectory, "REALMS_OF_AETHER_3D.exe");
            Directory.CreateDirectory(outputDirectory);

            var scenes = new[] { ScenePath };
            var options = new BuildPlayerOptions
            {
                scenes = scenes,
                locationPathName = outputPath,
                target = BuildTarget.StandaloneWindows64,
                options = BuildOptions.None
            };

            var report = BuildPipeline.BuildPlayer(options);
            if (report.summary.result != BuildResult.Succeeded)
                throw new BuildFailedException("Windows playtest build failed: "
                    + report.summary.result + ". See the Unity Editor log for details.");

            Debug.Log("Windows playtest build completed: " + Path.GetFullPath(outputPath)
                + " (" + report.summary.totalSize + " bytes).");
        }

        private static Material TerrainFor(int q, int r, Material plains,
            Material forest, Material mountain, Material water)
        {
            if ((q * 3 + r * 5) % 17 == 0) return water;
            if ((q + r) % 7 == 0) return forest;
            if ((q - r) % 11 == 0) return mountain;
            return plains;
        }

        private static void CreateHexTile(Mesh mesh, Material material, int q, int r, Transform parent)
        {
            var tile = new GameObject("Hex " + q + "," + r);
            tile.transform.SetParent(parent, true);
            tile.transform.position = HexWorldLayout.AxialToWorld(q, r);
            tile.transform.position += Vector3.down * 0.18f;
            var filter = tile.AddComponent<MeshFilter>();
            filter.sharedMesh = mesh;
            var renderer = tile.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
        }

        private static void CreateCastle(Material stone, Material roof, Transform parent)
        {
            var position = HexWorldLayout.AxialToWorld(0, 0);
            CreatePrimitive("Player Castle Keep", PrimitiveType.Cube,
                position + new Vector3(0f, 1.5f, 0f), new Vector3(3.2f, 3f, 3.2f), stone, parent);
            CreatePrimitive("Player Castle Tower", PrimitiveType.Cylinder,
                position + new Vector3(0f, 3.7f, 0f), new Vector3(1.05f, 2.2f, 1.05f), stone, parent);
            CreatePrimitive("Player Castle Roof", PrimitiveType.Cylinder,
                position + new Vector3(0f, 4.9f, 0f), new Vector3(1.45f, 0.65f, 1.45f), roof, parent);
            CreatePrimitive("Castle Flag", PrimitiveType.Cube,
                position + new Vector3(0f, 5.85f, 0f), new Vector3(0.12f, 1.5f, 0.12f), roof, parent);
        }

        private static void CreateMarker(string label, int q, int r,
            Material material, PrimitiveType primitive, float scale, Transform parent)
        {
            var marker = GameObject.CreatePrimitive(primitive);
            marker.name = label;
            marker.transform.SetParent(parent, true);
            marker.transform.position = HexWorldLayout.AxialToWorld(q, r) + Vector3.up * (scale * 0.55f);
            marker.transform.localScale = new Vector3(scale, scale, scale);
            marker.GetComponent<Renderer>().sharedMaterial = material;
        }

        private static GameObject CreatePrimitive(string name, PrimitiveType type,
            Vector3 position, Vector3 scale, Material material, Transform parent)
        {
            var item = GameObject.CreatePrimitive(type);
            item.name = name;
            item.transform.SetParent(parent, true);
            item.transform.position = position;
            item.transform.localScale = scale;
            item.GetComponent<Renderer>().sharedMaterial = material;
            return item;
        }

        private static void SetReference(Object target, string propertyName, Object value)
        {
            var serialized = new SerializedObject(target);
            var property = serialized.FindProperty(propertyName);
            if (property == null)
                throw new BuildFailedException("Required serialized field was not found: "
                    + target.GetType().Name + "." + propertyName);

            if (property.propertyType != SerializedPropertyType.ObjectReference)
                throw new BuildFailedException("Serialized field is not an object reference: "
                    + target.GetType().Name + "." + propertyName);

            if (value == null)
                throw new BuildFailedException("Cannot assign a null reference to "
                    + target.GetType().Name + "." + propertyName);

            property.objectReferenceValue = value;
            serialized.ApplyModifiedPropertiesWithoutUndo();
        }

        private static Material Material(string name, Color color)
        {
            var path = MaterialsPath + "/" + name + ".mat";
            var material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material == null)
            {
                var shader = Shader.Find("Universal Render Pipeline/Lit");
                if (shader == null) shader = Shader.Find("Standard");
                material = new Material(shader);
                AssetDatabase.CreateAsset(material, path);
            }
            material.color = color;
            EditorUtility.SetDirty(material);
            return material;
        }

        private static Mesh GetOrCreateHexMesh()
        {
            var mesh = AssetDatabase.LoadAssetAtPath<Mesh>(MeshPath);
            if (mesh != null) return mesh;

            mesh = new Mesh { name = "Pointy Top Hex Tile" };
            var vertices = new Vector3[14];
            const float radius = 1.0f;
            const float halfHeight = 0.18f;
            for (var i = 0; i < 6; i++)
            {
                var angle = Mathf.Deg2Rad * (30f + i * 60f);
                var x = Mathf.Cos(angle) * radius;
                var z = Mathf.Sin(angle) * radius;
                vertices[i] = new Vector3(x, halfHeight, z);
                vertices[i + 6] = new Vector3(x, -halfHeight, z);
            }
            vertices[12] = new Vector3(0f, halfHeight, 0f);
            vertices[13] = new Vector3(0f, -halfHeight, 0f);

            var triangles = new int[72];
            var index = 0;
            for (var i = 0; i < 6; i++)
            {
                var next = (i + 1) % 6;
                triangles[index++] = 12;
                triangles[index++] = next;
                triangles[index++] = i;

                triangles[index++] = 13;
                triangles[index++] = i + 6;
                triangles[index++] = next + 6;

                triangles[index++] = i;
                triangles[index++] = i + 6;
                triangles[index++] = next + 6;
                triangles[index++] = i;
                triangles[index++] = next + 6;
                triangles[index++] = next;
            }

            mesh.vertices = vertices;
            mesh.triangles = triangles;
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            AssetDatabase.CreateAsset(mesh, MeshPath);
            return mesh;
        }

        private static void EnsureFolder(string parent, string folder)
        {
            var path = parent + "/" + folder;
            if (!AssetDatabase.IsValidFolder(path))
                AssetDatabase.CreateFolder(parent, folder);
        }
    }
}
