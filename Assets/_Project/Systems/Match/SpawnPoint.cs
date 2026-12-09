using UnityEngine;

namespace VanguardProtocol.Systems
{
    /// <summary>Team spawn location. Index 0 on Blue is the player's spawn.</summary>
    public class SpawnPoint : MonoBehaviour
    {
        [SerializeField] private Team _team = Team.Blue;
        [SerializeField] private int _index;

        public Team Team => _team;
        public int Index => _index;

        public void Configure(Team team, int index)
        {
            _team = team;
            _index = index;
        }

        private void OnDrawGizmos()
        {
            Gizmos.color = _team == Team.Blue ? new Color(0.3f, 0.6f, 1f) : new Color(1f, 0.35f, 0.3f);
            Gizmos.DrawWireSphere(transform.position + Vector3.up, 0.5f);
            Gizmos.DrawLine(transform.position + Vector3.up, transform.position + Vector3.up + transform.forward * 1.5f);
        }
    }
}
