internal static class StorehrText
{
    internal static string OvertimePay => Loc.CurrentLangCode switch
    {
        "en" => "Overtime pay",
        "zh" => "加班费",
        "zh_TW" => "加班費",
        "ja" => "残業代",
        "ko" => "초과 근무 수당",
        "ru" => "Оплата сверхурочных",
        "fr" => "Heures supplémentaires",
        "de" => "Überstundenvergütung",
        "es_ES" => "Pago de horas extra",
        "es_419" => "Pago de horas extra",
        "pt_BR" => "Horas extras",
        "pt_PT" => "Horas extraordinárias",
        "it" => "Straordinari",
        "nl" => "Overwerkvergoeding",
        "pl" => "Płaca za nadgodziny",
        "uk" => "Оплата понаднормових",
        "cs" => "Odměna za přesčasy",
        "bg" => "Заплащане за извънреден труд",
        "ro" => "Plata orelor suplimentare",
        "hu" => "Túlóradíj",
        "sv" => "Övertidsersättning",
        "nb" => "Overtidsbetaling",
        "da" => "Overtidsbetaling",
        "fi" => "Ylityökorvaus",
        "ar" => "أجر العمل الإضافي",
        "el" => "Αμοιβή υπερωριών",
        "tr" => "Fazla mesai ücreti",
        "id" => "Upah lembur",
        "ms" => "Bayaran kerja lebih masa",
        "th" => "ค่าล่วงเวลา",
        "vi" => "Tiền tăng ca",
        "lzh" => "加勤之資",
        "meow" => "Meow meow",
        "meow_zh" => "喵喵喵",
        "meow_ja" => "にゃにゃ",
        _ => "加班费"
    };

    internal static string CovenantDuration(int months) => Loc.CurrentLangCode switch
    {
        "zh" or "zh_TW" or "ja" or "ko" or "lzh" => $"{months}{Loc.Tr("ui.month_unit")}",
        _ => $"{months} × {Loc.Tr("misc.month")}"
    };
}
