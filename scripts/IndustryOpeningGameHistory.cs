using System.Collections.Generic;

// Evidence rows, not an exhaustive worldwide census. For year-only evidence December
// is the conservative latest possible month (not a claimed exact release date).
// One SKU per original platform catalogue; no Sears relabels, no individual modes,
// and no arcade original counted as a cartridge release. No imputed sales or wallet.
internal static class IndustryOpeningGameHistory
{
    internal sealed record Work(string Id, string Publisher, int FoundingYear, int Year, int Month,
        string Title, string PlatformId, string Device, string Medium, GameGenre Genre, string Source, bool YearOnly = false)
    {
        internal int CareerMonth(int openingYear) => (Year - openingYear) * 12 + Month - 1;
    }

    private const string Atari1979 = "https://www.atarimania.com/machines/atari-2600/catalogs/11";
    private const string Mattel1979 = "https://www.gamedeveloper.com/game-platforms/a-history-of-gaming-platforms-mattel-intellivision";
    private const string Bally1978 = "https://archive.org/details/SoftwareAndHardwareForTheBallyArcadeATechnicalDescriptionDaveNuttingAssociates";
    private const string MicrochessSource = "https://www.si.edu/object/software-documentation-microchess-20:nmah_1196841";

    private static Work Atari(string id, string title, GameGenre genre) =>
        new(id, "Atari", 1972, 1979, 12, title, "VCS", "Atari Video Computer System", "ROM cartridge", genre, Atari1979, true);
    private static Work Mattel(string id, string title, GameGenre genre) =>
        new(id, "Mattel Electronics", 1977, 1979, 12, title, "INTV", "Intellivision (Fresno test market)", "ROM cartridge", genre, Mattel1979);

    private static readonly Work[] Catalog = [
        Atari("combat", "Combat", GameGenre.ACT),
        Atari("air-sea-battle", "Air-Sea Battle", GameGenre.ACT),
        Atari("basic-math", "Basic Math", GameGenre.PZL),
        Atari("blackjack", "Blackjack", GameGenre.ETC),
        Atari("breakout", "Breakout", GameGenre.ACT),
        Atari("canyon-bomber", "Canyon Bomber", GameGenre.ACT),
        Atari("codebreaker", "Codebreaker", GameGenre.PZL),
        Atari("concentration", "Hunt & Score", GameGenre.PZL),
        Atari("football", "Football", GameGenre.SPO),
        Atari("flag-capture", "Flag Capture", GameGenre.SLG),
        Atari("home-run", "Home Run", GameGenre.SPO),
        Atari("hangman", "Hangman", GameGenre.PZL),
        Atari("human-cannonball", "Human Cannonball", GameGenre.ACT),
        Atari("indianapolis-500", "Indy 500", GameGenre.RAC),
        Atari("outlaw", "Outlaw", GameGenre.ACT),
        Atari("slot-racers", "Slot Racers", GameGenre.RAC),
        Atari("space-war", "Space War", GameGenre.ACT),
        Atari("street-racer", "Street Racer", GameGenre.RAC),
        Atari("surround", "Surround", GameGenre.ACT),
        Atari("video-olympics", "Video Olympics", GameGenre.SPO),
        Mattel("intv-armor-battle", "Armor Battle", GameGenre.ACT),
        Mattel("intv-backgammon", "Backgammon", GameGenre.SLG),
        Mattel("intv-las-vegas", "Las Vegas Poker & Blackjack", GameGenre.ETC),
        Mattel("intv-math-fun", "Math Fun", GameGenre.PZL),
        new("bally-gunfight", "Bally", 1932, 1978, 12, "Gunfight", "BALLY", "Bally Professional Arcade", "Built-in ROM", GameGenre.ACT, Bally1978, true),
        new("bally-checkmate", "Bally", 1932, 1978, 12, "Checkmate", "BALLY", "Bally Professional Arcade", "Built-in ROM", GameGenre.ACT, Bally1978, true),
        new("apple-brick-out", "Apple Computer", 1976, 1978, 12, "Little Brick Out", "ADOS", "Apple II", "Cassette (bundled sample)", GameGenre.ACT, "https://www.computinghistory.org.uk/det/1392/Color%20Demosoft%20/%20Little%20Brickout", true),
        new("microchess-apple", "Personal Software", 1976, 1978, 12, "Microchess", "ADOS", "Apple II", "Cassette", GameGenre.SLG, MicrochessSource, true),
    ];

    internal static IEnumerable<Work> BeforeOpening(int year)
    {
        foreach (var row in Catalog) {
            if (row.FoundingYear > row.Year || row.CareerMonth(year) >= 0) continue;
            var platform = TechHistoryCatalog.Current.FindSystem(row.PlatformId);
            if (platform != null && (row.Year > platform.FirstYear || row.Year == platform.FirstYear && row.Month >= platform.FirstMonth))
                yield return row;
        }
    }
}
