using System.Collections.Generic;
using UnityEngine;
using VanguardProtocol.AbilitySystem;
using VanguardProtocol.AI.BehaviourTrees;
using VanguardProtocol.AI.Director;
using VanguardProtocol.Characters;
using VanguardProtocol.Systems;

namespace VanguardProtocol.AI.Squads
{
    /// <summary>
    /// Team-level tactics (GDD 8.4). Individual AI still decide for themselves through Utility
    /// scoring; the squad only shapes those decisions through shared state:
    ///
    ///   Squad roles      Squad.Anchor / Squad.Flanker / Squad.Pusher tags, re-assigned every second
    ///   Move tokens      bounding overwatch: while engaged only a limited number may relocate at
    ///                    once, the rest keep firing
    ///   Reservations     no two AI claim the same firing position
    ///   Flank slots      at most one flanker per target
    ///   Player pressure  if the player is known but nobody is shooting at them, someone is assigned
    ///   Formation        out of contact: Blue escorts the player, Red advances as a wedge
    ///
    /// One component serves both teams. It creates itself on first use, so scenes need no setup.
    /// </summary>
    [DefaultExecutionOrder(-50)]
    public class SquadCoordinator : MonoBehaviour
    {
        [SerializeField] private float _roleInterval = 1f;

        private static SquadCoordinator _instance;
        private readonly Dictionary<Team, Squad> _squads = new Dictionary<Team, Squad>();
        private float _roleTimer;

        public static SquadCoordinator Instance
        {
            get
            {
                if (_instance == null && Application.isPlaying)
                {
                    _instance = FindAnyObjectByType<SquadCoordinator>();
                    if (_instance == null) _instance = new GameObject("[SquadCoordinator]").AddComponent<SquadCoordinator>();
                }
                return _instance;
            }
        }

        public static Squad For(Team team)
        {
            var coordinator = Instance;
            if (coordinator == null) return null;
            if (!coordinator._squads.TryGetValue(team, out var squad))
                coordinator._squads[team] = squad = new Squad(team);
            return squad;
        }

        private void Awake()
        {
            if (_instance != null && _instance != this) { Destroy(this); return; }
            _instance = this;
            Callouts.Reset();
        }

        private void Start()
        {
            var tm = TeamManager.Instance;
            if (tm != null) tm.OnCharacterEliminated += HandleEliminated;
        }

        private void OnDestroy()
        {
            if (_instance == this) _instance = null;
            var tm = TeamManager.Instance;
            if (tm != null) tm.OnCharacterEliminated -= HandleEliminated;
        }

        private void Update()
        {
            foreach (var squad in _squads.Values) squad.TickTokens();

            _roleTimer -= Time.deltaTime;
            if (_roleTimer > 0f) return;
            _roleTimer = _roleInterval;
            foreach (var squad in _squads.Values) squad.AssignRoles();
        }

        private void HandleEliminated(CharacterBase character, Team team)
        {
            if (_squads.TryGetValue(team, out var squad))
            {
                squad.Remove(character as AICharacterBase);
                // The nearest surviving squad-mate calls it
                AICharacterBase nearest = null;
                float best = float.MaxValue;
                foreach (var m in squad.Members)
                {
                    float d = Vector3.Distance(m.transform.position, character.transform.position);
                    if (d < best) { best = d; nearest = m; }
                }
                if (nearest != null) Callouts.Say(nearest, CalloutType.ManDown);
            }

            if (character.LastDamageSource is AICharacterBase killer && killer.IsAlive)
                Callouts.Say(killer, CalloutType.TargetDown);
        }
    }

    /// <summary>One team's shared tactical state.</summary>
    public class Squad
    {
        public Team Team { get; }
        public IReadOnlyList<AICharacterBase> Members => _members;

        private readonly List<AICharacterBase> _members = new List<AICharacterBase>();
        private readonly Dictionary<AICharacterBase, Vector3> _reservations = new Dictionary<AICharacterBase, Vector3>();
        private readonly Dictionary<AICharacterBase, float> _movers = new Dictionary<AICharacterBase, float>(); // mover -> token expiry
        private readonly Dictionary<AICharacterBase, float> _moverSince = new Dictionary<AICharacterBase, float>();
        private const float MaxContinuousMove = 8f; // a token can't be hogged by an AI that never arrives
        private readonly Dictionary<CharacterBase, AICharacterBase> _flankers = new Dictionary<CharacterBase, AICharacterBase>();
        private readonly List<AICharacterBase> _scratch = new List<AICharacterBase>();

        public Squad(Team team) => Team = team;

        public void Add(AICharacterBase ai)
        {
            if (ai != null && !_members.Contains(ai)) _members.Add(ai);
        }

        public void Remove(AICharacterBase ai)
        {
            if (ai == null) return;
            _members.Remove(ai);
            _reservations.Remove(ai);
            EndMove(ai);
            ReleaseFlank(ai);
            ClearRoleTags(ai);
        }

        // ------------------------------------------------------------------ Engagement state

        /// <summary>Squad-mates that can currently see an enemy.</summary>
        public int EngagedCount
        {
            get
            {
                int n = 0;
                foreach (var m in _members) if (m != null && m.IsAlive && m.Perception.HasAnyVisible()) n++;
                return n;
            }
        }

        /// <summary>Bounding overwatch: while two or more are in a firefight, only one moves at a time.</summary>
        public int MaxMovers
        {
            get
            {
                int alive = AliveCount;
                if (EngagedCount >= 2) return Mathf.Max(1, alive - 2); // 3 alive -> 1 mover, 2 others firing
                return alive;
            }
        }

        public int AliveCount
        {
            get
            {
                int n = 0;
                foreach (var m in _members) if (m != null && m.IsAlive) n++;
                return n;
            }
        }

        // ------------------------------------------------------------------ Move tokens

        /// <summary>
        /// Ask to relocate. Urgent moves (taking heavy fire, pushing a weak target) always succeed.
        /// The token expires on its own so a stuck AI can never block the squad.
        /// </summary>
        public bool RequestMove(AICharacterBase ai, float maxSeconds = 4f, bool urgent = false)
        {
            if (ai == null) return false;
            if (_movers.ContainsKey(ai))
            {
                bool hogging = !urgent && _moverSince.TryGetValue(ai, out float since) && Time.time - since > MaxContinuousMove
                               && _movers.Count >= MaxMovers;
                if (!hogging) { _movers[ai] = Time.time + maxSeconds; return true; }
                EndMove(ai); // let a squad-mate go; this one can queue again
                return false;
            }
            if (!urgent && _movers.Count >= MaxMovers) return false;

            _movers[ai] = Time.time + maxSeconds;
            _moverSince[ai] = Time.time;
            if (EngagedCount >= 2 && !urgent)
            {
                Callouts.Say(ai, CalloutType.Moving);
                // Ask the others to keep the mover's target pinned
                var target = ai.CurrentTarget;
                var tm = TeamManager.Instance;
                if (target != null && tm != null)
                    tm.SendGameplayEventToTeam(Team, GameplayTags.Event_CoverMe,
                        new GameplayEventData { instigator = ai, target = target, location = target.transform.position }, exclude: ai);
            }
            return true;
        }

        public bool IsMoving(AICharacterBase ai) => ai != null && _movers.ContainsKey(ai);
        public void EndMove(AICharacterBase ai)
        {
            if (ai == null) return;
            _movers.Remove(ai);
            _moverSince.Remove(ai);
        }
        public int MoverCount => _movers.Count;

        internal void TickTokens()
        {
            if (_movers.Count == 0) return;
            _scratch.Clear();
            foreach (var kv in _movers)
                if (kv.Key == null || !kv.Key.IsAlive || Time.time > kv.Value) _scratch.Add(kv.Key);
            foreach (var ai in _scratch) EndMove(ai);
        }

        // ------------------------------------------------------------------ Reservations

        public void Reserve(AICharacterBase ai, Vector3 point) { if (ai != null) _reservations[ai] = point; }
        public void Release(AICharacterBase ai) { if (ai != null) _reservations.Remove(ai); }

        public bool IsReserved(Vector3 point, float radius, AICharacterBase exclude)
        {
            float r2 = radius * radius;
            foreach (var kv in _reservations)
                if (kv.Key != exclude && kv.Key != null && kv.Key.IsAlive && (kv.Value - point).sqrMagnitude < r2) return true;
            return false;
        }

        /// <summary>Positions of squad-mates engaging the same target (crossfire scoring).</summary>
        public void GetMatePositionsOn(CharacterBase target, AICharacterBase exclude, List<Vector3> result)
        {
            result.Clear();
            foreach (var m in _members)
            {
                if (m == null || m == exclude || !m.IsAlive || m.CurrentTarget != target) continue;
                result.Add(_reservations.TryGetValue(m, out var p) ? p : m.transform.position);
            }
        }

        // ------------------------------------------------------------------ Tactic memory (in-match learning)

        private readonly Dictionary<string, float> _tacticPenalty = new Dictionary<string, float>();
        private readonly Dictionary<string, float> _tacticPenaltyTime = new Dictionary<string, float>();
        private const float TacticMemorySeconds = 60f;

        /// <summary>
        /// The player punished this tactic (someone died or bailed out under fire while doing it).
        /// The whole squad finds it more expensive for a while, so the next attempt looks different.
        /// </summary>
        public void PunishTactic(string tactic, float amount)
        {
            if (string.IsNullOrEmpty(tactic)) return;
            _tacticPenalty[tactic] = TacticPenalty(tactic) - 1f + amount;
            _tacticPenaltyTime[tactic] = Time.time;
        }

        /// <summary>Cost multiplier >= 1 for a tactic, decaying linearly back to 1 over a minute.</summary>
        public float TacticPenalty(string tactic)
        {
            if (string.IsNullOrEmpty(tactic) || !_tacticPenalty.TryGetValue(tactic, out float penalty)) return 1f;
            float age = Time.time - _tacticPenaltyTime[tactic];
            return 1f + penalty * Mathf.Clamp01(1f - age / TacticMemorySeconds);
        }

        // ------------------------------------------------------------------ Flank slots

        public bool TryClaimFlank(AICharacterBase ai, CharacterBase target)
        {
            if (ai == null || target == null) return false;
            if (_flankers.TryGetValue(target, out var current) && current != null && current != ai && current.IsAlive) return false;
            _flankers[target] = ai;
            Callouts.Say(ai, CalloutType.Flanking);
            return true;
        }

        public void ReleaseFlank(AICharacterBase ai)
        {
            CharacterBase key = null;
            foreach (var kv in _flankers) if (kv.Value == ai) { key = kv.Key; break; }
            if (key != null) _flankers.Remove(key);
        }

        public bool HasFlanker(CharacterBase target, AICharacterBase exclude)
            => target != null && _flankers.TryGetValue(target, out var f) && f != null && f != exclude && f.IsAlive;

        // ------------------------------------------------------------------ Roles

        /// <summary>The enemy most of the squad is fighting (ties: the player).</summary>
        public CharacterBase PrimaryTarget()
        {
            CharacterBase best = null;
            int bestCount = 0;
            foreach (var m in _members)
            {
                var t = m != null ? m.CurrentTarget : null;
                if (t == null || !t.IsAlive) continue;
                int count = 0;
                foreach (var o in _members) if (o != null && o.CurrentTarget == t) count++;
                if (count > bestCount || (count == bestCount && t is PlayerCharacter)) { bestCount = count; best = t; }
            }
            return best;
        }

        internal void AssignRoles()
        {
            foreach (var m in _members) if (m != null) ClearRoleTags(m);

            var target = PrimaryTarget();
            if (target == null) return;

            // Anchor: best long-range role with eyes on the target
            AICharacterBase anchor = Best(m => AnchorAptitude(m) + (m.Perception.IsVisible(target) ? 20f : 0f), null, null);
            if (anchor != null) anchor.Tags.AddTag(GameplayTags.Squad_Anchor);

            // Flanker: only worth it with someone else pinning the target
            if (EngagedCount >= 1 && AliveCount >= 2)
            {
                AICharacterBase flanker = Best(m => FlankAptitude(m) + m.GetHealthPercentage() * 20f, anchor, null);
                if (flanker != null) flanker.Tags.AddTag(GameplayTags.Squad_Flanker);
            }

            // Pusher: the target is weak or vulnerable right now
            if (IsVulnerable(target))
            {
                AICharacterBase pusher = Best(m => -Vector3.Distance(m.transform.position, target.transform.position)
                                                   + (m.RoleTag == GameplayTags.Role_Sniper ? -100f : 0f), anchor, null);
                if (pusher != null)
                {
                    pusher.Tags.AddTag(GameplayTags.Squad_Pusher);
                    Callouts.Say(pusher, CalloutType.Pushing);
                }
            }

            EnsurePlayerPressure();
        }

        public static bool IsVulnerable(CharacterBase target)
        {
            if (target == null || !target.IsAlive) return false;
            return target.GetHealthPercentage() < 0.35f
                   || target.Tags.HasTag(GameplayTags.State_Reloading)
                   || target.Tags.HasTag(GameplayTags.Status_Blinded)
                   || target.Tags.HasTag(GameplayTags.Status_Staggered)
                   || target.Tags.HasTag(GameplayTags.Status_Suppressed);
        }

        /// <summary>
        /// Enemy squads never ignore the player: if the player is known to the squad and nobody is
        /// on them, the member with the best shot is ordered onto the player for a few seconds.
        /// </summary>
        private void EnsurePlayerPressure()
        {
            if (Team != Team.Red) return;
            var tm = TeamManager.Instance;
            var player = tm != null ? tm.GetPlayer(Team.Blue) : null;
            if (player == null || !player.IsAlive) return;

            bool anyOnPlayer = false, anyKnows = false;
            foreach (var m in _members)
            {
                if (m == null || !m.IsAlive) continue;
                if (m.CurrentTarget == player) anyOnPlayer = true;
                if (m.Perception.Knows(player)) anyKnows = true;
            }
            if (anyOnPlayer || !anyKnows) return;

            var chosen = Best(m => m.Perception.Knows(player)
                ? (m.Perception.IsVisible(player) ? 50f : 0f) - Vector3.Distance(m.transform.position, player.transform.position)
                : float.MinValue, null, null);
            var bt = chosen != null ? chosen.GetComponent<BehaviourTree>() : null;
            if (bt == null || bt.Context == null) return;
            bt.Context.SetData(BTContext.KEY_FOCUS_TARGET, (CharacterBase)player);
            bt.Context.SetTimer(BTContext.TIMER_FOCUS, 4f);
        }

        private AICharacterBase Best(System.Func<AICharacterBase, float> score, AICharacterBase excludeA, AICharacterBase excludeB)
        {
            AICharacterBase best = null;
            float bestScore = float.MinValue;
            foreach (var m in _members)
            {
                if (m == null || !m.IsAlive || m == excludeA || m == excludeB) continue;
                if (m.StateMachine != null && m.StateMachine.IsInState(AIStateType.Retreating)) continue;
                float s = score(m);
                if (s > bestScore) { bestScore = s; best = m; }
            }
            return best;
        }

        private static float AnchorAptitude(AICharacterBase m)
        {
            var r = m.RoleTag;
            if (r == GameplayTags.Role_Sniper) return 60f;
            if (r == GameplayTags.Role_Breacher) return 45f;
            if (r == GameplayTags.Role_Support) return 35f;
            if (r == GameplayTags.Role_Medic) return 25f;
            return 0f;
        }

        private static float FlankAptitude(AICharacterBase m)
        {
            var r = m.RoleTag;
            if (r == GameplayTags.Role_Saboteur) return 60f;
            if (r == GameplayTags.Role_Assault) return 50f;
            if (r == GameplayTags.Role_Breacher) return 20f;
            if (r == GameplayTags.Role_Sniper) return -100f;
            return 0f;
        }

        private static void ClearRoleTags(AICharacterBase m)
        {
            if (m == null) return;
            m.Tags.RemoveTag(GameplayTags.Squad_Anchor);
            m.Tags.RemoveTag(GameplayTags.Squad_Flanker);
            m.Tags.RemoveTag(GameplayTags.Squad_Pusher);
        }

        // ------------------------------------------------------------------ Formation (out of contact)

        /// <summary>
        /// Where this AI should be while nobody is in contact. Blue escorts the player in a loose
        /// wedge; Red advances behind a point man. Returns false if the AI is the point man itself.
        /// </summary>
        public bool TryGetFormationPoint(AICharacterBase ai, out Vector3 point, out CharacterBase leader)
        {
            point = default;
            leader = null;
            var tm = TeamManager.Instance;
            if (tm == null) return false;

            leader = Team == Team.Blue ? tm.GetPlayer(Team.Blue) : null;
            if (leader == null || !leader.IsAlive)
            {
                foreach (var m in _members) if (m != null && m.IsAlive) { leader = m; break; }
            }
            if (leader == null || leader == ai) return false;

            int slot = 0;
            foreach (var m in _members)
            {
                if (m == null || !m.IsAlive || m == leader) continue;
                if (m == ai) break;
                slot++;
            }

            // Wedge: alternate left / right, each further back
            float side = slot % 2 == 0 ? -1f : 1f;
            float row = 1 + slot / 2;
            Vector3 forward = Vector3.ProjectOnPlane(leader.transform.forward, Vector3.up).normalized;
            if (forward == Vector3.zero) forward = Vector3.forward;
            Vector3 right = Vector3.Cross(Vector3.up, forward);
            point = leader.transform.position + right * side * 3.5f * row - forward * 3f * row;
            return true;
        }
    }
}
