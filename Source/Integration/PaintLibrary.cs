using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;
using RimRacing.Core;
using UnityEngine;

namespace RimRacing.Integration;

// RRP1 masks have an index per texel, not a colour. The small table of linear
// four-way coverage values is independent of team colours. No engine calls in Resolve.
public sealed class PaintLibrary
{
    public const int Width=256,Height=768;
    static readonly object Gate=new();
    static PaintLibrary current;
    readonly string directory;
    readonly Dictionary<string,Mask> masks=new(StringComparer.Ordinal);
    public int Count=>masks.Count;
    internal int DataBytes {get;private set;}
    internal double LoadMs {get;private set;}

    public static PaintLibrary Open(string folder)
    {
        lock(Gate){
            if(current==null || current.directory!=folder)current=new PaintLibrary(folder);
            return current;
        }
    }
    internal PaintLibrary(string folder)
    {
        long start=System.Diagnostics.Stopwatch.GetTimestamp();
        directory=folder;
        using var file=File.OpenRead(Path.Combine(folder,"paint.rrp"));
        using var r=new BinaryReader(file);
        if(r.ReadUInt32()!=0x31505252 || r.ReadUInt16()!=Width || r.ReadUInt16()!=Height)
            throw new InvalidDataException("Expected RRP1 256x768");
        int count=r.ReadByte();
        var columns=new byte[Width*Height];
        for(int i=0;i<count;i++){
            var id=Encoding.ASCII.GetString(r.ReadBytes(r.ReadByte()));
            int size=r.ReadUInt16(),storedWidth=r.ReadUInt16(),bytes=r.ReadInt32();
            if(storedWidth!=Width && storedWidth!=Width/2)throw new InvalidDataException("Invalid mask width");
            if(id.Length==0 || size<1 || size>256 || bytes<1 || bytes>columns.Length+1024)
                throw new InvalidDataException("Livery record "+id);
            var weights=r.ReadBytes(size*4);
            if(weights.Length!=size*4)throw new EndOfStreamException();
            for(int k=0;k<weights.Length;k+=4)
                if(weights[k]+weights[k+1]+weights[k+2]+weights[k+3]!=255)
                    throw new InvalidDataException("Paint coverage "+id);
            byte[] compressed=r.ReadBytes(bytes);
            if(compressed.Length!=bytes)throw new EndOfStreamException();
            using var stream=new ZLibStream(new MemoryStream(compressed),CompressionMode.Decompress);
            stream.ReadExactly(columns.AsSpan(0,storedWidth*Height));
            if(stream.ReadByte()!=-1)throw new InvalidDataException("Mask too long");
            var indices=new byte[Width*Height];
            // Longitudinal stripes compress better in columns. Transpose once, not during painting.
            for(int y=0;y<Height;y++)for(int x=0;x<Width;x++){
                int column=x<storedWidth?x:Width-1-x;
                byte value=columns[column*Height+y];
                if(value>=size)throw new InvalidDataException("Invalid mask index "+id);
                indices[y*Width+x]=value;
            }
            masks.Add(id,new Mask(indices,weights));
            DataBytes+=weights.Length+indices.Length;
        }
        if(file.Position!=file.Length || !masks.ContainsKey("monochrome"))throw new InvalidDataException("Livery library");
        LoadMs=System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds;
    }

    public Mask this[string id]=>id!=null && masks.TryGetValue(id,out var mask)?mask:masks["monochrome"];
    internal bool Contains(string id)=>masks.ContainsKey(id);

    public sealed class Mask
    {
        readonly byte[] pixels,weights;
        internal Mask(byte[] indices,byte[] coverage){pixels=indices;weights=coverage;}
        public ReadOnlySpan<byte> Pixels=>pixels;
        // The sprite surface samples odd x and even y in the bottom-up texture (odd y before the flip).
        internal int MapIndex(int pixel)=>pixels[(pixel/128)*2*Width+(pixel%128)*2+1];

        static float Linear(int channel){
            float n=(channel&255)/255f;
            return n<=.04045f?n/12.92f:MathF.Pow((n+.055f)/1.055f,2.4f);
        }
        static byte Encode(float l)=>(byte)Math.Clamp((int)MathF.Round(255*(l<=.0031308f?12.92f*l:1.055f*MathF.Pow(l,1/2.4f)-.055f)),0,255);
        internal Vector3[] Mix(string[] colors)
        {
            Span<Vector3> paint=stackalloc Vector3[4];
            for(int i=0;i<4;i++){
                int v=Convert.ToInt32(colors[i].TrimStart('#'),16);
                paint[i]=new Vector3(Linear(v>>16),Linear(v>>8),Linear(v));
            }
            var table=new Vector3[weights.Length/4];
            for(int i=0;i<table.Length;i++)for(int c=0;c<4;c++)
                table[i]+=paint[c]*(weights[i*4+c]/255f);
            return table;
        }
        public Color32[] Resolve(string[] colors,bool studio=false)
        {
            var mixed=Mix(colors);
            var result=new Color32[mixed.Length];
            for(int i=0;i<mixed.Length;i++){
                var m=mixed[i];
                if(studio)m=new Vector3(ShowroomShading.DarkLift(m.x),ShowroomShading.DarkLift(m.y),ShowroomShading.DarkLift(m.z));
                result[i]=new Color32(Encode(m.x),Encode(m.y),Encode(m.z),255);
            }
            return result;
        }
    }
}
