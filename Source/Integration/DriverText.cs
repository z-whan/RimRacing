using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using RimRacing.Core;
using Verse;

namespace RimRacing.Integration;

internal static class DriverText {
    static bool Chinese=>LanguageDatabase.activeLanguage?.folderName?.StartsWith("ChineseSimplified",StringComparison.OrdinalIgnoreCase)==true;
    internal static string Engineer(RaceDepartment d,bool previous=false)=>previous
        ?(Chinese?d.PreviousChinese:null)??d.Previous
        :(Chinese?d.ChineseEngineer:null)??d.Engineer;
    internal static string Show(Professional p)=>Chinese?p?.ChineseName??p?.Name:p?.Name;
    internal static string Show(string key,string name){
        if(!Chinese || name==null || key?.StartsWith("rr-driver-",StringComparison.Ordinal)!=true)return name;
        var pro=FraOffice.Current?.ProfessionalOf(key);
        return pro?.Name==name?pro.ChineseName??name:name;
    }
    internal static string Show(RivalDriver d)=>Show("rr-driver-"+d.Talent.Id,d.Name);
    internal static string Show(FinishRow r)=>r==null?null:Show(r.CompetitorKey,r.DriverName);

    // Only build the compact tower once per grid, in seat order, never running order.
    internal static string[] Codes(IEnumerable<(string Name,bool FamilyFirst)> grid){
        var used=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var codes=new List<string>();
        foreach(var (name,familyFirst) in grid){
            var parts=(name??"").Split(' ',StringSplitOptions.RemoveEmptyEntries);
            string family=parts.Length==0?"":parts[familyFirst?0:parts.Length-1];
            string Letters(string value)=>new string(value.Normalize(NormalizationForm.FormD)
                .Where(c=>char.IsLetterOrDigit(c)).Select(char.ToUpperInvariant).ToArray());
            string stem=Letters(family);
            if(family.StartsWith("#",StringComparison.Ordinal) && stem.Length>0 && stem.All(char.IsDigit))stem="#"+stem;
            if(stem.Length==0)stem="D"+(codes.Count+1);
            string code=stem.Substring(0,Math.Min(3,stem.Length));
            if(!used.Add(code)){
                string prefix=stem.Substring(0,Math.Min(2,stem.Length));
                string extra=Letters(parts.Length>1?parts[familyFirst?1:0]:"")+stem.Substring(code.Length);
                foreach(char c in extra){
                    if(used.Contains(prefix+c))continue;
                    code=prefix+c;break;
                }
                for(int n=2;!used.Add(code);n++){
                    string suffix=n.ToString(CultureInfo.InvariantCulture);
                    code=stem.Substring(0,Math.Min(stem.Length,Math.Max(0,3-suffix.Length)))+suffix;
                }
            }
            codes.Add(code);
        }
        return codes.ToArray();
    }
}
