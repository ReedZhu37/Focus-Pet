namespace FocusPet.Core;

public static class FocusRewards
{
    public static int EggChance(int minutes, int streak)
    {
        int baseChance = minutes >= 60 ? 6 : minutes >= 45 ? 4 : minutes >= 25 ? 2 : 1;
        return Math.Min(100, baseChance + Math.Min(3, Math.Max(0, streak) / 4));
    }

    public static (Reward Reward, int EggMisses) Calculate(int minutes, bool early, int streak,
        int priorMisses, Func<int, int> nextRandom)
    {
        if (minutes is < 0 or > 240) throw new ArgumentOutOfRangeException(nameof(minutes));
        if (priorMisses < 0) throw new ArgumentOutOfRangeException(nameof(priorMisses));
        if (minutes < 5) return (new Reward(), priorMisses);
        int Draw(int limit)
        {
            int value = nextRandom(limit);
            if (value < 0 || value >= limit) throw new InvalidOperationException("Random source returned an invalid value.");
            return value;
        }
        int essence = Math.Clamp(Math.Clamp(minutes * 8 / 100, 1, 5) + Draw(3) - 1, 1, 5);
        int coins = minutes + Draw(4), xp = minutes;
        var misses = priorMisses == int.MaxValue ? int.MaxValue : priorMisses + 1;
        bool egg = !early && (misses >= 10 || Draw(100) < EggChance(minutes, streak));
        if (early)
        {
            xp = Math.Max(1, xp * 30 / 100);
            coins = Math.Max(1, coins * 30 / 100);
            essence = Math.Max(1, essence * 30 / 100);
        }
        return (new Reward(xp, coins, essence, egg), egg ? 0 : misses);
    }
}
