using Godot;
using FocusPet.Core;
using System;
using System.Linq;

namespace FocusPet.Presentation;

/// <summary>Original vector placeholder artwork. Data keys and layer geometry are independent of eventual licensed textures.</summary>
public partial class PetVisualCanvas : Control
{
    public PetVisual? Snapshot { get; set; }
    public Pet? Live { get; set; }
    public bool Interactive { get; set; }
    public bool ShowBackground { get; set; }=true;
    public bool BackgroundOnly { get; set; }
    public bool Egg { get; set; }
    public bool Celebrate { get; set; }
    private readonly PetBubblePolicy _policy=new();
    private readonly Random _random=new();
    private double _elapsed,_motionLeft,_motionLength,_bubbleLeft,_bubbleLength,_nextAmbient,_celebration;
    private PetAction _motion;
    private PetExpression _bubble=PetExpressions.Neutral;
    private bool _wasVisible;
    public PetExpression Bubble=>_bubble;
    public override void _Ready()
    {
        MouseFilter=Interactive?MouseFilterEnum.Stop:MouseFilterEnum.Ignore;
        _nextAmbient=InitialDelay();
        _celebration=Celebrate?1.1:0;
    }
    private double InitialDelay()=>_random.Next(15000,30001)/1000d;
    public override void _Process(double delta)
    {
        if(!IsVisibleInTree())
        {
            if(_wasVisible){_bubbleLeft=0;_bubble=PetExpressions.Neutral;_motionLeft=0;_nextAmbient=InitialDelay();}
            _wasVisible=false;return;
        }
        _wasVisible=true;
        Step(delta);QueueRedraw();
    }
    public void Step(double delta)
    {
        _elapsed+=Math.Max(0,delta);
        _motionLeft=Math.Max(0,_motionLeft-delta);
        _celebration=Math.Max(0,_celebration-delta);
        if(_bubbleLeft>0&&(_bubbleLeft=Math.Max(0,_bubbleLeft-delta))==0)_bubble=PetExpressions.Neutral;
        if(Live!=null&&(_nextAmbient-=delta)<=0)
        {
            _nextAmbient=_random.Next(30000,60001)/1000d;
            var expression=PetExpressions.Choose(PetExpressions.ForState(Live.Mood,Live.Energy),
                Live.EnabledExpressions,ExpressionContext.Ambient,_random.Next);
            if(_bubbleLeft==0&&_motionLeft==0&&_policy.CanShowAmbient(expression,(long)Time.GetTicksMsec())&&_random.NextDouble()<.25)
                ShowBubble(expression,2,true);
        }
    }
    public void Play(PetAction action)
    {
        if(!Interactive||Live==null)return;
        var (baseline,context)=PetExpressions.ForAction(action);
        ShowBubble(PetExpressions.Choose(baseline,Live.EnabledExpressions,context,_random.Next),1.6,false);
        StartMotion(action);
    }
    public void ShowTired()=>ShowBubble(PetExpressions.Tired,1.6,false);
    private void Tap()
    {
        if(!Interactive)return;
        if(PetExpressions.ShouldShowTap(_random.NextDouble()))
            ShowBubble(PetExpressions.Choose(PetExpressions.Happy,Live?.EnabledExpressions,ExpressionContext.Pet,_random.Next),1.6,false);
        StartMotion(_random.Next(2)==0?PetAction.Pet:PetAction.Play);
    }
    private void StartMotion(PetAction action)
    {
        _motion=action;_motionLength=_motionLeft=action switch{PetAction.Pet=>.36,PetAction.Play=>.52,_=>.62};
    }
    private void ShowBubble(PetExpression expr,double length,bool ambient)
    {
        if(expr==PetExpressions.Neutral)return;
        _bubble=expr;_bubbleLeft=_bubbleLength=length;
        if(ambient)_policy.RecordAmbientBubble((long)Time.GetTicksMsec());
        else _policy.RecordBubble((long)Time.GetTicksMsec());
        QueueRedraw();
    }
    public override void _GuiInput(InputEvent e)
    {
        if(Interactive&&e is InputEventMouseButton{ButtonIndex:MouseButton.Left,Pressed:true})
        {Tap();AcceptEvent();}
    }
    private static uint Hash(string? key)
    {
        uint h=2166136261;
        foreach(char c in key??"plain")h=unchecked((h^c)*16777619);
        return h;
    }
    private static Color Tint(string? key,float saturation,float value)=>Color.FromHsv((Hash(key)%360)/360f,saturation,value);
    public override void _Draw()
    {
        var background=ShowBackground?Snapshot?.BackgroundKey??"plain":"plain";
        DrawRect(new Rect2(Vector2.Zero,Size),background=="plain"?new Color("#C7EBFA"):Tint(background,.19f,.97f));
        if(background!="plain")
        {
            var motif=Tint(background,.40f,.82f);motif.A=.22f;
            var hash=Hash(background);
            for(int y=12;y<Size.Y;y+=27)for(int x=12;x<Size.X;x+=30)
            {
                if((hash&1)==0)DrawCircle(new Vector2(x+(y%2)*5,y),4,motif);
                else DrawColoredPolygon([new(x,y-5),new(x+5,y),new(x,y+5),new(x-5,y)],motif);
            }
        }
        if(BackgroundOnly)return;
        float scale=Math.Max(.05f,Math.Min(Size.X/180f,Size.Y/155f));
        float idle=-3f*(1-Mathf.Cos((float)(_elapsed*2*Math.PI/2.2)))/2;
        float rotation=0, squash=1, dy=idle;
        if(_motionLeft>0)
        {
            float t=(float)(1-_motionLeft/_motionLength),wave=Mathf.Sin(t*Mathf.Pi);
            if(_motion==PetAction.Pet)rotation=Mathf.Sin(t*Mathf.Tau*2)*.052f*wave;
            else if(_motion==PetAction.Play){dy-=12*Mathf.Abs(Mathf.Sin(t*Mathf.Tau));squash+=.04f*wave;}
            else {dy+=3*wave;squash-=.01f*wave;}
        }
        if(_celebration>0)dy-=12*Mathf.Abs(Mathf.Sin((float)(_celebration/1.1*Math.PI*2)));
        DrawSetTransform(Size/2+new Vector2(0,(25f+dy)*scale),rotation,new Vector2(scale*squash,scale/squash));
        var ink=new Color("#273746");
        var main=Egg?new Color("#FFF9B7"):Tint(Snapshot?.LookKey,.30f,.95f);
        if(Egg)
        {
            DrawSetTransform(Size/2+new Vector2(0,dy*scale),rotation,new Vector2(scale,scale*1.23f));
            DrawCircle(Vector2.Zero,41,ink);DrawCircle(Vector2.Zero,38,main);
            DrawCircle(new Vector2(-12,-8),5,new Color("#E498D0"));
            DrawCircle(new Vector2(15,8),7,new Color("#8672B1"));
        }
        else
        {
            DrawCircle(new Vector2(37,14),21,ink);DrawCircle(new Vector2(37,14),18,main);
            DrawColoredPolygon([new(-42,-16),new(-42,-57),new(-12,-34),new(14,-34),new(42,-57),new(42,-16)],ink);
            DrawColoredPolygon([new(-39,-21),new(-39,-50),new(-14,-29),new(14,-29),new(39,-50),new(39,-21)],main);
            DrawCircle(Vector2.Zero,43,ink);DrawCircle(Vector2.Zero,40,main);
            DrawCircle(new Vector2(-14,-3),4,ink);DrawCircle(new Vector2(14,-3),4,ink);
            DrawCircle(new Vector2(-24,8),5,new Color("#E498D0"));DrawCircle(new Vector2(24,8),5,new Color("#E498D0"));
            DrawArc(new Vector2(0,9),7,0,Mathf.Pi,12,ink,2,true);
            if(Snapshot?.AccessoryKey is { } key)
            {
                var spec=ShopCatalog.Accessories.FirstOrDefault(x=>x.Key==key);
                if(spec!=null)
                {
                    // Same normalized placement as the source; independent vector symbol instead of copied PNG.
                    var pos=new Vector2((spec.CenterX-.5f)*90,(spec.CenterY-.5f)*90-10);
                    float radius=Math.Clamp(spec.WidthFraction*24,5,24);
                    var color=Tint(key,.62f,.83f);
                    var points=Enumerable.Range(0,10).Select(i=>pos+Vector2.FromAngle(i*Mathf.Pi/5)*(i%2==0?radius:radius*.45f)).ToArray();
                    DrawColoredPolygon(points,color);
                }
                else DrawCircle(new Vector2(0,27),8,new Color("#E498D0"));
            }
        }
        DrawSetTransform(Vector2.Zero);
        if(_bubbleLeft>0&&_bubble!=PetExpressions.Neutral)
        {
            var font=ThemeDB.FallbackFont;int size=14;
            var lines=_bubble.Text.Split('\n');float width=lines.Max(x=>font.GetStringSize(x,HorizontalAlignment.Left,-1,size).X)+20;
            var rect=new Rect2(new Vector2((Size.X-width)/2,5),new Vector2(width,lines.Length*18+10));
            float entrance=Math.Clamp((float)((_bubbleLength-_bubbleLeft)/.22),0,1);
            float easing=1-(1-entrance)*(1-entrance), stretch=.9f+.1f*easing;
            Color paper=new("#FFFDF0");paper.A=easing;ink.A=easing;
            DrawSetTransform(rect.GetCenter()*(1-stretch),0,new Vector2(stretch,stretch));
            DrawRect(rect,paper);DrawRect(rect,ink,false,1.5f);
            for(int i=0;i<lines.Length;i++)DrawString(font,rect.Position+new Vector2(10,18+18*i),lines[i],HorizontalAlignment.Left,-1,size,ink);
            DrawSetTransform(Vector2.Zero);
        }
    }
}
