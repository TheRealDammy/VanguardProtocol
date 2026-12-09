using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using VanguardProtocol.AbilitySystem.Abilities;
using VanguardProtocol.Characters;

namespace VanguardProtocol.Systems
{
    /// <summary>
    /// Composition root for a match. Applies the chosen loadout to the player (before the player
    /// wakes up), builds both teams from TeamComposer, spawns the AI through CharacterFactory,
    /// registers everyone with TeamManager and starts the match.
    ///
    /// Legacy mode (Use Composition off) keeps the original behaviour: register the scene's
    /// hand-placed enemies and start.
    /// </summary>
    [DefaultExecutionOrder(-200)]
    public class MatchBootstrapper : MonoBehaviour
    {
        [Header("Blue Team")]
        [SerializeField] private PlayerCharacter _player;

        [Header("Composition (GDD 3.2 / 3.3)")]
        [SerializeField] private bool _useComposition = true;
        [Tooltip("Used until the player picks a loadout in the setup screen.")]
        [SerializeField] private CharacterRole _defaultPlayerRole = CharacterRole.Assault;
        [SerializeField] private MatchDifficulty _defaultDifficulty = MatchDifficulty.Normal;
        [Tooltip("Apply the role's attribute defaults to the player (off = keep the authored AttributeSetConfig).")]
        [SerializeField] private bool _applyRoleAttributesToPlayer = true;
        [Tooltip("Hold the match in Idle until the player confirms a loadout (first load only).")]
        [SerializeField] private bool _requireLoadoutSelection = true;
        [Tooltip("Optional parent for spawned characters.")]
        [SerializeField] private Transform _spawnParent;

        [Header("Legacy (Use Composition off)")]
        [SerializeField] private AICharacterBase[] _enemies;

        public static MatchBootstrapper Instance { get; private set; }

        public IReadOnlyList<SpawnSlot> BlueTeammates => _blueTeammates;
        public IReadOnlyList<SpawnSlot> RedTeam => _redTeam;
        public bool WaitingForLoadout { get; private set; }

        private List<SpawnSlot> _blueTeammates = new List<SpawnSlot>();
        private List<SpawnSlot> _redTeam = new List<SpawnSlot>();

        private void Awake()
        {
            Instance = this;
            if (_player == null) _player = FindAnyObjectByType<PlayerCharacter>();

            if (!MatchSettings.HasChosen)
            {
                MatchSettings.PlayerRole = _defaultPlayerRole;
                MatchSettings.Difficulty = _defaultDifficulty;
            }

            // Runs before the player's Awake (execution order -200) so its AttributeSet and kit
            // are built from the chosen role.
            if (_useComposition && _player != null) ConfigurePlayer(MatchSettings.PlayerRole);

            // Hand-placed enemies from older scenes would double up with the composed Red team
            if (_useComposition && _enemies != null)
            {
                foreach (var enemy in _enemies)
                {
                    if (enemy == null) continue;
                    enemy.gameObject.SetActive(false);
                    Debug.Log($"[MatchBootstrapper] Composition mode: disabled hand-placed enemy {enemy.name}.", enemy);
                }
            }
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        private void Start()
        {
            var tm = TeamManager.Instance;
            var msm = MatchStateManager.Instance;
            if (tm == null || msm == null)
            {
                Debug.LogError("[MatchBootstrapper] TeamManager and MatchStateManager are required in the scene.", this);
                return;
            }

            if (_player != null) tm.RegisterCharacter(_player, Team.Blue);

            if (!_useComposition)
            {
                foreach (var enemy in _enemies)
                    if (enemy != null) tm.RegisterCharacter(enemy, Team.Red);
                msm.StartMatch();
                return;
            }

            if (_requireLoadoutSelection && !MatchSettings.HasChosen && FindAnyObjectByType<UI.MatchFlowUI>() != null)
            {
                // MatchFlowUI shows the setup screen; confirming it reloads the scene
                WaitingForLoadout = true;
                return;
            }

            SpawnTeams();
            msm.StartMatch();
        }

        /// <summary>Called by the setup screen: store the loadout and reload so the player is rebuilt cleanly.</summary>
        public static void ConfirmLoadout(CharacterRole role, MatchDifficulty difficulty)
        {
            MatchSettings.PlayerRole = role;
            MatchSettings.Difficulty = difficulty;
            MatchSettings.HasChosen = true;

            if (MatchStateManager.Instance != null) MatchStateManager.Instance.RestartMatch();
        }

        // ------------------------------------------------------------------ Player

        private void ConfigurePlayer(CharacterRole role)
        {
            var info = RoleCatalog.Get(role);

            // Scenes built before the roster existed carry RookAbilityKit (+ its required Rage
            // passive). Swap it for a plain RoleAbilityKit when another role is chosen.
            var rookKit = _player.GetComponent<RookAbilityKit>();
            if (rookKit != null && role != CharacterRole.Assault)
            {
                DestroyImmediate(rookKit);
                var rage = _player.GetComponent<RageModePassive>();
                if (rage != null) DestroyImmediate(rage);
            }

            var kit = _player.GetComponent<RoleAbilityKit>();
            if (kit == null) kit = _player.gameObject.AddComponent<RoleAbilityKit>();
            kit.SetRole(role);

            _player.InitialiseConfig(_applyRoleAttributesToPlayer ? info.CreateAttributeConfig() : null, $"{info.characterName} (You)");
        }

        // ------------------------------------------------------------------ Teams

        private void SpawnTeams()
        {
            var rng = TeamComposer.CreateRandom(MatchSettings.Seed);
            _blueTeammates = TeamComposer.BuildPlayerTeammates(MatchSettings.PlayerRole, rng);
            _redTeam = TeamComposer.BuildEnemyTeam(MatchSettings.Difficulty, MatchSettings.PlayerRole, _blueTeammates, rng);

            Debug.Log($"[MatchBootstrapper] {MatchSettings.Difficulty}: Blue = {MatchSettings.PlayerRole} (player), " +
                      $"{string.Join(", ", _blueTeammates)} | Red = {string.Join(", ", _redTeam)}");

            var spawns = FindObjectsByType<SpawnPoint>(FindObjectsSortMode.None);
            var blueSpawns = spawns.Where(s => s.Team == Team.Blue).OrderBy(s => s.Index).ToList();
            var redSpawns = spawns.Where(s => s.Team == Team.Red).OrderBy(s => s.Index).ToList();

            // Player takes Blue spawn 0 if one exists
            if (_player != null && blueSpawns.Count > 0)
            {
                PlacePlayer(blueSpawns[0].transform);
                blueSpawns.RemoveAt(0);
            }

            var tm = TeamManager.Instance;
            for (int i = 0; i < _blueTeammates.Count; i++)
            {
                var slot = _blueTeammates[i];
                var pose = PoseFor(blueSpawns, i, Team.Blue);
                var ai = CharacterFactory.SpawnAI(slot.role, Team.Blue, pose.position, pose.rotation,
                    RoleCatalog.Get(slot.role).characterName, slot.specialProfile, _spawnParent);
                tm.RegisterCharacter(ai, Team.Blue);
            }

            for (int i = 0; i < _redTeam.Count; i++)
            {
                var slot = _redTeam[i];
                var name = RoleCatalog.Get(slot.role).characterName;
                name = slot.specialProfile != null ? $"{slot.specialProfile} {name}" : $"Hostile {name}";
                var pose = PoseFor(redSpawns, i, Team.Red);
                var ai = CharacterFactory.SpawnAI(slot.role, Team.Red, pose.position, pose.rotation, name, slot.specialProfile, _spawnParent);
                tm.RegisterCharacter(ai, Team.Red);
            }
        }

        private void PlacePlayer(Transform spawn)
        {
            var controller = _player.GetComponent<CharacterController>();
            if (controller != null) controller.enabled = false; // CharacterController overrides teleports
            _player.transform.SetPositionAndRotation(spawn.position, spawn.rotation);
            if (controller != null) controller.enabled = true;
        }

        /// <summary>Spawn pose from authored points, or a fallback line either side of the origin.</summary>
        private Pose PoseFor(List<SpawnPoint> points, int index, Team team)
        {
            if (index < points.Count) return new Pose(points[index].transform.position, points[index].transform.rotation);

            float side = team == Team.Blue ? -1f : 1f;
            var position = new Vector3((index - 1) * 3f, 0f, side * 25f);
            var rotation = Quaternion.LookRotation(new Vector3(0f, 0f, -side));
            Debug.LogWarning($"[MatchBootstrapper] Missing {team} SpawnPoint {index}; using fallback position {position}.", this);
            return new Pose(position, rotation);
        }
    }
}
