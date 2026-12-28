namespace FocusPet.Core;

public sealed class SettingsService(ProfileStore store, TimeProvider? clock=null)
{
    private readonly TimeProvider _clock=clock??TimeProvider.System;
    private static void CheckAvailable(Profile p)
    {
        if(p.ActiveSession!=null||p.HatchDraft!=null||p.Sessions.Any(s=>s.Status==SessionStatus.Unclaimed))
            throw new InvalidOperationException("Finish the current session or customization first.");
    }
    // Upstream store clamps direct calls; UI separately rejects values outside the range.
    public Profile SetDailyGoal(int minutes)=>store.Update(p=>
    {
        CheckAvailable(p);return p with {Settings=p.Settings with {DailyGoalMinutes=Math.Clamp(minutes,15,240)}};
    });
    // Replacement is one atomic profile transaction and only invoked after explicit UI confirmation.
    public Profile Reset()=>store.Update(p=>{CheckAvailable(p);return Profile.Create(_clock.GetUtcNow());});
#if DEBUG
    public Profile AddDebugResources(int coins,int essence,int eggs)=>store.Update(p=>
    {
        CheckAvailable(p);
        static int Add(int balance,int amount)=>(int)Math.Min(int.MaxValue,(long)balance+Math.Max(0,amount));
        return p with {Wallet=p.Wallet with {Coins=Add(p.Wallet.Coins,coins),Essence=Add(p.Wallet.Essence,essence),Eggs=Add(p.Wallet.Eggs,eggs)}};
    });
#endif
}
