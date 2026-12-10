using System;
using System.Collections.Generic;
using UnityEngine;
using VanguardProtocol.AbilitySystem;
using VanguardProtocol.Characters;
using VanguardProtocol.Systems;

namespace VanguardProtocol.AI.Director
{
    /// <summary>
    /// Watches the player for one match and writes a MatchPatternRecord into the
    /// SessionPatternTracker when the match resolves (GDD 8.5.1). Pure observer: it subscribes to
    /// events the player, TeamManager and MatchStateManager already raise.
    /// </summary>
    [DefaultExecutionOrder(-70)]
    public class MatchPatternRecorder : MonoBehaviour
    {
        [SerializeField] private float _zoneSampleInterval = 0.5f;

        /// <summary>The record written for the most recent match (for the results screen and telemetry).</summary>
        public static MatchPatternRecord LastRecord { get; private set; }
        public static event Action<MatchPatternRecord> OnRecordWritten;

        private PlayerCharacter _player;
        private readonly Dictionary<MapZone, float> _zoneTime = new Dictionary<MapZone, float>();
        private string _firstTargetRole;
        private int _abilityUses;
        private float _survivalTime = -1f;
        private float _sampleTimer;
        private bool _written;

        private void Start()
        {
            var tm = TeamManager.Instance;
            if (tm != null)
            {
                tm.OnCharacterRegistered += (c, t) => TryBindPlayer(c);
                foreach (var c in tm.GetTeamMembers(Team.Blue)) TryBindPlayer(c);
            }

            var msm = MatchStateManager.Instance;
            if (msm != null) msm.OnMatchResolved += HandleResolved;
        }

        private void OnDestroy()
        {
            Unbind();
            var msm = MatchStateManager.Instance;
            if (msm != null) msm.OnMatchResolved -= HandleResolved;
        }

        private void TryBindPlayer(CharacterBase character)
        {
            if (_player != null || !(character is PlayerCharacter pc)) return;
            _player = pc;
            _player.OnKill += HandlePlayerKill;
            _player.OnDeath += HandlePlayerDeath;
            if (_player.AbilitySystem != null) _player.AbilitySystem.OnAbilityActivated += HandleAbility;
        }

        private void Unbind()
        {
            if (_player == null) return;
            _player.OnKill -= HandlePlayerKill;
            _player.OnDeath -= HandlePlayerDeath;
            if (_player.AbilitySystem != null) _player.AbilitySystem.OnAbilityActivated -= HandleAbility;
        }

        private void Update()
        {
            var msm = MatchStateManager.Instance;
            if (_player == null || !_player.IsAlive || msm == null || !msm.IsInCombat()) return;

            _sampleTimer -= Time.deltaTime;
            if (_sampleTimer > 0f) return;
            _sampleTimer = _zoneSampleInterval;

            var zone = ZoneVolume.ZoneAt(_player.transform.position);
            if (zone == MapZone.None) return;
            _zoneTime.TryGetValue(zone, out float t);
            _zoneTime[zone] = t + _zoneSampleInterval;
        }

        private void HandlePlayerKill(CharacterBase victim)
        {
            if (_firstTargetRole == null && victim != null && victim.RoleTag.IsValid())
                _firstTargetRole = victim.RoleTag.name;
        }

        private void HandlePlayerDeath(CharacterBase _)
        {
            var msm = MatchStateManager.Instance;
            _survivalTime = msm != null ? msm.CombatTimer : Time.timeSinceLevelLoad;
        }

        private void HandleAbility(GameplayAbility ability) => _abilityUses++;

        private void HandleResolved(Team winner)
        {
            if (_written || _player == null) return;
            _written = true;

            var msm = MatchStateManager.Instance;
            float duration = msm != null ? msm.CombatTimer : Time.timeSinceLevelLoad;

            MapZone preferred = MapZone.None;
            float best = 0f;
            foreach (var kv in _zoneTime)
                if (kv.Value > best) { best = kv.Value; preferred = kv.Key; }

            var record = new MatchPatternRecord
            {
                firstTargetRole = _firstTargetRole,
                preferredZone = preferred,
                abilityUses = _abilityUses,
                survivalTime = _survivalTime >= 0f ? _survivalTime : duration,
                matchDuration = duration,
                playerWon = winner == Team.Blue
            };

            SessionPatternTracker.AddRecord(record);
            LastRecord = record;
            Debug.Log($"[MatchPatternRecorder] Recorded match {SessionPatternTracker.Matches.Count}: first kill {_firstTargetRole ?? "none"}, " +
                      $"zone {preferred}, {_abilityUses} abilities, survived {record.survivalTime:F0}s, won {record.playerWon}");
            OnRecordWritten?.Invoke(record);
        }
    }
}
