using UnityEngine;
using UnityEngine.UIElements;
using VanguardProtocol.AbilitySystem;
using VanguardProtocol.Characters;
using VanguardProtocol.Combat;

namespace VanguardProtocol.UI
{
    /// <summary>
    /// Readout above the crosshair for the enemy under it: name, health and the state that
    /// matters for a decision right now (reloading = push, pinned = flank, in cover = suppress).
    /// </summary>
    [RequireComponent(typeof(UIDocument))]
    public class EnemyTargetHUD : MonoBehaviour
    {
        [SerializeField] private AimTargetDetector _aimDetector;
        [Tooltip("Keep showing the last target this long after the crosshair leaves it.")]
        [SerializeField] private float _linger = 0.6f;

        private VisualElement _root;
        private Label _name;
        private Label _status;
        private BarView _bar;
        private CharacterBase _tracked;
        private float _lastOnTarget;

        private void Start()
        {
            var hud = Hud.Root(GetComponent<UIDocument>(), this);
            if (hud == null) return;
            _root = hud.Q<VisualElement>("target-info");
            _name = hud.Q<Label>("target-name");
            _status = hud.Q<Label>("target-status");
            _bar = new BarView(hud.Q<VisualElement>("target-bar"));

            if (_aimDetector == null)
            {
                var player = FindAnyObjectByType<PlayerCharacter>();
                if (player != null) _aimDetector = player.GetComponent<AimTargetDetector>();
            }
        }

        private void Update()
        {
            if (_root == null || _aimDetector == null) return;

            var target = _aimDetector.IsAimingAtEnemy ? _aimDetector.CurrentTarget : null;
            if (target != null && target.IsAlive)
            {
                if (target != _tracked)
                {
                    _tracked = target;
                    _bar.SetInstant(target.GetHealthPercentage());
                    if (_name != null) _name.text = target.DisplayName.ToUpperInvariant();
                }
                _lastOnTarget = Time.time;
            }

            bool show = _tracked != null && _tracked.IsAlive && Time.time - _lastOnTarget < _linger;
            _root.EnableInClassList("vp-visible", show);
            if (!show) return;

            _bar.Set(_tracked.GetHealthPercentage());
            if (_status != null) _status.text = StatusOf(_tracked);
        }

        private static string StatusOf(CharacterBase c)
        {
            var t = c.Tags;
            if (t.HasTag(GameplayTags.State_Reloading)) return "RELOADING";
            if (t.HasTag(GameplayTags.Status_Suppressed)) return "PINNED";
            if (t.HasTag(GameplayTags.Status_Blinded)) return "BLINDED";
            if (t.HasTag(GameplayTags.Status_Staggered)) return "STAGGERED";
            if (t.HasTag(GameplayTags.Status_Marked)) return "MARKED";
            if (t.HasTag(GameplayTags.State_InCover)) return "IN COVER";
            return "";
        }
    }
}
