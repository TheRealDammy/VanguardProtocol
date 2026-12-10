using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;
using VanguardProtocol.AI.Tactics;
using VanguardProtocol.Characters;
using VanguardProtocol.Systems;

namespace VanguardProtocol.UI
{
    /// <summary>
    /// Situational awareness from your squad's shared knowledge (TacticalMap tracks):
    ///   Spotted enemies  a red diamond over every enemy your team can see (filled) or recently saw
    ///                    (hollow, at the last known position), with distance
    ///   Edge indicators  arrows on the screen edge pointing at teammates and spotted enemies that
    ///                    are off screen or behind you
    /// </summary>
    [RequireComponent(typeof(UIDocument))]
    public class TacticalIndicatorsUI : MonoBehaviour
    {
        [SerializeField] private Team _team = Team.Blue;
        [Tooltip("Show enemies last seen within this many seconds.")]
        [SerializeField] private float _spottedMemory = 3f;
        [SerializeField] private float _edgeMargin = 40f;

        private VisualElement _world;
        private VisualElement _edge;
        private Camera _camera;
        private PlayerCharacter _player;

        private class Indicator
        {
            public VisualElement onScreen;   // may be null (teammates use nameplates instead)
            public Label onScreenLabel;
            public VisualElement edge;
            public Label edgeArrow;
            public Label edgeLabel;
            public bool seen;
        }

        private readonly Dictionary<CharacterBase, Indicator> _enemies = new Dictionary<CharacterBase, Indicator>();
        private readonly Dictionary<CharacterBase, Indicator> _allies = new Dictionary<CharacterBase, Indicator>();
        private readonly List<CharacterBase> _scratch = new List<CharacterBase>();

        private void Start()
        {
            var hud = Hud.Root(GetComponent<UIDocument>(), this);
            if (hud == null) return;
            _world = hud.Q<VisualElement>("world-layer");
            _edge = hud.Q<VisualElement>("edge-layer");
            _player = FindAnyObjectByType<PlayerCharacter>();
        }

        private void LateUpdate()
        {
            if (_world == null || _edge == null || _player == null) return;
            if (_camera == null) _camera = Camera.main;
            if (_camera == null) return;

            UpdateAllies();
            UpdateEnemies();
        }

        // ------------------------------------------------------------------ Teammates

        private void UpdateAllies()
        {
            var tm = TeamManager.Instance;
            if (tm == null) return;
            foreach (var ally in tm.GetTeamMembers(_team))
            {
                if (ally == null || ally == _player) continue;
                if (!_allies.TryGetValue(ally, out var ind)) _allies[ally] = ind = CreateEdge(true, ally.DisplayName.Substring(0, 1));
                Vector3 world = ally.transform.position + Vector3.up * 1.5f;
                PlaceEdge(ind, world, ally.IsAlive, $"{ally.DisplayName.Substring(0, 1)} {Mathf.RoundToInt(Vector3.Distance(_player.transform.position, ally.transform.position))}m");
            }
        }

        // ------------------------------------------------------------------ Enemies

        private void UpdateEnemies()
        {
            var map = TacticalMap.Instance;
            foreach (var ind in _enemies.Values) ind.seen = false;

            if (map != null)
            {
                foreach (var track in map.Tracks(_team))
                {
                    var enemy = track.enemy;
                    if (enemy == null || !enemy.IsAlive) continue;
                    float age = Time.time - track.lastSeen;
                    if (!track.visibleNow && age > _spottedMemory) continue;

                    if (!_enemies.TryGetValue(enemy, out var ind)) _enemies[enemy] = ind = CreateEnemy();
                    ind.seen = true;

                    Vector3 world = (track.visibleNow ? enemy.transform.position : track.position) + Vector3.up * 2.4f;
                    int metres = Mathf.RoundToInt(Vector3.Distance(_player.transform.position, world));
                    ind.onScreen.EnableInClassList("vp-spotted--visible", track.visibleNow);
                    ind.onScreen.style.opacity = track.visibleNow ? 1f : Mathf.Lerp(0.8f, 0.2f, age / _spottedMemory);
                    ind.onScreenLabel.text = track.visibleNow ? $"{metres}m" : "LAST SEEN";

                    bool onScreen = PlaceOnScreen(ind.onScreen, world);
                    PlaceEdge(ind, world, !onScreen, $"{metres}m");
                }
            }

            // Hide anything the team no longer knows about
            _scratch.Clear();
            foreach (var kv in _enemies)
            {
                if (kv.Value.seen) continue;
                Hud.Show(kv.Value.onScreen, false);
                Hud.Show(kv.Value.edge, false);
                if (kv.Key == null || !kv.Key.IsAlive) _scratch.Add(kv.Key);
            }
            foreach (var dead in _scratch)
            {
                _enemies[dead].onScreen.RemoveFromHierarchy();
                _enemies[dead].edge.RemoveFromHierarchy();
                _enemies.Remove(dead);
            }
        }

        // ------------------------------------------------------------------ Elements

        private Indicator CreateEnemy()
        {
            var marker = Hud.Element("vp-world-marker", "vp-spotted");
            marker.Add(Hud.Element("vp-spotted__diamond"));
            var label = Hud.Label("", "vp-spotted__label");
            marker.Add(label);
            _world.Add(marker);

            var ind = CreateEdge(false, "");
            ind.onScreen = marker;
            ind.onScreenLabel = label;
            return ind;
        }

        private Indicator CreateEdge(bool friendly, string label)
        {
            var edge = Hud.Element("vp-edge", friendly ? "vp-edge--friendly" : "vp-edge--hostile", Hud.Hidden);
            var arrow = Hud.Label(">", "vp-edge__arrow");
            var text = Hud.Label(label, "vp-edge__label", friendly ? "vp-label--friendly" : "vp-label--hostile");
            edge.Add(arrow);
            edge.Add(text);
            _edge.Add(edge);
            return new Indicator { edge = edge, edgeArrow = arrow, edgeLabel = text };
        }

        private bool PlaceOnScreen(VisualElement element, Vector3 world)
        {
            Vector3 vp = _camera.WorldToViewportPoint(world);
            bool visible = vp.z > 0f && vp.x > 0f && vp.x < 1f && vp.y > 0f && vp.y < 1f;
            Hud.Show(element, visible);
            if (!visible) return false;
            var p = Hud.WorldToPanel(_world, world, _camera);
            if (p.HasValue) Hud.Place(element, p.Value);
            return true;
        }

        /// <summary>Clamp the direction to the target onto the screen edge (flipped when behind the camera).</summary>
        private void PlaceEdge(Indicator ind, Vector3 world, bool wanted, string label)
        {
            Vector3 vp = _camera.WorldToViewportPoint(world);
            bool onScreen = vp.z > 0f && vp.x > 0.02f && vp.x < 0.98f && vp.y > 0.02f && vp.y < 0.98f;
            bool show = wanted && !onScreen;
            Hud.Show(ind.edge, show);
            if (!show) return;

            Vector2 dir = new Vector2(vp.x - 0.5f, vp.y - 0.5f);
            if (vp.z < 0f) dir = -dir; // behind: viewport is mirrored
            if (dir.sqrMagnitude < 0.0001f) dir = Vector2.down;

            float w = _edge.layout.width, h = _edge.layout.height;
            if (w <= 0f || h <= 0f) return;
            float halfW = w * 0.5f - _edgeMargin, halfH = h * 0.5f - _edgeMargin;
            Vector2 px = new Vector2(dir.x * w, -dir.y * h); // panel space, y down
            float scale = Mathf.Min(halfW / Mathf.Max(0.001f, Mathf.Abs(px.x)), halfH / Mathf.Max(0.001f, Mathf.Abs(px.y)));
            Vector2 pos = new Vector2(w * 0.5f, h * 0.5f) + px * scale;

            Hud.Place(ind.edge, pos);
            ind.edgeArrow.style.rotate = new Rotate(Angle.Degrees(Mathf.Atan2(px.y, px.x) * Mathf.Rad2Deg));
            ind.edgeLabel.text = label;
        }
    }
}
