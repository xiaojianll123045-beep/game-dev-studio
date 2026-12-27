internal static class StoreTeamText
{
    internal static string People(int count) => Loc.CurrentLangCode switch
    {
        "ru" => $"{count} чел.",
        "nb" or "da" when count == 1 => "1 person",
        "bg" when count == 1 => "1 човек",
        "el" when count == 1 => "1 άτομο",
        "ar" => $"الأعضاء: {count}",
        _ => Loc.TrF("ui.people_count", count)
    };

    internal static string Monthly(float amount) => Loc.CurrentLangCode == "ru"
        ? $"¥{amount:N0}/мес." : Loc.TrF("ui.monthly", amount);

    internal static string Developing(string title) => Loc.CurrentLangCode switch
    {
        "ru" => $"Разработка: {title}",
        "uk" => $"Розробка: {title}",
        _ => Loc.TrF("status.developing_game", title)
    };

    internal static string Idle => Loc.CurrentLangCode == "ru" ? "Без задач" : Loc.Tr("status.idle");

    internal static string Unassigned(int count) => Loc.CurrentLangCode == "ru"
        ? $"Без команды: {count}" : Loc.TrF("panel.team_summary_unassigned", count);

    internal static string Production(double refactor, double development) => Loc.CurrentLangCode switch
    {
        "ru" => $"Рефакторинг {refactor:F0}% / Разработка {development:F0}%",
        "fr" => $"Restructuration du code {refactor:F0} % / Développement {development:F0} %",
        "hu" => $"Kódátszervezés {refactor:F0}% / Fejlesztés {development:F0}%",
        "el" => $"Αναδιάρθρωση κώδικα {refactor:F0}% / Ανάπτυξη {development:F0}%",
        "it" => $"Ristrutturazione del codice {refactor:F0}% / Sviluppo {development:F0}%",
        _ => Loc.TrF("dev.prod_slider", refactor, development)
    };
}
