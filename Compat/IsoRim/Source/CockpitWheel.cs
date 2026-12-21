using System;
using System.Collections.Generic;
using UnityEngine;
using Verse;

namespace RimRacing.IsoRimCompat;

// One close-up assembly, in thousandths of a cell relative to the column. The race mesh
// has its own 52-triangle wheel. Only the current driver's car swaps that part out.
[StaticConstructorOnStartup]
internal static class CockpitWheel
{
    static Mesh shell;
    static Texture2D weave;
    static Material material;
    internal static int Triangles {get;private set;}
    static float lastLight=-1;

    internal static void Draw(Matrix4x4 pose,float sky)
    {
        if(shell==null)Build();
        float light=.58f+.42f*Mathf.Clamp01(sky);
        if(Mathf.Abs(lastLight-light)>.015f){
            material.color=new Color(light,light,light,1);lastLight=light;
        }
        Graphics.DrawMesh(shell,pose,material,0);
    }
    internal static void Release()
    {
        if(shell!=null)UnityEngine.Object.Destroy(shell);
        if(weave!=null)UnityEngine.Object.Destroy(weave);
        if(material!=null)UnityEngine.Object.Destroy(material);
        shell=null;weave=null;material=null;lastLight=-1;
    }

    static Color RGB(int hex)=>new Color32((byte)(hex>>16),(byte)(hex>>8),(byte)hex,255);

    static void Build()
    {
        var points=new List<Vector3>();var colors=new List<Color>();var uv=new List<Vector2>();var indices=new List<int>();
        var black=RGB(0x0c1116);var rim=RGB(0x323d49);var metal=RGB(0x95a4ad);
        var ice=RGB(0xe3f0e9);var carbon=RGB(0x38414a);var grip=RGB(0x252b30);
        var teal=RGB(0x30e5bd);var gold=RGB(0xffb031);var scarlet=RGB(0xfc4236);
        var blue=RGB(0x5699ff);var violet=RGB(0xba89ff);
        // Left half of the atlas is a two-over-two twill. Right half is plain white for the hardware.
        weave=new Texture2D(512,256,TextureFormat.RGBA32,true){name="RimRacing wheel weave",filterMode=FilterMode.Trilinear};
        var tex=new Color32[512*256];
        for(int y=0;y<256;y++)for(int x=0;x<512;x++){
            bool over=((x/2+y/2)&3)<2;
            int strand=(over?x:y)%2;
            byte l=x>=256?(byte)255:(byte)((over?150:95)+(strand==0?0:43));
            tex[y*512+x]=new Color32(l,l,l,255);
        }
        weave.SetPixels32(tex);weave.Apply(true,true);
        var shader=DefDatabase<ShaderDef>.GetNamed("IsoRimSolidTex").Shader;
        material=new Material(shader){mainTexture=weave,name="RimRacing cockpit controls"};
        material.SetFloat("_LightMode",0);
        int Vertex(Vector3 v,Color color,bool woven=false)
        {
            points.Add(v*.001f);colors.Add(color);
            uv.Add(woven?new Vector2(.25f+(v.x+v.y*.32f)*.00275f,.5f+(v.y-v.x*.32f)*.0055f):new Vector2(.75f,.5f));
            return points.Count-1;
        }
        void Tri(int a,int b,int c){indices.Add(a);indices.Add(b);indices.Add(c);}
        void Quad(Vector3 a,Vector3 b,Vector3 c,Vector3 d,Color col,Color end){
            int i=Vertex(a,col);Vertex(b,col);Vertex(c,end);Vertex(d,end);Tri(i,i+1,i+2);Tri(i,i+2,i+3);
        }
        void Plate(Vector2[] edge,float z,float depth,Color face,Color side,bool woven=false)
        {
            int first=points.Count;
            var centre=Vector2.zero;
            foreach(var p in edge)centre+=p;
            centre/=edge.Length;
            Vertex(new(centre.x,centre.y,z),face,woven);
            foreach(var p in edge)Vertex(new(p.x,p.y,z),face,woven);
            for(int i=0;i<edge.Length;i++){
                int j=(i+1)%edge.Length;
                Tri(first,first+j+1,first+i+1);
                if(depth==0)continue;
                var a=edge[i];var b=edge[j];
                Quad(new(a.x,a.y,z),new(b.x,b.y,z),new(b.x,b.y,z+depth),new(a.x,a.y,z+depth),side,black);
            }
        }
        void Strip(float x,float y,float w,float h,float z,Color col){
            Quad(new(x-w,y-h,z),new(x-w,y+h,z),new(x+w,y+h,z),new(x+w,y-h,z),col,col);
        }
        Vector2 Polar(float a)=>new(Mathf.Sin(a),Mathf.Cos(a));
        void Disk(float x,float y,float r,float z,Color col,int n=12){
            var edge=new Vector2[n];
            for(int i=0;i<n;i++)edge[i]=new Vector2(x,y)+Polar(2*Mathf.PI*i/n)*r;
            Plate(edge,z,0,col,col);
        }
        void Dial(float x,float y,float r,float angle,Color color)
        {
            Disk(x,y,r+1,-2,black,20);
            for(int i=0;i<12;i++){
                var d=Polar(i*Mathf.PI/6);var s=new Vector2(-d.y,d.x)*.42f;
                var a=new Vector2(x,y)+d*(r+.2f);var b=a+d*(i%3==0?2.5f:1.4f);
                Vector3 P(Vector2 p)=>new(p.x,p.y,-2.3f);
                var c=i%3==0?ice:metal;
                Quad(P(a-s),P(b-s),P(b+s),P(a+s),c,c);
            }
            Disk(x,y,r,-2.5f,color,16);Disk(x,y,r*.78f,-3,rim);
            var dir=Polar(angle);var ortho=new Vector2(dir.y,-dir.x);
            var center=new Vector2(x,y);
            Plate(new[]{center+dir*r*.89f,center+dir*r*.28f+ortho*2,center-dir*r*.68f+ortho*1.9f,
                         center-dir*r*.68f-ortho*1.9f,center+dir*r*.28f-ortho*2},-7,3.8f,black,metal);
            Disk(x+dir.x*r*.52f,y+dir.y*r*.52f,1.08f,-7.3f,ice,6);
        }
        void Button(float x,float y,float r,Color col){
            Disk(x,y,r+1.6f,-1,black);
            Disk(x,y,r+.74f,-2,metal);
            Disk(x,y,r,-3.4f,col);
            Strip(x,y+r*.61f,r*.48f,.35f,-3.6f,Color.Lerp(col,ice,.55f));
        }
        // Chamfered central plate, narrow lower bridge, two thumb shelves.
        Vector2[] outline={new(-66,26),new(-56,35),new(-39,37),new(39,37),new(56,35),new(66,26),
            new(65,-17),new(44,-48),new(36,-50),new(-36,-50),new(-44,-48),new(-65,-17)};
        Plate(outline,0,14,carbon,rim,true);
        Plate(new Vector2[]{new(-46,21),new(-42,25),new(42,25),new(46,21),new(46,-20),new(43,-23),
              new(-43,-23),new(-46,-20)},-1.2f,1.2f,black,metal);
        Strip(0,25,37,.45f,-1.5f,rim);
        Strip(0,31,40,3.8f,-1,black);
        for(int i=-1;i<=1;i++)Dial(i*25,-36,8.1f,(i+1)*.91f-.54f,i<0?blue:i==0?gold:teal);
        for(int s=-1;s<=1;s+=2)
        {
            // Shift paddles behind the grips and a pair of shorter clutch paddles below.
            Vector2 Q(float x,float y)=>new(s*x,y);
            Plate(new[]{Q(47,10),Q(66,35),Q(86,45),Q(98,41),Q(98,12),Q(91,-7),Q(62,-8)},17,4,rim,black);
            Plate(new[]{Q(54,-17),Q(90,-19),Q(90,-37),Q(80,-46),Q(55,-39)},18,4,carbon,black,true);
            Strip(s*89,37,4,.87f,16.8f,ice);
            if(s>0)Strip(s*89,37,.66f,4,16.7f,ice);
            Plate(new[]{Q(48,15),Q(56,34),Q(77,34),Q(88,24),Q(79,9),Q(53,6)},.3f,12,carbon,rim,true);
            Plate(new[]{Q(46,-33),Q(72,-26),Q(83,-37),Q(79,-44),Q(43,-42)},1,10,carbon,black,true);
            // Sculpted rubber. Successive cross sections leave a real opening for each hand.
            (float x,float y,float r,float z)[] rows={(73,35,5,6),(82,30,9,4),(86,20,11,1),(84,10,10,2),
                (82,2,8,4),(83,-9,9,4),(84,-23,10,3),(81,-34,11,2),(77,-42,8,3),(71,-44,4,5)};
            Vector3 Handle(int i,int j){
                var (x,y,r,z)=rows[i];float a=j*Mathf.PI/4;
                return new Vector3(s*(x+Mathf.Sin(a)*r),y,z-Mathf.Cos(a)*r*1.12f);
            }
            for(int i=0;i<rows.Length-1;i++)for(int j=0;j<8;j++){
                Color Rubber(int k)=>Color.Lerp(black,grip,.72f+.28f*Mathf.Cos(k*Mathf.PI/4));
                Quad(Handle(i,j),Handle(i+1,j),Handle(i+1,j+1),Handle(i,j+1),Rubber(j),Rubber(j+1));
            }
            Button(s*66,23,4.9f,s<0?violet:scarlet);
            Button(s*53,12,4.5f,s<0?gold:teal);
            Button(s*53,-3,4.5f,s<0?scarlet:blue);
            Button(s*52,-18,4,s<0?teal:ice);
            Strip(s*64,4,4.5f,8.5f,-1,black);
            for(int i=0;i<7;i++)Strip(s*64,10-2*i,3.7f,.8f,-3.5f,i==3?gold:i%2==0?metal:rim);
            // Ribbed rubber and a single coloured reference on each thumb grip.
            for(int k=0;k<5;k++){
                float y=-9-k*3;
                Strip(s*(83+k*.25f),y,5.4f,.64f,-7.6f,k==0?rim:grip);
            }
            Strip(s*84,19,6,.97f,-11,teal);
            Strip(s*45,-33,2.8f,1,-1,metal);
            Disk(s*43,30,1.8f,-1.5f,metal,8);
            Strip(s*43,30,1,.32f,-1.9f,black);
        }
        Triangles=indices.Count/3;
        shell=new Mesh{name="RimRacing close wheel",vertices=points.ToArray(),colors=colors.ToArray(),
            uv=uv.ToArray(),triangles=indices.ToArray()};
        shell.RecalculateNormals();shell.RecalculateBounds();
    }
}
