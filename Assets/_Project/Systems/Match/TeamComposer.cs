using System;
using System.Collections.Generic;
using System.Linq;
using VanguardProtocol.Characters;

namespace VanguardProtocol.Systems
{
    /// <summary>One AI to spawn: its role and, for Elite enemies, a special behaviour profile.</summary>
    public struct SpawnSlot
    {
        public CharacterRole role;
        public string specialProfile; // matches AI SpecialAIProfile names; null for none

        public SpawnSlot(CharacterRole role, string specialProfile = null)
        {
            this.role = role;
            this.specialProfile = specialProfile;
        }

        public override string ToString() => specialProfile == null ? role.ToString() : $"{role} ({specialProfile})";
    }

    /// <summary>
    /// Team composition rules (GDD 3.2 / 3.3). Pure functions over RoleCatalog so they can be
    /// unit tested and logged; the spawner only executes the result.
    /// </summary>
    public static class TeamComposer
    {
        private static readonly CharacterRole[] Frontline = { CharacterRole.Assault, CharacterRole.Breacher };
        private static readonly CharacterRole[] Utility = { CharacterRole.Support, CharacterRole.Medic, CharacterRole.Saboteur };

        /// <summary>
        /// Two AI teammates that complete the frontline / utility / overwatch triangle around the
        /// player's role. Frontline player -> utility + sniper. Utility player -> two damage
        /// dealers (frontline + sniper). Sniper player -> frontline + utility.
        /// </summary>
        public static List<SpawnSlot> BuildPlayerTeammates(CharacterRole playerRole, Random rng)
        {
            var mates = new List<SpawnSlot>();
            switch (RoleCatalog.FunctionOf(playerRole))
            {
                case RoleFunction.Frontline:
                    mates.Add(new SpawnSlot(Pick(Utility, rng)));
                    mates.Add(new SpawnSlot(CharacterRole.Sniper));
                    break;
                case RoleFunction.Utility:
                    mates.Add(new SpawnSlot(Pick(Frontline, rng)));
                    mates.Add(new SpawnSlot(CharacterRole.Sniper));
                    break;
                default: // Overwatch
                    mates.Add(new SpawnSlot(Pick(Frontline, rng)));
                    mates.Add(new SpawnSlot(Pick(Utility, rng)));
                    break;
            }
            return mates;
        }

        /// <summary>Enemy team by difficulty (GDD 3.3).</summary>
        public static List<SpawnSlot> BuildEnemyTeam(MatchDifficulty difficulty, CharacterRole playerRole,
                                                     IReadOnlyList<SpawnSlot> playerTeammates, Random rng)
        {
            switch (difficulty)
            {
                case MatchDifficulty.Hard:
                    // Aggressive: two damage dealers and a sniper
                    return new List<SpawnSlot>
                    {
                        new SpawnSlot(CharacterRole.Assault),
                        new SpawnSlot(CharacterRole.Breacher),
                        new SpawnSlot(CharacterRole.Sniper)
                    };

                case MatchDifficulty.Elite:
                    // Curated: one special AI, sustain, and overwatch
                    switch (rng.Next(3))
                    {
                        case 0: // The Hunter leads a sustained push
                            return new List<SpawnSlot>
                            {
                                new SpawnSlot(CharacterRole.Assault, "Hunter"),
                                new SpawnSlot(CharacterRole.Medic),
                                new SpawnSlot(CharacterRole.Sniper)
                            };
                        case 1: // The Tactician coordinates two damage dealers
                            return new List<SpawnSlot>
                            {
                                new SpawnSlot(CharacterRole.Support, "Tactician"),
                                new SpawnSlot(CharacterRole.Breacher),
                                new SpawnSlot(CharacterRole.Sniper)
                            };
                        default: // The Ghost hunts while the others hold
                            return new List<SpawnSlot>
                            {
                                new SpawnSlot(CharacterRole.Saboteur, "Ghost"),
                                new SpawnSlot(CharacterRole.Breacher),
                                new SpawnSlot(CharacterRole.Sniper)
                            };
                    }

                default:
                    // Normal: mirror the player team
                    var mirror = new List<SpawnSlot> { new SpawnSlot(playerRole) };
                    mirror.AddRange(playerTeammates.Select(s => new SpawnSlot(s.role)));
                    return mirror;
            }
        }

        public static Random CreateRandom(int seed) => seed != 0 ? new Random(seed) : new Random();

        private static CharacterRole Pick(CharacterRole[] options, Random rng) => options[rng.Next(options.Length)];
    }
}
