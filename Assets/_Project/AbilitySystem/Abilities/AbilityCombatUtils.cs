using System.Collections.Generic;
using UnityEngine;
using VanguardProtocol.Characters;

namespace VanguardProtocol.AbilitySystem.Abilities
{
    /// <summary>
    /// Shared targeting helpers for abilities. Player abilities aim with the camera; AI abilities
    /// aim at the BT's current target or ally-in-need. Both go through the same functions.
    /// </summary>
    public static class AbilityCombatUtils
    {
        private static readonly Collider[] OverlapBuffer = new Collider[64];

        public static bool IsEnemy(CharacterBase a, CharacterBase b)
        {
            if (a == null || b == null || a == b) return false;
            bool aBlue = a.Tags.HasTag(GameplayTags.Team_Blue);
            bool aRed = a.Tags.HasTag(GameplayTags.Team_Red);
            bool bBlue = b.Tags.HasTag(GameplayTags.Team_Blue);
            bool bRed = b.Tags.HasTag(GameplayTags.Team_Red);
            return (aBlue && bRed) || (aRed && bBlue);
        }

        public static bool IsAlly(CharacterBase a, CharacterBase b)
        {
            if (a == null || b == null) return false;
            return a.TeamTag.IsValid() && a.TeamTag == b.TeamTag;
        }

        /// <summary>Alive enemies of <paramref name="owner"/> whose colliders overlap the sphere.</summary>
        public static List<CharacterBase> FindEnemiesInRadius(CharacterBase owner, Vector3 origin, float radius)
        {
            return FindCharactersInRadius(origin, radius, c => IsEnemy(owner, c));
        }

        /// <summary>Alive allies (including owner) inside the sphere.</summary>
        public static List<CharacterBase> FindAlliesInRadius(CharacterBase owner, Vector3 origin, float radius)
        {
            return FindCharactersInRadius(origin, radius, c => IsAlly(owner, c));
        }

        public static List<CharacterBase> FindCharactersInRadius(Vector3 origin, float radius, System.Func<CharacterBase, bool> filter)
        {
            var result = new List<CharacterBase>();
            int count = Physics.OverlapSphereNonAlloc(origin, radius, OverlapBuffer, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < count; i++)
            {
                var c = OverlapBuffer[i].GetComponentInParent<CharacterBase>();
                if (c == null || !c.IsAlive || result.Contains(c)) continue;
                if (filter == null || filter(c)) result.Add(c);
            }
            return result;
        }

        public static void ApplyEffectToEnemiesInRadius(CharacterBase owner, Vector3 origin, float radius, GameplayEffect[] effects, string logTag)
        {
            foreach (var target in FindEnemiesInRadius(owner, origin, radius))
            {
                var asc = target.AbilitySystem;
                if (asc == null) continue;
                foreach (var effect in effects)
                    asc.ApplyEffect(effect, owner);
            }
        }

        /// <summary>Clear line between two characters' chests (ignores characters' own colliders).</summary>
        public static bool HasLineOfSight(Vector3 from, CharacterBase to)
        {
            if (to == null) return false;
            Vector3 target = to.AimPoint;
            Vector3 dir = target - from;
            if (Physics.Raycast(from, dir.normalized, out RaycastHit hit, dir.magnitude, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                return hit.collider.GetComponentInParent<CharacterBase>() == to;
            return true;
        }

        /// <summary>
        /// Where the owner is aiming. Player: camera centre ray. AI: current target, else straight ahead.
        /// </summary>
        public static Vector3 GetAimPoint(CharacterBase owner, float range)
        {
            if (owner is PlayerCharacter && Camera.main != null)
            {
                var cam = Camera.main;
                var ray = cam.ScreenPointToRay(new Vector3(Screen.width * 0.5f, Screen.height * 0.5f));
                if (Physics.Raycast(ray, out var hit, range + 10f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                {
                    // Clamp to range measured from the character, not the camera
                    Vector3 fromOwner = hit.point - owner.transform.position;
                    return fromOwner.magnitude <= range ? hit.point : owner.transform.position + fromOwner.normalized * range;
                }
                return owner.transform.position + Vector3.ProjectOnPlane(ray.direction, Vector3.up).normalized * range;
            }

            if (owner is AICharacterBase ai && ai.CurrentTarget != null)
                return ai.CurrentTarget.transform.position;

            return owner.transform.position + owner.transform.forward * range;
        }

        /// <summary>Aim direction from the owner's chest towards <see cref="GetAimPoint"/>.</summary>
        public static Vector3 GetAimDirection(CharacterBase owner, float range)
        {
            if (owner is AICharacterBase ai && ai.CurrentTarget != null)
                return (ai.CurrentTarget.AimPoint - owner.AimPoint).normalized;

            if (owner is PlayerCharacter && Camera.main != null)
            {
                var cam = Camera.main;
                var ray = cam.ScreenPointToRay(new Vector3(Screen.width * 0.5f, Screen.height * 0.5f));
                Vector3 point = Physics.Raycast(ray, out var hit, range + 10f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)
                    ? hit.point : ray.GetPoint(range);
                return (point - owner.AimPoint).normalized;
            }

            return owner.transform.forward;
        }

        /// <summary>
        /// Picks an ally for a targeted support ability. Player: the ally under the crosshair, else the
        /// most injured ally in range. AI: its ally-in-need, else the most injured ally in range.
        /// </summary>
        public static CharacterBase GetSupportTarget(CharacterBase owner, float range, bool includeSelf)
        {
            if (owner is PlayerCharacter && Camera.main != null)
            {
                var cam = Camera.main;
                var ray = cam.ScreenPointToRay(new Vector3(Screen.width * 0.5f, Screen.height * 0.5f));
                if (Physics.Raycast(ray, out var hit, range + 10f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
                {
                    var aimed = hit.collider.GetComponentInParent<CharacterBase>();
                    if (aimed != null && aimed != owner && aimed.IsAlive && IsAlly(owner, aimed)
                        && Vector3.Distance(owner.transform.position, aimed.transform.position) <= range)
                        return aimed;
                }
            }

            if (owner is AICharacterBase ai && ai.CurrentAllyNeed != null && ai.CurrentAllyNeed.IsAlive
                && Vector3.Distance(owner.transform.position, ai.CurrentAllyNeed.transform.position) <= range)
                return ai.CurrentAllyNeed;

            CharacterBase best = null;
            float lowest = 1.01f;
            foreach (var ally in FindAlliesInRadius(owner, owner.transform.position, range))
            {
                if (!includeSelf && ally == owner) continue;
                float pct = ally.GetHealthPercentage();
                if (pct < lowest) { lowest = pct; best = ally; }
            }
            return best;
        }
    }
}
