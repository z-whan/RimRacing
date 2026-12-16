using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace RimRacing.Core;

// One validation entry point for hand drawn designs, templates, imported files
// and tests. Output is plain text: stable codes and numbers for tools and AI,
// a sentence for people. Coordinates are relative integers, as in the file.
public static class CircuitReport {
    public sealed record Line(string Level,string Code,string Text);
    public sealed class Result {
        public bool Buildable,GradeOne,FileOk=true;
        public readonly List<Line> Errors=new(),Warnings=new(),Passed=new(),Grade=new();
        public string Text;
        // Lines that point at a place in the design, for the planner's problem list.
        public readonly List<(Line Line,DesignIssue Issue,PlanCheck Check)> Items=new();
    }
    static string F(double v)=>v.ToString("0.#",CultureInfo.InvariantCulture);
    static string Fmt(string s,params object[] args)=>string.Format(CultureInfo.InvariantCulture,s,args);

    public static Result Build(CircuitFileResult file,SolvedDesign solved,CircuitPlan plan,bool chinese,(int dx,int dz)? origin=null,IEnumerable<PlanCheck> placement=null){
        var r=new Result();
        bool zh=chinese;
        string L(string en,string cn)=>zh?cn:en;
        var design=solved?.Design??file?.Design;
        var o=origin??(design!=null?CircuitFile.Origin(design):(0,0));
        string P(V v)=>Fmt("({0:0.###}, {1:0.###})",v.X-.5-o.dx,v.Z-.5-o.dz);
        string C(Cell c)=>Fmt("({0}, {1})",c.X-o.dx,c.Z-o.dz);
        int n=design?.Points.Length??0;
        string Seg(int e)=>e<0||n==0?"":Fmt(L("segment {0} (point {0} -> point {1})","第 {0} 段（点 {0} → 点 {1}）"),e,(e+1)%n);
        if(file!=null){
            foreach(var i in file.Issues){
                string text=FileText(i,zh);
                var line=new Line(i.Severity==IssueSeverity.Error?"E":"W","FILE_"+i.Code.ToUpperInvariant(),text);
                (i.Severity==IssueSeverity.Error?r.Errors:r.Warnings).Add(line);
            }
            r.FileOk=file.Ok;
            if(file.Ok)r.Passed.Add(new("ok","FILE",Fmt(L("format {0} version {1}, {2} points","格式 {0} 第 {1} 版，{2} 个控制点"),CircuitFile.Format,file.Version,n)));
        }
        if(solved!=null){
            foreach(var i in solved.Issues){
                string text=i.Code switch {
                    "Tight"=>Fmt(L("{0}: the two corners need {1} m but the segment is only {2} m long. Fix: move point {3} to {4}, or give the corners more room / smaller fixed sizes.",
                        "{0}：两端弯角共需 {1} m，但该段只有 {2} m。修改：把点 {3} 移到 {4}，或拉开两点、减小锁定尺寸。"),Seg(i.Segment),F(i.Limit),F(i.Measured),i.Point,i.Suggest is V s?P(s):"?")+(i.Locked?L(" A fixed corner size is involved."," 其中含锁定尺寸的弯角。"):""),
                    "UTurn"=>Fmt(L("point {0} at {1} turns {2} degrees (limit {3}). Fix: replace it with two points {4} and {5} to form a hairpin.",
                        "点 {0} {1} 转向 {2}°（上限 {3}°）。修改：拆成两个点 {4} 和 {5}，形成发卡弯。"),i.Point,P(i.At),F(i.Measured),F(i.Limit),i.Split!=null?P(i.Split[0]):"?",i.Split!=null?P(i.Split[1]):"?"),
                    "Narrow" when i.Limit>CircuitFile.MaxSize=>Fmt(L("Point {0} at {1}: this turn would need a size above {2}. Move the point to reduce the turn angle or split it into two corners.",
                        "点 {0} {1} 的转向角需要超过 {2} 的弯道尺寸。请移动控制点减小转向角，或拆成两段弯道。"),i.Point,P(i.At),CircuitFile.MaxSize),
                    "Narrow"=>Fmt(L("point {0} at {1}: fixed corner size {2} is too small for this road width (need at least {3}). Fix: raise size or remove it to let the planner choose.",
                        "点 {0} {1}：锁定的弯道尺寸 {2} 对当前路宽过小（至少 {3}）。修改：增大尺寸，或删除 size 改为自动。"),i.Point,P(i.At),F(i.Measured),F(i.Limit)),
                    "Duplicate"=>Fmt(L("point {0} at {1} is less than 1 m from the previous point. Fix: delete one of them.","点 {0} {1} 与前一点距离不足 1 m。修改：删除其中一个。"),i.Point,P(i.At)),
                    "Few"=>L("a circuit needs at least 3 points.","赛道至少需要 3 个控制点。"),
                    "Width"=>Fmt(L("point {0}: width {1} is not one of 3, 5, 7, 9, 11, 13.","点 {0}：路宽 {1} 不在 3、5、7、9、11、13 之中。"),i.Point,F(i.Measured)),
                    "Open"=>L("the loop is not closed yet.","赛道尚未闭合。"),
                    "Merge"=>Fmt(L("road near {0} ({1}) touches or overlaps another part of the circuit. Fix: move that part away so road edges stay at least 3 cells apart, or reduce width.",
                        "{0} 附近（{1}）的路面与赛道其他部分接触或重叠。修改：移开该处，保持路缘间至少 3 格，或减小路宽。"),P(i.At),Seg(i.Segment)),
                    "Overlap"=>Fmt(L("{0}: corner curves overlap at {1}. Fix: lengthen the segment or reduce corner sizes.","{0}：弯道曲线在 {1} 重叠。修改：加长该段或减小弯角尺寸。"),Seg(i.Segment),P(i.At)),
                    _=>Fmt(L("{0} at {1}","{0} 位于 {1}"),i.Code,P(i.At))
                };
                var routeLine=new Line(i.Severity==IssueSeverity.Error?"E":"W","ROUTE_"+i.Code.ToUpperInvariant(),text);
                (i.Severity==IssueSeverity.Error?r.Errors:r.Warnings).Add(routeLine);r.Items.Add((routeLine,i,null));
            }
            if(solved.Valid)r.Passed.Add(new("ok","ROUTE",Fmt(L("closed loop, {0} corners, reference length {1} m, no overlapping road","闭环，{0} 个弯角，参考长度 {1} m，路面无重叠"),
                solved.Corners.Count(c=>Math.Abs(c.Turn)>1e-8),F(solved.Length))));
        }
        if(plan!=null){
            foreach(var c in plan.Checks){
                if(c.Code is "Route" or "Grade")continue;
                if(c.Code=="Timing"){
                    if(c.Status==PlanStatus.Pass)r.Passed.Add(new("ok","TIMING",Fmt(L("gantry and finish line on {0}, finish {1} m before the end of the straight; straight {2} m","起跑门架与终点线位于{0}，终点线距直道末端 {1} m；直道长 {2} m"),
                        Seg(plan.Timing.Segment),F(plan.Timing.FinishFromEnd),F(c.Measured))));
                    else{var line=new Line("E","TIMING_"+(c.Detail??"").ToUpperInvariant(),TimingText(c,zh,Seg(plan.Timing?.Segment??-1),c.At is Cell a?C(a):""));r.Errors.Add(line);r.Items.Add((line,null,c));}
                }else if(c.Code=="Slots"){
                    string text=Fmt(L("grid slots {0} / 20 (local events need 2, Grade 1 needs 20)","发车位 {0} / 20（地方赛事至少 2 个，Grade 1 需要 20 个）"),F(c.Measured));
                    (c.Status==PlanStatus.Pass?r.Passed:c.Status==PlanStatus.Warn?r.Warnings:r.Errors).Add(new(c.Status==PlanStatus.Pass?"ok":c.Status==PlanStatus.Warn?"W":"E","SLOTS",text));
                }else if(c.Code=="Pit"){
                    if(c.Status==PlanStatus.Pass)r.Passed.Add(new("ok","PIT",Fmt(L("pit lane on the {0} side with {1} service boxes (recommended {2})","维修通道位于{0}侧，{1} 个服务位（推荐 {2} 个）"),
                        plan.PitSide>0?L("left","左"):L("right","右"),F(c.Measured),F(c.Limit))));
                    else if(c.Detail=="Disabled")r.Warnings.Add(new("W","PIT_DISABLED",L("no pit lane: fine for practice and local events, required for Grade 1.","未规划维修区：可用于练习和地方赛事，Grade 1 必须有维修区。")));
                    else{var line=new Line("E","PIT_"+(c.Detail??"").ToUpperInvariant(),PitText(c,zh,c.At is Cell a?C(a):""));r.Errors.Add(line);r.Items.Add((line,null,c));}
                }
            }
            if(plan.Course!=null){
                r.Passed.Add(new("ok","SUMMARY",Fmt(L("certified length {0} m, footprint {1} x {2} cells, recommended field {3}","认证长度 {0} m，占地 {1} × {2} 格，推荐车数 {3}"),
                    F(plan.Course.Track.Length),Span(plan.Footprint,true),Span(plan.Footprint,false),plan.Course.Recommended)));
                foreach(var g in plan.Grade){
                    string text=GradeText(g,zh);
                    r.Grade.Add(new(g.Status==PlanStatus.Pass?"ok":"--","G1_"+g.Code.ToUpperInvariant(),text));
                }
            }
        }
        if(placement!=null)foreach(var c in placement){
            var line=new Line(c.Status==PlanStatus.Fail?"E":"W","MAP_"+c.Code.ToUpperInvariant(),
                Fmt(L("{0} at {1}","{0}，位置 {1}"),c.Detail??c.Code,c.At is Cell a?C(a):""));
            (c.Status==PlanStatus.Fail?r.Errors:r.Warnings).Add(line);r.Items.Add((line,null,c));
        }
        r.Buildable=r.FileOk && solved?.Valid==true && plan!=null && plan.Buildable && !r.Errors.Any();
        r.GradeOne=r.Buildable && plan.GradeOne;
        var sb=new StringBuilder();
        sb.AppendLine(L("RimRacing circuit validation report","RimRacing 赛道验证报告"));
        sb.AppendLine(Fmt(L("format: {0} v{1}","格式：{0} v{1}"),CircuitFile.Format,CircuitFile.Version));
        string verdict=r.GradeOne?L("PASS - buildable, meets FRA Grade 1","通过 - 可以建设，满足 FRA Grade 1"):
            r.Buildable?L("PASS - buildable for practice and local events; not Grade 1 (see GRADE 1)","通过 - 可以建设，可用于练习和地方赛事；未达到 Grade 1（见 GRADE 1）"):
            L("FAIL - fix the errors below and import again","未通过 - 请按下列错误修改后重新导入");
        sb.AppendLine(Fmt(L("result: {0}","结果：{0}"),verdict));
        sb.AppendLine(L("Points and segments are 0-based indices into points[]; segment i runs from point i to point i+1 (the last returns to point 0). Coordinates are relative cells, x east, z north, 1 cell = 1 m.",
            "点与段的编号从 0 开始，对应 points[] 下标；第 i 段从点 i 到点 i+1（最后一段回到点 0）。坐标为相对格，x 向东、z 向北，1 格 = 1 m。"));
        void Section(string title,List<Line> lines){
            if(lines.Count==0)return;
            sb.AppendLine();sb.AppendLine(title);
            foreach(var l in lines)sb.AppendLine(Fmt("[{0}] {1}: {2}",l.Level,l.Code,l.Text));
        }
        Section(L("ERRORS","错误"),r.Errors);
        Section(L("WARNINGS","警告"),r.Warnings);
        Section(L("PASSED","已通过"),r.Passed);
        Section(L("GRADE 1 (FRA Grand Prix) - optional","GRADE 1（FRA 大奖赛）- 可选"),r.Grade);
        r.Text=sb.ToString();
        return r;
    }
    static int Span(IEnumerable<Cell> cells,bool x){
        var a=cells.ToArray();if(a.Length==0)return 0;
        return x?a.Max(c=>c.X)-a.Min(c=>c.X)+1:a.Max(c=>c.Z)-a.Min(c=>c.Z)+1;
    }
    static string FileText(FileIssue i,bool zh){
        string L(string en,string cn)=>zh?cn:en;
        string d=i.Detail??"";
        if(zh && i.Code=="Type")d=d.Replace("string","字符串").Replace("boolean","布尔值").Replace("object","对象").Replace("|"," 或 ");
        return i.Code switch {
            "Empty"=>L("no text found.","没有内容。"),
            "TooLarge"=>Fmt(L("file larger than {0} bytes.","文件超过 {0} 字节。"),d),
            "Syntax"=>(zh?Fmt("JSON 语法无效（{0}）。请检查引号、逗号和括号。",d.Replace("line ","第 ").Replace(", byte "," 行，第 ")+" 字节"):Fmt("Invalid JSON ({0}).",d)),
            "NotObject"=>L("the top level must be one JSON object.","最外层必须是一个 JSON 对象。"),
            "Forbidden"=>Fmt(L("{0}: field not allowed (files describe circuit geometry only).","{0}：不允许的字段（文件只能描述赛道几何）。"),i.Path),
            "Unknown"=>Fmt(L("{0}: unknown field ignored.","{0}：未知字段，已忽略。"),i.Path),
            "Format"=>Fmt(L("\"format\" must be \"{0}\".","\"format\" 必须是 \"{0}\"。"),d),
            "Version"=>L("\"version\" must be the integer 1.","\"version\" 必须是整数 1。"),
            "UnsupportedVersion"=>Fmt(L("version {0} is not supported; this game reads version 1.","不支持第 {0} 版；本游戏读取第 1 版。"),d),
            "Type"=>Fmt(L("{0} must be {1}.","{0} 必须是 {1}。"),i.Path,d),
            "Value"=>Fmt(L("{0} must be one of {1}.","{0} 只能取 {1}。"),i.Path,d),
            "Width"=>Fmt(L("{0}: width must be {1}.","{0}：路宽只能是 {1}。"),i.Path,d),
            "Points"=>L("\"points\" array missing.","缺少 \"points\" 数组。"),
            "TooManyPoints"=>Fmt(L("more than {0} points.","控制点超过 {0} 个。"),d),
            "Coordinate"=>Fmt(L("{0}: needs finite numeric x and z.","{0}：x 和 z 必须是有限数值。"),i.Path),
            "Range"=>Fmt(L("{0}: |x| and |z| must be at most {1}.","{0}：|x| 和 |z| 不能超过 {1}。"),i.Path,d),
            "SizeWithoutShape"=>Fmt(L("{0}: \"size\" needs a \"shape\" (smooth, tangent or circular).","{0}：设置 \"size\" 时必须同时给出 \"shape\"（smooth、tangent 或 circular）。"),i.Path),
            "Size"=>Fmt(L("{0}: size must be {1}.","{0}：size 必须在 {1} 之间。"),i.Path,d),
            "Few"=>L("a circuit needs at least 3 points.","赛道至少需要 3 个控制点。"),
            "Span"=>Fmt(L("points span more than {0} cells.","控制点范围超过 {0} 格。"),d),
            "TooLong"=>Fmt(L("control polygon longer than {0} m.","控制多边形总长超过 {0} m。"),d),
            "Segment"=>Fmt(L("timing.segment must be {0}.","timing.segment 必须在 {0} 之间。"),d),
            "PitNeedsTiming"=>L("pit entry/exit distances are measured from the finish line; without \"timing\" the planner picks the finish line first.","维修区出入口距离以终点线为基准；未给出 \"timing\" 时规划器会先自动选择终点线。"),
            "RepeatedFirstPoint"=>L("the last point repeated the first one and was removed (the loop closes automatically).","最后一点与第一点重复，已删除（赛道会自动闭合）。"),
            _=>i.Code+" "+i.Path+" "+d
        };
    }
    static string TimingText(PlanCheck c,bool zh,string seg,string at){
        string L(string en,string cn)=>zh?cn:en;
        return c.Detail switch {
            "NoAxis"=>L("the timing straight must run exactly east-west or north-south (both points share x or z). Straighten that segment or pick another.","起跑直道必须严格东西或南北走向（两端点 x 或 z 相同）。请拉正该段或改选其他直道。")+" "+seg,
            "NoStraight"=>L("no straight is long enough for the gantry and finish line; add an east-west or north-south straight of at least 30 m.","没有足够长的直道放置起跑门架和终点线；请加入一段至少 30 m 的东西或南北走向直道。"),
            "StartStraight"=>Fmt(L("gantry and finish line do not sit on a clean straight near {0}; move the finish line (timing.finishFromEnd) or lengthen {1}.","起跑门架与终点线附近 {0} 不是干净的直道；调整 timing.finishFromEnd 或加长{1}。"),at,seg),
            _=>Fmt(L("timing check {0} failed near {1}.","计时检查 {0} 在 {1} 附近未通过。"),c.Detail,at)
        };
    }
    static string PitText(PlanCheck c,bool zh,string at){
        string L(string en,string cn)=>zh?cn:en;
        return c.Detail switch {
            "Room"=>L("the timing straight is too short for a pit lane: one service box needs a 26 m lane plus 4 m clear straight, +5 m per extra box. Lengthen the straight, pick a longer one, or disable the pit.","起跑直道太短，无法放置维修通道：1 个服务位需要 26 m 通道和额外 4 m 直道，每多 1 个服务位再加 5 m。请加长或改选更长的直道，或关闭维修区。"),
            "Map"=>L("The map blocks the pit site. Try the other side or another timing straight.","地图边界、地形或建筑阻挡了维修区。请改选侧别或计时直道。"),
            "Contact"=>Fmt(L("the pit area (up to 11 cells beside the straight) would touch another part of the circuit near {0}. Choose the other side, another straight, or move that part away.","维修区（直道旁 11 格以内）会在 {0} 附近接触赛道其他部分。请换到另一侧、改选直道或移开该处。"),at),
            "Bay"=>Fmt(L("service boxes do not fit near {0}.","服务位在 {0} 附近放不下。"),at),
            _=>Fmt(L("pit certification {0} failed near {1}.","维修区认证 {0} 在 {1} 附近未通过。"),c.Detail,at)
        };
    }
    public static readonly IReadOnlyList<string> GradeItems = Array.AsReadOnly(new[]{"Pit","Slots","Length","PitWidth","Width95","Straight","Front","Rear"});

    public static (string requirement,string actual,string repair) GradeDetail(string code,PlanCheck check,bool zh){
        string L(string en,string cn)=>zh?cn:en;
        string need=code switch{
            "Pit"=>L("Certified pit lane with a service position","认证维修通道且至少有一个服务位"),
            "Slots"=>L("20 legal grid slots","20 个合法发车位"),
            "Length"=>L("Lap length 280–550 m","单圈长度 280–550 m"),
            "PitWidth"=>L("Road width at both pit connections ≥ 5 m","维修出入口两处主路宽度均 ≥ 5 m"),
            "Width95"=>L("At least 95% of the lap ≥ 5 m wide","至少 95% 的赛道路宽 ≥ 5 m"),
            "Straight"=>L("Start straight ≥ 100 m long and ≥ 7 m wide","起跑直道长度 ≥ 100 m，宽度 ≥ 7 m"),
            "Front"=>L("Straight ahead of gantry ≥ 20 m","起跑门架前方直道 ≥ 20 m"),
            "Rear"=>L("Whole grid behind gantry on straight","起跑门架后直道容纳全部发车位")+
                (check==null?"":" (≥ "+F(check.Limit)+" m)"),
            _=>code
        };
        string actual=check==null?"—":code switch{
            "Width95"=>F(check.Measured*100)+"%",
            "Pit" when check.Status==PlanStatus.Pass && check.Measured==0=>L("Certified legacy pit","已认证的旧式维修区"),
            "Pit" or "Slots"=>F(check.Measured),
            _=>F(check.Measured)+" m"
        };
        string repair=check?.Status!=PlanStatus.Fail?"":code switch{
            "Pit"=>L("Connect the pit entrance and exit and provide a reachable service position.","连接维修入口与出口，预留赛车可到达的服务位。"),
            "Slots"=>L("Extend and widen the straight behind the gantry.","加长并加宽起跑门架后的直道。"),
            "Length"=>check.Measured<280?L("Extend the lap.","延长赛道。"):L("Shorten the lap.","缩短赛道。"),
            "PitWidth"=>L("Widen the main road at the pit connections.","加宽维修入口和出口连接处的主路。"),
            "Width95"=>L("Widen narrow sections to at least 5 m.","将狭窄路段加宽至至少 5 m。"),
            "Straight"=>L("Extend the timing straight and keep it at least 7 m wide.","延长计时直道，并保持至少 7 m 路宽。"),
            "Front"=>L("Move the gantry farther from the end of the straight.","将起跑门架向直道起点移动。"),
            "Rear"=>L("Extend the straight behind the gantry or move the gantry forward.","延长起跑门架后的直道，或将起跑门架前移。"),
            _=>""
        };
        return (need,actual,repair);
    }
    static string GradeText(PlanCheck g,bool zh){
        var row=GradeDetail(g.Code,g,zh);
        return row.requirement+" ("+row.actual+")"+(row.repair.Length>0?" · "+row.repair:"");
    }
}
