using System.Collections.Generic;

internal static class IndustryTechTopologyCopy
{
    internal static void Ensure()
    {
        const string prefix = "industry.topology.";
        if (Loc.HasKey(prefix + "comparison")) return;
        var zh = new Dictionary<string, string>();
        var en = new Dictionary<string, string>();
        void Add(string key, string chinese, string english) { zh[prefix + key] = chinese; en[prefix + key] = english; }
        Add("software_research", "软件与基础设施研发", "Software and infrastructure research");
        Add("research_command", "研发 {0}", "Research {0}");
        Add("tech.commerce.digital_payments", "数字支付", "Digital payments");
        Add("comparison", "本局实际与历史基准", "This campaign vs. history");
        Add("catalog", "全部技术", "All technologies");
        Add("company_positions", "各家公司已取得的技术", "Technology by company");
        Add("world", "全球技术目录", "World technology catalog");
        Add("position", "{0} · 已取得 {1} 项", "{0} · {1} acquired");
        Add("empty", "该公司在此范围内尚无技术记录。", "This company has no recorded technology in this selection.");
        Add("available", "全球已解锁", "Available worldwide");
        Add("locked", "锁定", "Locked");
        Add("held", "本公司已取得", "Acquired by this company");
        Add("partial", "部分研究进度", "Partial research progress");
        Add("root", "无前置技术。", "No prerequisite technologies.");
        Add("await_research", "无前置技术，等待任一公司攻克。", "No prerequisite technologies. A company must complete the research.");
        Add("await_result", "等待任一公司攻克本项技术。", "A company must complete this technology.");
        Add("hardware", "研发所需硬件：{0}", "Research hardware: {0}");
        Add("requires", "前置技术：{0}", "Prerequisites: {0}");
        Add("met", "{0}（已满足）", "{0} (met)");
        Add("unmet", "{0}（未满足）", "{0} (unmet)");
        Add("benchmark", "历史基准：{0}", "Historical benchmark: {0}");
        Add("benchmark_unknown", "历史基准日期未知。", "Historical benchmark date unknown.");
        Add("origin", "本局来源：{0}", "World origin: {0}");
        Add("snapshot", "开局时已有，首研者及攻克日期未知", "Present at campaign start. Discoverer and discovery date unknown");
        Add("legacy", "旧档已有，首研者及攻克日期未知", "Inherited from an earlier save. Discoverer and discovery date unknown");
        Add("holder", "已知持有方：{0}", "Recorded holder: {0}");
        Add("discovery", "{0} 于 {1} 攻克", "{0} completed research in {1}");
        Add("acquisition", "{0} 于 {1} 取得", "{0} acquired the technology in {1}");
        Add("progress", "{0} 已取得部分研究进度", "{0} gained partial research progress");
        Add("from", "来自 {0}", "From {0}");
        Add("early", "比历史早 {0} 个月", "{0} months ahead of history");
        Add("late", "比历史晚 {0} 个月", "{0} months behind history");
        Add("on_time", "与历史同期", "Aligned with the historical benchmark");
        Add("approx_early", "比历史约早 {0} 个月", "About {0} months ahead of history");
        Add("approx_late", "比历史约晚 {0} 个月", "About {0} months behind history");
        Add("approx_on_time", "约与历史同期", "Around the historical benchmark");
        Add("source.player_research", "本公司自研", "In-house research");
        Add("source.ai_research", "AI 公司自研", "AI company research");
        Add("source.opening_snapshot", "开局快照", "Opening snapshot");
        Add("source.legacy_research", "旧档研发记录", "Legacy research record");
        Add("source.legacy_studio_research", "旧档工作室研发记录", "Legacy studio research record");
        Add("source.legacy_studio_technology", "旧档工作室技术记录", "Legacy studio technology record");
        Add("source.legacy_physics_brief", "旧档物理引擎外包交付", "Legacy physics brief delivery");
        Add("source.legacy_applied_engine", "旧档引擎应用记录", "Legacy engine implementation");
        Add("source.legacy_scrolling_contract", "旧档滚屏外包交付", "Legacy scrolling contract delivery");
        Add("source.technology_license", "技术授权", "Technology license");
        Add("source.outsourced_research", "委外研发交付", "Contract research delivery");
        Add("source.scenario_mod", "剧本 Mod 预设", "Scenario mod opening stock");
        Add("source.legacy_os_release", "旧档操作系统发行记录", "Legacy operating system release");
        Add("source.research_prerequisite", "高等级研究覆盖", "Included in higher-level research");
        Add("computing_lab", "高校计算实验室", "University computing lab");
        Add("with", "合作方：{0}", "Partner: {0}");
        Add("shipment", "{0} 于 {1} 出货的产品已采用该技术", "{0} shipped a product using this technology in {1}");
        Add("source.shipped_product", "产品出货记录", "Product shipment record");
        Add("source.joint_development", "联合开发", "Joint development");
        Add("source.institution_research", "研究机构合作", "Institutional research partnership");
        Add("source.reverse_engineering", "逆向工程（弱化版本）", "Reverse engineering (reduced capability)");
        Add("source.poaching", "招聘带入的研究进度", "Research progress from a new hire");
        Add("source.license", "技术授权", "Technology license");
        Add("source.acquisition_title", "并购取得", "Acquired through a takeover");
        Add("source.legacy_installed_facility", "旧档设施安装记录", "Legacy facility installation record");
        Add("source.acquisition_use", "并购取得使用权", "Use rights acquired through a takeover");
        Add("published", "{0} 于 {1} 公开这项技术", "{0} published this technology in {1}");
        Add("source.open_source_release", "开源发布", "Open-source release");
        Add("source.open_source_engine", "引擎开源", "Open-source engine release");
        Add("source.open_source_core", "开放核心", "Open-core release");
        Add("source.open_source_adoption", "采用开源技术", "Open-source adoption");
        Add("source.mod", "Mod", "Mod");
        Add("process_node", "{0} 纳米制程", "{0} nm process");
        Add("tech.fab.wafer_6in", "6 英寸晶圆", "6-inch wafers");
        Add("tech.fab.wafer_8in", "8 英寸晶圆", "8-inch wafers");
        Add("tech.fab.wafer_12in", "12 英寸晶圆", "12-inch wafers");
        Add("tech.fab.wafer_12in_advanced_package", "12 英寸晶圆与先进封装", "12-inch wafers with advanced packaging");
        Add("tech.network.fixed_broadband", "固定宽带", "Fixed broadband");
        Add("tech.display.household_hd", "家用高清显示设备", "Household HD displays");
        // Built-in research domain names are defined in locales/research_portfolio.
        Add("domain.mod", "Mod 技术", "Mod technologies");
        Loc.MergeBuiltInDictionary("zh", zh);
        Loc.MergeBuiltInDictionary("en", en);
    }
}
