using VanguardProtocol.AbilitySystem;
using VanguardProtocol.Characters;

namespace VanguardProtocol.Combat
{
    /// <summary>
    /// Status-driven damage rules. Every character registers these once; buffs and debuffs then
    /// change damage simply by granting or removing a tag. No ability needs to know about another.
    /// </summary>
    public static class CombatRules
    {
        public const float FortifiedDamageTaken = 0.9f;  // Vance: Overwatch Aura (-10% damage taken)
        public const float StimmedDamageDealt = 1.2f;    // Echo: Combat Stim
        public const float CommandedDamageDealt = 1.15f; // Tactician aura (+15% ATK)
        public const float StationaryDamageDealt = 1.5f; // Kira: Overwatch Mode
        public const float OpportunistDamageDealt = 2f;  // Sable: first shot out of stealth

        public static void Register(CharacterBase character)
        {
            character.AddOutgoingDamageModifier(Outgoing);
            character.AddIncomingDamageModifier(Incoming);
        }

        private static float Outgoing(float amount, CharacterBase source, CharacterBase target)
        {
            var tags = source.Tags;
            if (tags.HasTag(GameplayTags.Status_Stimmed)) amount *= StimmedDamageDealt;
            if (tags.HasTag(GameplayTags.Status_Commanded)) amount *= CommandedDamageDealt;
            if (tags.HasTag(GameplayTags.Role_Sniper) && tags.HasTag(GameplayTags.State_Stationary)) amount *= StationaryDamageDealt;

            // Sable: attacking out of stealth, or the first hit after stealth expires, deals 2x
            if (tags.HasTag(GameplayTags.Status_Invisible) || tags.HasTag(GameplayTags.Status_Opportunist))
            {
                amount *= OpportunistDamageDealt;
                tags.RemoveTag(GameplayTags.Status_Opportunist); // consumed by this hit
            }
            return amount;
        }

        private static float Incoming(float amount, CharacterBase source, CharacterBase target)
        {
            if (target.Tags.HasTag(GameplayTags.Status_Fortified)) amount *= FortifiedDamageTaken;
            return amount;
        }
    }
}
