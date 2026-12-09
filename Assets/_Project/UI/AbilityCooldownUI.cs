using UnityEngine;
using UnityEngine.UIElements;
using VanguardProtocol.AbilitySystem;
using VanguardProtocol.Characters;

namespace VanguardProtocol.UI
{
    /// <summary>
    /// Q / E cooldown icons. Reads whatever ability sits in slot 0 and 1 on the player's ASC, so
    /// it works for every role. Icon priority: inspector override, the ability's own icon, then
    /// the ability name as text.
    /// </summary>
    [RequireComponent(typeof(UIDocument))]
    public class AbilityCooldownUI : MonoBehaviour
    {
        [Header("References")]
        [SerializeField] private AbilitySystemComponent _asc;

        [Header("Layout")]
        [SerializeField] private float _iconSize = 56f;
        [SerializeField] private float _iconGap = 12f;

        [Header("Icons")]
        [Tooltip("Optional override for slot 0 (Q). Empty = the ability's own icon or name.")]
        [SerializeField] private Texture2D _ability1Icon;
        [Tooltip("Optional override for slot 1 (E).")]
        [SerializeField] private Texture2D _ability2Icon;

        private AbilityIcon _icon1; // slot 0 (Q)
        private AbilityIcon _icon2; // slot 1 (E)

        private void Awake()
        {
            BuildUI();
        }

        private void Start()
        {
            if (_asc == null)
            {
                var player = FindAnyObjectByType<PlayerCharacter>();
                if (player != null) _asc = player.AbilitySystem;
            }
        }

        private void Update()
        {
            UpdateIcon(_icon1, 0, _ability1Icon);
            UpdateIcon(_icon2, 1, _ability2Icon);
        }

        private void BuildUI()
        {
            var root = GetComponent<UIDocument>().rootVisualElement;

            var container = new VisualElement();
            container.style.position = Position.Absolute;
            container.style.bottom = 30f;
            container.style.right = 30f;
            container.style.flexDirection = FlexDirection.Row;
            container.pickingMode = PickingMode.Ignore;

            _icon1 = CreateIcon("Q");
            _icon2 = CreateIcon("E");

            container.Add(_icon1.Root);

            var spacer = new VisualElement();
            spacer.style.width = _iconGap;
            container.Add(spacer);

            container.Add(_icon2.Root);

            root.Add(container);
        }

        private AbilityIcon CreateIcon(string keyLabel)
        {
            var root = new VisualElement();
            root.style.width = _iconSize;
            root.style.height = _iconSize;
            root.style.overflow = Overflow.Hidden;
            root.style.backgroundColor = new Color(0f, 0f, 0f, 0.45f);
            root.pickingMode = PickingMode.Ignore;

            // Icon image — fills the square; assigned once the slot's ability is known
            var iconElement = new VisualElement();
            iconElement.style.position = Position.Absolute;
            iconElement.style.left = 0; iconElement.style.top = 0;
            iconElement.style.right = 0; iconElement.style.bottom = 0;
            iconElement.style.backgroundSize = new StyleBackgroundSize(new BackgroundSize(BackgroundSizeType.Cover));
            iconElement.pickingMode = PickingMode.Ignore;
            root.Add(iconElement);

            // Fallback: ability name when there is no icon
            var nameLabel = new Label("");
            nameLabel.style.position = Position.Absolute;
            nameLabel.style.left = 2; nameLabel.style.right = 2;
            nameLabel.style.bottom = 2;
            nameLabel.style.fontSize = 9f;
            nameLabel.style.whiteSpace = WhiteSpace.Normal;
            nameLabel.style.unityTextAlign = TextAnchor.LowerCenter;
            nameLabel.style.color = new Color(1f, 1f, 1f, 0.85f);
            nameLabel.pickingMode = PickingMode.Ignore;
            root.Add(nameLabel);

            var key = new Label(keyLabel);
            key.style.position = Position.Absolute;
            key.style.left = 3; key.style.top = 1;
            key.style.fontSize = 10f;
            key.style.color = new Color(1f, 1f, 1f, 0.7f);
            key.pickingMode = PickingMode.Ignore;
            root.Add(key);

            var overlay = new CooldownIconElement();
            overlay.style.position = Position.Absolute;
            overlay.style.left = 0; overlay.style.top = 0;
            overlay.style.right = 0; overlay.style.bottom = 0;
            root.Add(overlay);

            var timer = new Label("");
            timer.style.position = Position.Absolute;
            timer.style.left = 0; timer.style.right = 0;
            timer.style.top = 0; timer.style.bottom = 0;
            timer.style.unityTextAlign = TextAnchor.MiddleCenter;
            timer.style.fontSize = 18f;
            timer.style.color = Color.white;
            root.Add(timer);

            return new AbilityIcon { Root = root, Image = iconElement, NameLabel = nameLabel, Overlay = overlay, TimerLabel = timer };
        }

        private void UpdateIcon(AbilityIcon icon, int slot, Texture2D overrideIcon)
        {
            if (_asc == null) return;

            var ability = _asc.GetAbilityInSlot(slot);
            if (ability != icon.Bound) Bind(icon, ability, overrideIcon);
            if (ability == null)
            {
                icon.Overlay.Fraction = 0f;
                icon.TimerLabel.text = "";
                return;
            }

            float remaining = ability.GetCooldownRemaining(_asc);
            float total = ability.GetEffectiveCooldown(_asc);

            float fraction = total > 0f ? remaining / total : 0f;
            icon.Overlay.Fraction = fraction;

            icon.TimerLabel.text = remaining > 0.1f
                ? Mathf.CeilToInt(remaining).ToString()
                : "";
        }

        private static void Bind(AbilityIcon icon, GameplayAbility ability, Texture2D overrideIcon)
        {
            icon.Bound = ability;
            Texture2D texture = overrideIcon != null ? overrideIcon : ability != null ? ability.icon : null;
            icon.Image.style.backgroundImage = texture != null ? new StyleBackground(texture) : new StyleBackground(StyleKeyword.None);
            icon.NameLabel.text = texture == null && ability != null ? ability.abilityName : "";
        }

        private class AbilityIcon
        {
            public GameplayAbility Bound;
            public VisualElement Image;
            public Label NameLabel;
            public VisualElement Root;
            public CooldownIconElement Overlay;
            public Label TimerLabel;
        }
    }
}