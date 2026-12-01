using System.Collections;
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

namespace JohnCross
{
    // Server-driven enemy that guards one room: it chases the nearest living player inside its room
    // and hits them on contact, and walks back to where it spawned once no player is in the room.
    // Elites use the same component with tougher stats and better loot.
    [RequireComponent(typeof(Health))]
    public class Enemy : NetworkBehaviour
    {
        public static readonly List<Enemy> All = new List<Enemy>();

        [SerializeField] bool isElite;
        [SerializeField] float moveSpeed = 3f;
        [SerializeField] float attackRange = 0.9f;
        [SerializeField] float attackCooldown = 1f;
        [SerializeField] int contactDamage = 10;
        [SerializeField] float bodyRadius = 0.35f;

        [Header("Loot (rolled on death: weapon first, then potion)")]
        [SerializeField] WeaponDefinition[] weaponLoot;
        [SerializeField, Range(0f, 1f)] float weaponDropChance;
        [SerializeField, Range(0f, 1f)] float potionDropChance = 0.15f;
        [SerializeField] HealthPickup potionPrefab;

        public bool IsElite => isElite;
        public Health Health { get; private set; }
        public Vector2 Home { get; private set; }

        const float HomeTolerance = 0.1f;

        int _roomIndex = -1;
        float _nextAttack;
        Coroutine _punch;

        void Awake()
        {
            Health = GetComponent<Health>();
        }

        // Server, before Spawn().
        public void Init(int roomIndex) => _roomIndex = roomIndex;

        public override void OnNetworkSpawn()
        {
            All.Add(this);
            if (IsServer)
            {
                Home = transform.position;
                Health.Died += OnDied;
            }
        }

        public override void OnNetworkDespawn()
        {
            All.Remove(this);
            if (IsServer) Health.Died -= OnDied;
        }

        void FixedUpdate()
        {
            if (!IsServer || !IsSpawned || !Health.IsAlive || !Dungeon.IsReady) return;

            Vector2 pos = transform.position;
            var target = FindTarget();
            if (target == null)
            {
                // Nobody in the room: walk back to the spawn point.
                Vector2 toHome = Home - pos;
                if (toHome.magnitude > HomeTolerance)
                    MoveToward(pos, toHome, Mathf.Min(moveSpeed * Time.fixedDeltaTime, toHome.magnitude));
                return;
            }

            Vector2 toTarget = (Vector2)target.transform.position - pos;
            if (toTarget.magnitude > attackRange)
            {
                MoveToward(pos, toTarget, moveSpeed * Time.fixedDeltaTime);
            }
            else if (Time.time >= _nextAttack)
            {
                _nextAttack = Time.time + attackCooldown;
                target.TakeDamage(contactDamage, NetworkObjectId);
                AttackRpc();
            }
        }

        // Steps toward `direction`, sliding along walls and never leaving this enemy's room.
        void MoveToward(Vector2 pos, Vector2 direction, float distance)
        {
            var next = Dungeon.Move(pos, direction.normalized * distance, bodyRadius);
            if (Dungeon.Current.RoomIndexAt(next) == _roomIndex) transform.position = next;
        }

        // Nearest living player standing inside this enemy's room.
        Health FindTarget()
        {
            Health best = null;
            float bestSqr = float.MaxValue;
            foreach (var h in Health.All)
            {
                if (!h.IsPlayer || !h.IsAlive) continue;
                if (Dungeon.Current.RoomIndexAt(h.transform.position) != _roomIndex) continue;
                float sqr = (h.transform.position - transform.position).sqrMagnitude;
                if (sqr < bestSqr) { best = h; bestSqr = sqr; }
            }
            return best;
        }

        void OnDied(Health victim, ulong attackerObjectId)
        {
            DropLoot();
            StartCoroutine(DespawnNextFrame());
        }

        void DropLoot()
        {
            Vector2 pos = transform.position;
            if (weaponLoot != null && weaponLoot.Length > 0 && Random.value < weaponDropChance)
                WeaponPickup.Spawn(WeaponDatabase.IdOf(weaponLoot[Random.Range(0, weaponLoot.Length)]), pos);
            else if (Random.value < potionDropChance)
                SpawnPotion(pos);
        }

        // Server.
        public void SpawnPotion(Vector2 position) => HealthPickup.Spawn(potionPrefab, position);

        // Despawning mid-way through the damage call chain could disturb callers iterating Health.All.
        IEnumerator DespawnNextFrame()
        {
            yield return null;
            if (IsSpawned) NetworkObject.Despawn();
        }

        [Rpc(SendTo.Everyone)]
        void AttackRpc()
        {
            if (_punch != null) StopCoroutine(_punch);
            _punch = StartCoroutine(Punch());
        }

        // Quick scale pulse so attacks read clearly.
        IEnumerator Punch()
        {
            var baseScale = transform.localScale;
            const float duration = 0.15f;
            for (float t = 0f; t < duration; t += Time.deltaTime)
            {
                transform.localScale = baseScale * (1f + 0.25f * Mathf.Sin(t / duration * Mathf.PI));
                yield return null;
            }
            transform.localScale = baseScale;
            _punch = null;
        }
    }
}
