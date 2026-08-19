# Vanguard Protocol

> **3v3 Third-Person Tactical Action Game — Unity 2022.3 LTS / URP**  
> A gameplay engineering portfolio project built entirely from scratch in Unity C#.

---

## Overview

Vanguard Protocol is a fast-paced, third-person tactical action game where the player leads a squad of three against a coordinated AI enemy team. Every system — ability framework, behaviour trees, threat scoring, utility AI, team management — is custom-built from scratch. No third-party gameplay packages are used.

The project is designed as a **gameplay engineering showcase**, demonstrating deep understanding of the concepts behind systems like Unreal's Gameplay Ability System and Environment Query System by reimplementing their patterns natively in Unity.

```
Player (1) + AI Teammates (2)  vs  AI Enemies (3)
Match length: 3–5 minutes · No respawn · Elimination-based
```

---

## Technical Highlights

### Custom Ability System (GAS-inspired)
A full ability framework built in Unity C# without any third-party packages. Mirrors the architecture of Unreal Engine's Gameplay Ability System:

- **`GameplayAbility`** — ScriptableObject base class. Handles activation, cooldowns, tag requirements, and effect application via coroutines. Cloned at grant-time so multiple characters never share cooldown state.
- **`GameplayEffect`** — ScriptableObject modifier. Instant, Duration, and Infinite types with periodic ticking. Applies attribute changes or grants status tags.
- **`AttributeSet`** — Six stats (`Health`, `MaxHealth`, `Armor`, `AttackDamage`, `MoveSpeed`, `AbilityCooldownRate`) as `GameplayAttribute` instances with `OnValueChanged` delegates. Pre/post modification hooks support cancellation (e.g. invulnerability).
- **`AbilitySystemComponent`** — MonoBehaviour that grants abilities, ticks active effects, and routes coroutines.
- **`AttributeSetConfig`** — ScriptableObject for per-role stat tuning. No magic numbers in code.

### Custom Tag System
Hash-based `GameplayTag` struct with zero runtime string allocations. `GameplayTagContainer` uses a `HashSet<GameplayTag>` with `OnTagAdded`/`OnTagRemoved` delegates — every state change is event-driven, never polled. Supports hierarchy matching (`"State"` matches `"State.LowHP"`, `"State.InCombat"`, etc.).

```csharp
// All tags defined in one place — no magic strings anywhere in the codebase
public static readonly GameplayTag State_LowHP      = new GameplayTag("State.LowHP");
public static readonly GameplayTag AIState_Engaging  = new GameplayTag("AIState.Engaging");
public static readonly GameplayTag Status_Staggered  = new GameplayTag("Status.Staggered");
```

### Custom Behaviour Tree
Code-driven BT with a **reactive priority `BTSelector`** that re-evaluates from root every tick — allowing higher-priority branches (self-preservation, player support) to interrupt mid-execution. Key nodes:

| Node | Role |
|---|---|
| `BTSelector` | Reactive priority — re-evaluates root each tick |
| `BTSequence` | Run all children or fail — commits to current step |
| `BTCondition` | Gate a subtree behind a predicate |
| `BTAction` | Leaf node, `Func<BTContext, BTStatus>` |
| `BTNode_UtilityDispatch` | Routes execution to whichever subtree the Utility Scorer selected |

`BTContext` is the Blackboard equivalent — passed through every tick, holds target references, cover points, and the `SelectedAction` key written by the Utility Evaluator.

### Utility AI Scorer
Teammate AI decision-making uses a weighted Utility Scoring system rather than a rigid priority queue. Every 0.25s (independent of BT tick rate), `UtilityEvaluator` scores six candidate actions and writes the winner to `BTContext`. The BT reads this key and dispatches to the matching subtree — clean separation of decision layer and execution layer.

```
[Utility] RookAI — Selected: Attack (85.0)
  Attack:       85.0 ✓
  ShoulderBash: 10.0   ← on cooldown, range modifier applied
  Flashbang:    0.0    ← on cooldown
  Flank:        65.0
  Cover:        40.0
  Reposition:   10.0
```

| Action | Base | Key Modifiers |
|---|---|---|
| `AttackEnemy` | 50 | +20 if enemy targets player · +15 if LOS · -30 if low HP |
| `TakeCover` | 30 | +40 if taking damage · -20 if already in cover |
| `HealAlly` | 0 | +80 if ally < 25% HP and heal ready · +20 per extra injured |
| `FlankEnemy` | 20 | +30 if route available · +15 if HP > 60% · -40 if Support/Medic |
| `UseAbility` | 40 | Role-specific context modifier (e.g. bash only scores high in bash range) |
| `Reposition` | 10 | +25 if same cover > 8s · +20 if not moving and not under fire |

### Threat Scoring System
All AI — teammates and enemies — select targets using a weighted `ThreatScore` evaluated every 0.3s:

```
ThreatScore = (DamageDealt × 2.0)
            + DistanceWeight           // (1 - dist/maxRange) × 100
            + PlayerPriorityBonus      // +50 if target is the player
            + LowHPModifier            // +30 if target has State.LowHP tag
            + TargetingPenalty         // -40 if 2+ allies already targeting
```

### AI State Machine
Two-layer architecture: high-level `AIStateMachine` (6 states) + `BehaviourTree` (execution within each state). State changes are event-driven via `GameplayTag` delegates — no polling. Each state sets a corresponding `AIState.X` tag that BT decorator conditions check. State transitions broadcast events consumed by the Combat Director and Telemetry system.

```
Idle → Engaging → Flanking → Retreating → Supporting → Downed
```

### TeamManager
Singleton registry for all six match characters. Exposes typed queries any system can call without actor references:

```csharp
TeamManager.Instance.GetLowestHPAlly(Team.Blue);
TeamManager.Instance.GetAliveEnemies(Team.Red);
TeamManager.Instance.GetTargetingCount(target, attackingTeam);
```

Syncs `GameplayTag` team tags (`Team.Blue` / `Team.Red`) on registration, ensuring tag-based team checks (`IsEnemy`) and subsystem team data stay consistent.

### Rook — Implemented Ability Kit
Full ability kit implemented end-to-end through the custom ability system:

- **Shoulder Bash (Q)** — Dash 4m forward, stagger enemies in 2.5m radius for 1s. Applies `GE_Rook_Stagger` (grants `Status.Staggered` tag, blocks all AI BT processing). AI uses this as a gap-closer when target is in bash range but outside attack range.
- **Flashbang (E)** — Camera-aimed throw, 0.75s fuse, blinds enemies in 5m radius for 2s. Applies `GE_Rook_Blind` (grants `Status.Blinded` tag, causes `BTTask_FindTarget` to return `Failure`). 
- **Rage Mode (Passive)** — `RageModePassive` subscribes to `State.LowHP` tag via delegate. No polling. On tag addition, applies a `Multiply` modifier to `AttackDamage` (`×1.3`). Reverts on tag removal. Existing attack path picks up the buff automatically — no special casing in the attack logic.

---

## Architecture

```
Assets/_Project/
├── AbilitySystem/
│   ├── Core/               GameplayAttribute, AttributeSet, AbilitySystemComponent
│   ├── Effects/            GameplayEffect (Instant / Duration / Infinite)
│   ├── Abilities/          GameplayAbility base + per-role concrete classes
│   │   └── Rook/           GA_Rook_ShoulderBash, GA_Rook_Flashbang, RageModePassive
│   └── Tags/               GameplayTag, GameplayTagContainer, GameplayTags (definitions)
├── AI/
│   ├── BehaviourTree/      Core nodes + BTNode_UtilityDispatch + BTContext
│   ├── StateMachine/       AIStateMachine (6 states, tag-synced)
│   ├── Controllers/        Per-role AI MonoBehaviours (AssaultAI, ...)
│   └── UtilityScorer/      UtilityEvaluator, ScoredAction, CommonScoringFunctions
├── Characters/
│   ├── CharacterBase       Damage pipeline, armour absorption, death, LowHP tag
│   ├── PlayerCharacter     Input routing, sprint, roll, ability dispatch
│   ├── AICharacterBase     NavMeshAgent movement, LOS, targeting, cover tracking
│   ├── CameraController    Cinemachine OrbitalFollow, mouse-driven yaw/pitch
│   └── PlayerShooter       Raycast fire, team check, armour absorption
├── Systems/
│   ├── TeamManager         Character registry, team queries, elimination, win detection
│   ├── MatchStateManager   Idle/Deployment/Combat/Resolution lifecycle
│   └── MatchBootstrapper   Scene-level wiring, no FindObjectOfType in production
└── UI/                     All UI Toolkit — CrosshairUI, AbilityCooldownUI,
                            PlayerHUD, TeamHUD, EnemyTargetHUD, KillFeedUI
```

---

## Packages Used

| Package | Purpose |
|---|---|
| `com.unity.inputsystem` | New Input System — `VGInputActions` with C# class generation |
| `com.unity.ai.navigation` | NavMesh surface baking + `NavMeshAgent` for AI movement |
| `com.unity.cinemachine` | Third-person camera rig (OrbitalFollow) |
| `com.unity.nuget.newtonsoft-json` | Telemetry JSON output |

**No third-party gameplay packages.** All ability, AI, tag, and team systems are custom-built.

---

## Planned Systems

| System | Description |
|---|---|
| Remaining AI Roles | SupportAI (Vance), SniperAI (Kira), BreacrherAI (Domino), MedicAI (Echo), SaboteurAI (Sable) |
| Spatial Query System | Unity equivalent of EQS — scored point sampling for cover, flank routing, high ground |
| Combat Director | Runtime aggression/pacing manager inspired by Left 4 Dead's AI Director |
| Adaptive AI | Session-persistent player pattern tracking with per-match adjustment rules |
| Telemetry | Match data logger + in-editor visualiser (Newtonsoft Json) |
| Ping System | Player-to-AI tactical command events (Enemy/Position/Danger ping) |
| Full 3v3 | Two AI teammates + three enemy AI, composition auto-assignment |

---

## Design Document

The full GDD (v2.0) is included in the repository root: [`VanguardProtocol_GDD_v2.docx`](./VanguardProtocol_GDD_v2.docx)

It covers match structure, character roles, full ability designs, AI architecture, advanced systems (Threat Scoring, Combat Director, Adaptive AI, Utility AI), and current build state tracking.

---

## Project Context

This is a solo portfolio project. The goal is to demonstrate the kind of systems thinking and implementation depth expected of a junior-to-mid gameplay engineer — specifically:

- Understanding **why** systems like GAS are designed the way they are, not just how to use them
- Building **event-driven, data-driven** architecture that scales cleanly
- Making AI that exhibits **emergent behaviour** through composable systems rather than scripted routines
- Writing code that is **readable and justifiable** at every layer

---

*Unity 2022.3.X LTS · Universal Render Pipeline · C# · Active development*
