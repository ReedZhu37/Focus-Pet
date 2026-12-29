namespace FocusPet.Core;

/// <summary>Read-only projection of committed timer state for platform notification delivery.
/// It does not persist state, finalize a session, or grant any reward.</summary>
public sealed record FocusReminderPlan(Guid SessionId, long RemainingMilliseconds)
{
    public static FocusReminderPlan? From(FocusView view, long? freshRemainingMilliseconds = null)
    {
        if (view.Profile.ActiveSession is not { Paused: false } active) return null;
        long remaining = freshRemainingMilliseconds ?? view.RemainingMilliseconds;
        return remaining > 0 && remaining <= active.DurationMilliseconds
            ? new FocusReminderPlan(active.SessionId, remaining) : null;
    }
}
