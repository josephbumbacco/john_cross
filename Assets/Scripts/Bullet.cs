using Unity.Netcode;
using UnityEngine;

namespace JohnCross
{
    // Server-simulated projectile; position replicates through a server-authoritative NetworkTransform.
    // Speed, damage and lifetime come from the weapon that fired it.
    public class Bullet : NetworkBehaviour
    {
        [SerializeField] float hitRadius = 0.5f;

        ulong _shooterObjectId;
        Vector2 _direction;
        float _speed;
        int _damage;
        float _despawnAt;

        // Server only, before Spawn().
        public void Init(ulong shooterObjectId, Vector2 direction, float speed, int damage, float lifetime)
        {
            _shooterObjectId = shooterObjectId;
            _direction = direction;
            _speed = speed;
            _damage = damage;
            _despawnAt = Time.time + lifetime;
            transform.up = direction;
        }

        public override void OnNetworkSpawn()
        {
            GetComponent<SpriteRenderer>().color = Color.yellow;
        }

        void FixedUpdate()
        {
            if (!IsServer || !IsSpawned) return;

            Vector2 pos = (Vector2)transform.position + _direction * (_speed * Time.fixedDeltaTime);
            transform.position = pos;

            if (Time.time >= _despawnAt || !Dungeon.IsWalkable(pos))
            {
                NetworkObject.Despawn();
                return;
            }

            foreach (var target in Health.All)
            {
                if (target.NetworkObjectId == _shooterObjectId || !target.IsAlive) continue;
                if (((Vector2)target.transform.position - pos).sqrMagnitude > hitRadius * hitRadius) continue;

                target.TakeDamage(_damage, _shooterObjectId);
                NetworkObject.Despawn();
                return;
            }
        }
    }
}
