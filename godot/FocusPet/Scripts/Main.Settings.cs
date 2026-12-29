using Godot;
using FocusPet.Core;
using System;
using System.Linq;

namespace FocusPet.Presentation;
public partial class Main
{
    private SettingsService _settingsService=null!;
    private ConfirmationDialog? _resetDialog;
    private string _settingsFeedback="";
    private void RenderSettings()
    {
        Clear(_settings);
        Say(_settings,"Focus Goals",24);
        Say(_settings,"Daily goal (15–240 minutes)");
        var goal=new LineEdit{Name="DailyGoal",Text=_view.Profile.Settings.DailyGoalMinutes.ToString(),MaxLength=3,
            VirtualKeyboardType=LineEdit.VirtualKeyboardTypeEnum.Number};
        _settings.AddChild(goal);
        var hint=Say(_settings,_settingsFeedback.Length==0?$"Your current goal is {_view.Profile.Settings.DailyGoalMinutes} minutes":_settingsFeedback,16,"GoalHint");
        Action(_settings,"SaveGoal","Save goal",()=>
        {
            if(!int.TryParse(goal.Text.Trim(),out var minutes)||minutes is <15 or >240)
            {hint.Text="Daily goal must be a whole number between 15 and 240 minutes.";return;}
            Adopt(_settingsService.SetDailyGoal(minutes));_settingsFeedback="Daily goal saved.";Render();
        });
        Say(_settings,"App Preferences",24);
        AddReminderControls(_settings);
        Action(_settings,"Reset","Reset local progress",ConfirmReset);
#if DEBUG
        if(OS.IsDebugBuild())
        {
            Say(_settings,"Development only",20);
            var row=new HBoxContainer();_settings.AddChild(row);
            foreach(int preset in new[]{10,100,1000})
                Action(row,"Debug"+preset,"+"+preset,()=>{Adopt(_settingsService.AddDebugResources(preset,preset,preset));Render();});
            var coins=new LineEdit{Name="DebugCoins",PlaceholderText="Coins amount",VirtualKeyboardType=LineEdit.VirtualKeyboardTypeEnum.Number};
            var essence=new LineEdit{Name="DebugEssence",PlaceholderText="Essence amount",VirtualKeyboardType=LineEdit.VirtualKeyboardTypeEnum.Number};
            var eggs=new LineEdit{Name="DebugEggs",PlaceholderText="Eggs amount",VirtualKeyboardType=LineEdit.VirtualKeyboardTypeEnum.Number};
            _settings.AddChild(coins);_settings.AddChild(essence);_settings.AddChild(eggs);
            Action(_settings,"DebugAdd","Add resources",()=>{
                int Amount(LineEdit e)=>int.TryParse(e.Text.Trim(),out var n)?Math.Max(0,n):0;
                Adopt(_settingsService.AddDebugResources(Amount(coins),Amount(essence),Amount(eggs)));Render();
            });
        }
#endif
        Say(_settings,"About",24);
        Say(_settings,"FocusPet · 1.0\nA focus timer with a companion that grows alongside you. Progress is stored locally. No account, ads or network required.",16);
    }

    private void ConfirmReset()
    {
        var dialog=new ConfirmationDialog{Name="ResetDialog",Title="Reset local progress?",
            DialogText="This permanently erases focus history, rewards, pets, purchases and streak progress from this device.",OkButtonText="Yes, reset everything"};
        _resetDialog=dialog;AddChild(dialog);
        void Close(){if(dialog.GetParent()==this)RemoveChild(dialog);dialog.QueueFree();_resetDialog=null;}
        dialog.Canceled+=Close;
        dialog.Confirmed+=()=>Run(()=>
        {
            Adopt(_settingsService.Reset());Close();_screen=Screen.Home;_petScreen=PetScreen.List;
            _shopReturn=null;_shopReturnCategory=null;_category=ShopCategory.All;_shopFeedback="";_settingsFeedback="Local progress reset.";_finished=null;
            _petFeedback="";_customizeFeedback="";Render();_tabs.CurrentTab=4;
        });
        dialog.PopupCentered(new Vector2I(420,220));
    }
    private void RunSettingsSmoke()
    {
        T Find<T>(Node root,string name) where T:Node=>root.FindChild(name,true,false) as T??throw new Exception("Missing setting "+name);
        void Press(string name)=>Find<Button>(_settings,name).EmitSignal(Button.SignalName.Pressed);
        void Check(bool c,string s){if(!c)throw new Exception("Settings UI: "+s);GD.Print("PASS SETTINGS UI: "+s);}
        _tabs.CurrentTab=4;
        Find<LineEdit>(_settings,"DailyGoal").Text="14";Press("SaveGoal");
        Check(_view.Profile.Settings.DailyGoalMinutes==60,"invalid daily goal rejected");
        Find<LineEdit>(_settings,"DailyGoal").Text="90";Press("SaveGoal");
        Check(_view.Profile.Settings.DailyGoalMinutes==90,"daily goal saved");
#if DEBUG
        if(OS.IsDebugBuild())
        {
            var before=_view.Profile.Wallet;Press("Debug10");
            Check(_view.Profile.Wallet.Coins==before.Coins+10&&_view.Profile.Wallet.Eggs==before.Eggs+10,"debug resource preset");
        }
#endif
        if(!OS.IsDebugBuild()) Check(_settings.FindChild("DebugAdd",true,false)==null &&
            _settings.FindChild("Debug10",true,false)==null,"release resource controls absent");
        var old=_view.Profile.SelectedPetId;
        Press("Reset");Check(_view.Profile.SelectedPetId==old&&_view.Profile.Sessions.Length>0,"reset not applied before confirmation");
        _resetDialog!.EmitSignal(ConfirmationDialog.SignalName.Canceled);Check(_view.Profile.SelectedPetId==old,"cancel reset keeps progress");
        Press("Reset");_resetDialog!.EmitSignal(ConfirmationDialog.SignalName.Confirmed);
        Check(_view.Profile.Pets.Length==1&&_view.Profile.Pets[0].Name=="Toast"&&_view.Profile.SelectedPetId!=old&&
              _view.Profile.Wallet==new Wallet()&&_view.Profile.Sessions.Length==0&&_view.Profile.PurchaseReceipts.Length==0&&
              _view.Profile.Settings.DailyGoalMinutes==60,"confirmed reset recreates clean starter profile");
    }
}
