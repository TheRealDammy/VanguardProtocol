using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;
using VanguardProtocol.Characters;
using VanguardProtocol.Combat;

namespace VanguardProtocol.UI
{
    /// <summary>
    /// Moment-to-moment combat feedback for the player:
    ///   Hit markers      white X on hit, red on a kill
    ///   Damage numbers   float up from the hit point (world-projected)
    ///   Damage direction red wedges around the crosshair pointing at whoever is shooting you,
    ///                    tracking them as you turn
    /// </summary>
    [RequireComponent(typeof(UIDocument))]
    public class CombatFeedbackUI : MonoBehaviour
    {
        [SerializeField] private float _hitmarkerTime = 0.22f;
        [SerializeField] private float _killmarkerTime = 0.5f;
        [SerializeField] private float _damageNumberTime = 0.9f;
        [SerializeField] private float _bigHitThreshold = 40f;
        [SerializeField] private float _directionTime = 1.3f;

        private PlayerCharacter _player;
        private WeaponComponent _weapon;
        private Camera _camera;

        private VisualElement _hitmarker;
        private VisualElement _worldLayer;
        private VisualElement _directionLayer;
        private float _hitmarkerUntil;
        private float _hitmarkerDuration;

        private struct DamageNumber { public Label label; public Vector3 world; public float born; }
        private class Indicator { public VisualElement element; public CharacterBase source; public Vector3 lastPosition; public float born; }

        private readonly List<DamageNumber> _numbers = new List<DamageNumber>();
        private readonly List<Indicator> _indicators = new List<Indicator>();

        private void Start()
        {
            var hud = Hud.Root(GetComponent<UIDocument>(), this);
            if (hud == null) return;
            _hitmarker = hud.Q<VisualElement>("hitmarker");
            _worldLayer = hud.Q<VisualElement>("world-layer");
            _directionLayer = hud.Q<VisualElement>("damage-indicators");
            LayoutHitmarker(hud);

            _player = FindAnyObjectByType<PlayerCharacter>();
            if (_player == null) return;
            _weapon = _player.GetComponent<WeaponComponent>();
            if (_weapon != null) _weapon.OnHitAt += HandleHit;
            _player.OnDamageTaken += HandleDamaged;
        }

        private void OnDestroy()
        {
            if (_weapon != null) _weapon.OnHitAt -= HandleHit;
            if (_player != null) _player.OnDamageTaken -= HandleDamaged;
        }

        private static void LayoutHitmarker(VisualElement hud)
        {
            void Arm(string name, float left, float top, float width, float height)
            {
                var arm = hud.Q<VisualElement>(name);
                if (arm == null) return;
                arm.style.left = left; arm.style.top = top; arm.style.width = width; arm.style.height = height;
            }
            Arm("hitmarker-n", -1f, -13f, 2f, 7f);
            Arm("hitmarker-s", -1f, 6f, 2f, 7f);
            Arm("hitmarker-e", 6f, -1f, 7f, 2f);
            Arm("hitmarker-w", -13f, -1f, 7f, 2f);
        }

        // ------------------------------------------------------------------ Events

        private void HandleHit(CharacterBase target, Vector3 point, float damage)
        {
            bool kill = target != null && !target.IsAlive;
            if (_hitmarker != null)
            {
                _hitmarkerDuration = kill ? _killmarkerTime : _hitmarkerTime;
                _hitmarkerUntil = Time.time + _hitmarkerDuration;
                _hitmarker.EnableInClassList("vp-hitmarker--kill", kill);
            }

            if (_worldLayer == null) return;
            var label = Hud.Label(Mathf.RoundToInt(damage).ToString(), "vp-world-marker", "vp-damage-number");
            if (damage >= _bigHitThreshold || kill) label.AddToClassList("vp-damage-number--big");
            Vector3 jitter = new Vector3(Random.Range(-0.25f, 0.25f), Random.Range(0f, 0.3f), 0f);
            _numbers.Add(new DamageNumber { label = label, world = point + jitter, born = Time.time });
            _worldLayer.Add(label);
        }

        private void HandleDamaged(CharacterBase source, float amount)
        {
            if (source == null || _directionLayer == null) return;
            foreach (var existing in _indicators)
            {
                if (existing.source != source) continue;
                existing.born = Time.time; // refresh
                existing.lastPosition = source.transform.position;
                return;
            }

            var element = Hud.Element("vp-damage-dir");
            element.Add(Hud.Element("vp-damage-dir__wedge"));
            _directionLayer.Add(element);
            _indicators.Add(new Indicator { element = element, source = source, lastPosition = source.transform.position, born = Time.time });
        }

        // ------------------------------------------------------------------ Per frame

        private void Update()
        {
            if (_camera == null) _camera = Camera.main;

            if (_hitmarker != null)
                _hitmarker.style.opacity = Time.time < _hitmarkerUntil ? Mathf.Clamp01((_hitmarkerUntil - Time.time) / _hitmarkerDuration * 1.5f) : 0f;

            for (int i = _numbers.Count - 1; i >= 0; i--)
            {
                var n = _numbers[i];
                float age = Time.time - n.born;
                if (age >= _damageNumberTime) { n.label.RemoveFromHierarchy(); _numbers.RemoveAt(i); continue; }
                var p = Hud.WorldToPanel(_worldLayer, n.world + Vector3.up * age * 1.3f, _camera);
                n.label.visible = p.HasValue;
                if (p.HasValue) Hud.Place(n.label, p.Value);
                n.label.style.opacity = 1f - age / _damageNumberTime;
            }

            for (int i = _indicators.Count - 1; i >= 0; i--)
            {
                var ind = _indicators[i];
                float age = Time.time - ind.born;
                if (age >= _directionTime || _player == null || _camera == null)
                {
                    ind.element.RemoveFromHierarchy();
                    _indicators.RemoveAt(i);
                    continue;
                }
                if (ind.source != null && ind.source.IsAlive) ind.lastPosition = ind.source.transform.position;

                Vector3 toSource = Vector3.ProjectOnPlane(ind.lastPosition - _player.transform.position, Vector3.up);
                Vector3 forward = Vector3.ProjectOnPlane(_camera.transform.forward, Vector3.up);
                float angle = Vector3.SignedAngle(forward, toSource, Vector3.up);
                ind.element.style.rotate = new Rotate(Angle.Degrees(angle));
                ind.element.style.opacity = 1f - age / _directionTime;
            }
        }
    }
}
