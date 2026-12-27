using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

internal static class AtlasTime
{
    private const string FileName="economy/source/06_历史市场.csv";
    private sealed record Period(int Start,int End,string Group,string Zh,string En,double Reach);
    private static readonly Dictionary<string,List<Period>> History=Read();
    private static Dictionary<string,List<Period>> Read()
    {
        var data=new Dictionary<string,List<Period>>();
        using var rows=LooseData.Csv(FileName).GetEnumerator();
        if(!rows.MoveNext())throw new FormatException(FileName+" 第1行缺表头");
        var header=rows.Current.Fields;
        foreach(var field in new[]{"code","start","end","group","zh","en","access"})
            if(header.Count(h=>h==field)!=1)throw new FormatException($"{FileName} 第1行缺少或重复 {field}");
        while(rows.MoveNext())
        {
            var (line,fields)=rows.Current;
            FormatException Bad(string field)=>new($"{FileName} 第{line}行 {field} 无效或区间重叠");
            string Get(string field){int i=Array.IndexOf(header,field);return i<fields.Length?fields[i].Trim():throw Bad(field);}
            int Date(string key)=>int.TryParse(Get(key),out var n)&&n>=196001&&n%100 is >=1 and <=12?n:throw Bad(key);
            var code=Get("code");
            if(!EconomyData.ByCode.ContainsKey(code))throw Bad("code");
            if(!data.TryGetValue(code,out var list))data[code]=list=new();
            int start=Date("start"),end=Date("end");
            if(start>=end||list.Any(p=>p.Start<end&&p.End>start))throw Bad("start/end");
            if(!double.TryParse(Get("access"),NumberStyles.Float,CultureInfo.InvariantCulture,out var r)||!double.IsFinite(r)||r<0||r>1)throw Bad("access");
            if(Get("group").Length!=3)throw Bad("group");
            list.Add(new(start,end,Get("group"),Get("zh"),Get("en"),r));
        }
        return data;
    }
    private static Period At(string code,int year,int month)
    {
        if(code!=null && History.TryGetValue(code,out var list))foreach(var p in list)
            if(year*100+month>=p.Start && year*100+month<p.End)return p;
        return null;
    }
    internal static bool Domestic(string a,string b,int year,int month) =>
        (At(a,year,month)?.Group??a)==(At(b,year,month)?.Group??b);
    internal static double Access(string code,int year,int month)=>At(code,year,month)?.Reach??1;
    internal static string Name(EconomyInfo e,int year,int month)
    {
        string label=Loc.UiText(e.Name,e.English);
        var p=At(e.Code,year,month);
        if(p==null || p.Zh.Length==0 || p.Group==e.Code)return label;
        return Loc.UiText(p.Zh,p.En)+" · "+label;
    }
    internal static string Note(string code,int year,int month)
    {
        var k=Access(code,year,month);
        return k < 1 ? Loc.TrF("ui.conflict_reach", k) : "";
    }
}
