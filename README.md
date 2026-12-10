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
- **Utility AI**: each `RoleAIController` registers scored actions (Fight, Take Cover, Flank, Push, Suppress, Heal Ally + its two abilities). A commitment bonus stops flip-flopping. The winning action ID dispatches to its BT subtree.
- **Cover combat**: the AI never fights from wherever it happens to stand. `SpatialQuery.FindFiringPosition` scores points for *can shoot from it* and *can hide at it*, then the AI fights with the rhythm the spot allows: **pop-up** behind waist-high cover (crouch, stand and burst, crouch, reload while down), **peek** from tall cover (side-step out, burst, back), or short irregular strafes in the open. Positions expire, are abandoned the moment a known enemy can see the hiding spot ("They're flanking!"), and long moves are split into cover-to-cover bounds along bent routes.
- **Shooting model** (`AIShooter`): behaviour states an intent, the shooter fires bursts at the weapon's own rate. Aim settles over time on a target that stays visible, moving and being suppressed hurt accuracy, and a distance-scaled reaction time means the AI must actually *see* you for a moment before it can fire.
- **Suppression and reloads**: bullets passing near a character build suppression (`Status.Suppressed`: worse aim, wants cover). Magazines make reloads a tactical window for both sides.
- **Six role controllers** (`AssaultAI`, `SupportAI`, `SniperAI`, `BreacherAI`, `MedicAI`, `SaboteurAI`) only add biases and ability scoring on top of `RoleAIController`: e.g. Rook ignores the low-HP retreat (Rage Mode), Kira holds high ground and falls back inside 15m, Domino suppresses whoever has the highest AttackDamage, Echo polls team HP every 0.5s and breaks off to heal, Sable Ghost Steps before engaging and re-stealths after kills.
- **Perception**: sight cone + peripheral band, stealth detection range, hearing (weapon noise), damage awareness, memory, and team-shared sightings via Gameplay Events.
- **Threat scoring** (GDD 8.1): damage dealt × 2, distance, player priority, low-HP bonus, over-targeting penalty, Marked bonus, target stickiness.
- **Spatial queries** (EQS equivalent): scored NavMesh sampling for cover, flank points, high ground, heal positions and advance points. Every query is published for telemetry.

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
The whole in-game UI is one layout (`UI/Layouts/HUD.uxml`) styled by one theme (`UI/Theme/Vanguard.uss`, all colours and sizes as USS variables). Controllers only bind to named elements and toggle classes; repeated items are built in code with theme classes, never inline styling. It shows the operator panel, squad status (reloading / pinned / flanking...), weapon and ammo, Q/E cooldowns, match clock with team pips and the Director's mood, kill feed, dynamic crosshair, hit markers, damage numbers, damage direction, low-health and suppression vignettes, teammate nameplates, AI callout bubbles, a red "!" over any enemy that has just acquired you, ping markers, and the setup / deployment / results screens.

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
│   ├── Squad/            SquadCoordinator (roles, move tokens, reservations), Callouts
│   ├── Combat/           AIShooter (bursts, aim settle, suppressive fire, reloads)
│   └── StateMachine/     AIStateMachine
├── Characters/      CharacterBase (damage pipeline), PlayerCharacter, AICharacterBase, RoleCatalog
├── Combat/          WeaponProfile/Component, CoverObject, CombatRules, ThreatScorer, visuals
├── Systems/         TeamManager, MatchStateManager, MatchBootstrapper, Match/ (composition, factory),
│                    PingSystem/, Telemetry/, ZoneVolume, ArenaNavMeshBaker
├── UI/              Layouts/HUD.uxml, Theme/Vanguard.uss, one controller per HUD region
└── Editor/          ArenaBuilder (+ Upgrade Scene HUD), TelemetryViewerWindow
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
