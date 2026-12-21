using System;
using UnityEngine;
using Verse;
using RimRacing.Integration;

namespace RimRacing.IsoRimCompat;

// Derive a single shallow, bevelled strip from the exact red/white quads. The map
// owns the flat markings and their lifetime. No resampling of the race course.
[StaticConstructorOnStartup]
static class Kerbs3D
{
    static Material surface;
    static Kerbs3D()
    {
        if(!Cars3D.Active)return;
        StartGate.RenderKerbs=Draw;
    }

    static bool Draw(IntVec3 origin,Mesh red,Mesh white,Color redTint,Color whiteTint,ref Mesh relief)
    {
        if(!IsoRim.Api.ModelsOn)return false;
        try{
            if(surface==null){
                var shader=DefDatabase<ShaderDef>.GetNamedSilentFail("IsoRimSolid")?.Shader??throw new InvalidOperationException("IsoRimSolid");
                // Opaque vertex colour, after the terrain and before car shadows. Receives the map's night overlay.
                surface=new Material(shader){name="RimRacing kerb paint",color=Color.white,renderQueue=2400};
            }
            relief??=Build(red.vertices,white?.vertices??Array.Empty<Vector3>(),redTint,whiteTint);
            var at=new Vector3(origin.x,AltitudeLayer.FloorEmplacement.AltitudeFor(),origin.z);
            var m=Matrix4x4.TRS(at,Quaternion.identity,new Vector3(1,1/IsoRim.Api.HeightSquash,1));
            Graphics.DrawMesh(relief,IsoRim.Api.DrawnMatrix(m),surface,0);
            return true;
        }catch(Exception e){
            StartGate.RenderKerbs=null;
            Log.Warning("[RimRacing 3D] Kerbs stay flat: "+e);
            return false;
        }
    }

    static Mesh Build(Vector3[] red,Vector3[] white,Color redTint,Color whiteTint)
    {
        int size=red.Length+white.Length;
        var vertices=new Vector3[2*size];
        var colors=new Color[vertices.Length];
        var triangles=new int[18*(size/4)];
        int v=0,t=0;
        void End(Vector3 left,Vector3 right,Color paint){
            // Both shoulders face down. Width shrinks at the entry and exit,
            // bringing the crown back to the line height at the last cross-section.
            float amount=Mathf.Clamp01(((right-left).magnitude-.286f)/.123f);
            var rise=Vector3.up*(.019f*amount);
            var shade=paint*(1-.35f*amount);shade.a=1;
            vertices[v]=left;colors[v++]=shade;
            vertices[v]=Vector3.Lerp(left,right,.16f)+rise;colors[v++]=paint;
            vertices[v]=Vector3.Lerp(left,right,.84f)+rise;colors[v++]=paint;
            vertices[v]=right;colors[v++]=shade;
        }
        void Strip(Vector3[] p,Color paint){
            for(int i=0;i<p.Length;i+=4){
                int n=v;
                End(p[i],p[i+1],paint);
                End(p[i+3],p[i+2],paint);
                for(int j=n;j<n+3;j++){
                    triangles[t++]=j;triangles[t++]=j+1;triangles[t++]=j+5;
                    triangles[t++]=j+5;triangles[t++]=j+4;triangles[t++]=j;
                }
            }
        }
        Strip(red,redTint);
        Strip(white,whiteTint);
        var mesh=new Mesh{name="RimRacing kerb shoulders",indexFormat=UnityEngine.Rendering.IndexFormat.UInt32,
            vertices=vertices,colors=colors,triangles=triangles};
        mesh.RecalculateBounds();
        return mesh;
    }
}
