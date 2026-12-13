using System;

namespace GK2.Honey
{
    /// <summary>Shared, pause-aware timer and strict percentage policy, independent of Unity.</summary>
    internal sealed class DemandCycle
    {
        float remaining;
        /// <summary>True on first load and after the full active-play interval.</summary>
        internal bool Due { get { return remaining <= 0f; } }
        /// <summary>Reset for a new world without retaining the previous world's deadline.</summary>
        internal void Reset() { remaining = 0f; }
        /// <summary>Start the interval even if no hive or stock demand was found.</summary>
        internal void Begin(float seconds) { remaining = Math.Max(1f, seconds); }
        /// <summary>Consume only a valid positive elapsed time supplied by the game adapter.</summary>
        internal void Advance(float seconds)
        {
            if (seconds > 0f && !Single.IsInfinity(seconds) && !Single.IsNaN(seconds))
                remaining = Math.Max(0f, remaining - seconds);
        }
        /// <summary>Exact threshold: at 50 percent no new batch starts; zero cap is STOP.</summary>
        internal static bool Below(long current, int cap, int percent)
        {
            percent = Math.Max(1, Math.Min(100, percent));
            return cap > 0 && current >= 0 && current < cap && current * 100L < (long)cap * percent;
        }
    }
}
