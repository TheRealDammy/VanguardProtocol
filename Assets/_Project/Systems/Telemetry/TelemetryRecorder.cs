using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;
using UnityEngine;
using UnityEngine.SceneManagement;
using VanguardProtocol.AbilitySystem;
using VanguardProtocol.AI.BehaviourTrees;
using VanguardProtocol.AI.Director;
using VanguardProtocol.AI.Spatial;
using VanguardProtocol.AI.Planning;
using VanguardProtocol.Characters;
using VanguardProtocol.Combat;

namespace VanguardProtocol.Systems.Telemetry
{
    /// <summary>
    /// Match telemetry (GDD 9). A passive listener: every gameplay system already raises an event
    /// for the decisions worth analysing (target switches, spatial queries, utility picks, state
    /// changes, focus fire, pings, Director changes), so this component only subscribes and writes
    /// one JSON file per match to persistentDataPath/Telemetry. Open them with
    /// Vanguard Protocol > Telemetry Viewer.
    /// </summary>
    [DefaultExecutionOrder(-60)]
    public class TelemetryRecorder : MonoBehaviour
    {
        [SerializeField] private bool _recordingEnabled = true;
        [SerializeField] private float _positionSampleInterval = 0.5f;
        [SerializeField] private float _heatmapCellSize = 2f;
        [SerializeField] private int _maxEvents = 5000;
        [Tooltip("Plans are always logged; tick this off to also log every action start.")]
        [SerializeField] private bool _logUtilityChangesOnly = true;

        public static string TelemetryFolder => Path.Combine(Application.persistentDataPath, "Telemetry");
        public static string LastWrittenPath { get; private set; }
        public static event Action<string> OnTelemetryWritten;

        private MatchTelemetry _data;
        private readonly Dictionary<CharacterBase, CharacterSummary> _summaries = new Dictionary<CharacterBase, CharacterSummary>();
        private readonly Dictionary<string, Dictionary<long, int>> _heat = new Dictionary<string, Dictionary<long, int>>();
        private readonly List<Action> _unbinders = new List<Action>();
        private float _sampleTimer;
        private bool _written;

        // ------------------------------------------------------------------ Lifecycle

        private void Awake()
        {
            _data = new MatchTelemetry
            {
                startedAtUtc = DateTime.UtcNow.ToString("o"),
                scene = SceneManager.GetActiveScene().name,
                sessionMatchIndex = SessionPatternTracker.Matches.Count + 1
            };
            _data.heatmap.cellSize = _heatmapCellSize;
        }

        private void Start()
        {
            if (!_recordingEnabled) return;

            BTTask_FindTarget.OnTargetSwitched += HandleTargetSwitched;
            TeamCoordination.OnFocusFireBroadcast += HandleFocusFire;
            SpatialQuery.OnQueryCompleted += HandleSpatialQuery;
            GoapAgent.OnPlanFormed += HandlePlan;
            GoapAgent.OnActionStarted += HandleActionStarted;
            PlayerPingSystem.OnPing += HandlePing;
            CoverObject.OnCoverDestroyed += HandleCoverDestroyed;

            var tm = TeamManager.Instance;
            if (tm != null)
            {
                tm.OnCharacterRegistered += HandleRegistered;
                tm.OnKill += HandleKill;
                foreach (Team team in new[] { Team.Blue, Team.Red })
                    foreach (var c in tm.GetTeamMembers(team)) HandleRegistered(c, team);
            }

            var director = CombatDirector.Instance;
            if (director != null)
            {
                director.OnDirectorChanged += HandleDirector;
                if (director.Plan.reasons != null) _data.adaptiveRules.AddRange(director.Plan.reasons);
            }

            var msm = MatchStateManager.Instance;
            if (msm != null) msm.OnMatchResolved += HandleResolved;
        }

        private void OnDestroy()
        {
            // Static events outlive the scene reload used for replay: always unsubscribe
            BTTask_FindTarget.OnTargetSwitched -= HandleTargetSwitched;
            TeamCoordination.OnFocusFireBroadcast -= HandleFocusFire;
            SpatialQuery.OnQueryCompleted -= HandleSpatialQuery;
            GoapAgent.OnPlanFormed -= HandlePlan;
            GoapAgent.OnActionStarted -= HandleActionStarted;
            PlayerPingSystem.OnPing -= HandlePing;
            CoverObject.OnCoverDestroyed -= HandleCoverDestroyed;

            var tm = TeamManager.Instance;
            if (tm != null) { tm.OnCharacterRegistered -= HandleRegistered; tm.OnKill -= HandleKill; }
            var director = CombatDirector.Instance;
            if (director != null) director.OnDirectorChanged -= HandleDirector;
            var msm = MatchStateManager.Instance;
            if (msm != null) msm.OnMatchResolved -= HandleResolved;

            foreach (var unbind in _unbinders) unbind();
            _unbinders.Clear();
        }

        private void Update()
        {
            if (!_recordingEnabled || _written) return;
            var msm = MatchStateManager.Instance;
            if (msm != null && !msm.IsInCombat()) return;

            foreach (var kv in _summaries)
                if (kv.Key != null && kv.Key.IsAlive) kv.Value.timeAlive += Time.deltaTime;

            _sampleTimer -= Time.deltaTime;
            if (_sampleTimer > 0f) return;
            _sampleTimer = _positionSampleInterval;

            foreach (var kv in _summaries)
            {
                var c = kv.Key;
                if (c == null || !c.IsAlive) continue;
                Vector3 p = c.transform.position;

                // Heatmap cell
                if (!_heat.TryGetValue(kv.Value.team, out var cells)) _heat[kv.Value.team] = cells = new Dictionary<long, int>();
                long key = PackCell(Mathf.FloorToInt(p.x / _heatmapCellSize), Mathf.FloorToInt(p.z / _heatmapCellSize));
                cells.TryGetValue(key, out int count);
                cells[key] = count + 1;

                // Zone time
                var zone = ZoneVolume.ZoneAt(p);
                if (zone == MapZone.None) continue;
                if (!_data.zoneTime.TryGetValue(kv.Value.team, out var zones)) _data.zoneTime[kv.Value.team] = zones = new Dictionary<string, float>();
                zones.TryGetValue(zone.ToString(), out float t);
                zones[zone.ToString()] = t + _positionSampleInterval;
            }
        }

        // ------------------------------------------------------------------ Character bindings

        private void HandleRegistered(CharacterBase c, Team team)
        {
            if (c == null || _summaries.ContainsKey(c)) return;
            var summary = new CharacterSummary
            {
                name = c.DisplayName,
                role = c.RoleTag.IsValid() ? c.RoleTag.name : "Unknown",
                team = team.ToString(),
                isPlayer = c is PlayerCharacter
            };
            _summaries[c] = summary;
            _data.characters.Add(summary);

            Action<CharacterBase, float> dealt = (target, amount) => summary.damageDealt += amount;
            Action<CharacterBase, float> taken = (source, amount) => summary.damageTaken += amount;
            Action<CharacterBase> died = _ => summary.deaths++;
            c.OnDamageDealt += dealt;
            c.OnDamageTaken += taken;
            c.OnDeath += died;
            _unbinders.Add(() => { if (c != null) { c.OnDamageDealt -= dealt; c.OnDamageTaken -= taken; c.OnDeath -= died; } });

            var asc = c.AbilitySystem;
            if (asc != null)
            {
                Action<GameplayAbility> activated = ability =>
                {
                    summary.abilitiesUsed++;
                    var target = c is AICharacterBase ai ? ai.CurrentTarget : null;
                    Log("Ability", c, target, ability != null ? ability.abilityName : "?");
                };
                asc.OnAbilityActivated += activated;
                _unbinders.Add(() => { if (asc != null) asc.OnAbilityActivated -= activated; });
            }

            if (c is AICharacterBase aiChar && aiChar.StateMachine != null)
            {
                var sm = aiChar.StateMachine;
                Action<AIStateType, AIStateType> changed = (from, to) => Log("StateChange", c, null, $"{from} -> {to}");
                sm.OnStateChanged += changed;
                _unbinders.Add(() => { if (sm != null) sm.OnStateChanged -= changed; });
            }
        }

        // ------------------------------------------------------------------ Event handlers

        private void HandleKill(CharacterBase killer, CharacterBase victim)
        {
            if (killer != null && _summaries.TryGetValue(killer, out var s)) s.kills++;
            Log("Kill", killer, victim, victim != null && victim.LastDamageSource != null ? "" : "environment");
        }

        private void HandleTargetSwitched(AICharacterBase who, CharacterBase from, CharacterBase to, string reason)
        {
            if (who != null && _summaries.TryGetValue(who, out var s)) s.targetSwitches++;
            Log("TargetSwitch", who, to, $"{Name(from)} -> {Name(to)} ({reason})");
        }

        private void HandleFocusFire(AICharacterBase source, CharacterBase target, bool forced) =>
            Log("FocusFire", source, target, forced ? "forced" : "called");

        private void HandleSpatialQuery(AICharacterBase who, SpatialQueryResult result)
        {
            if (who != null && _summaries.TryGetValue(who, out var s)) s.spatialQueries++;
            var e = Log("SpatialQuery", who, null,
                $"{result.query}: {(result.found ? "found" : "none")} score {result.score:F1}, {result.candidatesTested} candidates");
            if (e != null && result.found) e.pos = ToArray(result.point);
        }

        private void HandlePlan(GoapAgent agent, GoapGoal goal, IReadOnlyList<GoapAction> plan)
        {
            if (agent == null || goal == null) return;
            Log("Plan", agent.Owner, agent.Owner != null ? agent.Owner.CurrentTarget : null, agent.PlanSummary);
        }

        /// <summary>Counts executed actions per AI (the viewer's "Decisions" tab).</summary>
        private void HandleActionStarted(GoapAgent agent, GoapAction action)
        {
            if (agent == null || action == null) return;
            string actor = Name(agent.Owner);
            if (!_data.utilityDecisions.TryGetValue(actor, out var counts)) _data.utilityDecisions[actor] = counts = new Dictionary<string, int>();
            counts.TryGetValue(action.Id, out int n);
            counts[action.Id] = n + 1;
            if (!_logUtilityChangesOnly) Log("Action", agent.Owner, null, action.Id);
        }

        private void HandlePing(CharacterBase pinger, PingType type, Vector3 location, CharacterBase target)
        {
            var e = Log("Ping", pinger, target, type.ToString());
            if (e != null) e.pos = ToArray(location);
        }

        private void HandleCoverDestroyed(CoverObject cover, Vector3 position)
        {
            var e = Log("CoverDestroyed", null, null, cover != null ? cover.name : "cover");
            if (e != null) e.pos = ToArray(position);
        }

        private void HandleDirector(string reason) => Log("Director", null, null, reason);

        private void HandleResolved(Team winner)
        {
            if (_written || !_recordingEnabled) return;
            _written = true;

            var msm = MatchStateManager.Instance;
            _data.winner = winner.ToString();
            _data.combatDuration = msm != null ? msm.CombatTimer : Time.timeSinceLevelLoad;

            var director = CombatDirector.Instance;
            if (director != null)
                foreach (var point in director.AggressionCurve)
                    _data.aggressionCurve.Add(new[] { point.x, point.y });

            BuildHeatmap();
            Write();
        }

        // ------------------------------------------------------------------ Output

        private void BuildHeatmap()
        {
            int minX = int.MaxValue, minZ = int.MaxValue, maxX = int.MinValue, maxZ = int.MinValue;
            foreach (var team in _heat.Values)
                foreach (var key in team.Keys)
                {
                    UnpackCell(key, out int x, out int z);
                    minX = Mathf.Min(minX, x); maxX = Mathf.Max(maxX, x);
                    minZ = Mathf.Min(minZ, z); maxZ = Mathf.Max(maxZ, z);
                }
            if (minX == int.MaxValue) return;

            var map = _data.heatmap;
            map.originX = minX;
            map.originZ = minZ;
            map.width = maxX - minX + 1;
            map.height = maxZ - minZ + 1;
            foreach (var team in _heat)
            {
                var grid = new int[map.width * map.height];
                foreach (var cell in team.Value)
                {
                    UnpackCell(cell.Key, out int x, out int z);
                    grid[(z - minZ) * map.width + (x - minX)] = cell.Value;
                }
                map.cells[team.Key] = grid;
            }
        }

        private void Write()
        {
            try
            {
                Directory.CreateDirectory(TelemetryFolder);
                string file = Path.Combine(TelemetryFolder, $"match_{DateTime.Now:yyyyMMdd_HHmmss}_{_data.sessionMatchIndex}.json");
                File.WriteAllText(file, JsonConvert.SerializeObject(_data, Formatting.Indented));
                LastWrittenPath = file;
                Debug.Log($"[Telemetry] {_data.events.Count} events written to {file}");
                OnTelemetryWritten?.Invoke(file);
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[Telemetry] Could not write match telemetry: {e.Message}");
            }
        }

        // ------------------------------------------------------------------ Helpers

        private TelemetryEvent Log(string type, CharacterBase actor, CharacterBase target, string detail)
        {
            if (!_recordingEnabled || _written) return null;
            if (_data.events.Count >= _maxEvents) { _data.droppedEvents++; return null; }

            var e = new TelemetryEvent
            {
                t = CurrentTime(),
                type = type,
                actor = Name(actor),
                target = target != null ? Name(target) : null,
                detail = detail,
                pos = actor != null ? ToArray(actor.transform.position) : null
            };
            _data.events.Add(e);
            return e;
        }

        private static float CurrentTime()
        {
            var msm = MatchStateManager.Instance;
            if (msm == null) return Time.timeSinceLevelLoad;
            if (msm.IsDeploying()) return -msm.DeploymentRemaining;
            return msm.CombatTimer;
        }

        private static string Name(CharacterBase c) => c != null ? c.DisplayName : "none";
        private static float[] ToArray(Vector3 v) => new[] { (float)Math.Round(v.x, 2), (float)Math.Round(v.y, 2), (float)Math.Round(v.z, 2) };
        private static long PackCell(int x, int z) => ((long)x << 32) | (uint)z;
        private static void UnpackCell(long key, out int x, out int z) { x = (int)(key >> 32); z = (int)(key & 0xffffffffL); }
    }
}
