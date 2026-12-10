using System.Collections.Generic;
using UnityEngine;
using VanguardProtocol.AI.Squads;
using VanguardProtocol.Characters;
using VanguardProtocol.Combat;

namespace VanguardProtocol.AI.Spatial
{
    /// <summary>
    /// Combat positioning queries. FindFiringPosition is the core of the enemy AI: instead of
    /// walking at the target, every AI asks "where can I shoot from AND be protected?" and moves
    /// there. Squad state (reservations, team-mates' angles) feeds straight into the scoring, so
    /// crossfires emerge from the query rather than from scripted formations.
    /// </summary>
    public static partial class SpatialQuery
    {
        private const float CrouchHeight = CharacterBase.CrouchedAimHeight;
        private static readonly List<float> CandidateScores = new List<float>(96);
        private static readonly List<Vector3> MatePositions = new List<Vector3>(4);

        /// <summary>
        /// Generator: cover-adjacent points near the querier and near the ideal engagement ring,
        /// plus open points on that ring. Tests: shot available (stand or peek), protection when
        /// crouched/hidden, range band, exposure to other known enemies, squad reservation,
        /// crossfire angle against team-mates on the same target, travel distance, elevation.
        /// </summary>
        public static SpatialQueryResult FindFiringPosition(AICharacterBase querier, CharacterBase target,
            IReadOnlyList<CharacterBase> threats, float minRange, float maxRange, float searchRadius = 14f,
            Vector3? currentPosition = null)
        {
            const string name = "FindFiringPosition";
            if (querier == null || target == null) return Publish(querier, SpatialQueryResult.None(name, 0));

            Candidates.Clear();
            CandidateCover.Clear();
            CandidateScores.Clear();

            Vector3 origin = querier.transform.position;
            Vector3 targetPos = target.transform.position;
            float preferred = (minRange + maxRange) * 0.5f;

            // Ideal ring point on our side of the target
            Vector3 fromTarget = Vector3.ProjectOnPlane(origin - targetPos, Vector3.up);
            if (fromTarget.sqrMagnitude < 0.01f) fromTarget = -target.transform.forward;
            Vector3 ideal = targetPos + fromTarget.normalized * preferred;

            // Generator 1: cover around the querier and around the ideal point
            foreach (var cover in CoverObject.All)
            {
                if (cover == null) continue;
                Vector3 c = cover.Bounds.center;
                bool nearMe = (c - origin).sqrMagnitude <= searchRadius * searchRadius;
                bool nearIdeal = (c - ideal).sqrMagnitude <= searchRadius * searchRadius * 0.6f;
                if (!nearMe && !nearIdeal) continue;

                Vector3 away = Vector3.ProjectOnPlane(c - targetPos, Vector3.up).normalized;
                if (away == Vector3.zero) continue;
                Vector3 tangent = Vector3.Cross(Vector3.up, away);
                float depth = Mathf.Max(cover.Bounds.extents.x, cover.Bounds.extents.z) * 0.5f + 0.7f;
                float width = Mathf.Max(cover.Bounds.extents.x, cover.Bounds.extents.z);

                AddCandidate(c + away * depth, cover);
                AddCandidate(c + away * depth + tangent * width * 0.6f, cover);
                AddCandidate(c + away * depth - tangent * width * 0.6f, cover);
                AddCandidate(c + away * depth + tangent * (width + 0.6f), cover); // corner of tall cover: peek spot
                AddCandidate(c + away * depth - tangent * (width + 0.6f), cover);
            }

            // Generator 2: open points on an arc around the ideal point (fallback / aggressive roles)
            for (int i = -3; i <= 3; i++)
            {
                Vector3 dir = Quaternion.Euler(0f, i * 15f, 0f) * fromTarget.normalized;
                AddCandidate(targetPos + dir * preferred, null);
            }
            if (currentPosition.HasValue) AddCandidate(currentPosition.Value, CoverObject.FindNearest(currentPosition.Value, 1.8f, false));

            var squad = SquadCoordinator.For(querier.GetTeam());
            if (squad != null) squad.GetMatePositionsOn(target, querier, MatePositions);
            else MatePositions.Clear();

            Vector3 targetEye = target.AimPoint;

            for (int i = 0; i < Candidates.Count; i++)
            {
                Vector3 p = Candidates[i];
                var cover = CandidateCover[i];
                float score = 0f;

                // Shot: from standing, or by side-stepping out of tall cover
                bool standShot = !IsBlocked(p + Vector3.up * StandingEye, targetEye);
                bool peekShot = !standShot && HasPeek(p, target);
                if (standShot) score += 35f;
                else if (peekShot) score += 28f;
                else score -= 45f; // a position you can't shoot from is only useful for hiding

                // Protection while hiding: crouched for waist-high cover, standing for tall cover
                float protection = standShot
                    ? (IsBlocked(targetEye, p + Vector3.up * CrouchHeight) ? 1f : 0f)
                    : ScoreLosBlock(p, target);
                score += protection * (cover != null ? Mathf.Lerp(0.6f, 1f, cover.CoverRating) : 0.6f) * 32f;

                // Range
                score += ScoreDistanceBand(Vector3.Distance(p, targetPos), minRange, maxRange) * 22f;

                // Other threats: a position that only protects against one enemy is a trap
                score -= ScoreFlankVulnerability(p, target, threats) * 25f;

                // Squad: never two in one spot; spread angles for crossfire
                if (squad != null && squad.IsReserved(p, 2.5f, querier)) score -= 60f;
                score -= ScoreOccupancy(p, querier) * 30f;
                score += ScoreCrossfire(p, targetPos) * 14f;

                // Travel and stickiness
                score -= Vector3.Distance(origin, p) * 0.45f;
                if (currentPosition.HasValue && (currentPosition.Value - p).sqrMagnitude < 2.25f) score += 8f;

                // Height advantage
                score += Mathf.Clamp(p.y - targetPos.y, -2f, 4f) * 2f;

                CandidateScores.Add(score);
            }

            // Reachability is a path query: only test the best few
            for (int attempt = 0; attempt < 4; attempt++)
            {
                int best = -1;
                float bestScore = float.MinValue;
                for (int i = 0; i < CandidateScores.Count; i++)
                    if (CandidateScores[i] > bestScore) { bestScore = CandidateScores[i]; best = i; }
                if (best < 0) break;

                if (!IsReachable(querier, Candidates[best])) { CandidateScores[best] = float.MinValue; continue; }

                Vector3 p = Candidates[best];
                bool stand = !IsBlocked(p + Vector3.up * StandingEye, targetEye);
                bool hidden = IsBlocked(targetEye, p + Vector3.up * CrouchHeight);
                var result = new SpatialQueryResult
                {
                    query = name, found = true, point = p, score = bestScore,
                    candidatesTested = Candidates.Count, cover = CandidateCover[best],
                    stance = stand ? (hidden ? FiringStance.PopUp : FiringStance.Open) : FiringStance.Peek,
                };
                if (result.stance == FiringStance.Peek) result.peekPoint = FindPeekPoint(p, target);
                return Publish(querier, result);
            }

            return Publish(querier, SpatialQueryResult.None(name, Candidates.Count));
        }

        /// <summary>
        /// A waypoint that bends the route to a flank point away from the target's sightline, so
        /// flankers loop around instead of walking across the target's crosshair.
        /// </summary>
        public static SpatialQueryResult FindFlankRoute(AICharacterBase querier, CharacterBase target, Vector3 flankPoint)
        {
            const string name = "FindFlankRoute";
            if (querier == null || target == null) return Publish(querier, SpatialQueryResult.None(name, 0));

            Candidates.Clear();
            CandidateCover.Clear();
            Vector3 origin = querier.transform.position;
            Vector3 targetPos = target.transform.position;
            Vector3 mid = (origin + flankPoint) * 0.5f;
            Vector3 outward = Vector3.ProjectOnPlane(mid - targetPos, Vector3.up).normalized;
            float distance = Vector3.Distance(origin, flankPoint);

            for (int i = 1; i <= 3; i++) AddCandidate(mid + outward * distance * 0.25f * i, null);
            Vector3 side = Vector3.Cross(Vector3.up, outward);
            AddCandidate(mid + outward * distance * 0.4f + side * 4f, null);
            AddCandidate(mid + outward * distance * 0.4f - side * 4f, null);

            int bestIndex = -1;
            float bestScore = float.MinValue;
            for (int i = 0; i < Candidates.Count; i++)
            {
                Vector3 p = Candidates[i];
                float score = ScoreLosBlock(p, target) * 40f;               // unseen on the way round
                score += Vector3.Distance(p, targetPos) * 0.5f;             // keep a wide berth
                score -= (Vector3.Distance(origin, p) + Vector3.Distance(p, flankPoint)) * 0.4f;
                if (!IsReachable(querier, p)) score -= 100f;
                if (score > bestScore) { bestScore = score; bestIndex = i; }
            }

            if (bestIndex < 0 || bestScore < -50f) return Publish(querier, SpatialQueryResult.None(name, Candidates.Count));
            return Publish(querier, new SpatialQueryResult
            {
                query = name, found = true, point = flankPoint, peekPoint = Candidates[bestIndex],
                score = bestScore, candidatesTested = Candidates.Count
            });
        }

        /// <summary>True if an enemy could shoot this AI while it hides at the point (crouched).</summary>
        public static bool IsExposedWhileHiding(Vector3 point, IReadOnlyList<CharacterBase> threats, bool crouched)
        {
            if (threats == null) return false;
            Vector3 body = point + Vector3.up * (crouched ? CrouchHeight : CharacterBase.StandingAimHeight);
            foreach (var t in threats)
            {
                if (t == null || !t.IsAlive) continue;
                if (!IsBlocked(t.AimPoint, body)) return true;
            }
            return false;
        }

        /// <summary>Line of fire from a point at standing eye height (characters ignored).</summary>
        public static bool HasStandingShot(Vector3 point, CharacterBase target)
            => target != null && !IsBlocked(point + Vector3.up * StandingEye, target.AimPoint);

        public static bool HasClearLine(Vector3 from, Vector3 to) => !IsBlocked(from, to);

        private const float StandingEye = 1.45f;

        /// <summary>+1 when the point opens a new angle (>= 45 deg) on the target versus every team-mate.</summary>
        private static float ScoreCrossfire(Vector3 point, Vector3 targetPos)
        {
            if (MatePositions.Count == 0) return 0f;
            Vector3 mine = Vector3.ProjectOnPlane(point - targetPos, Vector3.up).normalized;
            float minAngle = 180f;
            foreach (var mate in MatePositions)
            {
                Vector3 theirs = Vector3.ProjectOnPlane(mate - targetPos, Vector3.up).normalized;
                minAngle = Mathf.Min(minAngle, Vector3.Angle(mine, theirs));
            }
            if (minAngle >= 45f) return 1f;
            if (minAngle < 15f) return -0.5f; // stacked on the same line
            return (minAngle - 15f) / 30f;
        }

        private static Vector3 FindPeekPoint(Vector3 point, CharacterBase target)
        {
            Vector3 toTarget = Vector3.ProjectOnPlane(target.transform.position - point, Vector3.up).normalized;
            Vector3 side = Vector3.Cross(Vector3.up, toTarget) * PeekStep;
            Vector3 aim = target.AimPoint;
            if (!IsBlocked(point + side + Vector3.up * ChestHeight, aim)) return point + side;
            if (!IsBlocked(point - side + Vector3.up * ChestHeight, aim)) return point - side;
            return point + side * 1.6f;
        }
    }
}
