using System.Collections.Generic;
using UnityEngine;
using VanguardProtocol.Characters;

namespace VanguardProtocol.AI.BehaviourTrees
{
    /// <summary>
    /// Blackboard passed through every BT tick. Typed keys avoid magic strings; timed keys
    /// (focus fire, ping orders, retreat latches) expire on their own so no system has to clean up.
    /// </summary>
    public class BTContext
    {
        public AICharacterBase Owner { get; }

        private readonly Dictionary<string, object> _data = new Dictionary<string, object>();
        private readonly Dictionary<string, float> _timers = new Dictionary<string, float>();

        // -- Shared keys --
        public const string KEY_TARGET = "CurrentTarget";
        public const string KEY_ALLY_NEED = "AllyInNeed";
        public const string KEY_COVER_POINT = "CoverPoint";
        public const string KEY_COVER_OBJECT = "CoverObject";
        public const string KEY_COVER_QUERY_TIME = "CoverQueryTime";
        public const string KEY_FLANK_POINT = "FlankPoint";
        public const string KEY_ABILITY_READY = "AbilityReady";
        public const string KEY_SELECTED_ACTION = "SelectedAction";        // UtilityActionType (category)
        public const string KEY_SELECTED_ACTION_ID = "SelectedActionId";   // ScoredAction id (dispatch key)
        public const string KEY_FOCUS_TARGET = "FocusTarget";              // focus fire / enemy ping
        public const string KEY_PING_POSITION = "PingPosition";
        public const string KEY_RALLY_POINT = "RallyPoint";                // deployment / adaptive pre-position
        public const string KEY_STRAFE_POINT = "StrafePoint";
        public const string KEY_OVERWATCH_POINT = "OverwatchPoint";
        public const string KEY_IGNORE_LOW_HP = "IgnoreLowHP";             // Assault rage: fight instead of retreat
        public const string KEY_HUNTER = "HunterProfile";
        public const string KEY_TACTICIAN = "TacticianProfile";

        // -- Timer keys --
        public const string TIMER_FOCUS = "Timer.Focus";
        public const string TIMER_PING_MOVE = "Timer.PingMove";
        public const string TIMER_DANGER = "Timer.Danger";
        public const string TIMER_RETREAT = "Timer.Retreat";
        public const string TIMER_RETREAT_COOLDOWN = "Timer.RetreatCooldown";
        public const string TIMER_FORCE_FLANK = "Timer.ForceFlank";
        public const string TIMER_FLANKED = "Timer.Flanked";
        public const string TIMER_PEEK = "Timer.Peek";
        public const string TIMER_STRAFE = "Timer.Strafe";
        public const string TIMER_RELOCATE = "Timer.Relocate";
        public const string TIMER_DISENGAGE = "Timer.Disengage";

        public BTContext(AICharacterBase owner)
        {
            Owner = owner;
        }

        // -- Blackboard --
        public void SetData<T>(string key, T value) => _data[key] = value;

        public T TryGetData<T>(string key)
        {
            if (_data.TryGetValue(key, out object val) && val is T typed) return typed;
            return default;
        }

        public bool TryGetData<T>(string key, out T value)
        {
            if (_data.TryGetValue(key, out object val) && val is T typed) { value = typed; return true; }
            value = default;
            return false;
        }

        public bool HasData(string key) => _data.ContainsKey(key);
        public void ClearData(string key) => _data.Remove(key);

        // -- Timers --
        public void SetTimer(string key, float seconds) => _timers[key] = Time.time + seconds;
        public bool IsTimerActive(string key) => _timers.TryGetValue(key, out float until) && Time.time < until;
        public float TimerRemaining(string key) => _timers.TryGetValue(key, out float until) ? Mathf.Max(0f, until - Time.time) : 0f;
        public void ClearTimer(string key) => _timers.Remove(key);

        // -- Convenience --
        public CharacterBase GetTarget() => TryGetData<CharacterBase>(KEY_TARGET);

        public void SetTarget(CharacterBase target)
        {
            if (target == null) ClearData(KEY_TARGET);
            else SetData(KEY_TARGET, target);
            Owner.SetTarget(target);
        }

        public Vector3? GetCoverPoint() => TryGetData(KEY_COVER_POINT, out Vector3 p) ? p : (Vector3?)null;

        public void InvalidateCover()
        {
            ClearData(KEY_COVER_POINT);
            ClearData(KEY_COVER_OBJECT);
            ClearData(KEY_COVER_QUERY_TIME);
            Owner.SetCover(null);
        }
    }
}
