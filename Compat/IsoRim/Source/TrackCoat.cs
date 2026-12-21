using System;
using RimRacing.Integration;
using UnityEngine;
using Verse;

namespace RimRacing.IsoRimCompat;

// Draw only a thin reflection over the existing body. Reuse the placing and
// vertex buffers so the highlight follows the same pose as the body.
[StaticConstructorOnStartup]
internal static class TrackCoat
{
    static Material satin,gloss;
    static bool unavailable;
    internal static int Drawn;

    // No direct reference to the contract on older versions of the optional API.
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    static bool Compatible()=>IsoRim.Api.FigureShaderContract==1;

    internal static void Draw(Mesh mesh,Matrix4x4 placement,PaintFinish finish)
    {
        if(unavailable)return;
        try{
            if(gloss==null){
                if(IsoRim.Api.Version<62 || !Compatible()){unavailable=true;return;}
                var shader=DefDatabase<ShaderDef>.GetNamedSilentFail("RR_TrackCoat")?.Shader
                    ??throw new InvalidOperationException("Missing track paint shader");
                satin=new Material(shader);
                satin.SetFloat("_RRFinish",0);
                gloss=new Material(shader);
                gloss.SetFloat("_RRFinish",1);
            }
            Graphics.DrawMesh(mesh,placement,finish==PaintFinish.Gloss?gloss:satin,0);
            Drawn++;
        }catch(Exception e){
            unavailable=true;
            Log.Warning("[RimRacing 3D] Showing matte paint: "+e.Message);
        }
    }

    internal static void Release()
    {
        if(satin!=null)UnityEngine.Object.Destroy(satin);
        if(gloss!=null)UnityEngine.Object.Destroy(gloss);
        satin=gloss=null;
    }
}
