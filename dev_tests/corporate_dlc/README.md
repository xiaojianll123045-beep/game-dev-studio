# 集团管理 DLC 维护与验证

`DLC/company_governance` 是完整的外置包。入口、经营规则和界面使用明文 GDScript。安装时将整个目录放在游戏可执行文件旁的 `DLC` 内，保留 `art`、`locales`、`scripts` 和根目录 JSON 的相对位置。

## 运行边界

- `scripts/company_governance.gd` 负责会话、窗口和本体事件生命周期。`scripts/lib/group_model.gd` 负责批准操作、经营状态和集团账本。构造器可注入提供相同方法的假宿主。
- `scripts/lib/host_adapter.gd` 连接本体的员工、经营资金、市场、成就和脚本存档槽。涉及转账或执行任务的成功结果必须由宿主确认。独立测试可模拟资金转移和写入失败。
- `balance.json` 定义组织上限、工资与租金、部门预算、章程模板、项目规格和发售参数。`balance_config.gd` 在启动时校验配置。修改合法字段后新创建的模型使用新值。
- `scripts/lib/group_guide.gd` 根据当前议案、员工任命、项目状态和已发行作品选择下一步。指南可以从集团窗口打开。页面提示由玩家开关，并随该存档保存。九幅窗口插画在 `art` 下，按页面读取。`locales/zh.json` 和 `locales/en.json` 的键一致，替换文案后应检查格式占位符。

## 存档与月结

集团数据属于主存档中 `scriptMods.company_governance` 的 JSON 字符串。`group_save.gd` 先在独立字典中校验。schema 1 转换到 schema 2，旧版本发行时已一次性结算的作品仍保留原销量和收入。未来版本及关键账目损坏时保护原始槽；重新载入有效存档可以恢复经营。`model.persist()` 成功表示本次状态已进入当前主存档的内存槽；写入磁盘由本体保存流程完成。若转账已生效但写槽失败，重试只写入已有的账本。无法写入时，本体保存也会返回失败，保持磁盘上一次完整检查点。

每个子公司的 `pending_income` 是本次月报尚未列示的销售实收，`pending_expenses` 是已记账但尚未列示的设立、开发及经营支出，`pending_dividend` 是已向总部支付、尚未列示的分红。这三个数值结转进月报后清零。`quarter_profit` 单独累计本季度利润；季度分红同时受留存储备和累计可分配利润约束。

新建集团以当前游戏月为起点。跳月时，DLC 依次处理工资、制作、销售、到期议案、分红和月报。月报保留最近十二期。历史发售采用该档期、售价和作品品质；本体没有逐月留存的热度加成仅用于当前月。补算使用当前可核实的在职人员与任命。总部培训、质检等依赖当前对象的委托只在到达的当前月执行一次。已结算月份再次上报会被忽略。

## 回归入口

从项目根目录运行以下命令。集成测试使用独立游戏名称和临时用户目录。`-AlsoTestExternal` 另建一份 Godot 运行时，在可执行文件旁加载 DLC，检查真实外置目录布局。

```powershell
.\dev_tests\corporate_dlc\standalone\run.ps1
.\dev_tests\corporate_dlc\run.ps1 -AlsoTestExternal
python -B dev_tests/corporate_dlc/localization/check.py
python -B dev_tests/corporate_dlc/localization/test_check.py
```

本体销售回归入口为 `dev_tests/game_sales/run.ps1`。本地化的源码与导出包验证见本目录下的 `localization/README.md`。
