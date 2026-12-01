using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.Tilemaps;

namespace JohnCross
{
    // Spawned by the server at the start of a match. The server picks a seed; every peer builds the
    // same DungeonLayout and tilemap from it, and the server populates the rooms with enemies.
    public class DungeonManager : NetworkBehaviour
    {
        [SerializeField] Sprite tileSprite;
        [SerializeField] Material tileMaterial;
        [SerializeField] Color floorColor = new Color(0.16f, 0.17f, 0.2f);
        [SerializeField] Color wallColor = new Color(0.42f, 0.44f, 0.52f);
        [SerializeField] Enemy enemyPrefab;
        [SerializeField] Enemy elitePrefab;

        public NetworkVariable<int> Seed = new NetworkVariable<int>();

        GameObject _grid;
        readonly List<Tile> _tiles = new List<Tile>();

        public override void OnNetworkSpawn()
        {
            if (IsServer) Seed.Value = Random.Range(1, int.MaxValue);
            Build(Seed.Value);
            if (IsServer) SpawnEnemies();
        }

        public override void OnNetworkDespawn()
        {
            Teardown();
        }

        public override void OnDestroy()
        {
            Teardown();
            base.OnDestroy();
        }

        void Build(int seed)
        {
            Teardown();
            var layout = new DungeonLayout(seed);
            Dungeon.Current = layout;

            _grid = new GameObject("DungeonGrid");
            _grid.AddComponent<Grid>();
            var floor = CreateTilemap("Floor", -10);
            var walls = CreateTilemap("Walls", -5);
            var floorTile = CreateTile(floorColor);
            var wallTile = CreateTile(wallColor);

            var floorCells = new List<Vector3Int>();
            var wallCells = new List<Vector3Int>();
            for (int x = 0; x < DungeonLayout.Width; x++)
                for (int y = 0; y < DungeonLayout.Height; y++)
                {
                    if (layout.IsFloor(x, y)) floorCells.Add(new Vector3Int(x, y, 0));
                    else if (layout.IsWall(x, y)) wallCells.Add(new Vector3Int(x, y, 0));
                }

            floor.SetTiles(floorCells.ToArray(), Fill(floorTile, floorCells.Count));
            walls.SetTiles(wallCells.ToArray(), Fill(wallTile, wallCells.Count));
        }

        void SpawnEnemies()
        {
            var layout = Dungeon.Current;
            for (int i = 1; i < layout.Rooms.Count; i++)
            {
                var room = layout.Rooms[i];
                if (room.HasElite) SpawnEnemy(elitePrefab, i, layout.RandomPointInRoom(room, 1.5f));
                for (int n = 0; n < room.EnemyCount; n++)
                    SpawnEnemy(enemyPrefab, i, layout.RandomPointInRoom(room));
            }
        }

        static void SpawnEnemy(Enemy prefab, int roomIndex, Vector2 position)
        {
            if (prefab == null) return;
            var enemy = Instantiate(prefab, position, Quaternion.identity);
            enemy.Init(roomIndex);
            enemy.NetworkObject.Spawn(destroyWithScene: true);
        }

        Tilemap CreateTilemap(string name, int sortingOrder)
        {
            var go = new GameObject(name);
            go.transform.SetParent(_grid.transform, false);
            var map = go.AddComponent<Tilemap>();
            var renderer = go.AddComponent<TilemapRenderer>();
            renderer.sortingOrder = sortingOrder;
            if (tileMaterial != null) renderer.sharedMaterial = tileMaterial;
            return map;
        }

        Tile CreateTile(Color color)
        {
            var tile = ScriptableObject.CreateInstance<Tile>();
            tile.sprite = tileSprite;
            tile.color = color;
            _tiles.Add(tile);
            return tile;
        }

        static TileBase[] Fill(TileBase tile, int count)
        {
            var array = new TileBase[count];
            for (int i = 0; i < count; i++) array[i] = tile;
            return array;
        }

        void Teardown()
        {
            if (_grid != null) Destroy(_grid);
            _grid = null;
            foreach (var tile in _tiles) Destroy(tile);
            _tiles.Clear();
            if (Dungeon.Current != null && Dungeon.Current.Seed == Seed.Value) Dungeon.Current = null;
        }
    }
}
