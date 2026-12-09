using System.Collections;
using UnityEngine;
using UnityEngine.AI;
using VanguardProtocol.Combat;

namespace VanguardProtocol.AbilitySystem.Abilities
{
    /// <summary>
    /// Vance Q: deploy a shield wall in front of Vance that blocks fire for 6s.
    /// The shield is a CoverObject, so the SpatialQuery system immediately treats it as cover
    /// for every AI on both teams: one system, emergent use.
    /// </summary>
    [CreateAssetMenu(fileName = "GA_Vance_SuppressiveCover", menuName = "Vanguard Protocol/Abilities/Vance/Suppressive Cover")]
    public class GA_Vance_SuppressiveCover : GameplayAbility
    {
        [Header("Suppressive Cover")]
        [SerializeField] private float _deployDistance = 2.2f;
        [SerializeField] private Vector3 _shieldSize = new Vector3(3.2f, 2.2f, 0.3f);
        [SerializeField] private float _lifetime = 6f;
        [SerializeField] private Color _shieldColor = new Color(0.35f, 0.7f, 1f, 0.35f);

        protected override void Configure()
        {
            SetIdentity(GameplayTags.Ability_Vance_SuppressiveCover, "Suppressive Cover", 14f);
            AddTypeTag(GameplayTags.AbilityType_Defensive);
        }

        protected override IEnumerator ActivateAbility(AbilitySystemComponent asc)
        {
            var owner = asc.Owner;
            Vector3 dir = Vector3.ProjectOnPlane(AbilityCombatUtils.GetAimDirection(owner, 20f), Vector3.up).normalized;
            if (dir == Vector3.zero) dir = owner.transform.forward;

            Vector3 position = owner.transform.position + dir * _deployDistance;
            if (NavMesh.SamplePosition(position, out var hit, 2f, NavMesh.AllAreas)) position = hit.position;
            position += Vector3.up * _shieldSize.y * 0.5f;

            var shield = GameObject.CreatePrimitive(PrimitiveType.Cube);
            shield.name = $"Shield_{owner.DisplayName}";
            shield.transform.SetPositionAndRotation(position, Quaternion.LookRotation(dir));
            shield.transform.localScale = _shieldSize;

            var renderer = shield.GetComponent<Renderer>();
            var shader = Shader.Find("Sprites/Default");
            if (shader != null)
            {
                renderer.sharedMaterial = new Material(shader) { color = _shieldColor };
            }

            var cover = shield.AddComponent<CoverObject>();
            cover.Configure(1f, true, _lifetime);

            var obstacle = shield.AddComponent<NavMeshObstacle>();
            obstacle.shape = NavMeshObstacleShape.Box;
            obstacle.size = Vector3.one; // unit cube scaled by the transform
            obstacle.carving = true;

            TimedVisual.Pulse(position, 1.5f, _shieldColor, 0.25f);
            yield break;
        }
    }
}
