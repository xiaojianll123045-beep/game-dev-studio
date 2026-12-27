using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

public sealed record ResearchPayment(string ReceiptId, int Month, string Purpose, string Resource,
    double Charge, double Before, double After, int? CashVoucherIndex = null)
{
    [JsonInclude, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    internal decimal? BeforeRemainder { get; init; }
    [JsonInclude, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    internal decimal? AfterRemainder { get; init; }
    internal decimal CashCharge => (decimal)Charge;
}

public sealed partial class IndependentResearchProject
{
    public string ProjectId { get; init; }
    public int LegalCompanyId { get; init; }
    public string CompanyId { get; init; }
    public string TechId { get; init; }
    public string Method { get; init; }
    public int SignedMonth { get; init; }
    public int LastWorkedMonth { get; set; } = -1;
    public string Status { get; set; } = "active";
    public int? CompletedMonth { get; set; }
    public string EvidenceId { get; set; }
    public List<ResearchPayment> Payments { get; init; } = new();
    public List<StudioResearchStep> Attempts { get; init; } = new();

    internal string NextReceipt() => FormattableString.Invariant($"{ProjectId}/payment/{Payments.Count + 1}");
    internal void Complete(int month, string evidenceId)
    {
        if (Status != "active" || (Method == PortfolioMethod ? PortfolioMonths is not { Count: > 0 } : Payments.Count == 0) || string.IsNullOrEmpty(evidenceId))
            throw new InvalidOperationException("Invalid research completion");
        Status = "completed";
        CompletedMonth = month;
        EvidenceId = evidenceId;
    }
}

public sealed record StudioResearchStep(int Month, int Assistant, string PaymentId, bool Succeeded);
public sealed class StudioResearchAccount
{
    public int[] Tokens { get; init; } = new int[3];
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public int[] AssistantLevels { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int Discount { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public int? SelectedAssistant { get; set; }
    public int Stones { get; set; }
    public int Packs { get; set; }
    public string ActiveProjectId { get; set; }
}

public sealed class IndependentResearchBook
{
    public Dictionary<string, IndependentResearchProject> Projects { get; init; } = new(StringComparer.Ordinal);
    public Dictionary<int, StudioResearchAccount> Studios { get; init; } = new();
    public int PlayerAttempts { get; set; }
    internal void Validate(IndustryCompanyRegister register, IndustryCompetitorPopulation population, int month)
    {
        if (Projects == null || Studios == null || PlayerAttempts < 0) throw new JsonException("Invalid research book");
        var cashPayments = new Dictionary<string, (int CompanyId, ResearchPayment Payment)>(StringComparer.Ordinal);
        foreach (var (key, p) in Projects) {
            if (p == null || string.IsNullOrWhiteSpace(key) || key != p.ProjectId || string.IsNullOrWhiteSpace(p.TechId) ||
                p.SignedMonth < 0 || p.LegalCompanyId < 0 || p.LegalCompanyId > register.Companies.Count ||
                p.CompanyId != (p.LegalCompanyId == 0 ? "player" : "studio/" + register.Companies[p.LegalCompanyId - 1]) ||
                p.Method is not ("studio_assistant" or "custom_mask" or IndependentResearchProject.PortfolioMethod) || p.Status is not ("active" or "completed" or "failed" or "stopped" or "unfunded" or "reused") ||
                p.Payments == null || p.Attempts == null || (p.Status == "completed") != p.CompletedMonth.HasValue ||
                (p.Status == "completed") != !string.IsNullOrWhiteSpace(p.EvidenceId)) throw new JsonException("Invalid independent research project");
            if (p.Method == IndependentResearchProject.PortfolioMethod) {
                p.ValidatePortfolioProject();
                continue;
            }
            if (p.PortfolioMonths != null || p.PortfolioRoute != null) throw new JsonException("Unexpected portfolio funding");
            int last = p.SignedMonth;
            foreach (var (payment, i) in p.Payments.Select((v, i) => (v, i))) {
                if (payment == null || payment.ReceiptId != FormattableString.Invariant($"{key}/payment/{i + 1}") ||
                    payment.Month < last || payment.Month > month || !double.IsFinite(payment.Charge) || payment.Charge <= 0 ||
                    !double.IsFinite(payment.Before) || !double.IsFinite(payment.After) || payment.After < 0 || payment.After > payment.Before)
                    throw new JsonException("Invalid project payment");
                if (payment.Resource == "cash") {
                    if (p.LegalCompanyId == 0 || !ValidCashPayment(payment)) throw new JsonException("Invalid project payment");
                    cashPayments.Add(payment.ReceiptId, (p.LegalCompanyId, payment));
                } else if (payment.Resource is not ("tokens/0" or "tokens/1" or "tokens/2") ||
                    payment.CashVoucherIndex.HasValue || payment.BeforeRemainder.HasValue || payment.AfterRemainder.HasValue ||
                    payment.Before - payment.After != payment.Charge) throw new JsonException("Invalid project payment");
                last = payment.Month;
            }
            if (p.Attempts.Any(a => a == null || a.Assistant is < 0 or > 2 || !p.Payments.Any(v => v.ReceiptId == a.PaymentId &&
                v.Purpose == "attempt" && v.Month == a.Month && v.Resource == FormattableString.Invariant($"tokens/{a.Assistant}"))))
                throw new JsonException("Invalid research attempt");
            if (p.CompletedMonth is int done && (done < last || p.Payments.Count == 0 || (p.Method == "studio_assistant" ?
                !p.Attempts.Any(a => a.Succeeded && a.Month == done) : !p.Payments.Exists(v => v.Purpose == "nre"))))
                throw new JsonException("Missing research completion payment");
        }
        ValidateCashJournals(population, cashPayments);
        foreach (var (id, account) in Studios) {
            if (id <= 0 || id > register.Companies.Count || account?.Tokens?.Length != 3 ||
                account.AssistantLevels is {} levels && (levels.Length != 3 || levels.Any(level => level is < 1 or > RivalStudioResearchRules.MaxAiLevel)) ||
                account.SelectedAssistant is < 0 or > 2 || account.Discount is < 0 or > 100 ||
                account.Tokens.Any(n => n is < 0 or > RivalStudioResearchRules.InventoryLimit) || account.Stones is < 0 or > RivalStudioResearchRules.InventoryLimit ||
                account.Packs is < 0 or > RivalStudioResearchRules.InventoryLimit || account.ActiveProjectId is {} active &&
                    (!Projects.TryGetValue(active, out var p) || p.Method != "studio_assistant" || p.Status != "active" || p.LegalCompanyId != id))
                throw new JsonException("Invalid research account");
        }
    }

    private static bool ValidCashPayment(ResearchPayment payment)
    {
        if (payment.CashVoucherIndex is < 0 || (float)payment.Before != payment.Before || (float)payment.After != payment.After ||
            (float)payment.Charge != payment.Charge || payment.BeforeRemainder.HasValue != payment.AfterRemainder.HasValue) return false;
        if (payment.BeforeRemainder is not decimal tail)
            return payment.Charge <= payment.Before && payment.After < payment.Before;
        if (payment.Charge >= (double)decimal.MaxValue) return false;
        decimal charge = payment.CashCharge;
        var before = new StudioWallet((float)payment.Before, tail);
        var after = new StudioWallet((float)payment.After, payment.AfterRemainder.Value);
        return charge > 0 && before.Post(0, StudioCashRounding.Nearest, 0).Balance == before.Balance &&
            before.Available >= charge && before.Post(-(double)charge, StudioCashRounding.Nearest, -charge) == after &&
            after.ChangeFrom(before) == -charge;
    }

    private static void ValidateCashJournals(IndustryCompetitorPopulation population,
        Dictionary<string, (int CompanyId, ResearchPayment Payment)> cashPayments)
    {
        var journalMonths = new Dictionary<int, int>();
        foreach (var company in population.Active) {
            if (company.CashBook is not {} journal) continue;
            if (journal.Vouchers == null) throw new JsonException("Missing cash vouchers");
            journalMonths.Add(company.Id, journal.Month);
            var before = new StudioWallet(journal.Opening, journal.OpeningRemainder);
            int replayed = 0;
            for (int index = 0; index < journal.Vouchers.Count; index++) {
                var voucher = journal.Vouchers[index];
                if (voucher?.Source?.StartsWith("research/", StringComparison.Ordinal) != true) continue;
                if (!cashPayments.Remove(voucher.Source, out var entry) || entry.CompanyId != company.Id ||
                    entry.Payment.CashVoucherIndex != index || entry.Payment.Month != voucher.Month ||
                    voucher.Kind != StudioCashKind.Investment || voucher.Round != StudioCashRounding.Nearest)
                    throw new JsonException("Invalid project cash voucher");
                var payment = entry.Payment;
                decimal? exact = payment.BeforeRemainder.HasValue ? -payment.CashCharge : null;
                if (voucher.ExactAmount != exact || voucher.Amount != (exact.HasValue ? (double)exact.Value : -payment.Charge))
                    throw new JsonException("Invalid project cash voucher");
                while (replayed < index) {
                    var prior = journal.Vouchers[replayed++];
                    before = before.Post(prior.Amount, prior.Round, prior.ExactAmount);
                }
                var after = before.Post(voucher.Amount, voucher.Round, voucher.ExactAmount);
                if (payment.Before != before.Balance || payment.After != after.Balance || after.ChangeFrom(before) >= 0 ||
                    payment.BeforeRemainder.HasValue && (payment.BeforeRemainder != before.Remainder || payment.AfterRemainder != after.Remainder))
                    throw new JsonException("Invalid project cash voucher balance");
                before = after;
                replayed++;
            }
        }
        var closedMonths = population.Archive.ToDictionary(company => company.Id, company => company.Closed);
        foreach (var (company, payment) in cashPayments.Values) {
            // An earlier tier's journal can be replaced on re-admission or removed on closure.
            if (payment.CashVoucherIndex.HasValue &&
                !(journalMonths.TryGetValue(company, out int opening) && payment.Month < opening) &&
                !(closedMonths.TryGetValue(company, out int closed) && payment.Month <= closed))
                throw new JsonException("Missing project cash voucher");
            // Old unvouched receipts have only float balances. Preserve their original validation rule.
            if (!payment.BeforeRemainder.HasValue && (float)(payment.Before - payment.Charge) != payment.After)
                throw new JsonException("Invalid project payment");
        }
    }

    internal IndependentResearchProject Open(string id, int legal, string company, string tech, string method, int signed)
    {
        var project = new IndependentResearchProject { ProjectId = id, LegalCompanyId = legal, CompanyId = company,
            TechId = tech, Method = method, SignedMonth = signed };
        Projects.Add(id, project);
        return project;
    }
}

public partial class IndustryCampaignData
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IndependentResearchBook IndependentResearch { get; set; }
}

public partial class GameManager
{
    private IndependentResearchBook ResearchBook => Industry.IndependentResearch ??= new();

    private static bool PostResearchCash(AIStudio studio, IndependentResearchProject project, int month, double amount, string purpose)
    {
        float charge = (float)amount; // Keep the quoted cash precision used by the original settlement.
        if (!float.IsFinite(charge) || charge <= 0 || (double)charge >= (double)decimal.MaxValue) return false;
        var before = studio.Wallet;
        decimal exact = (decimal)(double)charge;
        if (exact <= 0 || !float.IsFinite(before.Balance) || before.Available < exact) return false;
        string receipt = project.NextReceipt();
        int? index = studio.Audited ? studio.CashCompany.CashBook.Vouchers.Count : null;
        studio.PostCash(-(double)exact, StudioCashKind.Investment, receipt, exact: -exact);
        project.Payments.Add(new(receipt, month, purpose, "cash", charge, before.Balance, studio.Money, index) {
            BeforeRemainder = before.Remainder, AfterRemainder = studio.CashRemainder
        });
        return true;
    }

    private static void RecordAssistantDebit(IndependentResearchProject project, int month, int assistant,
        int before, int after, bool success)
    {
        string receipt = project.NextReceipt();
        project.Payments.Add(new(receipt, month, "attempt", FormattableString.Invariant($"tokens/{assistant}"), before - after, before, after));
        project.Attempts.Add(new(month, assistant, receipt, success));
        project.LastWorkedMonth = month;
    }

    private bool StudioTechPrerequisitesAvailable(string tech) => AppliedResearchCatalog.Find(tech) == null && TechTreeData.AllTech.ContainsKey(tech) &&
        WorldTechCatalog.BuiltIn.Find(tech) != null && _techMgr.ResearchPrerequisitesAvailable(tech);

    private bool StudioTechEligible(string company, string tech) => StudioTechPrerequisitesAvailable(tech) &&
        !WorldTechnology.CanUse(company, tech);

    internal sealed record StudioResearchChoices(string[] Aggressive, string[] NicheHunter);

    private StudioResearchChoices ReadStudioResearchChoices()
    {
        // Level and ID break ties for both strategies. Each partition keeps this same order.
        var eligible = TechTreeData.AllTech.Values.Where(t =>
                t.Branch is (TechBranch.ProgramBase or TechBranch.Render2D or TechBranch.Audio or TechBranch.Render3D or TechBranch.Network) &&
                StudioTechPrerequisitesAvailable(t.Id))
            .OrderBy(t => t.Level).ThenBy(t => t.Id, StringComparer.Ordinal).ToArray();
        return new(eligible.OrderByDescending(t => t.Branch == TechBranch.ProgramBase).Select(t => t.Id).ToArray(),
            eligible.OrderByDescending(t => t.Branch is TechBranch.Audio or TechBranch.Render2D).Select(t => t.Id).ToArray());
    }

    internal string ChooseStudioResearch(AIStudio studio, int legal, AIStrategy strategy, int month, ref StudioResearchChoices choices)
    {
        var book = Industry.IndependentResearch;
        if (book?.Studios.GetValueOrDefault(legal)?.ActiveProjectId is {} active) return book.Projects[active].TechId;
        if (legal % 3 != month % 3 || strategy is not (AIStrategy.Aggressive or AIStrategy.NicheHunter) ||
            !PopulationPublishesGames(studio.Name) || CompetitorGameStaff(studio) <= 0 ||
            CompetitorConfig.Value.Wallet(studio.Money, studio.EmployeeCount) <= 0) return null;
        string company = RivalTechCompany(studio.Name);
        choices ??= ReadStudioResearchChoices();
        foreach (var tech in strategy == AIStrategy.NicheHunter ? choices.NicheHunter : choices.Aggressive)
            if (!WorldTechnology.CanUse(company, tech)) return tech;
        return null;
    }

    internal void SettleStudioResearch(AIStudio studio, IndustryStudioAction order, int month)
    {
        int legal = order.CompanyId;
        string tech = order.ResearchTechId, company = RivalTechCompany(studio.Name);
        var book = ResearchBook;
        var account = book.Studios.GetValueOrDefault(legal);
        var project = account?.ActiveProjectId is {} active ? book.Projects[active] : null;
        if (project != null && (project.TechId != tech || project.LastWorkedMonth >= month)) return;
        if (!StudioTechEligible(company, tech) || !PopulationPublishesGames(studio.Name) || CompetitorGameStaff(studio) <= 0) {
            if (project != null) { project.Status = "stopped"; account.ActiveProjectId = null; }
            return;
        }
        if (account == null) book.Studios.Add(legal, account = new());
        if (project == null) {
            string id = FormattableString.Invariant($"research/{legal}/assistant/{order.EffectiveMonth - 1}");
            if (book.Projects.ContainsKey(id)) return;
            project = book.Open(id, legal, company, tech, "studio_assistant", order.EffectiveMonth - 1);
            account.ActiveProjectId = id;
            RecordStudioAssistantResearchSignal(studio.Name, tech, id);
        }
        project.LastWorkedMonth = month;
        var info = TechTreeData.AllTech[tech];
        int assistant = account.SelectedAssistant ?? RivalStudioResearchRules.AiSpecialist(info.PrimarySkill);
        if (account.Packs > 0 && (account.AssistantLevels?[assistant] ?? 1) < RivalStudioResearchRules.MaxAiLevel)
        {
            account.AssistantLevels ??= [1, 1, 1];
            account.AssistantLevels[assistant]++;
            account.Packs--;
        }
        var rng = IndustryReplay.For(FormattableString.Invariant($"studio-assistant/{legal}"));
        float credit = RivalStudioResearchRules.ResearchProgressFraction(info, (float)(info.RequiredManMonths * PoachingResearchProgress(company, tech)));
        int cost = RivalStudioResearchRules.ResearchTokenQuote(info, 0, assistant, credit, account.Discount);
        if (account.Tokens[assistant] < cost) {
            int price = RivalStudioResearchRules.AiDrawPrice;
            if (price > CompetitorConfig.Value.Wallet(studio.Money, studio.EmployeeCount)) return;
            int reward = RivalStudioResearchRules.DrawAssistantReward(rng);
            if (reward < 3 && account.Tokens[reward] > RivalStudioResearchRules.InventoryLimit - RivalStudioResearchRules.AiTokenReward ||
                reward == 3 && account.Stones == RivalStudioResearchRules.InventoryLimit || reward == 4 && account.Packs == RivalStudioResearchRules.InventoryLimit) return;
            if (price > 0 && !PostResearchCash(studio, project, month, price, "capsule")) return;
            if (reward < 3) account.Tokens[reward] += RivalStudioResearchRules.AiTokenReward;
            else if (reward == 3) account.Stones++;
            else account.Packs++;
        }
        int before = account.Tokens[assistant];
        if (before < cost) return;
        bool success = RivalStudioResearchRules.ResearchRoll(rng, () => RivalStudioResearchRules.ResearchRollChance(info, 0, assistant, account.AssistantLevels?[assistant] ?? 1));
        if (success) {
            var args = new Dictionary<string, object> { ["studio"] = studio.Name, ["tech"] = tech };
            ModAPI.FireHooks(ModAPI.GameHook.BeforeResearchComplete, args);
            if (ModAPI.IsCancelled(ModAPI.GameHook.BeforeResearchComplete, args)) return;
        }
        if (!CanApplyIndustryStudioAction(studio, legal) || !StudioTechEligible(company, tech)) return;
        account.Tokens[assistant] -= cost;
        account.Discount = 0;
        RecordAssistantDebit(project, month, assistant, before, account.Tokens[assistant], success);
        if (!success) return;
        string receipt = project.ProjectId + "/discovery";
        WorldTechnology.Record(new(tech, company, WorldTechEvidenceKind.Actual, "ai_research", month, receipt));
        project.Complete(month, receipt);
        account.ActiveProjectId = null;
    }
}
