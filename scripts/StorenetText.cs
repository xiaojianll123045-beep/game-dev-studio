internal static class StorenetText
{
    internal static string Contribution => Loc.CurrentLangCode switch
    {
        "en" => "Your contribution",
        "zh" => "我方投入",
        "zh_TW" => "我方投入",
        "ja" => "自社の貢献",
        "ko" => "자사 기여도",
        "ru" => "Ваш вклад",
        "fr" => "Votre contribution",
        "de" => "Ihr Beitrag",
        "es_ES" => "Tu contribución",
        "es_419" => "Tu contribución",
        "pt_BR" => "Sua contribuição",
        "pt_PT" => "A tua contribuição",
        "it" => "Il tuo contributo",
        "nl" => "Jouw bijdrage",
        "pl" => "Twój wkład",
        "uk" => "Ваш внесок",
        "cs" => "Váš příspěvek",
        "bg" => "Вашият принос",
        "ro" => "Contribuția ta",
        "hu" => "Saját hozzájárulás",
        "sv" => "Ditt bidrag",
        "nb" => "Ditt bidrag",
        "da" => "Dit bidrag",
        "fi" => "Oma panos",
        "ar" => "مساهمتك",
        "el" => "Η συμβολή σας",
        "tr" => "Katkınız",
        "id" => "Kontribusi Anda",
        "ms" => "Sumbangan anda",
        "th" => "ส่วนที่คุณมีส่วนร่วม",
        "vi" => "Đóng góp của bạn",
        "lzh" => "吾方所出",
        "meow" => "Meow meow",
        "meow_zh" => "喵喵",
        "meow_ja" => "にゃにゃ",
        _ => "我方投入"
    };

    internal static string TechTree => Loc.CurrentLangCode switch
    {
        "hu" => "Technológiai fa",
        "nl" => "Technologieboom",
        "it" => "Albero tecnologico",
        _ => Loc.Tr("encyclopedia.tech")
    };
}
