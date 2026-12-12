using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace RimRacing.Core;

public sealed record FileIssue(string Code,IssueSeverity Severity,string Path,string Detail=null);

public sealed class CircuitFileResult {
    public TrackDesign Design {get;init;}
    public string Name {get;init;}
    public string Description {get;init;}
    public string Kind {get;init;}="design";
    public int Version {get;init;}
    public List<FileIssue> Issues {get;}=new();
    public bool Ok=>Design!=null && !Issues.Any(i=>i.Severity==IssueSeverity.Error);
}

// RimRacing open circuit exchange format, version 1. External text is untrusted:
// every field is bounded and only circuit geometry and supported facility
// options are read. Nothing in a file can name defs, paths or code.
public static class CircuitFile {
    public const string Format="rimracing-circuit";
    public const int Version=1,MaxBytes=65536,MaxPoints=80,MaxCoordinate=250,MaxSpan=250,MaxPolyline=3000,MaxSize=200,MaxNameLength=48,MaxDescriptionLength=400;
    static readonly HashSet<string> topLevel=new(){"format","version","name","description","kind","width","style","direction","points","timing","pit","gravel","viewing","solved","notes","comment","author"};
    static readonly HashSet<string> pointKeys=new(){"x","z","width","shape","size","comment","note"};
    static readonly string[] forbidden={"def","thing","path","file","url","uri","script","code","exec","command","resource","texture","sound","assembly","type","class","mod","save"};
    static bool Forbidden(string key){
        var k=key.ToLowerInvariant();
        return forbidden.Any(f=>k==f || k.StartsWith(f) || k.EndsWith(f));
    }
    static string Clean(string text,int max){
        if(text==null)return null;
        var sb=new StringBuilder();
        foreach(char c in text){if(sb.Length>=max)break;if(!char.IsControl(c) || c==' ')sb.Append(c);}
        return sb.ToString().Trim();
    }

    public static CircuitFileResult Read(string text){
        var issues=new List<FileIssue>();
        CircuitFileResult Fail(string code,string path="$",string detail=null){
            var r=new CircuitFileResult();r.Issues.AddRange(issues);r.Issues.Add(new(code,IssueSeverity.Error,path,detail));return r;
        }
        if(string.IsNullOrWhiteSpace(text))return Fail("Empty");
        if(Encoding.UTF8.GetByteCount(text)>MaxBytes)return Fail("TooLarge","$",MaxBytes.ToString(CultureInfo.InvariantCulture));
        // Accept text copied with a Markdown fence around the JSON.
        text=text.Trim();
        if(text.StartsWith("```")){
            int open=text.IndexOf('\n');int close=text.LastIndexOf("```",StringComparison.Ordinal);
            if(open>0 && close>open)text=text.Substring(open+1,close-open-1).Trim();
        }
        JsonDocument doc;
        try{doc=JsonDocument.Parse(text,new JsonDocumentOptions{MaxDepth=8,AllowTrailingCommas=true,CommentHandling=JsonCommentHandling.Skip});}
        catch(JsonException e){return Fail("Syntax","$",FormattableString.Invariant($"line {e.LineNumber+1}, byte {e.BytePositionInLine+1}"));}
        using(doc){
            var root=doc.RootElement;
            if(root.ValueKind!=JsonValueKind.Object)return Fail("NotObject");
            foreach(var prop in root.EnumerateObject()){
                if(Forbidden(prop.Name))return Fail("Forbidden","$."+prop.Name);
                if(!topLevel.Contains(prop.Name))issues.Add(new("Unknown",IssueSeverity.Warning,"$."+prop.Name));
            }
            if(!root.TryGetProperty("format",out var format) || format.ValueKind!=JsonValueKind.String || format.GetString()!=Format)
                return Fail("Format","$.format",Format);
            if(!root.TryGetProperty("version",out var version) || !Integer(version,out int v))return Fail("Version","$.version");
            if(v!=Version)return Fail("UnsupportedVersion","$.version",v.ToString(CultureInfo.InvariantCulture));
            string name=null,description=null,kind="design";
            if(root.TryGetProperty("name",out var n)){
                if(n.ValueKind!=JsonValueKind.String)return Fail("Type","$.name","string");
                name=Clean(n.GetString(),MaxNameLength);
            }
            if(root.TryGetProperty("description",out var desc)){
                if(desc.ValueKind!=JsonValueKind.String)return Fail("Type","$.description","string");
                description=Clean(desc.GetString(),MaxDescriptionLength);
            }
            if(root.TryGetProperty("kind",out var k)){
                if(k.ValueKind!=JsonValueKind.String || k.GetString() is not ("design" or "build"))return Fail("Value","$.kind","design|build");
                kind=k.GetString();
            }
            int width=7;
            if(root.TryGetProperty("width",out var w)){
                if(!Integer(w,out width) || width<DesignSolver.MinWidth || width>DesignSolver.MaxWidth || width%2==0)
                    return Fail("Width","$.width","3,5,7,9,11,13");
            }
            var style=CornerStyle.Balanced;
            if(root.TryGetProperty("style",out var st)){
                string s=st.ValueKind==JsonValueKind.String?st.GetString():null;
                if(s=="balanced")style=CornerStyle.Balanced;else if(s=="flowing")style=CornerStyle.Flowing;else if(s=="tight")style=CornerStyle.Tight;
                else return Fail("Value","$.style","balanced|flowing|tight");
            }
            bool reverse=false;
            if(root.TryGetProperty("direction",out var dir)){
                string s=dir.ValueKind==JsonValueKind.String?dir.GetString():null;
                if(s=="reverse")reverse=true;else if(s!="forward")return Fail("Value","$.direction","forward|reverse");
            }
            if(!root.TryGetProperty("points",out var pts) || pts.ValueKind!=JsonValueKind.Array)return Fail("Points","$.points");
            int count=pts.GetArrayLength();
            if(count>MaxPoints)return Fail("TooManyPoints","$.points",MaxPoints.ToString(CultureInfo.InvariantCulture));
            var points=new List<DesignPoint>();
            int index=0;
            foreach(var p in pts.EnumerateArray()){
                string path=FormattableString.Invariant($"$.points[{index}]");
                if(p.ValueKind!=JsonValueKind.Object)return Fail("Type",path,"object");
                foreach(var prop in p.EnumerateObject()){
                    if(Forbidden(prop.Name))return Fail("Forbidden",path+"."+prop.Name);
                    if(!pointKeys.Contains(prop.Name))issues.Add(new("Unknown",IssueSeverity.Warning,path+"."+prop.Name));
                }
                if(!p.TryGetProperty("x",out var xe) || !Number(xe,out double x) || !p.TryGetProperty("z",out var ze) || !Number(ze,out double z))
                    return Fail("Coordinate",path,"finite x and z");
                if(Math.Abs(x)>MaxCoordinate || Math.Abs(z)>MaxCoordinate)return Fail("Range",path,MaxCoordinate.ToString(CultureInfo.InvariantCulture));
                int pw=width;
                if(p.TryGetProperty("width",out var pwe) && (!Integer(pwe,out pw) || pw<DesignSolver.MinWidth || pw>DesignSolver.MaxWidth || pw%2==0))
                    return Fail("Width",path+".width","3,5,7,9,11,13");
                var shape=CornerShape.Smooth;bool fixedShape=false,auto=true;int size=9;
                if(p.TryGetProperty("shape",out var se)){
                    string s=se.ValueKind==JsonValueKind.String?se.GetString():null;
                    if(s=="smooth")shape=CornerShape.Smooth;else if(s is "tangent" or "quadratic")shape=CornerShape.Quadratic;
                    else if(s=="circular")shape=CornerShape.Circular;else if(s!="auto")return Fail("Value",path+".shape","auto|smooth|tangent|circular");
                    fixedShape=s!="auto";
                }
                if(p.TryGetProperty("size",out var ze2)){
                    if(!fixedShape)return Fail("SizeWithoutShape",path+".size");
                    if(!Integer(ze2,out size) || size<2 || size>MaxSize)return Fail("Size",path+".size","2-"+MaxSize.ToString(CultureInfo.InvariantCulture));
                    auto=false;
                }
                points.Add(new DesignPoint(x+.5,z+.5,pw,size,shape){Auto=auto,FixedShape=fixedShape});
                index++;
            }
            if(points.Count>=2 && points[0].X==points[^1].X && points[0].Z==points[^1].Z){
                points.RemoveAt(points.Count-1);
                issues.Add(new("RepeatedFirstPoint",IssueSeverity.Warning,FormattableString.Invariant($"$.points[{points.Count}]")));
            }
            if(points.Count<3)return Fail("Few","$.points","3");
            double minX=points.Min(q=>q.X),maxX=points.Max(q=>q.X),minZ=points.Min(q=>q.Z),maxZ=points.Max(q=>q.Z);
            if(maxX-minX>MaxSpan || maxZ-minZ>MaxSpan)return Fail("Span","$.points",MaxSpan.ToString(CultureInfo.InvariantCulture));
            double poly=0;
            for(int i=0;i<points.Count;i++)poly+=(points[(i+1)%points.Count].Position-points[i].Position).Norm;
            if(poly>MaxPolyline)return Fail("TooLong","$.points",MaxPolyline.ToString(CultureInfo.InvariantCulture));
            TimingSpec timing=null;
            if(root.TryGetProperty("timing",out var te)){
                if(te.ValueKind==JsonValueKind.String && te.GetString()=="auto"){}
                else if(te.ValueKind==JsonValueKind.Object){
                    foreach(var prop in te.EnumerateObject())if(Forbidden(prop.Name))return Fail("Forbidden","$.timing."+prop.Name);else if(prop.Name is not ("segment" or "finishFromEnd"))issues.Add(new("Unknown",IssueSeverity.Warning,"$.timing."+prop.Name));
                    if(!te.TryGetProperty("segment",out var sg) || !Integer(sg,out int seg) || seg<0 || seg>=points.Count)
                        return Fail("Segment","$.timing.segment",FormattableString.Invariant($"0-{points.Count-1}"));
                    double back=22;
                    if(te.TryGetProperty("finishFromEnd",out var fb) && (!Number(fb,out back) || !double.IsFinite(back) || back<0 || back>500))
                        return Fail("Value","$.timing.finishFromEnd","0-500");
                    timing=new(seg,back);
                }else return Fail("Type","$.timing","object|\"auto\"");
            }
            var pit=new PitSpec(0,0);
            if(root.TryGetProperty("pit",out var pe)){
                if(pe.ValueKind==JsonValueKind.False)pit=pit with {Enabled=false};
                else if(pe.ValueKind==JsonValueKind.True){}
                else if(pe.ValueKind==JsonValueKind.Object){
                    foreach(var prop in pe.EnumerateObject())
                        if(Forbidden(prop.Name))return Fail("Forbidden","$.pit."+prop.Name);
                        else if(prop.Name is not ("enabled" or "side" or "boxes" or "entryBeforeFinish" or "exitAfterFinish"))issues.Add(new("Unknown",IssueSeverity.Warning,"$.pit."+prop.Name));
                    bool enabled=true;int side=0,boxes=0;double? entry=null,exit=null;
                    if(pe.TryGetProperty("enabled",out var en)){
                        if(en.ValueKind is not (JsonValueKind.True or JsonValueKind.False))return Fail("Type","$.pit.enabled","boolean");
                        enabled=en.GetBoolean();
                    }
                    if(pe.TryGetProperty("side",out var sd)){
                        string s=sd.ValueKind==JsonValueKind.String?sd.GetString():null;
                        side=s=="left"?1:s=="right"?-1:s=="auto"?0:int.MinValue;
                        if(side==int.MinValue)return Fail("Value","$.pit.side","auto|left|right");
                    }
                    if(pe.TryGetProperty("boxes",out var bx) && (!Integer(bx,out boxes) || boxes<0 || boxes>CircuitPlanner.MaxPitBays))
                        return Fail("Value","$.pit.boxes","0-"+CircuitPlanner.MaxPitBays.ToString(CultureInfo.InvariantCulture));
                    if(pe.TryGetProperty("entryBeforeFinish",out var eb)){
                        if(!Number(eb,out double val) || !double.IsFinite(val) || Math.Abs(val)>500)return Fail("Value","$.pit.entryBeforeFinish","-500-500");
                        entry=val;
                    }
                    if(pe.TryGetProperty("exitAfterFinish",out var ea)){
                        if(!Number(ea,out double val) || !double.IsFinite(val) || Math.Abs(val)>500)return Fail("Value","$.pit.exitAfterFinish","-500-500");
                        exit=val;
                    }
                    if((entry.HasValue || exit.HasValue) && timing==null)issues.Add(new("PitNeedsTiming",IssueSeverity.Warning,"$.pit"));
                    pit=new PitSpec(side,boxes){Enabled=enabled,EntryBeforeFinish=entry,ExitAfterFinish=exit};
                }else return Fail("Type","$.pit","object|boolean");
            }
            bool gravel=false,viewing=true;
            if(root.TryGetProperty("gravel",out var gr)){
                if(gr.ValueKind is not (JsonValueKind.True or JsonValueKind.False))return Fail("Type","$.gravel","boolean");
                gravel=gr.GetBoolean();
            }
            if(root.TryGetProperty("viewing",out var vw)){
                if(vw.ValueKind is not (JsonValueKind.True or JsonValueKind.False))return Fail("Type","$.viewing","boolean");
                viewing=vw.GetBoolean();
            }
            var design=new TrackDesign(Guid.NewGuid().ToString("N"),0,true,points.ToArray()){
                Style=style,Reverse=reverse,Timing=timing,Pit=pit,Gravel=gravel,NoViewing=!viewing};
            var result=new CircuitFileResult{Design=design,Name=name,Description=description,Kind=kind,Version=v};
            result.Issues.AddRange(issues);
            return result;
        }
    }
    static bool Integer(JsonElement e,out int value){
        value=0;
        return e.ValueKind==JsonValueKind.Number && e.TryGetInt32(out value);
    }
    static bool Number(JsonElement e,out double value){
        value=0;
        return e.ValueKind==JsonValueKind.Number && e.TryGetDouble(out value) && double.IsFinite(value);
    }

    public static (int dx,int dz) Origin(TrackDesign design){
        int minX=(int)Math.Floor(design.Points.Min(p=>p.X)),maxX=(int)Math.Floor(design.Points.Max(p=>p.X));
        int minZ=(int)Math.Floor(design.Points.Min(p=>p.Z)),maxZ=(int)Math.Floor(design.Points.Max(p=>p.Z));
        return ((minX+maxX)/2,(minZ+maxZ)/2);
    }
    static string Shape(CornerShape s)=>s switch {CornerShape.Circular=>"circular",CornerShape.Quadratic=>"tangent",_=>"smooth"};
    // kind "design" keeps automatic corners and planner choices; "build" pins the
    // solved corner sizes, timing and pit so the same construction results.
    public static string Write(TrackDesign design,string name,string description=null,bool build=false,CircuitPlan plan=null){
        if(build && plan?.Solved!=null)design=plan.Design;
        var (ox,oz)=Origin(design);
        int width=design.Points.GroupBy(p=>p.Width).OrderByDescending(g=>g.Count()).First().Key;
        var stream=new MemoryStream();
        using(var w=new Utf8JsonWriter(stream,new JsonWriterOptions{Indented=true,Encoder=System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping})){
            w.WriteStartObject();
            w.WriteString("format",Format);w.WriteNumber("version",Version);
            w.WriteString("kind",build?"build":"design");
            if(!string.IsNullOrWhiteSpace(name))w.WriteString("name",Clean(name,MaxNameLength));
            if(!string.IsNullOrWhiteSpace(description))w.WriteString("description",Clean(description,MaxDescriptionLength));
            w.WriteNumber("width",width);
            w.WriteString("style",design.Style switch {CornerStyle.Flowing=>"flowing",CornerStyle.Tight=>"tight",_=>"balanced"});
            w.WriteString("direction",design.Reverse?"reverse":"forward");
            w.WriteStartArray("points");
            foreach(var p in design.Points){
                w.WriteStartObject();
                w.WriteNumber("x",p.X-.5-ox);w.WriteNumber("z",p.Z-.5-oz);
                if(p.Width!=width)w.WriteNumber("width",p.Width);
                if(build || !p.Auto){w.WriteString("shape",Shape(p.Shape));w.WriteNumber("size",p.Size);}
                else if(p.FixedShape)w.WriteString("shape",Shape(p.Shape));
                w.WriteEndObject();
            }
            w.WriteEndArray();
            var timing=build?plan?.Timing??design.Timing:design.Timing;
            if(timing!=null){
                w.WriteStartObject("timing");
                w.WriteNumber("segment",timing.Segment);w.WriteNumber("finishFromEnd",timing.FinishFromEnd);
                w.WriteEndObject();
            }
            var pit=design.Pit??new PitSpec(0,0);
            w.WriteStartObject("pit");
            w.WriteBoolean("enabled",pit.Enabled);
            int side=build && plan is {PitSide:not 0}?plan.PitSide:pit.Side;
            w.WriteString("side",side>0?"left":side<0?"right":"auto");
            int boxes=build && plan?.Bays>0?plan.Bays:pit.Boxes;
            w.WriteNumber("boxes",boxes);
            double? entry=build && plan?.PitEntry!=null?plan.PitEntry:pit.EntryBeforeFinish;
            double? exit=build && plan?.PitExit!=null?plan.PitExit:pit.ExitAfterFinish;
            if(entry.HasValue)w.WriteNumber("entryBeforeFinish",entry.Value);
            if(exit.HasValue)w.WriteNumber("exitAfterFinish",exit.Value);
            w.WriteEndObject();
            w.WriteBoolean("gravel",design.Gravel);
            w.WriteBoolean("viewing",!design.NoViewing);
            if(plan?.Course!=null){
                // Informational; ignored on import.
                w.WriteStartObject("solved");
                w.WriteNumber("lengthMetres",Math.Round(plan.Course.Track.Length,1));
                w.WriteNumber("gridSlots",plan.Slots);
                w.WriteNumber("pitBoxes",plan.Bays);
                w.WriteBoolean("grade1",plan.GradeOne);
                var cells=plan.Footprint.ToArray();
                if(cells.Length>0){
                    w.WriteNumber("footprintX",cells.Max(c=>c.X)-cells.Min(c=>c.X)+1);
                    w.WriteNumber("footprintZ",cells.Max(c=>c.Z)-cells.Min(c=>c.Z)+1);
                }
                w.WriteEndObject();
            }
            w.WriteEndObject();
        }
        return Encoding.UTF8.GetString(stream.ToArray());
    }
    // Places a relative design at a map cell with a quarter-turn rotation and an
    // optional mirror (z negated before rotating, as in the blueprint library).
    public static TrackDesign Place(TrackDesign design,int cx,int cz,int rotation,bool mirror){
        var pit=design.Pit;
        if(mirror && pit!=null)pit=pit with {Side=-pit.Side};
        return design with {Pit=pit,Points=design.Points.Select(p=>{
            double x=p.X-.5,z=p.Z-.5;
            if(mirror)z=-z;
            for(int i=0;i<((rotation%4)+4)%4;i++)(x,z)=(z,-x);
            return p with {X=cx+x+.5,Z=cz+z+.5};
        }).ToArray()};
    }
}
