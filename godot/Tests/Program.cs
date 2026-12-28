using FocusPet.Core;
using System.Text.Json;

var dir = Path.Combine(Path.GetTempPath(), "focuspet-tests-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(dir);
var path = Path.Combine(dir, "profile.json");
var store = new ProfileStore(path);
int count = 0;
void Check(bool condition, string name)
{
    if (!condition) throw new Exception("FAIL: " + name);
    Console.WriteLine("PASS: " + name);
    count++;
}
void Throws<T>(Action action, string name) where T : Exception
{
    try { action(); }
    catch (T) { Check(true, name); return; }
    throw new Exception("FAIL: " + name);
}
try
{
    var now = DateTimeOffset.Parse("2026-12-28T00:00:00Z");
    var initial = store.LoadOrCreate(now);
    Check(initial.Pets.Length == 1 && initial.Pets[0].Name == "Toast" && initial.SelectedPetId == initial.Pets[0].Id, "Starter pet created and selected");
    Check(initial.Wallet == new Wallet() && initial.Settings.DailyGoalMinutes == 60, "Initial wallet and settings");
    Check(new ProfileStore(path).LoadOrCreate(now).SelectedPetId == initial.SelectedPetId, "Reopen preserves companion identity");
    store.Update(p => p with { Wallet = p.Wallet with { Coins = 12 }, Settings = p.Settings with { DailyGoalMinutes = 90 } });
    var reopened = new ProfileStore(path).LoadOrCreate(now);
    Check(reopened.Wallet.Coins == 12 && reopened.Settings.DailyGoalMinutes == 90, "Single transaction persists wallet and settings together");
    var before = File.ReadAllBytes(path);
    Throws<InvalidDataException>(() => store.Update(p => p with { Wallet = new Wallet(Coins: -1) }), "Negative balance rejected");
    Check(File.ReadAllBytes(path).SequenceEqual(before), "Rejected transaction does not touch save");
    Throws<InvalidOperationException>(() => store.Update(_ => throw new InvalidOperationException()), "Failed transaction rejected");
    Check(File.ReadAllBytes(path).SequenceEqual(before), "Failed transaction preserves bytes");
    File.WriteAllText(path, "{\"schemaVersion\":99}");
    Throws<InvalidDataException>(() => store.LoadOrCreate(now), "Unknown schema rejected");
    Check(File.ReadAllText(path) == "{\"schemaVersion\":99}", "Unknown version not reset");
    File.WriteAllText(path, "{");
    Throws<JsonException>(() => store.LoadOrCreate(now), "Corrupt JSON rejected");
    Check(File.ReadAllText(path) == "{", "Corrupt save not reset");
    // Each fixture uses a separate save to avoid reward streak and pity contamination.
    FocusSessionService Make(string name, FakeClock clock, Func<int,int>? rng = null, int misses = 0)
    {
        var st = new ProfileStore(Path.Combine(dir, name + ".json"));
        st.LoadOrCreate(clock.GetUtcNow());
        if (misses != 0) st.Update(p => p with { Wallet = p.Wallet with { EggMisses = misses } });
        return new FocusSessionService(st, clock, rng ?? (_ => 0), TimeZoneInfo.Utc);
    }
    foreach (var (seconds, expected) in new[] { (59, SessionStatus.Cancelled), (60, SessionStatus.NoReward),
        (299, SessionStatus.NoReward), (300, SessionStatus.Unclaimed) })
    {
        var clock = new FakeClock(now);
        var svc = Make("boundary-" + seconds, clock);
        svc.Open();
        svc.Start(15, "Homework");
        clock.Advance(TimeSpan.FromSeconds(seconds));
        var result = svc.End();
        var session = result.Profile.Sessions.Single();
        Check(session.Status == expected && session.ActualMinutes == seconds / 60 &&
            session.EndedEarly && result.Profile.ActiveSession is null, $"Early end {seconds}s -> {expected}");
        Check(svc.Summarize(result.Profile).TodayMinutes == seconds / 60, $"Daily time {seconds}s");
        Check(expected == SessionStatus.Unclaimed ? session.Reward == new Reward(1,1,1,false) &&
            result.Profile.Wallet.EggMisses == 1 : session.Reward == new Reward() &&
            result.Profile.Wallet.EggMisses == 0, $"Reward boundary {seconds}s");
    }
    var shortClock = new FakeClock(now);
    var shortService = Make("early-claimed", shortClock);
    shortService.Open(); shortService.Start(15); shortClock.Advance(TimeSpan.FromMinutes(5));
    var earlyPending = shortService.End().Pending!;
    var earlyClaimed = shortService.Claim(earlyPending.Id);
    Check(shortService.Summarize(earlyClaimed.Profile) == new FocusSummary(5,1,1,1,1),
        "Original lifetime XP-based metric is deliberately distinguished from daily actual time");
    var c = new FakeClock(now);
    int draws = 0;
    var service = Make("natural", c, n => {draws++;return n - 1;});
    service.Open();
    var start = service.Start(5, "Natural"); var id = start.Running!.Id;
    Throws<InvalidOperationException>(() => service.Start(15), "Duplicate active start rejected");
    c.Advance(TimeSpan.FromMinutes(5));
    var complete = service.Tick();
    Check(complete.Pending?.Reward == new Reward(5,8,2,false) && complete.Profile.Wallet.Coins == 0, "Natural five-minute rewards, no preclaim grant");
    int beforeClaimDraws = draws;
    var reopenedService = new FocusSessionService(new ProfileStore(Path.Combine(dir,"natural.json")), c,
        _ => throw new Exception("No reroll permitted"), TimeZoneInfo.Utc);
    var preclaim = reopenedService.Open();
    Check(preclaim.Pending?.Id == id && preclaim.Pending?.Reward == complete.Pending?.Reward, "Reload keeps pending reward and ID");
    Throws<InvalidOperationException>(() => reopenedService.Start(5), "New start blocked pending claim");
    var claimed = reopenedService.Claim(id);
    Check(claimed.Profile.Wallet == new Wallet(8,2,0,1,5) &&
        claimed.Profile.Pets.Single().Experience == 5 && claimed.Pending == null, "Claim atomically grants wallet, pet XP and status");
    var second = new FocusSessionService(new ProfileStore(Path.Combine(dir,"natural.json")), c,
        _ => throw new Exception("No reroll permitted"), TimeZoneInfo.Utc);
    second.Open(); var duplicate = second.Claim(id);
    Check(duplicate.Profile.Wallet == claimed.Profile.Wallet && duplicate.Profile.Pets.Single().Experience == 5 &&
        draws == beforeClaimDraws, "Reload and duplicate claim do not grant or reroll");
    Check(second.Summarize(duplicate.Profile) == new FocusSummary(5,5,1,1,1), "Calendar claimed totals");
    var pc = new FakeClock(now.AddHours(23).AddMinutes(58));
    var ps = Make("pause", pc);
    ps.Open(); ps.Start(10); pc.Advance(TimeSpan.FromMinutes(2));
    Check(ps.Pause().RemainingMilliseconds == 480_000, "Pause captures remaining time");
    pc.Advance(TimeSpan.FromHours(4));
    var restored = new FocusSessionService(new ProfileStore(Path.Combine(dir,"pause.json")), pc, _ => 0, TimeZoneInfo.Utc);
    Check(restored.Open().RemainingMilliseconds == 480_000, "Pause survives wall-clock midnight and restart");
    restored.Resume(); pc.Advance(TimeSpan.FromMinutes(3));
    Check(restored.End().Pending?.ActualMinutes == 5, "Resumed focus excludes paused time");
    var rc = new FakeClock(now);
    var rs = Make("restore", rc); rs.Open(); rs.Start(5); rc.Advance(TimeSpan.FromMinutes(2));
    var restoredRunning = new FocusSessionService(new ProfileStore(Path.Combine(dir,"restore.json")), rc, _ => 0, TimeZoneInfo.Utc);
    Check(restoredRunning.Open().RemainingMilliseconds == 180_000, "Running restart recovers deadline");
    rc.Advance(TimeSpan.FromMinutes(3));
    Check(restoredRunning.Tick().Pending?.ActualMinutes == 5, "Restored session completes normally");
    var wc = new FakeClock(now); var ws = Make("wall", wc); ws.Open(); var activeView=ws.Start(5);
    wc.MoveWall(TimeSpan.FromHours(1)); wc.Advance(TimeSpan.FromSeconds(10));
    Check(ws.Remaining(activeView.Profile.ActiveSession) == 290_000, "Live wall clock change does not advance countdown");
    foreach(var (m,chance) in new[] {(24,1),(25,2),(44,2),(45,4),(59,4),(60,6)})
        Check(FocusRewards.EggChance(m,0)==chance,$"Egg probability threshold {m}");
    Check(FocusRewards.EggChance(60,100)==9,"Streak bonus capped at 3");
    Check(FocusRewards.Calculate(5,false,0,9,_=>0) == (new Reward(5,5,1,true),0),"10th qualifying miss guarantees egg");
    Check(FocusRewards.Calculate(5,true,0,9,_=>0) == (new Reward(1,1,1,false),10),"Early session never grants pity egg");
    Check(FocusSessionService.Abbreviate("a👩‍💻b",2)=="a👩‍💻...", "Grapheme-safe label abbreviation");
    Throws<ArgumentOutOfRangeException>(() => service.Start(4),"Duration below minimum rejected");
    Throws<ArgumentOutOfRangeException>(() => service.Start(241),"Duration above maximum rejected");
    Throws<ArgumentException>(() => service.Start(10,new string('x',61)),"Label over 60 rejected");
    Console.WriteLine($"Stage 2: {count} checks passed.");
}
finally
{
    Directory.Delete(dir, recursive: true);
}

sealed class FakeClock(DateTimeOffset start) : TimeProvider
{
    private DateTimeOffset _utc = start;
    private long _ticks;
    public override DateTimeOffset GetUtcNow() => _utc;
    public override long TimestampFrequency => TimeSpan.TicksPerSecond;
    public override long GetTimestamp() => _ticks;
    public void Advance(TimeSpan amount) { _utc += amount; _ticks += amount.Ticks; }
    public void MoveWall(TimeSpan amount) => _utc += amount;
}
