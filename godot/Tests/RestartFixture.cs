using FocusPet.Core;

/// <summary>Separate invocations deliberately share only a disposable fixture profile, never a real user save.</summary>
static class RestartFixture
{
    public static void Run(string step, string directory)
    {
        // The shell harness owns this isolated temporary directory.
        if (!Directory.Exists(directory) || !Path.GetFileName(directory).StartsWith("focuspet-restart-", StringComparison.Ordinal))
            throw new ArgumentException("Expected a dedicated focuspet-restart-* fixture directory.");
        var store = new ProfileStore(Path.Combine(directory, "profile.json"));
        var initialTime = DateTimeOffset.Parse("2026-12-28T00:00:00Z");
        var offset = step switch { "start" => 0, "pause" => 2, "resume" => 60, "finish" => 63,
            "claim" => 64, "duplicate" => 65, _ => throw new ArgumentException(step) };
        var clock = new FakeClock(initialTime.AddMinutes(offset));
        var service = new FocusSessionService(store, clock, _ => step is "claim" or "duplicate" ? throw new Exception("Reward must not reroll after restart") : 0, TimeZoneInfo.Utc);
        var view = service.Open();
        void Require(bool condition) { if (!condition) throw new Exception("Separate-process fixture failed: " + step); }
        switch(step)
        {
            case "start":
                Require(view.Profile.Sessions.Length == 0); service.Start(5,"Process fixture");
                service.CheckpointForExit(); break;
            case "pause":
                Require(view.RemainingMilliseconds==180_000 && view.Running?.Label=="Process fixture");
                service.Pause(); service.CheckpointForExit(); break;
            case "resume":
                Require(view.RemainingMilliseconds==180_000 && view.Profile.ActiveSession?.Paused==true);
                service.Resume(); service.CheckpointForExit(); break;
            case "finish":
                Require(view.Pending?.ActualMinutes==5&&view.Pending.Reward==new Reward(5,5,1,true)&&view.Profile.Wallet.Coins==0);
                break;
            case "claim":
                Require(view.Pending?.Reward==new Reward(5,5,1,true));
                view=service.Claim(view.Pending!.Id);
                Require(view.Pending==null && view.Profile.Wallet.Experience==5 && view.Profile.Pets.Single().Experience==5);
                break;
            case "duplicate":
                var session=view.Profile.Sessions.Single();
                Require(session.Status==SessionStatus.Claimed&&view.Pending==null);
                var duplicate=service.Claim(session.Id).Profile;
                Require(duplicate.Wallet==view.Profile.Wallet&&duplicate.Pets.Single().Experience==5);
                break;
        }
        Console.WriteLine("PASS PROCESS: "+step);
    }
}
