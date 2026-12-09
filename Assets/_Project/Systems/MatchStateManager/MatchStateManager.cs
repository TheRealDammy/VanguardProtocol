using System;
using System.Collections;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace VanguardProtocol.Systems
{
    public enum MatchState
    {
        Idle,       // Before the match starts
        Deployment, // Characters spawned, moving to positions; combat locked
        Combat,     // Active match
        Resolution  // Match over, results shown
    }

    /// <summary>
    /// Match lifecycle (GDD 2.2): Deployment -> Combat -> Resolution -> Replay.
    /// Everything else reacts to <see cref="OnStateChanged"/> rather than polling.
    /// Scene-scoped; replay reloads the scene so every system starts clean.
    /// </summary>
    [DefaultExecutionOrder(-90)]
    public class MatchStateManager : MonoBehaviour
    {
        public static MatchStateManager Instance { get; private set; }

        public MatchState CurrentState { get; private set; } = MatchState.Idle;
        public float MatchTime { get; private set; }
        public float CombatTimer { get; private set; }
        public Team? Winner { get; private set; }

        [Header("Config")]
        [SerializeField] private float _deploymentDuration = 3f;
        [SerializeField] private float _maxMatchDuration = 300f; // 5 minute hard cap (GDD 2.1)

        public float DeploymentDuration => _deploymentDuration;
        public float MaxMatchDuration => _maxMatchDuration;
        public float DeploymentRemaining { get; private set; }

        // -- Events --
        public event Action<MatchState, MatchState> OnStateChanged; // (old, new)
        public event Action OnMatchStarted;
        public event Action OnCombatStarted;
        public event Action<Team> OnMatchResolved;

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }
            Instance = this;
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        private void Start()
        {
            if (TeamManager.Instance != null)
                TeamManager.Instance.OnMatchOver += HandleMatchOver;
        }

        private void Update()
        {
            if (CurrentState == MatchState.Deployment)
            {
                DeploymentRemaining = Mathf.Max(0f, DeploymentRemaining - Time.deltaTime);
            }
            else if (CurrentState == MatchState.Combat)
            {
                MatchTime += Time.deltaTime;
                CombatTimer += Time.deltaTime;

                if (CombatTimer >= _maxMatchDuration)
                    ResolveTimeout();
            }
        }

        // -- Public API --

        public void StartMatch()
        {
            if (CurrentState != MatchState.Idle) return;
            StartCoroutine(MatchSequence());
        }

        /// <summary>One-button replay (GDD 2.2): reload the scene so every system starts clean.</summary>
        public void RestartMatch()
        {
            Time.timeScale = 1f;
            SceneManager.LoadScene(SceneManager.GetActiveScene().buildIndex);
        }

        public bool IsInCombat() => CurrentState == MatchState.Combat;
        public bool IsDeploying() => CurrentState == MatchState.Deployment;
        public bool IsResloved() => CurrentState == MatchState.Resolution;
        public bool IsResolved() => CurrentState == MatchState.Resolution;
        public string GetMatchTime() => FormatTime(CombatTimer);

        // -- Private --

        private IEnumerator MatchSequence()
        {
            DeploymentRemaining = _deploymentDuration;
            TransitionTo(MatchState.Deployment);
            OnMatchStarted?.Invoke();

            yield return new WaitForSeconds(_deploymentDuration);

            if (CurrentState != MatchState.Deployment) yield break;
            TransitionTo(MatchState.Combat);
            OnCombatStarted?.Invoke();
        }

        /// <summary>Hard cap reached: the team with more remaining health wins (ties go to Red).</summary>
        private void ResolveTimeout()
        {
            var tm = TeamManager.Instance;
            Team winner = Team.Red;
            if (tm != null && tm.GetTeamHealthFraction(Team.Blue) > tm.GetTeamHealthFraction(Team.Red))
                winner = Team.Blue;

            if (tm != null) tm.ForceEndMatch(winner); // raises OnMatchOver -> HandleMatchOver
            else HandleMatchOver(winner);
        }

        private void HandleMatchOver(Team winningTeam)
        {
            if (CurrentState == MatchState.Resolution) return;
            StopAllCoroutines();
            Winner = winningTeam;
            TransitionTo(MatchState.Resolution);
            OnMatchResolved?.Invoke(winningTeam);
        }

        private void TransitionTo(MatchState newState)
        {
            MatchState oldState = CurrentState;
            CurrentState = newState;
            OnStateChanged?.Invoke(oldState, newState);
        }

        private static string FormatTime(float time)
        {
            int minutes = Mathf.FloorToInt(time / 60f);
            int seconds = Mathf.FloorToInt(time % 60f);
            return $"{minutes:00}:{seconds:00}";
        }
    }
}
