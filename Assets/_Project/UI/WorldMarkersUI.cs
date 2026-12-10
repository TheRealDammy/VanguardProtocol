using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;
using VanguardProtocol.AI.Perception;
using VanguardProtocol.AI.Squads;
using VanguardProtocol.Characters;
using VanguardProtocol.Systems;

namespace VanguardProtocol.UI
{
    /// <summary>
    /// Screen-projected markers in the HUD's world layer. This is where the AI becomes readable:
    ///   Nameplates  teammates' names and health above their heads
    ///   Callouts    squad voice lines as speech bubbles ("Flanking!", "Reloading!", "Cover me!")
    ///   Alerts      a red "!" over an enemy the moment it has acquired the player: the reaction
    ///               window made visible, so the player knows who is about to shoot
    ///   Pings       the player's enemy / move / danger pings, with distance
    /// </summary>
    [RequireComponent(typeof(UIDocument))]
    public class WorldMarkersUI : MonoBehaviour
    {
        [SerializeField] private float _nameplateRange = 70f;
        [SerializeField] private float _hostileCalloutRange = 40f;
        [SerializeField] private float _calloutTime = 2.2f;
        [SerializeField] private float _alertTime = 1.4f;
        [SerializeField] private float _alertRange = 70f;

        private VisualElement _layer;
        private Camera _camera;
        private PlayerCharacter _player;

        private class Marker
        {
            public VisualElement element;
            public Func<Vector3?> position;   // null hides the marker this frame
            public float expires = float.MaxValue;
            public float fadeAt = float.MaxValue;
            public string fadeClass;
            public Label distanceLabel;
            public string distancePrefix;
            public CharacterBase owner;       // for one-per-owner markers (callouts, alerts)
            public string kind;
        }

        private readonly List<Marker> _markers = new List<Marker>();

        private void Start()
        {
            _layer = Hud.Root(GetComponent<UIDocument>(), this)?.Q<VisualElement>("world-layer");
            if (_layer == null) return;
            _player = FindAnyObjectByType<PlayerCharacter>();

            Callouts.OnCallout += HandleCallout;
            PerceptionComponent.OnEnemyAcquired += HandleAcquired;
            PlayerPingSystem.OnPing += HandlePing;

            var tm = TeamManager.Instance;
            if (tm != null)
            {
                tm.OnCharacterRegistered += HandleRegistered;
                foreach (var c in tm.GetTeamMembers(Team.Blue)) HandleRegistered(c, Team.Blue);
            }
        }

        private void OnDestroy()
        {
            Callouts.OnCallout -= HandleCallout;
            PerceptionComponent.OnEnemyAcquired -= HandleAcquired;
            PlayerPingSystem.OnPing -= HandlePing;
            if (TeamManager.Instance != null) TeamManager.Instance.OnCharacterRegistered -= HandleRegistered;
        }

        // ------------------------------------------------------------------ Nameplates

        private void HandleRegistered(CharacterBase character, Team team)
        {
            if (team != Team.Blue || character == null || character is PlayerCharacter) return;

            var plate = Hud.Element("vp-world-marker", "vp-nameplate");
            plate.Add(Hud.Label(character.DisplayName.ToUpperInvariant(), "vp-nameplate__name"));
            var barRoot = Hud.Bar(false, "vp-bar--thin", "vp-nameplate__bar");
            plate.Add(barRoot);
            var bar = new BarView(barRoot) { LowThreshold = 0.3f };
            bar.SetInstant(character.GetHealthPercentage());
            character.OnHealthChanged += (_, _) => bar.Set(character.GetHealthPercentage());

            Add(new Marker
            {
                element = plate,
                kind = "nameplate",
                owner = character,
                position = () =>
                {
                    if (character == null || !character.IsAlive || _player == null) return null;
                    if (Vector3.Distance(_player.transform.position, character.transform.position) > _nameplateRange) return null;
                    return character.transform.position + Vector3.up * (character.IsCrouched ? 1.6f : 2.35f);
                }
            });
        }

        // ------------------------------------------------------------------ Callouts

        private void HandleCallout(CharacterBase speaker, CalloutType type, string line)
        {
            if (speaker == null || _player == null) return;
            bool friendly = TeamManager.Instance != null && TeamManager.Instance.TryGetTeam(speaker, out var team) && team == Team.Blue;
            if (!friendly && Vector3.Distance(_player.transform.position, speaker.transform.position) > _hostileCalloutRange) return;

            RemoveOwned(speaker, "callout");
            var bubble = Hud.Element("vp-world-marker", "vp-callout", friendly ? "vp-callout--friendly" : "vp-callout--hostile");
            bubble.Add(Hud.Label(line, "vp-callout__text", friendly ? "vp-label--friendly" : "vp-label--hostile"));

            Add(new Marker
            {
                element = bubble,
                kind = "callout",
                owner = speaker,
                expires = Time.time + _calloutTime,
                fadeAt = Time.time + _calloutTime - 0.3f,
                fadeClass = "vp-callout--fading",
                position = () => speaker != null && speaker.IsAlive ? speaker.transform.position + Vector3.up * (speaker.IsCrouched ? 2f : 2.8f) : (Vector3?)null
            });
        }

        // ------------------------------------------------------------------ Alerts

        private void HandleAcquired(AICharacterBase observer, CharacterBase enemy)
        {
            if (observer == null || enemy == null || enemy != _player) return;
            if (Vector3.Distance(observer.transform.position, _player.transform.position) > _alertRange) return;

            RemoveOwned(observer, "alert");
            var alert = Hud.Label("!", "vp-world-marker", "vp-alert");
            Add(new Marker
            {
                element = alert,
                kind = "alert",
                owner = observer,
                expires = Time.time + _alertTime,
                fadeAt = Time.time + _alertTime - 0.3f,
                fadeClass = "vp-alert--fading",
                position = () => observer != null && observer.IsAlive ? observer.transform.position + Vector3.up * (observer.IsCrouched ? 1.9f : 2.6f) : (Vector3?)null
            });
        }

        // ------------------------------------------------------------------ Pings

        private void HandlePing(CharacterBase pinger, PingType type, Vector3 location, CharacterBase target)
        {
            var ping = Hud.Element("vp-world-marker", "vp-ping");
            if (type == PingType.Enemy) ping.AddToClassList("vp-ping--enemy");
            if (type == PingType.Danger) ping.AddToClassList("vp-ping--danger");
            ping.Add(Hud.Element("vp-ping__diamond"));
            var label = Hud.Label("", "vp-ping__label");
            ping.Add(label);

            string prefix = type == PingType.Enemy ? "ENEMY" : type == PingType.Danger ? "HELP" : "MOVE";
            float life = type == PingType.Enemy ? 5f : type == PingType.Danger ? 4f : 6f;
            Transform follow = type == PingType.Enemy && target != null ? target.transform
                             : type == PingType.Danger && pinger != null ? pinger.transform : null;

            Add(new Marker
            {
                element = ping,
                kind = "ping",
                expires = Time.time + life,
                distanceLabel = label,
                distancePrefix = prefix,
                position = () => (follow != null ? follow.position : location) + Vector3.up * 1.2f
            });
        }

        // ------------------------------------------------------------------ Update

        private void Add(Marker marker)
        {
            _markers.Add(marker);
            _layer.Add(marker.element);
        }

        private void RemoveOwned(CharacterBase owner, string kind)
        {
            for (int i = _markers.Count - 1; i >= 0; i--)
            {
                if (_markers[i].owner != owner || _markers[i].kind != kind) continue;
                _markers[i].element.RemoveFromHierarchy();
                _markers.RemoveAt(i);
            }
        }

        private void LateUpdate()
        {
            if (_layer == null) return;
            if (_camera == null) _camera = Camera.main;

            for (int i = _markers.Count - 1; i >= 0; i--)
            {
                var m = _markers[i];
                if (Time.time >= m.expires)
                {
                    m.element.RemoveFromHierarchy();
                    _markers.RemoveAt(i);
                    continue;
                }
                if (m.fadeClass != null && Time.time >= m.fadeAt) m.element.AddToClassList(m.fadeClass);

                Vector3? world = m.position();
                Vector2? panel = world.HasValue ? Hud.WorldToPanel(_layer, world.Value, _camera) : null;
                m.element.visible = panel.HasValue;
                if (!panel.HasValue) continue;
                Hud.Place(m.element, panel.Value);

                if (m.distanceLabel != null && _player != null)
                    m.distanceLabel.text = $"{m.distancePrefix} {Mathf.RoundToInt(Vector3.Distance(_player.transform.position, world.Value))}m";
            }
        }
    }
}
