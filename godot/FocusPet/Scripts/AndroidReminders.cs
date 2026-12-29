using Godot;
using FocusPet.Core;
using System;

namespace FocusPet.Presentation;

/// <summary>Android-only adapter. Notification failures never interrupt core timer commands.</summary>
internal sealed class AndroidReminders
{
    private readonly JavaClass _bridge;
    private readonly GodotObject _context, _activity;
    private int _lastMode = -1;
    private bool _logged;

    private AndroidReminders(JavaClass bridge, GodotObject context, GodotObject activity)
    { _bridge = bridge; _context = context; _activity = activity; }

    internal static AndroidReminders? Create()
    {
        if (Godot.OS.GetName() != "Android") return null;
        try
        {
            var runtime = Engine.GetSingleton("AndroidRuntime");
            var context = runtime?.Call("getApplicationContext").AsGodotObject();
            var activity = runtime?.Call("getActivity").AsGodotObject();
            var bridge = JavaClassWrapper.Wrap("com.focuspet.notifications.FocusNotificationBridge");
            if (bridge is not null && context is not null && activity is not null)
                return new AndroidReminders(bridge, context, activity);
            GD.PushWarning("Android notification bridge unavailable. Focus timer remains functional.");
        }
        catch (Exception e) { GD.PushWarning($"Android notification bridge unavailable: {e.GetType().Name}"); }
        return null;
    }

    private Variant? Invoke(string method, params Variant[] args)
    {
        try
        {
            var result = _bridge.Call(method, args);
            if (JavaClassWrapper.GetException() is not null)
                throw new InvalidOperationException("Android notification API rejected the call.");
            return result;
        }
        catch (Exception e)
        {
            if (!_logged) { GD.PushWarning($"Android notification API unavailable: {e.GetType().Name}"); _logged = true; }
            return null;
        }
    }

    private int ResultMode(Variant? value) => value is Variant result && result.VariantType == Variant.Type.Int
        ? result.AsInt32() : -1;

    public void Synchronize(FocusReminderPlan? plan, long? pausedRemaining = null)
    {
        if (plan is not null)
            _lastMode = ResultMode(Invoke("schedule", _context, plan.SessionId.ToString("D"), plan.RemainingMilliseconds));
        else if (pausedRemaining is > 0)
            _lastMode = ResultMode(Invoke("showPaused", _context, pausedRemaining.Value));
        else
        {
            var cancelled = ResultMode(Invoke("cancel", _context));
            _lastMode = cancelled < 0 ? cancelled : ResultMode(Invoke("mode", _context));
        }
    }

    public void RequestNotifications() => Invoke("requestNotifications", _activity);
    public void RequestExact() => Invoke("requestExact", _activity);

    public string Status => _lastMode switch
    {
        0 => "Focus reminders are off. Enable notifications if desired.",
        1 => "Focus reminders enabled (timing may be delayed by Android).",
        2 => "Precise focus reminders permitted by Android.",
        _ => "Focus reminders unavailable; your timer and rewards still work."
    };
    public bool WantsExactSettings => _lastMode == 1;
}
