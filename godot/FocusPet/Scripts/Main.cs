using Godot;
using FocusPet.Core;
using System;
using System.IO;
using System.Linq;

namespace FocusPet.Presentation;

/// <summary>Composition and navigation for the port. All session/economy mutations go through Core.</summary>
public partial class Main : Control
{
    private FocusSessionService _service = null!;
    private FocusView _view = null!;
    private TabContainer _tabs = null!;
    private Label _summary = null!;
    private VBoxContainer _home = null!, _collection = null!, _shop = null!, _stats = null!, _settings = null!;
    private Label? _timer;
    private ProgressBar? _progress;
    private string? _smokeDir;
    private bool _smoke, _ready, _backgrounded;
    private TestClock? _testClock;
    private double _calendarRefreshElapsed;
    private double _reminderRefreshElapsed;
    private AndroidReminders? _androidReminders;
    private DateOnly _calendarDay;
    private Guid? _historyDetailId;
    private DateOnly CalendarDay()=>DateOnly.FromDateTime((_testClock?.GetUtcNow()??DateTimeOffset.Now).DateTime);
    private enum Screen { Home, Setup, Active, Finish, Claim, Companion }
    private Screen _screen;
    private Session? _finished;
    private string? _notice;
    private ConfirmationDialog? _dialog;

    public override void _Ready()
    {
        using(var theme=CreateFocusTheme()) Theme=theme;
        RenderingServer.SetDefaultClearColor(new Color("#FFFDF0"));
        GetTree().AutoAcceptQuit = false;
        GetTree().QuitOnGoBack = false;
        _summary = GetNode<Label>("%Summary");
        _tabs = GetNode<TabContainer>("%Tabs");
        _smoke = Array.IndexOf(OS.GetCmdlineUserArgs(), "--smoke-test") >= 0;
        var path = ProjectSettings.GlobalizePath("user://profile.json");
        if (_smoke)
        {
            _smokeDir = Path.Combine(Path.GetTempPath(), "focuspet-smoke-" + Guid.NewGuid().ToString("N"));
            path = Path.Combine(_smokeDir, "profile.json");
            _testClock = new TestClock();
        }
        try
        {
            var store = new ProfileStore(path);
            _petService = new PetService(store, _testClock);
            _shopService = new ShopService(store, _testClock);
            _settingsService = new SettingsService(store, _testClock);
            var platformClock = DesktopClock.Create();
            GD.Print($"Focus clock: {platformClock.Source}");
            _service = new FocusSessionService(store, (TimeProvider?)_testClock ?? platformClock.Provider,
                _smoke ? _ => 0 : null, _smoke ? TimeZoneInfo.Utc : null,
                !_smoke && platformClock.IncludesSleep, _smoke ? null : platformClock.BootIdentity);
            _view = _service.Open();
            if (!_smoke) _androidReminders = AndroidReminders.Create();
            _home = AddTab("Home");
            _collection = AddTab("Collection");
            _shop = AddTab("Shop");
            _stats = AddTab("Statistics");
            _settings = AddTab("Settings");
            _screen = _view.Running != null ? Screen.Active : _view.Pending != null ? Screen.Finish : Screen.Home;
            _finished = _view.Pending;
            if (_screen == Screen.Home && _view.Profile.HatchDraft != null) _petScreen = PetScreen.Draft;
            else if (_screen == Screen.Home && _view.Profile.LastHatchedPetId != null)
            { _petScreen = PetScreen.Success; _tabs.CurrentTab = 1; }
            Render();
            _ready = true;
            GD.Print("FOCUSPET_STAGE1_READY");
            if (_smoke)
            {
                RunSmoke();
                GD.Print("FOCUSPET_STAGE2_READY");
                RunPetSmoke(store);
                GD.Print("FOCUSPET_STAGE3_READY");
                RunShopSmoke(store);
                GD.Print("FOCUSPET_STAGE4_READY");
                RunVisualSmoke();
                RunSettingsSmoke();
                GD.Print("FOCUSPET_STAGE5_READY");
                RunLifecycleSmoke();
                GD.Print("FOCUSPET_STAGE6_READY");
                QuitSmokeAfterFrames();
            }
        }
        catch (Exception exception) { ShowFailure(exception); }
    }

    private async void QuitSmokeAfterFrames()
    {
        // Allow queued nodes and native resources from the scripted interactions to be retired.
        await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
        await ToSignal(GetTree(),SceneTree.SignalName.ProcessFrame);
        GetTree().Quit(0);
    }

    public override void _ExitTree()
    {
        if (_smokeDir != null && Directory.Exists(_smokeDir)) Directory.Delete(_smokeDir, recursive: true);
    }

    public override void _Notification(int what)
    {
        if (!_ready)
        {
            if ((what == NotificationWMCloseRequest || what == NotificationWMGoBackRequest) && IsInsideTree())
                GetTree().Quit();
            return;
        }
        if (what == NotificationApplicationPaused) Run(OnBackground);
        else if (what == NotificationApplicationResumed) Run(OnForeground);
        else if (what == NotificationWMCloseRequest || what == NotificationWMGoBackRequest)
            Run(() => { _view = _service.CheckpointForExit(); SyncReminders(); GetTree().Quit(); });
    }

    private void OnBackground()
    {
        if (_backgrounded) return;
        var previousId = _view.Running?.Id;
        _view = _service.EnterBackground();
        _backgrounded = true;
        SyncReminders();
        if (previousId is { } id && _view.Running == null) Ended(_view, id);
    }

    private void OnForeground()
    {
        if (!_backgrounded) { SyncReminders(); return; }
        var previousId = _view.Running?.Id;
        _view = _service.ResumeFromBackground();
        _backgrounded = false;
        SyncReminders();
        if (previousId is { } id && _view.Running == null) Ended(_view, id);
        else if (_screen == Screen.Active) UpdateClock(_view.RemainingMilliseconds);
        else AdvanceUi(15);
    }

    private void RunLifecycleSmoke()
    {
        void Check(bool condition, string message)
        { if (!condition) throw new Exception("Lifecycle UI: " + message); GD.Print("PASS UI: " + message); }
        void Press(string name) => (_home.FindChild(name,true,false) as Button
            ?? throw new Exception("Missing UI node " + name)).EmitSignal(Button.SignalName.Pressed);
        // Stage 5 reset left a fresh profile. Explicitly move to Home before starting.
        _tabs.CurrentTab=0;
        Press("StartFocus");
        (_home.FindChild("Duration",true,false) as LineEdit)!.Text="5";
        Press("Begin");
        _testClock!.Advance(TimeSpan.FromMinutes(1));
        Notification((int)NotificationApplicationPaused);
        Notification((int)NotificationApplicationPaused);
        _testClock.MoveWall(TimeSpan.FromMinutes(4)); // Simulate sleep without monotonic ticks.
        Notification((int)NotificationApplicationResumed);
        Check(_screen==Screen.Finish && _view.Pending?.Reward.Xp==5,"background expiry with stopped monotonic clock");
        var pending=_view.Pending!.Reward;
        Notification((int)NotificationApplicationResumed);
        Check(_view.Pending?.Reward==pending,"repeated application resume preserves pending reward");
        Press("Continue");Press("Claim");
        Check(_view.Profile.Wallet.Experience==5,"background completion claim once");
        Press("StartFocus");Press("Begin");Press("PauseResume");
        Notification((int)NotificationApplicationPaused);
        _testClock.MoveWall(TimeSpan.FromHours(2));
        Notification((int)NotificationApplicationResumed);
        Check(_view.Profile.ActiveSession?.Paused==true&&_view.RemainingMilliseconds==25*60_000,"explicit pause survives lifecycle");
    }

    public override void _Process(double delta)
    {
        if (!_ready || _smoke || _backgrounded) return;
        AdvanceUi(delta);
        if (_androidReminders is not null && (_reminderRefreshElapsed += delta) >= 15)
            SyncReminders();
    }

    private void SyncReminders()
    {
        if (_androidReminders is null || _view is null) return;
        _reminderRefreshElapsed = 0;
        // Read the latest countdown rather than the cached view; there is no timer mutation here.
        var plan = FocusReminderPlan.From(_view, _service.Remaining(_view.Profile.ActiveSession));
        _androidReminders.Synchronize(plan, _view.Profile.ActiveSession is { Paused: true } paused
            ? paused.PausedRemainingMilliseconds : null);
        RefreshReminderControls(_home);
        RefreshReminderControls(_settings);
    }

    private void RefreshReminderControls(VBoxContainer? target)
    {
        if (target is null || _androidReminders is null) return;
        if (target.FindChild("ReminderStatus", true, false) is Label status)
            status.Text = _androidReminders.Status;
        if (target.FindChild("ExactReminder", true, false) is Button exact)
            exact.Visible = _androidReminders.WantsExactSettings;
    }

    private void AddReminderControls(VBoxContainer target)
    {
        if (_androidReminders is null)
        {
            if (Godot.OS.GetName() == "Android" && !_smoke)
                Say(target, "Focus reminders unavailable; your timer and rewards still work.", 16, "ReminderStatus");
            return;
        }
        Say(target, _androidReminders.Status, 16, "ReminderStatus");
        Action(target, "AllowReminders", "Focus notification settings", () => _androidReminders.RequestNotifications());
        var exact = Action(target, "ExactReminder", "Precise reminder settings", () => _androidReminders.RequestExact());
        exact.Visible = _androidReminders.WantsExactSettings;
    }

    private void AdvanceUi(double delta)
    {
        if (_screen == Screen.Active && _view.Profile.ActiveSession is { } active)
        {
            var remaining = _service.Remaining(active);
            if (remaining == 0 && !active.Paused) { Run(() => Ended(_service.Tick(), active.SessionId)); return; }
            UpdateClock(remaining);
        }
        else if ((_calendarRefreshElapsed += delta) >= 15)
        {
            _calendarRefreshElapsed = 0;
            if (_todayLabel != null && _goalProgress != null) RefreshDaily();
            var day=CalendarDay();
            if(day!=_calendarDay)
            {
                _calendarDay=day;
                if(_historyDetailId==null)RenderHistory();
            }
        }
    }

    private void UpdateClock(long remaining)
    {
        if (_timer == null || _progress == null || _view.Profile.ActiveSession == null) return;
        long seconds = remaining / 1000;
        _timer.Text = $"{seconds / 60:00}:{seconds % 60:00}";
        _progress.Value = 100d * (1 - remaining / (double)_view.Profile.ActiveSession.DurationMilliseconds);
    }

    private VBoxContainer AddTab(string name)
    {
        var scroll = new ScrollContainer { Name = name, HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        var box = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        box.AddThemeConstantOverride("separation", 12);
        scroll.AddChild(box);
        _tabs.AddChild(scroll);
        return box;
    }

    private static void Clear(Node parent)
    {
        foreach (Node child in parent.GetChildren()) { parent.RemoveChild(child); child.QueueFree(); }
    }

    private static Label Say(VBoxContainer target, string text, int size = 18, string? name = null)
    {
        var label = new Label { Text = text, AutowrapMode = TextServer.AutowrapMode.WordSmart };
        if (name != null) label.Name = name;
        label.AddThemeFontSizeOverride("font_size", size);
        target.AddChild(label);
        return label;
    }

    private Button Action(Container parent, string name, string text, Action action)
    {
        var b = new Button { Name = name, Text = text, CustomMinimumSize = new Vector2(0, 44),
            SizeFlagsHorizontal = SizeFlags.ExpandFill, TextOverrunBehavior=TextServer.OverrunBehavior.TrimEllipsis };
        b.Pressed += () => Run(action);
        parent.AddChild(b);
        return b;
    }

    private void Run(Action action)
    {
        try { action(); }
        catch (Exception e) { if (_smoke) throw; ShowFailure(e); }
    }

    private void ShowFailure(Exception e)
    {
        _summary.Text = "Unable to complete the operation. Existing save was not reset.";
        GD.PushError(e.ToString());
        _ready = false;
        if (_smoke) GetTree().Quit(1);
        else _tabs.Hide();
    }

    private void Render()
    {
        SyncReminders();
        _calendarDay=CalendarDay();
        var profile = _view.Profile;
        var pet = profile.Pets.Single(x => x.Id == profile.SelectedPetId);
        _summary.Text = $"{pet.Name}  ·  Level {pet.Level}\nCoins {profile.Wallet.Coins}  |  Essence {profile.Wallet.Essence}  |  Eggs {profile.Wallet.Eggs}";
        bool focusLocked = _screen is Screen.Active or Screen.Finish or Screen.Claim;
        bool hatchLocked = !focusLocked && (_view.Profile.HatchDraft != null || _petScreen == PetScreen.Success);
        // First enable the destination, then switch; a previously disabled tab cannot receive focus.
        if (focusLocked) { _tabs.SetTabDisabled(0, false); _tabs.CurrentTab = 0; }
        else if (hatchLocked) { _tabs.SetTabDisabled(1, false); _tabs.CurrentTab = 1; }
        for (int i = 0; i < _tabs.GetTabCount(); i++) _tabs.SetTabDisabled(i,
            focusLocked && i != 0 || hatchLocked && i != 1);
        _timer = null; _progress = null; _todayLabel = null; _goalProgress = null;
        Clear(_home);
        switch (_screen)
        {
            case Screen.Home: RenderHome(pet); break;
            case Screen.Setup: RenderSetup(); break;
            case Screen.Active: RenderActive(); break;
            case Screen.Finish: RenderFinish(); break;
            case Screen.Claim: RenderClaim(); break;
            case Screen.Companion: RenderCompanions(); break;
        }
        RenderCollection();
        RenderShop();
        RenderSettings();
        RenderHistory();
    }

    private Label? _todayLabel;
    private ProgressBar? _goalProgress;
    private void RefreshDaily()
    {
        var daily = _service.Summarize(_view.Profile);
        int goal = _view.Profile.Settings.DailyGoalMinutes;
        _todayLabel!.Text = $"{daily.TodayMinutes} / {goal} min focused today";
        _goalProgress!.MaxValue = goal;
        _goalProgress.Value = Math.Min(daily.TodayMinutes, goal);
    }

    private void RenderHome(Pet pet)
    {
        Say(_home, "Focus with your companion", 24);
        if (_notice != null) { Say(_home, _notice, 16); _notice = null; }
        PetCard(_home,pet, "ChooseCompanion", $"{pet.Name} · Lv {pet.Level}  (Choose)",
            () => { _screen = Screen.Companion; Render(); });
        _todayLabel = Say(_home, "", 22, "Today");
        _goalProgress = new ProgressBar { Name = "Goal" }; _home.AddChild(_goalProgress);
        RefreshDaily();
        Action(_home, "StartFocus", "Start focus", () => { _screen = Screen.Setup; Render(); });
        Say(_home, "Recent sessions", 22);
        var recent = _view.Profile.Sessions.Where(s => s.Status != SessionStatus.Running).OrderByDescending(s => s.StartedAt).Take(3).ToArray();
        if (recent.Length == 0) Say(_home, "No sessions yet.");
        foreach (var s in recent) HistoryRow(_home, s);
        Action(_home, "MoreHistory", "More...", () => { RenderHistory(); _tabs.CurrentTab = 3; });
    }

    private void RenderSetup()
    {
        Action(_home, "Back", "Back", () => { _screen = Screen.Home; Render(); });
        Say(_home, "Focus setup", 24);
        Say(_home, "What are you focusing on? (optional)");
        var label = new LineEdit { Name = "SessionLabel", PlaceholderText = "e.g. homework", MaxLength = 60 };
        _home.AddChild(label);
        Say(_home, "Duration (5–240 minutes)");
        var duration = new LineEdit { Name = "Duration", Text = "25", MaxLength = 3, VirtualKeyboardType = LineEdit.VirtualKeyboardTypeEnum.Number };
        _home.AddChild(duration);
        var presets = new HBoxContainer { Name = "Presets" }; _home.AddChild(presets);
        foreach (int value in new[] { 15, 25, 45, 60 }) Action(presets, "Preset" + value, $"{value}m", () => duration.Text = value.ToString());
        var validation = Say(_home, "", 16, "Validation");
        Action(_home, "Begin", "Begin session", () =>
        {
            if (!int.TryParse(duration.Text, out var minutes) || minutes is < 5 or > 240)
            { validation.Text = "Choose a whole number from 5 to 240."; return; }
            if (label.Text.Trim().Length > 60) { validation.Text = "Label must be at most 60 characters."; return; }
            _view = _service.Start(minutes, label.Text);
            _screen = Screen.Active; Render();
        });
    }

    private void RenderActive()
    {
        var running = _view.Running!;
        var active = _view.Profile.ActiveSession!;
        Say(_home, FocusSessionService.DisplayLabel(running.Label), 22);
        _timer = Say(_home, "", 58, "Countdown");
        _progress = new ProgressBar { Name = "Progress", ShowPercentage = false };
        _home.AddChild(_progress);
        UpdateClock(_view.RemainingMilliseconds);
        Say(_home, $"{running.Visual?.Name ?? "Your pet"} is cheering you on.");
        Art(_home,"FocusArt",running.Visual,_view.Profile.Pets.FirstOrDefault(p=>p.Id==running.Visual?.PetId),true,height:200);
        Action(_home, "PauseResume", active.Paused ? "Resume" : "Pause", () =>
        {
            _view = active.Paused ? _service.Resume() : _service.Pause();
            if (_view.Running == null) Ended(_view, running.Id); else Render();
        });
        Action(_home, "End", "End session", () => ConfirmEnd(false));
        AddReminderControls(_home);
    }

    private void ConfirmEnd(bool final)
    {
        if (_dialog != null) { RemoveChild(_dialog); _dialog.QueueFree(); }
        var dialog = new ConfirmationDialog
        {
            Name = "EndDialog", Title = final ? "Really end early?" : "End focus session?",
            DialogText = final ? "Sessions under 5 minutes earn no rewards. Focused minutes count toward the daily goal."
                : "Under 5 minutes earns no rewards. From 5 minutes, early rewards are 30% (minimum 1 each), no Egg.",
            OkButtonText = final ? "End anyway" : "Yes, end"
        };
        _dialog = dialog; AddChild(dialog);
        dialog.Confirmed += () => Run(() =>
        {
            if (_screen != Screen.Active || _view.Profile.ActiveSession is not { } active) return;
            long elapsed = active.DurationMilliseconds - _service.Remaining(active);
            if (!final && elapsed < 300_000) { ConfirmEnd(true); return; }
            Ended(_service.End(), active.SessionId);
        });
        dialog.PopupCentered(new Vector2I(400, 180));
    }

    private void Ended(FocusView view, Guid id)
    {
        if (_dialog != null) { RemoveChild(_dialog); _dialog.QueueFree(); _dialog = null; }
        _view = view;
        _finished = view.Profile.Sessions.First(s => s.Id == id);
        _screen = _finished.Status == SessionStatus.Cancelled ? Screen.Home : Screen.Finish;
        if (_finished.Status == SessionStatus.Cancelled) _notice = "Session ended before one minute. No reward was created.";
        Render();
    }

    private void RenderFinish()
    {
        var session = _finished ?? _view.Pending ?? throw new InvalidOperationException("Missing finished session.");
        Say(_home, "Session complete!", 26);
        Art(_home,"CelebrationArt",session.Visual,celebration:true,height:185);
        Say(_home, $"{FocusSessionService.DisplayLabel(session.Label)}\n{session.ActualMinutes} minutes focused.");
        Say(_home, session.Status == SessionStatus.Unclaimed ? "Your rewards are ready to claim." : "No rewards earned.");
        Action(_home, "Continue", session.Status == SessionStatus.Unclaimed ? "Continue to claim" : "Continue", () =>
        {
            _screen = session.Status == SessionStatus.Unclaimed ? Screen.Claim : Screen.Home; Render();
        });
    }

    private void RenderClaim()
    {
        var session = _view.Pending ?? throw new InvalidOperationException("Missing pending reward.");
        Say(_home, "Claim rewards", 26);
        _home.AddChild(new RewardBurstCanvas{Name="RewardBurst",Reward=session.Reward,CustomMinimumSize=new Vector2(0,84)});
        Rewards(_home, session.Reward);
        Action(_home, "Claim", "Claim rewards", () =>
        {
            _view = _service.Claim(session.Id);
            _finished = null; _screen = Screen.Home; Render();
        });
    }

    private static void Rewards(VBoxContainer box, Reward r)
    {
        Say(box, $"XP +{r.Xp}  ·  Coins +{r.Coins}\nEssence +{r.Essence}  ·  Eggs +{(r.Egg ? 1 : 0)}");
    }

    private static string Status(Session s) => s.EndedEarly || s.Status == SessionStatus.Cancelled ? "Ended early"
        : s.Status == SessionStatus.Unclaimed ? "Reward pending" : s.Status == SessionStatus.Running ? "In progress" : "Completed";
    private void HistoryRow(VBoxContainer box, Session s) => Action(box, "History_" + s.Id.ToString("N"),
        $"{FocusSessionService.Abbreviate(FocusSessionService.DisplayLabel(s.Label),20)}  ·  {s.ActualMinutes}m  ·  {Status(s)}",
        () => { _tabs.CurrentTab = 3; RenderHistory(s); });

    private void RenderHistory(Session? detail = null)
    {
        Clear(_stats);
        _historyDetailId=detail?.Id;
        if (detail != null)
        {
            Action(_stats, "BackHistory", "Back", () => RenderHistory());
            Say(_stats, FocusSessionService.DisplayLabel(detail.Label), 24);
            Say(_stats, $"{Status(detail)}\nStarted: {detail.StartedAt.ToLocalTime():g}\nEnded: {detail.EndedAt?.ToLocalTime():g}\nPlanned: {detail.PlannedMinutes}m\nActual: {detail.ActualMinutes}m");
            Say(_stats, $"Companion: {detail.Visual?.Name ?? "—"}\nSaved look: {detail.Visual?.LookKey ?? "—"}\nBackground: {detail.Visual?.BackgroundKey ?? "plain"}");
            Art(_stats,"HistoryArt",detail.Visual,backgroundOnly:true,height:140);
            if(detail.Status==SessionStatus.Claimed) Rewards(_stats, detail.Reward);
            else if(detail.Status==SessionStatus.Unclaimed) Say(_stats,"Rewards are waiting to be claimed.");
            else Say(_stats,"No completion rewards were granted."); return;
        }
        var summary = _service.Summarize(_view.Profile);
        Say(_stats, "Focus statistics", 24);
        Say(_stats, $"Lifetime: {summary.LifetimeMinutes}m · Claimed sessions: {summary.ClaimedSessions}\nStreak: {summary.Streak} days · Longest: {summary.LongestStreak} days");
        foreach (var s in _view.Profile.Sessions.OrderByDescending(s => s.StartedAt)) HistoryRow(_stats, s);
    }

    // Exercises the real scene's buttons, text inputs, clock and state transitions using a disposable save.
    private void RunSmoke()
    {
        T Find<T>(Node root, string name) where T : Node =>
            root.FindChild(name, true, false) as T ?? throw new Exception("Missing UI node " + name);
        void Press(string name) => Find<Button>(_home, name).EmitSignal(Button.SignalName.Pressed);
        void Check(bool condition, string message) { if (!condition) throw new Exception("UI: " + message); GD.Print("PASS UI: " + message); }
        Press("StartFocus");
        var duration = Find<LineEdit>(_home, "Duration");
        duration.Text = "3"; Press("Begin");
        Check(_screen == Screen.Setup && Find<Label>(_home, "Validation").Text.Length > 0, "reject invalid time");
        duration.Text = "5"; Find<LineEdit>(_home, "SessionLabel").Text = "UI smoke";
        Press("Begin");
        Check(_screen == Screen.Active && _tabs.IsTabDisabled(3), "start and lock navigation");
        _testClock!.Advance(TimeSpan.FromMinutes(2)); Press("PauseResume");
        _testClock.Advance(TimeSpan.FromHours(1)); Check(_view.Profile.ActiveSession!.Paused && _view.RemainingMilliseconds == 180_000, "pause");
        Press("PauseResume"); _testClock.Advance(TimeSpan.FromMinutes(3)); AdvanceUi(0);
        Check(_screen == Screen.Finish && _view.Pending?.Reward.Xp == 5, "natural finish");
        Press("Continue"); Check(Find<RewardBurstCanvas>(_home,"RewardBurst").ParticleCount>0,"reward particle plan bound to claim scene"); Press("Claim"); Check(_screen == Screen.Home && _view.Profile.Wallet.Experience == 5, "claim once and return home");
        Press("MoreHistory");
        var id = _view.Profile.Sessions.Single().Id;
        Find<Button>(_stats, "History_" + id.ToString("N")).EmitSignal(Button.SignalName.Pressed);
        Check(Find<Button>(_stats, "BackHistory") != null, "history details");
        _tabs.CurrentTab = 0; Press("StartFocus"); Press("Preset15"); Press("Begin");
        _testClock.Advance(TimeSpan.FromMinutes(1)); Press("End");
        _dialog!.EmitSignal(ConfirmationDialog.SignalName.Confirmed);
        _dialog!.EmitSignal(ConfirmationDialog.SignalName.Confirmed);
        Check(_screen == Screen.Finish && _finished?.Status == SessionStatus.NoReward, "early end double confirmation");
        Press("Continue"); Check(_screen == Screen.Home && _view.Profile.Wallet.Experience == 5, "no reward below five");
    }

    private sealed class TestClock : TimeProvider
    {
        private DateTimeOffset _now = DateTimeOffset.Parse("2026-12-28T00:00:00Z");
        private long _ticks;
        public override DateTimeOffset GetUtcNow() => _now;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => _ticks;
        public void Advance(TimeSpan amount) { _now += amount; _ticks += amount.Ticks; }
        public void MoveWall(TimeSpan amount) => _now += amount;
    }
}
