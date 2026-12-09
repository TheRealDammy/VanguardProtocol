using UnityEngine;

namespace VanguardProtocol.Characters
{
    /// <summary>
    /// Mouse look for the player. Yaw rotates the character root; pitch rotates only the camera
    /// pivot (the Cinemachine tracking target). Keeping pitch off the root means
    /// transform.forward stays horizontal, so movement never drives the character into the floor.
    /// </summary>
    public class CameraController : MonoBehaviour
    {
        [Header("References")]
        [Tooltip("Child transform Cinemachine follows. Receives pitch only.")]
        [SerializeField] private Transform _pivot;

        [Header("Sensitivity")]
        [SerializeField] private float _xSensitivity = 0.15f;
        [SerializeField] private float _ySensitivity = 0.15f;
        [SerializeField] private float _adsSensitivityMultiplier = 0.6f;

        [Header("Clamping")]
        [SerializeField] private float _minY = -20f;
        [SerializeField] private float _maxY = 40f;

        private PlayerInputHandler _inputHandler;
        private CharacterBase _character;
        private float _yaw;
        private float _pitch;
        private bool _cursorFree;

        public bool CursorFree => _cursorFree;

        private void Awake()
        {
            _inputHandler = GetComponentInParent<PlayerInputHandler>();
            _character = GetComponentInParent<CharacterBase>();
        }

        private void Start()
        {
            _yaw = transform.eulerAngles.y;
            SetCursorFree(_cursorFree); // a menu may already have freed the cursor this frame
        }

        private void LateUpdate()
        {
            if (_inputHandler == null || _cursorFree) return;
            if (_character != null && !_character.IsAlive) return;

            float sensitivity = _inputHandler.ADSHeld ? _adsSensitivityMultiplier : 1f;
            _yaw += _inputHandler.LookInput.x * _xSensitivity * sensitivity;
            _pitch -= _inputHandler.LookInput.y * _ySensitivity * sensitivity;
            _pitch = Mathf.Clamp(_pitch, _minY, _maxY);

            transform.rotation = Quaternion.Euler(0f, _yaw, 0f);

            if (_pivot != null)
                _pivot.localRotation = Quaternion.Euler(_pitch, 0f, 0f);
        }

        /// <summary>Unlock the cursor for menus (results screen) and stop reading look input.</summary>
        public void SetCursorFree(bool free)
        {
            _cursorFree = free;
            Cursor.lockState = free ? CursorLockMode.None : CursorLockMode.Locked;
            Cursor.visible = free;
        }

        private void OnApplicationFocus(bool hasFocus)
        {
            if (!hasFocus)
            {
                Cursor.lockState = CursorLockMode.None;
                Cursor.visible = true;
            }
            else
            {
                SetCursorFree(_cursorFree);
            }
        }
    }
}
