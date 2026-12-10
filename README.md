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
   Using another scene (e.g. `SampleScene`)? Run **Vanguard Protocol → Upgrade Scene HUD** once to give it the UXML HUD.
4. After the match, **Vanguard Protocol → Telemetry Viewer** shows what every AI decided and why.

| Input | Action |
|---|---|
| WASD / Mouse | Move / look |
| LMB / RMB | Fire / aim down sights |
| Q / E | Ability 1 / Ability 2 |
| R | Reload |
| Space | Roll |
| Shift | Sprint |
| F1 | AI debug overlay (goal / action / plan) |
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

### AI: layered decision making
```
BT reflexes      stagger, deployment, emergency retreat, ping orders           (BTBuilder_Common)
Utility goals    Survive · Eliminate · PinTarget · SupportAlly · Rearm          (priority from the situation)
GOAP planner     A* over Fact.* Gameplay Tags -> cheapest chain of actions       (GoapAgent / GoapPlanner)
BT execution     each action is a BT node: move to position, pop-up fight, flank (RoleAIController.Combat)
```
- **GOAP** (F.E.A.R. style): world state is a set of `Fact.*` Gameplay Tags packed into a `ulong`; actions declare preconditions and effects with a fluent builder, and costs can depend on the *planned* state. That is what lets ability combos emerge instead of being scripted: `Flashbang > Push > AttackInOpen` (Rook), `BreachingCharge > GoToFiringPosition > EngageFromPosition` (Domino vs a dug-in target), `GhostStep > Ambush > AttackInOpen` (Sable), `Reload > EngageFromPosition`, `SuppressiveCover` as the answer to *Survive*.
- **Fast reactions**: the world state is re-sensed every BT tick and any relevant fact flipping (target lost / blinded / reloading, we became exposed, magazine low) triggers an immediate replan. If the new plan starts with the action already running, it just keeps running.
- **Not predictable**: every AI has a personality (fixed per-action cost bias), recently used actions cost more, failed actions are penalised for a few seconds, and the squad **remembers tactics the player punished this match**: die while flanking and flanking gets more expensive for the whole squad for a minute.
- **TacticalMap** (influence map): per team, a NavMesh grid of how exposed each cell is to known enemies (time-sliced line-of-fire checks), plus enemy tracks with velocity for **prediction**. It drives the *Safe* fact, route bending (avoid crossing lines of fire) and *Investigate* (go where the target will be, not where it was). Red cells in the Scene view show it live.
- **Reflexes**: buffs and marks that help any plan (Spotter, Combat Stim, Suppression Fire) fire alongside the plan instead of being plan steps.
- **Cover combat**: `SpatialQuery.FindFiringPosition` scores points for *can shoot from it* and *can hide at it*, then the AI fights with the rhythm the spot allows: **pop-up** behind waist-high cover, **peek** from tall cover, or irregular strafes in the open. Positions expire, are abandoned when a known enemy can see the hiding spot, and long moves are split into cover-to-cover bounds along bent routes.
- **Shooting model** (`AIShooter`): bursts at the weapon's own rate, aim that settles over time, moving / suppression penalties, and a distance-scaled reaction time before the AI can fire.
- **Suppression and reloads**: near misses build `Status.Suppressed`; magazines make reloads a tactical window for both sides.
- **Six role controllers** only add their abilities as planner actions or reflexes and tune costs.
- **Perception**, **Threat scoring** (GDD 8.1) and **Spatial queries** (EQS equivalent) feed all of the above. Every query, plan and action start is published for telemetry.
- **F1 in play** shows every AI's goal, running action, full plan, squad role and danger above its head.

### Team play
- **Squad coordinator**: each second it assigns `Squad.Anchor` (pins the target), `Squad.Flanker` (takes the off-angle, one per target) and `Squad.Pusher` (closes on a target that is reloading, pinned, blinded or low) as Gameplay Tags that bias utility scoring.
- **Bounding overwatch**: in a firefight only one squad member may relocate at a time (move tokens); the others keep firing, and the mover asks for covering fire through `Event.CoverMe`, which turns into suppressive fire on the target's position.
- **Crossfire and spacing**: firing positions are reserved per squad and scored for angle separation from team-mates on the same target.
- **Player pressure**: if the enemy squad knows where the player is but nobody is shooting at them, the best-placed member is ordered onto the player.
- **Callouts**: "Contact!", "Moving!", "Reloading!", "Flanking!", "Cover me!", shown above the speaker, so the coordination is readable.
- **Focus fire** (Red team): AI announce targets; teammates comply with a probability, forced by the Tactician.
- **Formation**: out of contact, Blue teammates escort the player in a wedge and Red advances behind a point man.
- **Pings**: the player's only command channel. Teammates react through the same Gameplay Event handler the AI use with each other.

### Combat Director (GDD 8.6)
Moves four parameters only (aggression, coordination radius, ability frequency, retreat threshold) and announces changes as a Gameplay Event. Rules: pressure release when the player drops below 30% HP, aggression spike after a quick double kill, final push after 4 minutes. Aggression is sampled every second for telemetry.

### Adaptive AI (GDD 8.5)
`MatchPatternRecorder` writes a record per match (first kill's role, favourite zone, ability usage, survival time, result) into a session-persistent tracker. Next match the enemy adapts: the sniper relocates every 20s if you keep killing it first, one enemy pre-positions in your favourite zone, disruption is deprioritised if you rarely use abilities, initial aggression drops if you die fast, coordination widens on a win streak. The results screen tells you which rules triggered.

### HUD (UI Toolkit, UXML + USS)
The whole in-game UI is one layout (`UI/Layouts/HUD.uxml`) styled by one theme (`UI/Theme/Vanguard.uss`, all colours and sizes as USS variables). Controllers only bind to named elements and toggle classes; repeated items are built in code with theme classes, never inline styling. It shows the operator panel with status-effect chips, **squad cards** (each teammate's health and armour, ammo or reload, Q/E readiness, what it is doing right now from its GOAP action, distance and direction), a compass with teammates / spotted enemies / pings, spotted-enemy markers and off-screen edge arrows, weapon and ammo, Q/E cooldowns, match clock with team pips and the Director's mood, kill feed, dynamic crosshair, hit markers, damage numbers, damage direction, low-health and suppression vignettes, teammate nameplates, AI callout bubbles, a red "!" over any enemy that has just acquired you, ping markers, and the setup / deployment / results screens.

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
│   ├── UtilityScorer/    ThreatScorer
│   ├── Perception/       PerceptionComponent
│   ├── SpatialQuery/     SpatialQuery (EQS equivalent)
│   ├── Director/         CombatDirector, SessionPatternTracker, MatchPatternRecorder
│   ├── Planning/         GoapCore (facts, actions, goals, A* planner), GoapAgent
│   ├── Tactics/          TacticalMap (danger influence map, enemy prediction)
│   ├── Squad/            SquadCoordinator (roles, move tokens, reservations, tactic memory), Callouts
│   ├── Combat/           AIShooter (bursts, aim settle, suppressive fire, reloads)
│   └── StateMachine/     AIStateMachine
├── Characters/      CharacterBase (damage pipeline), PlayerCharacter, AICharacterBase, RoleCatalog
├── Combat/          WeaponProfile/Component, CoverObject, CombatRules, ThreatScorer, visuals
├── Systems/         TeamManager, MatchStateManager, MatchBootstrapper, Match/ (composition, factory),
│                    PingSystem/, Telemetry/, ZoneVolume, ArenaNavMeshBaker
├── UI/              Layouts/HUD.uxml, Theme/Vanguard.uss, one controller per HUD region
└── Editor/          ArenaBuilder (+ Upgrade Scene HUD), TelemetryViewerWindow, GoapPlannerSelfTest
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
