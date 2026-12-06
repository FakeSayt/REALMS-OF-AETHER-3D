using UnityEngine;

namespace RealmsOfAether.Client.World
{
    /// <summary>Renders the latest server map response into a lightweight runtime hex field.</summary>
    public sealed class WorldMapRuntimeRenderer : MonoBehaviour
    {
        [SerializeField] private WorldMapApiClient apiClient;
        [SerializeField] private Transform previewRoot;
        [SerializeField] private Transform contentRoot;
        [SerializeField] private bool loadOnStart;
        [SerializeField, Range(1f, 4f)] private float tileSize = HexWorldLayout.DefaultTileSize;
        [SerializeField] private Material plainsMaterial;
        [SerializeField] private Material forestMaterial;
        [SerializeField] private Material mountainMaterial;
        [SerializeField] private Material waterMaterial;
        [SerializeField] private Material castleMaterial;
        [SerializeField] private Material monsterMaterial;
        [SerializeField] private Material resourceMaterial;
        [SerializeField] private Material ruinMaterial;

        private static Mesh sharedHexMesh;

        private void Awake()
        {
            if (apiClient == null) apiClient = GetComponent<WorldMapApiClient>();
            if (contentRoot == null)
            {
                var root = new GameObject("Server World Map Content");
                root.transform.SetParent(transform, false);
                contentRoot = root.transform;
            }
        }

        private void OnEnable()
        {
            if (apiClient == null) apiClient = GetComponent<WorldMapApiClient>();
            if (apiClient != null) apiClient.MapLoaded += Render;
        }

        private void OnDisable()
        {
            if (apiClient != null) apiClient.MapLoaded -= Render;
        }

        private void Start()
        {
            if (loadOnStart && apiClient != null) apiClient.LoadMap();
        }

        public void Render(WorldMapResponseDto map)
        {
            if (map == null || contentRoot == null) return;

            // Replace the local greybox preview with authoritative server map data.
            if (previewRoot != null && previewRoot.gameObject.activeSelf)
                previewRoot.gameObject.SetActive(false);

            for (var i = contentRoot.childCount - 1; i >= 0; i--)
                Destroy(contentRoot.GetChild(i).gameObject);

            if (map.tiles != null)
            {
                foreach (var tile in map.tiles)
                {
                    if (tile == null) continue;
                    var item = new GameObject("Server Hex " + tile.q + "," + tile.r + " • " + tile.terrain);
                    item.transform.SetParent(contentRoot, false);
                    item.transform.localPosition = HexWorldLayout.AxialToWorld(
                        tile.q - map.centerQ, tile.r - map.centerR, tileSize) + Vector3.down * 0.12f;
                    item.transform.localScale = new Vector3(tileSize, 1f, tileSize);
                    item.AddComponent<MeshFilter>().sharedMesh = GetHexMesh();
                    item.AddComponent<MeshRenderer>().sharedMaterial = TerrainMaterial(tile.terrain);
                }
            }

            if (map.objects != null)
            {
                foreach (var worldObject in map.objects)
                {
                    if (worldObject == null) continue;
                    RenderObject(worldObject, map.centerQ, map.centerR);
                }
            }
        }

        private static Mesh GetHexMesh()
        {
            if (sharedHexMesh != null) return sharedHexMesh;

            var mesh = new Mesh { name = "Runtime Pointy Top Hex Tile" };
            var vertices = new Vector3[14];
            const float radius = 1f;
            const float halfHeight = 0.035f;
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
            sharedHexMesh = mesh;
            return sharedHexMesh;
        }

        private void RenderObject(WorldMapObjectDto worldObject, int centerQ, int centerR)
        {
            var primitive = worldObject.type == "castle" ? PrimitiveType.Cube
                : worldObject.type == "resource_node" ? PrimitiveType.Cylinder
                : worldObject.type == "ruin" ? PrimitiveType.Cube
                : PrimitiveType.Capsule;
            var marker = GameObject.CreatePrimitive(primitive);
            marker.name = worldObject.name + " • Lv." + worldObject.level;
            marker.transform.SetParent(contentRoot, false);
            var position = HexWorldLayout.AxialToWorld(
                worldObject.q - centerQ, worldObject.r - centerR, tileSize);
            var height = worldObject.type == "castle" ? 1.0f : 0.65f;
            marker.transform.localPosition = position + Vector3.up * height;
            marker.transform.localScale = worldObject.type == "castle"
                ? new Vector3(tileSize * 0.9f, tileSize * 0.9f, tileSize * 0.9f)
                : Vector3.one * tileSize * 0.48f;
            SetMaterial(marker, ObjectMaterial(worldObject.type));
        }

        private Material TerrainMaterial(string terrain)
        {
            switch (terrain)
            {
                case "forest": return forestMaterial != null ? forestMaterial : plainsMaterial;
                case "mountain": return mountainMaterial != null ? mountainMaterial : plainsMaterial;
                case "water": return waterMaterial != null ? waterMaterial : plainsMaterial;
                default: return plainsMaterial;
            }
        }

        private Material ObjectMaterial(string type)
        {
            switch (type)
            {
                case "castle": return castleMaterial;
                case "monster": return monsterMaterial;
                case "resource_node": return resourceMaterial;
                case "ruin": return ruinMaterial;
                default: return castleMaterial;
            }
        }

        private static void SetMaterial(GameObject target, Material material)
        {
            var collider = target.GetComponent<Collider>();
            if (collider != null) Destroy(collider);
            var renderer = target.GetComponent<Renderer>();
            if (renderer != null && material != null) renderer.sharedMaterial = material;
        }
    }
}
