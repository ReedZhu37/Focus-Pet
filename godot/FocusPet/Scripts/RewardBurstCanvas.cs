using Godot;
using FocusPet.Core;
using System;
using System.Linq;

namespace FocusPet.Presentation;
public partial class RewardBurstCanvas : Control
{
    public Reward Reward {get;set;}=new();
    private RewardParticle[] _particles=[];
    private double _time;
    public int ParticleCount=>_particles.Length;
    public override void _Ready(){MouseFilter=MouseFilterEnum.Ignore;_particles=RewardParticlePlan.Create(Reward).ToArray();}
    public override void _Process(double delta)
    {
        _time+=delta;QueueRedraw();
        if(_time>.82+.024*_particles.Length)SetProcess(false);
    }
    public override void _Draw()
    {
        var center=Size/2;
        for(int i=0;i<_particles.Length;i++)
        {
            float t=(float)((_time-i*.024)/.82);
            if(t<0||t>=1)continue;
            var particle=_particles[i];float ease=1-(1-t)*(1-t);
            var pos=center+Vector2.FromAngle(i*2.39996f)*Math.Min(70,Size.X*.34f)*ease;
            var color=particle.Kind switch{ParticleKind.Coin=>new Color("#F6C657"),ParticleKind.Essence=>new Color("#8DDCCB"),ParticleKind.Egg=>new Color("#E498D0"),_=>new Color("#8672B1")};
            color.A=Mathf.Sin(t*Mathf.Pi)*particle.Intensity;
            if(particle.Kind==ParticleKind.XP)DrawString(ThemeDB.FallbackFont,pos,"+"+particle.Amount+" XP",HorizontalAlignment.Left,-1,16,color);
            else DrawCircle(pos,9*(.45f+.55f*Mathf.Sin(t*Mathf.Pi)),color);
        }
    }
}
