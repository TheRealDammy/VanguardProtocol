# Vanguard Protocol

> **3v3 third-person tactical shooter · Unity 6 (6000.1) · URP**
> A gameplay engineering portfolio project. Every gameplay system is written from scratch in C#: no third-party gameplay packages.

```
Player (1) + AI teammates (2)  vs  AI enemies (3)
3–5 minute matches · no respawn · elimination or timeout
```

The project re-implements the *ideas* behind Unreal's Gameplay Ability System, Behaviour Trees + EQS and Left 4 Dead's AI Director natively in Unity, and wires them together through Gameplay Tags and Gameplay Events so that no system needs a hard reference to another.

---

## Quick start

1. Open the project in **Unity 6000.1** (URP).
2. Menu **Vanguard Protocol → Build Test Arena**. This generates `Assets/Scenes/TestArena.unity` (greybox of the GDD map, every match system, the player rig and HUD) and adds it to Build Settings.
3. Press Play. Pick an operator and a difficulty, then **Deploy**.
4. After the match, **Vanguard Protocol → Telemetry Viewer** shows what every AI decided and why.

| Input | Action |
|---|---|
| WASD / Mouse | Move / look |
| LMB / RMB | Fire / aim down sights |
| Q / E | Ability 1 / Ability 2 |
| Space | Roll |
| Shift | Sprint |
| MMB | Ping (enemy under crosshair → focus it · elsewhere → move there · double-tap → "help me") |

---

## The roster

All six characters are fully playable and fully AI-controlled. Roles are data (`RoleCatalog`), so the player, teammates and enemies all use the same kits.

| Operator | Role | Weapon | Q | E | Passive |
|---|---|---|---|---|---|
| Rook | Assault | SMG | Shoulder Bash: dash + stagger | Flashbang: blind in 5m | Rage Mode: +30% damage below 30% HP |
| Vance | Support | Assault Rifle | Suppressive Cover: deployable destructible shield | Field Kit: AoE heal | Overwatch Aura: allies within 12m take 10% less damage |
| Kira | Sniper | Sniper Rifle | Spotter: mark + share vision | Kill Shot: charged penetrating shot | Overwatch Mode: +50% damage after holding still for 2s |
| Domino | Breacher | LMG | Suppression Fire: slows enemies | Breaching Charge: destroys cover | Armour Plating: +50 armour |
| Echo | Medic | Carbine | Emergency Protocol: burst team heal | Combat Stim: buff an ally | Triage: automatic 15 HP heal the first time each ally drops below 20% |
| Sable | Saboteur | Silenced Rifle | Ghost Step: brief invisibility (also on roll) | Neural Disruptor: disables abilities 5s | Opportunist: 2x damage on the first hit out of stealth |

**Composition (GDD 3.2/3.3).** `TeamComposer` guarantees frontline / utility / overwatch coverage around the player's pick. Enemies mirror the player team on Normal, run two damage dealers + a sniper on Hard, and on Elite field a curated squad led by a special AI (Hunter, Tactician or Ghost).

---

## Systems

### Ability system (GAS-style)
- **`GameplayAbility`**: ScriptableObject, cloned per character at grant time so cooldowns are never shared. Abilities configure themselves in code (`Configure` / `BuildDefaultEffects`) and can still be overridden by authored assets. Type tags (`AbilityType.Heal`, `.Defensive`, ...) let the AI reason about *kinds* of abilities instead of specific ones.
- **`GameplayEffect`**: Instant / Duration / Infinite with periodic ticks. Duration effects record the exact deltas they applied and revert them on expiry; re-applying refreshes instead of stacking.
- **`AbilitySystemComponent`**: grants, slots (Q/E), activation gating by tags (staggered, dead, ability-disabled), and a **Gameplay Event channel** (`HandleGameplayEvent` / `OnGameplayEvent`) used for pings, focus fire, retreat calls and Director updates.
- **`CombatRules`**: central damage modifiers driven purely by status tags (Marked, Fortified, Invisible opener, Stimmed ...).

### Gameplay Tags
Hash-based `GameplayTag` struct, hierarchical matching, and a `GameplayTagContainer` with add/remove delegates. Every state (`State.InCover`, `Status.Blinded`, `Role.Sniper`) is a tag, and every tag change is an event.

### AI: three layers
```
Perception ─┐
            ├─► UtilityEvaluator (what to do, every 0.25s) ─► BehaviourTree (how to do it, every tick)
ThreatScorer┘                                                    └─ AIStateMachine (mode, tag-synced)
```
- **Behaviour Tree**: code-built, reactive priority root shared by every role: stagger → deployment → self-preservation (latched retreat) → pings → support → utility-dispatched combat → search → advance.
- **Utility AI**: each `RoleAIController` registers scored actions (Attack, Take Cover, Flank, Reposition, Heal Ally + its two abilities). A commitment bonus stops flip-flopping. The winning action ID dispatches to its BT subtree.
- **Six role controllers** (`AssaultAI`, `SupportAI`, `SniperAI`, `BreacherAI`, `MedicAI`, `SaboteurAI`) only add biases and ability scoring on top of `RoleAIController`: e.g. Rook ignores the low-HP retreat (Rage Mode), Kira holds high ground and falls back inside 15m, Domino suppresses whoever has the highest AttackDamage, Echo polls team HP every 0.5s and breaks off to heal, Sable Ghost Steps before engaging and re-stealths after kills.
- **Perception**: sight cone + peripheral band, stealth detection range, hearing (weapon noise), damage awareness, memory, and team-shared sightings via Gameplay Events.
- **Threat scoring** (GDD 8.1): damage dealt × 2, distance, player priority, low-HP bonus, over-targeting penalty, Marked bonus, target stickiness.
- **Spatial queries** (EQS equivalent): scored NavMesh sampling for cover, flank points, high ground, heal positions and advance points. Every query is published for telemetry.

### Team play
- **Focus fire** (Red team): AI announce targets; teammates comply with a probability, forced by the Tactician.
- **Flank coordination**: if two enemies share a lane, one re-routes.
- **Pings**: the player's only command channel. Teammates react through the same Gameplay Event handler the AI use with each other.

### Combat Director (GDD 8.6)
Moves four parameters only (aggression, coordination radius, ability frequency, retreat threshold) and announces changes as a Gameplay Event. Rules: pressure release when the player drops below 30% HP, aggression spike after a quick double kill, final push after 4 minutes. Aggression is sampled every second for telemetry.

### Adaptive AI (GDD 8.5)
`MatchPatternRecorder` writes a record per match (first kill's role, favourite zone, ability usage, survival time, result) into a session-persistent tracker. Next match the enemy adapts: the sniper relocates every 20s if you keep killing it first, one enemy pre-positions in your favourite zone, disruption is deprioritised if you rarely use abilities, initial aggression drops if you die fast, coordination widens on a win streak. The results screen tells you which rules triggered.

### Telemetry
`TelemetryRecorder` is a pure listener: target switches, spatial queries, utility decisions, AI state changes, abilities, kills, focus fire, pings, Director changes, a positional heatmap and zone time, written as JSON to `persistentDataPath/Telemetry`. The **Telemetry Viewer** editor window shows the summary, a filterable timeline, the Director aggression curve, per-team heatmaps and each AI's decision distribution.

---

## Architecture

```
Assets/_Project/
├── AbilitySystem/   Core (ASC, attributes), Effects, Tags, Abilities/<Operator>/ (GA_*, passives), RoleAbilityKit
├── AI/
│   ├── BehaviourTrees/   nodes, BTContext (blackboard), common root, tasks
│   ├── Controllers/      RoleAIController + six role controllers
│   ├── UtilityScorer/    UtilityEvaluator, ScoredAction, scoring functions
│   ├── Perception/       PerceptionComponent
│   ├── SpatialQuery/     SpatialQuery (EQS equivalent)
│   ├── Director/         CombatDirector, SessionPatternTracker, MatchPatternRecorder
│   └── StateMachine/     AIStateMachine
├── Characters/      CharacterBase (damage pipeline), PlayerCharacter, AICharacterBase, RoleCatalog
├── Combat/          WeaponProfile/Component, CoverObject, CombatRules, ThreatScorer, visuals
├── Systems/         TeamManager, MatchStateManager, MatchBootstrapper, Match/ (composition, factory),
│                    PingSystem/, Telemetry/, ZoneVolume, ArenaNavMeshBaker
├── UI/              UI Toolkit HUD, kill feed, match setup / results
└── Editor/          ArenaBuilder, TelemetryViewerWindow
```

Design rules the code follows:
- **Tags over enums, events over polling.** Systems talk through tag delegates, C# events and Gameplay Events.
- **Composition roots.** `MatchBootstrapper` and `CharacterFactory` are the only places that know about everything; characters are built from data with no prefabs.
- **Observers stay observers.** Telemetry, the pattern recorder and the HUD never change gameplay state.

---

## Packages

| Package | Purpose |
|---|---|
| `com.unity.inputsystem` | Input actions with generated C# class |
| `com.unity.ai.navigation` | NavMesh surface + agents |
| `com.unity.cinemachine` (3.x) | Third-person follow camera |
| `com.unity.nuget.newtonsoft-json` | Telemetry JSON |

---

## Scope

Single-player, offline, no progression, minimal UI (GDD scope). Visuals are greybox: capsules in team colour with a role-coloured visor.

*Solo portfolio project · Unity 6 · URP · C#*
