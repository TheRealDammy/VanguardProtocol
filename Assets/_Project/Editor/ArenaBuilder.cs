using System.Linq;
using Unity.AI.Navigation;
using Unity.Cinemachine;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.UIElements;
using VanguardProtocol.AbilitySystem;
using VanguardProtocol.AbilitySystem.Abilities;
using VanguardProtocol.AI.Director;
using VanguardProtocol.AI.Squads;
using VanguardProtocol.AI.Tactics;
using VanguardProtocol.Characters;
using VanguardProtocol.Combat;
using VanguardProtocol.Systems;
using VanguardProtocol.Systems.Telemetry;
using VanguardProtocol.UI;

namespace VanguardProtocol.EditorTools
{
    /// <summary>
    /// Vanguard Protocol > Build Test Arena: generates a playable greybox of the GDD 2.3 map
    /// (Flank Corridor, Central Plaza, High Ground), every match system, the player rig and the
    /// HUD, then saves it and adds it to Build Settings. AI are spawned at runtime by the
    /// MatchBootstrapper, so the scene contains no AI at all.
    /// </summary>
    public static class ArenaBuilder
    {
        private const string ScenePath = "Assets/Scenes/TestArena.unity";
        private const float ArenaHalfWidth = 30f;
        private const float ArenaHalfLength = 40f;

        private static readonly Color FloorColour = new Color(0.32f, 0.34f, 0.36f);
        private static readonly Color WallColour = new Color(0.22f, 0.23f, 0.25f);
        private static readonly Color CoverColour = new Color(0.55f, 0.5f, 0.42f);
        private static readonly Color DestructibleColour = new Color(0.7f, 0.45f, 0.3f);
        private static readonly Color HighGroundColour = new Color(0.4f, 0.46f, 0.4f);

        [MenuItem("Vanguard Protocol/Build Test Arena")]
        public static void Build()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;

            var scene = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);

            var arena = new GameObject("Arena").transform;
            BuildGeometry(arena);
            BuildZones(arena);
            BuildSpawns();
            BuildNavigation(arena.gameObject);
            BuildSystems();
            var player = BuildPlayer();
            BuildCamera(player);
            BuildHud(player);

            EditorSceneManager.MarkSceneDirty(scene);
            if (!AssetDatabase.IsValidFolder("Assets/Scenes")) AssetDatabase.CreateFolder("Assets", "Scenes");
            EditorSceneManager.SaveScene(scene, ScenePath);
            AddToBuildSettings(ScenePath);

            Debug.Log($"[ArenaBuilder] Test arena saved to {ScenePath}. Press Play: pick a loadout, then deploy.");
        }

        // ------------------------------------------------------------------ Geometry (GDD 2.3)

        private static void BuildGeometry(Transform root)
        {
            Box(root, "Floor", new Vector3(0f, -0.5f, 0f), new Vector3(ArenaHalfWidth * 2f, 1f, ArenaHalfLength * 2f), FloorColour);

            // Perimeter
            Box(root, "Wall_N", new Vector3(0f, 2f, ArenaHalfLength), new Vector3(ArenaHalfWidth * 2f, 4f, 1f), WallColour);
            Box(root, "Wall_S", new Vector3(0f, 2f, -ArenaHalfLength), new Vector3(ArenaHalfWidth * 2f, 4f, 1f), WallColour);
            Box(root, "Wall_E", new Vector3(ArenaHalfWidth, 2f, 0f), new Vector3(1f, 4f, ArenaHalfLength * 2f), WallColour);
            Box(root, "Wall_W", new Vector3(-ArenaHalfWidth, 2f, 0f), new Vector3(1f, 4f, ArenaHalfLength * 2f), WallColour);

            // Zone A: Flank Corridor (west). A long wall separates it from the plaza, with gaps.
            Box(root, "Corridor_Wall_1", new Vector3(-14f, 2f, -16f), new Vector3(1f, 4f, 12f), WallColour);
            Box(root, "Corridor_Wall_2", new Vector3(-14f, 2f, 0f), new Vector3(1f, 4f, 10f), WallColour);
            Box(root, "Corridor_Wall_3", new Vector3(-14f, 2f, 16f), new Vector3(1f, 4f, 12f), WallColour);
            for (int i = 0; i < 6; i++)
            {
                float z = -22f + i * 9f;
                float x = i % 2 == 0 ? -24f : -19f;
                Cover(root, $"Corridor_Cover_{i}", new Vector3(x, 0.6f, z), new Vector3(2.5f, 1.2f, 1f), 1f, false);
            }

            // Zone B: Central Plaza. Open, a few low walls, some destructible.
            Cover(root, "Plaza_Cover_Centre", new Vector3(0f, 0.6f, 0f), new Vector3(4f, 1.2f, 1f), 0.9f, false);
            Cover(root, "Plaza_Cover_BlueL", new Vector3(-6f, 0.6f, -9f), new Vector3(3f, 1.2f, 1f), 0.8f, true);
            Cover(root, "Plaza_Cover_BlueR", new Vector3(6f, 0.6f, -9f), new Vector3(3f, 1.2f, 1f), 0.8f, true);
            Cover(root, "Plaza_Cover_RedL", new Vector3(-6f, 0.6f, 9f), new Vector3(3f, 1.2f, 1f), 0.8f, true);
            Cover(root, "Plaza_Cover_RedR", new Vector3(6f, 0.6f, 9f), new Vector3(3f, 1.2f, 1f), 0.8f, true);
            Cover(root, "Plaza_Pillar_W", new Vector3(-9f, 1.5f, 0f), new Vector3(1.5f, 3f, 1.5f), 1f, false);
            Cover(root, "Plaza_Pillar_E", new Vector3(9f, 1.5f, 0f), new Vector3(1.5f, 3f, 1.5f), 1f, false);

            // Zone C: High Ground (east). Raised platform with a ramp from each side.
            Box(root, "HighGround_Platform", new Vector3(21f, 1.5f, 0f), new Vector3(12f, 3f, 20f), HighGroundColour);
            Ramp(root, "HighGround_Ramp_Blue", new Vector3(21f, 0f, -10f), -1f);
            Ramp(root, "HighGround_Ramp_Red", new Vector3(21f, 0f, 10f), 1f);
            Cover(root, "HighGround_Parapet_W", new Vector3(15.5f, 3.6f, 0f), new Vector3(0.8f, 1.2f, 8f), 0.9f, false);
            Cover(root, "HighGround_Crate_N", new Vector3(23f, 3.6f, 5f), new Vector3(1.5f, 1.2f, 1.5f), 0.8f, true);
            Cover(root, "HighGround_Crate_S", new Vector3(23f, 3.6f, -5f), new Vector3(1.5f, 1.2f, 1.5f), 0.8f, true);

            // Spawn shelters
            Cover(root, "Blue_Shelter", new Vector3(0f, 0.75f, -29f), new Vector3(8f, 1.5f, 1f), 1f, false);
            Cover(root, "Red_Shelter", new Vector3(0f, 0.75f, 29f), new Vector3(8f, 1.5f, 1f), 1f, false);
        }

        /// <summary>A 20° ramp rising from ground level to the 3m platform edge at <paramref name="platformEdge"/>.</summary>
        private static void Ramp(Transform root, string name, Vector3 platformEdge, float outwardZ)
        {
            const float height = 3f;
            const float angle = 20f;
            float run = height / Mathf.Tan(angle * Mathf.Deg2Rad);
            float length = height / Mathf.Sin(angle * Mathf.Deg2Rad);

            var ramp = Box(root, name, platformEdge + new Vector3(0f, height * 0.5f - 0.2f, outwardZ * run * 0.5f), new Vector3(5f, 0.4f, length), HighGroundColour);
            // Tilt so the end touching the platform is high
            ramp.transform.rotation = Quaternion.Euler(outwardZ * angle, 0f, 0f);
        }

        private static void BuildZones(Transform root)
        {
            Zone(root, MapZone.FlankCorridor, new Vector3(-22f, 2f, 0f), new Vector3(15f, 6f, ArenaHalfLength * 2f - 2f));
            Zone(root, MapZone.CentralPlaza, new Vector3(0f, 2f, 0f), new Vector3(26f, 6f, 30f));
            Zone(root, MapZone.HighGround, new Vector3(21f, 4f, 0f), new Vector3(13f, 5f, 21f));
        }

        private static void Zone(Transform root, MapZone zone, Vector3 centre, Vector3 size)
        {
            var go = new GameObject($"Zone_{zone}");
            go.transform.SetParent(root, false);
            go.transform.position = centre;
            go.layer = 2; // Ignore Raycast: trigger volumes must never block line of sight
            var box = go.AddComponent<BoxCollider>();
            box.size = size;
            box.isTrigger = true;
            go.AddComponent<ZoneVolume>().SetZone(zone);
        }

        private static void BuildSpawns()
        {
            var root = new GameObject("SpawnPoints").transform;
            for (int i = 0; i < 3; i++)
            {
                float x = (i - 1) * 4f;
                Spawn(root, Team.Blue, i, new Vector3(i == 0 ? 0f : x, 0f, i == 0 ? -34f : -32f), Quaternion.identity);
                Spawn(root, Team.Red, i, new Vector3(i == 0 ? 0f : x, 0f, i == 0 ? 34f : 32f), Quaternion.Euler(0f, 180f, 0f));
            }
        }

        private static void Spawn(Transform root, Team team, int index, Vector3 position, Quaternion rotation)
        {
            var go = new GameObject($"Spawn_{team}_{index}");
            go.transform.SetParent(root, false);
            go.transform.SetPositionAndRotation(position, rotation);
            go.AddComponent<SpawnPoint>().Configure(team, index);
        }

        private static void BuildNavigation(GameObject arena)
        {
            var surface = arena.AddComponent<NavMeshSurface>();
            surface.collectObjects = CollectObjects.Children;
            int characterLayer = LayerMask.NameToLayer("Character");
            surface.layerMask = characterLayer >= 0 ? ~(1 << characterLayer) & ~(1 << 2) : ~(1 << 2);
            arena.AddComponent<ArenaNavMeshBaker>(); // bakes on load; no NavMesh asset to commit
        }

        // ------------------------------------------------------------------ Systems

        private static void BuildSystems()
        {
            var root = new GameObject("Match");
            root.AddComponent<TeamManager>();
            root.AddComponent<MatchStateManager>();
            root.AddComponent<CombatDirector>();
            root.AddComponent<MatchPatternRecorder>();
            root.AddComponent<TelemetryRecorder>();
            root.AddComponent<SquadCoordinator>();
            root.AddComponent<TacticalMap>();
            root.AddComponent<MatchBootstrapper>();
        }

        // ------------------------------------------------------------------ Player

        private static PlayerCharacter BuildPlayer()
        {
            var go = new GameObject("Player");
            go.tag = "Player";
            int characterLayer = LayerMask.NameToLayer("Character");
            if (characterLayer >= 0) go.layer = characterLayer;
            go.transform.position = new Vector3(0f, 0f, -34f);

            var controller = go.AddComponent<CharacterController>();
            controller.height = 2f;
            controller.radius = 0.4f;
            controller.center = new Vector3(0f, 1f, 0f);

            CharacterFactory.BuildVisual(go.transform, Team.Blue, RoleCatalog.Get(CharacterRole.Assault).color);

            var pivot = new GameObject("CameraPivot").transform;
            pivot.SetParent(go.transform, false);
            pivot.localPosition = new Vector3(0f, 1.6f, 0f);

            go.AddComponent<AbilitySystemComponent>();
            go.AddComponent<PlayerInputHandler>();
            var cameraController = go.AddComponent<CameraController>();
            var player = go.AddComponent<PlayerCharacter>();
            go.AddComponent<RoleAbilityKit>();
            go.AddComponent<WeaponComponent>();
            go.AddComponent<PlayerShooter>();
            go.AddComponent<PlayerPingSystem>();
            go.AddComponent<HealthRegenComponent>();
            go.AddComponent<StatusTintIndicator>();
            var aim = go.AddComponent<AimTargetDetector>();

            SetReference(cameraController, "_pivot", pivot);
            SetReference(player, "_cameraPivot", pivot);
            SetLayerMask(aim, "_hitMask", Physics.DefaultRaycastLayers);

            var config = FindAsset<AttributeSetConfig>("AttributeSetConfig_Player");
            if (config != null) SetReference(player, "_attributeConfig", config);
            SetString(player, "_displayName", "You");

            return player;
        }

        private static void BuildCamera(PlayerCharacter player)
        {
            var mainCamera = Camera.main;
            if (mainCamera == null)
            {
                var camGo = new GameObject("Main Camera") { tag = "MainCamera" };
                mainCamera = camGo.AddComponent<Camera>();
            }
            if (mainCamera.GetComponent<CinemachineBrain>() == null) mainCamera.gameObject.AddComponent<CinemachineBrain>();

            var pivot = player.transform.Find("CameraPivot");
            var vcamGo = new GameObject("PlayerFollowCamera");
            var vcam = vcamGo.AddComponent<CinemachineCamera>();
            vcam.Follow = pivot;
            var lens = vcam.Lens;
            lens.FieldOfView = 60f;
            lens.NearClipPlane = 0.1f;
            lens.FarClipPlane = 500f;
            vcam.Lens = lens;

            var follow = vcamGo.AddComponent<CinemachineThirdPersonFollow>();
            follow.Damping = new Vector3(0.1f, 0.5f, 0.3f);
            follow.ShoulderOffset = new Vector3(0.5f, 0f, 0f);
            follow.VerticalArmLength = 0.3f;
            follow.CameraSide = 1f;
            follow.CameraDistance = 4f;
            var avoid = follow.AvoidObstacles;
            avoid.Enabled = true;
            avoid.CollisionFilter = 1; // Default layer: walls and cover, never characters
            avoid.CameraRadius = 0.2f;
            avoid.DampingFromCollision = 0.5f;
            follow.AvoidObstacles = avoid;
        }

        // ------------------------------------------------------------------ HUD

        private const string HudLayoutPath = "Assets/_Project/UI/Layouts/HUD.uxml";

        private static void BuildHud(PlayerCharacter player)
        {
            var go = new GameObject("HUD");
            go.AddComponent<UIDocument>();
            ConfigureHud(go, player);
        }

        /// <summary>
        /// Vanguard Protocol > Upgrade Scene HUD: points the scene's UIDocument at HUD.uxml and adds
        /// any missing HUD controller. Use it on scenes built before the UXML HUD (e.g. SampleScene).
        /// </summary>
        [MenuItem("Vanguard Protocol/Upgrade Scene HUD")]
        public static void UpgradeSceneHud()
        {
            var document = Object.FindAnyObjectByType<UIDocument>();
            var go = document != null ? document.gameObject : new GameObject("HUD");
            if (document == null) go.AddComponent<UIDocument>();

            var player = Object.FindAnyObjectByType<PlayerCharacter>();
            ConfigureHud(go, player);

            // Squad tactics live on the match root if there is one
            var match = Object.FindAnyObjectByType<TeamManager>();
            if (match != null && match.GetComponent<SquadCoordinator>() == null) match.gameObject.AddComponent<SquadCoordinator>();
            if (match != null && match.GetComponent<TacticalMap>() == null) match.gameObject.AddComponent<TacticalMap>();

            EditorSceneManager.MarkSceneDirty(go.scene);
            Debug.Log("[ArenaBuilder] HUD upgraded: HUD.uxml assigned and controllers added. Save the scene.", go);
        }

        private static void ConfigureHud(GameObject go, PlayerCharacter player)
        {
            var document = go.GetComponent<UIDocument>();
            if (document.panelSettings == null)
            {
                var panel = FindAsset<PanelSettings>("PanelSettings");
                if (panel != null) document.panelSettings = panel;
                else Debug.LogWarning("[ArenaBuilder] No PanelSettings asset found; assign one to the HUD UIDocument.");
            }

            var layout = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>(HudLayoutPath);
            if (layout != null) document.visualTreeAsset = layout;
            else Debug.LogWarning($"[ArenaBuilder] {HudLayoutPath} not found.");

            // One controller per HUD region; each binds to its elements in the layout by name
            AddIfMissing<PlayerHUD>(go);
            AddIfMissing<TeamHUD>(go);
            AddIfMissing<AbilityCooldownUI>(go);
            AddIfMissing<WeaponHUD>(go);
            AddIfMissing<MatchStatusHUD>(go);
            AddIfMissing<KillFeedUI>(go);
            AddIfMissing<CombatFeedbackUI>(go);
            AddIfMissing<WorldMarkersUI>(go);
            AddIfMissing<TacticalIndicatorsUI>(go);
            AddIfMissing<CompassHUD>(go);
            AddIfMissing<AIDebugOverlay>(go);
            AddIfMissing<MatchFlowUI>(go);
            var crosshair = AddIfMissing<CrosshairUI>(go);
            var targetHud = AddIfMissing<EnemyTargetHUD>(go);

            if (player == null) return;
            var aim = player.GetComponent<AimTargetDetector>();
            SetReference(crosshair, "_aimDetector", aim);
            SetReference(crosshair, "_shooter", player.GetComponent<PlayerShooter>());
            SetReference(targetHud, "_aimDetector", aim);
            SetReference(go.GetComponent<PlayerHUD>(), "_player", player);
            SetReference(go.GetComponent<TeamHUD>(), "_localPlayer", player);
            SetReference(go.GetComponent<AbilityCooldownUI>(), "_asc", player.GetComponent<AbilitySystemComponent>());
            SetReference(go.GetComponent<WeaponHUD>(), "_weapon", player.GetComponent<WeaponComponent>());
        }

        private static T AddIfMissing<T>(GameObject go) where T : Component
        {
            var existing = go.GetComponent<T>();
            return existing != null ? existing : go.AddComponent<T>();
        }

        // ------------------------------------------------------------------ Helpers

        private static GameObject Box(Transform root, string name, Vector3 position, Vector3 size, Color colour)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.transform.SetParent(root, false);
            go.transform.position = position;
            go.transform.localScale = size;
            go.isStatic = true;
            CharacterFactory.Tint(go, colour);
            return go;
        }

        private static void Cover(Transform root, string name, Vector3 position, Vector3 size, float rating, bool destructible)
        {
            var go = Box(root, name, position, size, destructible ? DestructibleColour : CoverColour);
            go.AddComponent<CoverObject>().Configure(rating, destructible, 0f);

            if (!destructible) return;
            // Destructible cover is left out of the bake and carves instead, so the path reopens when it breaks
            go.isStatic = false;
            go.AddComponent<NavMeshModifier>().ignoreFromBuild = true;
            var obstacle = go.AddComponent<NavMeshObstacle>();
            obstacle.shape = NavMeshObstacleShape.Box;
            obstacle.size = Vector3.one;
            obstacle.carving = true;
        }

        private static T FindAsset<T>(string nameHint) where T : Object
        {
            var guids = AssetDatabase.FindAssets($"{nameHint} t:{typeof(T).Name}");
            if (guids == null || guids.Length == 0) return null;
            return AssetDatabase.LoadAssetAtPath<T>(AssetDatabase.GUIDToAssetPath(guids[0]));
        }

        private static void SetReference(Object target, string field, Object value)
        {
            if (target == null) return;
            var so = new SerializedObject(target);
            var prop = so.FindProperty(field);
            if (prop == null) { Debug.LogWarning($"[ArenaBuilder] {target.GetType().Name}.{field} not found"); return; }
            prop.objectReferenceValue = value;
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        private static void SetString(Object target, string field, string value)
        {
            var so = new SerializedObject(target);
            var prop = so.FindProperty(field);
            if (prop == null) return;
            prop.stringValue = value;
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        private static void SetLayerMask(Object target, string field, int mask)
        {
            var so = new SerializedObject(target);
            var prop = so.FindProperty(field);
            if (prop == null) return;
            prop.intValue = mask;
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        private static void AddToBuildSettings(string path)
        {
            var scenes = EditorBuildSettings.scenes.ToList();
            if (scenes.Any(s => s.path == path)) return;
            scenes.Add(new EditorBuildSettingsScene(path, true));
            EditorBuildSettings.scenes = scenes.ToArray();
        }
    }
}
