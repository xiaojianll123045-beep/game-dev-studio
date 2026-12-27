using System;
using System.Collections.Generic;

internal record L3Profile(long Id, string Name, string Sector, string Region, long Staff, decimal Cash, string[] Employees);

public sealed partial class L3World
{
    private const int ViewLifetimeMonths = 6;
    private const int EmployeePreviewLimit = 8;
    private readonly Dictionary<long, CachedL3View> _views = new();

    private sealed record CachedL3View(ulong Seed, string Region, string Sector, string Name)
    {
        internal string[] Employees { get; set; } = Array.Empty<string>();
        internal int LastViewedMonth { get; set; }
    }

    internal int CachedViews => _views.Count;

    internal int CachedEmployeeViews => System.Linq.Enumerable.Count(_views.Values, v => v.Employees.Length != 0);
    internal L3Profile Preview(long id, int month) => ReadProfile(id, month, false);
    internal L3Profile View(long id, int month) => ReadProfile(id, month, true);

    private L3Profile ReadProfile(long id, int month, bool includeEmployees)
    {
        if (!TryLocate(id, out var region, out var bucket, out _))
        {
            _views.Remove(id);
            return null;
        }

        if (!_views.TryGetValue(id, out var view) || view.Seed != Seed || view.Region != region.Id || view.Sector != bucket.Sector)
        {
            view = CreateView(id, region.Id, bucket.Sector, month);
            _views[id] = view;
        }
        view.LastViewedMonth = Math.Max(view.LastViewedMonth, month);

        // These are current per-firm estimates from the aggregate bucket.
        long staff = bucket.Staff / bucket.Count;
        int previewCount = includeEmployees ? (int)Math.Min(staff, EmployeePreviewLimit) : 0;
        if (view.Employees.Length < previewCount)
            view.Employees = EmployeeNames(id, region.Id, previewCount);
        return new L3Profile(id, view.Name, bucket.Sector, region.Id, staff, bucket.Cash / bucket.Count, view.Employees[..previewCount]);
    }

    internal void Evict(int month)
    {
        List<long> expired = null;
        foreach (var (id, view) in _views)
        {
            if ((long)month - view.LastViewedMonth >= ViewLifetimeMonths)
                (expired ??= new()).Add(id);
        }
        if (expired == null) return;
        foreach (long id in expired) _views.Remove(id);
    }

    private CachedL3View CreateView(long id, string region, string sector, int month)
    {
        var naming = ViewNamingForRegion(region);
        // A display-only seed keeps inspection order out of the simulation streams.
        ulong origin = IndustryReplayState.Mix(Seed ^ (ulong)id ^ 0x34741EA7F22AAA05UL);
        int Draw(int slot, int count) => (int)(IndustryReplayState.Mix(unchecked(origin + 0x9E3779B97F4A7C15UL * (ulong)slot)) % (ulong)count);

        string brand = naming.Brands[Draw(1, naming.Brands.Length)];
        string owner = naming.Family[Draw(2, naming.Family.Length)];
        string company = string.Join(naming.CompanySeparator, brand, owner);
        string trade = sector switch
        {
            "local" => naming.Trades[0],
            "repair" => naming.Trades[1],
            "logistics" => naming.Trades[2],
            "services" => naming.Trades[3],
            _ => string.Empty
        };
        if (trade.Length > 0) company += naming.CompanySeparator + trade;

        return new CachedL3View(Seed, region, sector, company) { LastViewedMonth = month };
    }

    private string[] EmployeeNames(long id, string region, int count)
    {
        var naming = ViewNamingForRegion(region);
        ulong origin = IndustryReplayState.Mix(Seed ^ (ulong)id ^ 0x34741EA7F22AAA05UL);
        int Draw(int slot, int size) => (int)(IndustryReplayState.Mix(unchecked(origin + 0x9E3779B97F4A7C15UL * (ulong)slot)) % (ulong)size);
        var employees = new string[count];
        int familyStart = Draw(4, naming.Family.Length);
        for (int i = 0; i < employees.Length; i++)
        {
            string given = naming.Given[Draw(5 + i, naming.Given.Length)];
            string family = naming.Family[(familyStart + i) % naming.Family.Length];
            employees[i] = naming.FamilyFirst ? family + naming.PersonSeparator + given : given + naming.PersonSeparator + family;
        }
        return employees;
    }

    private sealed record ViewNaming(string[] Brands, string[] Given, string[] Family, string[] Trades,
        string CompanySeparator = " ", bool FamilyFirst = false, string PersonSeparator = " ");

    private static ViewNaming ViewNamingForRegion(string region) => (region?.ToUpperInvariant()) switch
    {
        "CHN" or "CN" or "EA" => ChineseViewNaming,
        "JPN" or "JP" => JapaneseViewNaming,
        "KOR" or "KR" => KoreanViewNaming,
        "DEU" or "DE" or "AUT" or "AT" or "EU" => GermanViewNaming,
        "FRA" or "FR" or "MAF" or "COD" or "CD" => FrenchViewNaming,
        "ESP" or "ES" or "MEX" or "MX" or "CAM" or "CAR" or "CUB" or "CU" => SpanishViewNaming,
        "BRA" or "BR" or "PRT" or "PT" or "SAM" => PortugueseViewNaming,
        "IND" or "IN" or "EM" or "SAS" => IndianViewNaming,
        "IDN" or "ID" or "SEA" => IndonesianViewNaming,
        "KAZ" or "KZ" or "CAS" => KazakhViewNaming,
        "TUR" or "TR" or "WAS" => TurkishViewNaming,
        "EGY" or "EG" or "NAF" => EgyptianViewNaming,
        "KEN" or "KE" or "EAF" => KenyanViewNaming,
        "NGA" or "NG" or "WAF" => NigerianViewNaming,
        "ZAF" or "ZA" or "SAF" => SouthAfricanViewNaming,
        _ => EnglishViewNaming
    };

    private static readonly ViewNaming EnglishViewNaming = new(
        ["Oak Street", "Harbour", "Maple", "Bridgeway", "Pine Hill", "Westfield", "Greenbank", "Lakeside"],
        ["Amelia", "Sam", "Maya", "Oliver", "Sophie", "Noah", "Daniel", "Chloe"],
        ["Bennett", "Carter", "Brooks", "Wilson", "Taylor", "Miller", "Morgan", "Reed"],
        ["Community Services", "Repairs", "Delivery", "Technical Services"]);

    private static readonly ViewNaming ChineseViewNaming = new(
        ["兴业", "瑞和", "万顺", "新城", "诚达", "华丰", "明远", "安泰"],
        ["晓雨", "明轩", "佳怡", "子涵", "文博", "思远", "逸晨", "欣悦"],
        ["陈", "王", "李", "张", "赵", "林", "黄", "周"],
        ["生活服务", "设备维修", "同城配送", "技术服务"], "", true, "");

    private static readonly ViewNaming JapaneseViewNaming = new(
        ["青葉", "桜町", "港南", "緑丘", "吉野", "南風", "高原", "川辺"],
        ["葵", "悠斗", "凛", "陽菜", "大輔", "美咲", "里奈", "拓海"],
        ["佐藤", "鈴木", "高橋", "田中", "伊藤", "山本", "中村", "小林"],
        ["生活サービス", "修理工房", "配送店", "技術サービス"], "", true, "");

    private static readonly ViewNaming KoreanViewNaming = new(
        ["한빛", "새봄", "푸른길", "강변", "해솔", "한마음", "별빛", "청솔"],
        ["민준", "서연", "진우", "유나", "수현", "지훈", "민서", "현우"],
        ["김", "이", "박", "최", "정", "강", "윤", "장"],
        ["생활서비스", "수리센터", "지역배송", "기술 서비스"], " ", true, "");

    private static readonly ViewNaming GermanViewNaming = new(
        ["Lindenhof", "Am Markt", "Sonnental", "Altstadt", "Westend", "Hafenblick", "Bergwald", "Stadtpark"],
        ["Anna", "Lukas", "Mia", "Leon", "Marie", "Felix", "Lena", "Jonas"],
        ["Weber", "Bauer", "Schneider", "Fischer", "Becker", "Keller", "Hoffmann", "Wagner"],
        ["Haushaltsservice", "Reparaturdienst", "Kurierdienst", "Technikservice"]);

    private static readonly ViewNaming FrenchViewNaming = new(
        ["Bellevue", "Montclair", "Les Tilleuls", "Saint-Laurent", "Le Pont", "Beaupré", "Les Rives", "Val Fleuri"],
        ["Amélie", "Louis", "Camille", "Gabriel", "Alice", "Jules", "Léa", "Hugo"],
        ["Martin", "Bernard", "Dubois", "Petit", "Robert", "Laurent", "Simon", "Leroy"],
        ["Services à domicile", "Atelier de réparation", "Livraison locale", "Services techniques"]);

    private static readonly ViewNaming SpanishViewNaming = new(
        ["La Alameda", "Buenavista", "Los Pinos", "Santa Rosa", "El Prado", "La Ribera", "Valle Verde", "San Miguel"],
        ["Lucía", "Mateo", "Sofía", "Diego", "Elena", "Manuel", "Valeria", "Gabriel"],
        ["García", "López", "Ruiz", "Morales", "Rivera", "Vargas", "Torres", "Castillo"],
        ["Servicios del Hogar", "Taller de Reparación", "Mensajería Local", "Servicios Técnicos"]);

    private static readonly ViewNaming PortugueseViewNaming = new(
        ["Boa Vista", "Vila Nova", "Jardim Novo", "Bela Serra", "Vale Verde", "São Bento", "Ponte Alta", "Nova Esperança"],
        ["Ana", "João", "Mariana", "Pedro", "Sofia", "Rafael", "Beatriz", "Miguel"],
        ["Silva", "Santos", "Oliveira", "Costa", "Pereira", "Ribeiro", "Moreira", "Almeida"],
        ["Serviços Domésticos", "Reparos", "Entregas", "Serviços Técnicos"]);

    private static readonly ViewNaming IndianViewNaming = new(
        ["Lotus", "Gulmohar", "Sahyadri", "Narmada", "Udaya", "Navrang", "Konkan", "Shivalik"],
        ["Ananya", "Arjun", "Meera", "Dev", "Priya", "Kabir", "Neha", "Rohan"],
        ["Patel", "Rao", "Sharma", "Singh", "Nair", "Desai", "Iyer", "Gupta"],
        ["Home Services", "Repair Works", "Local Delivery", "Technical Services"]);

    private static readonly ViewNaming IndonesianViewNaming = new(
        ["Pelita", "Nusa", "Mekar", "Cahaya", "Surya", "Meranti", "Pusaka", "Melati"],
        ["Dewi", "Rizki", "Sari", "Dimas", "Ayu", "Arif", "Putri", "Agus"],
        ["Wijaya", "Pratama", "Santoso", "Saputra", "Wibowo", "Hidayat", "Utama", "Kusuma"],
        ["Jasa Rumah Tangga", "Bengkel", "Kurir", "Jasa Teknis"]);

    private static readonly ViewNaming KazakhViewNaming = new(
        ["Арман", "Самал", "Алатау", "Ақжайық", "Алтын", "Бәйтерек", "Жайлау", "Қаратау"],
        ["Айдана", "Нұрлан", "Аружан", "Ержан", "Дана", "Асан", "Айгүл", "Әлихан"],
        ["Омаров", "Ахметов", "Серікбаев", "Нұртаев", "Төлеуов", "Айтбаев", "Қасымов", "Беков"],
        ["тұрмыстық қызмет", "жөндеу шеберханасы", "жеткізу қызметі", "техникалық қызмет"]);

    private static readonly ViewNaming TurkishViewNaming = new(
        ["Çınar", "Yıldız", "Güneş", "Yeşilova", "Pınar", "Akarsu", "Umut", "Martı"],
        ["Elif", "Emre", "Zeynep", "Mert", "Defne", "Kerem", "Derya", "Deniz"],
        ["Yılmaz", "Kaya", "Demir", "Şahin", "Aydın", "Çelik", "Kara", "Koç"],
        ["Ev Hizmetleri", "Tamir Atölyesi", "Kurye", "Teknik Hizmetler"]);

    private static readonly ViewNaming EgyptianViewNaming = new(
        ["النيل", "الروضة", "المرجان", "الواحة", "الصفا", "الهدى", "الفجر", "السلام"],
        ["مريم", "أحمد", "نور", "يوسف", "سلمى", "عمر", "ليلى", "كريم"],
        ["منصور", "حسن", "سليمان", "إبراهيم", "محمود", "صالح", "سعيد", "حسين"],
        ["للخدمات المنزلية", "للصيانة", "للتوصيل المحلي", "للخدمات التقنية"]);

    private static readonly ViewNaming KenyanViewNaming = new(
        ["Acacia", "Highland", "Mwangaza", "Karibu", "Rift Valley", "Jirani", "Kirima", "Nuru"],
        ["Amina", "Brian", "Wanjiku", "David", "Grace", "Kamau", "Faith", "Juma"],
        ["Mwangi", "Otieno", "Wekesa", "Mutua", "Kiptoo", "Maina", "Ouma", "Njoroge"],
        ["Home Services", "Repair Workshop", "Local Couriers", "Technical Services"]);

    private static readonly ViewNaming NigerianViewNaming = new(
        ["Palm Grove", "New Dawn", "Mainland", "Evergreen", "Cedar", "Oasis", "Unity", "Hillside"],
        ["Amina", "Chidi", "Tola", "Emeka", "Hadiza", "Kunle", "Amaka", "Bola"],
        ["Okafor", "Adeyemi", "Bello", "Okeke", "Abubakar", "Balogun", "Nwosu", "Adebayo"],
        ["Home Services", "Repair Workshop", "Local Couriers", "Technical Services"]);

    private static readonly ViewNaming SouthAfricanViewNaming = new(
        ["Protea", "Jacaranda", "Eastgate", "Silverleaf", "Hillcrest", "Karoo", "Greenfields", "Blue Crane"],
        ["Sipho", "Naledi", "Thabo", "Lerato", "Zanele", "Pieter", "Mandla", "Anika"],
        ["Dlamini", "Khumalo", "Mokoena", "Botha", "Nkosi", "Molefe", "Jacobs", "Sithole"],
        ["Home Services", "Repair Centre", "Local Couriers", "Technical Services"]);
}
