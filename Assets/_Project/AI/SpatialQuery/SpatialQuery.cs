using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;
using VanguardProtocol.AbilitySystem.Abilities;
using VanguardProtocol.Characters;
using VanguardProtocol.Combat;
using VanguardProtocol.Systems;

namespace VanguardProtocol.AI.Spatial
{
    /// <summary>How an AI fights from a firing position.</summary>
    public enum FiringStance
    {
        Open,   // no protection from the target: strafe and shoot
        PopUp,  // waist-high cover: crouch to hide, stand to fire
        Peek    // tall cover: hide behind it, side-step to fire
    }

    public struct SpatialQueryResult
    {
        public string query;
        public bool found;
        public Vector3 point;
        public float score;
        public int candidatesTested;
        public CoverObject cover;
        public FiringStance stance;   // FindFiringPosition: how to fight from this point
        public Vector3 peekPoint;     // FindFiringPosition (Peek) / FindFlankRoute (via point)

        public static SpatialQueryResult None(string query, int tested) => new SpatialQueryResult { query = query, found = false, candidatesTested = tested };
    }

    /// <summary>
    /// Environment Query System equivalent (GDD 5.1 / 8.3). Each query is
    /// generator -> NavMesh projection -> weighted tests -> best point.
    ///
    ///   FindCover        candidates behind CoverObjects; scored on engagement range, LOS block x
    ///                    CoverRating, flank exposure, peek opportunity and teammate occupancy.
    ///   FindFlankPoint   arc around the target, scored on angle off the target's facing and
    ///                    off the current approach vector, plus LOS to the target.
    ///   FindHighGround   elevated points (HighGround zone) with LOS over the threat.
    ///   FindHealPosition near the ally, out of the threat's sightline.
    ///   FindAdvancePoint step towards a goal while staying near cover (searching / pushing).
    ///
    /// Stateless and allocation-light so every AI can call it on its own schedule.
    /// </summary>
    public static partial class SpatialQuery
    {
        private const float ChestHeight = 1.3f;
        private const float HeadHeight = 1.7f;
        private const float PeekStep = 0.9f; // GDD: step out 90cm to acquire LOS

        /// <summary>Raised after every query: (querier, result). Telemetry logs these.</summary>
        public static event Action<AICharacterBase, SpatialQueryResult> OnQueryCompleted;

        private static readonly List<Vector3> Candidates = new List<Vector3>(64);
        private static readonly List<CoverObject> CandidateCover = new List<CoverObject>(64);

        // ---------------------------------------------------------------- Cover

        public static SpatialQueryResult FindCover(AICharacterBase querier, CharacterBase primaryThreat,
            IReadOnlyList<CharacterBase> threats, float searchRadius = 15f, float preferredMin = 8f, float preferredMax = 15f)
        {
            const string name = "FindCover";
            if (querier == null || primaryThreat == null) return Publish(querier, SpatialQueryResult.None(name, 0));

            Candidates.Clear();
            CandidateCover.Clear();
            Vector3 origin = querier.transform.position;
            Vector3 threatPos = primaryThreat.transform.position;

            // Generator: points on the far side of each cover object relative to the primary threat
            foreach (var cover in CoverObject.All)
            {
                if (cover == null) continue;
                Vector3 c = cover.Bounds.center;
                if ((c - origin).sqrMagnitude > searchRadius * searchRadius) continue;

                Vector3 away = Vector3.ProjectOnPlane(c - threatPos, Vector3.up).normalized;
                if (away == Vector3.zero) continue;
                Vector3 tangent = Vector3.Cross(Vector3.up, away);
                float depth = Mathf.Max(cover.Bounds.extents.x, cover.Bounds.extents.z) * 0.5f + 0.8f;
                float width = Mathf.Max(0.6f, Mathf.Min(cover.Bounds.extents.x, cover.Bounds.extents.z) + 0.6f);

                AddCandidate(c + away * depth, cover);
                AddCandidate(c + away * depth + tangent * width, cover);
                AddCandidate(c + away * depth - tangent * width, cover);
            }

            // Fallback generator: ring around the querier (any geometry can block LOS)
            if (Candidates.Count < 4)
                GenerateRing(origin, 6f, 10, null);

            int bestIndex = -1;
            float bestScore = float.MinValue;
            for (int i = 0; i < Candidates.Count; i++)
            {
                Vector3 p = Candidates[i];
                var cover = CandidateCover[i];
                float rating = cover != null ? cover.CoverRating : 0.5f;

                float score = 0f;
                score += ScoreDistanceBand(Vector3.Distance(p, threatPos), preferredMin, preferredMax) * 25f; // engagement range
                score += ScoreLosBlock(p, primaryThreat) * rating * 50f;                                     // heavily rewarded
                score -= ScoreFlankVulnerability(p, primaryThreat, threats) * 30f;                           // exposed to a 2nd angle
                score += (HasPeek(p, primaryThreat) ? 1f : 0f) * 15f;                                        // can peek-and-fire
                score -= ScoreOccupancy(p, querier) * 40f;                                                   // don't stack on allies
                score -= Vector3.Distance(origin, p) * 0.8f;                                                 // prefer nearby cover

                if (score > bestScore) { bestScore = score; bestIndex = i; }
            }

            if (bestIndex < 0) return Publish(querier, SpatialQueryResult.None(name, Candidates.Count));
            return Publish(querier, new SpatialQueryResult
            {
                query = name, found = true, point = Candidates[bestIndex], score = bestScore,
                candidatesTested = Candidates.Count, cover = CandidateCover[bestIndex]
            });
        }

        // ---------------------------------------------------------------- Flank

        public static SpatialQueryResult FindFlankPoint(AICharacterBase querier, CharacterBase target, float radius = 12f)
        {
            const string name = "FindFlankPoint";
            if (querier == null || target == null) return Publish(querier, SpatialQueryResult.None(name, 0));

            Candidates.Clear();
            CandidateCover.Clear();
            Vector3 targetPos = target.transform.position;
            GenerateRing(targetPos, radius, 16, null);

            Vector3 approach = Vector3.ProjectOnPlane(querier.transform.position - targetPos, Vector3.up).normalized;
            Vector3 targetFacing = target.transform.forward;

            int bestIndex = -1;
            float bestScore = float.MinValue;
            for (int i = 0; i < Candidates.Count; i++)
            {
                Vector3 p = Candidates[i];
                Vector3 fromTarget = Vector3.ProjectOnPlane(p - targetPos, Vector3.up).normalized;

                float offFacing = 1f - Mathf.Clamp01((Vector3.Dot(fromTarget, targetFacing) + 1f) * 0.5f); // behind/side of target
                float offApproach = Vector3.Angle(fromTarget, approach) / 180f;                             // a genuinely new angle

                float score = offFacing * 40f + offApproach * 30f;
                score += (AbilityCombatUtils.HasLineOfSight(p + Vector3.up * ChestHeight, target) ? 1f : 0f) * 20f;
                score -= ScoreOccupancy(p, querier) * 40f;
                score -= Vector3.Distance(querier.transform.position, p) * 0.6f;
                if (!IsReachable(querier, p)) score -= 100f;

                if (score > bestScore) { bestScore = score; bestIndex = i; }
            }

            if (bestIndex < 0) return Publish(querier, SpatialQueryResult.None(name, Candidates.Count));
            return Publish(querier, new SpatialQueryResult { query = name, found = true, point = Candidates[bestIndex], score = bestScore, candidatesTested = Candidates.Count });
        }

        // ---------------------------------------------------------------- High ground

        public static SpatialQueryResult FindHighGround(AICharacterBase querier, CharacterBase threat, float searchRadius = 40f, float minRange = 15f)
        {
            const string name = "FindHighGround";
            if (querier == null) return Publish(querier, SpatialQueryResult.None(name, 0));

            Candidates.Clear();
            CandidateCover.Clear();
            Vector3 origin = querier.transform.position;

            // Generator: the HighGround zone if the map has one, else a wide grid around the querier
            if (ZoneVolume.TryGetZone(MapZone.HighGround, out var zone))
                GenerateGrid(zone.Bounds.center, Mathf.Max(zone.Bounds.extents.x, zone.Bounds.extents.z), 3f);
            GenerateRing(origin, searchRadius * 0.5f, 12, null);

            int bestIndex = -1;
            float bestScore = float.MinValue;
            for (int i = 0; i < Candidates.Count; i++)
            {
                Vector3 p = Candidates[i];
                float score = (p.y - origin.y) * 8f;                      // elevation
                if (ZoneVolume.ZoneAt(p + Vector3.up) == MapZone.HighGround) score += 25f;
                if (threat != null)
                {
                    float d = Vector3.Distance(p, threat.transform.position);
                    score += d >= minRange ? 15f : -30f;                     // snipers keep distance (GDD: fall back inside 15m)
                    score += (AbilityCombatUtils.HasLineOfSight(p + Vector3.up * HeadHeight, threat) ? 1f : 0f) * 30f;
                }
                score -= ScoreOccupancy(p, querier) * 40f;
                score -= Vector3.Distance(origin, p) * 0.3f;
                if (!IsReachable(querier, p)) score -= 100f;

                if (score > bestScore) { bestScore = score; bestIndex = i; }
            }

            if (bestIndex < 0) return Publish(querier, SpatialQueryResult.None(name, Candidates.Count));
            return Publish(querier, new SpatialQueryResult { query = name, found = true, point = Candidates[bestIndex], score = bestScore, candidatesTested = Candidates.Count });
        }

        // ---------------------------------------------------------------- Heal position

        public static SpatialQueryResult FindHealPosition(AICharacterBase querier, CharacterBase ally, CharacterBase threat, float healRange)
        {
            const string name = "FindHealPosition";
            if (querier == null || ally == null) return Publish(querier, SpatialQueryResult.None(name, 0));

            Candidates.Clear();
            CandidateCover.Clear();
            GenerateRing(ally.transform.position, Mathf.Max(1.5f, healRange * 0.6f), 10, null);

            int bestIndex = -1;
            float bestScore = float.MinValue;
            for (int i = 0; i < Candidates.Count; i++)
            {
                Vector3 p = Candidates[i];
                float score = 0f;
                if (threat != null) score += ScoreLosBlock(p, threat) * 40f;   // heal from safety
                score -= Vector3.Distance(querier.transform.position, p) * 1f;
                score -= ScoreOccupancy(p, querier) * 20f;
                if (!IsReachable(querier, p)) score -= 100f;

                if (score > bestScore) { bestScore = score; bestIndex = i; }
            }

            if (bestIndex < 0) return Publish(querier, SpatialQueryResult.None(name, Candidates.Count));
            return Publish(querier, new SpatialQueryResult { query = name, found = true, point = Candidates[bestIndex], score = bestScore, candidatesTested = Candidates.Count });
        }

        // ---------------------------------------------------------------- Advance

        public static SpatialQueryResult FindAdvancePoint(AICharacterBase querier, Vector3 goal, float stepDistance = 10f)
        {
            const string name = "FindAdvancePoint";
            if (querier == null) return Publish(querier, SpatialQueryResult.None(name, 0));

            Candidates.Clear();
            CandidateCover.Clear();
            Vector3 origin = querier.transform.position;
            Vector3 toGoal = goal - origin;
            Vector3 centre = toGoal.magnitude <= stepDistance ? goal : origin + toGoal.normalized * stepDistance;
            AddCandidate(centre, null);
            GenerateRing(centre, 3f, 8, null);

            int bestIndex = -1;
            float bestScore = float.MinValue;
            for (int i = 0; i < Candidates.Count; i++)
            {
                Vector3 p = Candidates[i];
                float score = -Vector3.Distance(p, goal);
                var nearCover = CoverObject.FindNearest(p, 2.5f, destructibleOnly: false);
                if (nearCover != null) score += 6f * nearCover.CoverRating; // move cover-to-cover
                score -= ScoreOccupancy(p, querier) * 10f;
                if (!IsReachable(querier, p)) score -= 100f;

                if (score > bestScore) { bestScore = score; bestIndex = i; }
            }

            if (bestIndex < 0) return Publish(querier, SpatialQueryResult.None(name, Candidates.Count));
            return Publish(querier, new SpatialQueryResult { query = name, found = true, point = Candidates[bestIndex], score = bestScore, candidatesTested = Candidates.Count });
        }

        // ---------------------------------------------------------------- Generators

        private static void AddCandidate(Vector3 point, CoverObject cover)
        {
            if (NavMesh.SamplePosition(point, out NavMeshHit hit, 1.5f, NavMesh.AllAreas))
            {
                Candidates.Add(hit.position);
                CandidateCover.Add(cover);
            }
        }

        private static void GenerateRing(Vector3 centre, float radius, int count, CoverObject cover)
        {
            for (int i = 0; i < count; i++)
            {
                float a = i * Mathf.PI * 2f / count;
                AddCandidate(centre + new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * radius, cover);
            }
        }

        private static void GenerateGrid(Vector3 centre, float halfExtent, float spacing)
        {
            int steps = Mathf.Clamp(Mathf.CeilToInt(halfExtent / spacing), 1, 5);
            for (int x = -steps; x <= steps; x++)
                for (int z = -steps; z <= steps; z++)
                    AddCandidate(centre + new Vector3(x * spacing, 0f, z * spacing), null);
        }

        // ---------------------------------------------------------------- Tests

        /// <summary>1 inside [min,max], falling to 0 at half / double the band.</summary>
        private static float ScoreDistanceBand(float distance, float min, float max)
        {
            if (distance < min) return Mathf.Clamp01(Mathf.InverseLerp(min * 0.5f, min, distance));
            if (distance > max) return Mathf.Clamp01(1f - Mathf.InverseLerp(max, max * 2f, distance));
            return 1f;
        }

        /// <summary>Multi-trace (chest + head): 1 if both are blocked from the threat, 0.5 if one is.</summary>
        private static float ScoreLosBlock(Vector3 point, CharacterBase threat)
        {
            Vector3 eye = threat.AimPoint;
            float blocked = 0f;
            if (IsBlocked(eye, point + Vector3.up * ChestHeight)) blocked += 0.5f;
            if (IsBlocked(eye, point + Vector3.up * HeadHeight)) blocked += 0.5f;
            return blocked;
        }

        /// <summary>Fraction of secondary threats with a clear line to the point (dot-product filtered).</summary>
        private static float ScoreFlankVulnerability(Vector3 point, CharacterBase primary, IReadOnlyList<CharacterBase> threats)
        {
            if (threats == null || threats.Count <= 1) return 0f;
            Vector3 primaryDir = Vector3.ProjectOnPlane(primary.transform.position - point, Vector3.up).normalized;
            int exposed = 0, considered = 0;

            foreach (var t in threats)
            {
                if (t == null || t == primary || !t.IsAlive) continue;
                Vector3 dir = Vector3.ProjectOnPlane(t.transform.position - point, Vector3.up).normalized;
                if (Vector3.Dot(dir, primaryDir) > 0.8f) continue; // same angle as the primary: the cover handles it
                considered++;
                if (!IsBlocked(t.AimPoint, point + Vector3.up * ChestHeight)) exposed++;
            }
            return considered == 0 ? 0f : (float)exposed / considered;
        }

        /// <summary>Can the AI step 90cm left or right and see the target (peek-and-fire)?</summary>
        private static bool HasPeek(Vector3 point, CharacterBase target)
        {
            Vector3 toTarget = Vector3.ProjectOnPlane(target.transform.position - point, Vector3.up).normalized;
            Vector3 side = Vector3.Cross(Vector3.up, toTarget) * PeekStep;
            Vector3 aim = target.AimPoint;
            return !IsBlocked(point + side + Vector3.up * ChestHeight, aim) || !IsBlocked(point - side + Vector3.up * ChestHeight, aim);
        }

        /// <summary>1 if a teammate stands at or is heading to this point.</summary>
        private static float ScoreOccupancy(Vector3 point, AICharacterBase querier)
        {
            var tm = TeamManager.Instance;
            if (tm == null) return 0f;
            float score = 0f;
            foreach (var ally in tm.GetAliveTeamMembers(querier.GetTeam()))
            {
                if (ally == querier) continue;
                if ((ally.transform.position - point).sqrMagnitude < 2.25f) score = 1f;
                if (ally is AICharacterBase ai && ai.Agent != null && ai.Agent.enabled && ai.Agent.hasPath
                    && (ai.Agent.destination - point).sqrMagnitude < 2.25f) score = 1f;
            }
            return score;
        }

        private static NavMeshPath _sharedPath; // created lazily: Unity objects must not be built in static initialisers

        private static bool IsReachable(AICharacterBase querier, Vector3 point)
        {
            if (querier.Agent == null || !querier.Agent.enabled || !querier.Agent.isOnNavMesh) return true;
            _sharedPath ??= new NavMeshPath();
            return querier.Agent.CalculatePath(point, _sharedPath) && _sharedPath.status == NavMeshPathStatus.PathComplete;
        }

        /// <summary>True if static geometry (not characters) blocks the segment.</summary>
        private static bool IsBlocked(Vector3 from, Vector3 to)
        {
            Vector3 dir = to - from;
            float dist = dir.magnitude;
            if (dist < 0.01f) return false;
            var hits = Physics.RaycastAll(from, dir / dist, dist, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            foreach (var h in hits)
                if (h.collider.GetComponentInParent<CharacterBase>() == null) return true;
            return false;
        }

        private static SpatialQueryResult Publish(AICharacterBase querier, SpatialQueryResult result)
        {
            OnQueryCompleted?.Invoke(querier, result);
            return result;
        }
    }
}
