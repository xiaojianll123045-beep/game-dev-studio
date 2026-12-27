using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

internal sealed class EconomyInfo
{
    internal EconomyInfo(string code,string name,string region){Code=code;Name=name;Region=region;}
    internal string Code { get; }
    internal string Name { get; }
    internal string Region { get; }
    internal string Iso2 { get; init; }
    internal string English { get; init; }
    internal string Market { get; init; }
    internal string Proxy { get; init; }
    internal bool Playable { get; init; } = true;
    internal bool Estimated { get; init; }
}
internal sealed class EconomyYear
{
    internal long Population { get; set; }
    internal long Internet { get; set; }
    internal long Computers { get; set; }
    internal double Low { get; set; }
    internal double Middle { get; set; }
    internal double High { get; set; }
    internal double LowShare { get; set; }
    internal double MiddleShare { get; set; }
    internal double HighShare { get; set; }
    internal double PcPower { get; set; }
    internal double Institutional { get; set; }
}
internal static class EconomyData
{
    private static readonly Dictionary<string,EconomyInfo> Infos = new Dictionary<string,EconomyInfo>(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string,SortedDictionary<int,EconomyYear>> Years = new Dictionary<string,SortedDictionary<int,EconomyYear>>(StringComparer.OrdinalIgnoreCase);
    static EconomyData()
    {
        Load();
        Directory=WorldAtlas.Load(Infos,Years);
        ByCode=Directory.ToDictionary(e=>e.Code,StringComparer.OrdinalIgnoreCase);
        All=Infos.Values.OrderBy(e=>e.Code,StringComparer.Ordinal).ToArray();
    }
    internal static IReadOnlyDictionary<string,EconomyInfo> ByCode { get; }
    internal static IReadOnlyList<EconomyInfo> Directory { get; }
    internal static IReadOnlyList<EconomyInfo> All { get; }
    internal static string Default(string region) => region switch { "NA"=>"USA", "EU"=>"DEU", "EA"=>"CHN", "EM"=>"IND", "AU"=>"AUS", _=>"USA" };
    internal static EconomyYear Get(string code,int year) { if(!Years.TryGetValue(code,out var map)) throw new KeyNotFoundException("未知经济体代码："+code); var clamped=Math.Clamp(year,1960,2030); return map[clamped]; }
    private static double D(string s)=>double.Parse(s,CultureInfo.InvariantCulture); private static long L(string s)=>long.Parse(s,CultureInfo.InvariantCulture);
    private static void Load() {
        var rows=LooseData.Csv("economy/source/01_经济体主表_56样本.csv").ToList(); Require(rows[0].Fields,"经济体代码","经济体名称","大区代码"); foreach(var r in rows.Skip(1)){if(r.Fields.Length<3)continue; var region=r.Fields[2] switch{"NAM"=>"NA","EUR"=>"EU","EAS"=>"EA","EMA"=>"EM","AUS"=>"AU",_=>throw new FormatException($"经济体主表第 {r.Line} 行未知大区代码 {r.Fields[2]}")}; Infos[r.Fields[0]]=new EconomyInfo(r.Fields[0],r.Fields[1],region);}
        var usage=LooseData.Csv("economy/source/02_经济体用户规模与三阶层付费能力_1960-2030.csv").ToList(); Require(usage[0].Fields,"年份","经济体代码","总人口","网民人数","电脑用户人数","低消费付费能力","中层付费能力","富裕付费能力","低消费占比","中层占比","富裕占比","电脑用户有效付费能力","政企机构采购需求指数");
        foreach(var r in usage.Skip(1)){var f=r.Fields; if(f.Length<19)throw new FormatException("经济体规模CSV列数不足（第 "+r.Line+"行）。"); var y=int.Parse(f[0]); var lowShare=D(f[13]); var middleShare=D(f[14]); var highShare=D(f[15]); if(Math.Abs(lowShare+middleShare+highShare-1d)>0.01) throw new FormatException("经济体份额总和异常（第 "+r.Line+"行）。"); if(!Years.TryGetValue(f[3],out var map)) Years[f[3]]=map=new SortedDictionary<int,EconomyYear>(); map[y]=new EconomyYear{Population=L(f[5]),Internet=L(f[6]),Computers=L(f[7]),Low=D(f[10]),Middle=D(f[11]),High=D(f[12]),LowShare=lowShare,MiddleShare=middleShare,HighShare=highShare,PcPower=D(f[17]),Institutional=D(f[18])}; }
        foreach(var pair in Years) { for(var y=1960;y<=2030;y++) if(!pair.Value.ContainsKey(y)) throw new FormatException("经济体年份不完整："+pair.Key+"缺少"+y); }
    }
    private static void Require(string[] h,params string[] names){foreach(var n in names)if(Array.IndexOf(h,n)<0)throw new FormatException("经济体CSV缺少列："+n);}
}
