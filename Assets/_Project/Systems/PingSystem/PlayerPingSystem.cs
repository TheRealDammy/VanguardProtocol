using System;
using UnityEngine;
using VanguardProtocol.AbilitySystem;
using VanguardProtocol.AbilitySystem.Abilities;
using VanguardProtocol.Characters;
using VanguardProtocol.Combat;

namespace VanguardProtocol.Systems
{
    public enum PingType { Enemy, Position, Danger }

    /// <summary>
    /// The player's only command channel to AI teammates (GDD 6.2). One context-sensitive button:
    ///   enemy under the crosshair -> Ping Enemy   (allies focus that target for 5s)
    ///   anything else             -> Ping Position (allies move there)
    ///   double-tap                -> Ping Danger  (allies aid the player for 4s)
    /// Each ping is a Gameplay Event sent to the Blue team through TeamManager; allies react in
    /// RoleAIController.HandleGameplayEvent. Nothing here knows about the AI.
    /// </summary>
    [RequireComponent(typeof(PlayerCharacter))]
    public class PlayerPingSystem : MonoBehaviour
    {
        [SerializeField] private float _maxRange = 80f;
        [SerializeField] private float _doubleTapWindow = 0.35f;
        [SerializeField] private float _cooldown = 0.5f;
        [SerializeField] private float _enemyAssistRadius = 1.5f; // forgiving aim: spherecast radius for enemy pings

        [Header("Marker colours")]
        [SerializeField] private Color _enemyColour = new Color(1f, 0.25f, 0.2f, 0.9f);
        [SerializeField] private Color _positionColour = new Color(0.3f, 0.8f, 1f, 0.9f);
        [SerializeField] private Color _dangerColour = new Color(1f, 0.75f, 0.1f, 0.9f);

        public static event Action<CharacterBase, PingType, Vector3, CharacterBase> OnPing; // (pinger, type, location, target)

        private PlayerCharacter _player;
        private PlayerInputHandler _input;
        private Camera _camera;
        private float _lastPressTime = -999f;
        private float _nextAllowedTime;
        private bool _pendingSingle;

        private void Awake()
        {
            _player = GetComponent<PlayerCharacter>();
            _input = GetComponent<PlayerInputHandler>();
        }

        private void Start() => _camera = Camera.main;

        private void Update()
        {
            if (_player == null || !_player.IsAlive || _input == null) return;
            if (_camera == null) _camera = Camera.main;

            if (_input.PingPressed)
            {
                if (Time.time - _lastPressTime <= _doubleTapWindow)
                {
                    _pendingSingle = false;
                    _lastPressTime = -999f;
                    Send(PingType.Danger, _player.transform.position, null);
                    return;
                }
                _lastPressTime = Time.time;
                _pendingSingle = true;
            }

            // Single ping resolves once the double-tap window closes
            if (_pendingSingle && Time.time - _lastPressTime > _doubleTapWindow)
            {
                _pendingSingle = false;
                ResolveSinglePing();
            }
        }

        private void ResolveSinglePing()
        {
            if (_camera == null) return;
            Ray ray = _camera.ScreenPointToRay(new Vector3(Screen.width * 0.5f, Screen.height * 0.5f));

            // Enemy ping: forgiving spherecast so the player doesn't need pixel-perfect aim
            var sphereHits = Physics.SphereCastAll(ray.origin, _enemyAssistRadius, ray.direction, _maxRange,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            CharacterBase enemy = null;
            float nearest = float.MaxValue;
            foreach (var hit in sphereHits)
            {
                var c = hit.collider.GetComponentInParent<CharacterBase>();
                if (c == null || !c.IsAlive || !AbilityCombatUtils.IsEnemy(_player, c)) continue;
                if (hit.distance >= nearest) continue;
                if (!AbilityCombatUtils.HasLineOfSight(_player.AimPoint, c)) continue;
                nearest = hit.distance;
                enemy = c;
            }

            if (enemy != null)
            {
                Send(PingType.Enemy, enemy.transform.position, enemy);
                return;
            }

            // Position ping: first world hit that isn't us
            Vector3 point = ray.GetPoint(Mathf.Min(_maxRange, 30f));
            float best = float.MaxValue;
            foreach (var hit in Physics.RaycastAll(ray.origin, ray.direction, _maxRange, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            {
                if (hit.distance >= best || hit.collider.GetComponentInParent<CharacterBase>() == _player) continue;
                best = hit.distance;
                point = hit.point;
            }
            Send(PingType.Position, point, null);
        }

        private void Send(PingType type, Vector3 location, CharacterBase target)
        {
            if (Time.time < _nextAllowedTime) return;
            _nextAllowedTime = Time.time + _cooldown;

            GameplayTag eventTag = type switch
            {
                PingType.Enemy => GameplayTags.Event_PingEnemy,
                PingType.Danger => GameplayTags.Event_PingDanger,
                _ => GameplayTags.Event_PingPosition
            };

            var tm = TeamManager.Instance;
            if (tm != null)
            {
                if (!tm.TryGetTeam(_player, out Team team)) team = Team.Blue;
                tm.SendGameplayEventToTeam(team, eventTag,
                    new GameplayEventData { instigator = _player, target = target, location = location }, exclude: _player);
            }

            ShowMarker(type, location, target);
            OnPing?.Invoke(_player, type, location, target);
        }

        private void ShowMarker(PingType type, Vector3 location, CharacterBase target)
        {
            switch (type)
            {
                case PingType.Enemy:
                    var beam = TimedVisual.Beam(location, _enemyColour, 5f, 4f);
                    if (beam != null && target != null) beam.Following(target.transform);
                    break;
                case PingType.Position:
                    TimedVisual.GroundMarker(location, 1.2f, _positionColour, 4f);
                    TimedVisual.Beam(location, _positionColour, 4f, 3f);
                    break;
                case PingType.Danger:
                    TimedVisual.Pulse(location + Vector3.up, 4f, _dangerColour, 0.6f);
                    var marker = TimedVisual.GroundMarker(location, 1.5f, _dangerColour, 4f);
                    if (marker != null) marker.Following(_player.transform);
                    break;
            }
        }
    }
}
