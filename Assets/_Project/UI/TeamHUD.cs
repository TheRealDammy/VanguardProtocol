using System.Collections.Generic;
using System.Text.RegularExpressions;
using UnityEngine;
using UnityEngine.UIElements;
using VanguardProtocol.AbilitySystem;
using VanguardProtocol.AI.Planning;
using VanguardProtocol.Characters;
using VanguardProtocol.Combat;
using VanguardProtocol.Systems;

namespace VanguardProtocol.UI
{
    /// <summary>
    /// Squad cards (top left), one per AI teammate. Everything you need to lean on your squad
    /// without looking for them: health (with number) and armour, ammo or reload, Q/E ability
    /// readiness, what the AI is doing right now (its GOAP action: FLANKING, SUPPRESSING, HEALING...),
    /// and distance plus a direction arrow relative to your camera.
    /// </summary>
    [RequireComponent(typeof(UIDocument))]
    public class TeamHUD : MonoBehaviour
    {
        [SerializeField] private CharacterBase _localPlayer; // excluded from roster
        [SerializeField] private Team _team = Team.Blue;
        [SerializeField] private float _heavyDamageThreshold = 0.12f;
        [SerializeField] private float _lowAmmoFraction = 0.25f;

        private VisualElement _panel;
        private Camera _camera;
        private readonly Dictionary<CharacterBase, Card> _cards = new Dictionary<CharacterBase, Card>();

        private void Start()
        {
            _panel = Hud.Root(GetComponent<UIDocument>(), this)?.Q<VisualElement>("squad-panel");
            if (_panel == null) return;

            if (_localPlayer == null) _localPlayer = FindAnyObjectByType<PlayerCharacter>();
            var tm = TeamManager.Instance;
            if (tm == null) return;

            tm.OnCharacterRegistered += HandleRegistered;
            foreach (var c in tm.GetTeamMembers(_team)) AddCard(c);
            _panel.schedule.Execute(Refresh).Every(100);
        }

        private void OnDestroy()
        {
            if (TeamManager.Instance != null) TeamManager.Instance.OnCharacterRegistered -= HandleRegistered;
            foreach (var card in _cards.Values) card.Unbind();
        }

        private void HandleRegistered(CharacterBase character, Team team)
        {
            if (team == _team) AddCard(character);
        }

        private void AddCard(CharacterBase character)
        {
            if (character == null || character == _localPlayer || _cards.ContainsKey(character)) return;
            var card = new Card(character, _heavyDamageThreshold, _lowAmmoFraction);
            _cards[character] = card;
            _panel.Add(card.Root);
        }

        private void Refresh()
        {
            if (_camera == null) _camera = Camera.main;
            foreach (var card in _cards.Values) card.Refresh(_localPlayer, _camera);
        }

        // ------------------------------------------------------------------ Card

        private class Card
        {
            public readonly VisualElement Root;

            private readonly CharacterBase _character;
            private readonly WeaponComponent _weapon;
            private readonly GoapAgent _agent;
            private readonly float _heavyThreshold;
            private readonly float _lowAmmo;

            private readonly Label _badge, _role, _distance, _arrow, _action, _ammo;
            private readonly BarView _health;
            private readonly VisualElement _armourRoot;
            private readonly BarView _armour;
            private readonly VisualElement[] _abilityPips = new VisualElement[2];
            private readonly VisualElement[] _abilityFills = new VisualElement[2];
            private float _maxArmour = 1f;
            private bool _coloured;

            public Card(CharacterBase character, float heavyThreshold, float lowAmmo)
            {
                _character = character;
                _heavyThreshold = heavyThreshold;
                _lowAmmo = lowAmmo;
                _weapon = character.GetComponent<WeaponComponent>();
                _agent = character.GetComponent<GoapAgent>();

                Root = Hud.Element("vp-squad-card");

                string initial = character.DisplayName.Length > 0 ? character.DisplayName.Substring(0, 1) : "?";
                _badge = Hud.Label(initial, "vp-squad-card__badge");
                Root.Add(_badge);

                var body = Hud.Element("vp-squad-card__body");
                Root.Add(body);

                // Row 1: name, role | distance + arrow
                var top = Hud.Element("vp-squad-card__row");
                var nameGroup = Hud.Element("vp-squad-card__row");
                nameGroup.Add(Hud.Label(character.DisplayName.ToUpperInvariant(), "vp-squad-card__name"));
                _role = Hud.Label("", "vp-squad-card__role");
                nameGroup.Add(_role);
                top.Add(nameGroup);
                var distanceGroup = Hud.Element("vp-squad-card__row");
                _distance = Hud.Label("", "vp-squad-card__distance");
                _arrow = Hud.Label("^", "vp-squad-card__arrow");
                distanceGroup.Add(_distance);
                distanceGroup.Add(_arrow);
                top.Add(distanceGroup);
                body.Add(top);

                // Row 2: armour strip + health bar with number
                var bars = Hud.Element("vp-squad-card__bars");
                _armourRoot = Hud.Bar(false, "vp-bar--thin", "vp-bar--armour", "vp-squad-card__armour");
                _armour = new BarView(_armourRoot);
                bars.Add(_armourRoot);
                var hp = Hud.Bar(true, "vp-squad-card__hp");
                var hpText = hp.Q<Label>(className: "vp-bar__text");
                if (hpText != null) hpText.AddToClassList("vp-squad-card__hp-text");
                _health = new BarView(hp) { LowThreshold = 0.3f };
                _health.SetInstant(character.GetHealthPercentage());
                bars.Add(hp);
                body.Add(bars);

                // Row 3: current action | ammo + ability pips
                var bottom = Hud.Element("vp-squad-card__row");
                _action = Hud.Label("", "vp-squad-card__action");
                bottom.Add(_action);
                var right = Hud.Element("vp-squad-card__row");
                _ammo = Hud.Label("", "vp-squad-card__ammo");
                right.Add(_ammo);
                var abilities = Hud.Element("vp-squad-card__abilities");
                for (int i = 0; i < 2; i++)
                {
                    _abilityPips[i] = Hud.Element("vp-mini-ability");
                    _abilityFills[i] = Hud.Element("vp-mini-ability__fill");
                    _abilityPips[i].Add(_abilityFills[i]);
                    abilities.Add(_abilityPips[i]);
                }
                right.Add(abilities);
                bottom.Add(right);
                body.Add(bottom);

                _maxArmour = Mathf.Max(1f, character.Attributes.armor.CurrentValue);
                character.OnDamageTaken += HandleDamage;
                character.OnDeath += HandleDeath;
            }

            public void Unbind()
            {
                if (_character == null) return;
                _character.OnDamageTaken -= HandleDamage;
                _character.OnDeath -= HandleDeath;
            }

            private void HandleDamage(CharacterBase source, float amount)
            {
                float max = _character.Attributes.maxHealth.CurrentValue;
                if (max <= 0f || amount / max < _heavyThreshold) return;
                Root.AddToClassList("vp-squad-card--hit");
                Root.schedule.Execute(() => Root.RemoveFromClassList("vp-squad-card--hit")).StartingIn(220);
            }

            private void HandleDeath(CharacterBase _)
            {
                Root.AddToClassList("vp-squad-card--down");
                Root.RemoveFromClassList("vp-squad-card--critical");
                _health.Set(0f, "DOWN");
                _action.text = "K.I.A.";
                _ammo.text = "";
                _distance.text = "";
                _arrow.text = "";
            }

            public void Refresh(CharacterBase player, Camera camera)
            {
                if (_character == null || !_character.IsAlive) return;
                ApplyRole();

                // Health / armour
                var a = _character.Attributes;
                float hp = _character.GetHealthPercentage();
                _health.Set(hp, $"{Mathf.CeilToInt(a.health.CurrentValue)}");
                Root.EnableInClassList("vp-squad-card--critical", hp < 0.3f);
                float armour = a.armor.CurrentValue;
                _maxArmour = Mathf.Max(_maxArmour, armour);
                _armour.Set(armour / _maxArmour);
                Hud.Show(_armourRoot, armour > 0.5f);

                // Ammo
                if (_weapon != null)
                {
                    bool reloading = _weapon.IsReloading;
                    _ammo.text = reloading ? "RELOAD" : $"{_weapon.Ammo}/{_weapon.MagazineSize}";
                    _ammo.EnableInClassList("vp-squad-card__ammo--empty", reloading || _weapon.Ammo == 0);
                    _ammo.EnableInClassList("vp-squad-card__ammo--low", !reloading && _weapon.Ammo > 0 && _weapon.AmmoFraction <= _lowAmmo);
                }

                // Abilities: fill shows cooldown progress, border lights up when ready
                var asc = _character.AbilitySystem;
                bool blocked = _character.Tags.HasTag(GameplayTags.Status_AbilityDisabled);
                for (int i = 0; i < 2; i++)
                {
                    var ability = asc != null ? asc.GetAbilityInSlot(i) : null;
                    Hud.Show(_abilityPips[i], ability != null);
                    if (ability == null) continue;
                    float total = ability.GetEffectiveCooldown(asc);
                    float remaining = ability.GetCooldownRemaining(asc);
                    bool ready = remaining <= 0f && !blocked;
                    _abilityPips[i].EnableInClassList("vp-mini-ability--ready", ready);
                    _abilityFills[i].style.height = Length.Percent(ready ? 0f : (total > 0f ? (1f - remaining / total) * 100f : 0f));
                }

                // What it's doing
                _action.text = StatusOf(_character, _agent, out bool alert);
                _action.EnableInClassList("vp-squad-card__action--alert", alert);

                // Where it is, relative to where you're looking
                if (player != null && camera != null)
                {
                    Vector3 to = _character.transform.position - player.transform.position;
                    _distance.text = $"{Mathf.RoundToInt(to.magnitude)}m";
                    Vector3 forward = Vector3.ProjectOnPlane(camera.transform.forward, Vector3.up);
                    float angle = Vector3.SignedAngle(forward, Vector3.ProjectOnPlane(to, Vector3.up), Vector3.up);
                    _arrow.style.rotate = new Rotate(Angle.Degrees(angle));
                }
            }

            private void ApplyRole()
            {
                if (_coloured || !RoleCatalog.TryGetRole(_character.RoleTag, out var role)) return;
                var info = RoleCatalog.Get(role);
                _badge.style.borderLeftColor = info.color;
                _role.text = info.role.ToString().ToUpperInvariant();
                _coloured = true;
            }
        }

        // ------------------------------------------------------------------ Status text

        private static readonly Dictionary<string, string> ActionNames = new Dictionary<string, string>
        {
            { "GoToFiringPosition", "MOVING UP" },
            { "EngageFromPosition", "ENGAGING" },
            { "AttackInOpen", "ASSAULTING" },
            { "Flank", "FLANKING" },
            { "Push", "PUSHING" },
            { "Suppress", "SUPPRESSING" },
            { "Investigate", "SEARCHING" },
            { "Reload", "RELOADING" },
            { "TakeCover", "TAKING COVER" },
            { "Retreat", "FALLING BACK" },
            { "HealAlly", "HEALING" },
            { "TakeOverwatch", "OVERWATCH" },
            { "Ambush", "AMBUSHING" }
        };

        /// <summary>Status effects first (they explain everything else), then the current GOAP action.</summary>
        public static string StatusOf(CharacterBase c, GoapAgent agent, out bool alert)
        {
            alert = true;
            var t = c.Tags;
            if (t.HasTag(GameplayTags.Status_Staggered) || t.HasTag(GameplayTags.Status_Blinded)) return "STUNNED";
            if (t.HasTag(GameplayTags.Status_Suppressed)) return "PINNED DOWN";
            if (t.HasTag(GameplayTags.State_Reloading)) return "RELOADING";
            alert = false;

            var action = agent != null ? agent.CurrentAction : null;
            if (action != null) return ActionNames.TryGetValue(action.Id, out var name) ? name : Readable(action.Id);
            if (t.HasTag(GameplayTags.AIState_Retreating)) return "FALLING BACK";
            if (t.HasTag(GameplayTags.State_InCombat)) return "IN COMBAT";
            return "FOLLOWING";
        }

        /// <summary>"NeuralDisruptor" -> "NEURAL DISRUPTOR".</summary>
        public static string Readable(string id) => Regex.Replace(id, "(?<=[a-z])([A-Z])", " $1").ToUpperInvariant();
    }
}
