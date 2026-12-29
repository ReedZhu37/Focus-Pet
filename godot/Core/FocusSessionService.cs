using System.Globalization;

namespace FocusPet.Core;

public record FocusView(Profile Profile, long RemainingMilliseconds)
{
    public Session? Pending => Profile.Sessions.Where(s => s.Status == SessionStatus.Unclaimed)
        .OrderByDescending(s => s.EndedAt).FirstOrDefault();
    public Session? Running => Profile.ActiveSession is { } active
        ? Profile.Sessions.First(s => s.Id == active.SessionId) : null;
}

/// <summary>Application-level focus commands. No engine callbacks, notification APIs, or frame-time accumulation.
/// One writer service per app; persisted deadline recovers after process exit, monotonic clock drives live countdown.</summary>
public sealed class FocusSessionService
{
    private readonly ProfileStore _store;
    private readonly TimeProvider _clock;
    private readonly Func<int, int> _random;
    private readonly TimeZoneInfo _zone;
    private readonly bool _monotonicIncludesSleep;
    private readonly string? _bootIdentity;
    private ActiveSession? _anchor;
    private long _anchorRemaining, _anchorTimestamp;
    private bool _backgrounded;
    public FocusSessionService(ProfileStore store, TimeProvider? clock = null, Func<int, int>? random = null,
        TimeZoneInfo? zone = null, bool monotonicIncludesSleep = false, string? bootIdentity = null)
    {
        _store = store;
        _clock = clock ?? TimeProvider.System;
        _random = random ?? Random.Shared.Next;
        _zone = zone ?? TimeZoneInfo.Local;
        _monotonicIncludesSleep = monotonicIncludesSleep;
        _bootIdentity = monotonicIncludesSleep && !string.IsNullOrWhiteSpace(bootIdentity) ? bootIdentity : null;
    }

    public FocusView Open()
    {
        _store.LoadOrCreate(_clock.GetUtcNow());
        return Change(p =>
        {
            var finalized = FinalizeIfExpired(p);
            // A legacy profile or a different boot uses the bounded UTC deadline once,
            // then gains a new monotonic deadline for future same-boot process restarts.
            if (_bootIdentity is not null && finalized.ActiveSession is { Paused: false } active &&
                active.BootIdentity != _bootIdentity)
                return finalized with { ActiveSession = WithDeadline(active, Remaining(active)) };
            return finalized;
        });
    }

    public FocusSummary Summarize(Profile profile) => FocusCalendar.Summarize(profile, _clock.GetUtcNow(), _zone);
    public static string DisplayLabel(string? label) => string.IsNullOrWhiteSpace(label) ? "Focus session" : label;
    public static string Abbreviate(string label, int max)
    {
        if (max < 1) throw new ArgumentOutOfRangeException(nameof(max));
        var offsets = StringInfo.ParseCombiningCharacters(label);
        return offsets.Length <= max ? label : label[..offsets[max]] + "...";
    }

    public FocusView Start(int minutes, string? label = null)
    {
        if (minutes is < 5 or > 240) throw new ArgumentOutOfRangeException(nameof(minutes));
        label = (label ?? "").Trim();
        if (label.Length > 60) throw new ArgumentException("Session label must be at most 60 characters.", nameof(label));
        return Change(p =>
        {
            if (p.ActiveSession is not null || p.HatchDraft is not null || p.Sessions.Any(s => s.Status == SessionStatus.Unclaimed))
                throw new InvalidOperationException("Finish and claim the current session first.");
            var now = _clock.GetUtcNow();
            var pet = p.Pets.Single(x => x.Id == p.SelectedPetId);
            var snapshot = new PetVisual(pet.Id, pet.Name, pet.Species, pet.LookKey, pet.AppearanceData,
                pet.AccessoryKey, pet.BackgroundKey);
            var session = new Session(Guid.NewGuid(), now, null, minutes, 0, label, SessionStatus.Running,
                false, new Reward(), snapshot);
            return p with
            {
                Sessions = [..p.Sessions, session],
                ActiveSession = WithDeadline(new ActiveSession(session.Id, minutes * 60_000L, now.AddMinutes(minutes), 0, false), minutes * 60_000L)
            };
        });
    }

    public FocusView Tick() => Change(FinalizeIfExpired);

    /// <summary>Publish the live monotonic remaining duration as a fresh UTC deadline before leaving
    /// the foreground. A user-paused focus stays paused. Repeated lifecycle notifications are safe.</summary>
    public FocusView CheckpointForExit()
    {
        if (_backgrounded) return ResumeFromBackground();
        return Change(p =>
        {
            if (p.ActiveSession is not { Paused: false } active) return p;
            long remaining = Remaining(active);
            if (remaining == 0) return Finish(p, active, 0, early: false);
            return p with { ActiveSession = WithDeadline(active, remaining) };
        });
    }

    public FocusView EnterBackground()
    {
        if (_backgrounded)
        {
            var p = _store.LoadOrCreate(_clock.GetUtcNow());
            var a = p.ActiveSession;
            long remaining = _monotonicIncludesSleep ? Remaining(a) : a is null ? 0 : a.Paused ? a.PausedRemainingMilliseconds
                : Math.Clamp((long)(a.DeadlineUtc!.Value - _clock.GetUtcNow()).TotalMilliseconds,
                    0L, a.DurationMilliseconds);
            return new FocusView(p, remaining);
        }
        var view = CheckpointForExit();
        _backgrounded = true;
        return view;
    }

    /// <summary>The process may have been suspended while the monotonic clock stood still.
    /// On clocks that exclude sleep, re-anchor once to the persisted UTC deadline (restart policy).
    /// Suspend-inclusive clocks can retain their monotonic anchor even across wall-clock corrections.
    /// This is deliberately not done on ordinary frame ticks (live wall-clock changes are ignored).</summary>
    public FocusView ResumeFromBackground()
    {
        if (_backgrounded)
        {
            if (!_monotonicIncludesSleep) _anchor = null;
            _backgrounded = false;
            if (_monotonicIncludesSleep) return CheckpointForExit();
        }
        return Tick();
    }

    public FocusView Pause() => Change(p =>
    {
        if (p.ActiveSession is not { Paused: false } active) return p;
        var remaining = Remaining(active);
        if (remaining == 0) return Finish(p, active, 0, early: false);
        return p with { ActiveSession = active with
            { Paused = true, DeadlineUtc = null, PausedRemainingMilliseconds = remaining, BootIdentity = null, BootDeadlineMilliseconds = null } };
    });

    public FocusView Resume() => Change(p =>
    {
        if (p.ActiveSession is not { Paused: true } active) return p;
        return p with { ActiveSession = WithDeadline(active with { Paused = false, PausedRemainingMilliseconds = 0 },
            active.PausedRemainingMilliseconds) };
    });

    public FocusView End() => Change(p =>
    {
        if (p.ActiveSession is not { } active) return p;
        var left = Remaining(active);
        return Finish(p, active, left, early: left > 0);
    });

    public FocusView Claim(Guid sessionId) => Change(p =>
    {
        var session = p.Sessions.FirstOrDefault(s => s.Id == sessionId);
        if (session is null || session.Status != SessionStatus.Unclaimed) return p;
        var reward = session.Reward;
        if (reward == new Reward()) throw new InvalidDataException("Pending session has no reward.");
        var wallet = p.Wallet;
        return p with
        {
            Wallet = wallet with
            {
                Coins = checked(wallet.Coins + reward.Coins),
                Essence = checked(wallet.Essence + reward.Essence),
                Eggs = checked(wallet.Eggs + (reward.Egg ? 1 : 0)),
                Experience = checked(wallet.Experience + reward.Xp)
            },
            Sessions = p.Sessions.Select(s => s.Id == sessionId ? s with { Status = SessionStatus.Claimed } : s).ToArray(),
            Pets = p.Pets.Select(pet => pet.Id == p.SelectedPetId
                ? pet with { Experience = checked(pet.Experience + reward.Xp) } : pet).ToArray()
        };
    });

    public long Remaining(ActiveSession? active)
    {
        if (active is null) { _anchor = null; return 0; }
        if (active.Paused) { _anchor = null; return active.PausedRemainingMilliseconds; }
        if (_bootIdentity is not null && active.BootIdentity == _bootIdentity &&
            active.BootDeadlineMilliseconds is long deadline)
            return Math.Clamp(deadline - BootMilliseconds(), 0L, active.DurationMilliseconds);
        if (_anchor != active)
        {
            _anchor = active;
            _anchorRemaining = Math.Clamp((long)(active.DeadlineUtc!.Value - _clock.GetUtcNow()).TotalMilliseconds,
                0L, active.DurationMilliseconds);
            _anchorTimestamp = _clock.GetTimestamp();
        }
        return Math.Clamp(_anchorRemaining - (long)_clock.GetElapsedTime(_anchorTimestamp).TotalMilliseconds,
            0, active.DurationMilliseconds);
    }

    private long BootMilliseconds() => (long)_clock.GetElapsedTime(0, _clock.GetTimestamp()).TotalMilliseconds;

    private ActiveSession WithDeadline(ActiveSession active, long remaining) => active with
    {
        DeadlineUtc = _clock.GetUtcNow().AddMilliseconds(remaining),
        BootIdentity = _bootIdentity,
        BootDeadlineMilliseconds = _bootIdentity is null ? null :
            active.BootIdentity == _bootIdentity && active.BootDeadlineMilliseconds is long existing
                ? existing : checked(BootMilliseconds() + remaining)
    };

    private FocusView Change(Func<Profile, Profile> transition)
    {
        var profile = _store.Update(transition);
        return new FocusView(profile, Remaining(profile.ActiveSession));
    }

    private Profile FinalizeIfExpired(Profile p) => p.ActiveSession is { Paused: false } a && Remaining(a) == 0
        ? Finish(p, a, 0, early: false) : p;

    private Profile Finish(Profile p, ActiveSession active, long remaining, bool early)
    {
        var original = p.Sessions.Single(s => s.Id == active.SessionId);
        int minutes = (int)((active.DurationMilliseconds - remaining) / 60_000);
        var now = _clock.GetUtcNow();
        var status = minutes == 0 ? SessionStatus.Cancelled : minutes < 5 ? SessionStatus.NoReward : SessionStatus.Unclaimed;
        var (reward, misses) = FocusRewards.Calculate(minutes, early, FocusCalendar.Summarize(p, now, _zone).Streak,
            p.Wallet.EggMisses, _random);
        var finished = original with { EndedAt = now, ActualMinutes = minutes, Status = status, EndedEarly = early, Reward = reward };
        return p with
        {
            ActiveSession = null,
            Sessions = p.Sessions.Select(s => s.Id == original.Id ? finished : s).ToArray(),
            Wallet = p.Wallet with { EggMisses = misses }
        };
    }
}
