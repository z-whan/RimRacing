using System;
using System.IO;
using HarmonyLib;
using RimRacing.Integration;
using UnityEngine;
using Verse;

namespace RimRacing.IsoRimCompat;

// The start gantry in the 3D view: model-pack files (Compat/IsoRim/Models) drawn through IsoRim.Api. No ModelDef binds
// them, since the gantry is a one-cell building that spans whatever road it stands on. Reads the race, changes nothing.
[StaticConstructorOnStartup]
public static class Gantry3D
{
    const int Lamps=5;
    const float Spacing=.57f;   // as the 2D lamps (TimingBuilding.DrawAt)
    static IsoRim.ModelHandle post,beam,board,off,red,green;
    static bool failed;
    // A "glow" face is only unlit: the night overlay still darkens it. This additive halo is drawn after the overlay.
    static Material redHalo,greenHalo;
    // Read by the test probe: what was last drawn.
    public static int LastRed=-1;
    public static bool LastGreen;
    public static bool Enabled=true;   // the probe's A/B switch

    static Gantry3D()
    {
        try
        {
            if(!Cars3D.Active)return;
            var mod=LoadedModManager.GetMod<RimRacingMod>().Content;
            IsoRim.ModelHandle Load(string name)=>IsoRim.Api.LoadModel(mod,"Compat/IsoRim/Models/gantry_"+name+".obj")??throw new FileNotFoundException(name);
            post=Load("post");beam=Load("beam");board=Load("board");off=Load("lamp_off");red=Load("lamp_red");green=Load("lamp_green");
            redHalo=Halo(new Color(1,.16f,.1f));greenHalo=Halo(new Color(.2f,1,.4f));
            new Harmony("deltag.rimracing.isorim.gantry").Patch(AccessTools.Method(typeof(TimingBuilding),"DrawAt"),prefix:new HarmonyMethod(typeof(Gantry3D),nameof(Prefix)));
        }
        catch(Exception e){failed=true;Log.Warning("[RimRacing 3D] The start gantry stays 2D: "+e);}
    }

    static Material Halo(Color colour)
    {
        const int size=64;
        var pixels=new Color[size*size];
        for(int y=0;y<size;y++)for(int x=0;x<size;x++)
        {
            float d=Mathf.Clamp01(1-new Vector2(x-31.5f,y-31.5f).magnitude/31.5f);
            pixels[y*size+x]=new Color(1,1,1,.35f*d*d+.65f*Mathf.Clamp01((d-.55f)*6));   // bright lens, soft surround
        }
        var texture=new Texture2D(size,size,TextureFormat.RGBA32,false){name="RimRacing lamp halo",wrapMode=TextureWrapMode.Clamp};
        texture.SetPixels(pixels);texture.Apply(false,true);
        return new Material(ShaderDatabase.MoteGlow){name="RimRacing lamp halo",mainTexture=texture,color=colour};
    }

    static bool Prefix(TimingBuilding __instance,Vector3 loc)
    {
        if(failed || !Enabled || __instance is not StartGate gate || !Cars3D.Active || !IsoRim.Api.ModelsOn)return true;
        try{Draw(gate,loc);return false;}
        catch(Exception e){failed=true;Log.Warning("[RimRacing 3D] The start gantry falls back to 2D: "+e);return true;}
    }

    static void Draw(StartGate gate,Vector3 loc)
    {
        var map=gate.Map;
        var facing=gate.Rotation.FacingCell;
        var across=new IntVec3(-facing.z,0,facing.x);
        // The same span as the 2D gantry: the unbroken asphalt to both sides.
        bool Road(IntVec3 c)=>c.InBounds(map) && c.GetTerrain(map).defName=="RR_Asphalt";
        IntVec3 a=gate.Position,b=gate.Position;
        int width=1;
        var center=new Vector3(loc.x,0,loc.z);
        if(Road(a))
        {
            while(Road(a+across)){a+=across;width++;}
            while(Road(b-across)){b-=across;width++;}
            center=new Vector3((a.x+b.x+1)*.5f,0,(a.z+b.z+1)*.5f);
        }
        float yaw=gate.Rotation.AsAngle;
        var side=across.ToVector3();
        void Part(IsoRim.ModelHandle model,float offset)=>IsoRim.Api.DrawModel(model,center+side*offset,yaw,Vector3.one,Color.white);
        for(int i=0;i<width;i++)Part(beam,i-(width-1)*.5f);
        Part(board,0);
        Part(post,-(width*.5f+.26f));Part(post,width*.5f+.26f);

        var manager=map.GetComponent<RaceManager>();
        var weekend=manager.OwnsPack(gate)?manager.Weekend:null;
        int lit=weekend?.RedLights??0;
        bool ready=gate.Track!=null && (weekend==null || weekend.IsQualifying);
        float strength=Mathf.Lerp(.85f,.25f,map.skyManager.CurSkyGlow);
        for(int i=0;i<Lamps;i++)
        {
            float offset=(i-(Lamps-1)*.5f)*Spacing;
            Part(i<lit?red:ready?green:off,offset);
            var halo=i<lit?redHalo:ready?greenHalo:null;
            if(halo==null)continue;
            var colour=halo.color;
            if(Mathf.Abs(colour.a-strength)>.01f){colour.a=strength;halo.color=colour;}
            IsoRim.Api.DrawGlowCard(center+side*offset+Vector3.up*1.68f,.8f,halo);
        }
        LastRed=lit;LastGreen=ready;
    }
}
