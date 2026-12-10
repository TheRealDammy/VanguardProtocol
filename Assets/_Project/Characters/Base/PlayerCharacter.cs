using System.Collections;
using UnityEngine;
using VanguardProtocol.AbilitySystem;
using VanguardProtocol.AbilitySystem.Abilities;
using VanguardProtocol.Systems;

namespace VanguardProtocol.Characters
{
    [RequireComponent(typeof(AbilitySystemComponent))]
    [RequireComponent(typeof(PlayerInputHandler))]
    [RequireComponent(typeof(CameraController))]
    [RequireComponent(typeof(CharacterController))]
    public class PlayerCharacter : CharacterBase
    {
        [Header("Settings")]
        [SerializeField] private float _sprintMultiplier = 1.6f;
        [SerializeField] private float _adsMoveMultiplier = 0.6f;
        [SerializeField] private float _rollCooldown = 0.6f;
        [SerializeField] private float _rollDistance = 4f;
        [SerializeField] private float _rollDuration = 0.3f;
        [SerializeField] private float _gravity = -19.62f;

        [Header("Camera")]
        [SerializeField] private Transform _cameraPivot;

        private PlayerInputHandler _inputHandler;
        private CharacterController _characterController;

        private Vector3 _velocity;
        private float _rollCooldownTimer;
        private bool _isRolling;

        public bool IsRolling => _isRolling;

        protected override void Awake()
        {
            base.Awake();
            _inputHandler = GetComponent<PlayerInputHandler>();
            _characterController = GetComponent<CharacterController>();
        }

        protected override void Update()
        {
            base.Update(); // suppression decay
            if (!IsAlive) return;

            HandleGravity();
            HandleMovement();
            HandleRolling();
            HandleAbilityInput();
        }

        /// <summary>Combat actions are locked during Deployment and after Resolution.</summary>
        public static bool CombatAllowed =>
            !MenuOpen && (MatchStateManager.Instance == null || MatchStateManager.Instance.CurrentState == MatchState.Combat
                                               || MatchStateManager.Instance.CurrentState == MatchState.Idle);

        /// <summary>Set by match screens so clicking a button never fires the weapon.</summary>
        public static bool MenuOpen { get; set; }

        // -- Movement --

        private void HandleGravity()
        {
            if (_characterController.isGrounded && _velocity.y < 0f)
                _velocity.y = -2f; // small push keeps isGrounded stable

            _velocity.y += _gravity * Time.deltaTime;
        }

        private void HandleMovement()
        {
            Vector3 motion = Vector3.up * _velocity.y * Time.deltaTime;

            if (!_isRolling && !Tags.HasTag(GameplayTags.Status_Staggered))
            {
                float speed = Attributes.moveSpeed.CurrentValue;
                if (_inputHandler.ADSHeld) speed *= _adsMoveMultiplier;
                else if (_inputHandler.SprintHeld && _inputHandler.MoveInput.y > 0.1f) speed *= _sprintMultiplier;

                Vector3 move = transform.forward * _inputHandler.MoveInput.y + transform.right * _inputHandler.MoveInput.x;
                motion += Vector3.ClampMagnitude(move, 1f) * speed * Time.deltaTime;
            }

            _characterController.Move(motion);
        }

        // -- Rolling --

        private void HandleRolling()
        {
            if (_rollCooldownTimer > 0f) _rollCooldownTimer -= Time.deltaTime;
            if (!_inputHandler.RollPressed || _isRolling || Tags.HasTag(GameplayTags.Status_Staggered)) return;

            // GDD: Sable's Ghost Step is "activated on roll"
            if (Tags.HasTag(GameplayTags.Role_Saboteur) && AbilitySystem.TryActivateAbility(GameplayTags.Ability_Sable_GhostStep))
                return;

            if (_rollCooldownTimer <= 0f)
                StartCoroutine(RollCoroutine());
        }

        private IEnumerator RollCoroutine()
        {
            _isRolling = true;
            _rollCooldownTimer = _rollCooldown;
            Tags.AddTag(GameplayTags.State_Rolling);

            Vector3 rollDirection = transform.forward;
            if (_inputHandler.MoveInput != Vector2.zero)
                rollDirection = (transform.forward * _inputHandler.MoveInput.y + transform.right * _inputHandler.MoveInput.x).normalized;

            float elapsed = 0f;
            float speed = _rollDistance / _rollDuration;

            while (elapsed < _rollDuration && IsAlive)
            {
                _characterController.Move(rollDirection * speed * Time.deltaTime);
                elapsed += Time.deltaTime;
                yield return null;
            }

            Tags.RemoveTag(GameplayTags.State_Rolling);
            _isRolling = false;
        }

        // -- Abilities (slot 0 = Q, slot 1 = E; the role kit decides what is in each slot) --

        private void HandleAbilityInput()
        {
            if (AbilitySystem == null || !CombatAllowed) return;

            if (_inputHandler.Ability1Pressed) AbilitySystem.TryActivateSlot(0);
            if (_inputHandler.Ability2Pressed) AbilitySystem.TryActivateSlot(1);
        }

        protected override void OnDeathVisuals()
        {
            if (_characterController != null) _characterController.enabled = false;
            base.OnDeathVisuals();
        }
    }
}
