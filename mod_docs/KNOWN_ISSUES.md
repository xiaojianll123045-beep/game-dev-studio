# Mod 系统已知架构限制

## 1. 脚本 Mod 非真热加载

离开本体场景时，`ModBridge._ExitTree` 撤销本场景的玩法钩子、恢复改过的平衡表，并调用 `EndGameplaySession` 清除活动脚本列表、C# 回调和已合并的玩法数据。`ModAssemblyLoader.UnloadAll()` 调用入口的 `OnUnload()` 并清空入口列表。程序集由 `Assembly.LoadFrom` 载入进程，更新本地 DLL 时应重新启动游戏。

## 2. 风险确认与沙箱接口

加载器使用 `ModSecurityScanner` 扫描内容并按风险请求确认。`ModSandbox` 提供路径重定向、权限和日志，`ModBridge` 提供 `sandbox_*` 接口。扫描结果和这些接口都不能保证第三方代码安全。只启用信任的脚本和程序集。

## 3. 依赖循环

`LoadSequence` 会跳过硬依赖循环及被该循环阻塞的模组，并记录加载错误。仅有可选依赖循环时仍会选取一个硬依赖已就绪的候选继续加载。

## 4. ModMethodOverride 性能开销

每次调用创建 `Dictionary<string, object>` 和闭包，高频路径（月度结算）可能成为瓶颈。
无缓存机制。

## 5. UI 注入能力有限

`ModUIPatch.BuildControl` 支持 `expand_h`、`expand_v` 和 `shrink_center`。使用固定坐标与尺寸的面板仍需在目标分辨率下检查布局。

## 6. Mod 间通信无类型安全

`send_message` 使用 `Godot.Collections.Array` + `Variant`，完全动态，编译时不可检查。
跨语言（GDScript ↔ C#）调用时类型转换易出错。

## 7. ModDataDBs 重复代码

`CrisisModDB`、`BlackSwanModDB`、`TraitModDB`、`EventModDB` 的 JSON 解析逻辑高度相似，可用泛型抽象。

## 8. 本地模组与工坊更新

本地模组需手动替换文件。`min_game_version` 用于检查游戏兼容性。工坊下载和更新由 Steam 管理，游戏刷新已安装订阅目录，在进入游戏场景时应用当次可用的版本。
