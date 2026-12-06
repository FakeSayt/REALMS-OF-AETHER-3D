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
                    var item = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                    item.name = "Server Hex " + tile.q + "," + tile.r + " • " + tile.terrain;
                    item.transform.SetParent(contentRoot, false);
                    item.transform.localPosition = HexWorldLayout.AxialToWorld(
                        tile.q - map.centerQ, tile.r - map.centerR, tileSize) + Vector3.down * 0.18f;
                    item.transform.localScale = new Vector3(tileSize * 1.85f, 0.16f, tileSize * 1.85f);
                    SetMaterial(item, TerrainMaterial(tile.terrain));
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
