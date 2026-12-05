# NotchPeninsula · 日历日程插件

https://github.com/GEORGEWWWU/NotchPeninsula

日历日程 · 重要日 · 便签 · 闹钟计时器，NotchPeninsula（Windows 灵动岛）的独立插件。

- 插件 Id / slug：`calendar-planner`
- 作者：恒灯
- 当前版本：1.8.7
- 宿主要求：NotchPeninsula 2.2（需 `ILiveWindow` / `RegisterLiveWindow` 接口）

## 功能

在灵动岛查看时间、日期、星期、农历、中国节日与二十四节气；展开管理日程、重要日、便签、倒计时、秒表、世界时钟与闹钟。折叠态字段、顺序、字体与字重可调；支持延迟提醒、自定义提示音、MSP 天气/一言接入与实况窗展示。详情页按需加载、静态缓存与分项性能开关保持低开销。

## 目录结构

- `source/CalendarPlanner/` — 插件完整源码、测试工程与构建脚本
- `releases/` — 安装 ZIP、DLL、包级校验记录与更新说明
- `checks/` — 完整性校验脚本与基线清单

## 安装

1. 退出灵动岛。
2. 解压 `releases/CalendarPlanner-v1.8.7.zip`，将其中整个 `CalendarPlanner` 文件夹放入宿主 `plugins` 目录。
3. 目录应为 `plugins/CalendarPlanner/plugin.json` 与 `plugins/CalendarPlanner/CalendarPlanner.dll`。
4. 启动灵动岛，在插件管理中启用，并在组件布局中启用「日历与日程」。

无需额外安装 .NET SDK；SDK 仅用于修改源码和重新编译。上传插件市场时 slug 填 `calendar-planner`，ZIP 与 DLL 二选一提交。

## 从源码构建

在 `source/CalendarPlanner` 下按 `build.ps1` 的流程执行：编译 DLL → 五组检查 → 打包与包级校验 → 入口检查 → 完整性/哈希/ZIP 硬指标校验。详见 `source/CalendarPlanner/README.md` 与 `VALIDATION.md`。

## 更新说明

版本演进见 `releases/更新说明-1.8.2-1.8.7.md` 与 `source/CalendarPlanner/README.md` 的版本历史章节。

## 授权

见 `source/CalendarPlanner/LICENSE` 及第三方许可文件。
