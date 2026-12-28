namespace FocusPet.Core;

[Flags]
public enum ExpressionContext { Ambient=1, Pet=2, Play=4, Rest=8 }
public record PetExpression(string Key, string Name, string Text, ExpressionContext Contexts=0, bool Learnable=false);
public static class PetExpressions
{
    public static readonly PetExpression Neutral=new("neutral","Neutral","");
    public static readonly PetExpression Happy=new("happy","Happy","(^_^)");
    public static readonly PetExpression Excited=new("excited","Excited","(^o^)");
    public static readonly PetExpression Sleepy=new("sleepy","Sleepy","(-_-) zzz");
    public static readonly PetExpression Tired=new("tired","Tired","(>_<)");
    public static IReadOnlyList<PetExpression> Learnable { get; } = Array.AsReadOnly<PetExpression>([
        new("a_curious","Curious","( .  , .)",ExpressionContext.Ambient,true),
        new("b_surprised","Surprised","(> . <)",ExpressionContext.Ambient|ExpressionContext.Play,true),
        new("c_calm_cat","Calm cat","/\\_/\\\n(='_' )",ExpressionContext.Ambient|ExpressionContext.Rest,true),
        new("d_happy","Happy","꒰ˊᗜˋ* ꒱",ExpressionContext.Ambient|ExpressionContext.Pet,true),
        new("e_excited","Excited","(>⩊<)",ExpressionContext.Ambient|ExpressionContext.Play,true),
        new("f_sleepy","Sleepy","꒰っ˕ -｡꒱",ExpressionContext.Ambient|ExpressionContext.Rest,true),
        new("g_sad","Sad","꒰ ◞ ‸ ◟ ꒱",ExpressionContext.Ambient|ExpressionContext.Rest,true),
        new("h_pout","Pout","૮꒰⩌’︿’⩌｡꒱ა",ExpressionContext.Ambient|ExpressionContext.Pet|ExpressionContext.Play,true)
    ]);
    public static PetExpression ForState(int mood,int energy)=>energy<=20?Tired:mood>=75?Happy:Neutral;
    public static (PetExpression Base,ExpressionContext Context) ForAction(PetAction action)=>action switch
    {
        PetAction.Pet=>(Happy,ExpressionContext.Pet), PetAction.Play=>(Excited,ExpressionContext.Play),
        PetAction.Rest=>(Sleepy,ExpressionContext.Rest), _=>throw new ArgumentOutOfRangeException(nameof(action))
    };
    public static PetExpression Choose(PetExpression baseline,IEnumerable<string>? enabled,ExpressionContext context,Func<int,int> random)
    {
        var keys=enabled?.ToHashSet(StringComparer.Ordinal)??[];
        var options=Learnable.Where(x=>keys.Contains(x.Key)&&(x.Contexts&context)!=0).ToArray();
        if(options.Length==0)return baseline;
        return baseline==Neutral||random(2)==1 ? options[random(options.Length)] : baseline;
    }
    public static bool ShouldShowTap(double probabilitySample)=>probabilitySample>=0&&probabilitySample<0.20;
}
public sealed class PetBubblePolicy
{
    private readonly Queue<long> _ambient=new();
    private long? _last;
    public bool CanShowAmbient(PetExpression expression,long now)
    {
        while(_ambient.Count>0&&now-_ambient.Peek()>=300_000)_ambient.Dequeue();
        return expression!=PetExpressions.Neutral&&(!_last.HasValue||now-_last.Value>=45_000)&&_ambient.Count<3;
    }
    public void RecordBubble(long now)=>_last=now;
    public void RecordAmbientBubble(long now){RecordBubble(now);_ambient.Enqueue(now);}
}
