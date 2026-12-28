using Godot;
using FocusPet.Core;
using System;
using System.Linq;

namespace FocusPet.Presentation;

public partial class Main
{
    private PetService _petService = null!;
    private enum PetScreen { List, Detail, HatchEntry, Draft, Success, Customize, ExpressionInventory }
    private PetScreen _petScreen;
    private Guid _detailId;
    private string _petFeedback = "";
    private ConfirmationDialog? _hatchDialog;

    private void Adopt(Profile profile) => _view = new FocusView(profile, _service.Remaining(profile.ActiveSession));

    private void RenderCompanions()
    {
        Action(_home, "BackCompanion", "Back", () => { _screen = Screen.Home; Render(); });
        Say(_home, "Choose companion", 24);
        foreach (var pet in _view.Profile.Pets)
        {
            var selected = pet.Id == _view.Profile.SelectedPetId;
            PetCard(_home,pet, "Choose_" + pet.Id.ToString("N"),
                $"{pet.Name} · {pet.Rarity} · Lv {pet.Level}" + (selected ? " · Selected" : ""),
                () => { Adopt(_petService.Select(pet.Id)); _screen = Screen.Home; Render(); });
        }
    }

    private void RenderCollection()
    {
        Clear(_collection);
        if (_view.Profile.HatchDraft != null) _petScreen = PetScreen.Draft;
        switch (_petScreen)
        {
            case PetScreen.List: RenderPetList(); break;
            case PetScreen.Detail: RenderPetDetail(); break;
            case PetScreen.HatchEntry: RenderHatchEntry(); break;
            case PetScreen.Draft: RenderHatchDraft(); break;
            case PetScreen.Success: RenderHatchSuccess(); break;
            case PetScreen.Customize: RenderCustomize(); break;
            case PetScreen.ExpressionInventory: RenderExpressionInventory(); break;
        }
    }

    private void RenderPetList()
    {
        Say(_collection, "Pet collection", 24);
        var w = _view.Profile.Wallet;
        Action(_collection, "OpenShop", $"Coins: {w.Coins} · Shop", () => OpenShop(ShopCategory.All));
        Action(_collection, "OpenHatch", $"Eggs: {w.Eggs} · Essence: {w.Essence} · Hatch",
            () => { _petScreen = PetScreen.HatchEntry; Render(); });
        foreach (var pet in _view.Profile.Pets)
        {
            var selected = pet.Id == _view.Profile.SelectedPetId;
            PetCard(_collection,pet, "Pet_" + pet.Id.ToString("N"),
                $"{pet.Name} · {pet.Rarity} · Level {pet.Level}" + (selected ? " · Selected companion" : ""),
                () => { _detailId = pet.Id; _petFeedback = ""; _petScreen = PetScreen.Detail; Render(); });
        }
    }

    private void RenderPetDetail()
    {
        var pet = _view.Profile.Pets.FirstOrDefault(x => x.Id == _detailId);
        if (pet == null) { _petScreen = PetScreen.List; RenderPetList(); return; }
        Action(_collection, "BackCollection", "Back to collection", () => { _petScreen = PetScreen.List; Render(); });
        Say(_collection, $"{pet.Name}'s details", 24);
        _detailVisual=Art(_collection,"DetailArt",Snapshot(pet),pet,true,height:180);
        Say(_collection, $"{pet.Rarity} companion{(pet.Id == _view.Profile.SelectedPetId ? " · Selected" : "")}\nLevel {pet.Level} · {pet.Experience} XP\nMood / energy: {pet.Mood} / {pet.Energy}",
            18, "PetMeta");
        _collection.AddChild(new ProgressBar { MaxValue = 100, Value = pet.Experience % 100 });
        Say(_collection, $"Appearance: {pet.LookKey}\nHatched: {pet.HatchedAt.ToLocalTime():d}\nWearing: {pet.AccessoryKey ?? "None"}");
        Say(_collection, "Interactions", 22);
        Say(_collection, _petFeedback.Length == 0 ? "Give your pet a short break between interactions." : _petFeedback, 16, "InteractionFeedback");
        foreach (var interaction in Enum.GetValues<PetAction>())
        {
            Action(_collection, "Interact" + interaction, interaction.ToString(), () =>
            {
                var result = _petService.Interact(pet.Id, interaction);
                Adopt(result.Profile);
                _petFeedback = result.Result switch
                {
                    InteractionResult.Updated => interaction switch
                    {
                        PetAction.Pet => $"{pet.Name} enjoyed being petted.",
                        PetAction.Play => $"{pet.Name} enjoyed playing with you.",
                        _ => $"{pet.Name} rested and recovered energy."
                    },
                    InteractionResult.Cooldown => "Please wait a few seconds before another interaction.",
                    InteractionResult.LowEnergy => "Your pet needs to rest before playing again.",
                    _ => "This pet is no longer available."
                };
                Render();
                if(result.Result==InteractionResult.Updated)_detailVisual?.Play(interaction);
                else if(result.Result==InteractionResult.LowEnergy)_detailVisual?.ShowTired();
            });
        }
        Action(_collection, "Customize", "Customize", () => { _customizeSection = CustomizeSection.Accessories; _petScreen = PetScreen.Customize; Render(); });
    }

    private void RenderHatchEntry()
    {
        Action(_collection, "BackHatchEntry", "Back to collection", () => { _petScreen = PetScreen.List; Render(); });
        Say(_collection, "Pet Egg hatching", 24);
        Art(_collection,"EggArt",null,egg:true,height:185);
        var wallet = _view.Profile.Wallet;
        Say(_collection, $"Pet Eggs: {wallet.Eggs}\nLife Essence: {wallet.Essence} / {PetService.HatchEssenceCost} required");
        var hatch = Action(_collection, "StartHatch", "Start customization", () =>
        {
            var dialog = new ConfirmationDialog
            {
                Name = "HatchConfirmDialog", Title = "Start pet customization?",
                DialogText = "A Pet Egg and 100 Essence are charged only after the final confirmation.",
                OkButtonText = "Continue"
            };
            _hatchDialog = dialog;
            AddChild(dialog);
            void Close()
            {
                if (dialog.GetParent() == this) RemoveChild(dialog);
                dialog.QueueFree();
                _hatchDialog = null;
            }
            dialog.Canceled += Close;
            dialog.Confirmed += () => Run(() =>
            {
                Close();
                Adopt(_petService.BeginHatch());
                if (_view.Profile.HatchDraft != null) _petScreen = PetScreen.Draft;
                Render();
            });
            dialog.PopupCentered(new Vector2I(400, 180));
        });
        hatch.Disabled = !PetService.CanHatch(_view.Profile);
    }

    private void RenderHatchDraft()
    {
        var draft = _view.Profile.HatchDraft;
        if (draft == null) { _petScreen = PetScreen.List; RenderPetList(); return; }
        if (draft.Step != HatchStep.Name)
            Action(_collection, "BackDraft", "Back", () => { Adopt(_petService.Back(draft.Id)); Render(); });
        switch (draft.Step)
        {
            case HatchStep.Name:
                Say(_collection, "Name your pet", 24);
                var name = new LineEdit { Name = "HatchName", Text = draft.Name, PlaceholderText = "Name (1–20 characters)", MaxLength = 40 };
                _collection.AddChild(name);
                var validation = Say(_collection, "", 16, "NameValidation");
                // Persist text as it changes so exiting while editing resumes even without a lifecycle callback.
                name.TextChanged += text => Run(() =>
                {
                    if (text.Length > PetService.MaxDraftNameUtf16)
                    { validation.Text = "Pet names must be 20 characters or fewer."; return; }
                    Adopt(_petService.SaveDraftName(draft.Id, text));
                    validation.Text = "";
                });
                Action(_collection, "AdvanceName", "Continue", () =>
                {
                    try { Adopt(_petService.AdvanceName(draft.Id, name.Text)); Render(); }
                    catch (ArgumentException e) { validation.Text = e.Message; }
                });
                break;
            case HatchStep.Appearance:
                Say(_collection, "Choose appearance", 24);
                var looks = PetLooks.Available(_view.Profile).ToArray();
                var select = new OptionButton { Name = "ChooseLook" };
                for (int i = 0; i < looks.Length; i++)
                {
                    select.AddItem(looks[i].Name);
                    if (looks[i].Key == draft.LookKey) select.Select(i);
                }
                _collection.AddChild(select);
                var lookArt=Art(_collection,"LookArt",new PetVisual(null,draft.Name,"Pet",draft.LookKey,draft.LookKey,null,"plain"));
                var preview = Say(_collection, "Preview: " + draft.LookKey, 20, "LookPreview");
                select.ItemSelected += index => Run(() =>
                {
                    Adopt(_petService.ChooseLook(draft.Id, looks[(int)index].Key));
                    preview.Text = "Preview: " + _view.Profile.HatchDraft!.LookKey;
                    lookArt.Snapshot=lookArt.Snapshot! with {LookKey=_view.Profile.HatchDraft.LookKey};lookArt.QueueRedraw();
                });
                Action(_collection, "AdvanceLook", "Preview pet", () => { Adopt(_petService.AdvanceAppearance(draft.Id)); Render(); });
                break;
            case HatchStep.Preview:
                Say(_collection, "Preview your pet", 24);
                Art(_collection,"HatchPreviewArt",new PetVisual(null,draft.Name,"Pet",draft.LookKey,draft.LookKey,null,"plain"),height:175);
                Say(_collection, $"Name: {draft.Name}\nAppearance: {draft.LookKey}\nCost: 1 Egg + 100 Essence", 20);
                var status = Say(_collection, "", 16, "HatchValidation");
                Action(_collection, "ConfirmHatch", "Confirm and add to collection", () =>
                {
                    var result = _petService.Confirm(draft.Id);
                    Adopt(result.Profile);
                    if (result.Pet == null) { status.Text = "You need 1 Pet Egg and 100 Essence."; return; }
                    _petScreen = PetScreen.Success;
                    Render();
                });
                break;
        }
    }

    private void RenderHatchSuccess()
    {
        if (_view.Profile.LastHatchedPetId is not { } id)
        { _petScreen = PetScreen.List; RenderPetList(); return; }
        var pet = _view.Profile.Pets.Single(x => x.Id == id);
        Say(_collection, "Hatched successfully!", 24);
        Art(_collection,"HatchSuccessArt",Snapshot(pet),pet,celebration:true,height:180);
        Say(_collection, $"{pet.Name} has been added to your Collection.");
        Action(_collection, "AcknowledgeHatch", "OK", () =>
        {
            Adopt(_petService.AcknowledgeHatch(id)); _petScreen = PetScreen.List; Render();
        });
    }

    private void RunPetSmoke(ProfileStore store)
    {
        T Find<T>(Node root, string name) where T : Node =>
            root.FindChild(name, true, false) as T ?? throw new Exception("Missing stage 3 UI node " + name);
        void Press(string name) => Find<Button>(_collection, name).EmitSignal(Button.SignalName.Pressed);
        void Check(bool condition, string message) { if (!condition) throw new Exception("Pet UI: " + message); GD.Print("PASS PET UI: " + message); }
        _tabs.CurrentTab = 1;
        var oldCount = _view.Profile.Pets.Length;
        Press("OpenHatch");
        Check(Find<Button>(_collection, "StartHatch").Disabled, "insufficient hatch wallet disables button");
        Adopt(store.Update(p => p with { Wallet = p.Wallet with { Eggs = 1, Essence = 100 } }));
        Render();
        Press("StartHatch");
        Check(_view.Profile.HatchDraft == null, "initial confirmation does not create draft");
        _hatchDialog!.EmitSignal(ConfirmationDialog.SignalName.Confirmed);
        Check(_view.Profile.HatchDraft?.Step == HatchStep.Name && _view.Profile.Wallet.Essence == 100
            && _tabs.IsTabDisabled(0) && _view.Profile.Pets.Length == oldCount, "draft created, no charge, navigation locked");
        Press("AdvanceName");
        Check(Find<Label>(_collection, "NameValidation").Text.Length > 0 && _view.Profile.HatchDraft?.Step == HatchStep.Name, "name validation");
        var name = Find<LineEdit>(_collection, "HatchName"); name.Text = "Mallow"; name.EmitSignal(LineEdit.SignalName.TextChanged, "Mallow");
        Press("AdvanceName");
        var select = Find<OptionButton>(_collection, "ChooseLook"); select.Select(1); select.EmitSignal(OptionButton.SignalName.ItemSelected, 1L);
        Press("AdvanceLook");
        Check(_view.Profile.HatchDraft?.Step == HatchStep.Preview && _view.Profile.HatchDraft.LookKey == "headphones_cat"
            && _view.Profile.Wallet.Essence == 100, "preview with chosen look and no fee");
        Press("BackDraft"); Press("BackDraft");
        Check(Find<LineEdit>(_collection, "HatchName").Text == "Mallow", "back preserves draft name");
        Press("AdvanceName"); Press("AdvanceLook"); Press("ConfirmHatch");
        var pet = _view.Profile.Pets.Last();
        Check(_view.Profile.Wallet.Essence == 0 && _view.Profile.Wallet.Eggs == 0 && _view.Profile.Pets.Length == oldCount + 1
            && pet.Name == "Mallow" && pet.LookKey == "headphones_cat" && _view.Profile.HatchDraft == null, "confirmed hatch charges once and creates pet");
        Press("AcknowledgeHatch"); Press("Pet_" + pet.Id.ToString("N"));
        Press("InteractPlay");
        Check(_view.Profile.Pets.Single(x => x.Id == pet.Id).Energy == 95, "play updates pet energy");
        Press("InteractRest");
        Check(Find<Label>(_collection, "InteractionFeedback").Text.Contains("wait"), "interaction cooldown feedback");
        _testClock!.Advance(TimeSpan.FromSeconds(10)); Press("InteractRest");
        Check(_view.Profile.Pets.Single(x => x.Id == pet.Id).Energy == 100, "rest restores energy at cooldown boundary");
        _tabs.CurrentTab = 0;
        Find<Button>(_home, "ChooseCompanion").EmitSignal(Button.SignalName.Pressed);
        Find<Button>(_home, "Choose_" + pet.Id.ToString("N")).EmitSignal(Button.SignalName.Pressed);
        Check(_view.Profile.SelectedPetId == pet.Id && _screen == Screen.Home, "companion choice updates home");
    }
}
