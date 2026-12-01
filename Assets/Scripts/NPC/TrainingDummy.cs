using System.Collections;
using Unity.Netcode;
using UnityEngine;

namespace JohnCross
{
    // Stationary NPC target. On death it may drop a weapon from its loot table, then respawns in place.
    // A starting point for real NPCs: they can reuse Health.Died and WeaponPickup.Spawn the same way.
    [RequireComponent(typeof(Health))]
    public class TrainingDummy : NetworkBehaviour
    {
        [SerializeField] WeaponDefinition[] lootTable;
        [SerializeField, Range(0f, 1f)] float dropChance = 1f;
        [SerializeField] float respawnDelay = 4f;

        Health _health;

        void Awake()
        {
            _health = GetComponent<Health>();
        }

        public override void OnNetworkSpawn()
        {
            if (IsServer) _health.Died += OnDied;
        }

        public override void OnNetworkDespawn()
        {
            if (IsServer) _health.Died -= OnDied;
        }

        void OnDied(Health victim, ulong attackerObjectId)
        {
            if (lootTable != null && lootTable.Length > 0 && Random.value <= dropChance)
            {
                var weapon = lootTable[Random.Range(0, lootTable.Length)];
                WeaponPickup.Spawn(WeaponDatabase.IdOf(weapon), transform.position);
            }
            StartCoroutine(Respawn());
        }

        IEnumerator Respawn()
        {
            yield return new WaitForSeconds(respawnDelay);
            _health.Revive();
        }
    }
}
