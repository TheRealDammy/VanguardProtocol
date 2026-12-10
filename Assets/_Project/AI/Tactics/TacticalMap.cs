using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;
using VanguardProtocol.AI.Squads;
using VanguardProtocol.Characters;
using VanguardProtocol.Combat;
using VanguardProtocol.Systems;

namespace VanguardProtocol.AI.Tactics
{
    /// <summary>
    /// Team-level tactical knowledge (influence map). For each team it keeps:
    ///
    ///   Danger   a grid over the NavMesh: how exposed each cell is to the enemies the team knows
    ///            about (line of fire from their last known / predicted position, falling off with
    ///            range). Rebuilt continuously, time-sliced to a fixed ray budget per frame.
    ///   Tracks   per enemy: last seen position and velocity, so the AI can predict where a target
    ///            that broke line of sight is now, instead of walking to where it was.
    ///
    /// Everything downstream reads this: GOAP sensors ("am I exposed?"), firing position and route
    /// scoring (avoid crossing lines of fire), Investigate (go where the target will be).
    /// Self-creating, like SquadCoordinator, so scenes need no setup.
    /// </summary>
    [DefaultExecutionOrder(-40)]
    public class TacticalMap : MonoBehaviour
    {
        [SerializeField] private float _cellSize = 2f;
        [Tooltip("Line-of-fire raycasts per team per frame (time slicing).")]
        [SerializeField] private int _raysPerFrame = 220;
        [SerializeField] private float _defaultThreatRange = 50f;
        [Tooltip("Knowledge older than this no longer projects danger.")]
        [SerializeField] private float _threatMemory = 8f;

        [Header("Debug")]
        [SerializeField] private bool _drawGizmos = true;
        [SerializeField] private Team _gizmoTeam = Team.Red;

        private static TacticalMap _instance;

        // Grid
        private bool _built;
        private Vector3 _origin;
        private int _width, _height;
        private bool[] _walkable;
        private float[] _groundHeight;

        private readonly Dictionary<Team, TeamLayer> _layers = new Dictionary<Team, TeamLayer>();

        public static TacticalMap Instance
        {
            get
            {
                if (_instance == null && Application.isPlaying)
                {
                    _instance = FindAnyObjectByType<TacticalMap>();
                    if (_instance == null) _instance = new GameObject("[TacticalMap]").AddComponent<TacticalMap>();
                }
                return _instance;
            }
        }

        public float CellSize => _cellSize;

        // ------------------------------------------------------------------ Types

        private struct ThreatSource
        {
            public Vector3 eye;
            public float range;
            public float weight;
        }

        public class EnemyTrack
        {
            public CharacterBase enemy;
            public Vector3 position;
            public Vector3 velocity;
            public float lastSeen;
            public bool visibleNow;
        }

        private class TeamLayer
        {
            public float[] danger;
            public float[] building;
            public int cursor;
            public readonly List<ThreatSource> sources = new List<ThreatSource>();
            public readonly Dictionary<CharacterBase, EnemyTrack> tracks = new Dictionary<CharacterBase, EnemyTrack>();
        }

        // ------------------------------------------------------------------ Lifecycle

        private void Awake()
        {
            if (_instance != null && _instance != this) { Destroy(this); return; }
            _instance = this;
        }

        private void OnDestroy()
        {
            if (_instance == this) _instance = null;
        }

        private void Update()
        {
            if (!_built) TryBuildGrid();
            UpdateTracks(Team.Blue);
            UpdateTracks(Team.Red);
            if (!_built) return;
            SweepDanger(Team.Blue);
            SweepDanger(Team.Red);
        }

        /// <summary>Grid covers the NavMesh bounds; cells without NavMesh under them are skipped.</summary>
        private void TryBuildGrid()
        {
            var tri = NavMesh.CalculateTriangulation();
            if (tri.vertices == null || tri.vertices.Length == 0) return;

            Vector3 min = tri.vertices[0], max = tri.vertices[0];
            foreach (var v in tri.vertices) { min = Vector3.Min(min, v); max = Vector3.Max(max, v); }

            _origin = new Vector3(min.x, 0f, min.z);
            _width = Mathf.Max(1, Mathf.CeilToInt((max.x - min.x) / _cellSize));
            _height = Mathf.Max(1, Mathf.CeilToInt((max.z - min.z) / _cellSize));
            _walkable = new bool[_width * _height];
            _groundHeight = new float[_width * _height];

            for (int z = 0; z < _height; z++)
                for (int x = 0; x < _width; x++)
                {
                    int i = z * _width + x;
                    Vector3 c = CellCentre(x, z, (min.y + max.y) * 0.5f);
                    if (NavMesh.SamplePosition(c, out var hit, Mathf.Max(_cellSize, (max.y - min.y) * 0.5f + 1f), NavMesh.AllAreas)
                        && Mathf.Abs(hit.position.x - c.x) <= _cellSize * 0.5f && Mathf.Abs(hit.position.z - c.z) <= _cellSize * 0.5f)
                    {
                        _walkable[i] = true;
                        _groundHeight[i] = hit.position.y;
                    }
                }
            _built = true;
        }

        private Vector3 CellCentre(int x, int z, float y) =>
            new Vector3(_origin.x + (x + 0.5f) * _cellSize, y, _origin.z + (z + 0.5f) * _cellSize);

        private bool TryGetCell(Vector3 p, out int index)
        {
            index = -1;
            if (!_built) return false;
            int x = Mathf.FloorToInt((p.x - _origin.x) / _cellSize);
            int z = Mathf.FloorToInt((p.z - _origin.z) / _cellSize);
            if (x < 0 || z < 0 || x >= _width || z >= _height) return false;
            index = z * _width + x;
            return true;
        }

        private TeamLayer Layer(Team team)
        {
            if (!_layers.TryGetValue(team, out var layer)) _layers[team] = layer = new TeamLayer();
            if (_built && layer.danger == null)
            {
                layer.danger = new float[_width * _height];
                layer.building = new float[_width * _height];
            }
            return layer;
        }

        // ------------------------------------------------------------------ Enemy tracking

        /// <summary>Merge what every squad member perceives into one track per enemy.</summary>
        private void UpdateTracks(Team team)
        {
            var squad = SquadCoordinator.For(team);
            if (squad == null) return;
            var layer = Layer(team);

            foreach (var t in layer.tracks.Values) t.visibleNow = false;

            foreach (var member in squad.Members)
            {
                if (member == null || !member.IsAlive) continue;
                foreach (var enemy in member.Perception.Known)
                {
                    if (enemy == null || !enemy.IsAlive) continue;
                    bool visible = member.Perception.IsVisible(enemy);
                    if (!layer.tracks.TryGetValue(enemy, out var track))
                    {
                        layer.tracks[enemy] = track = new EnemyTrack
                        {
                            enemy = enemy, position = member.Perception.GetLastKnownPosition(enemy), lastSeen = Time.time
                        };
                    }

                    if (visible)
                    {
                        Vector3 now = enemy.transform.position;
                        float dt = Mathf.Max(Time.deltaTime, 0.0001f);
                        if (!track.visibleNow && Time.time - track.lastSeen < 0.5f)
                            track.velocity = Vector3.Lerp(track.velocity, Vector3.ProjectOnPlane(now - track.position, Vector3.up) / dt, 0.15f);
                        track.position = now;
                        track.lastSeen = Time.time;
                        track.visibleNow = true;
                    }
                    else if (!track.visibleNow)
                    {
                        // Hearing / team reports move the track without giving a velocity
                        Vector3 reported = member.Perception.GetLastKnownPosition(enemy);
                        if ((reported - track.position).sqrMagnitude > 1f && member.Perception.TryGetKnown(enemy, out var known)
                            && known.lastSeenTime > track.lastSeen)
                        {
                            track.position = reported;
                            track.lastSeen = known.lastSeenTime;
                            track.velocity = Vector3.zero;
                        }
                    }
                }
            }

            // Drop dead or long-stale tracks
            List<CharacterBase> stale = null;
            foreach (var kv in layer.tracks)
                if (kv.Key == null || !kv.Key.IsAlive || Time.time - kv.Value.lastSeen > 20f) (stale ??= new List<CharacterBase>()).Add(kv.Key);
            if (stale != null) foreach (var c in stale) layer.tracks.Remove(c);
        }

        /// <summary>Where this team thinks the enemy is (now or <paramref name="secondsAhead"/> from now).</summary>
        public Vector3 PredictPosition(Team team, CharacterBase enemy, float secondsAhead = 0f)
        {
            if (enemy == null) return Vector3.zero;
            var layer = Layer(team);
            if (!layer.tracks.TryGetValue(enemy, out var track)) return enemy.transform.position;

            float unseen = track.visibleNow ? 0f : Time.time - track.lastSeen;
            float horizon = Mathf.Min(unseen + secondsAhead, 3f); // extrapolation gets worse fast; cap it
            Vector3 guess = track.position + track.velocity * horizon;

            // Stay on walkable ground and don't extrapolate through walls
            if (NavMesh.Raycast(track.position, guess, out var hit, NavMesh.AllAreas)) guess = hit.position;
            if (NavMesh.SamplePosition(guess, out var sample, 2f, NavMesh.AllAreas)) guess = sample.position;
            return guess;
        }

        public bool TryGetTrack(Team team, CharacterBase enemy, out EnemyTrack track) => Layer(team).tracks.TryGetValue(enemy, out track);

        public IEnumerable<EnemyTrack> Tracks(Team team) => Layer(team).tracks.Values;

        // ------------------------------------------------------------------ Danger

        private void SweepDanger(Team team)
        {
            var layer = Layer(team);
            if (layer.danger == null) return;

            if (layer.cursor == 0) BuildSources(team, layer);

            int total = _width * _height;
            int budget = _raysPerFrame;
            while (budget > 0 && layer.cursor < total)
            {
                int i = layer.cursor++;
                if (!_walkable[i]) { layer.building[i] = 0f; continue; }

                int x = i % _width, z = i / _width;
                Vector3 body = CellCentre(x, z, _groundHeight[i] + CharacterBase.StandingAimHeight);
                float value = 0f;
                foreach (var s in layer.sources)
                {
                    float d = Vector3.Distance(s.eye, body);
                    if (d > s.range) continue;
                    float candidate = s.weight * (1f - 0.6f * d / s.range);
                    if (candidate <= value) continue;
                    budget--;
                    if (!Physics.Linecast(s.eye, body, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore) || OnlyCharacters(s.eye, body))
                        value = candidate;
                }
                layer.building[i] = value;
            }

            if (layer.cursor >= total)
            {
                // Swap: queries always read a complete sweep
                var done = layer.building;
                layer.building = layer.danger;
                layer.danger = done;
                layer.cursor = 0;
            }
        }

        /// <summary>Line of fire is blocked only by geometry, not by other characters.</summary>
        private static bool OnlyCharacters(Vector3 from, Vector3 to)
        {
            Vector3 dir = to - from;
            float dist = dir.magnitude;
            foreach (var h in Physics.RaycastAll(from, dir / dist, dist, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                if (h.collider.GetComponentInParent<CharacterBase>() == null) return false;
            return true;
        }

        private void BuildSources(Team team, TeamLayer layer)
        {
            layer.sources.Clear();
            foreach (var track in layer.tracks.Values)
            {
                float age = Time.time - track.lastSeen;
                if (age > _threatMemory) continue;
                float weight = track.visibleNow ? 1f : Mathf.Lerp(0.8f, 0.3f, age / _threatMemory);
                var weapon = track.enemy.GetComponent<WeaponComponent>();
                layer.sources.Add(new ThreatSource
                {
                    eye = PredictPosition(team, track.enemy) + Vector3.up * CharacterBase.StandingAimHeight,
                    range = weapon != null ? weapon.Profile.range : _defaultThreatRange,
                    weight = weight
                });
            }
        }

        /// <summary>0..1 how exposed a standing character at <paramref name="point"/> is to known enemies.</summary>
        public float Danger(Team team, Vector3 point)
        {
            var layer = Layer(team);
            if (layer.danger == null || !TryGetCell(point, out int i)) return 0f;
            return layer.danger[i];
        }

        /// <summary>Average danger sampled along a straight leg (route scoring).</summary>
        public float DangerAlong(Team team, Vector3 from, Vector3 to, int samples = 6)
        {
            float sum = 0f;
            for (int s = 0; s <= samples; s++) sum += Danger(team, Vector3.Lerp(from, to, s / (float)samples));
            return sum / (samples + 1);
        }

        // ------------------------------------------------------------------ Debug

        private void OnDrawGizmos()
        {
            if (!_drawGizmos || !_built || !_layers.TryGetValue(_gizmoTeam, out var layer) || layer.danger == null) return;
            for (int z = 0; z < _height; z++)
                for (int x = 0; x < _width; x++)
                {
                    int i = z * _width + x;
                    if (!_walkable[i] || layer.danger[i] <= 0.02f) continue;
                    Gizmos.color = new Color(1f, 0.15f, 0.1f, Mathf.Clamp01(layer.danger[i]) * 0.55f);
                    Gizmos.DrawCube(CellCentre(x, z, _groundHeight[i] + 0.05f), new Vector3(_cellSize * 0.92f, 0.05f, _cellSize * 0.92f));
                }

            Gizmos.color = Color.yellow;
            foreach (var t in layer.tracks.Values)
            {
                Vector3 predicted = PredictPosition(_gizmoTeam, t.enemy, 1f);
                Gizmos.DrawWireSphere(t.position + Vector3.up, 0.4f);
                Gizmos.DrawLine(t.position + Vector3.up, predicted + Vector3.up);
            }
        }
    }
}
