using Godot;
using FocusPet.Core;
using System;
using System.IO;

namespace FocusPet.Presentation;

public partial class Main : Control
{
    public override void _Ready()
    {
        var summary = GetNode<Label>("%Summary");
        var tabs = GetNode<TabContainer>("%Tabs");
        var smoke = Array.IndexOf(OS.GetCmdlineUserArgs(), "--smoke-test") >= 0;
        var testDir = smoke ? Path.Combine(Path.GetTempPath(), "focuspet-smoke-" + Guid.NewGuid().ToString("N")) : null;
        try
        {
            var path = smoke ? Path.Combine(testDir!, "profile.json") : ProjectSettings.GlobalizePath("user://profile.json");
            var profile = new ProfileStore(path).LoadOrCreate(DateTimeOffset.UtcNow);
            var companion = Array.Find(profile.Pets, pet => pet.Id == profile.SelectedPetId)!;
            summary.Text = $"{companion.Name}  ·  Level {companion.Level}\nCoins {profile.Wallet.Coins}  |  Essence {profile.Wallet.Essence}  |  Eggs {profile.Wallet.Eggs}";
            AddTab(tabs, "Home", "Foundation ready. Focus timer arrives in Stage 2.");
            AddTab(tabs, "Collection", $"Selected companion: {companion.Name}\nPet count: {profile.Pets.Length}");
            AddTab(tabs, "Shop", "Catalog and purchases arrive in a later stage.");
            AddTab(tabs, "Statistics", $"Saved sessions: {profile.Sessions.Length}");
            AddTab(tabs, "Settings", $"Daily goal: {profile.Settings.DailyGoalMinutes} minutes");
            GD.Print("FOCUSPET_STAGE1_READY");
        }
        catch (Exception exception)
        {
            summary.Text = "Profile could not be loaded. Existing data was not reset.";
            GD.PushError(exception.ToString());
            if (smoke) GetTree().Quit(1);
            return;
        }
        finally
        {
            if (testDir is not null && Directory.Exists(testDir)) Directory.Delete(testDir, recursive: true);
        }
        if (smoke) GetTree().Quit(0);
    }

    private static void AddTab(TabContainer tabs, string name, string placeholder)
    {
        var panel = new MarginContainer { Name = name };
        panel.AddThemeConstantOverride("margin_left", 16);
        panel.AddThemeConstantOverride("margin_top", 20);
        panel.AddChild(new Label { Text = placeholder, AutowrapMode = TextServer.AutowrapMode.WordSmart });
        tabs.AddChild(panel);
    }
}
