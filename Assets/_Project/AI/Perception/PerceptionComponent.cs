using System.Collections.Generic;
using UnityEngine;
using VanguardProtocol.AbilitySystem;
using VanguardProtocol.AbilitySystem.Abilities;
using VanguardProtocol.AI.Director;
using VanguardProtocol.Characters;
using VanguardProtocol.Combat;
using VanguardProtocol.Systems;

namespace VanguardProtocol.AI.Perception
{
    /// <summary>What this AI knows about one enemy.</summary>
    public class KnownEnemy
    {
        public CharacterBase character;
        public Vector3 lastKnownPosition;
        public float lastSeenTime;
        public bool visible;          // in direct sight this sense tick
        public PerceptionSource source;

        // Reaction model: an enemy must stay in sight for a short, distance-scaled moment before
        // the AI can shoot it. Gives the player a fair window and a readable "spotted" tell.
        public bool prevVisible;
        public float visibleSince;
        public float lastVisibleTime = -999f;
        public bool acquiredAnnounced;
    }

    public enum PerceptionSource { Sight, Hearing, Damage, Team, Marked }

    /// <summary>
    /// AI senses (GDD 5.3): sight cone, peripheral awareness, hearing, damage stimulus, memory and
    /// team sharing. Targeting only ever considers enemies in <see cref="Known"/>, so the AI no
    /// longer has wallhacks: stealth, cover and flanking all matter.
    ///
    /// Team sharing uses the Gameplay Event channel: a new sighting broadcasts Event.EnemySpotted to
    /// teammates. The player's team shares with everyone; enemies only within the Combat Director's
    /// CoordinationRadius, so its scaling directly changes how organised the enemy team is.
    /// </summary>
    [RequireComponent(typeof(AICharacterBase))]
    public class PerceptionComponent : MonoBehaviour
    {
        [Header("Sight")]
        [SerializeField] private float _sightRange = 50f;
        [SerializeField] private float _fieldOfView = 140f;
        [Tooltip("Outside the cone, enemies are noticed at this fraction of sight range.")]
        [SerializeField] private float _peripheralRangeFraction = 0.35f;

        [Header("Reaction")]
        [Tooltip("Seconds of sight before the AI may fire: at point blank .. at max sight range.")]
        [SerializeField] private Vector2 _reactionTime = new Vector2(0.2f, 0.8f);
        [Tooltip("Visibility gaps shorter than this keep the reaction timer (peeking does not reset it).")]
        [SerializeField] private float _visibilityGrace = 1.5f;
        [Tooltip("Stealthed enemies are only seen inside this distance.")]
        [SerializeField] private float _stealthDetectRange = 2.5f;

        [Header("Memory")]
        [SerializeField] private float _memoryDuration = 5f;
        [SerializeField] private float _senseInterval = 0.2f;
        [SerializeField] private float _shareInterval = 1f;

        private AICharacterBase _owner;
        private readonly Dictionary<CharacterBase, KnownEnemy> _known = new Dictionary<CharacterBase, KnownEnemy>();
        private readonly List<CharacterBase> _knownList = new List<CharacterBase>();
        private readonly List<CharacterBase> _expired = new List<CharacterBase>();
        private float _senseTimer;
        private float _shareTimer;

        public float SightRange => _sightRange;

        /// <summary>Spawner tuning (e.g. snipers see further). Call before the first sense tick.</summary>
        public void SetSightRange(float range) => _sightRange = Mathf.Max(1f, range);
        public float MemoryDuration { get => _memoryDuration; set => _memoryDuration = value; }

        /// <summary>(observer, enemy): the observer has reacted and can now engage. UI shows a "spotted" tell.</summary>
        public static event System.Action<AICharacterBase, CharacterBase> OnEnemyAcquired;

        /// <summary>Enemies currently remembered (seen, heard, shared or damaged-by within memory).</summary>
        public IReadOnlyList<CharacterBase> Known => _knownList;

        private void Awake()
        {
            _owner = GetComponent<AICharacterBase>();
        }

        private void OnEnable()
        {
            WeaponComponent.OnAnyShotFired += HandleShotHeard;
        }

        private void Start()
        {
            _owner.OnDamageTaken += HandleDamaged;
            if (_owner.AbilitySystem != null) _owner.AbilitySystem.OnGameplayEvent += HandleGameplayEvent;
            _senseTimer = Random.Range(0f, _senseInterval); // stagger AI sense ticks
        }

        private void OnDisable()
        {
            WeaponComponent.OnAnyShotFired -= HandleShotHeard;
        }

        private void OnDestroy()
        {
            if (_owner == null) return;
            _owner.OnDamageTaken -= HandleDamaged;
            if (_owner.AbilitySystem != null) _owner.AbilitySystem.OnGameplayEvent -= HandleGameplayEvent;
        }

        private void Update()
        {
            if (!_owner.IsAlive) return;

            _senseTimer -= Time.deltaTime;
            if (_senseTimer > 0f) return;
            _senseTimer = _senseInterval;

            Sense();
            Forget();

            _shareTimer -= _senseInterval;
            if (_shareTimer <= 0f)
            {
                _shareTimer = _shareInterval;
                ShareVisible();
            }
        }

        // -- Queries --

        public bool Knows(CharacterBase enemy) => enemy != null && _known.ContainsKey(enemy);

        public bool IsVisible(CharacterBase enemy) => enemy != null && _known.TryGetValue(enemy, out var k) && k.visible;

        /// <summary>Visible and reacted to: the AI is allowed to shoot it.</summary>
        public bool IsAcquired(CharacterBase enemy)
        {
            if (enemy == null || !_known.TryGetValue(enemy, out var k) || !k.visible) return false;
            return Time.time - k.visibleSince >= ReactionTime(enemy);
        }

        private float ReactionTime(CharacterBase enemy)
        {
            float t = Mathf.Clamp01(Vector3.Distance(_owner.transform.position, enemy.transform.position) / Mathf.Max(1f, _sightRange));
            float reaction = Mathf.Lerp(_reactionTime.x, _reactionTime.y, t);
            if (_owner.Tags.HasTag(GameplayTags.Status_Suppressed)) reaction += 0.25f;
            return reaction;
        }

        public bool TryGetKnown(CharacterBase enemy, out KnownEnemy known) => _known.TryGetValue(enemy, out known);

        public Vector3 GetLastKnownPosition(CharacterBase enemy)
        {
            return enemy != null && _known.TryGetValue(enemy, out var k) ? k.lastKnownPosition : _owner.transform.position;
        }

        public bool HasAnyVisible()
        {
            foreach (var k in _known.Values) if (k.visible) return true;
            return false;
        }

        /// <summary>Most recent last-known position among forgotten-soon enemies (for searching).</summary>
        public bool TryGetMostRecentLead(out Vector3 position)
        {
            float best = float.MinValue;
            position = default;
            foreach (var k in _known.Values)
            {
                if (k.lastSeenTime > best) { best = k.lastSeenTime; position = k.lastKnownPosition; }
            }
            if (best > float.MinValue) return true;

            // Recently forgotten: still worth searching for a while (BT Search branch)
            if (Time.time - _lostLeadTime < _searchDuration) { position = _lostLead; return true; }
            return false;
        }

        /// <summary>Stop searching (the lead was checked and nobody was there).</summary>
        public void ClearLostLead() => _lostLeadTime = -999f;

        private Vector3 _lostLead;
        private float _lostLeadTime = -999f;
        [SerializeField] private float _searchDuration = 12f;

        // -- Sensing --

        private void Sense()
        {
            var tm = TeamManager.Instance;
            if (tm == null) return;

            foreach (var k in _known.Values) { k.prevVisible = k.visible; k.visible = false; }

            foreach (var enemy in tm.GetAliveEnemies(_owner.GetTeam()))
            {
                if (enemy.Tags.HasTag(GameplayTags.Status_Marked))
                {
                    Remember(enemy, PerceptionSource.Marked, visible: CanSee(enemy, ignoreStealth: true));
                    continue;
                }

                if (CanSee(enemy, ignoreStealth: false))
                    Remember(enemy, PerceptionSource.Sight, visible: true);
            }

            // Reaction bookkeeping: announce newly acquired targets, re-arm when contact is lost
            foreach (var k in _known.Values)
            {
                if (!k.visible)
                {
                    if (Time.time - k.lastVisibleTime > _visibilityGrace) k.acquiredAnnounced = false;
                    continue;
                }
                if (!k.acquiredAnnounced && IsAcquired(k.character))
                {
                    k.acquiredAnnounced = true;
                    OnEnemyAcquired?.Invoke(_owner, k.character);
                }
            }
        }

        private bool CanSee(CharacterBase enemy, bool ignoreStealth)
        {
            if (_owner.Tags.HasTag(GameplayTags.Status_Blinded)) return false;

            Vector3 eye = _owner.AimPoint;
            Vector3 toEnemy = enemy.AimPoint - eye;
            float distance = toEnemy.magnitude;

            if (!ignoreStealth && enemy.Tags.HasTag(GameplayTags.Status_Invisible) && distance > _stealthDetectRange)
                return false;

            float angle = Vector3.Angle(_owner.transform.forward, Vector3.ProjectOnPlane(toEnemy, Vector3.up));
            float range = angle <= _fieldOfView * 0.5f ? _sightRange : _sightRange * _peripheralRangeFraction;
            if (distance > range && !ignoreStealth) return false;

            return AbilityCombatUtils.HasLineOfSight(eye, enemy);
        }

        private void Remember(CharacterBase enemy, PerceptionSource source, bool visible)
        {
            if (enemy == null || !enemy.IsAlive) return;

            bool isNew = !_known.TryGetValue(enemy, out var k);
            if (isNew)
            {
                k = new KnownEnemy { character = enemy };
                _known[enemy] = k;
                _knownList.Add(enemy);
            }

            k.lastKnownPosition = enemy.transform.position;
            k.lastSeenTime = Time.time;
            k.source = source;
            if (visible)
            {
                if (!k.prevVisible && !k.visible && Time.time - k.lastVisibleTime > _visibilityGrace) k.visibleSince = Time.time;
                k.lastVisibleTime = Time.time;
            }
            k.visible |= visible;

            if (isNew && visible) Share(enemy);
        }

        private void Forget()
        {
            _expired.Clear();
            foreach (var kvp in _known)
            {
                var k = kvp.Value;
                bool dead = k.character == null || !k.character.IsAlive;
                bool stale = !k.visible && Time.time - k.lastSeenTime > _memoryDuration;
                if (stale && !dead) { _lostLead = k.lastKnownPosition; _lostLeadTime = Time.time; }
                if (dead || stale) _expired.Add(kvp.Key);
            }
            foreach (var c in _expired)
            {
                _known.Remove(c);
                _knownList.Remove(c);
            }
        }

        /// <summary>External report (enemy ping, Tactician order). Treated like a team share.</summary>
        public void ReportEnemy(CharacterBase enemy, Vector3 position)
        {
            if (enemy == null || !enemy.IsAlive || !AbilityCombatUtils.IsEnemy(_owner, enemy)) return;
            Remember(enemy, PerceptionSource.Team, visible: false);
            if (_known.TryGetValue(enemy, out var k)) k.lastKnownPosition = position;
        }

        // -- Stimuli --

        private void HandleDamaged(CharacterBase source, float amount)
        {
            // Damage always reveals the attacker's position, even through stealth. If the shooter is
            // in line of sight the AI reacts almost immediately (being shot is a strong stimulus).
            if (source == null || !AbilityCombatUtils.IsEnemy(_owner, source)) return;
            bool los = AbilityCombatUtils.HasLineOfSight(_owner.AimPoint, source);
            Remember(source, PerceptionSource.Damage, visible: los);
            if (los && _known.TryGetValue(source, out var k)) k.visibleSince = Mathf.Min(k.visibleSince, Time.time - _reactionTime.y);
        }

        private void HandleShotHeard(CharacterBase shooter, Vector3 position, float radius)
        {
            if (shooter == null || !_owner.IsAlive || !AbilityCombatUtils.IsEnemy(_owner, shooter)) return;
            if ((position - _owner.transform.position).sqrMagnitude > radius * radius) return;
            Remember(shooter, PerceptionSource.Hearing, visible: false);
        }

        private void HandleGameplayEvent(GameplayTag eventTag, GameplayEventData data)
        {
            if (eventTag != GameplayTags.Event_EnemySpotted || data.target == null) return;
            if (data.instigator == _owner) return;

            // Shared info is never re-broadcast (avoids event storms); only first-hand sightings are.
            ReportEnemy(data.target, data.location);
        }

        // -- Team sharing --

        private void ShareVisible()
        {
            foreach (var k in _known.Values)
                if (k.visible) Share(k.character);
        }

        private void Share(CharacterBase enemy)
        {
            var tm = TeamManager.Instance;
            if (tm == null) return;

            Team team = _owner.GetTeam();
            float radius = team == Team.Blue ? 0f : CombatDirector.CoordinationRadiusFor(team);

            tm.SendGameplayEventToTeam(team, GameplayTags.Event_EnemySpotted,
                new GameplayEventData { instigator = _owner, target = enemy, location = enemy.transform.position },
                _owner.transform.position, radius, exclude: _owner);
        }

        private void OnDrawGizmosSelected()
        {
            Gizmos.color = new Color(1f, 1f, 0f, 0.3f);
            Gizmos.DrawWireSphere(transform.position, _sightRange);
            Gizmos.color = new Color(1f, 0.5f, 0f, 0.3f);
            Gizmos.DrawWireSphere(transform.position, _sightRange * _peripheralRangeFraction);
        }
    }
}
