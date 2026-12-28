namespace FocusPet.Core;
public enum ParticleKind { XP, Coin, Essence, Egg }
public record RewardParticle(ParticleKind Kind,int Amount,float Intensity);
public static class RewardParticlePlan
{
    public static IReadOnlyList<RewardParticle> Create(Reward reward)
    {
        var result=new List<RewardParticle>();
        if(reward.Xp>0)result.Add(new(ParticleKind.XP,reward.Xp,.6f+.4f*Math.Clamp(reward.Xp,0,240)/240f));
        for(int i=0;i<Math.Clamp(reward.Coins,0,24);i++)result.Add(new(ParticleKind.Coin,1,1));
        for(int i=0;i<Math.Max(0,reward.Essence);i++)result.Add(new(ParticleKind.Essence,1,1));
        if(reward.Egg)result.Add(new(ParticleKind.Egg,1,1));
        return result;
    }
}
