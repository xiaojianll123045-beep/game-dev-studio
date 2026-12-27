using System;
using System.Collections.Generic;
using System.Linq;

public sealed partial class EmpireState
{
    public double HardwareMarket {get;set;} public double SupplyMaturity {get;set;} public double MarketMargin {get;set;}
    public Dictionary<int,int> EntryStreak {get;set;}=new(); public Dictionary<int,int> EntryDue {get;set;}=new();
    public Dictionary<int,int> EntryObserved {get;set;}=new();
    public int AlumniProcessed {get;set;} public int StarsFormed {get;set;} public int TalentUntil {get;set;}
    public bool ObserveEntry(EmpireEntrant e,int q,double market,double maturity,double margin)
    {
        if(EntryDue.TryGetValue(e.Key,out int due))return q>=due;
        if(EntryObserved.TryGetValue(e.Key,out int previous) && q<=previous)return false;
        if(EntryObserved.TryGetValue(e.Key,out previous) && q!=previous+1)EntryStreak[e.Key]=0;
        EntryObserved[e.Key]=q;
        int streak=market>=e.Market && maturity>=e.Maturity && margin>=e.Margin?EntryStreak.GetValueOrDefault(e.Key)+1:0;
        EntryStreak[e.Key]=streak; if(streak>=e.Quarters)EntryDue[e.Key]=q+e.Warning;
        return false;
    }
}
