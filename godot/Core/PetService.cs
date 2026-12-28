using System.Text;

namespace FocusPet.Core;

public record PetLook(string Key, string Name, bool Free = false);
public static class PetLooks
{
    public static IReadOnlyList<PetLook> All { get; } = Array.AsReadOnly<PetLook>([
        new("classic_cat", "Classic Cat", true), new("headphones_cat", "Headphones Cat", true),
        new("winter_cat", "Winter Cat", true), new("mint_star", "Mint Star"), new("cloud_wings", "Cloud Wings"),
        new("midnight_dj", "Midnight DJ"), new("garden_chill", "Garden Chill"), new("juice_break", "Juice Break"),
        new("blush_winter", "Blush Winter"), new("strawberry_night", "Strawberry Night")
    ]);
    public static bool CanChoose(Profile p, string key) => All.Any(x => x.Key == key && (x.Free || p.OwnedLookKeys.Contains(key)));
    public static IEnumerable<PetLook> Available(Profile p) => All.Where(x => CanChoose(p, x.Key));
}

public enum PetAction { Pet, Play, Rest }
public enum InteractionResult { Updated, Cooldown, LowEnergy, NotFound }
public record PetInteractionResult(Profile Profile, InteractionResult Result);
public record HatchResult(Profile Profile, Pet? Pet);

/// <summary>Pet collection commands and resumable hatch transaction. No engine or platform dependency.</summary>
public sealed class PetService(ProfileStore store, TimeProvider? clock = null)
{
    public const int HatchEssenceCost = 100;
    public const int HatchEggCost = 1;
    public const int MaxNameCodePoints = 20;
    public const int MaxDraftNameUtf16 = 40;
    public static readonly TimeSpan InteractionCooldown = TimeSpan.FromSeconds(10);
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;

    public static bool CanHatch(Profile p) => p.Wallet.Eggs >= HatchEggCost && p.Wallet.Essence >= HatchEssenceCost;
    public Profile Select(Guid id) => store.Update(p =>
    {
        RequireUnlocked(p, allowDraft: false);
        if (!p.Pets.Any(x => x.Id == id)) throw new ArgumentException("Pet not found.", nameof(id));
        return p.SelectedPetId == id ? p : p with { SelectedPetId = id };
    });

    public PetInteractionResult Interact(Guid id, PetAction action)
    {
        if (!Enum.IsDefined(action)) throw new ArgumentOutOfRangeException(nameof(action));
        var outcome = InteractionResult.NotFound;
        var next = store.Update(p =>
        {
            RequireUnlocked(p, allowDraft: false);
            var pet = p.Pets.FirstOrDefault(x => x.Id == id);
            if (pet is null) return p;
            var now = _clock.GetUtcNow();
            if (pet.LastInteraction is { } last && now >= last && now - last < InteractionCooldown)
            { outcome = InteractionResult.Cooldown; return p; }
            if (action == PetAction.Play && pet.Energy < 5)
            { outcome = InteractionResult.LowEnergy; return p; }
            var updated = pet with
            {
                Mood = Math.Clamp(pet.Mood + (action == PetAction.Pet ? 5 : action == PetAction.Play ? 10 : 0), 0, 100),
                Energy = Math.Clamp(pet.Energy + (action == PetAction.Play ? -5 : action == PetAction.Rest ? 10 : 0), 0, 100),
                LastInteraction = now
            };
            outcome = InteractionResult.Updated;
            return p with { Pets = p.Pets.Select(x => x.Id == id ? updated : x).ToArray() };
        });
        return new(next, outcome);
    }

    public Profile BeginHatch() => store.Update(p =>
    {
        RequireUnlocked(p, allowDraft: true);
        if (p.HatchDraft != null || !CanHatch(p)) return p;
        return p with { HatchDraft = new HatchDraft(Guid.NewGuid(), "", "classic_cat", HatchStep.Name, _clock.GetUtcNow()) };
    });

    public Profile SaveDraftName(Guid id, string? text)
    {
        text ??= "";
        if (text.Length > MaxDraftNameUtf16) throw new ArgumentException("Draft name is too long.");
        return UpdateDraft(id, HatchStep.Name, d => d with { Name = text });
    }

    public static string ValidateName(string? text)
    {
        var normalized = (text ?? "").Trim();
        if (normalized.Length == 0) throw new ArgumentException("Enter a name for your pet.");
        if (normalized.EnumerateRunes().Count() > MaxNameCodePoints)
            throw new ArgumentException("Pet names must be 20 characters or fewer.");
        if (normalized.EnumerateRunes().Any(Rune.IsControl))
            throw new ArgumentException("Pet names cannot contain control characters.");
        return normalized;
    }

    public Profile AdvanceName(Guid id, string? name)
    {
        var trimmed = ValidateName(name);
        return UpdateDraft(id, HatchStep.Name, d => d with { Name = trimmed, Step = HatchStep.Appearance });
    }

    public Profile ChooseLook(Guid id, string key) => store.Update(p =>
    {
        RequireUnlocked(p, allowDraft: true);
        var draft = RequireDraft(p, id, HatchStep.Appearance);
        if (!PetLooks.CanChoose(p, key)) throw new ArgumentException("Unsupported or locked pet appearance.");
        return draft.LookKey == key ? p : p with { HatchDraft = draft with { LookKey = key } };
    });

    public Profile AdvanceAppearance(Guid id) => store.Update(p =>
    {
        RequireUnlocked(p, allowDraft: true);
        var d = RequireDraft(p, id, HatchStep.Appearance);
        if (!PetLooks.CanChoose(p, d.LookKey)) throw new InvalidOperationException("Choose an unlocked appearance first.");
        return p with { HatchDraft = d with { Step = HatchStep.Preview } };
    });

    public Profile Back(Guid id) => store.Update(p =>
    {
        RequireUnlocked(p, allowDraft: true);
        var d = RequireDraft(p, id);
        var step = d.Step switch { HatchStep.Preview => HatchStep.Appearance, HatchStep.Appearance => HatchStep.Name, _ => HatchStep.Name };
        return step == d.Step ? p : p with { HatchDraft = d with { Step = step } };
    });

    public HatchResult Confirm(Guid id)
    {
        if (id == Guid.Empty) throw new ArgumentException("Missing hatch request.");
        Pet? result = null;
        var profile = store.Update(p =>
        {
            // Duplicate confirmation is a read, even if the success dialog has already been acknowledged.
            result = p.Pets.FirstOrDefault(x => x.HatchRequestId == id);
            if (result != null) return p;
            RequireUnlocked(p, allowDraft: true);
            var draft = RequireDraft(p, id, HatchStep.Preview);
            var name = ValidateName(draft.Name);
            if (!PetLooks.CanChoose(p, draft.LookKey)) throw new InvalidOperationException("Choose a valid pet appearance.");
            if (!CanHatch(p)) return p;
            result = new Pet(Guid.NewGuid(), "hatched_pet", name, "Pet", "Common", 0,
                draft.LookKey, draft.LookKey, "A newly hatched pet waiting to grow.", _clock.GetUtcNow(), HatchRequestId: id);
            return p with
            {
                Wallet = p.Wallet with { Eggs = p.Wallet.Eggs - HatchEggCost, Essence = p.Wallet.Essence - HatchEssenceCost },
                Pets = [..p.Pets, result],
                HatchDraft = null,
                LastHatchedPetId = result.Id
            };
        });
        return new(profile, result);
    }

    public Profile AcknowledgeHatch(Guid petId) => store.Update(p => p.LastHatchedPetId != petId
        ? p : p with { LastHatchedPetId = null });

    private Profile UpdateDraft(Guid id, HatchStep step, Func<HatchDraft, HatchDraft> change) => store.Update(p =>
    {
        RequireUnlocked(p, allowDraft: true);
        var draft = RequireDraft(p, id, step);
        var next = change(draft);
        return next == draft ? p : p with { HatchDraft = next };
    });
    private static HatchDraft RequireDraft(Profile p, Guid id, HatchStep? step = null)
    {
        if (p.HatchDraft is not { } d || d.Id != id || (step.HasValue && d.Step != step))
            throw new InvalidOperationException("Hatch draft is no longer at the requested step.");
        return d;
    }
    private static void RequireUnlocked(Profile p, bool allowDraft)
    {
        if (p.ActiveSession != null || p.Sessions.Any(s => s.Status == SessionStatus.Unclaimed))
            throw new InvalidOperationException("Finish and claim the focus session first.");
        if (!allowDraft && p.HatchDraft != null) throw new InvalidOperationException("Finish customizing the pet first.");
    }
}
