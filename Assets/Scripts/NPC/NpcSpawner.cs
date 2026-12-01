using Unity.Netcode;
using UnityEngine;

namespace JohnCross
{
    // Spawns NPCs at fixed points when the server starts.
    public class NpcSpawner : MonoBehaviour
    {
        [SerializeField] NetworkObject npcPrefab;
        [SerializeField] Vector2[] spawnPoints = { new Vector2(-8, 4), new Vector2(8, -4), new Vector2(0, 6) };

        NetworkManager _subscribed;

        // Start runs after every Awake, so NetworkManager.Singleton is set by now.
        void Start()
        {
            _subscribed = NetworkManager.Singleton;
            if (_subscribed != null) _subscribed.OnServerStarted += SpawnAll;
        }

        void OnDestroy()
        {
            if (_subscribed != null) _subscribed.OnServerStarted -= SpawnAll;
        }

        void SpawnAll()
        {
            if (npcPrefab == null) return;
            foreach (var point in spawnPoints)
            {
                var npc = Instantiate(npcPrefab, (Vector3)point, Quaternion.identity);
                npc.Spawn(destroyWithScene: true);
            }
        }
    }
}
