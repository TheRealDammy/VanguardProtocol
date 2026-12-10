using System;
using System.Collections.Generic;
using UnityEngine;
using VanguardProtocol.AI.BehaviourTrees;

namespace VanguardProtocol.AI.Utility
{
    /// <summary>
    /// Utility decision layer (GDD 8.7). Runs on its own 0.25s schedule, independent of the BT
    /// tick, scores every registered action and writes the winner's id to the blackboard.
    /// BTNode_UtilityDispatch reads it and runs the matching subtree: Utility decides, BT executes.
    /// </summary>
    public class UtilityEvaluator : MonoBehaviour
    {
        [Header("Config")]
        [SerializeField] private float _evaluationInterval = 0.25f;
        [Tooltip("Bonus for the action already running. Stops two near-equal actions thrashing.")]
        [SerializeField] private float _commitmentBonus = 5f;

        [Header("Debug")]
        [SerializeField] private bool _logScores = false;

        private readonly List<ScoredAction> _actions = new List<ScoredAction>();
        private BehaviourTree _bt;
        private float _timer;

        public IReadOnlyList<ScoredAction> Actions => _actions;
        public UtilityActionType SelectedAction { get; private set; }
        public ScoredAction SelectedScoredAction { get; private set; }

        /// <summary>Raised after each evaluation (telemetry snapshots, debug overlays).</summary>
        public static event Action<UtilityEvaluator, ScoredAction> OnEvaluated;

        private void Awake()
        {
            _bt = GetComponent<BehaviourTree>();
            _timer = UnityEngine.Random.Range(0f, _evaluationInterval); // stagger across AI
        }

        private void Update()
        {
            _timer -= Time.deltaTime;
            if (_timer > 0f) return;
            _timer = _evaluationInterval;
            Evaluate();
        }

        public void RegisterAction(ScoredAction action)
        {
            if (action != null && !_actions.Exists(a => a.Id == action.Id)) _actions.Add(action);
        }

        /// <summary>Force an immediate re-evaluation (e.g. after a ping or a cover being destroyed).</summary>
        public void EvaluateNow() => Evaluate();

        private void Evaluate()
        {
            if (_bt == null) _bt = GetComponent<BehaviourTree>(); // may be added after this Awake
            if (_bt == null || _bt.Context == null || _actions.Count == 0) return;
            if (!_bt.Context.Owner.IsAlive) return;

            ScoredAction best = null;
            float bestScore = float.MinValue;

            foreach (var action in _actions)
            {
                float score = action.Evaluate(_bt.Context);
                if (action == SelectedScoredAction) score += _commitmentBonus;
                if (score > bestScore)
                {
                    bestScore = score;
                    best = action;
                }
            }

            if (best == null) return;

            SelectedScoredAction = best;
            SelectedAction = best.ActionType;
            _bt.Context.SetData(BTContext.KEY_SELECTED_ACTION, SelectedAction);
            _bt.Context.SetData(BTContext.KEY_SELECTED_ACTION_ID, best.Id);

            OnEvaluated?.Invoke(this, best);
            if (_logScores) LogScores(best);
        }

        private void LogScores(ScoredAction winner)
        {
            var sb = new System.Text.StringBuilder();
            sb.AppendLine($"[Utility] {gameObject.name}: {winner.Id} ({winner.LastScore:F1})");
            foreach (var a in _actions)
                sb.AppendLine($"  {a.Id}: {a.LastScore:F1}{(a == winner ? "  <" : "")}");
            Debug.Log(sb.ToString());
        }
    }
}
