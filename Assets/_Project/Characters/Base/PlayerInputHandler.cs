using UnityEngine;
using UnityEngine.InputSystem;
using VanguardProtocol.Input;

namespace VanguardProtocol.Characters
{
    public class PlayerInputHandler : MonoBehaviour
    {
        // -- Raw Input Values --
        public Vector2 MoveInput { get; private set; }
        public Vector2 LookInput { get; private set; }
        public bool SprintHeld { get; private set; }
        public bool ADSHeld { get; private set; }
        public bool FireHeld { get; private set; }
        public bool Ability1Held { get; private set; }
        public bool Ability2Held { get; private set; }

        // -- Consumable Input Events --
        public bool RollPressed { get; private set; }
        public bool FirePressed { get; private set; }
        public bool Ability1Pressed { get; private set; }
        public bool Ability2Pressed { get; private set; }
        public bool InteractPressed { get; private set; }
        public bool PingPressed { get; private set; }
        public bool ReloadPressed { get; private set; }


        private VG_InputActions _inputActions;
        // Reload is defined in code so the generated input asset doesn't need regenerating
        private InputAction _reloadAction;

        private void Awake()
        {
            _inputActions = new VG_InputActions();
            _reloadAction = new InputAction("Reload", InputActionType.Button, "<Keyboard>/r");
            _reloadAction.AddBinding("<Gamepad>/buttonWest");
        }

        private void OnEnable()
        {
            _inputActions.Enable();
            _reloadAction.Enable();
        }

        private void OnDisable()
        {
            _inputActions.Disable();
            _reloadAction.Disable();
        }

        private void OnDestroy()
        {
            _reloadAction?.Dispose();
        }

        private void Update()
        {
            var player = _inputActions.Player;

            // -- Update Raw Input Values --
            MoveInput = player.Move.ReadValue<Vector2>();
            LookInput = player.Look.ReadValue<Vector2>();
            SprintHeld = player.Sprint.IsPressed();
            ADSHeld = player.ADS.IsPressed();
            FireHeld = player.Fire.IsPressed();
            Ability1Held = player.Ability1.IsPressed();
            Ability2Held = player.Ability2.IsPressed();

            // -- Update Consumable Input Events --
            RollPressed = player.Roll.WasPressedThisFrame();
            FirePressed = player.Fire.WasPressedThisFrame();
            Ability1Pressed = player.Ability1.WasPressedThisFrame();
            Ability2Pressed = player.Ability2.WasPressedThisFrame();
            InteractPressed = player.Interact.WasPressedThisFrame();
            PingPressed = player.Ping.WasPressedThisFrame();
            ReloadPressed = _reloadAction.WasPressedThisFrame();
        }

        public bool IsAbilitySlotHeld(int slot) => slot == 0 ? Ability1Held : slot == 1 && Ability2Held;
        public bool WasAbilitySlotPressed(int slot) => slot == 0 ? Ability1Pressed : slot == 1 && Ability2Pressed;
    }
}
