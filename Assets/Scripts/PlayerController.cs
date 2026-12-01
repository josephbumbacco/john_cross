using System.Collections;
using Unity.Netcode;
using Unity.Netcode.Components;
using UnityEngine;
using UnityEngine.InputSystem;

namespace JohnCross
{
    // Top-down movement, aiming and input. The owning client moves its own player (owner-authoritative
    // NetworkTransform); attacks and weapon switching go through PlayerCombat / PlayerInventory.
    // On death the server drops the player's weapons and respawns them with their primary.
    [RequireComponent(typeof(NetworkTransform), typeof(Health), typeof(PlayerInventory))]
    [RequireComponent(typeof(PlayerCombat))]
    public class PlayerController : NetworkBehaviour
    {
        public static PlayerController Local { get; private set; }

        [SerializeField] float moveSpeed = 7f;
        [SerializeField] float bodyRadius = 0.35f;
        [SerializeField] float respawnDelay = 2f;

        InputAction _move;
        InputAction _fire;
        InputAction _nextWeapon;
        InputAction _prevWeapon;
        InputAction _interact;
        NetworkTransform _netTransform;
        Health _health;
        PlayerInventory _inventory;
        PlayerCombat _combat;

        void Awake()
        {
            _netTransform = GetComponent<NetworkTransform>();
            _health = GetComponent<Health>();
            _inventory = GetComponent<PlayerInventory>();
            _combat = GetComponent<PlayerCombat>();
        }

        public override void OnNetworkSpawn()
        {
            GetComponent<SpriteRenderer>().color = ColorFor(OwnerClientId);
            if (IsServer) _health.Died += OnDied;

            if (!IsOwner) return;

            Local = this;
            _move = new InputAction("Move", InputActionType.Value);
            _move.AddCompositeBinding("2DVector")
                .With("Up", "<Keyboard>/w").With("Down", "<Keyboard>/s")
                .With("Left", "<Keyboard>/a").With("Right", "<Keyboard>/d");
            _move.AddCompositeBinding("2DVector")
                .With("Up", "<Keyboard>/upArrow").With("Down", "<Keyboard>/downArrow")
                .With("Left", "<Keyboard>/leftArrow").With("Right", "<Keyboard>/rightArrow");
            _move.AddBinding("<Gamepad>/leftStick");
            _fire = new InputAction("Fire", InputActionType.Button);
            _fire.AddBinding("<Mouse>/leftButton");
            _fire.AddBinding("<Gamepad>/rightTrigger");
            _nextWeapon = new InputAction("NextWeapon", InputActionType.Button, "<Gamepad>/rightShoulder");
            _prevWeapon = new InputAction("PrevWeapon", InputActionType.Button, "<Gamepad>/leftShoulder");
            _interact = new InputAction("Interact", InputActionType.Button, "<Keyboard>/e");
            _interact.AddBinding("<Gamepad>/buttonWest");
            foreach (var action in new[] { _move, _fire, _nextWeapon, _prevWeapon, _interact })
                action.Enable();

            StartCoroutine(TeleportToStartWhenDungeonReady());
        }

        // The dungeon may arrive just after the player on clients.
        IEnumerator TeleportToStartWhenDungeonReady()
        {
            while (!Dungeon.IsReady) yield return null;
            Teleport(Dungeon.RandomSpawnPoint());
        }

        public override void OnNetworkDespawn()
        {
            if (IsServer) _health.Died -= OnDied;
            if (Local == this) Local = null;
            _move?.Dispose();
            _fire?.Dispose();
            _nextWeapon?.Dispose();
            _prevWeapon?.Dispose();
            _interact?.Dispose();
        }

        void Update()
        {
            if (!IsSpawned || !IsOwner) return;

            Vector2 input = Vector2.ClampMagnitude(_move.ReadValue<Vector2>(), 1f);
            if (input.sqrMagnitude > 0f && Dungeon.IsReady)
                transform.position = Dungeon.Move(transform.position, input * (moveSpeed * Time.deltaTime), bodyRadius);

            Vector2 aim = AimDirection();
            if (aim.sqrMagnitude > 0.001f)
                transform.up = aim;

            if (_fire.IsPressed())
                _combat.TryAttack(transform.up);

            HandleWeaponSwitching();
            if (_interact.WasPressedThisFrame())
                _inventory.InteractRpc();
        }

        void HandleWeaponSwitching()
        {
            var keyboard = Keyboard.current;
            if (keyboard != null)
            {
                if (keyboard.digit1Key.wasPressedThisFrame) _inventory.Select(0);
                if (keyboard.digit2Key.wasPressedThisFrame) _inventory.Select(1);
                if (keyboard.digit3Key.wasPressedThisFrame) _inventory.Select(2);
            }

            float scroll = Mouse.current != null ? Mouse.current.scroll.ReadValue().y : 0f;
            if (scroll > 0.1f || _nextWeapon.WasPressedThisFrame()) _inventory.Cycle(1);
            if (scroll < -0.1f || _prevWeapon.WasPressedThisFrame()) _inventory.Cycle(-1);
        }

        Vector2 AimDirection()
        {
            var pad = Gamepad.current;
            if (pad != null && pad.rightStick.ReadValue().sqrMagnitude > 0.1f)
                return pad.rightStick.ReadValue().normalized;

            var mouse = Mouse.current;
            var cam = Camera.main;
            if (mouse == null || cam == null) return Vector2.zero;
            Vector2 world = cam.ScreenToWorldPoint(mouse.position.ReadValue());
            return (world - (Vector2)transform.position).normalized;
        }

        // Server.
        void OnDied(Health victim, ulong attackerObjectId)
        {
            _inventory.DropAll();
            StartCoroutine(Respawn());
        }

        IEnumerator Respawn()
        {
            yield return new WaitForSeconds(respawnDelay);
            RespawnRpc(Dungeon.RandomSpawnPoint());
            _inventory.ResetToPrimary();
            _health.Revive();
        }

        [Rpc(SendTo.Owner)]
        void RespawnRpc(Vector2 position)
        {
            Teleport(position);
        }

        // Called on the owner only; the owner is the NetworkTransform authority.
        public void Teleport(Vector2 position)
        {
            _netTransform.Teleport(position, transform.rotation, transform.localScale);
        }

        public static Color ColorFor(ulong clientId)
        {
            float hue = (clientId * 0.618034f) % 1f;
            return Color.HSVToRGB(hue, 0.65f, 1f);
        }
    }
}
