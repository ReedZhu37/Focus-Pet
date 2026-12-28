using Godot;
using FocusPet.Core;
using System;
using System.Linq;

namespace FocusPet.Presentation;
public partial class Main
{
    private PetVisualCanvas? _detailVisual;
    private static Color Ink=>new("#242625");
    private static StyleBoxFlat Box(Color color,int radius=6)
    {
        var s=new StyleBoxFlat{BgColor=color,BorderColor=new Color("#273746")};
        s.SetCornerRadiusAll(radius);s.SetBorderWidthAll(1);
        s.ContentMarginLeft=12;s.ContentMarginRight=12;s.ContentMarginTop=8;s.ContentMarginBottom=8;
        return s;
    }
    private static Theme CreateFocusTheme()
    {
        var theme=new Theme{DefaultFontSize=16};
        theme.SetColor("font_color","Label",Ink);
        theme.SetColor("font_color","Button",Ink);
        theme.SetColor("font_hover_color","Button",Ink);
        theme.SetColor("font_pressed_color","Button",Ink);
        theme.SetColor("font_disabled_color","Button",new Color("#626A69"));
        void Style(string name,string type,Color color,int radius=6)
        {
            using var style=Box(color,radius);
            theme.SetStylebox(name,type,style);
        }
        Style("panel","PanelContainer",new Color("#E7E2D0"),8);
        Style("normal","Button",new Color("#E498D0"));
        Style("hover","Button",new Color("#F1B6DF"));
        Style("pressed","Button",new Color("#C185AB"));
        Style("disabled","Button",new Color("#D6D1BF"));
        theme.SetColor("font_color","LineEdit",Ink);theme.SetColor("caret_color","LineEdit",Ink);
        theme.SetColor("font_placeholder_color","LineEdit",new Color("#626A69"));
        Style("normal","LineEdit",new Color("#FFFDF0"));
        Style("panel","TabContainer",new Color("#FFFDF0"),8);
        Style("tab_selected","TabContainer",new Color("#8672B1"),4);
        Style("tab_unselected","TabContainer",new Color("#E7E2D0"),4);
        theme.SetColor("font_selected_color","TabContainer",Colors.White);
        theme.SetColor("font_unselected_color","TabContainer",Ink);
        theme.SetColor("font_color","CheckBox",Ink);
        theme.SetColor("font_pressed_color","CheckBox",Ink);
        Style("background","ProgressBar",new Color("#D6D1BF"),5);
        Style("fill","ProgressBar",new Color("#8672B1"),5);
        theme.SetColor("font_color","ProgressBar",Ink);
        theme.SetConstant("separation","VBoxContainer",10);
        return theme;
    }
    private static PetVisual Snapshot(Pet p)=>new(p.Id,p.Name,p.Species,p.LookKey,p.AppearanceData,p.AccessoryKey,p.BackgroundKey);
    private PetVisualCanvas Art(VBoxContainer parent,string name,PetVisual? snapshot,Pet? live=null,bool interactive=false,
        bool background=true,bool egg=false,bool celebration=false,bool backgroundOnly=false,int height=145)
    {
        var visual=new PetVisualCanvas{Name=name,Snapshot=snapshot,Live=live,Interactive=interactive,ShowBackground=background,
            Egg=egg,Celebrate=celebration,BackgroundOnly=backgroundOnly,CustomMinimumSize=new Vector2(0,height)};
        parent.AddChild(visual);return visual;
    }
    private void PetCard(VBoxContainer parent,Pet pet,string id,string title,Action action)
    {
        var card=new PanelContainer();
        parent.AddChild(card);
        var layout=new HBoxContainer();card.AddChild(layout);
        var art=new PetVisualCanvas{Name="Art_"+id,Snapshot=Snapshot(pet),Live=pet,ShowBackground=false,
            CustomMinimumSize=new Vector2(112,94)};layout.AddChild(art);
        var data=new VBoxContainer{SizeFlagsHorizontal=SizeFlags.ExpandFill};layout.AddChild(data);
        var b=Action(data,id,title,action);b.TextOverrunBehavior=TextServer.OverrunBehavior.TrimEllipsis;
        var bar=new ProgressBar{MaxValue=100,Value=pet.Experience%100,ShowPercentage=false,CustomMinimumSize=new Vector2(0,14)};
        data.AddChild(bar);
        Say(data,$"{pet.Experience%100} / 100 XP",13);
    }
    private void RunVisualSmoke()
    {
        void Check(bool c,string s){if(!c)throw new Exception("Visual UI: "+s);GD.Print("PASS VISUAL UI: "+s);}
        _tabs.CurrentTab=0;Render();
        var pet=_view.Profile.Pets.Single(x=>x.Id==_view.Profile.SelectedPetId);
        Check(_home.FindChild("Art_ChooseCompanion",true,false) is PetVisualCanvas card&&card.Snapshot?.PetId==pet.Id,"companion card uses current selected pet");
        _tabs.CurrentTab=1;_petScreen=PetScreen.Detail;_detailId=pet.Id;Render();
        Check(_detailVisual!=null&&_detailVisual.Snapshot?.BackgroundKey==pet.BackgroundKey&&_detailVisual.Snapshot.AccessoryKey==pet.AccessoryKey,"detail art uses per-pet background and equipped accessory");
        _detailVisual!.Play(PetAction.Play);
        Check(_detailVisual.Bubble!=PetExpressions.Neutral,"interactive expression shown");
        _detailVisual.Step(1.7);
        Check(_detailVisual.Bubble==PetExpressions.Neutral,"transient expression expires");
        var historical=_view.Profile.Sessions.First();_tabs.CurrentTab=3;RenderHistory(historical);
        Check(_stats.FindChild("HistoryArt",true,false) is PetVisualCanvas h&&h.Snapshot?.BackgroundKey==historical.Visual?.BackgroundKey&&h.BackgroundOnly,"history preview uses saved background not live pet");
        _tabs.CurrentTab=0;Render();_testClock!.Advance(TimeSpan.FromDays(1));AdvanceUi(15);
        Check(_todayLabel?.Text.StartsWith("0 /")==true&&_service.Summarize(_view.Profile).LifetimeMinutes>0,"midnight refresh resets daily progress, preserves cumulative");
    }
}
