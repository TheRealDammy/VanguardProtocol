using System;
using System.Collections.Generic;
using UnityEngine;
using VanguardProtocol.Characters;

namespace VanguardProtocol.AI.Squads
{
    public enum CalloutType
    {
        Contact,      // first sighting
        Moving,       // bounding to a new position
        CoverMe,      // asking the squad for suppressive fire
        Reloading,
        Flanking,
        Pushing,
        Suppressing,
        TakingFire,
        Flanked,      // "they're behind us"
        ManDown,
        TargetDown,
        LostContact
    }

    /// <summary>
    /// Squad voice lines. The AI already coordinates through SquadCoordinator and Gameplay Events;
    /// callouts make that coordination readable to the player (UI speech bubbles, later audio).
    /// Each speaker/type pair has a cooldown so the squad never spams.
    /// </summary>
    public static class Callouts
    {
        /// <summary>(speaker, type, line).</summary>
        public static event Action<CharacterBase, CalloutType, string> OnCallout;

        private static readonly Dictionary<(int, CalloutType), float> NextAllowed = new Dictionary<(int, CalloutType), float>();
        private static readonly Dictionary<CalloutType, string[]> Lines = new Dictionary<CalloutType, string[]>
        {
            { CalloutType.Contact, new[] { "Contact!", "Eyes on!", "Hostile spotted!" } },
            { CalloutType.Moving, new[] { "Moving!", "Changing position!", "Bounding!" } },
            { CalloutType.CoverMe, new[] { "Cover me!", "Keep them down!" } },
            { CalloutType.Reloading, new[] { "Reloading!", "Changing mag!" } },
            { CalloutType.Flanking, new[] { "Flanking!", "Going around!", "Taking the side!" } },
            { CalloutType.Pushing, new[] { "Pushing!", "They're weak, push!", "Moving in!" } },
            { CalloutType.Suppressing, new[] { "Suppressing!", "Pinning them!" } },
            { CalloutType.TakingFire, new[] { "Taking fire!", "I'm hit!" } },
            { CalloutType.Flanked, new[] { "They're flanking!", "Behind us!" } },
            { CalloutType.ManDown, new[] { "Man down!", "We lost one!" } },
            { CalloutType.TargetDown, new[] { "Target down!", "Got one!" } },
            { CalloutType.LostContact, new[] { "Lost them.", "Where'd they go?" } }
        };

        private static readonly Dictionary<CalloutType, float> Cooldowns = new Dictionary<CalloutType, float>
        {
            { CalloutType.Contact, 12f }, { CalloutType.Moving, 6f }, { CalloutType.CoverMe, 8f },
            { CalloutType.Reloading, 6f }, { CalloutType.Flanking, 10f }, { CalloutType.Pushing, 10f },
            { CalloutType.Suppressing, 10f }, { CalloutType.TakingFire, 8f }, { CalloutType.Flanked, 10f },
            { CalloutType.ManDown, 3f }, { CalloutType.TargetDown, 3f }, { CalloutType.LostContact, 12f }
        };

        /// <summary>Global spacing so two squad-mates don't talk over each other.</summary>
        private const float GlobalGap = 0.7f;
        private static float _nextGlobal;

        public static bool Say(CharacterBase speaker, CalloutType type)
        {
            if (speaker == null || !speaker.IsAlive) return false;
            float now = Time.time;
            if (now < _nextGlobal && type != CalloutType.ManDown) return false;

            var key = (speaker.GetInstanceID(), type);
            if (NextAllowed.TryGetValue(key, out float next) && now < next) return false;

            NextAllowed[key] = now + Cooldowns[type];
            _nextGlobal = now + GlobalGap;

            var options = Lines[type];
            OnCallout?.Invoke(speaker, type, options[UnityEngine.Random.Range(0, options.Length)]);
            return true;
        }

        /// <summary>Clear cooldowns between matches (static state survives the scene reload).</summary>
        public static void Reset()
        {
            NextAllowed.Clear();
            _nextGlobal = 0f;
        }
    }
}
