using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Verse;

namespace RimRacing.Showroom;

// Local exhibition only. Ribbons follow authored paths in car space, with a softer turbulent wake.
internal sealed partial class ShowroomRenderer
{
    internal bool Tunnel {get;private set;}
    internal float Spin {get;private set;}
    internal bool Braking=>brakeTime>0;
    float lastFrame,brakeTime,travel;
    readonly Dictionary<string,Vector3> axles=new();
    Mesh flow;
    Texture2D plume;
    Material smoke;
    Vector3[] points;
    Color[] tint;
    const int Lanes=8,Steps=64,Sparks=62;

    internal void ToggleTunnel()
    {
        Tunnel=!Tunnel;Dirty=true;
        Spin=travel=brakeTime=0;
        lastFrame=Time.realtimeSinceStartup;
        if(!Tunnel || flow!=null)return;
        foreach(var g in parts.Where(p=>p.Data.Module.StartsWith("Wheel_",StringComparison.Ordinal)).GroupBy(p=>p.Data.Module)){
            var bounds=g.First().Mesh.bounds;
            foreach(var p in g)bounds.Encapsulate(p.Mesh.bounds);
            axles[g.Key]=bounds.center;
        }
        // One narrow alpha profile for soft edges on the vapour and a hot core on the sparks.
        plume=Texture("Smoke cross-section",32,1);
        var ramp=new Color[32];
        for(int i=0;i<ramp.Length;i++){
            float r=(i-15.5f)/15.5f;
            ramp[i]=new Color(1,1,1,MathF.Exp(-6*r*r));
        }
        plume.SetPixels(ramp);plume.Apply(false,false);
        smoke=new Material(ShaderDatabase.Transparent){mainTexture=plume};
        int count=Lanes*Steps+Sparks;
        var uv=new Vector2[count*4];
        points=new Vector3[count*4];tint=new Color[points.Length];
        var indices=new int[count*6];
        for(int i=0;i<count;i++){
            int j=6*i,k=4*i;
            uv[k+1]=uv[k+2]=new Vector2(1,0);
            indices[j]=k;indices[j+1]=k+1;indices[j+2]=k+2;
            indices[j+3]=k;indices[j+4]=k+2;indices[j+5]=k+3;
        }
        flow=new Mesh{name="Studio airflow",vertices=points,colors=tint,uv=uv,
            normals=Enumerable.Repeat(Vector3.up,points.Length).ToArray(),triangles=indices};
    }

    internal void Brake(){if(Tunnel)brakeTime=.95f;}
    internal void StepTunnel()
    {
        if(!Tunnel)return;
        float now=Time.realtimeSinceStartup,dt=now-lastFrame;
        if(dt<1f/45)return;
        lastFrame=now;dt=Math.Min(dt,.08f);
        brakeTime=Math.Max(0,brakeTime-dt);
        Spin=(Spin+dt*620*(1-.86f*MathF.Sin(brakeTime/.95f*MathF.PI)))%360;
        travel=(travel+dt*2.8f)%48;
        Dirty=true;
    }

    void DrawFlow(Vector3 eye)
    {
        int at=0;
        void Ribbon(Vector3 a,Vector3 b,float width,Color start,Color end,bool join=false){
            var side=Vector3.Cross(eye,b-a).normalized*width;
            points[at]=join?points[at-1]:a-side;points[at+1]=join?points[at-2]:a+side;points[at+2]=b+side;points[at+3]=b-side;
            tint[at]=tint[at+1]=start;tint[at+2]=tint[at+3]=end;at+=4;
        }
        // A vertical rake on the centre plane: one ground trace and seven above the nose.
        // Smooth lifts follow the nose, airbox and rear wing. Only the wake rolls up.
        static float Ramp(float t){t=Mathf.Clamp01(t);return t*t*(3-2*t);}
        for(int lane=0;lane<Lanes;lane++){
            Vector3 prior=default;
            float alpha=0;
            for(int i=0;i<=Steps;i++){
                float z=2.25f-4.5f*i/Steps;
                float wake=Ramp((-z-1.26f)/.82f);
                float phase=(z+travel)*MathF.PI*2;
                float lift=.145f*Ramp((1.94f-z)/.79f)+.17f*Ramp((1.4f-z)/1.35f)
                    +.20f*Ramp((.92f-z)/.94f)-.067f*Ramp((-z-.22f)/.67f)
                    +.05f*Ramp((-z-.92f)/.45f)-.055f*wake;
                float y=lane==0?.014f+.072f*wake:
                    .145f*lane+lift*(1-.135f*(lane-1));
                float eddy=.5f*(MathF.Sin(phase+lane*.74f)+MathF.Sin(phase*1.5f+lane));
                var p=new Vector3(.018f*wake*MathF.Cos(phase+lane),y+.032f*wake*eddy,z);
                float edge=Ramp((2.25f-MathF.Abs(z))/.34f);
                float strength=edge*(.395f+.12f*MathF.Cos(phase*.75f)+.05f*eddy)*(1-.38f*wake);
                if(i>0){
                    float w=.016f+.006f*Ramp((1.3f-z)/2.6f)+.026f*wake;
                    Ribbon(prior,p,w,new(.84f,.98f,1,alpha),new(.84f,.98f,1,strength),i>1);
                }
                prior=p;alpha=strength;
            }
        }
        for(int i=0;i<Sparks;i++){
            float age=(.95f-brakeTime)*1.85f-i*.013f;
            float side=i%2==0?1:-1;
            float t=Mathf.Clamp01(age);
            float length=.86f+.38f*MathF.Sin(i*32.3f);
            var start=new Vector3(side*(.24f+t*(.28f+.16f*MathF.Sin(i*4.7f))),.027f+.18f*MathF.Abs(MathF.Sin(5*t))*(1-t),-1.09f-t*length);
            float a=age>0 && Braking?Math.Min(1,(1-t)*2):0;
            Ribbon(start,start+new Vector3(side*.026f,.014f,-.13f)*length,.012f,new(1,.94f,.55f,a),new(1,.31f,.03f,0));
        }
        flow.vertices=points;flow.colors=tint;flow.RecalculateBounds();
    }
}
