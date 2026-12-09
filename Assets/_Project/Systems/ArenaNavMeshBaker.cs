using Unity.AI.Navigation;
using UnityEngine;

namespace VanguardProtocol.Systems
{
    /// <summary>
    /// Bakes the arena NavMesh on load if the surface has no baked data, before any AI spawns
    /// (execution order -500). Keeps generated test scenes self-contained: no NavMesh asset to
    /// commit, and the mesh always matches the current geometry. Bake in the editor instead if
    /// you want zero load-time cost; this component then does nothing.
    /// </summary>
    [DefaultExecutionOrder(-500)]
    [RequireComponent(typeof(NavMeshSurface))]
    public class ArenaNavMeshBaker : MonoBehaviour
    {
        private void Awake()
        {
            var surface = GetComponent<NavMeshSurface>();
            if (surface.navMeshData != null) return;

            float start = Time.realtimeSinceStartup;
            surface.BuildNavMesh();
            Debug.Log($"[ArenaNavMeshBaker] NavMesh built in {(Time.realtimeSinceStartup - start) * 1000f:F0} ms");
        }
    }
}
