using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using VanguardProtocol.AI.BehaviourTrees;
using VanguardProtocol.Characters;

namespace VanguardProtocol.AI.Planning
{
    /// <summary>
    /// Goal-Oriented Action Planning (F.E.A.R. style) on top of the BT:
    ///
    ///   Utility   every goal scores its priority from the situation; the best reachable goal wins
    ///   GOAP      A* finds the cheapest chain of actions from the sensed world state to that goal
    ///   BT        each action is a BT node; BTNode_GoapExecute ticks the current one
    ///
    /// Reactivity: the world state is re-sensed every BT tick; when a fact that matters flips
    /// (target lost / disabled / reloading, we became exposed...) the agent replans immediately
    /// instead of waiting for a timer. A replan that produces the same next action keeps it running.
    ///
    /// Variety: each agent has a personality (fixed per-action cost bias), recently used actions
    /// cost more, failed actions are penalised for a while, and the squad remembers tactics the
    /// player has punished this match (Squad.TacticPenalty).
    /// </summary>
    public class GoapAgent : MonoBehaviour
    {
        [SerializeField] private float _goalInterval = 0.25f;
        [SerializeField] private float _goalHysteresis = 8f;
        [SerializeField] private float _opportunityInterval = 1.5f;
        [Tooltip("A cheaper alternative plan replaces the running one only if it saves this fraction.")]
        [SerializeField] private float _switchSaving = 0.25f;
        [SerializeField] private float _personalityRange = 0.2f;
        [SerializeField] private float _recencyWindow = 10f;
        [SerializeField] private float _recencyPenalty = 0.3f;
        [SerializeField] private float _failurePenalty = 4f;
        [SerializeField] private bool _logPlans;

        /// <summary>(agent, goal, plan): every new plan. Telemetry and the debug overlay listen.</summary>
        public static event Action<GoapAgent, GoapGoal, IReadOnlyList<GoapAction>> OnPlanFormed;
        public static event Action<GoapAgent, GoapAction> OnActionStarted;
        public static event Action<GoapAgent, GoapAction> OnActionFailed;

        /// <summary>Returns the bit-packed world state for this agent.</summary>
        public Func<BTContext, ulong> Sensor { get; set; }
        /// <summary>Extra cost multiplier hook (role tuning, squad roles, Director). Defaults to 1.</summary>
        public Func<GoapAction, BTContext, float> CostScale { get; set; }
        /// <summary>Facts whose change triggers an immediate replan.</summary>
        public ulong ReplanOnChange { get; set; } = ulong.MaxValue;

        public AICharacterBase Owner { get; private set; }
        public GoapGoal CurrentGoal { get; private set; }
        public GoapAction CurrentAction => _plan.Count > _planIndex && _running ? _plan[_planIndex] : null;
        public IReadOnlyList<GoapAction> Plan => _plan;
        public int PlanIndex => _planIndex;
        public ulong State { get; private set; }
        public string PlanSummary { get; private set; } = "";

        private readonly List<GoapAction> _actions = new List<GoapAction>();
        private readonly List<GoapGoal> _goals = new List<GoapGoal>();
        private readonly List<float> _costs = new List<float>();
        private readonly List<GoapAction> _plan = new List<GoapAction>();
        private readonly List<GoapAction> _candidate = new List<GoapAction>();
        private readonly Dictionary<string, float> _personality = new Dictionary<string, float>();
        private readonly Dictionary<string, float> _lastUsed = new Dictionary<string, float>();
        private readonly Dictionary<string, float> _failedUntil = new Dictionary<string, float>();
        private readonly Dictionary<GoapGoal, float> _unplannableUntil = new Dictionary<GoapGoal, float>();

        private int _planIndex;
        private bool _running;
        private float _actionStarted;
        private float _nextGoalEval;
        private float _nextOpportunity;
        private bool _replanRequested;
        private string _replanReason;
        private bool _hasState;

        private void Awake() => Owner = GetComponent<AICharacterBase>();

        public void AddAction(GoapAction action) { if (action != null && !_actions.Exists(a => a.Id == action.Id)) _actions.Add(action); }
        public void AddGoal(GoapGoal goal) { if (goal != null && !_goals.Contains(goal)) _goals.Add(goal); }
        public IReadOnlyList<GoapAction> Actions => _actions;
        public IReadOnlyList<GoapGoal> Goals => _goals;

        public void RequestReplan(string reason)
        {
            _replanRequested = true;
            _replanReason = reason;
        }

        // ------------------------------------------------------------------ Tick (from BTNode_GoapExecute)

        public BTNodeStatus Tick(BTContext ctx)
        {
            if (Sensor == null) return BTNodeStatus.Failure;

            ulong state = Sensor(ctx);
            if (_hasState && ((state ^ State) & ReplanOnChange) != 0)
                RequestReplan("world changed: " + GoapFacts.Describe(state & ~State & ReplanOnChange, State & ~state & ReplanOnChange));
            State = state;
            _hasState = true;

            if (Time.time >= _nextGoalEval || _replanRequested)
            {
                _nextGoalEval = Time.time + _goalInterval;
                SelectGoal(ctx, state);
            }
            if (CurrentGoal == null) { Abort(ctx); return BTNodeStatus.Failure; }

            if (CurrentGoal.Desired.SatisfiedBy(state))
            {
                Abort(ctx);
                ClearPlan();
                _nextGoalEval = 0f; // pick the next goal straight away
                return BTNodeStatus.Running;
            }

            bool needPlan = _plan.Count == 0 || _planIndex >= _plan.Count || _replanRequested;
            if (needPlan) MakePlan(ctx, state);
            else if (Time.time >= _nextOpportunity) ConsiderBetterPlan(ctx, state);
            if (_plan.Count == 0) return BTNodeStatus.Failure;

            var action = _plan[_planIndex];

            // The world moved under the plan: the next step can no longer run
            if (!action.Preconditions.SatisfiedBy(state) || !action.IsValid(ctx))
            {
                MakePlan(ctx, state);
                if (_plan.Count == 0) return BTNodeStatus.Failure;
                action = _plan[_planIndex];
            }

            if (!_running)
            {
                _running = true;
                _actionStarted = Time.time;
                _lastUsed[action.Id] = Time.time;
                action.Node.OnEnter();
                OnActionStarted?.Invoke(this, action);
            }

            var status = action.Node.Tick(ctx);
            if (status == BTNodeStatus.Running && Time.time - _actionStarted > action.MaxDuration) status = BTNodeStatus.Failure;

            if (status == BTNodeStatus.Success)
            {
                action.Node.OnExit(status);
                _running = false;
                _planIndex++;
                if (_planIndex >= _plan.Count) _nextGoalEval = 0f;
            }
            else if (status == BTNodeStatus.Failure)
            {
                action.Node.OnExit(status);
                _running = false;
                _failedUntil[action.Id] = Time.time + 3f;
                OnActionFailed?.Invoke(this, action);
                RequestReplan($"{action.Id} failed");
            }
            return BTNodeStatus.Running;
        }

        /// <summary>Stop the current action (BT branch interrupted, goal switched).</summary>
        public void Abort(BTContext ctx)
        {
            if (!_running || _planIndex >= _plan.Count) { _running = false; return; }
            _plan[_planIndex].Node.OnExit(BTNodeStatus.Failure);
            _running = false;
        }

        // ------------------------------------------------------------------ Goals

        private void SelectGoal(BTContext ctx, ulong state)
        {
            GoapGoal best = null;
            float bestScore = 0f;
            foreach (var goal in _goals)
            {
                if (goal.Desired.SatisfiedBy(state)) continue;
                if (_unplannableUntil.TryGetValue(goal, out float until) && Time.time < until) continue;
                float score = goal.GetPriority(ctx);
                if (goal == CurrentGoal) score += _goalHysteresis;
                if (score > bestScore) { bestScore = score; best = goal; }
            }

            if (best == CurrentGoal) return;
            Abort(ctx);
            ClearPlan();
            CurrentGoal = best;
            _replanRequested = true;
            _replanReason = best != null ? $"goal -> {best.Id}" : "no goal";
        }

        // ------------------------------------------------------------------ Planning

        private void MakePlan(BTContext ctx, ulong state)
        {
            _replanRequested = false;
            if (CurrentGoal == null) return;

            if (!Solve(ctx, state, CurrentGoal, _candidate, out float cost))
            {
                // Can't reach this goal right now: drop it briefly so the next-best goal gets a go
                Abort(ctx);
                ClearPlan();
                _unplannableUntil[CurrentGoal] = Time.time + 1f;
                CurrentGoal = null;
                _nextGoalEval = 0f;
                return;
            }

            // Same next step as the running one: keep it going (no OnExit/OnEnter churn)
            bool keepRunning = _running && _planIndex < _plan.Count && _candidate.Count > 0 && _candidate[0] == _plan[_planIndex];
            if (!keepRunning) Abort(ctx);

            _plan.Clear();
            _plan.AddRange(_candidate);
            _planIndex = 0;
            _running = keepRunning;
            _nextOpportunity = Time.time + _opportunityInterval;
            PublishPlan(cost);
        }

        /// <summary>Periodically look for a clearly cheaper way to the same goal.</summary>
        private void ConsiderBetterPlan(BTContext ctx, ulong state)
        {
            _nextOpportunity = Time.time + _opportunityInterval;
            if (CurrentGoal == null || !Solve(ctx, state, CurrentGoal, _candidate, out float candidateCost)) return;
            if (_candidate.Count == 0 || _candidate[0] == _plan[_planIndex]) return;

            float remaining = 0f;
            for (int i = _planIndex; i < _plan.Count; i++) remaining += CostOf(_plan[i], ctx);
            if (candidateCost < remaining * (1f - _switchSaving)) RequestReplan("cheaper plan available");
        }

        private bool Solve(BTContext ctx, ulong state, GoapGoal goal, List<GoapAction> result, out float cost)
        {
            _usable.Clear();
            _costs.Clear();
            foreach (var action in _actions)
            {
                if (!action.IsValid(ctx)) continue;
                _usable.Add(action);
                _costs.Add(CostOf(action, ctx));
            }
            return GoapPlanner.Plan(state, goal.Desired, _usable, _costs, result, out cost);
        }

        private readonly List<GoapAction> _usable = new List<GoapAction>();

        /// <summary>Base cost x personality x recency x role/squad/Director scale, plus failure penalty.</summary>
        public float CostOf(GoapAction action, BTContext ctx)
        {
            float cost = action.BaseCost(ctx) * Personality(action.Id);
            if (_lastUsed.TryGetValue(action.Id, out float used) && Time.time - used < _recencyWindow
                && !(CurrentAction == action)) cost *= 1f + _recencyPenalty;
            if (CostScale != null) cost *= CostScale(action, ctx);
            if (_failedUntil.TryGetValue(action.Id, out float until) && Time.time < until) cost += _failurePenalty;
            return Mathf.Max(0.05f, cost);
        }

        private float Personality(string actionId)
        {
            if (_personality.TryGetValue(actionId, out float p)) return p;
            var rng = new System.Random(GetInstanceID() * 397 ^ actionId.GetHashCode());
            p = 1f + ((float)rng.NextDouble() * 2f - 1f) * _personalityRange;
            _personality[actionId] = p;
            return p;
        }

        private void ClearPlan()
        {
            _plan.Clear();
            _planIndex = 0;
            _running = false;
            PlanSummary = CurrentGoal != null ? CurrentGoal.Id : "";
        }

        private void PublishPlan(float cost)
        {
            var sb = new StringBuilder(CurrentGoal.Id).Append(": ");
            for (int i = 0; i < _plan.Count; i++) sb.Append(i > 0 ? " > " : "").Append(_plan[i].Id);
            PlanSummary = sb.ToString();
            if (_logPlans) Debug.Log($"[GOAP] {name} {PlanSummary} (cost {cost:F1}, {_replanReason})", this);
            OnPlanFormed?.Invoke(this, CurrentGoal, _plan);
        }
    }

    /// <summary>BT leaf that hands execution to the GOAP agent. Fails only when there is no goal or plan.</summary>
    public class BTNode_GoapExecute : BTNode
    {
        private readonly GoapAgent _agent;

        public BTNode_GoapExecute(GoapAgent agent) : base("GOAP") => _agent = agent;

        public override BTNodeStatus Tick(BTContext ctx) => _agent.Tick(ctx);

        public override void OnExit(BTNodeStatus status)
        {
            if (status != BTNodeStatus.Success && _agent != null && _agent.Owner != null) _agent.Abort(null);
        }
    }
}
