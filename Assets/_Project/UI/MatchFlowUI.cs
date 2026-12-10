using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UIElements;
using VanguardProtocol.AI.Director;
using VanguardProtocol.Characters;
using VanguardProtocol.Systems;
using VanguardProtocol.Systems.Telemetry;
using Cursor = UnityEngine.Cursor;

namespace VanguardProtocol.UI
{
    /// <summary>
    /// The three non-HUD screens from HUD.uxml, kept deliberately minimal (GDD scope):
    ///   setup-screen   pick an operator and difficulty, then deploy (scene reload)
    ///   deploy-banner  countdown with both squads, and whether the enemy has adapted
    ///   results-screen win/loss, the player's stats, and what the Adaptive AI changes next
    /// Layout and styling are in the UXML/USS; this binds data and buttons.
    /// </summary>
    [RequireComponent(typeof(UIDocument))]
    public class MatchFlowUI : MonoBehaviour
    {
        [SerializeField] private float _resultsDelay = 1.5f;

        private VisualElement _hud;
        private VisualElement _setup, _results, _deploy;
        private Label _deployTitle, _deploySquads, _deployAdapted;

        private CharacterRole _pickedRole;
        private MatchDifficulty _pickedDifficulty;
        private readonly Dictionary<CharacterRole, Button> _roleCards = new Dictionary<CharacterRole, Button>();
        private readonly Dictionary<MatchDifficulty, Button> _difficultyCards = new Dictionary<MatchDifficulty, Button>();
        private Label _squadPreview;

        private PlayerCharacter _player;
        private int _playerKills;
        private float _playerDamage;

        private void Start()
        {
            _hud = Hud.Root(GetComponent<UIDocument>(), this);
            if (_hud == null) return;

            _setup = _hud.Q<VisualElement>("setup-screen");
            _results = _hud.Q<VisualElement>("results-screen");
            _deploy = _hud.Q<VisualElement>("deploy-banner");
            _deployTitle = _hud.Q<Label>("deploy-title");
            _deploySquads = _hud.Q<Label>("deploy-squads");
            _deployAdapted = _hud.Q<Label>("deploy-adapted");
            _squadPreview = _hud.Q<Label>("squad-preview");

            BuildSetup();
            BindResultButtons();

            _player = FindAnyObjectByType<PlayerCharacter>();
            if (_player != null)
            {
                _player.OnKill += _ => _playerKills++;
                _player.OnDamageDealt += (_, amount) => _playerDamage += amount;
            }

            var msm = MatchStateManager.Instance;
            if (msm != null)
            {
                msm.OnMatchStarted += ShowDeploymentBanner;
                msm.OnCombatStarted += HideDeploymentBanner;
                msm.OnMatchResolved += HandleResolved;
                if (msm.IsDeploying()) ShowDeploymentBanner();
            }

            var bootstrapper = MatchBootstrapper.Instance;
            if (bootstrapper != null && bootstrapper.WaitingForLoadout) ShowSetup();
        }

        private void OnDestroy()
        {
            PlayerCharacter.MenuOpen = false; // static: never leak into the next scene load
            var msm = MatchStateManager.Instance;
            if (msm == null) return;
            msm.OnMatchStarted -= ShowDeploymentBanner;
            msm.OnCombatStarted -= HideDeploymentBanner;
            msm.OnMatchResolved -= HandleResolved;
        }

        private void Update()
        {
            if (_deployTitle != null && MatchStateManager.Instance != null && MatchStateManager.Instance.IsDeploying())
                _deployTitle.text = $"DEPLOYMENT  {Mathf.CeilToInt(MatchStateManager.Instance.DeploymentRemaining)}";
        }

        // ------------------------------------------------------------------ Setup

        private void BuildSetup()
        {
            var grid = _hud.Q<VisualElement>("role-grid");
            if (grid != null)
            {
                foreach (var info in RoleCatalog.All)
                {
                    var role = info.role;
                    var card = new Button(() => { _pickedRole = role; RefreshSetup(); }) { text = "" };
                    card.AddToClassList("vp-role-card");
                    card.style.borderLeftColor = info.color;
                    card.Add(Hud.Label(info.characterName.ToUpperInvariant(), "vp-role-card__name"));
                    card.Add(Hud.Label($"{info.role}  ·  {info.function}  ·  {info.weapon().weaponName}", "vp-role-card__meta"));
                    card.Add(Hud.Label($"Q  {AbilityName(info, 0)}     E  {AbilityName(info, 1)}", "vp-role-card__abilities"));
                    _roleCards[role] = card;
                    grid.Add(card);
                }
            }

            var row = _hud.Q<VisualElement>("difficulty-row");
            if (row != null)
            {
                foreach (MatchDifficulty difficulty in System.Enum.GetValues(typeof(MatchDifficulty)))
                {
                    var d = difficulty;
                    var card = new Button(() => { _pickedDifficulty = d; RefreshSetup(); }) { text = "" };
                    card.AddToClassList("vp-difficulty");
                    card.Add(Hud.Label(d.ToString().ToUpperInvariant(), "vp-difficulty__name"));
                    card.Add(Hud.Label(DifficultyText(d), "vp-difficulty__desc"));
                    _difficultyCards[d] = card;
                    row.Add(card);
                }
            }

            var deploy = _hud.Q<Button>("deploy-button");
            if (deploy != null) deploy.clicked += () => MatchBootstrapper.ConfirmLoadout(_pickedRole, _pickedDifficulty);
        }

        private void ShowSetup()
        {
            Hud.Show(_results, false);
            Hud.Show(_setup, true);
            SetCursorFree(true);
            _pickedRole = MatchSettings.PlayerRole;
            _pickedDifficulty = MatchSettings.Difficulty;
            RefreshSetup();
        }

        private void RefreshSetup()
        {
            foreach (var kv in _roleCards) kv.Value.EnableInClassList("vp-role-card--selected", kv.Key == _pickedRole);
            foreach (var kv in _difficultyCards) kv.Value.EnableInClassList("vp-difficulty--selected", kv.Key == _pickedDifficulty);
            if (_squadPreview == null) return;

            string mates = RoleCatalog.FunctionOf(_pickedRole) switch
            {
                RoleFunction.Frontline => "a utility operator (Vance / Echo / Sable) and Kira on overwatch",
                RoleFunction.Utility => "a frontliner (Rook / Domino) and Kira on overwatch",
                _ => "a frontliner (Rook / Domino) and a utility operator (Vance / Echo / Sable)"
            };
            _squadPreview.text = $"Squad: you + {mates}";
        }

        private static string DifficultyText(MatchDifficulty d) => d switch
        {
            MatchDifficulty.Hard => "Two damage dealers + a sniper",
            MatchDifficulty.Elite => "Curated squad led by a special AI",
            _ => "Enemies mirror your squad"
        };

        private static string AbilityName(RoleInfo info, int slot)
        {
            var ability = slot == 0 ? info.ability1() : info.ability2();
            string name = ability != null ? ability.abilityName : "?";
            if (ability != null) Destroy(ability);
            return name;
        }

        // ------------------------------------------------------------------ Deployment

        private void ShowDeploymentBanner()
        {
            Hud.Show(_deploy, true);
            SetCursorFree(false);

            var bootstrapper = MatchBootstrapper.Instance;
            if (_deploySquads != null && bootstrapper != null && bootstrapper.RedTeam.Count > 0)
            {
                string blue = string.Join(", ", new[] { RoleCatalog.Get(MatchSettings.PlayerRole).characterName + " (you)" }
                    .Concat(bootstrapper.BlueTeammates.Select(s => RoleCatalog.Get(s.role).characterName)));
                string red = string.Join(", ", bootstrapper.RedTeam.Select(s =>
                    s.specialProfile != null ? $"{RoleCatalog.Get(s.role).characterName} [{s.specialProfile}]" : RoleCatalog.Get(s.role).characterName));
                _deploySquads.text = $"{MatchSettings.Difficulty.ToString().ToUpperInvariant()}   ·   {blue}   vs   {red}";
            }

            var director = CombatDirector.Instance;
            int rules = director != null && director.Plan.reasons != null ? director.Plan.reasons.Count : 0;
            if (_deployAdapted != null) _deployAdapted.text = rules > 0 ? $"THE ENEMY HAS ADAPTED TO YOU ({rules} RULE{(rules > 1 ? "S" : "")})" : "";
            Hud.Show(_deployAdapted, rules > 0);
        }

        private void HideDeploymentBanner() => Hud.Show(_deploy, false);

        // ------------------------------------------------------------------ Results

        private void BindResultButtons()
        {
            var replay = _hud.Q<Button>("replay-button");
            var loadout = _hud.Q<Button>("loadout-button");
            var quit = _hud.Q<Button>("quit-button");
            if (replay != null) replay.clicked += () => { if (MatchStateManager.Instance != null) MatchStateManager.Instance.RestartMatch(); };
            if (loadout != null) loadout.clicked += ShowSetup;
            if (quit != null) quit.clicked += Application.Quit;
        }

        private void HandleResolved(Team winner)
        {
            HideDeploymentBanner();
            // Short pause so the final kill lands; also lets MatchPatternRecorder and telemetry finish
            _hud.schedule.Execute(() => ShowResults(winner)).StartingIn((long)(_resultsDelay * 1000f));
        }

        private void ShowResults(Team winner)
        {
            if (_results == null) return;
            SetCursorFree(true);
            bool won = winner == Team.Blue;

            var title = _hud.Q<Label>("results-title");
            if (title != null)
            {
                title.text = won ? "VICTORY" : "DEFEAT";
                title.EnableInClassList("vp-result__title--victory", won);
                title.EnableInClassList("vp-result__title--defeat", !won);
            }
            var card = _hud.Q<VisualElement>("results-card");
            if (card != null) card.EnableInClassList("vp-card--defeat", !won);

            var msm = MatchStateManager.Instance;
            SetText("stat-time", msm != null ? msm.GetMatchTime() : "-");
            SetText("stat-kills", _playerKills.ToString());
            SetText("stat-damage", Mathf.RoundToInt(_playerDamage).ToString());
            SetText("stat-status", _player != null && _player.IsAlive ? "ALIVE" : "KIA");

            var list = _hud.Q<VisualElement>("adaptation-list");
            if (list != null)
            {
                list.Clear();
                var plan = SessionPatternTracker.BuildPlan(); // includes this match's record
                if (plan.reasons.Count == 0)
                    list.Add(Hud.Label("No pattern yet. Keep playing and the enemy will start countering how you play.", "vp-label--dim"));
                foreach (var reason in plan.reasons) list.Add(Hud.Label("- " + reason, "vp-adaptation"));
            }

            SetText("telemetry-path", string.IsNullOrEmpty(TelemetryRecorder.LastWrittenPath) ? "" : "Telemetry: " + TelemetryRecorder.LastWrittenPath);
            Hud.Show(_results, true);
        }

        private void SetText(string name, string text)
        {
            var label = _hud.Q<Label>(name);
            if (label != null) label.text = text;
        }

        // ------------------------------------------------------------------ Helpers

        private void SetCursorFree(bool free)
        {
            PlayerCharacter.MenuOpen = free;
            var cam = _player != null ? _player.GetComponent<CameraController>() : FindAnyObjectByType<CameraController>();
            if (cam != null) cam.SetCursorFree(free);
            else
            {
                Cursor.lockState = free ? CursorLockMode.None : CursorLockMode.Locked;
                Cursor.visible = free;
            }
        }
    }
}
