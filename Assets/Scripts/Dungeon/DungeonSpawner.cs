using Unity.Netcode;
using UnityEngine;

namespace JohnCross
{
    // Spawns a fresh DungeonManager (and so a new dungeon) each time the server starts.
    public class DungeonSpawner : MonoBehaviour
    {
        [SerializeField] DungeonManager dungeonPrefab;

        NetworkManager _subscribed;

        // Start runs after every Awake, so NetworkManager.Singleton is set by now.
        void Start()
        {
            _subscribed = NetworkManager.Singleton;
            if (_subscribed != null) _subscribed.OnServerStarted += SpawnDungeon;
        }

        void OnDestroy()
        {
            if (_subscribed != null) _subscribed.OnServerStarted -= SpawnDungeon;
        }

        void SpawnDungeon()
        {
            if (dungeonPrefab == null) return;
            Instantiate(dungeonPrefab).NetworkObject.Spawn(destroyWithScene: true);
        }
    }
}
