using System;

namespace DesktopWidgets.Core
{
    // Null Due means there is no work to schedule, including after a manual-only refresh.
    internal sealed class RefreshPolicy
    {
        internal int Interval { get; }
        internal int Failures { get; private set; }
        internal DateTime? LastSuccess { get; private set; }
        private DateTime? lastAttempt;

        internal RefreshPolicy(int seconds) { Interval = seconds; }

        internal void Finish(DateTime utc, bool success)
        {
            lastAttempt = utc;
            Failures = success ? 0 : Math.Min(8, Failures + 1);
            if (success) LastSuccess = utc;
        }

        internal DateTime? Due(bool battery)
        {
            if (!lastAttempt.HasValue || Interval == 0) return null;
            long seconds = Interval * (battery ? 3L : 1L);
            if (Failures > 0)
                seconds = Math.Max(seconds, Math.Min(86400L, Math.Max(30, seconds) * (1 << Failures)));
            return lastAttempt.Value.AddSeconds(seconds);
        }
    }
}
