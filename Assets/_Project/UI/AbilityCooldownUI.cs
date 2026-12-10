using UnityEngine;
using UnityEngine.UIElements;
using VanguardProtocol.AbilitySystem;
using VanguardProtocol.Characters;

namespace VanguardProtocol.UI
{
    /// <summary>
    /// Q / E ability slots. Reads whatever ability sits in slot 0 and 1 on the player's ASC, so it
    /// works for every role. Radial cooldown sweep (CooldownIconElement), seconds remaining, a
    /// "ready" border, a flash on activation and a dimmed state while abilities are disabled.
    /// Icon priority: inspector override, the ability's own icon, then its name as text.
    /// </summary>
    [RequireComponent(typeof(UIDocument))]
    public class AbilityCooldownUI : MonoBehaviour
    {
        [SerializeField] private AbilitySystemComponent _asc;
        private CharacterBase _owner;
        [Tooltip("Optional override for slot 0 (Q). Empty = the ability's own icon or name.")]
        [SerializeField] private Texture2D _ability1Icon;
        [Tooltip("Optional override for slot 1 (E).")]
        [SerializeField] private Texture2D _ability2Icon;

        private Slot _q, _e;

        private void Start()
        {
            var hud = Hud.Root(GetComponent<UIDocument>(), this);
            if (hud == null) return;

            if (_asc == null)
            {
                var player = FindAnyObjectByType<PlayerCharacter>();
                if (player != null) _asc = player.AbilitySystem;
            }

            if (_asc != null) _owner = _asc.GetComponent<CharacterBase>();
            _q = new Slot(hud.Q<VisualElement>("ability-q"), _ability1Icon);
            _e = new Slot(hud.Q<VisualElement>("ability-e"), _ability2Icon);
            if (_asc != null) _asc.OnAbilityActivated += HandleActivated;
        }

        private void OnDestroy()
        {
            if (_asc != null) _asc.OnAbilityActivated -= HandleActivated;
        }

        private void HandleActivated(GameplayAbility ability)
        {
            if (_asc == null) return;
            if (ability == _asc.GetAbilityInSlot(0)) _q?.Flash();
            else if (ability == _asc.GetAbilityInSlot(1)) _e?.Flash();
        }

        private void Update()
        {
            if (_asc == null) return;
            bool blocked = _owner != null && _owner.Tags.HasTag(GameplayTags.Status_AbilityDisabled);
            _q?.Refresh(_asc, _asc.GetAbilityInSlot(0), blocked);
            _e?.Refresh(_asc, _asc.GetAbilityInSlot(1), blocked);
        }

        private class Slot
        {
            private readonly VisualElement _root;
            private readonly VisualElement _icon;
            private readonly CooldownIconElement _sweep;
            private readonly Label _name;
            private readonly Label _timer;
            private readonly Texture2D _override;
            private GameplayAbility _bound;

            public Slot(VisualElement root, Texture2D overrideIcon)
            {
                _root = root;
                _override = overrideIcon;
                if (root == null) return;
                _icon = root.Q<VisualElement>(className: "vp-ability__icon");
                _name = root.Q<Label>(className: "vp-ability__name");
                _timer = root.Q<Label>(className: "vp-ability__timer");

                // Radial sweep is drawn with Painter2D, so it's the one element made in code
                var host = root.Q<VisualElement>(className: "vp-ability__cooldown");
                if (host != null)
                {
                    _sweep = new CooldownIconElement { pickingMode = PickingMode.Ignore };
                    _sweep.style.position = Position.Absolute;
                    _sweep.style.left = 0; _sweep.style.top = 0; _sweep.style.right = 0; _sweep.style.bottom = 0;
                    host.Add(_sweep);
                }
            }

            public void Flash()
            {
                if (_root == null) return;
                _root.AddToClassList("vp-ability--flash");
                _root.schedule.Execute(() => _root.RemoveFromClassList("vp-ability--flash")).StartingIn(150);
            }

            public void Refresh(AbilitySystemComponent asc, GameplayAbility ability, bool blocked)
            {
                if (_root == null) return;
                if (ability != _bound) Bind(ability);

                if (ability == null)
                {
                    if (_sweep != null) _sweep.Fraction = 0f;
                    if (_timer != null) _timer.text = "";
                    _root.RemoveFromClassList("vp-ability--ready");
                    return;
                }

                float remaining = ability.GetCooldownRemaining(asc);
                float total = ability.GetEffectiveCooldown(asc);
                bool ready = remaining <= 0f && !blocked;

                if (_sweep != null) _sweep.Fraction = total > 0f ? remaining / total : 0f;
                if (_timer != null) _timer.text = remaining > 0f ? (remaining >= 1f ? Mathf.CeilToInt(remaining).ToString() : remaining.ToString("0.0")) : "";
                _root.EnableInClassList("vp-ability--ready", ready);
                _root.EnableInClassList("vp-ability--blocked", blocked);
            }

            private void Bind(GameplayAbility ability)
            {
                _bound = ability;
                Texture2D texture = _override != null ? _override : ability != null ? ability.icon : null;
                if (_icon != null) _icon.style.backgroundImage = texture != null ? new StyleBackground(texture) : new StyleBackground(StyleKeyword.None);
                if (_name != null) _name.text = texture == null && ability != null ? ability.abilityName : "";
            }
        }
    }
}
