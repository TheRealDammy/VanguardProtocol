using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;
using VanguardProtocol.AI.Tactics;
using VanguardProtocol.Characters;
using VanguardProtocol.Systems;

namespace VanguardProtocol.UI
{
    /// <summary>
    /// Compass strip under the match clock: heading ticks plus markers for teammates (cyan),
    /// enemies your squad can currently see (red) and your active pings (amber). Shows +/-90 degrees
    /// around where the camera faces.
    /// </summary>
    [RequireComponent(typeof(UIDocument))]
    public class CompassHUD : MonoBehaviour
    {
        [SerializeField] private float _halfFov = 90f;
        [SerializeField] private float _pingLifetime = 6f;

        private VisualElement _strip;
        private Camera _camera;
        private PlayerCharacter _player;
        private readonly List<(Label label, float bearing)> _ticks = new List<(Label, float)>();
        private readonly List<VisualElement> _markers = new List<VisualElement>();
        private readonly List<(Vector3 position, float until)> _pings = new List<(Vector3, float)>();
        private int _used;

        private static readonly string[] Cardinals = { "N", "NE", "E", "SE", "S", "SW", "W", "NW" };

        private void Start()
        {
            _strip = Hud.Root(GetComponent<UIDocument>(), this)?.Q<VisualElement>("compass");
            if (_strip == null) return;
            _player = FindAnyObjectByType<PlayerCharacter>();

            for (int i = 0; i < 24; i++)
            {
                float bearing = i * 15f;
                bool cardinal = i % 3 == 0;
                var label = Hud.Label(cardinal ? Cardinals[i / 3] : "|", "vp-compass__tick");
                if (cardinal && i % 6 == 0) label.AddToClassList("vp-compass__tick--cardinal");
                _strip.Add(label);
                _ticks.Add((label, bearing));
            }

            PlayerPingSystem.OnPing += HandlePing;
        }

        private void OnDestroy() => PlayerPingSystem.OnPing -= HandlePing;

        private void HandlePing(CharacterBase pinger, PingType type, Vector3 location, CharacterBase target)
            => _pings.Add((location, Time.time + _pingLifetime));

        private void LateUpdate()
        {
            if (_strip == null) return;
            if (_camera == null) _camera = Camera.main;
            if (_camera == null || _player == null) return;

            float heading = _camera.transform.eulerAngles.y;
            float width = _strip.layout.width;
            if (width <= 0f) return;

            foreach (var (label, bearing) in _ticks) Position(label, bearing, heading, width);

            _used = 0;
            var tm = TeamManager.Instance;
            if (tm != null)
                foreach (var ally in tm.GetAliveTeamMembers(Team.Blue))
                    if (ally != _player) Marker("vp-compass__marker--friendly", Bearing(ally.transform.position), heading, width);

            var map = TacticalMap.Instance;
            if (map != null)
                foreach (var track in map.Tracks(Team.Blue))
                    if (track.visibleNow && track.enemy != null && track.enemy.IsAlive)
                        Marker("vp-compass__marker--hostile", Bearing(track.enemy.transform.position), heading, width);

            _pings.RemoveAll(p => Time.time > p.until);
            foreach (var ping in _pings) Marker("vp-compass__marker--ping", Bearing(ping.position), heading, width);

            for (int i = _used; i < _markers.Count; i++) Hud.Show(_markers[i], false);
        }

        private float Bearing(Vector3 world)
        {
            Vector3 d = world - _player.transform.position;
            return Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg;
        }

        private void Marker(string kind, float bearing, float heading, float width)
        {
            if (_used >= _markers.Count)
            {
                var m = Hud.Element("vp-compass__marker");
                _strip.Add(m);
                _markers.Add(m);
            }
            var marker = _markers[_used++];
            marker.RemoveFromClassList("vp-compass__marker--friendly");
            marker.RemoveFromClassList("vp-compass__marker--hostile");
            marker.RemoveFromClassList("vp-compass__marker--ping");
            marker.AddToClassList(kind);
            Position(marker, bearing, heading, width);
        }

        private void Position(VisualElement element, float bearing, float heading, float width)
        {
            float delta = Mathf.DeltaAngle(heading, bearing);
            bool visible = Mathf.Abs(delta) <= _halfFov;
            Hud.Show(element, visible);
            if (visible) element.style.left = width * 0.5f + delta / _halfFov * width * 0.5f;
        }
    }
}
