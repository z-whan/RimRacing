using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace RimRacing.Core;

// Text a player copies into any chat assistant. The game never sends it anywhere.
// Map data appears only when the caller passes it, after the player chose to copy it.
public sealed record PromptRequest {
    public bool Chinese {get;init;}
    public int MapWidth {get;init;}
    public int MapHeight {get;init;}
    public int RegionWidth {get;init;}
    public int RegionHeight {get;init;}
    // Optional coarse picture of the selected region, north row first.
    public string[] RegionRows {get;init;}
    public int RowScale {get;init;}=1;
    public double? TargetLength {get;init;}
    public int? Width {get;init;}
    public CornerStyle? Style {get;init;}
    public string Corners {get;init;}
    public string Reference {get;init;}
    public bool GradeOne {get;init;}=true;
}

public static class CircuitPrompt {
    // Validated by the Core tests: reads, solves, plans and meets Grade 1.
    public const string Example = """
{
  "format": "rimracing-circuit",
  "version": 1,
  "kind": "design",
  "name": "Example GP",
  "width": 7,
  "style": "tight",
  "direction": "forward",
  "points": [
    {"x": -70, "z": 32},
    {"x": 66, "z": 32},
    {"x": 70, "z": -6},
    {"x": 46, "z": -32},
    {"x": 12, "z": -14},
    {"x": -18, "z": -32},
    {"x": -62, "z": -22}
  ],
  "timing": "auto",
  "pit": {"enabled": true, "side": "auto", "boxes": 0},
  "gravel": false,
  "viewing": true
}
""";
    static string I(double v)=>v.ToString("0.#",CultureInfo.InvariantCulture);

    public static string Build(PromptRequest q){
        bool zh=q.Chinese;
        var b=new StringBuilder();
        void L(string en,string cn)=>b.AppendLine(zh?cn:en);
        L("You are helping me design a closed racing circuit for the RimWorld mod RimRacing.",
          "请帮我为 RimWorld 模组 RimRacing 设计一条闭合赛道。");
        L("Reply with ONE JSON object in the format below and nothing else (no comments). I will paste it into the game, which validates it and shows a report; I may send that report back so you can fix the design.",
          "只回复一个符合下列格式的 JSON 对象，不要附加其他文字或注释。我会把它粘贴进游戏，游戏会验证并给出报告；我可能把报告发回给你修改。");
        b.AppendLine();
        L("## Format (rimracing-circuit, version 1)","## 格式（rimracing-circuit 第 1 版）");
        L("- Coordinates: cell-centre offsets (decimals allowed), relative to any origin you like. x grows east, z grows north. 1 cell = 1 metre. You do not need to centre the circuit: the game places the centre of the whole layout under the mouse.",
          "- 坐标：以格心为基准，可使用小数，原点任选。x 向东增大，z 向北增大。1 格 = 1 米。不必把赛道居中：游戏放置时会让整套布局的中心跟随鼠标。");
        L("- \"points\": the corners of the centre line, in driving order, at most "+CircuitFile.MaxPoints+". The loop closes from the last point back to the first; do not repeat the first point.",
          "- \"points\"：赛道中心线的转角点，按行驶顺序排列，最多 "+CircuitFile.MaxPoints+" 个。最后一点自动连回第一点闭合，不要重复第一点。");
        L("- Each point may have \"width\" (odd 3-13, road width in cells), \"shape\" (\"smooth\", \"circular\" or \"tangent\") and \"size\" (2-200, the corner's radius-like size; giving size locks that corner). Omit shape and size to let the game choose rounding automatically; that is recommended.",
          "- 每个点可选 \"width\"（3–13 的奇数，路宽格数）、\"shape\"（\"smooth\"、\"circular\" 或 \"tangent\"）和 \"size\"（2–200，弯道的半径型尺寸；给出 size 即锁定该弯）。推荐省略 shape 和 size，由游戏自动倒圆。");
        L("- Top level: \"width\" default road width (odd 3-13, default 7); \"style\" \"balanced\" | \"flowing\" (larger corners) | \"tight\" (smaller corners); \"direction\" \"forward\" (point order) or \"reverse\".",
          "- 顶层字段：\"width\" 默认路宽（3–13 奇数，默认 7）；\"style\" 取 \"balanced\"、\"flowing\"（大弯）或 \"tight\"（小弯）；\"direction\" 为 \"forward\"（按点序行驶）或 \"reverse\"。");
        L("- \"timing\": \"auto\" (recommended) or {\"segment\": i, \"finishFromEnd\": m}, where segment i runs from point i to point i+1 and the finish line sits m metres before that segment's end.",
          "- \"timing\"：\"auto\"（推荐），或 {\"segment\": i, \"finishFromEnd\": m}；第 i 段从点 i 到点 i+1，终点线位于该段终点前 m 米。");
        L("- \"pit\": {\"enabled\": true, \"side\": \"auto\"|\"left\"|\"right\", \"boxes\": 0 (auto) to 12}. The pit lane runs beside the start straight.",
          "- \"pit\"：{\"enabled\": true, \"side\": \"auto\"|\"left\"|\"right\", \"boxes\": 0（自动）到 12}。维修区沿起跑直道一侧布置。");
        L("- \"gravel\": true adds run-off gravel outside fast corners; \"viewing\": true marks a spectator area.",
          "- \"gravel\": true 在高速弯外侧加砂石缓冲区；\"viewing\": true 标出观赛区。");
        L("- Fields for game files, paths or code are rejected. Size limits: span at most "+CircuitFile.MaxSpan+" cells, total centre line at most "+CircuitFile.MaxPolyline+" m.",
          "- 不接受任何指向游戏文件、路径或代码的字段。规模上限：跨度不超过 "+CircuitFile.MaxSpan+" 格，中心线总长不超过 "+CircuitFile.MaxPolyline+" 米。");
        b.AppendLine();
        L("## Geometry rules","## 几何规则");
        L("- Road edges of different parts of the circuit must stay at least 3 cells apart; the circuit may not cross itself.",
          "- 赛道不同部分的路缘之间至少相隔 3 格，赛道不能自交。");
        L("- Each corner needs room on both neighbouring segments. Sharp corners (over about 120 degrees) need long segments; turns above 170 degrees must be split into two points (a hairpin).",
          "- 每个弯角都要占用相邻两段的长度。急弯（约 120° 以上）需要更长的直段；超过 170° 的转向必须拆成两个点（发卡弯）。");
        L("- A 1 x 3 cell car needs the road; keep width 5 or more for racing, 7 on the start straight.",
          "- 赛车占 1 × 3 格。比赛路段宽度建议不小于 5，起跑直道 7。");
        b.AppendLine();
        if(q.GradeOne){
            L("## Grade 1 (championship) requirements","## Grade 1（锦标赛级）条件");
            L("- Lap length 280-550 m; 20 grid slots; a pit lane with at least one service box; pit entry and exit on road at least 5 wide; at least 95% of the lap 5 or more wide.",
              "- 单圈 280–550 米；20 个发车位；至少一个服务位的维修区；维修区出入口处路宽不小于 5；95% 以上的赛道宽度不小于 5。");
            L("- A straight at least 100 m long and 7 wide through the start line, with at least 20 m after the line and the whole 20-car grid (about 78 m) before it.",
              "- 经过起点线的直道至少 100 米长、7 格宽；线后至少 20 米，线前要容纳整个 20 车发车区（约 78 米）。");
            L("- Smaller circuits are still buildable for local events.","- 达不到这些条件的赛道仍可建成，用于地方赛事。");
            b.AppendLine();
        }
        L("## My map","## 我的地图");
        b.AppendLine(zh?$"- 地图 {q.MapWidth} × {q.MapHeight} 格。":$"- Map {q.MapWidth} x {q.MapHeight} cells.");
        if(q.RegionWidth>0)
            b.AppendLine(zh?$"- 可用范围 {q.RegionWidth} × {q.RegionHeight} 格；整条赛道（含维修区，约 12 格宽）需放在其中。"
                :$"- Usable area {q.RegionWidth} x {q.RegionHeight} cells; the whole circuit including the pit (about 12 cells wide) must fit.");
        if(q.RegionRows is {Length:>0}){
            b.AppendLine(zh?$"- 区域略图（北在上，每个字符代表 {q.RowScale} × {q.RowScale} 格；. 空地，# 障碍或建筑，~ 水，R 已有赛道）："
                :$"- Area sketch (north up, each character is {q.RowScale} x {q.RowScale} cells; . free, # blocked or building, ~ water, R existing circuit):");
            b.AppendLine("```");
            foreach(var row in q.RegionRows)b.AppendLine(row);
            b.AppendLine("```");
            L("  The sketch's south-west corner is coordinate (0, 0); use that origin for points so the layout matches the sketch. The game still places the centre of the finished layout under the mouse, so the origin only matters for drawing against the sketch.",
              "  略图西南角为坐标 (0, 0)，请以此为原点给出点坐标，使布局与略图对应。游戏放置时仍以整套布局的中心跟随鼠标，原点只用于对照略图。");
        }
        b.AppendLine();
        L("## What I want","## 我的要求");
        if(q.TargetLength is double len)b.AppendLine(zh?$"- 目标单圈长度约 {I(len)} 米。":$"- Target lap length about {I(len)} m.");
        if(q.Width is int w)b.AppendLine(zh?$"- 路宽 {w}。":$"- Road width {w}.");
        if(q.Style is CornerStyle s)b.AppendLine(zh?$"- 弯道风格：{s switch {CornerStyle.Flowing=>"流畅大弯",CornerStyle.Tight=>"紧凑小弯",_=>"均衡"}}。"
            :$"- Corner style: {s.ToString().ToLowerInvariant()}.");
        if(!string.IsNullOrWhiteSpace(q.Corners))b.AppendLine((zh?"- 弯型：":"- Corners: ")+q.Corners.Trim());
        if(!string.IsNullOrWhiteSpace(q.Reference))b.AppendLine((zh?"- 参考：":"- Reference: ")+q.Reference.Trim()+
            (zh?"（可参考真实赛道的平面布局，按上述规则简化和缩放）":" (you may follow a real circuit's plan view, simplified and scaled to these rules)"));
        if(q.GradeOne)L("- It should meet Grade 1 if it fits.","- 如空间允许，请满足 Grade 1。");
        b.AppendLine();
        L("## A valid example","## 有效示例");
        b.AppendLine("```json");
        b.AppendLine(Example.Trim());
        b.AppendLine("```");
        return b.ToString();
    }
}
