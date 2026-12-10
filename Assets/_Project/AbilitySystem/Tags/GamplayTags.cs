namespace VanguardProtocol.AbilitySystem
{
    /// <summary>
    /// Single source of truth for every tag in the project. Code references these constants;
    /// nothing builds tag strings at call sites.
    /// </summary>
    public static class GameplayTags
    {
        // -- AI States --
        public static readonly GameplayTag AIState_Idle = new GameplayTag("AIState.Idle");
        public static readonly GameplayTag AIState_Engaging = new GameplayTag("AIState.Engaging");
        public static readonly GameplayTag AIState_Retreating = new GameplayTag("AIState.Retreating");
        public static readonly GameplayTag AIState_Supporting = new GameplayTag("AIState.Supporting");
        public static readonly GameplayTag AIState_Flanking = new GameplayTag("AIState.Flanking");
        public static readonly GameplayTag AIState_Downed = new GameplayTag("AIState.Downed");

        // -- Character States --
        public static readonly GameplayTag State_InCombat = new GameplayTag("State.InCombat");
        public static readonly GameplayTag State_LowHealth = new GameplayTag("State.LowHealth");
        public static readonly GameplayTag State_Stationary = new GameplayTag("State.Stationary");
        public static readonly GameplayTag State_Downed = new GameplayTag("State.Downed");
        public static readonly GameplayTag State_Regenerating = new GameplayTag("State.Regenerating");
        public static readonly GameplayTag State_Rolling = new GameplayTag("State.Rolling");
        public static readonly GameplayTag State_InCover = new GameplayTag("State.InCover");
        public static readonly GameplayTag State_Charging = new GameplayTag("State.Charging");
        public static readonly GameplayTag State_Crouched = new GameplayTag("State.Crouched");     // low profile behind cover
        public static readonly GameplayTag State_Reloading = new GameplayTag("State.Reloading");

        // -- Roles --
        public static readonly GameplayTag Role_Assault = new GameplayTag("Role.Assault");
        public static readonly GameplayTag Role_Support = new GameplayTag("Role.Support");
        public static readonly GameplayTag Role_Sniper = new GameplayTag("Role.Sniper");
        public static readonly GameplayTag Role_Breacher = new GameplayTag("Role.Breacher");
        public static readonly GameplayTag Role_Medic = new GameplayTag("Role.Medic");
        public static readonly GameplayTag Role_Saboteur = new GameplayTag("Role.Saboteur");

        // -- Status Effects --
        public static readonly GameplayTag Status_Slowed = new GameplayTag("Status.Slowed");
        public static readonly GameplayTag Status_Blinded = new GameplayTag("Status.Blinded");
        public static readonly GameplayTag Status_Invisible = new GameplayTag("Status.Invisible");
        public static readonly GameplayTag Status_AbilityDisabled = new GameplayTag("Status.AbilityDisabled");
        public static readonly GameplayTag Status_Staggered = new GameplayTag("Status.Staggered");
        public static readonly GameplayTag Status_Marked = new GameplayTag("Status.Marked");         // Spotter: visible to the whole enemy team
        public static readonly GameplayTag Status_Fortified = new GameplayTag("Status.Fortified");   // Overwatch Aura: -10% damage taken
        public static readonly GameplayTag Status_Stimmed = new GameplayTag("Status.Stimmed");       // Combat Stim: +damage, +speed
        public static readonly GameplayTag Status_Commanded = new GameplayTag("Status.Commanded");   // Tactician aura: +15% ATK
        public static readonly GameplayTag Status_Opportunist = new GameplayTag("Status.Opportunist"); // Next shot after stealth deals 2x
        public static readonly GameplayTag Status_Suppressed = new GameplayTag("Status.Suppressed");   // under sustained fire: worse aim, wants cover

        // -- Squad roles (assigned by SquadCoordinator, read by utility scoring) --
        public static readonly GameplayTag Squad_Anchor = new GameplayTag("Squad.Anchor");   // holds a firing position, pins the target
        public static readonly GameplayTag Squad_Flanker = new GameplayTag("Squad.Flanker"); // takes the off-angle for a crossfire
        public static readonly GameplayTag Squad_Pusher = new GameplayTag("Squad.Pusher");   // closes on a weakened target

        // -- Ability Blocking --
        public static readonly GameplayTag Ability_Blocked = new GameplayTag("Ability.Blocked");
        public static readonly GameplayTag Ability_Active = new GameplayTag("Ability.Active");

        // -- Ability Types (intent queries for AI: "do I have a heal ready?") --
        public static readonly GameplayTag AbilityType_Heal = new GameplayTag("AbilityType.Heal");
        public static readonly GameplayTag AbilityType_Buff = new GameplayTag("AbilityType.Buff");
        public static readonly GameplayTag AbilityType_Defensive = new GameplayTag("AbilityType.Defensive");
        public static readonly GameplayTag AbilityType_Mobility = new GameplayTag("AbilityType.Mobility");
        public static readonly GameplayTag AbilityType_Damage = new GameplayTag("AbilityType.Damage");
        public static readonly GameplayTag AbilityType_CrowdControl = new GameplayTag("AbilityType.CrowdControl");
        public static readonly GameplayTag AbilityType_Detection = new GameplayTag("AbilityType.Detection");
        public static readonly GameplayTag AbilityType_Stealth = new GameplayTag("AbilityType.Stealth");
        public static readonly GameplayTag AbilityType_Utility = new GameplayTag("AbilityType.Utility");

        // -- GOAP world-state facts (AI planning; see GoapFacts) --
        public static readonly GameplayTag Fact_HasTarget = new GameplayTag("Fact.HasTarget");
        public static readonly GameplayTag Fact_TargetVisible = new GameplayTag("Fact.TargetVisible");
        public static readonly GameplayTag Fact_KnowsTargetPosition = new GameplayTag("Fact.KnowsTargetPosition");
        public static readonly GameplayTag Fact_TargetInRange = new GameplayTag("Fact.TargetInRange");
        public static readonly GameplayTag Fact_TargetInCloseRange = new GameplayTag("Fact.TargetInCloseRange");
        public static readonly GameplayTag Fact_TargetExposed = new GameplayTag("Fact.TargetExposed");      // not in cover
        public static readonly GameplayTag Fact_TargetSuppressed = new GameplayTag("Fact.TargetSuppressed");
        public static readonly GameplayTag Fact_TargetDisabled = new GameplayTag("Fact.TargetDisabled");    // blinded or staggered
        public static readonly GameplayTag Fact_TargetMarked = new GameplayTag("Fact.TargetMarked");
        public static readonly GameplayTag Fact_TargetAbilitiesDisabled = new GameplayTag("Fact.TargetAbilitiesDisabled");
        public static readonly GameplayTag Fact_TargetEliminated = new GameplayTag("Fact.TargetEliminated");
        public static readonly GameplayTag Fact_AtFiringPosition = new GameplayTag("Fact.AtFiringPosition");
        public static readonly GameplayTag Fact_HasFlankAngle = new GameplayTag("Fact.HasFlankAngle");
        public static readonly GameplayTag Fact_InCover = new GameplayTag("Fact.InCover");
        public static readonly GameplayTag Fact_Safe = new GameplayTag("Fact.Safe");
        public static readonly GameplayTag Fact_WeaponLoaded = new GameplayTag("Fact.WeaponLoaded");
        public static readonly GameplayTag Fact_Healthy = new GameplayTag("Fact.Healthy");
        public static readonly GameplayTag Fact_Invisible = new GameplayTag("Fact.Invisible");
        public static readonly GameplayTag Fact_AllyNeedsHealing = new GameplayTag("Fact.AllyNeedsHealing");
        public static readonly GameplayTag Fact_AllyHealed = new GameplayTag("Fact.AllyHealed");

        // -- Events (Gameplay Event channel) --
        public static readonly GameplayTag Event_FocusFire = new GameplayTag("Event.FocusFire");
        public static readonly GameplayTag Event_CoverDestroyed = new GameplayTag("Event.CoverDestroyed");
        public static readonly GameplayTag Event_CharacterEliminated = new GameplayTag("Event.CharacterEliminated");
        public static readonly GameplayTag Event_PingEnemy = new GameplayTag("Event.PingEnemy");
        public static readonly GameplayTag Event_PingPosition = new GameplayTag("Event.PingPosition");
        public static readonly GameplayTag Event_PingDanger = new GameplayTag("Event.PingDanger");
        public static readonly GameplayTag Event_EnemySpotted = new GameplayTag("Event.EnemySpotted");
        public static readonly GameplayTag Event_RetreatCalled = new GameplayTag("Event.RetreatCalled");
        public static readonly GameplayTag Event_Reposition = new GameplayTag("Event.Reposition");
        public static readonly GameplayTag Event_DirectorChanged = new GameplayTag("Event.DirectorChanged");
        public static readonly GameplayTag Event_CoverMe = new GameplayTag("Event.CoverMe");       // squad-mate is moving / reloading: suppress its target

        // -- Teams --
        public static readonly GameplayTag Team_Red = new GameplayTag("Team.Red");
        public static readonly GameplayTag Team_Blue = new GameplayTag("Team.Blue");

        // -- Rook (Assault) --
        public static readonly GameplayTag Ability_Rook_ShoulderBash = new GameplayTag("Ability.Rook.ShoulderBash");
        public static readonly GameplayTag Ability_Rook_Flashbang = new GameplayTag("Ability.Rook.Flashbang");

        // -- Vance (Support) --
        public static readonly GameplayTag Ability_Vance_SuppressiveCover = new GameplayTag("Ability.Vance.SuppressiveCover");
        public static readonly GameplayTag Ability_Vance_FieldKit = new GameplayTag("Ability.Vance.FieldKit");

        // -- Kira (Sniper) --
        public static readonly GameplayTag Ability_Kira_Spotter = new GameplayTag("Ability.Kira.Spotter");
        public static readonly GameplayTag Ability_Kira_KillShot = new GameplayTag("Ability.Kira.KillShot");

        // -- Domino (Breacher) --
        public static readonly GameplayTag Ability_Domino_SuppressionFire = new GameplayTag("Ability.Domino.SuppressionFire");
        public static readonly GameplayTag Ability_Domino_BreachingCharge = new GameplayTag("Ability.Domino.BreachingCharge");

        // -- Echo (Medic) --
        public static readonly GameplayTag Ability_Echo_EmergencyProtocol = new GameplayTag("Ability.Echo.EmergencyProtocol");
        public static readonly GameplayTag Ability_Echo_CombatStim = new GameplayTag("Ability.Echo.CombatStim");

        // -- Sable (Saboteur) --
        public static readonly GameplayTag Ability_Sable_GhostStep = new GameplayTag("Ability.Sable.GhostStep");
        public static readonly GameplayTag Ability_Sable_NeuralDisruptor = new GameplayTag("Ability.Sable.NeuralDisruptor");
    }
}
