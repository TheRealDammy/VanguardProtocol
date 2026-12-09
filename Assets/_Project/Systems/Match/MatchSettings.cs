using VanguardProtocol.Characters;

namespace VanguardProtocol.Systems
{
    public enum MatchDifficulty
    {
        Normal, // enemies mirror the player team (GDD 3.3)
        Hard,   // two damage dealers + sniper
        Elite   // curated composition with one special AI
    }

    /// <summary>
    /// Pre-match choices. Static so they survive the scene reload used for replay; the scene is
    /// reloaded after every change so the player character is configured before it wakes up.
    /// </summary>
    public static class MatchSettings
    {
        public static CharacterRole PlayerRole { get; set; } = CharacterRole.Assault;
        public static MatchDifficulty Difficulty { get; set; } = MatchDifficulty.Normal;

        /// <summary>False until the player has confirmed a loadout this session.</summary>
        public static bool HasChosen { get; set; }

        /// <summary>0 = new random composition each match; anything else is reproducible.</summary>
        public static int Seed { get; set; }
    }
}
