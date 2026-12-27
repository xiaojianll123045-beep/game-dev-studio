using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

[Flags]
public enum CompetitorPact { None=0, CrossLicense=1, TakeOrPay=2, DesignWin=4, SecondSource=8, Exclusive=16 }
public sealed class CompetitorSupplySide
{
    public double Dependency { get; set; }
    public double QuarterPaid { get; set; }
    public double QuarterDue { get; set; }
    public double QuarterUndelivered { get; set; }
    public double MarginRevenue { get; set; }
    public bool Breach { get; set; }
    public bool Discount { get; set; }
    public double Pain { get; set; }
    public int ResearchDue { get; set; }
    public int FundedQuarters { get; set; }
    public bool Replaced { get; set; }
    public double Threat { get; set; }
    internal bool HasHistory => Dependency != 0 || QuarterPaid != 0 || QuarterDue != 0 || QuarterUndelivered != 0 || MarginRevenue != 0 ||
        Breach || Discount || Pain != 0 || ResearchDue != 0 || FundedQuarters != 0 || Replaced;
}
public sealed class CompetitorRelation
{
    public double Trust { get; set; }
    public CompetitorSupplySide LowerBuys { get; set; } = new();
    public CompetitorSupplySide UpperBuys { get; set; } = new();
    // Exclusive end months. Separate expiries preserve overlapping deals.
    public int[] Through { get; set; } = new int[5];
    public CompetitorPact Pacts(int month) {
        CompetitorPact result = 0;
        for (int i=0; i<Through.Length; i++) if(Through[i]>month) result |= (CompetitorPact)(1<<i);
        return result;
    }
    public void Sign(CompetitorPact pact, int end) {
        int index=System.Numerics.BitOperations.TrailingZeroCount((uint)pact);
        Through[index]=Math.Max(end,Through[index]);
    }
    internal void End(CompetitorPact pact, int month)
    {
        int index = System.Numerics.BitOperations.TrailingZeroCount((uint)pact);
        Through[index] = Math.Min(Through[index], month);
    }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int BroadPatentSettlementUntil { get; set; }
    public int NextSuitMonth { get; set; }
    public double KnightLoan { get; set; }
    public string Borrower { get; set; } = "";
    public int LoanDue { get; set; }
    public int ComplaintUntil { get; set; }
    public int CaseUntil { get; set; }
    public string Plaintiff { get; set; } = "";
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public TechnologyPatentClaim TechnologyClaim { get; set; }
    public bool Counter { get; set; }
    public double Bond { get; set; }
    public bool Win { get; set; }
    public double Damages { get; set; }
    public double Settled { get; set; }
    public string ContractBuyer { get; set; } = "";
    public double Invoice { get; set; }
    public int DiscountUntil { get; set; }
    public bool RenewDiscount { get; set; } = true;
    internal bool HasHistory(int month) => Trust != 0 || LowerBuys.HasHistory || UpperBuys.HasHistory ||
        DiscountUntil > month || NextSuitMonth > month || KnightLoan > 0 || ComplaintUntil > month || CaseUntil > 0 || Bond > 0 ||
        Settled != 0 || ContractBuyer.Length > 0 || Pacts(month) != CompetitorPact.None;
}
public sealed partial class CompetitorDiplomat
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public double LastShare { get; set; }
    public int DominantQuarters { get; set; }
    public int PoolProgress { get; set; }
    public double PoolPaid { get; set; }
    public int PoolStart { get; set; } = -1;
    public int PoolClosed { get; set; } = -1;
    public int AbuseUntil { get; set; }
    public bool JoinedPool { get; set; }
    public int? PoolSponsor { get; set; }
    public int[] PoolMembers { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public int? PoolLastPaidQuarter { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int PoolNonSolicitationUntil { get; set; }
    public double RegulatoryPressure { get; set; }
    public bool OpenAccess { get; set; }
}
public sealed record CompetitorBilateralEntry(int LowerId, int UpperId, CompetitorRelation Relation);

public sealed class CompetitorDiplomacyData : IJsonOnDeserialized
{
    private readonly SortedDictionary<int, CompetitorDiplomat> companies = new();
    private readonly Dictionary<string, int> companyIds = new(StringComparer.Ordinal);
    private readonly List<CompetitorBilateralEntry> pairs = new();
    private readonly Dictionary<int, SortedSet<int>> peers = new();
    private CompetitorDiplomat[] actorView;
    private bool readCompanies, readPairs;
    private CompetitorDiplomat[] legacyActors;
    private CompetitorRelation[] legacyRelations;

    public int Quarter { get; set; } = -1;
    public string Foundry { get; set; } = "";
    public string RescueLender { get; set; } = "";

    [JsonInclude]
    internal CompetitorDiplomat[] Companies
    {
        get => Actors;
        private set {
            if (value == null) throw new JsonException("Missing diplomacy companies");
            readCompanies = true;
            foreach (var actor in value) AddSavedCompany(actor);
        }
    }

    [JsonInclude]
    internal CompetitorBilateralEntry[] Pairs
    {
        get => pairs.ToArray();
        private set {
            if (value == null) throw new JsonException("Missing diplomacy pairs");
            readPairs = true;
            foreach (var entry in value) {
                if (entry == null || entry.LowerId < 0 || entry.LowerId >= entry.UpperId || !ValidRelation(entry.Relation) ||
                    PairIndex((entry.LowerId, entry.UpperId)) >= 0)
                    throw new JsonException("Invalid bilateral key or state");
                AddPair((entry.LowerId, entry.UpperId), entry.Relation);
            }
        }
    }

    [JsonInclude, JsonPropertyName("Actors"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    internal CompetitorDiplomat[] LegacyActors { get => null; private set => legacyActors = value; }

    [JsonInclude, JsonPropertyName("Relations"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    internal CompetitorRelation[] LegacyRelations { get => null; private set => legacyRelations = value; }

    internal IEnumerable<CompetitorDiplomat> ActiveCompanies => companies.Values;
    internal IEnumerable<KeyValuePair<(int Lower, int Upper), CompetitorRelation>> OrderedPairs =>
        pairs.Select(pair => new KeyValuePair<(int Lower, int Upper), CompetitorRelation>((pair.LowerId, pair.UpperId), pair.Relation));
    internal int PairCount => pairs.Count;
    internal CompetitorDiplomat Company(int id) => companies.GetValueOrDefault(id);
    internal int CompanyId(string name) => name == null ? -1 : companyIds.GetValueOrDefault(name, -1);
    internal IEnumerable<int> Peers(int id) => peers.TryGetValue(id, out var list) ? list : Array.Empty<int>();

    // Compatibility views are snapshots, never dense matrix slots. Relations is contiguous and ordered by company ID pair.
    [JsonIgnore]
    public CompetitorDiplomat[] Actors => actorView ??= companies.Values.ToArray();
    [JsonIgnore]
    public CompetitorRelation[] Relations => OrderedPairs.Select(pair => pair.Value).ToArray();
    public int Slot(string name)
    {
        int id = CompanyId(name);
        return id < 0 ? -1 : Array.BinarySearch(Actors, Company(id), Comparer<CompetitorDiplomat>.Create((a, b) => a.Id.CompareTo(b.Id)));
    }
    public CompetitorRelation Pair(int firstSlot, int secondSlot) => PairById(Actors[firstSlot].Id, Actors[secondSlot].Id);

    private void AddCompany(CompetitorDiplomat actor)
    {
        companies.Add(actor.Id, actor);
        companyIds.Add(actor.Name, actor.Id);
        actorView = null;
    }

    private void AddSavedCompany(CompetitorDiplomat actor)
    {
        if (actor == null || actor.Id < 0 || string.IsNullOrEmpty(actor.Name) ||
            companies.ContainsKey(actor.Id) || companyIds.ContainsKey(actor.Name))
            throw new JsonException("Invalid diplomacy company");
        AddCompany(actor);
    }

    internal void RefreshCompanies(IEnumerable<(int Id, string Name)> active)
    {
        var retained = new HashSet<int>();
        foreach (var (id, name) in active) {
            retained.Add(id);
            if (!companies.TryGetValue(id, out var actor)) AddCompany(new() { Id = id, Name = name });
            else if (actor.Name != name) {
                companyIds.Remove(actor.Name);
                actor.Name = name;
                companyIds.Add(name, id);
            }
        }
        foreach (int id in companies.Keys.Where(id => !retained.Contains(id)).ToArray()) {
            companyIds.Remove(companies[id].Name);
            companies.Remove(id);
            actorView = null;
            foreach (var pair in pairs.Where(pair => pair.LowerId == id || pair.UpperId == id).ToArray())
                RemovePair((pair.LowerId, pair.UpperId));
        }
    }

    internal void ReclaimNeutralPairs(int month)
    {
        // Iterate only the sorted pair index. No hash-set enumeration affects reclaim order or saves.
        foreach (var pair in OrderedPairs.Where(pair => !pair.Value.HasHistory(month) && pair.Value.Trust == 0).Select(pair => pair.Key).ToArray())
            RemovePair(pair);
    }

    private void AddPair((int Lower, int Upper) key, CompetitorRelation relation)
    {
        int index = PairIndex(key);
        if (index >= 0) throw new ArgumentException("Duplicate bilateral pair");
        pairs.Insert(~index, new(key.Lower, key.Upper, relation));
        if (!peers.TryGetValue(key.Lower, out var lowerPeers)) peers.Add(key.Lower, lowerPeers = new());
        if (!peers.TryGetValue(key.Upper, out var upperPeers)) peers.Add(key.Upper, upperPeers = new());
        lowerPeers.Add(key.Upper);
        upperPeers.Add(key.Lower);
    }

    internal CompetitorRelation PairById(int a, int b, bool create = false)
    {
        if (a < 0 || b < 0 || a == b) return null;
        var key = a < b ? (a, b) : (b, a);
        int index = PairIndex(key);
        if (index >= 0) return pairs[index].Relation;
        if (!create || !companies.ContainsKey(a) || !companies.ContainsKey(b)) return null;
        var relation = new CompetitorRelation();
        AddPair(key, relation);
        return relation;
    }

    internal void RemovePair((int Lower, int Upper) key)
    {
        int index = PairIndex(key);
        if (index < 0) return;
        pairs.RemoveAt(index);
        peers[key.Lower].Remove(key.Upper);
        peers[key.Upper].Remove(key.Lower);
        if (peers[key.Lower].Count == 0) peers.Remove(key.Lower);
        if (peers[key.Upper].Count == 0) peers.Remove(key.Upper);
    }

    private int PairIndex((int Lower, int Upper) key)
    {
        int low = 0, high = pairs.Count - 1;
        while (low <= high) {
            int slot = low + (high - low) / 2;
            var pair = pairs[slot];
            int order = (pair.LowerId, pair.UpperId).CompareTo(key);
            if (order == 0) return slot;
            if (order < 0) low = slot + 1;
            else high = slot - 1;
        }
        return ~low;
    }

    private static bool ValidRelation(CompetitorRelation relation) => relation is { Through.Length: 5, LowerBuys: not null,
        UpperBuys: not null, ContractBuyer: not null } && double.IsFinite(relation.Trust) && Math.Abs(relation.Trust) <= 1;

    public void OnDeserialized()
    {
        if (legacyActors == null && legacyRelations == null) {
            if (readCompanies != readPairs) throw new JsonException("Incomplete bilateral register");
            foreach (var pair in OrderedPairs)
                if (!companies.ContainsKey(pair.Key.Lower) || !companies.ContainsKey(pair.Key.Upper))
                    throw new JsonException("Bilateral pair references an unknown company");
            return;
        }
        const int majors = 16, specialists = 28;
        if (readCompanies || readPairs || legacyActors?.Length != majors + specialists ||
            legacyRelations?.Length != majors * majors + specialists)
            throw new JsonException("Invalid legacy bilateral register");
        foreach (var actor in legacyActors)
            if (actor != null) AddSavedCompany(actor);
        for (int slot = 0; slot < legacyRelations.Length; slot++) {
            var relation = legacyRelations[slot];
            if (relation == null) continue;
            int first = slot < majors * majors ? slot / majors : 0;
            int second = slot < majors * majors ? slot % majors : majors + slot - majors * majors;
            if (first >= second || legacyActors[first] is not {} a || legacyActors[second] is not {} b || !ValidRelation(relation))
                throw new JsonException("Invalid legacy bilateral pair");
            // Threat is derived from current market contact at the next quarterly close.
            relation.LowerBuys.Threat = relation.UpperBuys.Threat = 0;
            if (!relation.HasHistory(Math.Max(0, Quarter * 3))) continue;
            if (a.Id > b.Id) (relation.LowerBuys, relation.UpperBuys) = (relation.UpperBuys, relation.LowerBuys);
            AddPair((Math.Min(a.Id, b.Id), Math.Max(a.Id, b.Id)), relation);
        }
        legacyActors = null;
        legacyRelations = null;
    }
}

