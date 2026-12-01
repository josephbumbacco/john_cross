using System.IO;
using System.Linq;
using JohnCross;
using Unity.Netcode;
using Unity.Netcode.Components;
using Unity.Netcode.Transports.UTP;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace JohnCross.EditorTools
{
    // Generates the placeholder sprites, weapon assets, prefabs and the game scene. The dungeon itself
    // is generated at runtime from a seed (see DungeonManager).
    // Sprites, prefabs and the scene are overwritten on each run; weapon assets are created once and
    // then left alone so tuning in the Inspector survives. Menu: Tools > john_cross > Build Arena.
    // Headless: -batchmode -quit -executeMethod JohnCross.EditorTools.ArenaBuilder.BuildAll
    public static class ArenaBuilder
    {
        const string ArtDir = "Assets/Art";
        const string PrefabDir = "Assets/Prefabs";
        const string WeaponDir = "Assets/Weapons";
        const string ResourcesDir = "Assets/Resources";
        const string DatabasePath = ResourcesDir + "/WeaponDatabase.asset";
        const string ScenePath = "Assets/Scenes/Arena.unity";
        const string PrefabsListPath = "Assets/DefaultNetworkPrefabs.asset";
        const int PixelsPerUnit = 32;

        static readonly Vector2 Center = new Vector2(0.5f, 0.5f);
        static readonly Vector2 BottomCenter = new Vector2(0.5f, 0f);

        [MenuItem("Tools/john_cross/Build Arena")]
        public static void BuildAll()
        {
            foreach (var dir in new[] { ArtDir, PrefabDir, WeaponDir, ResourcesDir })
                Directory.CreateDirectory(dir);

            var square = MakeSprite("Square", 32, 32, Center, (x, y, w, h) => true);
            var circle = MakeSprite("Circle", 32, 32, Center, (x, y, w, h) =>
                new Vector2(x - 15.5f, y - 15.5f).sqrMagnitude <= 16f * 16f);
            var ship = MakeSprite("Ship", 32, 32, Center, (x, y, w, h) =>
            {
                // Upward-pointing triangle.
                float fy = y / (float)(h - 1);
                float halfWidth = (1f - fy) * 0.5f;
                return Mathf.Abs(x / (float)(w - 1) - 0.5f) <= halfWidth;
            });
            var pistolSprite = MakeSprite("Pistol", 6, 12, BottomCenter, (x, y, w, h) => y < 4 ? x < 3 : true);
            var shotgunSprite = MakeSprite("Shotgun", 8, 16, BottomCenter, (x, y, w, h) =>
                y < 5 ? x >= 2 && x <= 5 : (x <= 2 || x >= 5)); // stock, then two barrels
            var swordSprite = MakeSprite("Sword", 9, 30, BottomCenter, (x, y, w, h) =>
            {
                if (y < 5) return x == 4;                    // grip
                if (y < 7) return true;                      // crossguard
                return x >= 3 && x <= 5 && (y < 29 || x == 4); // blade with a point
            });
            var potionSprite = MakeSprite("Potion", 12, 14, Center, (x, y, w, h) =>
            {
                if (y >= 10) return x >= 4 && x <= 7;                            // neck
                return new Vector2(x - 5.5f, y - 5f).sqrMagnitude <= 5.5f * 5.5f; // flask
            });

            var pistol = LoadOrCreateWeapon("Pistol", w =>
            {
                w.kind = WeaponDefinition.WeaponKind.Ranged;
                w.cooldown = 0.25f;
                w.damage = 20;
                w.projectileSpeed = 18f;
                w.projectileLifetime = 1.5f;
                w.holdOffset = new Vector2(0.3f, 0.3f);
                w.tint = new Color(0.8f, 0.8f, 0.85f);
            });
            var sword = LoadOrCreateWeapon("Sword", w =>
            {
                w.kind = WeaponDefinition.WeaponKind.Melee;
                w.cooldown = 0.5f;
                w.damage = 45;
                w.range = 1.6f;
                w.arcAngle = 120f;
                w.swingDuration = 0.1f;
                w.holdOffset = new Vector2(0.35f, 0.15f);
                w.tint = new Color(0.75f, 0.9f, 1f);
            });
            var shotgun = LoadOrCreateWeapon("Shotgun", w =>
            {
                w.kind = WeaponDefinition.WeaponKind.Ranged;
                w.cooldown = 0.7f;
                w.damage = 12;
                w.projectilesPerShot = 5;
                w.spreadAngle = 30f;
                w.projectileSpeed = 16f;
                w.projectileLifetime = 0.45f;
                w.holdOffset = new Vector2(0.3f, 0.25f);
                w.tint = new Color(0.85f, 0.6f, 0.4f);
            });
            AssignSpriteIfMissing(pistol, pistolSprite);
            AssignSpriteIfMissing(sword, swordSprite);
            AssignSpriteIfMissing(shotgun, shotgunSprite);

            var bullet = BuildBulletPrefab(square);
            var pickup = BuildPickupPrefab();
            var database = BuildDatabase(pickup, pistol, sword, shotgun);
            var potion = BuildPotionPrefab(potionSprite);
            var enemy = BuildEnemyPrefab("Enemy", circle, new Color(0.85f, 0.25f, 0.25f), 0.8f, 60, false, potion, e =>
            {
                e.FindProperty("moveSpeed").floatValue = 3f;
                e.FindProperty("attackRange").floatValue = 0.9f;
                e.FindProperty("attackCooldown").floatValue = 1f;
                e.FindProperty("contactDamage").intValue = 10;
                e.FindProperty("bodyRadius").floatValue = 0.35f;
                e.FindProperty("weaponDropChance").floatValue = 0f;
                e.FindProperty("potionDropChance").floatValue = 0.15f;
            });
            var elite = BuildEnemyPrefab("EliteEnemy", circle, new Color(1f, 0.75f, 0.2f), 1.5f, 300, true, potion, e =>
            {
                e.FindProperty("moveSpeed").floatValue = 2.4f;
                e.FindProperty("attackRange").floatValue = 1.3f;
                e.FindProperty("attackCooldown").floatValue = 1.2f;
                e.FindProperty("contactDamage").intValue = 20;
                e.FindProperty("bodyRadius").floatValue = 0.6f;
                // Always drops something: a weapon 60% of the time, otherwise a potion.
                var loot = e.FindProperty("weaponLoot");
                loot.arraySize = 2;
                loot.GetArrayElementAtIndex(0).objectReferenceValue = sword;
                loot.GetArrayElementAtIndex(1).objectReferenceValue = shotgun;
                e.FindProperty("weaponDropChance").floatValue = 0.6f;
                e.FindProperty("potionDropChance").floatValue = 1f;
            });
            var dungeon = BuildDungeonPrefab(square, enemy, elite);
            var player = BuildPlayerPrefab(ship, bullet, pistol);
            RegisterNetworkPrefabs(bullet.gameObject, pickup.gameObject, potion.gameObject,
                enemy.gameObject, elite.gameObject, dungeon.gameObject);
            BuildScene(player, dungeon);

            AssetDatabase.SaveAssets();
            Debug.Log($"[ArenaBuilder] Built with {database.weapons.Count} weapons.");
        }

        static Sprite MakeSprite(string name, int width, int height, Vector2 pivot, System.Func<int, int, int, int, bool> filled)
        {
            string path = $"{ArtDir}/{name}.png";
            var tex = new Texture2D(width, height, TextureFormat.RGBA32, false);
            for (int y = 0; y < height; y++)
                for (int x = 0; x < width; x++)
                    tex.SetPixel(x, y, filled(x, y, width, height) ? Color.white : Color.clear);
            File.WriteAllBytes(path, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);

            AssetDatabase.ImportAsset(path);
            var importer = (TextureImporter)AssetImporter.GetAtPath(path);
            importer.textureType = TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Single;
            importer.spritePixelsPerUnit = PixelsPerUnit;
            importer.filterMode = FilterMode.Point;
            importer.textureCompression = TextureImporterCompression.Uncompressed;
            var settings = new TextureImporterSettings();
            importer.ReadTextureSettings(settings);
            settings.spriteAlignment = (int)SpriteAlignment.Custom;
            settings.spritePivot = pivot;
            importer.SetTextureSettings(settings);
            importer.SaveAndReimport();
            return AssetDatabase.LoadAssetAtPath<Sprite>(path);
        }

        static WeaponDefinition LoadOrCreateWeapon(string name, System.Action<WeaponDefinition> defaults)
        {
            string path = $"{WeaponDir}/{name}.asset";
            var weapon = AssetDatabase.LoadAssetAtPath<WeaponDefinition>(path);
            if (weapon != null) return weapon;

            weapon = ScriptableObject.CreateInstance<WeaponDefinition>();
            weapon.displayName = name;
            defaults(weapon);
            AssetDatabase.CreateAsset(weapon, path);
            return weapon;
        }

        static void AssignSpriteIfMissing(WeaponDefinition weapon, Sprite sprite)
        {
            if (weapon.sprite == null) weapon.sprite = sprite;
            EditorUtility.SetDirty(weapon);
        }

        static WeaponDatabase BuildDatabase(WeaponPickup pickup, params WeaponDefinition[] weapons)
        {
            var db = AssetDatabase.LoadAssetAtPath<WeaponDatabase>(DatabasePath);
            if (db == null)
            {
                db = ScriptableObject.CreateInstance<WeaponDatabase>();
                AssetDatabase.CreateAsset(db, DatabasePath);
            }
            // Append only: ids are list indices and must stay stable.
            foreach (var w in weapons)
                if (!db.weapons.Contains(w)) db.weapons.Add(w);
            db.pickupPrefab = pickup;
            EditorUtility.SetDirty(db);
            return db;
        }

        static Bullet BuildBulletPrefab(Sprite sprite)
        {
            var go = new GameObject("Bullet");
            go.transform.localScale = new Vector3(0.25f, 0.5f, 1f);
            go.AddComponent<SpriteRenderer>().sprite = sprite;
            go.AddComponent<NetworkObject>();
            var nt = go.AddComponent<NetworkTransform>();
            nt.AuthorityMode = NetworkTransform.AuthorityModes.Server;
            Make2D(nt);
            go.AddComponent<Bullet>();
            return SavePrefab(go, "Bullet").GetComponent<Bullet>();
        }

        static WeaponPickup BuildPickupPrefab()
        {
            var go = new GameObject("WeaponPickup");
            var sr = go.AddComponent<SpriteRenderer>();
            sr.sortingOrder = -1;
            go.AddComponent<NetworkObject>();
            go.AddComponent<WeaponPickup>();
            return SavePrefab(go, "WeaponPickup").GetComponent<WeaponPickup>();
        }

        static HealthPickup BuildPotionPrefab(Sprite sprite)
        {
            var go = new GameObject("HealthPotion");
            var sr = go.AddComponent<SpriteRenderer>();
            sr.sprite = sprite;
            sr.color = new Color(0.95f, 0.25f, 0.35f);
            sr.sortingOrder = -1;
            go.AddComponent<NetworkObject>();
            go.AddComponent<HealthPickup>();
            return SavePrefab(go, "HealthPotion").GetComponent<HealthPickup>();
        }

        static Enemy BuildEnemyPrefab(string name, Sprite sprite, Color color, float scale, int maxHealth, bool elite,
            HealthPickup potion, System.Action<SerializedObject> configure)
        {
            var go = new GameObject(name);
            go.transform.localScale = new Vector3(scale, scale, 1f);
            var sr = go.AddComponent<SpriteRenderer>();
            sr.sprite = sprite;
            sr.color = color;
            go.AddComponent<NetworkObject>();
            var nt = go.AddComponent<NetworkTransform>();
            nt.AuthorityMode = NetworkTransform.AuthorityModes.Server;
            Make2D(nt);

            var health = go.AddComponent<Health>();
            var healthSo = new SerializedObject(health);
            healthSo.FindProperty("maxHealth").intValue = maxHealth;
            healthSo.ApplyModifiedPropertiesWithoutUndo();

            var enemy = go.AddComponent<Enemy>();
            var so = new SerializedObject(enemy);
            so.FindProperty("isElite").boolValue = elite;
            so.FindProperty("potionPrefab").objectReferenceValue = potion;
            configure(so);
            so.ApplyModifiedPropertiesWithoutUndo();
            return SavePrefab(go, name).GetComponent<Enemy>();
        }

        static DungeonManager BuildDungeonPrefab(Sprite tileSprite, Enemy enemy, Enemy elite)
        {
            var go = new GameObject("Dungeon");
            go.AddComponent<NetworkObject>();
            var dungeon = go.AddComponent<DungeonManager>();
            var so = new SerializedObject(dungeon);
            so.FindProperty("tileSprite").objectReferenceValue = tileSprite;
            so.FindProperty("tileMaterial").objectReferenceValue = LoadOrCreateUnlitMaterial("Tiles");
            so.FindProperty("enemyPrefab").objectReferenceValue = enemy;
            so.FindProperty("elitePrefab").objectReferenceValue = elite;
            so.ApplyModifiedPropertiesWithoutUndo();
            return SavePrefab(go, "Dungeon").GetComponent<DungeonManager>();
        }

        static GameObject BuildPlayerPrefab(Sprite sprite, Bullet bullet, WeaponDefinition primary)
        {
            var go = new GameObject("Player");
            var sr = go.AddComponent<SpriteRenderer>();
            sr.sprite = sprite;
            sr.sortingOrder = 1;

            var held = new GameObject("Weapon");
            held.transform.SetParent(go.transform, false);
            var heldRenderer = held.AddComponent<SpriteRenderer>();
            heldRenderer.sortingOrder = 2;

            var arcGo = new GameObject("SwingArc");
            arcGo.transform.SetParent(go.transform, false);
            arcGo.AddComponent<MeshFilter>();
            var arcRenderer = arcGo.AddComponent<MeshRenderer>();
            arcRenderer.sharedMaterial = LoadOrCreateUnlitMaterial("SwingArc");
            arcRenderer.sortingOrder = 3;
            arcRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            arcRenderer.receiveShadows = false;
            var swingArc = arcGo.AddComponent<SwingArcEffect>();

            go.AddComponent<NetworkObject>();
            var nt = go.AddComponent<NetworkTransform>();
            nt.AuthorityMode = NetworkTransform.AuthorityModes.Owner;
            Make2D(nt);
            go.AddComponent<Health>();

            var inventory = go.AddComponent<PlayerInventory>();
            var invSo = new SerializedObject(inventory);
            invSo.FindProperty("primaryWeapon").objectReferenceValue = primary;
            invSo.ApplyModifiedPropertiesWithoutUndo();

            var combat = go.AddComponent<PlayerCombat>();
            var combatSo = new SerializedObject(combat);
            combatSo.FindProperty("bulletPrefab").objectReferenceValue = bullet;
            combatSo.FindProperty("weaponRenderer").objectReferenceValue = heldRenderer;
            combatSo.FindProperty("swingArc").objectReferenceValue = swingArc;
            combatSo.ApplyModifiedPropertiesWithoutUndo();

            go.AddComponent<PlayerController>();
            return SavePrefab(go, "Player");
        }

        // Unlit sprite material that tints by vertex colour (used by generated meshes and tilemaps).
        static Material LoadOrCreateUnlitMaterial(string name)
        {
            string path = $"{ArtDir}/{name}.mat";
            var material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material != null) return material;

            material = new Material(Shader.Find("Universal Render Pipeline/2D/Sprite-Unlit-Default"));
            AssetDatabase.CreateAsset(material, path);
            return material;
        }

        static void Make2D(NetworkTransform nt)
        {
            nt.SyncPositionZ = false;
            nt.SyncRotAngleX = false;
            nt.SyncRotAngleY = false;
            nt.SyncScaleX = nt.SyncScaleY = nt.SyncScaleZ = false;
        }

        static GameObject SavePrefab(GameObject go, string name)
        {
            var prefab = PrefabUtility.SaveAsPrefabAsset(go, $"{PrefabDir}/{name}.prefab");
            Object.DestroyImmediate(go);
            return prefab;
        }

        static void RegisterNetworkPrefabs(params GameObject[] prefabs)
        {
            var list = AssetDatabase.LoadAssetAtPath<NetworkPrefabsList>(PrefabsListPath);
            if (list == null)
            {
                list = ScriptableObject.CreateInstance<NetworkPrefabsList>();
                AssetDatabase.CreateAsset(list, PrefabsListPath);
            }
            // Drop entries whose prefab was deleted.
            foreach (var stale in list.PrefabList.Where(p => p.Prefab == null).ToList())
                list.Remove(stale);
            foreach (var prefab in prefabs)
                if (!list.Contains(prefab))
                    list.Add(new NetworkPrefab { Prefab = prefab });
            EditorUtility.SetDirty(list);
        }

        static void BuildScene(GameObject player, DungeonManager dungeon)
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            var camGo = new GameObject("Main Camera") { tag = "MainCamera" };
            camGo.transform.position = new Vector3(DungeonLayout.Width / 2f, DungeonLayout.Height / 2f, -10);
            var cam = camGo.AddComponent<Camera>();
            cam.orthographic = true;
            cam.orthographicSize = 6f;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.04f, 0.04f, 0.06f);
            camGo.AddComponent<UniversalAdditionalCameraData>();
            camGo.AddComponent<CameraFollow>();

            var light = new GameObject("Global Light 2D").AddComponent<Light2D>();
            light.lightType = Light2D.LightType.Global;

            var nmGo = new GameObject("NetworkManager");
            var nm = nmGo.AddComponent<NetworkManager>();
            var transport = nmGo.AddComponent<UnityTransport>();
            nm.NetworkConfig = new NetworkConfig
            {
                NetworkTransport = transport,
                PlayerPrefab = player,
                EnableSceneManagement = true,
            };
            nm.NetworkConfig.Prefabs.NetworkPrefabsLists.Add(AssetDatabase.LoadAssetAtPath<NetworkPrefabsList>(PrefabsListPath));

            var game = new GameObject("Game");
            game.AddComponent<SessionManager>();
            game.AddComponent<GameUI>();
            var spawner = game.AddComponent<DungeonSpawner>();
            var spawnerSo = new SerializedObject(spawner);
            spawnerSo.FindProperty("dungeonPrefab").objectReferenceValue = dungeon;
            spawnerSo.ApplyModifiedPropertiesWithoutUndo();

            EditorSceneManager.SaveScene(scene, ScenePath);
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };
        }
    }
}
