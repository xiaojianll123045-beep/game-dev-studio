using System.Collections.Generic;
using System.Text.Json;

public partial class GameManager
{
    private partial void AddPublishedOfficeEconomy(Dictionary<string,JsonElement> sections)
    {
        var book = Industry.Economy;
        var close = book?.Published;
        if (close != null && close.Next.Closed > GameMonth) throw new JsonException("Future world economy publication");
        sections["regionalEconomy"] = JsonSerializer.SerializeToElement(new {
            Version = book?.Version, FirstObserved = book?.FirstObserved, World = close?.Next,
            Regions = close?.Regions, External = close?.ExternalIds, Facts = close?.Facts,
            CompanyAreas = book?.CompanyAreas, UnobservedThrough = book?.UnobservedThrough, News = book?.News
        },EconomyJson);
    }
}
