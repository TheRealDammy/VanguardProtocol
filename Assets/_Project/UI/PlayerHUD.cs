using UnityEngine;
using UnityEngine.UIElements;
using VanguardProtocol.Characters;

namespace VanguardProtocol.UI
{
    /// <summary>
    /// Operator panel (bottom left): name, role, armour and health, plus the two screen
    /// vignettes driven by the player's state: low health (pulsing red) and suppression (darkening
    /// edges that grow with incoming fire).
    /// </summary>
    [RequireComponent(typeof(UIDocument))]
    public class PlayerHUD : MonoBehaviour
    {
        [SerializeField] private CharacterBase _player;

        [Header("Low HP Vignette")]
        [SerializeField] private float _lowHPThreshold = 0.3f;
        [SerializeField] private float _pulseSpeed = 3f;

        private BarView _health;
        private BarView _armour;
        private VisualElement _armourRoot;
        private Label _name;
        private Label _role;
        private VisualElement _lowHealthVignette;
        private VisualElement _suppressionVignette;
        private float _maxArmour;

        private void Start()
        {
            var hud = Hud.Root(GetComponent<UIDocument>(), this);
            if (hud == null) return;

            _health = new BarView(hud.Q<VisualElement>("player-health")) { LowThreshold = _lowHPThreshold };
            _armourRoot = hud.Q<VisualElement>("player-armour");
            _armour = new BarView(_armourRoot);
            _name = hud.Q<Label>("player-name");
            _role = hud.Q<Label>("player-role");

            _lowHealthVignette = hud.Q<VisualElement>("low-health-vignette");
            _suppressionVignette = hud.Q<VisualElement>("suppression-vignette");
            var texture = new StyleBackground(Hud.VignetteTexture);
            if (_lowHealthVignette != null) _lowHealthVignette.style.backgroundImage = texture;
            if (_suppressionVignette != null) _suppressionVignette.style.backgroundImage = texture;

            if (_player == null) _player = FindAnyObjectByType<PlayerCharacter>();
            if (_player == null) return;

            _player.OnHealthChanged += HandleHealthChanged;
            _player.Attributes.armor.OnValueChanged += HandleArmourChanged;
            _maxArmour = Mathf.Max(1f, _player.Attributes.armor.CurrentValue);

            if (_name != null) _name.text = _player.DisplayName.ToUpperInvariant();
            if (_role != null) _role.text = "";

            _health.SetInstant(_player.GetHealthPercentage());
            RefreshHealth();
            RefreshArmour();
        }

        private void OnDestroy()
        {
            if (_player == null) return;
            _player.OnHealthChanged -= HandleHealthChanged;
            _player.Attributes.armor.OnValueChanged -= HandleArmourChanged;
        }

        private void HandleHealthChanged(float _, float __) => RefreshHealth();
        private void HandleArmourChanged(float _, float __) => RefreshArmour();

        private void RefreshHealth()
        {
            var a = _player.Attributes;
            _health?.Set(_player.GetHealthPercentage(), $"{Mathf.CeilToInt(a.health.CurrentValue)} / {Mathf.CeilToInt(a.maxHealth.CurrentValue)}");
        }

        private void RefreshArmour()
        {
            float armour = _player.Attributes.armor.CurrentValue;
            _maxArmour = Mathf.Max(_maxArmour, armour);
            _armour?.Set(armour / _maxArmour);
            Hud.Show(_armourRoot, armour > 0.5f); // only operators with armour show the strip
        }

        private void Update()
        {
            if (_player == null) return;

            // The role kit tags the player in its own Start; fill the label once it has
            if (_role != null && string.IsNullOrEmpty(_role.text) && RoleCatalog.TryGetRole(_player.RoleTag, out var role))
                _role.text = RoleCatalog.Get(role).role.ToString().ToUpperInvariant();

            if (_lowHealthVignette != null)
            {
                float frac = _player.GetHealthPercentage();
                float alpha = 0f;
                if (frac < _lowHPThreshold && _player.IsAlive)
                {
                    float pulse = (Mathf.Sin(Time.time * _pulseSpeed) + 1f) * 0.5f;
                    float severity = Mathf.InverseLerp(_lowHPThreshold, 0f, frac);
                    alpha = Mathf.Lerp(0.35f, 0.85f, severity) * (0.7f + 0.3f * pulse);
                }
                _lowHealthVignette.style.opacity = alpha;
            }

            if (_suppressionVignette != null)
                _suppressionVignette.style.opacity = _player.IsAlive ? _player.Suppression * 0.85f : 0f;
        }
    }
}
