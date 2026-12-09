using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UIElements;
using VanguardProtocol.AI.Director;
using VanguardProtocol.Characters;
using VanguardProtocol.Systems;
using VanguardProtocol.Systems.Telemetry;

namespace VanguardProtocol.UI
{
    /// <summary>
    /// The three non-HUD screens, kept deliberately minimal (GDD scope: no complex UI):
    ///   Setup      - pick an operator and difficulty, then deploy (scene reload)
    ///   Deployment - countdown banner with both squads
    ///   Results    - win/loss, the player's stats, and what the Adaptive AI will change next
    /// Built in code with UI Toolkit. Uses a UIDocument on this object, or any in the scene.
    /// </summary>
    public class MatchFlowUI : MonoBehaviour
    {
        [SerializeField] private UIDocument _document;
        [SerializeField] private float _resultsDelay = 1.5f;

        private static readonly Color Panel = new Color(0.06f, 0.07f, 0.09f, 0.92f);
        private static readonly Color Accent = new Color(0.35f, 0.65f, 1f);
        private static readonly Color Muted = new Color(0.7f, 0.72f, 0.76f);

        private VisualElement _root;
        private VisualElement _setup;
        private VisualElement _deployBanner;
        private Label _deployTimer;
        private VisualElement _results;

        private CharacterRole _pickedRole;
        private MatchDifficulty _pickedDifficulty;
        private readonly Dictionary<CharacterRole, Button> _roleButtons = new Dictionary<CharacterRole, Button>();
        private readonly Dictionary<MatchDifficulty, Button> _difficultyButtons = new Dictionary<MatchDifficulty, Button>();
        private Label _squadPreview;

        private PlayerCharacter _player;
        private int _playerKills;
        private float _playerDamage;

        private void Start()
        {
            if (_document == null) _document = GetComponent<UIDocument>();
            if (_document == null) _document = FindAnyObjectByType<UIDocument>();
            if (_document == null) { Debug.LogWarning("[MatchFlowUI] No UIDocument in scene; match screens disabled.", this); return; }

            _root = new VisualElement { pickingMode = PickingMode.Ignore };
            Stretch(_root);
            _document.rootVisualElement.Add(_root);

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
            if (_deployTimer != null && MatchStateManager.Instance != null)
                _deployTimer.text = $"DEPLOYMENT  {Mathf.CeilToInt(MatchStateManager.Instance.DeploymentRemaining)}";
        }

        // ------------------------------------------------------------------ Setup

        private void ShowSetup()
        {
            if (_results != null) { _results.RemoveFromHierarchy(); _results = null; }
            if (_setup != null) return;
            SetCursorFree(true);

            _pickedRole = MatchSettings.PlayerRole;
            _pickedDifficulty = MatchSettings.Difficulty;

            _setup = Overlay();
            var card = Card(720f);
            _setup.Add(card);

            card.Add(Title("VANGUARD PROTOCOL", 26f));
            card.Add(Text("Choose your operator. Your two AI teammates are picked to cover frontline, utility and overwatch.", 13f, Muted));

            var grid = new VisualElement();
            grid.style.flexDirection = FlexDirection.Row;
            grid.style.flexWrap = Wrap.Wrap;
            grid.style.marginTop = 12f;
            card.Add(grid);

            foreach (var info in RoleCatalog.All)
            {
                var role = info.role;
                var button = new Button(() => { _pickedRole = role; RefreshSetup(); });
                button.text = $"{info.characterName}  ·  {info.role}\n{info.function} | {info.weapon().weaponName}\nQ {AbilityName(info, 0)}   E {AbilityName(info, 1)}";
                button.style.width = 222f;
                button.style.height = 74f;
                button.style.marginRight = 6f;
                button.style.marginBottom = 6f;
                button.style.whiteSpace = WhiteSpace.Normal;
                button.style.unityTextAlign = TextAnchor.MiddleLeft;
                button.style.fontSize = 12f;
                button.style.borderLeftWidth = 4f;
                button.style.borderLeftColor = info.color;
                _roleButtons[role] = button;
                grid.Add(button);
            }

            _squadPreview = Text("", 13f, Accent);
            _squadPreview.style.marginTop = 4f;
            card.Add(_squadPreview);

            card.Add(Title("DIFFICULTY", 14f));
            var difficultyRow = new VisualElement();
            difficultyRow.style.flexDirection = FlexDirection.Row;
            card.Add(difficultyRow);
            foreach (MatchDifficulty difficulty in System.Enum.GetValues(typeof(MatchDifficulty)))
            {
                var d = difficulty;
                var button = new Button(() => { _pickedDifficulty = d; RefreshSetup(); }) { text = DifficultyText(d) };
                button.style.flexGrow = 1f;
                button.style.height = 46f;
                button.style.whiteSpace = WhiteSpace.Normal;
                button.style.fontSize = 12f;
                _difficultyButtons[d] = button;
                difficultyRow.Add(button);
            }

            var deploy = new Button(() => MatchBootstrapper.ConfirmLoadout(_pickedRole, _pickedDifficulty)) { text = "DEPLOY" };
            deploy.style.marginTop = 14f;
            deploy.style.height = 42f;
            deploy.style.fontSize = 18f;
            deploy.style.unityFontStyleAndWeight = FontStyle.Bold;
            deploy.style.backgroundColor = Accent;
            card.Add(deploy);

            _root.Add(_setup);
            RefreshSetup();
        }

        private void RefreshSetup()
        {
            foreach (var kv in _roleButtons)
                kv.Value.style.backgroundColor = kv.Key == _pickedRole ? new Color(0.2f, 0.3f, 0.45f) : new Color(0.16f, 0.17f, 0.2f);
            foreach (var kv in _difficultyButtons)
                kv.Value.style.backgroundColor = kv.Key == _pickedDifficulty ? new Color(0.2f, 0.3f, 0.45f) : new Color(0.16f, 0.17f, 0.2f);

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
            MatchDifficulty.Hard => "HARD\nTwo damage dealers + sniper",
            MatchDifficulty.Elite => "ELITE\nCurated squad with a special AI",
            _ => "NORMAL\nEnemies mirror your squad"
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
            if (_deployBanner != null) return;
            SetCursorFree(false);

            _deployBanner = new VisualElement { pickingMode = PickingMode.Ignore };
            _deployBanner.style.position = Position.Absolute;
            _deployBanner.style.top = 70f;
            _deployBanner.style.left = 0f;
            _deployBanner.style.right = 0f;
            _deployBanner.style.alignItems = Align.Center;

            _deployTimer = Title("DEPLOYMENT", 22f);
            _deployBanner.Add(_deployTimer);

            var bootstrapper = MatchBootstrapper.Instance;
            if (bootstrapper != null && bootstrapper.RedTeam.Count > 0)
            {
                string blue = string.Join(", ", new[] { RoleCatalog.Get(MatchSettings.PlayerRole).characterName + " (you)" }
                    .Concat(bootstrapper.BlueTeammates.Select(s => RoleCatalog.Get(s.role).characterName)));
                string red = string.Join(", ", bootstrapper.RedTeam.Select(s =>
                    s.specialProfile != null ? $"{RoleCatalog.Get(s.role).characterName} [{s.specialProfile}]" : RoleCatalog.Get(s.role).characterName));
                _deployBanner.Add(Text($"{MatchSettings.Difficulty}  |  Blue: {blue}   vs   Red: {red}", 13f, Muted));
            }

            var director = CombatDirector.Instance;
            if (director != null && director.Plan.reasons != null && director.Plan.reasons.Count > 0)
                _deployBanner.Add(Text($"Enemy has adapted to you ({director.Plan.reasons.Count} rule{(director.Plan.reasons.Count > 1 ? "s" : "")})", 12f, new Color(1f, 0.6f, 0.4f)));

            _root.Add(_deployBanner);
        }

        private void HideDeploymentBanner()
        {
            if (_deployBanner == null) return;
            _deployBanner.RemoveFromHierarchy();
            _deployBanner = null;
            _deployTimer = null;
        }

        // ------------------------------------------------------------------ Results

        private void HandleResolved(Team winner)
        {
            HideDeploymentBanner();
            // Short pause so the final kill lands; also lets MatchPatternRecorder and telemetry finish
            _root.schedule.Execute(() => ShowResults(winner)).StartingIn((long)(_resultsDelay * 1000f));
        }

        private void ShowResults(Team winner)
        {
            if (_results != null) return;
            SetCursorFree(true);

            bool won = winner == Team.Blue;
            _results = Overlay();
            var card = Card(560f);
            _results.Add(card);

            var title = Title(won ? "VICTORY" : "DEFEAT", 34f);
            title.style.color = won ? Accent : new Color(1f, 0.4f, 0.35f);
            card.Add(title);

            var msm = MatchStateManager.Instance;
            string time = msm != null ? msm.GetMatchTime() : "-";
            bool alive = _player != null && _player.IsAlive;
            card.Add(Text($"Combat time {time}   |   Kills {_playerKills}   |   Damage {_playerDamage:F0}   |   {(alive ? "Survived" : "Eliminated")}", 14f, Color.white));

            var plan = SessionPatternTracker.BuildPlan(); // includes this match's record
            card.Add(Title("NEXT MATCH: ENEMY ADAPTATION", 14f));
            if (plan.reasons.Count == 0)
                card.Add(Text("No pattern yet. Keep playing and the enemy will start countering how you play.", 12f, Muted));
            foreach (var reason in plan.reasons)
                card.Add(Text("• " + reason, 12f, new Color(1f, 0.7f, 0.5f)));

            if (!string.IsNullOrEmpty(TelemetryRecorder.LastWrittenPath))
                card.Add(Text("Telemetry: " + TelemetryRecorder.LastWrittenPath, 10f, Muted));

            var row = new VisualElement();
            row.style.flexDirection = FlexDirection.Row;
            row.style.marginTop = 14f;
            card.Add(row);
            row.Add(ActionButton("REPLAY", () => { if (MatchStateManager.Instance != null) MatchStateManager.Instance.RestartMatch(); }, Accent));
            row.Add(ActionButton("CHANGE LOADOUT", ShowSetup, new Color(0.25f, 0.27f, 0.32f)));
            row.Add(ActionButton("QUIT", Application.Quit, new Color(0.25f, 0.27f, 0.32f)));

            _root.Add(_results);
        }

        // ------------------------------------------------------------------ Helpers

        private void SetCursorFree(bool free)
        {
            PlayerCharacter.MenuOpen = free;
            var cam = _player != null ? _player.GetComponent<CameraController>() : null;
            if (cam != null) cam.SetCursorFree(free);
            else
            {
                Cursor.lockState = free ? CursorLockMode.None : CursorLockMode.Locked;
                Cursor.visible = free;
            }
        }

        private static VisualElement Overlay()
        {
            var overlay = new VisualElement();
            Stretch(overlay);
            overlay.style.backgroundColor = new Color(0f, 0f, 0f, 0.55f);
            overlay.style.alignItems = Align.Center;
            overlay.style.justifyContent = Justify.Center;
            return overlay;
        }

        private static VisualElement Card(float width)
        {
            var card = new VisualElement();
            card.style.width = width;
            card.style.backgroundColor = Panel;
            card.style.paddingLeft = card.style.paddingRight = 22f;
            card.style.paddingTop = card.style.paddingBottom = 18f;
            card.style.borderTopLeftRadius = card.style.borderTopRightRadius = 6f;
            card.style.borderBottomLeftRadius = card.style.borderBottomRightRadius = 6f;
            return card;
        }

        private static Label Title(string text, float size)
        {
            var label = new Label(text) { pickingMode = PickingMode.Ignore };
            label.style.fontSize = size;
            label.style.color = Color.white;
            label.style.unityFontStyleAndWeight = FontStyle.Bold;
            label.style.marginTop = 8f;
            label.style.marginBottom = 4f;
            return label;
        }

        private static Label Text(string text, float size, Color colour)
        {
            var label = new Label(text) { pickingMode = PickingMode.Ignore };
            label.style.fontSize = size;
            label.style.color = colour;
            label.style.whiteSpace = WhiteSpace.Normal;
            return label;
        }

        private static Button ActionButton(string text, System.Action onClick, Color colour)
        {
            var button = new Button(onClick) { text = text };
            button.style.flexGrow = 1f;
            button.style.height = 38f;
            button.style.fontSize = 14f;
            button.style.unityFontStyleAndWeight = FontStyle.Bold;
            button.style.backgroundColor = colour;
            return button;
        }

        private static void Stretch(VisualElement element)
        {
            element.style.position = Position.Absolute;
            element.style.left = 0f;
            element.style.top = 0f;
            element.style.right = 0f;
            element.style.bottom = 0f;
        }
    }
}
