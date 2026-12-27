using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

internal readonly record struct EconomyPolicy(double Hardware, double Software, double Investment,
    double Startup, double Trade, double IP);
internal readonly record struct EconomyRoute(bool Blocked, double Access, double TariffMultiplier, double ComplianceMultiplier);

internal static class EconomyTrade
{
    private const int First = 1960, Last = 2030;
    private const string Policies = "economy/source/03_市场开放度与制度环境_1960-2030.csv";
    private const string Rules = "economy/source/04_双边贸易政策与出口管制_1960-2030.csv";
    private const string Groups = "economy/source/05_贸易集团成员时间表_1960-2030.csv";
    private static readonly Lazy<Tables> Data = new(Load);

    private sealed record Rule(string From, string To, bool Both, string Scope, bool Blocked,
        double Tariff, double Compliance, double Adjustment, int Priority);

    private sealed class Tables
    {
        internal readonly Dictionary<(string, int), EconomyPolicy> Policies = new();
        internal readonly HashSet<(string, string, int)> Members = new();
        internal readonly Dictionary<int, List<Rule>> Rules = new();

        internal bool Matches(string party, string code, int year) =>
            party == "ALL" || party == code || Members.Contains((party, code, year));
    }

    internal static EconomyPolicy Policy(string code, int year) =>
        Data.Value.Policies.TryGetValue((code, Math.Clamp(year, First, Last)), out var policy)
            ? policy : throw new ArgumentException($"未知经济体：{code}", nameof(code));

    internal static EconomyRoute Route(string origin, string destination, int year, string product)
    {
        year = Math.Clamp(year, First, Last);
        var data = Data.Value;
        if (!data.Policies.ContainsKey((origin, year))) throw new ArgumentException($"未知经济体：{origin}", nameof(origin));
        var policy = Policy(destination, year);
        string scope = product switch
        {
            "hardware" => "硬件成品",
            "chip" => "芯片与高端硬件",
            "software" or "game" or "os" => "软件与数字服务",
            _ => throw new ArgumentException($"未知产品：{product}", nameof(product))
        };
        if (origin == destination) return new(false, 1, 1, 1);
        double score = product is "hardware" or "chip" ? policy.Hardware : policy.Software;
        // OS 授权同时受数字服务与技术授权限制。只应用最高优先级的一条，不叠加。
        foreach (var rule in data.Rules[year])
        {
            if (rule.Scope != "全品类" && rule.Scope != scope &&
                !(product == "os" && rule.Scope == "技术授权与投资")) continue;
            bool Matches(string from, string to) => data.Matches(rule.From, from, year) && data.Matches(rule.To, to, year);
            if (!Matches(origin, destination) && !(rule.Both && Matches(destination, origin))) continue;
            double access = rule.Blocked ? 0 : Math.Clamp((score + rule.Adjustment) / 100, 0, 1);
            return new(rule.Blocked, access, rule.Tariff, rule.Compliance);
        }
        return new(false, score / 100, 1, 1);
    }

    private static Tables Load()
    {
        var data = new Tables();
        var economies = EconomyData.All;
        var codes = economies.Select(e => e.Code).ToHashSet(StringComparer.Ordinal);
        var samples = economies.Where(e => !e.Estimated).Select(e => e.Code).ToHashSet(StringComparer.Ordinal);
        foreach (var row in Rows(Policies))
        {
            string code = row.Text("经济体代码");
            if (!codes.Contains(code)) throw row.Error("经济体代码", "未知经济体");
            var policy = new EconomyPolicy(row.Number("硬件进口开放度"), row.Number("软件进口开放度"),
                row.Number("外商投资开放度"), row.Number("本土民营创业自由度"),
                row.Number("国际贸易便利度"), row.Number("知识产权保护度"));
            foreach (int year in row.Years())
                if (!data.Policies.TryAdd((code, year), policy)) throw row.Error("经济体代码", $"{year} 年区间重叠");
        }
        for (int year = First; year <= Last; year++)
        {
            data.Rules.Add(year, new());
            foreach (var economy in economies)
            {
                if (data.Policies.ContainsKey((economy.Code, year))) continue;
                // 只借用同年单边政策。国内交易、集团成员和双边规则始终匹配实际 ISO3。
                if (!economy.Estimated || !samples.Contains(economy.Proxy) ||
                    !data.Policies.TryGetValue((economy.Proxy, year), out var estimate))
                    throw new InvalidDataException($"{Policies} 表尾：经济体代码 {economy.Code} 缺少 {year} 年政策");
                data.Policies.Add((economy.Code, year), estimate);
            }
        }

        var parties = new HashSet<string>(codes) { "ALL" };
        foreach (var row in Rows(Groups))
        {
            string group = row.Text("集团代码"), code = row.Text("经济体代码");
            if (!group.StartsWith("BLOC:", StringComparison.Ordinal) || group.Length == 5)
                throw row.Error("集团代码", "集团代码无效");
            if (!codes.Contains(code)) throw row.Error("经济体代码", "未知经济体");
            parties.Add(group);
            foreach (int year in row.Years("加入年份", "退出年份"))
                if (!data.Members.Add((group, code, year))) throw row.Error("集团代码", $"{code} 在 {year} 年重复入组");
        }

        var ids = new HashSet<string>();
        foreach (var row in Rows(Rules))
        {
            if (!ids.Add(row.Text("规则ID"))) throw row.Error("规则ID", "重复规则");
            string Party(string name) => parties.Contains(row.Text(name)) ? row.Text(name) : throw row.Error(name, "未知经济体或集团");
            string scope = row.Text("适用产品范围");
            if (scope is not ("全品类" or "硬件成品" or "芯片与高端硬件" or "软件与数字服务" or "技术授权与投资"))
                throw row.Error("适用产品范围", "未知范围");
            var rule = new Rule(Party("来源方"), Party("目标方"), row.Flag("是否双向对称"), scope,
                row.Flag("是否硬性禁运"), row.Number("关税倍率", 0, double.MaxValue),
                row.Number("通关与合规成本倍率", 0, double.MaxValue), row.Number("有效开放度修正值", -100),
                row.Integer("优先级", 0, int.MaxValue));
            foreach (int year in row.Years()) data.Rules[year].Add(rule);
        }
        // 同优先级先执行禁运，其余按原表顺序。
        for (int year = First; year <= Last; year++)
            data.Rules[year] = data.Rules[year].OrderByDescending(r => r.Priority).ThenByDescending(r => r.Blocked).ToList();
        return data;
    }

    private sealed record Row(string Path, int Line, Dictionary<string, int> Columns, string[] Fields)
    {
        internal InvalidDataException Error(string name, string reason) => new($"{Path} 第 {Line} 行，字段 {name}：{reason}");

        internal string Text(string name)
        {
            if (!Columns.TryGetValue(name, out int index)) throw Error(name, "缺少列");
            string value = Fields[index].Trim();
            return value.Length > 0 ? value : throw Error(name, "值为空");
        }

        internal bool Flag(string name) => Text(name) switch
        {
            "是" => true, "否" => false, _ => throw Error(name, "应为是或否")
        };

        internal double Number(string name, double min = 0, double max = 100) =>
            double.TryParse(Text(name), NumberStyles.Float, CultureInfo.InvariantCulture, out double value) &&
            double.IsFinite(value) && value >= min && value <= max ? value : throw Error(name, $"数值应在 {min} 至 {max} 之间");

        internal int Integer(string name, int min, int max) =>
            int.TryParse(Text(name), NumberStyles.None, CultureInfo.InvariantCulture, out int value) &&
            value >= min && value <= max ? value : throw Error(name, $"整数应在 {min} 至 {max} 之间");

        internal IEnumerable<int> Years(string start = "起始年份", string end = "结束年份")
        {
            int first = Integer(start, First, Last), last = Integer(end, first, Last);
            return Enumerable.Range(first, last - first + 1);
        }
    }

    private static IEnumerable<Row> Rows(string path)
    {
        using var rows = LooseData.Csv(path).GetEnumerator();
        if (!rows.MoveNext()) throw new InvalidDataException($"{path} 第 1 行：缺少表头");
        var (line, header) = rows.Current;
        var columns = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int i = 0; i < header.Length; i++)
        {
            string name = header[i].Trim();
            if (name.Length == 0 || !columns.TryAdd(name, i))
                throw new InvalidDataException($"{path} 第 {line} 行，第 {i + 1} 列：列名为空或重复 {name}");
        }
        if (!rows.MoveNext()) throw new InvalidDataException($"{path} 第 {line + 1} 行：没有数据");
        do
        {
            var (number, fields) = rows.Current;
            if (fields.Length != header.Length)
                throw new InvalidDataException($"{path} 第 {number} 行：应有 {header.Length} 列，实际 {fields.Length} 列");
            yield return new Row(path, number, columns, fields);
        } while (rows.MoveNext());
    }
}
