using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;
using VanguardProtocol.AbilitySystem;
using VanguardProtocol.Characters;
using VanguardProtocol.Systems;

namespace VanguardProtocol.UI
{
    /// <summary>
    /// Squad panel (top left): one entry per AI teammate with a role-coloured badge, health and a
    /// status line that surfaces what the AI is doing (reloading, pinned, in cover, down), so the
    /// player can read the squad at a glance.
    /// </summary>
    [RequireComponent(typeof(UIDocument))]
    public class TeamHUD : MonoBehaviour
    {
        [SerializeField] private CharacterBase _localPlayer; // excluded from roster
        [SerializeField] private Team _team = Team.Blue;
        [SerializeField] private float _heavyDamageThreshold = 0.12f;

        private VisualElement _panel;
        private readonly Dictionary<CharacterBase, Entry> _entries = new Dictionary<CharacterBase, Entry>();

        private void Start()
        {
            _panel = Hud.Root(GetComponent<UIDocument>(), this)?.Q<VisualElement>("squad-panel");
            if (_panel == null) return;

            if (_localPlayer == null) _localPlayer = FindAnyObjectByType<PlayerCharacter>();
            var tm = TeamManager.Instance;
            if (tm == null) return;

            tm.OnCharacterRegistered += HandleRegistered;
            foreach (var c in tm.GetTeamMembers(_team)) AddEntry(c);
            _panel.schedule.Execute(RefreshStatus).Every(150);
        }

        private void OnDestroy()
        {
            if (TeamManager.Instance != null) TeamManager.Instance.OnCharacterRegistered -= HandleRegistered;
            foreach (var entry in _entries.Values) entry.Unbind();
        }

        private void HandleRegistered(CharacterBase character, Team team)
        {
            if (team == _team) AddEntry(character);
        }

        private void AddEntry(CharacterBase character)
        {
            if (character == null || character == _localPlayer || _entries.ContainsKey(character)) return;
            var entry = new Entry(character, _heavyDamageThreshold);
            _entries[character] = entry;
            _panel.Add(entry.Root);
        }

        private void RefreshStatus()
        {
            foreach (var entry in _entries.Values) entry.RefreshStatus();
        }

        private class Entry
        {
            public readonly VisualElement Root;
            private readonly CharacterBase _character;
            private readonly VisualElement _badge;
            private readonly Label _status;
            private readonly BarView _health;
            private readonly float _heavyThreshold;
            private bool _coloured;

            public Entry(CharacterBase character, float heavyThreshold)
            {
                _character = character;
                _heavyThreshold = heavyThreshold;

                Root = Hud.Element("vp-squad-entry");

                string initial = character.DisplayName.Length > 0 ? character.DisplayName.Substring(0, 1) : "?";
                _badge = Hud.Label(initial, "vp-squad-entry__badge");
                Root.Add(_badge);
                ApplyRoleColour();

                var body = Hud.Element("vp-squad-entry__body");
                var header = Hud.Element("vp-squad-entry__header");
                header.Add(Hud.Label(character.DisplayName.ToUpperInvariant(), "vp-label"));
                _status = Hud.Label("", "vp-squad-entry__status");
                header.Add(_status);
                body.Add(header);

                var bar = Hud.Bar(false);
                body.Add(bar);
                Root.Add(body);

                _health = new BarView(bar) { LowThreshold = 0.3f };
                _health.SetInstant(character.GetHealthPercentage());

                character.OnHealthChanged += HandleHealth;
                character.OnDamageTaken += HandleDamage;
                character.OnDeath += HandleDeath;
            }

            public void Unbind()
            {
                if (_character == null) return;
                _character.OnHealthChanged -= HandleHealth;
                _character.OnDamageTaken -= HandleDamage;
                _character.OnDeath -= HandleDeath;
            }

            private void HandleHealth(float _, float __) => _health.Set(_character.GetHealthPercentage());

            private void HandleDamage(CharacterBase source, float amount)
            {
                float max = _character.Attributes.maxHealth.CurrentValue;
                if (max <= 0f || amount / max < _heavyThreshold) return;
                _badge.AddToClassList("vp-squad-entry__badge--hit");
                _badge.schedule.Execute(() => _badge.RemoveFromClassList("vp-squad-entry__badge--hit")).StartingIn(200);
            }

            private void HandleDeath(CharacterBase _)
            {
                Root.AddToClassList("vp-squad-entry--down");
                _health.Set(0f);
                _status.text = "DOWN";
            }

            // Spawned AI get their role tag when their kit starts, which can be after this entry is built
            private void ApplyRoleColour()
            {
                if (_coloured || !RoleCatalog.TryGetRole(_character.RoleTag, out var role)) return;
                _badge.style.borderLeftColor = RoleCatalog.Get(role).color;
                _coloured = true;
            }

            public void RefreshStatus()
            {
                if (_character == null || !_character.IsAlive) return;
                ApplyRoleColour();
                var tags = _character.Tags;
                string status = "";
                if (tags.HasTag(GameplayTags.State_Reloading)) status = "RELOADING";
                else if (tags.HasTag(GameplayTags.Status_Suppressed)) status = "PINNED";
                else if (tags.HasTag(GameplayTags.Status_Staggered) || tags.HasTag(GameplayTags.Status_Blinded)) status = "STUNNED";
                else if (tags.HasTag(GameplayTags.AIState_Retreating)) status = "FALLING BACK";
                else if (tags.HasTag(GameplayTags.AIState_Flanking)) status = "FLANKING";
                else if (tags.HasTag(GameplayTags.AIState_Supporting)) status = "HEALING";
                else if (tags.HasTag(GameplayTags.State_InCover)) status = "IN COVER";
                _status.text = status;
            }
        }
    }
}
