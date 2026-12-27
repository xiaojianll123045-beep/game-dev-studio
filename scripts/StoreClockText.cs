internal sealed record StoreClockText(string Type, string Close, string First)
{
    internal static StoreClockText Current => Loc.CurrentLangCode switch
    {
        "en" => new("Project type", "Closing month…", "First month may take longer"),
        "zh" => new("项目类型", "月结中…", "首月会较慢"),
        "zh_TW" => new("專案類型", "月結中…", "首月需時較長"),
        "ja" => new("開発の種類", "月次処理中…", "初月は時間がかかります"),
        "ko" => new("개발 유형", "월말 결산 중…", "첫 달은 더 오래 걸립니다"),
        "ru" => new("Вид проекта", "Итоги месяца…", "Первый месяц дольше"),
        "fr" => new("Type de projet", "Clôture du mois…", "Premier mois plus long"),
        "de" => new("Projektart", "Monatsabschluss…", "Erster Monat dauert länger"),
        "es_ES" => new("Tipo de proyecto", "Cerrando el mes…", "El primer mes tarda más"),
        "es_419" => new("Tipo de proyecto", "Cerrando el mes…", "El primer mes tarda más"),
        "pt_BR" => new("Tipo de projeto", "Fechando o mês…", "O primeiro mês demora mais"),
        "pt_PT" => new("Tipo de projeto", "A fechar o mês…", "O primeiro mês demora mais"),
        "it" => new("Tipo di progetto", "Chiusura mese…", "Primo mese più lento"),
        "nl" => new("Projecttype", "Maand afsluiten…", "Eerste maand duurt langer"),
        "pl" => new("Typ projektu", "Zamykanie miesiąca…", "Pierwszy miesiąc trwa dłużej"),
        "uk" => new("Тип проєкту", "Підсумки місяця…", "Перший місяць довший"),
        "cs" => new("Typ projektu", "Měsíční závěrka…", "První měsíc trvá déle"),
        "bg" => new("Тип проект", "Месечен отчет…", "Първият месец е по-бавен"),
        "ro" => new("Tip de proiect", "Închidere lunară…", "Prima lună durează mai mult"),
        "hu" => new("Projekttípus", "Havi zárás…", "Az első hónap tovább tart"),
        "sv" => new("Projekttyp", "Avslutar månaden…", "Första månaden tar längre tid"),
        "nb" => new("Prosjekttype", "Avslutter måneden…", "Første måned tar lengre tid"),
        "da" => new("Projekttype", "Afslutter måned…", "Første måned tager længere tid"),
        "fi" => new("Projektityyppi", "Kuukausi päättyy…", "Ensimmäinen kuukausi kestää"),
        "ar" => new("نوع المشروع", "جارٍ إقفال الشهر…", "قد يستغرق الشهر الأول وقتًا أطول"),
        "el" => new("Τύπος έργου", "Κλείσιμο μήνα…", "Ο πρώτος μήνας αργεί"),
        "tr" => new("Proje türü", "Ay kapanıyor…", "İlk ay daha uzun sürebilir"),
        "id" => new("Jenis proyek", "Menutup bulan…", "Bulan pertama lebih lama"),
        "ms" => new("Jenis projek", "Menutup bulan…", "Bulan pertama lebih lama"),
        "th" => new("ประเภทโครงการ", "กำลังปิดเดือน…", "เดือนแรกอาจใช้เวลานานกว่า"),
        "vi" => new("Loại dự án", "Đang chốt tháng…", "Tháng đầu có thể lâu hơn"),
        "lzh" or "meow_zh" => new("類別", "月結中…", "首月稍久"),
        "meow_ja" => new("種類", "月末処理中…", "初月は時間がかかります"),
        _ => new("Meow", "Meow…", "Meow meow")
    };
    internal static string Date(int year, int month, int day = 0)
    {
        string result = day == 0 ? Loc.TrF("date.year_month_fmt",year,month) : Loc.TrF("date.studio_ymd",year,month,day);
        if (Loc.CurrentLangCode == "en" || !result.Contains($"Y{year}")) return result;
        return day == 0 ? $"{year:D4}-{month:D2}" : $"{year:D4}-{month:D2}-{day:D2}";
    }
}
