using System;
using System.Threading;
using RimRacing.Core;

namespace RimRacing.Presentation;

internal enum PitCue { Loosen, Tighten }

internal struct PitCueState
{
    internal const int LoosenTick=13, TightenTick=99;
    int serviceTick;

    internal int Observe(PitPhase phase,int tick,bool emit)
    {
        int previous=serviceTick;
        serviceTick=phase==PitPhase.Service?tick:0;
        if(!emit || phase!=PitPhase.Service)return 0;
        bool Crossed(int milestone)=>previous<milestone && tick>=milestone && tick-milestone<=6;
        return (Crossed(LoosenTick)?1:0) | (Crossed(TightenTick)?2:0);
    }
}

// One producer (game thread) and one consumer (the existing native stream).
internal sealed class PitMixer(float[][] bank,int carCount)
{
    internal static readonly string[] ClipNames={"loosen_035","tighten_035"};
    const int Capacity=64;
    readonly Cue[] queue=new Cue[Capacity];
    readonly Voice[] voices=new Voice[24];
    readonly int[] generations=new int[carCount];
    int head,tail,epoch;
    float volume;
    struct Voice { internal Cue Cue; internal int Cursor; }
    readonly record struct Cue(int Car,int Clip,int Epoch,int Generation,float Left,float Right);

    internal void Volume(float value)=>Volatile.Write(ref volume,value);
    internal void Clear()=>Interlocked.Increment(ref epoch);
    internal void Cancel(int car)=>Interlocked.Increment(ref generations[car]);
    internal bool Enqueue(int car,PitCue cue,V position,V listener,double height,double range,float width)
    {
        var delta=position-listener;
        double ratio=Math.Sqrt(delta.Dot(delta)+height*height)/range;
        if(ratio>=1)return false;
        double gain=.54*Math.Pow(1-ratio,2)/(1+Math.Pow(ratio/.24,2));
        double pan=Math.Clamp(delta.X/Math.Max(7,ratio*range),-.95,.95)*width;
        int index=tail;
        if(index-Volatile.Read(ref head)>=Capacity)return false;
        queue[index%Capacity]=new(car,(int)cue,epoch,generations[car],
            (float)(gain*Math.Sqrt((1-pan)*.5)),(float)(gain*Math.Sqrt((1+pan)*.5)));
        Volatile.Write(ref tail,index+1);
        return true;
    }
    bool Valid(Cue cue,int current)=>cue.Epoch==current && cue.Generation==Volatile.Read(ref generations[cue.Car]);
    internal void Render(Span<float> pcm)
    {
        int current=Volatile.Read(ref epoch);
        float gain=Volatile.Read(ref volume);
        for(int i=0;i<voices.Length;i++)
            if(voices[i].Cursor!=0 && !Valid(voices[i].Cue,current))voices[i]=default;
        int end=Volatile.Read(ref tail);
        for(int read=head;read!=end;read++){
            var cue=queue[read%Capacity];
            if(!Valid(cue,current) || gain<=0)continue;
            for(int i=0;i<voices.Length;i++){
                if(voices[i].Cursor!=0)continue;
                voices[i]=new(){Cue=cue,Cursor=1};
                break;
            }
        }
        Volatile.Write(ref head,end);
        bool mixed=false;
        for(int i=0;i<voices.Length;i++){
            ref var voice=ref voices[i];
            if(voice.Cursor==0)continue;
            var clip=bank[voice.Cue.Clip];
            int start=voice.Cursor-1, count=Math.Min(clip.Length-start,pcm.Length/2);
            float left=voice.Cue.Left*gain,right=voice.Cue.Right*gain;
            for(int frame=0;frame<count;frame++){
                float sample=clip[start+frame];
                pcm[frame*2]+=sample*left;
                pcm[frame*2+1]+=sample*right;
            }
            mixed|=gain>0;
            voice.Cursor=start+count==clip.Length?0:voice.Cursor+count;
        }
        if(mixed)for(int i=0;i<pcm.Length;i++){
            float magnitude=Math.Abs(pcm[i]);
            if(magnitude>.80f)pcm[i]=MathF.CopySign(.80f+.18f*(1-.18f/(magnitude-.62f)),pcm[i]);
        }
    }
}
