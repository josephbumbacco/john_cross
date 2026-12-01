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

                var wait = Run(Until(() => PlayerController.Local != null && Health.All.Count(h => !h.IsPlayer) == 3, 10, "player and 3 NPCs"));
                while (wait.MoveNext()) yield return wait.Current;

                var player = PlayerController.Local;
                var health = player.GetComponent<Health>();
                var inventory = player.GetComponent<PlayerInventory>();
                var combat = player.GetComponent<PlayerCombat>();
                var db = WeaponDatabase.Instance;
                int pistolId = db.weapons.FindIndex(w => w.name == "Pistol");
                int swordId = db.weapons.FindIndex(w => w.name == "Sword");
                Check(pistolId >= 0 && swordId >= 0, "weapon database missing Pistol or Sword");
                Check(inventory.Slots.Count == 1 && inventory.Slots[0] == pistolId, "player should start with only the pistol");
                Log("Spawned with pistol; 3 training dummies present.");

                // Ranged attack.
                combat.TryAttack(Vector2.right);
                wait = Run(Until(() => FindObjectsByType<Bullet>().Length > 0, 2, "bullet"));
                while (wait.MoveNext()) yield return wait.Current;
                Log("Pistol fired a bullet.");

                // Equip a sword and kill a dummy with melee.
                Check(inventory.TryAdd(swordId), "could not add sword");
                inventory.Select(1);
                Check(inventory.Equipped == db.weapons[swordId], "sword not equipped");

                var dummy = Health.All.First(h => !h.IsPlayer && h.Current.Value == h.Max);
                player.Teleport((Vector2)dummy.transform.position + Vector2.left);
                yield return new WaitForSeconds(0.3f);

                // Aim 50 degrees away from the dummy: only inside the arc if it is wider than 100 degrees.
                var swingArc = player.GetComponentInChildren<SwingArcEffect>();
                Check(swingArc != null, "player prefab has no SwingArcEffect");
                int swings = 0;
                while (dummy.IsAlive && swings < 5)
                {
                    Vector2 toDummy = ((Vector2)(dummy.transform.position - player.transform.position)).normalized;
                    combat.TryAttack(Quaternion.Euler(0, 0, 50f) * toDummy);
                    swings++;
                    yield return null;
                    Check(swingArc.IsPlaying && swingArc.GetComponent<MeshRenderer>().enabled, "swing arc effect not showing");
                    yield return new WaitForSeconds(0.6f);
                }
                Check(!dummy.IsAlive, $"dummy still alive after {swings} sword swings (hp {dummy.Current.Value})");
                Check(swings == 3, $"expected 3 sword swings to kill a dummy, took {swings}");
                Check(WeaponPickup.All.Any(p => p.WeaponId.Value == swordId), "dummy did not drop a sword");
                Log("Sword killed a dummy in 3 wide-arc swings (50 degrees off aim) with the arc effect showing; dummy dropped a sword.");

                // Death drops everything.
                int pickupsBefore = WeaponPickup.All.Count;
                health.TakeDamage(1000, dummy.NetworkObjectId);
                Check(!health.IsAlive && inventory.Slots.Count == 0, "player should be dead with empty slots");
                Check(WeaponPickup.All.Count == pickupsBefore + 2, $"expected 2 dropped weapons, pickups {pickupsBefore} -> {WeaponPickup.All.Count}");
                Log("Player death dropped pistol and sword.");

                wait = Run(Until(() => health.IsAlive, 5, "player respawn"));
                while (wait.MoveNext()) yield return wait.Current;
                Check(inventory.Slots.Count == 1 && inventory.Slots[0] == pistolId, "respawned player should only have the pistol");
                Log("Respawned with only the pistol.");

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
