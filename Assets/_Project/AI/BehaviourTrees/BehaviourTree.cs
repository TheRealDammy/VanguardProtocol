using UnityEngine;
using VanguardProtocol.Characters;
using VanguardProtocol.Systems;

namespace VanguardProtocol.AI.BehaviourTrees
{
    /// <summary>Ticks a BT root on a fixed interval. Stops on death and once the match resolves.</summary>
    public class BehaviourTree : MonoBehaviour
    {
        [Header("Config")]
        [SerializeField] private float _tickRate = 0.1f; // 10 ticks per second

        private BTNode _rootNode;
        private BTContext _context;
        private float _tickTimer;
        private bool _isRunning;

        public BTContext Context => _context;
        public bool IsRunning => _isRunning;

        public void Initialize(AICharacterBase owner, BTNode rootNode)
        {
            _rootNode = rootNode;
            _context = new BTContext(owner);
            _rootNode.OnEnter();
            _isRunning = true;
            _tickTimer = Random.Range(0f, _tickRate); // stagger ticks across AI

            owner.OnDeath += _ => Stop();
        }

        public void Stop()
        {
            if (!_isRunning) return;
            _isRunning = false;
            _rootNode?.OnExit(BTNodeStatus.Failure);
        }

        private void Update()
        {
            if (!_isRunning || _rootNode == null) return;

            if (MatchStateManager.Instance != null && MatchStateManager.Instance.IsResolved())
            {
                _context.Owner.StopMoving();
                Stop();
                return;
            }

            _tickTimer -= Time.deltaTime;
            if (_tickTimer > 0f) return;

            _tickTimer = _tickRate;
            _rootNode.Tick(_context);
        }
    }
}
