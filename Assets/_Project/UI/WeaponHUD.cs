using UnityEngine;
using UnityEngine.UIElements;
using VanguardProtocol.Characters;
using VanguardProtocol.Combat;

namespace VanguardProtocol.UI
{
    /// <summary>Weapon panel (bottom right): name, magazine count with low/empty states, reload progress and prompt.</summary>
    [RequireComponent(typeof(UIDocument))]
    public class WeaponHUD : MonoBehaviour
    {
        [SerializeField] private WeaponComponent _weapon;
        [SerializeField] private float _lowAmmoFraction = 0.25f;

        private Label _name, _ammo, _mag, _hint;
        private VisualElement _reloadRoot;
        private BarView _reload;

        private void Start()
        {
            var hud = Hud.Root(GetComponent<UIDocument>(), this);
            if (hud == null) return;
            _name = hud.Q<Label>("weapon-name");
            _ammo = hud.Q<Label>("weapon-ammo");
            _mag = hud.Q<Label>("weapon-mag");
            _hint = hud.Q<Label>("weapon-hint");
            _reloadRoot = hud.Q<VisualElement>("weapon-reload");
            _reload = new BarView(_reloadRoot);

            if (_weapon == null)
            {
                var player = FindAnyObjectByType<PlayerCharacter>();
                if (player != null) _weapon = player.GetComponent<WeaponComponent>();
            }
            if (_weapon == null) return;

            if (_name != null) _name.text = _weapon.Profile.weaponName.ToUpperInvariant();
            _weapon.OnAmmoChanged += HandleAmmo;
            HandleAmmo(_weapon.Ammo, _weapon.MagazineSize);
        }

        private void OnDestroy()
        {
            if (_weapon != null) _weapon.OnAmmoChanged -= HandleAmmo;
        }

        private void HandleAmmo(int ammo, int magazine)
        {
            if (_ammo == null) return;
            if (_name != null) _name.text = _weapon.Profile.weaponName.ToUpperInvariant(); // the role kit may swap the profile after Start
            _ammo.text = ammo.ToString();
            if (_mag != null) _mag.text = $"/ {magazine}";
            float fraction = magazine > 0 ? (float)ammo / magazine : 1f;
            _ammo.EnableInClassList("vp-weapon__ammo--empty", ammo == 0);
            _ammo.EnableInClassList("vp-weapon__ammo--low", ammo > 0 && fraction <= _lowAmmoFraction);
        }

        private void Update()
        {
            if (_weapon == null) return;
            bool reloading = _weapon.IsReloading;
            Hud.Show(_reloadRoot, reloading);
            if (reloading) _reload.SetInstant(_weapon.ReloadProgress);
            Hud.Show(_hint, !reloading && _weapon.AmmoFraction <= _lowAmmoFraction);
        }
    }
}
