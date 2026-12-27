using System;
using System.Globalization;
using System.Linq;
using Dict = Godot.Collections.Dictionary;
using Rows = Godot.Collections.Array<Godot.Collections.Dictionary>;

public partial class GameManager
{
    partial void ReadModInsuranceSnapshot(string subjectId, ref ModWorldRead result)
    {
        var rules = InsuranceRules.Current;
        var data = new Dict { ["insurer_id"] = rules.InsurerId, ["rules_revision"] = rules.Revision };
        if (subjectId.Length == 0)
        {
            data["product_ids"] = rules.Products.Select(row => "product/" + row.Id).Order(StringComparer.Ordinal).ToArray();
            data["policy_ids"] = _insurance.Policies.Keys.Select(id => "policy/" + id).Order(StringComparer.Ordinal).ToArray();
        }
        else if (subjectId.StartsWith("product/", StringComparison.Ordinal) &&
                 rules.Products.FirstOrDefault(row => row.Id == subjectId["product/".Length..]) is { } product)
        {
            data["product_id"] = product.Id;
            data["name_zh"] = product.Zh;
            data["name_en"] = product.En;
            data["perils"] = product.Perils;
            data["loss_kinds"] = product.LossKinds;
            data["limits"] = product.Limits.Select(ModInsuranceAmount).ToArray();
            data["deductibles"] = product.Deductibles.Select(ModInsuranceAmount).ToArray();
            data["annual_rate"] = ModInsuranceAmount(product.AnnualRate);
        }
        else if (subjectId.StartsWith("policy/", StringComparison.Ordinal) &&
                 _insurance.Policies.TryGetValue(subjectId["policy/".Length..], out var policy))
        {
            data["policy_id"] = policy.Id;
            data["site_id"] = policy.Signed.Site.Id;
            data["product_id"] = policy.Signed.Product.Id;
            data["insurer_id"] = policy.Insurer;
            data["rules_revision"] = policy.Terms.Revision;
            data["effective"] = policy.Effective(GameMonth, BusinessDay);
            data["start_month"] = policy.Signed.Month;
            data["end_month_exclusive"] = policy.EndMonth;
            data["premium"] = ModInsuranceAmount(policy.Signed.Premium);
            data["limit"] = ModInsuranceAmount(policy.Signed.Limit);
            data["deductible"] = ModInsuranceAmount(policy.Signed.Deductible);
            var claims = new Rows();
            foreach (var claim in _insurance.Claims.Where(claim => claim.PolicyId == policy.Id)
                         .OrderBy(claim => claim.IncidentId, StringComparer.Ordinal))
                claims.Add(new()
                {
                    ["incident_id"] = claim.IncidentId, ["status"] = claim.Status,
                    ["award"] = ModInsuranceAmount(claim.Award), ["paid"] = ModInsuranceAmount(claim.Paid)
                });
            data["claims"] = claims;
        }
        else
        {
            result = ModWorldRead.NotFound;
            return;
        }
        result = ModWorldRead.Ok("company_insurance", GameMonth, data);
    }

    private static string ModInsuranceAmount(decimal amount) => amount.ToString(CultureInfo.InvariantCulture);
}
