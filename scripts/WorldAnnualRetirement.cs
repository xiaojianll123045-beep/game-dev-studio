using System;
using System.Collections.Generic;
using System.Linq;

internal static partial class WorldAnnualEngine
{
    private sealed partial class Simulation
    {
        private void RetireClosedFirms()
        {
            sortedEvidence = null;
            if (!firms.Values.Any(firm => !firm.Active)) return;
            if (UsesFictionalLanguages(rulesVersion)) DropExitedLanguageAdopters();

            var debtors = loans.Values.Select(loan => loan.CompanyId).ToHashSet(StringComparer.Ordinal);
            var orderedProducts = contracts.Values.Where(order => order.ProductId != null)
                .Select(order => order.ProductId).ToHashSet(StringComparer.Ordinal);
            var retainedFirms = new HashSet<string>(StringComparer.Ordinal);
            foreach (var firm in firms.Values)
                if (firm.Active || pendingBySeller.ContainsKey(firm.Id) || debtors.Contains(firm.Id)) RetainFirm(firm.Id);
            foreach (var language in industrialLanguages.Values) RetainFirm(language.OriginCompanyId);
            foreach (var family in osFamilies.Values) RetainFirm(family.PublisherId);
            foreach (var agreement in oemHistory) RetainFirm(agreement.OemId);

            var retainedProducts = new HashSet<string>(StringComparer.Ordinal);
            foreach (var product in products.Values.ToArray())
            {
                if (!firms[product.CompanyId].Active) ScrapFreeStock(product);
                if (firms[product.CompanyId].Active || orderedProducts.Contains(product.Id) ||
                    product.Kind == WorldAnnualProductKind.Computer && product.Stocks.Any(stock => stock.ActiveUnits > 0 || stock.InstitutionalUnits > 0) ||
                    product.Kind == WorldAnnualProductKind.Game && product.Stocks.Any(stock => stock.SoldToDate > 0))
                    RetainProduct(product.Id);
            }

            // Preserve when the world first knew each technology, and retain the evidence that still authorizes its use.
            var evidence = technologies.OrderBy(row => row.AcquiredOn).ThenBy(row => row.EvidenceId, StringComparer.Ordinal).ToArray();
            var byHolder = evidence.ToLookup(row => (row.CompanyId, row.TechId));
            var retainedEvidence = new HashSet<string>(StringComparer.Ordinal);
            var requiredEvidence = new Queue<WorldAnnualTechnology>();
            foreach (var group in evidence.GroupBy(row => row.TechId, StringComparer.Ordinal))
                RetainEvidence(group.First());
            foreach (var language in industrialLanguages.Values)
                RetainEvidence(byHolder[(language.OriginCompanyId, WorldTechCatalog.LanguageTechnologyId(language.Id))].FirstOrDefault());
            foreach (var version in osVersions.Values)
                foreach (var port in version.Ports)
                {
                    string publisher = osFamilies[version.SystemId].PublisherId;
                    foreach (string tech in port.CapabilityTechIds)
                        RetainKnowledge(publisher, tech, port.CompletedOn);
                    foreach (string language in port.LanguageIds)
                        if (language != "ASM") RetainKnowledge(publisher, WorldTechCatalog.LanguageTechnologyId(language), port.CompletedOn);
                }
            foreach (var row in evidence)
                if (row.CompanyId == null || firms[row.CompanyId].Active) RetainEvidence(row);
            foreach (var id in retainedProducts)
            {
                var product = products[id];
                RetainKnowledge(product.CompanyId, product.TechId, product.ReleasedOn);
                if (product.Kind == WorldAnnualProductKind.Computer)
                {
                    RetainKnowledge(product.CompanyId, "hardware_design", product.ReleasedOn);
                    if (product.InstructionSetId?.EndsWith("/risc", StringComparison.Ordinal) == true)
                        RetainKnowledge(product.CompanyId, "risc", product.ReleasedOn);
                    if (product.PreinstalledOsEvidenceTechId == "console_os")
                    {
                        RetainKnowledge(product.CompanyId, "console_os", product.ReleasedOn);
                        RetainKnowledge(product.CompanyId, "os.Hal", product.ReleasedOn);
                    }
                }
                if (product.DevelopmentLanguageId is { } language && language != "ASM")
                {
                    RetainKnowledge(product.CompanyId, "compiler", product.ReleasedOn);
                    RetainKnowledge(product.CompanyId, "language." + language, product.ReleasedOn);
                }
                if (product.Kind == WorldAnnualProductKind.Game && product.DevelopmentEngineVersionId != null)
                {
                    RetainKnowledge(product.CompanyId, "sdk", product.ReleasedOn);
                    RetainKnowledge(product.CompanyId, "3d_v2", product.ReleasedOn);
                }
            }
            while (requiredEvidence.TryDequeue(out var row))
            {
                RetainFirm(row.CompanyId);
                if (row.SourceCompanyId != null)
                {
                    RetainFirm(row.SourceCompanyId);
                    RetainKnowledge(row.SourceCompanyId, row.TechId, row.AcquiredOn.AddDays(-1));
                }
                foreach (string prerequisite in row.Prerequisites)
                    RetainKnowledge(row.CompanyId, prerequisite, row.AcquiredOn);
            }

            foreach (var key in products.Keys.Where(id => !retainedProducts.Contains(id)).ToArray()) products.Remove(key);
            int removed = technologies.RemoveAll(row => !retainedEvidence.Contains(row.EvidenceId));
            sortedEvidence = removed == 0 ? evidence : evidence.Where(row => retainedEvidence.Contains(row.EvidenceId)).ToArray();
            foreach (string id in firms.Values.Where(firm => !firm.Active).Select(firm => firm.Id).ToArray())
            {
                var firm = firms[id];
                bool outstanding = pendingBySeller.ContainsKey(id) || debtors.Contains(id);
                LiquidateFirm(firm, outstanding);
                // Exited firms never produce or research again. Their retained records are addressed by stable IDs.
                productIdsByOwner.Remove(id);
                releaseSerials.Remove(id);
                researchSerials.Remove(id);
                if (retainedFirms.Contains(id)) continue;
                if (firm.FoundingParentId is { } parentId && retainedFirms.Contains(parentId))
                {
                    var parent = firms[parentId];
                    firms[parentId] = ChangeEarnings(parent with { SubsidiaryInvestment = parent.SubsidiaryInvestment - firm.PaidInCapital },
                        -firm.PaidInCapital);
                }
                firms.Remove(id);
            }
            foreach (var key in knowledgeDates.Keys.Where(key => !firms.TryGetValue(key.Company, out var holder) || !holder.Active).ToArray())
                knowledgeDates.Remove(key);
            licenseIndex.Clear();
            leadingPlatform = null;
            finalOffers.Clear();

            void RetainFirm(string id)
            {
                while (id != null && retainedFirms.Add(id)) id = firms[id].FoundingParentId;
            }

            void RetainProduct(string id)
            {
                while (id != null && retainedProducts.Add(id))
                {
                    var product = products[id];
                    RetainFirm(product.CompanyId);
                    id = product.CompatibleProductId;
                }
            }

            void RetainEvidence(WorldAnnualTechnology row)
            {
                if (row != null && retainedEvidence.Add(row.EvidenceId)) requiredEvidence.Enqueue(row);
            }

            void RetainKnowledge(string holder, string tech, DateOnly on)
            {
                var companyEvidence = byHolder[(holder, tech)].FirstOrDefault();
                if (companyEvidence != null && companyEvidence.AcquiredOn <= on)
                {
                    RetainEvidence(companyEvidence);
                    return;
                }
                RetainEvidence(byHolder[(null, tech)].FirstOrDefault(row => row.AcquiredOn <= on));
            }
        }

        private void ScrapFreeStock(WorldAnnualProduct product)
        {
            long scrapped = 0;
            foreach (var stock in product.Stocks)
            {
                long free = stock.OnHand - stock.Locked;
                if (free == 0) continue;
                SetStock(product.Id, stock.RegionId, stock with { OnHand = stock.Locked });
                scrapped += free;
            }
            if (scrapped == 0) return;
            products[product.Id] = products[product.Id] with { Scrapped = product.Scrapped + scrapped };
            var firm = firms[product.CompanyId];
            decimal cost = scrapped * product.UnitCost;
            firms[firm.Id] = ChangeEarnings(firm with { InventoryCost = firm.InventoryCost - cost }, -cost);
        }

        private void LiquidateFirm(WorldAnnualFirm firm, bool outstanding)
        {
            decimal cash = outstanding ? 0 : firm.Cash;
            if (cash != 0) PostExternal(External("liquidation", firm.RegionId), cash);
            if (cash == 0 && firm.FixedAssets == 0) return;
            firms[firm.Id] = ChangeEarnings(firm with { Cash = firm.Cash - cash, FixedAssets = 0 }, -cash - firm.FixedAssets);
        }
    }
}
