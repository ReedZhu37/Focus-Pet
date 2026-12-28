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
    Console.WriteLine($"Stage 1: {count} checks passed.");
}
finally
{
    Directory.Delete(dir, recursive: true);
}
