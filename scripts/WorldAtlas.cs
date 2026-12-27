using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

internal static class WorldAtlas
{
    internal static IReadOnlyList<string> Markets { get; } = Array.AsReadOnly(new[] { "NAM", "CAM", "CAR", "SAM", "NEU", "WEU", "SEU", "EEU", "EAS", "SEA", "SAS", "CAS", "WAS", "NAF", "EAF", "WAF", "MAF", "SAF", "ANZ", "MEL", "MIC", "POL" });
    internal static string Label(string market) => market switch
    {
        "NAM" => Loc.UiText("北美洲", "Northern America"),
        "CAM" => Loc.UiText("拉丁美洲 · 中美洲", "Central America"),
        "CAR" => Loc.UiText("拉丁美洲 · 加勒比", "Caribbean"),
        "SAM" => Loc.UiText("拉丁美洲 · 南美洲", "South America"),
        "NEU" => Loc.UiText("北欧", "Northern Europe"),
        "WEU" => Loc.UiText("西欧", "Western Europe"),
        "SEU" => Loc.UiText("南欧", "Southern Europe"),
        "EEU" => Loc.UiText("东欧", "Eastern Europe"),
        "EAS" => Loc.UiText("东亚", "Eastern Asia"),
        "SEA" => Loc.UiText("东南亚", "South-eastern Asia"),
        "SAS" => Loc.UiText("南亚", "Southern Asia"),
        "CAS" => Loc.UiText("中亚", "Central Asia"),
        "WAS" => Loc.UiText("西亚", "Western Asia"),
        "NAF" => Loc.UiText("北非", "Northern Africa"),
        "EAF" => Loc.UiText("东非", "Eastern Africa"),
        "WAF" => Loc.UiText("西非", "Western Africa"),
        "MAF" => Loc.UiText("中非", "Middle Africa"),
        "SAF" => Loc.UiText("南部非洲", "Southern Africa"),
        "ANZ" => Loc.UiText("澳大利亚与新西兰", "Australia and New Zealand"),
        "MEL" => Loc.UiText("美拉尼西亚", "Melanesia"),
        "MIC" => Loc.UiText("密克罗尼西亚", "Micronesia"),
        "POL" => Loc.UiText("波利尼西亚", "Polynesia"),
        "ANT" => Loc.UiText("南极洲", "Antarctica"),
        _ => market ?? ""
    };
    internal static IReadOnlyList<EconomyInfo> Countries => EconomyData.Directory;
    internal static string MarketOf(string code) => code != null && EconomyData.ByCode.TryGetValue(code, out var info) ? info.Market : null;

    private sealed record Entry(string Code,string Iso2,string Name,string English,string Market,string Region,string Proxy,
        bool Playable,bool Estimated,double Ratio,long Fallback, Dictionary<int,double?> Population, Dictionary<int,double?> Internet);

    private static double? Interpolate(Dictionary<int,double?> points, int year)
    {
        if (points.TryGetValue(year,out var exact) && exact.HasValue) return exact;
        int lo=int.MinValue, hi=int.MaxValue;
        foreach (var (y,v) in points)
        {
            if (!v.HasValue) continue;
            if (y<year && y>lo) lo=y;
            if (y>year && y<hi) hi=y;
        }
        if (lo==int.MinValue) return null;
        if (hi==int.MaxValue) return points[lo];
        return points[lo]+(points[hi]-points[lo])*(year-lo)/(hi-lo);
    }

    internal static EconomyInfo[] Load(Dictionary<string,EconomyInfo> infos, Dictionary<string,SortedDictionary<int,EconomyYear>> years)
    {
        var rows=JsonSerializer.Deserialize<Entry[]>(LooseData.ReadText("economy/atlas.json"));
        var directory=new List<EconomyInfo>();
        var samples=infos.Keys.ToHashSet();
        foreach (var row in rows)
        {
            if (row.Playable && (!Markets.Contains(row.Market) || !samples.Contains(row.Proxy) || row.Ratio is < .25 or > 1.8 ||
                row.Estimated==samples.Contains(row.Code) || (!row.Estimated && infos[row.Code].Region!=row.Region)))
                throw new FormatException("Invalid atlas row: "+row.Code);
            var info=new EconomyInfo(row.Code,row.Estimated?row.Name:infos[row.Code].Name,row.Region){
                Iso2=row.Iso2,English=row.English,Market=row.Market,Estimated=row.Estimated,Playable=row.Playable,Proxy=row.Proxy};
            directory.Add(info);
            if (!row.Playable) continue;
            infos[row.Code]=info;
            if (!row.Estimated) continue;
            var series=years[row.Code]=new();
            var reference=years[row.Proxy];
            double anchor=Interpolate(row.Population,2024)??row.Fallback;
            if (anchor<=0) throw new FormatException(row.Code+" population");
            for(int year=1960;year<=2030;year++)
            {
                var basis=reference[year];
                double size=Interpolate(row.Population,year)??anchor*basis.Population/Math.Max(1,reference[2024].Population);
                long pop=Math.Max(1,(long)Math.Round(size));
                double users=Interpolate(row.Internet,year)/100 ?? (double)basis.Internet/Math.Max(1,basis.Population);
                double pc=(double)basis.Computers/Math.Max(1,basis.Population)*Math.Sqrt(row.Ratio);
                series.Add(year,new EconomyYear { Population=pop, Internet=year<1990?0:(long)Math.Round(pop*Math.Clamp(users,0,1)),
                    Computers=(long)Math.Round(pop*Math.Clamp(pc,0,1)),Low=basis.Low*row.Ratio,Middle=basis.Middle*row.Ratio,
                    High=basis.High*row.Ratio, LowShare=basis.LowShare, MiddleShare=basis.MiddleShare, HighShare=basis.HighShare,
                    PcPower=basis.PcPower*row.Ratio, Institutional=basis.Institutional*row.Ratio });
            }
        }
        if (!samples.IsSubsetOf(directory.Where(e=>e.Playable).Select(e=>e.Code)) || Markets.Any(m=>!infos.Values.Any(e=>e.Market==m)))
            throw new FormatException("Incomplete world atlas");
        EconomicRegionCatalog.ValidateAtlas(infos);
        return directory.ToArray();
    }
}
