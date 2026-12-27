// Tree-specific corrections. Keep the active locale’s existing translation for all other entries.
internal static class StoretechText
{
    internal static string Title => Loc.CurrentLangCode switch {
        "hu" => "Technológiai fa",
        "nl" => "Technologieboom",
        "it" => "Albero tecnologico",
        "fr" => "Arbre technologique",
        "es_ES" or "es_419" => "Árbol tecnológico",
        _ => Loc.Tr("encyclopedia.tech")
    };

    internal static string NodeTitle(string id, string localized) => (id, Loc.CurrentLangCode) switch {
        ("browser", "fr") => "Navigateur web",
        ("browser", "pl") => "Przeglądarka internetowa",
        ("browser", "it") => "Browser web",
        ("browser", "hu") => "Webböngésző",
        ("browser", "ru") => "Веб-браузер",
        ("browser", "da") => "Webbrowser",
        ("browser", "fi") => "Verkkoselain",
        ("erp", "da") => "ERP til virksomheder",
        ("erp", "it") => "ERP aziendale",
        ("testing_v1", "tr") => "Birim testi",
        ("testing_v1", "ru") => "Модульное тестирование",
        ("testing_v1", "pt_BR") => "Testes unitários",
        ("computer.modem", "id") => "Modem sambung putar",
        _ => localized
    };
}
