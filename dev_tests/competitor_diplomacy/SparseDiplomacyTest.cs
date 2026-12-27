using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;

internal static class SparseDiplomacyTest
{
    private static int checks;
    private static void Check(bool ok,string why)
    {
        checks++;
        if(!ok) throw new Exception(why);
    }

    private static CompetitorDiplomacyData Deserialize(string json) => (CompetitorDiplomacyData)JsonSerializer.Deserialize(json,typeof(CompetitorDiplomacyData),
        new JsonSerializerOptions { IncludeFields = true });

    private static string Serialize(CompetitorDiplomacyData data) => JsonSerializer.Serialize(data,typeof(CompetitorDiplomacyData),
        new JsonSerializerOptions { IncludeFields = true });

    private static CompetitorDiplomacyData Fixture(int count=300)
    {
        var data = new CompetitorDiplomacyData();
        var refresh = typeof(CompetitorDiplomacyData).GetMethod("RefreshCompanies",BindingFlags.Instance|BindingFlags.NonPublic);
        var tuple = typeof(ValueTuple<,>).MakeGenericType(typeof(int),typeof(string));
        var array = Array.CreateInstance(tuple,count);
        for(int i=0;i<count;i++) array.SetValue(Activator.CreateInstance(tuple,count-1-i,$"Sparse {count-1-i:000}"),i);
        refresh.Invoke(data,new object[]{array});
        return data;
    }

    public static void Main()
    {
        var data = Fixture();
        Check(data.Actors.Length==300 && data.Actors.Select(a=>a.Id).SequenceEqual(Enumerable.Range(0,300)),"stable ID order");
        Check(data.Relations.Length==0 && data.PairCount==0,"300 companies must not allocate 44,850 empty pairs");
        var pair = typeof(CompetitorDiplomacyData).GetMethod("PairById",BindingFlags.Instance|BindingFlags.NonPublic);
        CompetitorRelation Pair(int a,int b,bool create=false) => (CompetitorRelation)pair.Invoke(data,new object[]{a,b,create});
        Check(Pair(1,299)==null && Pair(-1,1,true)==null && Pair(2,2,true)==null,"read/invalid pair does not create");
        var high=Pair(299,7,true); var low=Pair(0,3,true); var middle=Pair(101,17,true);
        high.LowerBuys.Dependency=.25; middle.UpperBuys.Threat=.75;
        Check(data.Relations.SequenceEqual(new[]{low,high,middle}) && data.Relations.All(r=>r!=null),"contiguous sorted compatibility array");
        Check(data.OrderedPairs.Select(p=>p.Key).SequenceEqual(new[]{(0,3),(7,299),(17,101)}),"(min_id,max_id) lexicographic ordering");
        Check(ReferenceEquals(high,Pair(7,299)) && high.LowerBuys.Dependency==.25,"stable reverse ID lookup and buyer orientation");
        string before=Serialize(data);
        var restored=Deserialize(before);
        Check(Serialize(restored)==before && restored.Relations.Length==3,"sparse round-trip is deterministic and byte-identical");
        var reclaim=typeof(CompetitorDiplomacyData).GetMethod("ReclaimNeutralPairs",BindingFlags.Instance|BindingFlags.NonPublic);
        reclaim.Invoke(data,new object[]{12});
        Check(data.PairCount==1 && data.OrderedPairs.Single().Key==(7,299),"neutral edges reclaimed; actual history retained");
        data.RefreshCompanies(Enumerable.Range(0,299).Select(id=>(id,$"Sparse {id:000}")));
        Check(data.PairCount==0,"company removal releases incident pairs");
        var actors=Enumerable.Range(0,44).Select(i=>new CompetitorDiplomat {Id=i==0?0:100-i,Name=$"Legacy {i}"}).ToArray();
        var relations=new CompetitorRelation[284];
        relations[1]=new CompetitorRelation {Trust=.5,LowerBuys=new(){Dependency=.4}};
        relations[256]=new CompetitorRelation {LowerBuys=new(){QuarterDue=800},UpperBuys=new(){Threat=.9}};
        relations[2]=new CompetitorRelation {LowerBuys=new(){Threat=.8}};
        var migrated=Deserialize(JsonSerializer.Serialize(new {Actors=actors,Relations=relations}));
        Check(migrated.PairCount==2 && migrated.OrderedPairs.Select(p=>p.Key).SequenceEqual(new[]{(56,100),(99,100)}),"legacy 284-slot migration");
        Check(migrated.OrderedPairs.Single(p=>p.Key==(56,100)).Value.LowerBuys.Dependency==.4 &&
            migrated.OrderedPairs.Single(p=>p.Key==(99,100)).Value.UpperBuys.QuarterDue==800,"legacy orientation and sparse pruning");
        var publicRelations=typeof(CompetitorDiplomacyData).GetProperty("Relations");
        Check(publicRelations.CanRead && !publicRelations.CanWrite,"Relations compatibility view is read-only and cannot reintroduce dense slots");
        Console.WriteLine($"DIPLOMACY SPARSE PASS checks={checks}, companies=300, initial_pairs=0, dense_equivalent=44850, created=3, reclaimed=2, legacy_slots=284, migrated=2");
    }
}

