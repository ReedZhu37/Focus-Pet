namespace FocusPet.Core;

public enum SessionStatus { Running, Unclaimed, NoReward, Claimed, Cancelled }
public enum HatchStep { Name, Appearance, Preview }
public record Wallet(int Coins = 0, int Essence = 0, int Eggs = 0, int EggMisses = 0, int Experience = 0);
public record Settings(int DailyGoalMinutes = 60, bool Sound = true, bool Vibration = true);
public record Reward(int Xp = 0, int Coins = 0, int Essence = 0, bool Egg = false);
public record PetVisual(Guid? PetId, string Name, string Species, string LookKey, string AppearanceData,
    string? AccessoryKey, string BackgroundKey);
public record Pet(Guid Id, string TemplateId, string Name, string Species, string Rarity, int Experience,
    string LookKey, string AppearanceData, string Description, DateTimeOffset HatchedAt,
    int Mood = 100, int Energy = 100, DateTimeOffset? LastInteraction = null,
    Guid? HatchRequestId = null, string? AccessoryKey = null, string BackgroundKey = "plain",
    string[]? LearnedExpressions = null, string[]? EnabledExpressions = null,
    Dictionary<string,string>? LegacyEquipment = null)
{
    public int Level => 1 + Experience / 100;
}
public record Session(Guid Id, DateTimeOffset StartedAt, DateTimeOffset? EndedAt, int PlannedMinutes,
    int ActualMinutes, string Label, SessionStatus Status, bool EndedEarly, Reward Reward, PetVisual? Visual);
public record ActiveSession(Guid SessionId, long DurationMilliseconds, DateTimeOffset? DeadlineUtc,
    long PausedRemainingMilliseconds, bool Paused, string? BootIdentity = null, long? BootDeadlineMilliseconds = null);
public record HatchDraft(Guid Id, string Name, string LookKey, HatchStep Step, DateTimeOffset CreatedAt);
public record PurchaseReceipt(string RequestId, string ProductId, int Quantity, int UnitPrice, DateTimeOffset PurchasedAt);
public record Profile
{
    public const int CurrentSchema = 1;
    public int SchemaVersion { get; init; } = CurrentSchema;
    public Settings Settings { get; init; } = new();
    public Wallet Wallet { get; init; } = new();
    public Pet[] Pets { get; init; } = [];
    public Guid? SelectedPetId { get; init; }
    public Session[] Sessions { get; init; } = [];
    public ActiveSession? ActiveSession { get; init; }
    public HatchDraft? HatchDraft { get; init; }
    public Guid? LastHatchedPetId { get; init; }
    public string[] OwnedLookKeys { get; init; } = [];
    public string[] OwnedAccessoryKeys { get; init; } = [];
    public string[] OwnedBackgroundKeys { get; init; } = [];
    public Dictionary<string, int> ExpressionStock { get; init; } = new(StringComparer.Ordinal);
    public PurchaseReceipt[] PurchaseReceipts { get; init; } = [];

    public static Profile Create(DateTimeOffset now)
    {
        var pet = new Pet(Guid.NewGuid(), "starter_fox", "Toast", "Fox", "Common", 0,
            "classic_cat", "classic_cat", "Smelling nice?", now);
        return new Profile { Pets = [pet], SelectedPetId = pet.Id };
    }

    public void Validate()
    {
        if (SchemaVersion != CurrentSchema) throw new InvalidDataException($"Unsupported profile schema {SchemaVersion}.");
        if (Wallet is null || Settings is null || Pets is null || Sessions is null || OwnedLookKeys is null ||
            OwnedAccessoryKeys is null || OwnedBackgroundKeys is null || ExpressionStock is null || PurchaseReceipts is null)
            throw new InvalidDataException("Required profile field missing.");
        if (Wallet.Coins < 0 || Wallet.Essence < 0 || Wallet.Eggs < 0 || Wallet.EggMisses < 0 || Wallet.Experience < 0)
            throw new InvalidDataException("Negative wallet value.");
        if (Settings.DailyGoalMinutes is < 15 or > 240) throw new InvalidDataException("Invalid daily goal.");
        if (Pets.Length == 0 || Pets.Any(p => p is null || p.Id == Guid.Empty || p.Experience < 0 ||
            p.Mood is < 0 or > 100 || p.Energy is < 0 or > 100) ||
            Pets.Select(p => p.Id).Distinct().Count() != Pets.Length ||
            SelectedPetId is null || Pets.All(p => p.Id != SelectedPetId))
            throw new InvalidDataException("Invalid pet collection or selected companion.");
        if (Pets.Where(p => p.HatchRequestId.HasValue).Select(p => p.HatchRequestId).Distinct().Count()
            != Pets.Count(p => p.HatchRequestId.HasValue) ||
            LastHatchedPetId.HasValue && Pets.All(p => p.Id != LastHatchedPetId))
            throw new InvalidDataException("Invalid hatch result or duplicate hatch request.");
        if (HatchDraft is { } draft && (draft.Id == Guid.Empty || draft.Name is null ||
            draft.Name.Length > PetService.MaxDraftNameUtf16 || !Enum.IsDefined(draft.Step) ||
            Pets.Any(p => p.HatchRequestId == draft.Id)))
            throw new InvalidDataException("Invalid hatch draft.");
        if (Sessions.Any(s => s is null || s.Id == Guid.Empty || s.PlannedMinutes is < 5 or > 240 ||
            s.ActualMinutes < 0 || s.ActualMinutes > s.PlannedMinutes || s.Reward is null ||
            !Enum.IsDefined(s.Status) || s.Reward.Xp < 0 || s.Reward.Coins < 0 || s.Reward.Essence < 0) ||
            Sessions.Select(s => s.Id).Distinct().Count() != Sessions.Length)
            throw new InvalidDataException("Invalid focus history.");
        var running = Sessions.Where(s => s.Status == SessionStatus.Running).ToArray();
        if (ActiveSession is null ? running.Length != 0 :
            running.Length != 1 || running[0].Id != ActiveSession.SessionId ||
            ActiveSession.DurationMilliseconds != running[0].PlannedMinutes * 60_000L ||
            ActiveSession.PausedRemainingMilliseconds < 0 ||
            ActiveSession.PausedRemainingMilliseconds > ActiveSession.DurationMilliseconds ||
            ActiveSession.Paused == ActiveSession.DeadlineUtc.HasValue ||
            (ActiveSession.BootIdentity is null) != (ActiveSession.BootDeadlineMilliseconds is null) ||
            ActiveSession.BootIdentity is not null && (string.IsNullOrWhiteSpace(ActiveSession.BootIdentity) ||
                ActiveSession.Paused || ActiveSession.BootDeadlineMilliseconds < 0))
            throw new InvalidDataException("Active session does not match history.");
        if (ExpressionStock.Values.Any(v => v < 0) ||
            PurchaseReceipts.Any(p => p is null || string.IsNullOrWhiteSpace(p.RequestId) || p.Quantity < 1 || p.UnitPrice < 0) ||
            PurchaseReceipts.Select(p => p.RequestId).Distinct().Count() != PurchaseReceipts.Length)
            throw new InvalidDataException("Invalid inventory or purchase receipts.");
    }
}
