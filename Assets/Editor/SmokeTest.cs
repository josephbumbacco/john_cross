using System;
using System.Collections;
using System.Linq;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace JohnCross.EditorTools
{
    // Headless play-mode check of the core loop: hosting, ranged and melee attacks, NPC loot drops,
    // dropping everything on death, respawning with the primary, and ground pickups.
    // Exit code 0 = pass.
    // Run: -batchmode -executeMethod JohnCross.EditorTools.SmokeTest.Run  (no -quit)
    [InitializeOnLoad]
    public static class SmokeTest
    {
        const string ActiveKey = "JohnCross.SmokeTest.Active";
        const double TimeoutSeconds = 120;

        static double _deadline;
        static double _idleSince;
        static bool _subscribed;

        static SmokeTest()
        {
            if (!SessionState.GetBool(ActiveKey, false)) return;
            Subscribe();
            if (!EditorApplication.isPlayingOrWillChangePlaymode) WaitForIdleThenPlay();
        }

        public static void Run()
        {
            EditorSceneManager.OpenScene("Assets/Scenes/Arena.unity");
            SessionState.SetBool(ActiveKey, true);
            Subscribe();
            WaitForIdleThenPlay();
        }

        // Entering play mode is deferred until the Editor is idle: a script reload mid-play
        // wipes Netcode's ILPP message registrations.
        static void WaitForIdleThenPlay()
        {
            _idleSince = -1;
            EditorApplication.update -= EnterWhenIdle;
            EditorApplication.update += EnterWhenIdle;
        }

        static void EnterWhenIdle()
        {
            double now = EditorApplication.timeSinceStartup;
            if (EditorApplication.isCompiling || EditorApplication.isUpdating)
            {
                _idleSince = -1;
                return;
            }
            if (_idleSince < 0) _idleSince = now;
            if (now - _idleSince < 3) return;

            EditorApplication.update -= EnterWhenIdle;
            EditorApplication.EnterPlaymode();
        }

        static void Subscribe()
        {
            if (_subscribed) return;
            _subscribed = true;
            _deadline = EditorApplication.timeSinceStartup + TimeoutSeconds;
            EditorApplication.update += Tick;
        }

        static void Tick()
        {
            if (EditorApplication.timeSinceStartup > _deadline) Finish(false, "timed out");
            if (!EditorApplication.isPlaying || ScenarioRunner.Instance != null) return;

            new GameObject("SmokeTestRunner").AddComponent<ScenarioRunner>();
        }

        internal static void Finish(bool pass, string message)
        {
            EditorApplication.update -= Tick;
            SessionState.EraseBool(ActiveKey);
            if (pass) Debug.Log($"[SmokeTest] PASS: {message}");
            else Debug.LogError($"[SmokeTest] FAIL: {message}");
            EditorApplication.Exit(pass ? 0 : 1);
        }

        class ScenarioRunner : MonoBehaviour
        {
            public static ScenarioRunner Instance;

            void Awake()
            {
                Instance = this;
                StartCoroutine(Scenario());
            }

            static void Check(bool condition, string message)
            {
                if (!condition) throw new Exception(message);
            }

            static void Log(string message) => Debug.Log($"[SmokeTest] {message}");

            static IEnumerator Until(Func<bool> condition, float timeout, string what)
            {
                float end = Time.time + timeout;
                while (!condition())
                {
                    if (Time.time > end) throw new Exception($"timed out waiting for {what}");
                    yield return null;
                }
            }

            IEnumerator Scenario()
            {
                // Run the steps manually so an exception in any step fails the test.
                var steps = Steps();
                while (true)
                {
                    object current;
                    try
                    {
                        if (!steps.MoveNext()) break;
                        current = steps.Current;
                    }
                    catch (Exception e)
                    {
                        Finish(false, e.Message);
                        yield break;
                    }
                    yield return current;
                }
                Finish(true, "all checks passed");
            }

            // Flattens nested IEnumerators so Until() can throw into Scenario's try/catch.
            static IEnumerator Run(IEnumerator inner)
            {
                while (inner.MoveNext()) yield return inner.Current;
            }

            IEnumerator Steps()
            {
                var nm = NetworkManager.Singleton;
                nm.GetComponent<UnityTransport>().SetConnectionData("127.0.0.1", 7777);
                Check(nm.StartHost(), "StartHost failed");

                var wait = Run(Until(() => PlayerController.Local != null && Dungeon.IsReady && Enemy.All.Count > 0
                    && Dungeon.Current.RoomIndexAt(PlayerController.Local.transform.position) == 0, 10, "player in start room and enemies"));
                while (wait.MoveNext()) yield return wait.Current;

                var layout = Dungeon.Current;
                var player = PlayerController.Local;
                var health = player.GetComponent<Health>();
                var inventory = player.GetComponent<PlayerInventory>();
                var combat = player.GetComponent<PlayerCombat>();
                var db = WeaponDatabase.Instance;
                int pistolId = db.weapons.FindIndex(w => w.name == "Pistol");
                int swordId = db.weapons.FindIndex(w => w.name == "Sword");
                Check(pistolId >= 0 && swordId >= 0, "weapon database missing Pistol or Sword");
                Check(db.weapons.Any(w => w.name == "Shotgun"), "weapon database missing Shotgun");
                Check(inventory.Slots.Count == 1 && inventory.Slots[0] == pistolId, "player should start with only the pistol");

                int expectedEnemies = layout.Rooms.Sum(r => r.EnemyCount + (r.HasElite ? 1 : 0));
                int elites = Enemy.All.Count(e => e.IsElite);
                Check(layout.Rooms.Count >= 5, $"expected at least 5 rooms, got {layout.Rooms.Count}");
                Check(layout.StartRoom.EnemyCount == 0 && !layout.StartRoom.HasElite, "start room should be empty");
                Check(elites >= 1, "expected at least one elite");
                Check(Enemy.All.Count == expectedEnemies, $"expected {expectedEnemies} enemies, found {Enemy.All.Count}");
                Log($"Dungeon seed {layout.Seed}: {layout.Rooms.Count} rooms, {Enemy.All.Count} enemies ({elites} elite); player in start room with pistol.");

                // Walls block movement: pushing into a wall for a long time never leaves the floor.
                Vector2 probe = layout.StartRoom.Center;
                for (int i = 0; i < 400; i++) probe = layout.Move(probe, new Vector2(-0.25f, 0.1f), 0.35f);
                Check(layout.IsWalkable(probe, 0.35f), $"movement ended inside a wall at {probe}");
                Log("Walls block movement.");

                // Enemies chase a player in their room, then walk home once the player leaves.
                var guard = Enemy.All.First(e => !e.IsElite);
                Vector2 home = guard.Home;
                var guardRoom = layout.Rooms[layout.RoomIndexAt(home)].Rect;
                var corners = new[]
                {
                    new Vector2(guardRoom.xMin + 1.5f, guardRoom.yMin + 1.5f), new Vector2(guardRoom.xMax - 1.5f, guardRoom.yMin + 1.5f),
                    new Vector2(guardRoom.xMin + 1.5f, guardRoom.yMax - 1.5f), new Vector2(guardRoom.xMax - 1.5f, guardRoom.yMax - 1.5f),
                };
                player.Teleport(corners.OrderByDescending(c => (c - home).sqrMagnitude).First());
                yield return new WaitForSeconds(1f);
                float chased = Vector2.Distance(guard.transform.position, home);
                Check(chased > 0.5f, $"enemy did not chase the player (moved {chased:F2})");

                player.Teleport(layout.StartRoom.Center);
                wait = Run(Until(() => Vector2.Distance(guard.transform.position, home) < 0.2f, 8, "enemy returning home"));
                while (wait.MoveNext()) yield return wait.Current;
                health.Revive();
                Log($"Enemy chased {chased:F1} tiles, then walked back home after the player left.");

                // Ranged attack, aimed across the room so the bullet has space to fly.
                bool leftHalf = player.transform.position.x < layout.StartRoom.Center.x;
                combat.TryAttack(leftHalf ? Vector2.right : Vector2.left);
                wait = Run(Until(() => FindObjectsByType<Bullet>().Length > 0, 2, "bullet"));
                while (wait.MoveNext()) yield return wait.Current;
                Log("Pistol fired a bullet.");

                // Equip a sword and kill a regular enemy with melee.
                Check(inventory.TryAdd(swordId), "could not add sword");
                inventory.Select(1);
                Check(inventory.Equipped == db.weapons[swordId], "sword not equipped");

                var target = Enemy.All.First(e => !e.IsElite);
                Vector2 targetPos = target.transform.position;
                var spot = new[] { Vector2.left, Vector2.right, Vector2.up, Vector2.down }
                    .Select(d => targetPos + d)
                    .FirstOrDefault(p => layout.IsWalkable(p, 0.35f) && layout.RoomIndexAt(p) == layout.RoomIndexAt(targetPos));
                Check(spot != default, "no free tile next to the enemy");
                player.Teleport(spot);
                yield return new WaitForSeconds(0.3f);

                // Aim 50 degrees away from the enemy: only inside the arc if it is wider than 100 degrees.
                var swingArc = player.GetComponentInChildren<SwingArcEffect>();
                Check(swingArc != null, "player prefab has no SwingArcEffect");
                int swings = 0;
                while (target != null && target.Health.IsAlive && swings < 5)
                {
                    Vector2 toTarget = ((Vector2)(target.transform.position - player.transform.position)).normalized;
                    combat.TryAttack(Quaternion.Euler(0, 0, 50f) * toTarget);
                    swings++;
                    yield return null;
                    Check(swingArc.IsPlaying && swingArc.GetComponent<MeshRenderer>().enabled, "swing arc effect not showing");
                    yield return new WaitForSeconds(0.6f);
                }
                Check(swings == 2, $"expected 2 sword swings to kill an enemy, took {swings}");
                wait = Run(Until(() => !Enemy.All.Contains(target), 1, "enemy despawn"));
                while (wait.MoveNext()) yield return wait.Current;
                Check(health.Kills.Value >= 1, "kill was not credited to the player");
                Log("Sword killed an enemy in 2 wide-arc swings with the arc effect showing; kill credited.");

                // Elites always drop exactly one weapon or potion.
                var elite = Enemy.All.First(e => e.IsElite);
                int weaponsBefore = WeaponPickup.All.Count, potionsBefore = HealthPickup.All.Count;
                elite.Health.TakeDamage(100000, player.NetworkObjectId);
                int newWeapons = WeaponPickup.All.Count - weaponsBefore, newPotions = HealthPickup.All.Count - potionsBefore;
                Check(newWeapons + newPotions == 1, $"elite dropped {newWeapons} weapons and {newPotions} potions");
                string eliteLoot = newWeapons == 1 ? WeaponPickup.All.Last().Weapon.displayName : "a health potion";
                Log($"Elite dropped {eliteLoot}.");

                // Potions heal a hurt player. Go back to the (enemy-free) start room first.
                player.Teleport(layout.StartRoom.Center);
                yield return new WaitForSeconds(0.3f);
                health.Revive();
                health.TakeDamage(50, player.NetworkObjectId);
                int hurt = health.Current.Value;
                Check(Enemy.All.Count > 0, "no enemy left to spawn a test potion");
                Enemy.All.First().SpawnPotion(player.transform.position);
                wait = Run(Until(() => health.Current.Value > hurt, 2, "potion heal"));
                while (wait.MoveNext()) yield return wait.Current;
                Log($"Health potion healed {hurt} -> {health.Current.Value}.");

                // Death drops everything.
                int pickupsBefore = WeaponPickup.All.Count;
                health.TakeDamage(1000, elite.NetworkObjectId);
                Check(!health.IsAlive && inventory.Slots.Count == 0, "player should be dead with empty slots");
                Check(WeaponPickup.All.Count == pickupsBefore + 2, $"expected 2 dropped weapons, pickups {pickupsBefore} -> {WeaponPickup.All.Count}");
                Log("Player death dropped pistol and sword.");

                wait = Run(Until(() => health.IsAlive, 5, "player respawn"));
                while (wait.MoveNext()) yield return wait.Current;
                yield return new WaitForSeconds(0.2f);
                Check(inventory.Slots.Count == 1 && inventory.Slots[0] == pistolId, "respawned player should only have the pistol");
                Check(layout.RoomIndexAt(player.transform.position) == 0, "player should respawn in the start room");
                Log("Respawned in the start room with only the pistol.");

                // Walk over a sword to pick it up; walking over a pistol (already held) does nothing.
                var swordPickup = WeaponPickup.All.First(p => p.WeaponId.Value == swordId);
                player.Teleport(swordPickup.transform.position);
                wait = Run(Until(() => inventory.Has(swordId), 3, "sword pickup"));
                while (wait.MoveNext()) yield return wait.Current;

                var pistolPickup = WeaponPickup.All.First(p => p.WeaponId.Value == pistolId);
                player.Teleport(pistolPickup.transform.position);
                yield return new WaitForSeconds(0.5f);
                Check(inventory.Slots.Count == 2 && pistolPickup != null && pistolPickup.IsSpawned, "duplicate pistol should stay on the ground");
                Log("Picked up the sword; duplicate pistol left on the ground.");
            }
        }
    }
}
