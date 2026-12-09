using System;
using System.Collections.Generic;
using UnityEngine;
using VanguardProtocol.Characters;
using VanguardProtocol.Combat;
using VanguardProtocol.Systems;

namespace VanguardProtocol.AbilitySystem.Abilities
{
    /// <summary>
    /// Echo passive: the first time each ally drops below 20% HP in a match, they receive an
    /// automatic 15 HP emergency heal. Fully event-driven: subscribes to each ally's health delegate
    /// through TeamManager registration, no polling.
    /// </summary>
    [RequireComponent(typeof(CharacterBase))]
    public class TriagePassive : MonoBehaviour
    {
        [SerializeField] private float _threshold = 0.2f;
        [SerializeField] private float _healAmount = 15f;

        private CharacterBase _owner;
        private readonly HashSet<CharacterBase> _triggered = new HashSet<CharacterBase>();
        private readonly Dictionary<CharacterBase, Action<float, float>> _handlers = new Dictionary<CharacterBase, Action<float, float>>();

        private void Start()
        {
            _owner = GetComponent<CharacterBase>();
            if (TeamManager.Instance == null) return;

            TeamManager.Instance.OnCharacterRegistered += HandleRegistered;
            if (TeamManager.Instance.TryGetTeam(_owner, out var team))
                foreach (var ally in TeamManager.Instance.GetTeamMembers(team))
                    Watch(ally);
        }

        private void OnDestroy()
        {
            if (TeamManager.Instance != null)
                TeamManager.Instance.OnCharacterRegistered -= HandleRegistered;
            foreach (var kvp in _handlers)
                if (kvp.Key != null) kvp.Key.OnHealthChanged -= kvp.Value;
            _handlers.Clear();
        }

        private void HandleRegistered(CharacterBase character, Team team)
        {
            if (TeamManager.Instance.TryGetTeam(_owner, out var myTeam) && myTeam == team)
                Watch(character);
            else if (character == _owner)
                foreach (var ally in TeamManager.Instance.GetTeamMembers(team))
                    Watch(ally);
        }

        private void Watch(CharacterBase ally)
        {
            if (ally == null || _handlers.ContainsKey(ally)) return;
            Action<float, float> handler = (oldHp, newHp) => OnAllyHealthChanged(ally, oldHp, newHp);
            _handlers[ally] = handler;
            ally.OnHealthChanged += handler;
        }

        private void OnAllyHealthChanged(CharacterBase ally, float oldHp, float newHp)
        {
            if (_owner == null || !_owner.IsAlive || !ally.IsAlive || _triggered.Contains(ally)) return;
            if (newHp >= oldHp) return;

            float max = ally.Attributes.maxHealth.CurrentValue;
            if (max <= 0f || newHp / max >= _threshold) return;

            _triggered.Add(ally);
            ally.Heal(_healAmount, _owner);
            TimedVisual.Pulse(ally.AimPoint, 1.2f, new Color(0.3f, 1f, 0.5f, 0.6f), 0.4f);
        }
    }
}
