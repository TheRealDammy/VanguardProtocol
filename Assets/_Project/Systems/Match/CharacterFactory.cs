using System;
using UnityEngine;
using UnityEngine.AI;
using VanguardProtocol.AbilitySystem;
using VanguardProtocol.AbilitySystem.Abilities;
using VanguardProtocol.AI;
using VanguardProtocol.AI.Perception;
using VanguardProtocol.Characters;

namespace VanguardProtocol.Systems
{
    /// <summary>
    /// Builds a complete AI character from RoleCatalog data with no prefab: the composition root
    /// for a role. Everything is added while the GameObject is inactive, so every component's
    /// Awake sees the final config, team and role.
    /// </summary>
    public static class CharacterFactory
    {
        private static Shader _litShader;

        public static AICharacterBase SpawnAI(CharacterRole role, Team team, Vector3 position, Quaternion rotation,
                                              string displayName, string specialProfile = null, Transform parent = null)
        {
            var info = RoleCatalog.Get(role);

            // Agents must start on the NavMesh or they refuse to move
            if (NavMesh.SamplePosition(position, out var hit, 4f, NavMesh.AllAreas)) position = hit.position;

            var go = new GameObject(displayName);
            go.SetActive(false);
            go.transform.SetParent(parent, false);
            go.transform.SetPositionAndRotation(position, rotation);

            int characterLayer = LayerMask.NameToLayer("Character");
            if (characterLayer >= 0) go.layer = characterLayer;

            var capsule = go.AddComponent<CapsuleCollider>();
            capsule.height = 2f;
            capsule.radius = 0.4f;
            capsule.center = new Vector3(0f, 1f, 0f);

            BuildVisual(go.transform, team, info.color);

            go.AddComponent<AbilitySystemComponent>();
            var agent = go.AddComponent<NavMeshAgent>();
            agent.radius = 0.45f;
            agent.height = 2f;
            agent.angularSpeed = 540f;
            agent.acceleration = 20f;
            agent.stoppingDistance = 0.5f;

            var ai = go.AddComponent<AICharacterBase>();
            ai.InitialiseConfig(info.CreateAttributeConfig(), displayName);
            ai.SetDefaultTeam(team);

            var kit = go.AddComponent<RoleAbilityKit>();
            kit.SetRole(role);

            var perception = go.AddComponent<PerceptionComponent>();
            if (role == CharacterRole.Sniper) perception.SetSightRange(80f);

            go.AddComponent<HealthRegenComponent>();
            go.AddComponent<StatusTintIndicator>();

            if (info.aiController != null && typeof(RoleAIController).IsAssignableFrom(info.aiController))
            {
                var controller = (RoleAIController)go.AddComponent(info.aiController);
                if (!string.IsNullOrEmpty(specialProfile) && Enum.TryParse(specialProfile, out SpecialAIProfile profile))
                    controller.SetSpecialProfile(profile);
            }
            else
            {
                Debug.LogError($"[CharacterFactory] No AI controller resolved for {role}; {displayName} will stand still.");
            }

            go.SetActive(true);
            return ai;
        }

        /// <summary>Capsule body in team colour with a visor in the role colour (readable at range).</summary>
        public static void BuildVisual(Transform root, Team team, Color roleColour)
        {
            Color teamColour = team == Team.Blue ? new Color(0.25f, 0.5f, 0.95f) : new Color(0.9f, 0.28f, 0.25f);

            var body = GameObject.CreatePrimitive(PrimitiveType.Capsule);
            body.name = "Body";
            RemoveCollider(body);
            body.transform.SetParent(root, false);
            body.transform.localPosition = new Vector3(0f, 1f, 0f);
            body.transform.localScale = new Vector3(0.8f, 1f, 0.8f);
            Tint(body, teamColour);

            var visor = GameObject.CreatePrimitive(PrimitiveType.Cube);
            visor.name = "Visor";
            RemoveCollider(visor);
            visor.transform.SetParent(root, false);
            visor.transform.localPosition = new Vector3(0f, 1.55f, 0.32f);
            visor.transform.localScale = new Vector3(0.5f, 0.16f, 0.2f);
            Tint(visor, roleColour);
        }

        public static void Tint(GameObject go, Color colour)
        {
            var renderer = go.GetComponent<Renderer>();
            if (renderer == null) return;

            if (_litShader == null)
            {
                _litShader = Shader.Find("Universal Render Pipeline/Lit");
                if (_litShader == null) _litShader = Shader.Find("Standard");
            }
            if (_litShader == null) { renderer.material.color = colour; return; }

            var material = new Material(_litShader) { color = colour };
            renderer.sharedMaterial = material;
        }

        private static void RemoveCollider(GameObject go)
        {
            var col = go.GetComponent<Collider>();
            if (col == null) return;
            if (Application.isPlaying) UnityEngine.Object.Destroy(col);
            else UnityEngine.Object.DestroyImmediate(col);
        }
    }
}
