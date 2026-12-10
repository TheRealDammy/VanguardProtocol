using UnityEngine;
using UnityEngine.UIElements;
using VanguardProtocol.Characters;
using VanguardProtocol.Combat;

namespace VanguardProtocol.UI
{
    /// <summary>
    /// Dynamic crosshair: gap opens per shot and while moving, tightens when aiming down sights,
    /// turns hostile red over an enemy (vp-crosshair--enemy). Hit markers live in CombatFeedbackUI.
    /// </summary>
    [RequireComponent(typeof(UIDocument))]
    public class CrosshairUI : MonoBehaviour
    {
        [Header("References")]
        [SerializeField] private AimTargetDetector _aimDetector;
        [SerializeField] private Combat.PlayerShooter _shooter;

        [Header("Shape")]
        [SerializeField] private float _lineLength = 8f;
        [SerializeField] private float _lineThickness = 2f;
        [SerializeField] private float _baseGap = 6f;

        [Header("Spread")]
        [SerializeField] private float _maxSpreadGap = 22f;
        [SerializeField] private float _spreadPerShot = 5f;
        [SerializeField] private float _spreadRecoverySpeed = 45f; // px/sec
        [SerializeField] private float _movingGap = 6f;
        [SerializeField] private float _adsGapMultiplier = 0.5f;

        private VisualElement _root, _top, _bottom, _left, _right;
        private PlayerInputHandler _input;
        private CharacterController _controller;
        private float _shotGap;

        private void Start()
        {
            var hud = Hud.Root(GetComponent<UIDocument>(), this);
            if (hud == null) return;
            _root = hud.Q<VisualElement>("crosshair");
            _top = hud.Q<VisualElement>("crosshair-top");
            _bottom = hud.Q<VisualElement>("crosshair-bottom");
            _left = hud.Q<VisualElement>("crosshair-left");
            _right = hud.Q<VisualElement>("crosshair-right");

            var player = FindAnyObjectByType<PlayerCharacter>();
            if (player != null)
            {
                if (_shooter == null) _shooter = player.GetComponent<Combat.PlayerShooter>();
                if (_aimDetector == null) _aimDetector = player.GetComponent<AimTargetDetector>();
                _input = player.GetComponent<PlayerInputHandler>();
                _controller = player.GetComponent<CharacterController>();
            }
            if (_shooter != null) _shooter.OnFired += HandleFired;
        }

        private void OnDestroy()
        {
            if (_shooter != null) _shooter.OnFired -= HandleFired;
        }

        private void HandleFired() => _shotGap = Mathf.Min(_maxSpreadGap, _shotGap + _spreadPerShot);

        private void Update()
        {
            if (_root == null) return;

            _shotGap = Mathf.Max(0f, _shotGap - _spreadRecoverySpeed * Time.deltaTime);
            float gap = _baseGap + _shotGap;
            if (_controller != null && new Vector2(_controller.velocity.x, _controller.velocity.z).sqrMagnitude > 1f) gap += _movingGap;
            if (_input != null && _input.ADSHeld) gap *= _adsGapMultiplier;

            Layout(_top, -_lineThickness / 2f, -(gap + _lineLength), _lineThickness, _lineLength);
            Layout(_bottom, -_lineThickness / 2f, gap, _lineThickness, _lineLength);
            Layout(_left, -(gap + _lineLength), -_lineThickness / 2f, _lineLength, _lineThickness);
            Layout(_right, gap, -_lineThickness / 2f, _lineLength, _lineThickness);

            _root.EnableInClassList("vp-crosshair--enemy", _aimDetector != null && _aimDetector.IsAimingAtEnemy);
            Hud.Show(_root, PlayerCharacter.CombatAllowed || !PlayerCharacter.MenuOpen);
        }

        private static void Layout(VisualElement e, float left, float top, float width, float height)
        {
            if (e == null) return;
            e.style.left = left;
            e.style.top = top;
            e.style.width = width;
            e.style.height = height;
        }
    }
}
