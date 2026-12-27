using System.Collections.Generic;

internal static class IndustryFrontierCopy
{
    // The inbox and the chronicle render these same IDs, including on reload.
    internal static void EnsureEngineeringText()
    {
        if (Loc.HasKey("industry.tech.proposal.graphics_api")) return;
        var zh = new Dictionary<string, string>();
        var en = new Dictionary<string, string>();
        void Add(string id, string chinese, string english)
        {
            zh["industry.tech." + id] = chinese;
            en["industry.tech." + id] = english;
        }
        void Route(string id, string chinese, string english, string detail, string description)
        {
            Add("route." + id, chinese, english);
            Add("description." + id, detail, description);
            Add("order." + id, "CTO 已立项：" + chinese, "CTO commissioned " + english);
            Add("record." + id, chinese + "于 {0} 年通过验证（历史基准 {1} 年）", english + " qualified in {0} (benchmark {1})");
        }
        Add("proposal.graphics_api", "图形 API 碎片化", "Graphics API fragmentation");
        Add("wall.graphics_api", "私有图形驱动分裂：移植工时 ×1.60，第三方留存 ×0.78。", "Incompatible graphics drivers multiply porting labor by 1.60 and developer retention by 0.78.");
        Route("open_api", "开放统一图形 API", "Open graphics API", "统一渲染后端，降低移植成本，开放驱动规范。", "Publish a common driver contract to cut porting work across platforms.");
        Route("platform_api", "平台统一驱动", "Platform driver standard", "补贴平台驱动适配，换取更强的第三方留存。", "Fund platform driver integration to retain third-party developers.");
        Add("proposal.address64", "32 位内核与 4 GiB 寻址墙", "32-bit kernel address ceiling");
        Add("wall.address64", "单进程最多寻址 4 GiB。迁移到宽地址线和 64 位内核需重编驱动。", "Each process can address at most 4 GiB. Wide address lines and a 64-bit kernel require driver recompilation.");
        Route("kernel64", "64 位地址线、内核与驱动迁移", "64-bit addressing and kernel migration", "扩展地址线并重建驱动与工具链，解锁大内存。迁移后两年移植工时增加 35%，第三方留存下降 25%。", "Widen the address bus and rebuild the kernel and drivers. Porting labor rises 35% and developer retention falls 25% for two years.");
        Add("migration", "64 位驱动迁移期：移植工时 ×1.35，第三方留存 ×0.75。", "64-bit driver migration: porting labor ×1.35, developer retention ×0.75.");
        Loc.MergeBuiltInDictionary("zh", zh);
        Loc.MergeBuiltInDictionary("en", en);
    }
}
