using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using VanguardProtocol.AbilitySystem;
using VanguardProtocol.AI;
using VanguardProtocol.Characters;

namespace VanguardProtocol.Systems
{
    public enum Team
    {
        Red,
        Blue
    }

    /// <summary>
    /// Central registry and query interface for match team data (GDD 7.2). Any system can ask
    /// team questions without holding actor references. Scene-scoped: a replay reloads the scene,
    /// which rebuilds a clean registry.
    /// </summary>
    [DefaultExecutionOrder(-100)]
    public class TeamManager : MonoBehaviour
    {
        public static TeamManager Instance { get; private set; }

        private readonly List<CharacterEntry> _blueTeam = new List<CharacterEntry>();
        private readonly List<CharacterEntry> _redTeam = new List<CharacterEntry>();

        // -- Events --
        public event Action<CharacterBase, Team> OnCharacterRegistered;
        public event Action<CharacterBase, Team> OnCharacterEliminated;
        public event Action<CharacterBase, CharacterBase> OnKill; // (killer, victim)
        public event Action<Team> OnTeamWiped;
        public event Action<Team> OnMatchOver;                    // winning team
        public event Action<CharacterBase, CharacterBase> OnTargetChanged; // (character, newTarget)

        public bool IsGameOver { get; private set; }

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }
            Instance = this;
            ThreatScorer.Reset();
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        // -- Registration --

        public void RegisterCharacter(CharacterBase character, Team team)
        {
            if (character == null || FindEntry(character) != null) return;

            var entry = new CharacterEntry(character, team);
            (team == Team.Blue ? _blueTeam : _redTeam).Add(entry);
            character.SetTeam(team == Team.Blue ? GameplayTags.Team_Blue : GameplayTags.Team_Red);

            character.OnDeath += OnCharacterDied;
            character.OnDamageDealt += entry.DamageDealtHandler;

            OnCharacterRegistered?.Invoke(character, team);
        }

        // -- Queries --

        public bool TryGetTeam(CharacterBase character, out Team team)
        {
            var entry = FindEntry(character);
            team = entry?.team ?? Team.Blue;
            return entry != null;
        }

        public List<CharacterBase> GetTeamMembers(Team team)
        {
            return ListFor(team).Select(e => e.character).ToList();
        }

        public List<CharacterBase> GetAliveTeamMembers(Team team)
        {
            return ListFor(team).Where(e => e.character != null && e.character.IsAlive).Select(e => e.character).ToList();
        }

        public List<CharacterBase> GetAliveEnemies(Team team) => GetAliveTeamMembers(Opposite(team));

        public CharacterBase GetPlayer(Team team)
        {
            return ListFor(team).Select(e => e.character).FirstOrDefault(c => c is PlayerCharacter);
        }

        public CharacterBase GetLowestHPAlly(Team team, CharacterBase exclude = null)
        {
            return GetAliveTeamMembers(team)
                .Where(c => c != exclude)
                .OrderBy(c => c.GetHealthPercentage())
                .FirstOrDefault();
        }

        public CharacterBase GetNearestEnemy(Vector3 position, Team requestingTeam)
        {
            return GetAliveEnemies(requestingTeam)
                .OrderBy(e => (position - e.transform.position).sqrMagnitude)
                .FirstOrDefault();
        }

        public CharacterBase GetNearestAlly(Vector3 position, Team requestingTeam, CharacterBase exclude = null)
        {
            return GetAliveTeamMembers(requestingTeam)
                .Where(c => c != exclude)
                .OrderBy(a => (position - a.transform.position).sqrMagnitude)
                .FirstOrDefault();
        }

        public TeamHealthState GetTeamHealthState(Team team)
        {
            var alive = GetAliveTeamMembers(team);
            if (alive.Count == 0) return TeamHealthState.Wiped;

            float current = alive.Sum(c => c.Attributes.health.CurrentValue);
            float max = alive.Sum(c => c.Attributes.maxHealth.CurrentValue);
            float pct = max > 0f ? current / max : 0f;

            if (pct > 0.6f) return TeamHealthState.Healthy;
            if (pct > 0.3f) return TeamHealthState.Damaged;
            return TeamHealthState.Critical;
        }

        /// <summary>Team's remaining health as a fraction of its full roster's max health (used to settle timeouts).</summary>
        public float GetTeamHealthFraction(Team team)
        {
            var all = ListFor(team);
            float max = all.Sum(e => e.character.Attributes.maxHealth.CurrentValue);
            float current = all.Where(e => e.character.IsAlive).Sum(e => e.character.Attributes.health.CurrentValue);
            return max > 0f ? current / max : 0f;
        }

        public int GetAliveCount(Team team) => GetAliveTeamMembers(team).Count;

        public bool IsMatchOver() => IsGameOver;

        // -- Targeting --

        public int GetTargetingCount(CharacterBase target, Team attackingTeam, CharacterBase exclude = null)
        {
            return ListFor(attackingTeam).Count(e => e.CurrentTarget == target && e.character != exclude && e.character.IsAlive);
        }

        public CharacterBase GetCurrentTarget(CharacterBase character) => FindEntry(character)?.CurrentTarget;

        public void SetCharcterTarget(CharacterBase character, CharacterBase target)
        {
            var entry = FindEntry(character);
            if (entry == null || entry.CurrentTarget == target) return;
            entry.CurrentTarget = target;
            OnTargetChanged?.Invoke(character, target);
        }

        /// <summary>Characters (alive) whose current target is <paramref name="target"/>.</summary>
        public List<CharacterBase> GetAttackersOf(CharacterBase target)
        {
            return _redTeam.Concat(_blueTeam)
                .Where(e => e.CurrentTarget == target && e.character.IsAlive)
                .Select(e => e.character).ToList();
        }

        // -- Gameplay Events --

        /// <summary>
        /// Delivers a Gameplay Event to every alive member of a team within <paramref name="radius"/>
        /// of <paramref name="origin"/> (radius &lt;= 0 means the whole team). Pings, focus fire,
        /// retreat calls and director changes all travel through this one channel.
        /// </summary>
        public void SendGameplayEventToTeam(Team team, GameplayTag eventTag, GameplayEventData data,
            Vector3 origin = default, float radius = 0f, CharacterBase exclude = null)
        {
            foreach (var member in GetAliveTeamMembers(team))
            {
                if (member == exclude || member.AbilitySystem == null) continue;
                if (radius > 0f && (member.transform.position - origin).sqrMagnitude > radius * radius) continue;
                member.AbilitySystem.HandleGameplayEvent(eventTag, data);
            }
        }

        // -- Internal --

        private List<CharacterEntry> ListFor(Team team) => team == Team.Red ? _redTeam : _blueTeam;
        private static Team Opposite(Team team) => team == Team.Red ? Team.Blue : Team.Red;

        private void OnCharacterDied(CharacterBase character)
        {
            var entry = FindEntry(character);
            if (entry == null) return;

            character.OnDeath -= OnCharacterDied;
            character.OnDamageDealt -= entry.DamageDealtHandler;
            entry.CurrentTarget = null;

            OnCharacterEliminated?.Invoke(character, entry.team);
            if (character.LastDamageSource != null)
                OnKill?.Invoke(character.LastDamageSource, character);

            SendGameplayEventToTeam(entry.team, GameplayTags.Event_CharacterEliminated,
                new GameplayEventData { target = character, instigator = character.LastDamageSource, location = character.transform.position });

            EvaluateMatchState();
        }

        /// <summary>
        /// GDD 2.1: Blue loses if the player is eliminated OR both AI teammates are eliminated.
        /// Red loses when all three are eliminated.
        /// </summary>
        private void EvaluateMatchState()
        {
            if (IsGameOver) return;

            bool blueLost = HasTeamLost(_blueTeam);
            bool redLost = _redTeam.Count > 0 && _redTeam.All(e => !e.character.IsAlive);

            if (blueLost)
            {
                OnTeamWiped?.Invoke(Team.Blue);
                EndMatch(Team.Red); // a mutual wipe counts against the player's team
            }
            else if (redLost)
            {
                OnTeamWiped?.Invoke(Team.Red);
                EndMatch(Team.Blue);
            }
        }

        private static bool HasTeamLost(List<CharacterEntry> team)
        {
            if (team.Count == 0) return false;

            var player = team.FirstOrDefault(e => e.character is PlayerCharacter);
            if (player == null) return team.All(e => !e.character.IsAlive);
            if (!player.character.IsAlive) return true;

            var aiTeammates = team.Where(e => !(e.character is PlayerCharacter)).ToList();
            return aiTeammates.Count > 0 && aiTeammates.All(e => !e.character.IsAlive);
        }

        /// <summary>Called by MatchStateManager when the timer expires.</summary>
        public void ForceEndMatch(Team winner)
        {
            if (IsGameOver) return;
            EndMatch(winner);
        }

        private void EndMatch(Team winningTeam)
        {
            IsGameOver = true;
            OnMatchOver?.Invoke(winningTeam);
        }

        private CharacterEntry FindEntry(CharacterBase character)
        {
            if (character == null) return null;
            return _blueTeam.FirstOrDefault(e => e.character == character) ?? _redTeam.FirstOrDefault(e => e.character == character);
        }

        private class CharacterEntry
        {
            public readonly CharacterBase character;
            public readonly Team team;
            public CharacterBase CurrentTarget;
            public readonly Action<CharacterBase, float> DamageDealtHandler;

            public CharacterEntry(CharacterBase character, Team team)
            {
                this.character = character;
                this.team = team;
                // Threat is "damage this character has dealt" (GDD 8.1), keyed by the attacker
                DamageDealtHandler = (victim, amount) => ThreatScorer.RegisterDamage(character, amount);
            }
        }
    }

    public enum TeamHealthState
    {
        Healthy,
        Damaged,
        Critical,
        Wiped
    }
}
