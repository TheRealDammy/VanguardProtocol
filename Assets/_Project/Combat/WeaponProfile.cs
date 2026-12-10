using System;
using UnityEngine;

namespace VanguardProtocol.Combat
{
    /// <summary>
    /// Hitscan weapon tuning. Damage per bullet = owner's AttackDamage attribute x damageMultiplier,
    /// so attribute buffs (Rage Mode, Stim) scale every weapon without special cases.
    /// </summary>
    [Serializable]
    public class WeaponProfile
    {
        public string weaponName = "Rifle";
        [Tooltip("Multiplier on the owner's AttackDamage attribute per pellet.")]
        public float damageMultiplier = 1f;
        [Tooltip("Seconds between shots.")]
        public float fireInterval = 0.15f;
        public float range = 60f;
        [Tooltip("Cone half-angle in degrees for player hip fire.")]
        public float spreadDegrees = 1.5f;
        [Tooltip("Spread multiplier while aiming down sights.")]
        public float adsSpreadMultiplier = 0.35f;
        public int pellets = 1;
        [Tooltip("Damage multiplier at max range (linear falloff from 40% of range).")]
        public float rangeFalloff = 0.6f;

        [Header("Magazine")]
        public int magazineSize = 30;
        public float reloadTime = 2f;

        [Header("AI")]
        [Tooltip("Hit chance at point-blank range.")]
        public float aiAccuracyNear = 0.85f;
        [Tooltip("Hit chance at max range.")]
        public float aiAccuracyFar = 0.35f;
        [Tooltip("Preferred engagement distance for AI positioning.")]
        public float preferredRange = 15f;
        [Tooltip("AI fires in bursts of this many shots (min..max).")]
        public Vector2Int aiBurst = new Vector2Int(4, 7);
        [Tooltip("Pause between AI bursts in seconds (min..max).")]
        public Vector2 aiBurstPause = new Vector2(0.35f, 0.7f);
        [Tooltip("Seconds of continuous sight before AI aim is fully settled on a target.")]
        public float aiAimSettleTime = 1.2f;

        [Tooltip("Gunfire is audible to enemy AI within this radius.")]
        public float hearingRadius = 30f;

        public Color tracerColor = new Color(1f, 0.85f, 0.4f, 1f);

        public WeaponProfile Clone() => (WeaponProfile)MemberwiseClone();

        // -- Presets (GDD 3.1 roster weapons) --

        public static WeaponProfile SMGShotgun() => new WeaponProfile
        {
            weaponName = "SMG", damageMultiplier = 0.6f, fireInterval = 0.09f, range = 35f, spreadDegrees = 2.5f,
            rangeFalloff = 0.4f, aiAccuracyNear = 0.8f, aiAccuracyFar = 0.25f, preferredRange = 9f,
            magazineSize = 32, reloadTime = 1.8f, aiBurst = new Vector2Int(6, 10), aiBurstPause = new Vector2(0.3f, 0.55f), aiAimSettleTime = 0.8f
        };

        public static WeaponProfile AssaultRifle() => new WeaponProfile
        {
            weaponName = "Assault Rifle", damageMultiplier = 0.8f, fireInterval = 0.13f, range = 60f, spreadDegrees = 1.4f,
            rangeFalloff = 0.7f, aiAccuracyNear = 0.75f, aiAccuracyFar = 0.35f, preferredRange = 18f,
            magazineSize = 30, reloadTime = 2f, aiBurst = new Vector2Int(4, 7)
        };

        public static WeaponProfile SniperRifle() => new WeaponProfile
        {
            weaponName = "Sniper Rifle", damageMultiplier = 3.5f, fireInterval = 1.2f, range = 120f, spreadDegrees = 3f,
            adsSpreadMultiplier = 0.02f, rangeFalloff = 1f, aiAccuracyNear = 0.7f, aiAccuracyFar = 0.6f, preferredRange = 35f, magazineSize = 5, reloadTime = 2.6f, aiBurst = new Vector2Int(1, 1), aiBurstPause = new Vector2(1.4f, 2.2f), aiAimSettleTime = 1.8f,
            tracerColor = new Color(0.6f, 0.9f, 1f, 1f)
        };

        public static WeaponProfile LightMachineGun() => new WeaponProfile
        {
            weaponName = "LMG", damageMultiplier = 0.55f, fireInterval = 0.08f, range = 55f, spreadDegrees = 2.8f,
            rangeFalloff = 0.7f, aiAccuracyNear = 0.7f, aiAccuracyFar = 0.25f, preferredRange = 16f,
            magazineSize = 80, reloadTime = 3.2f, aiBurst = new Vector2Int(8, 14), aiBurstPause = new Vector2(0.4f, 0.8f)
        };

        public static WeaponProfile PistolRifle() => new WeaponProfile
        {
            weaponName = "Carbine", damageMultiplier = 0.7f, fireInterval = 0.18f, range = 45f, spreadDegrees = 1.6f,
            rangeFalloff = 0.65f, aiAccuracyNear = 0.75f, aiAccuracyFar = 0.3f, preferredRange = 14f,
            magazineSize = 20, reloadTime = 1.6f, aiBurst = new Vector2Int(3, 5)
        };

        public static WeaponProfile SilencedRifle() => new WeaponProfile
        {
            weaponName = "Silenced Rifle", damageMultiplier = 0.9f, fireInterval = 0.2f, range = 50f, spreadDegrees = 1.2f,
            rangeFalloff = 0.7f, aiAccuracyNear = 0.85f, aiAccuracyFar = 0.35f, preferredRange = 10f,
            magazineSize = 24, reloadTime = 1.8f, aiBurst = new Vector2Int(3, 6), aiAimSettleTime = 0.9f,
            hearingRadius = 8f, tracerColor = new Color(0.7f, 0.5f, 1f, 1f)
        };
    }
}
