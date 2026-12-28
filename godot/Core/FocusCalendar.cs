namespace FocusPet.Core;

public record FocusSummary(int TodayMinutes, int LifetimeMinutes, int ClaimedSessions, int Streak, int LongestStreak);
public static class FocusCalendar
{
    public static FocusSummary Summarize(Profile profile, DateTimeOffset now, TimeZoneInfo zone)
    {
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, zone).DateTime);
        var finished = profile.Sessions.Where(s => s.Status != SessionStatus.Running)
            .Select(s => (Session: s, Day: DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(s.EndedAt ?? s.StartedAt, zone).DateTime)))
            .Where(x => x.Day <= today).ToArray();
        var claimed = finished.Where(x => x.Session.Status == SessionStatus.Claimed).ToArray();
        var days = claimed.Select(x => x.Day).Distinct().Order().ToArray();
        int run = 0, longest = 0;
        DateOnly? last = null;
        foreach (var day in days)
        {
            run = last.HasValue && day.DayNumber - last.Value.DayNumber == 1 ? run + 1 : 1;
            longest = Math.Max(run, longest);
            last = day;
        }
        var streak = last.HasValue && today.DayNumber - last.Value.DayNumber <= 1 ? run : 0;
        return new FocusSummary(finished.Where(x => x.Day == today).Sum(x => x.Session.ActualMinutes),
            profile.Sessions.Where(s => s.Status == SessionStatus.Claimed).Sum(s => s.Reward.Xp),
            profile.Sessions.Count(s => s.Status == SessionStatus.Claimed), streak, longest);
    }
}
