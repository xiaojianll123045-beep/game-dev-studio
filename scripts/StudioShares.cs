using System;
using System.Collections.Generic;
using System.Linq;

// The issuer's register is the source of truth, including after loading in a different language.
internal static class StudioShares
{
    internal const string Player = "comp.player_tag", Public = "comp.shareholder_public",
        Founder = "compname.founder", Institution = "stock.holder_institution", Creditors = "comp.creditor_estate";

    internal static string FromLegacy(string key) => key switch
    {
        "Our Holdings" or "Player" or "玩家" => Player,
        "Public Market" or "Public" or "公众" => Public,
        "Founder" or "创始人" => Founder,
        "Institutions" or "机构" => Institution,
        _ => key
    };

    internal static string Label(string key) => key == Creditors ? (Loc.CurrentLang == 0 ? "债权人" : Loc.Inline("Creditors"))
        : key is Player or Public or Founder or Institution ? Loc.Tr(key) : key;

    // Presentation only. Never write a player-supplied display name into an issuer register.
    internal static string PlayerLabel(FounderProfile founder)
    {
        string company = founder?.CompanyName?.Trim(), person = founder?.Name?.Trim();
        if (!string.IsNullOrEmpty(company) && company is not ("Indie Studio" or "独立游戏工作室")) return company;
        if (!string.IsNullOrEmpty(person) && person is not ("Founder" or "创始人")) return person;
        return !string.IsNullOrEmpty(company) ? company : !string.IsNullOrEmpty(person) ? person : Label(Player);
    }

    // The last observation for a month is its close, including an IPO followed by trading.
    internal static void RecordClose(List<(int month, float price)> history, int month, float price)
    {
        if (month < 0 || !float.IsFinite(price) || price <= 0) return;
        int i = history.FindLastIndex(entry => entry.month <= month);
        if (i >= 0 && history[i].month == month) history[i] = (month, price);
        else history.Insert(i + 1, (month, price));
        if (history.Count > 36) history.RemoveRange(0, history.Count - 36);
    }

    internal static float SaleProceeds(int quantity, float price)
    {
        double quotedCents = Math.Round((double)price * 100);
        // Recover exact cent quotes from their float representation. Simulation quotes
        // that carry finer precision still round down only after the full sale.
        double netCents = (float)(quotedCents / 100) == price
            ? quantity * quotedCents * 99 / 100
            : quantity * (double)price * 99;
        return (float)(Math.Floor(netCents) / 100);
    }

    internal static void Transfer(AIStudio issuer, string seller, string buyer, int quantity)
    {
        int left = issuer.Shareholders[seller] - quantity;
        if (left == 0) issuer.Shareholders.Remove(seller);
        else issuer.Shareholders[seller] = left;
        issuer.Shareholders[buyer] = issuer.Shareholders.GetValueOrDefault(buyer) + quantity;
    }
}

public partial class CompetitorAI
{
    public bool TryTradeStudioShares(AIStudio issuer, string seller, int quantity, float quotedPrice)
    {
        if (issuer?.CanTradeShares != true || !Studios.Contains(issuer) ||
            !float.IsFinite(quotedPrice) || quotedPrice <= 0 || quotedPrice != issuer.SharePrice ||
            quantity <= 0 || quantity > issuer.SharesOutstanding || string.IsNullOrEmpty(seller) || seller == StudioShares.Founder ||
            issuer.Shareholders.GetValueOrDefault(seller) < quantity) return false;

        bool selling = seller == StudioShares.Player;
        if (!selling && _gm?.IndustryShareControlBlockReason(issuer, quantity) != null) return false;
        string buyer = selling ? StudioShares.Public : StudioShares.Player;
        if ((long)issuer.Shareholders.GetValueOrDefault(buyer) + quantity > issuer.SharesOutstanding) return false;
        float amount = selling ? StudioShares.SaleProceeds(quantity, quotedPrice) : quantity * quotedPrice;
        if (!float.IsFinite(amount) || amount <= 0) return false;

        // At very large balances a single share may round to a free buy or an oversized credit.
        // Reject the order if cash precision would eat a material part of the 1% spread.
        float cashAfter = selling ? _res.Money + amount : _res.Money - amount;
        double cashMoved = Math.Abs((double)cashAfter - _res.Money);
        if (!float.IsFinite(cashAfter) || Math.Abs(cashMoved - amount) > amount * 0.001) return false;

        if (!selling && !_res.SpendMoney(amount, "buy_stock", issuer.Name, "cashbook.tx.share_purchase")) return false;
        StudioShares.Transfer(issuer, seller, buyer, quantity);
        if (selling) _res.EarnMoney(amount, "stock", issuer.Name, "cashbook.tx.share_sale");
        else if (Studios.FirstOrDefault(s => s.Name == seller) is { } counterparty)
        {
            counterparty.PostCash(amount, StudioCashKind.EquityTrade, issuer.Name);
            int left = issuer.Shareholders.GetValueOrDefault(seller);
            if (left == 0) counterparty.Portfolio.Remove(issuer.Name);
            else counterparty.Portfolio[issuer.Name] = left;
        }
        else _gm.CreditRegionalShareholder(seller,amount);
        _gm?.ReconcileIndustryShareControl(issuer);
        CompanyMarketChanged?.Invoke();
        return true;
    }
}
