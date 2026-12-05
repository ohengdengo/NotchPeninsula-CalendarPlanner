# 官方接口核对与实现对应

核对仓库：https://github.com/GEORGEWWWU/NotchPeninsula  
本次拉取提交：`a5cd6240719c4a62538c773f092a8e0f5ba23165`

核对范围：README、NPS_PluginsAPI.md，PluginApi.cs、WidgetKit.cs、PluginWindow.cs、PluginHost.cs，以及相关的 Renderer.Plugin.cs、插件加载与卸载路径。这里记录与日历实际相关的接口，并不宣称审计了宿主所有媒体、网络和系统代码。

| 需求 | 使用的官方接口 | 本版实现 |
| --- | --- | --- |
| 入口及生命周期 | INotchPlugin / IDisposable | CalendarPlugin，保留 Id 与数据目录 |
| 折叠态 | IAutoWidthWidget / WidgetKit | 日期、星期，字体现取，量画一致 |
| 展开态 | IDetailPage | 月历、近期日程、重要日、翻页及关闭 |
| 展开／收起 | ToggleDetailPage / CloseDetailPage | 左键切换，右键沿用宿主默认行为 |
| 保持展开 | IDetailPage.AutoCollapseDelay | 返回负值；0 在宿主中代表约900ms默认延迟 |
| 管理／编辑／提醒窗 | IPluginHost.CreateWindow / IPluginWindow | 所有可见窗口均归宿主管理 |
| 自绘及输入 | SetDraw / SetMouse / SetKey | 同一逻辑坐标系；字符输入、退格、全选替换、粘贴 |
| 字体 | WidgetKit.Typeface | 每次绘制获取，不缓存或释放宿主字体 |
| 通知 | PostReminder | 岛内提醒，点击进入相关安排 |
| 调度 | ScheduleRefresh | 原有秒级调度与去重记录 |
| 卸载 | RegisterUninstallDirectory | 独立数据目录，是否删除由宿主询问用户 |

## 读源码发现的限制

1. `RegisterSettingsPage` 和 `RegisterSecondaryWidget` 存在接口，但当前没有对应渲染消费路径，不能仅注册就期待出现设置页面。
2. `IPluginWindow` 没有原生文本框、日期选择器或关闭事件。日期选择和文本填写用 `SetDraw / SetMouse / SetKey` 实现；X/Esc 由宿主关闭，重绘心跳发现关闭后清除引用。
3. `SetKey` 只有字符回调，没有虚拟键、选区或输入法候选定位接口。本版支持字符提交及粘贴，不宣称拥有完整原生 TextBox 行为。
4. `CreateWindow` 在调用线程立即建立宿主原生窗口，所以专用 STA 消息循环负责派发；没有独立 Form/WPF 窗口。
5. `IDetailPage` 的一次展开尺寸固定，Draw 的 rect 会随动画插值。按目标尺寸排版后整体缩放，并反向换算命中坐标，透明度不足时禁止点击。
6. `PluginWindow` 当前背景为宿主固定深色；岛内展开态的背景材质则由 Renderer 统一处理，两者不是同一套材质接口。
7. MSP 实验接口也已查看；本次是界面纠正，未自动暴露用户日程内容给 MSP。

生产 DLL 只引用真实宿主程序集，不复制接口定义；用于离屏测试的替身不进入插件安装包。

## v1.6.3 岛上字体对齐

官方 2.2 的主岛时钟画笔使用 `FontConfig.Bold`、14.5 号，日期使用 `FontConfig.Normal`、14.5 号、次级文本颜色；插件原来三项统一使用常规 13 号，形成粗细与位置偏差。现折叠态时间采用 `WidgetKit.Typeface(TextWeight.Bold)`，日期／星期用 Normal，布局 `WidgetKit.Text` 与实际绘制逐项使用同一字号及字重；宿主切换自定义字体时 `WidgetKit` 现取字体面，宿主负责重测组件宽度。实况气泡绘制继续直接调用宿主 `LiveWindowDefaults`，其内部逐帧从 `FontConfig` 更新不同字重。独立详情页只借用宿主字体面，不缓存或释放。

## v1.6.2 实况窗时长格式

倒计时和秒表的实况摘要及专用面板共用按秒数生成的文本：小于一分钟仅显示秒数，小于一小时显示分秒，一小时及以上显示完整时分秒。格式只在原有调度快照更新时生成，宿主渲染帧继续只读取快照。闹钟与世界时钟属于当地墙上时刻，保留 24 小时的 `HH:mm`，避免午夜零点的时刻含义丢失。

## v1.6.1 独立气泡展开面板

沿用官方 2.2 的 `ILiveWindow.DetailPage`，每个时间功能都返回独立的 `LiveTimeDetailPage`，目标宽 312，目标高随功能和世界时钟城市数调整（最大 458，低于宿主 480 的上限）。`ResizeWithContent` 允许闹钟提前时间编辑及城市勾选时调整高度；`HitTest` 按宿主提供的目标矩形反向映射位置，动画小于 80% 时忽略点击。气泡打开时不切换完整日历详情页，也不创建额外顶层窗口。倒计时和秒表在暂停后继续保留气泡，便于直接继续；操作只在用户点击时写入现有 `tools.json`。

世界时钟候选沿用本地时区目录，已选列表在同一紧凑页展示；只有开启世界时钟开关才按分钟或数据变更换算。闹钟提前显示范围可调为 1～5999 分钟，通过宿主插件设置持久化；当前面板或设置页均可分别调节小时、分钟。扫描候选日期时覆盖所设跨度，仍跳过已响闹钟；未启用气泡时不增加此查询。所有已选城市、闹钟时刻与计时数字先在调度线程生成快照，宿主逐帧绘制只读快照。

## 历史实现 — v1.6.0 官方 2.2 实况窗接口

核对官方仓库提交 `a661767` 的 `Plugin/LiveWindowApi.cs`、`Plugin/PluginApi.cs`、`Core/LiveWindowHost.cs` 与 `NPS_PluginsAPI.md` §8.7，并引用该提交构建的真实 `NotchPeninsula.dll` 编译发布 DLL。`IPluginHost.RegisterLiveWindow(ILiveWindow)` 返回注销句柄；`ILiveWindow.GetVisual` 与 `DrawInner` 在渲染线程每帧调用；`DetailPage` 可指定独立的宿主展开面板。v1.6.0 为四个时间功能分别注册唯一 Id，点击气泡时仍打开完整的 `CalendarDetail`，v1.6.1 已换成上面的紧凑页。

插件设置页保存四个独立开关。v1.6.0 倒计时与秒表仅在运行时、闹钟仅在未来一小时内有待响项目时注册；世界时钟默认关闭，开启后气泡摘要显示首个城市。暂停时曾注销气泡；v1.6.1 改为保留并允许继续。宿主自己的“实况窗管理”总开关会挂起已有窗口，插件不在回调中重注册；如果关闭期间注册返回空句柄，也保留到活动结束，避免秒级重试。宿主重新启用后，下一次活动仍可登记。

用既有 `ScheduleRefresh` 更新不可变视觉快照，渲染线程无锁、不查询数据文件、不构造字符串。闹钟按分钟或工具数据版本变化查询下一小时的候选，跳过已响的再响键；世界时钟同样按分钟更新，避免额外持续扫描。主岛已有的时间、日期入口和提醒仍可独立使用，宿主总开关关闭时无需把实况数据再复制到主岛组件行。

## v1.2.0 复核

核对官方提交 `4c8ca1dc06996c65fa072993b3d83ea6c6e8f285` 的 PluginApi、PluginWindow 与相关接口。新增便签／计时／闹钟窗口继续通过同一个 HostSurface 使用 CreateWindow、SetDraw、SetMouse、SetKey 和 RequestRedraw；展开页增加两页，仍只画前景。接口未提供关闭事件，使用绘制心跳停止响铃并清理回调。该检测在实机上仍须验证，不把模拟测试当作Windows验收。

## v1.3.0 启动消息

宿主 `IPluginHost.PostReminder(ReminderData)` 支持 `Duration` 与点击回调，`PluginHost` 将时长限在 1～60 秒；消息正文为单行绘制。`NotchWindow` 在插件加载前已订阅提醒事件。插件在第一个调度周期投递，并让排队的到时提醒优先。新增持续时间通过宿主作用域 `GetSetting` / `SetSetting` 保存，不创建自己的消息窗口。

## 持续日期范围

先前对月份翻页、日期编辑和日程验证施加的2099年上限已移除。1902～2099年节气沿用天文台逐年表；表外按 MIT 授权的 Tyme 离线天文算法计算，源代码编入插件，无额外运行依赖。农历在原区间保留既有.NET结果，区间外使用同一历算库。公历上界是.NET DateTime的9999年，不暗示远期预测等同未来正式历书。

## v1.4.0 节日与图标

`IPluginHost.PostReminder(ReminderData)` 的 `IconPath` 支持 data URI，插件把 PNG 作为程序集资源并以 `data:image/png;base64,...` 传入，避免宿主插件热加载的 shadow copy 仅复制 DLL／JSON／TXT 时找不到 PNG。折叠态通过 `WidgetKit.Icon` 分配图标宽度，展开态仅调用 `CalendarIcon.Draw` 绘制前景；不自建窗口。

节日采用固定公历日期、农历日期和节气日期分别计算。`CalendarBrief` 依用户选择组装单行正文，设置通过 `GetSetting` / `SetSetting` 保存；不把本地日程提交给外部日历服务。宿主没有插件列表图标的公开清单字段，附带 PNG 可供市场图标单独上传。

## v1.5.0 设置与声音

宿主的 `ISettingsPage` 当前没有可见消费路径，所以独立设置页仍由组件的 `IDetailPage` 前景绘制，右上“设置／返回”切换内容，不新增第七个主页签。图标开关通过 `IAutoWidthWidget.Layout` 和 `InvalidateWidgetLayout` 同步测量与绘制。

`IPluginWindow.SetFilesDrop` 接收 WAV／MP3 本机文件，文字路径可由 `SetKey` 输入或粘贴。文件校验后复制至插件专用数据目录；`HostSurface.Dispose` 清理拖入回调。宿主项目已经依赖 NAudio.Core 2.2.1、NAudio.Wasapi 2.2.1，插件引用相同程序集，以 `WasapiOut` 播放本地自定义音频，配备时长上限和取消信号。音频选择、早晚跨夜时间与上次投递日期通过宿主插件设置持久化，设置窗口与提醒窗口均由宿主创建。Linux 测试仅验证文件解码和界面回调，Windows 设备输出仍需实机核验。

## v1.5.1 三条消息内容

早晨、晚间、跨夜的标题与正文分别保存于宿主插件作用域设置。编辑窗通过 `IPluginHost.CreateWindow` 创建，绘制和字符输入沿用 `IPluginWindow.SetDraw / SetMouse / SetKey`；预览通过 `PostReminder` 投递当前未保存的草稿。`DailyCues.Brief` 在投递时按本地当前时间替换日期、农历、节日、节气与日程占位符。宿主提醒正文只绘制单行，编辑时限制换行。设置页仍在展开态绘制。

## v1.5.2 折叠态显示

折叠态时间、日期、周几和图标按用户保存的顺序组装 `WidgetKit.Row`，并以相同的字体、字号与间距绘制。选择显示秒数时每秒调用宿主 `InvalidateWidgetLayout`，否则有时间时每分钟重测，跨天也重测；这样宽度由宿主的 `IAutoWidthWidget` 测量，未另建界面。展开态设置页加入独立“岛上显示”标签。设置通过 `GetSetting` / `SetSetting` 持久化，首次升级读取先前 `island-icon-visible` 值；所有可见项关闭时拒绝保存。

## v1.5.3 输入与星期样式

宿主 `PluginWindow` 是原生 Win32 HWND，`SetKey` 最终接收 `WM_CHAR`。此前插件用 WinForms `Application.Run` 驱动这个 HWND；WinForms 会在 `TranslateMessage` 前对未知 HWND 调用 `IsDialogMessage`，这可能拦截编辑窗口的键盘消息。现在专用 STA 线程使用 `GetMessageW`、`TranslateMessage`、`DispatchMessageW`，定时器继续派发窗口任务；显式初始化 OLE，以保留剪贴板和拖入。宿主接口未提供 Focus／HWND，因此仅在宿主窗口收到鼠标按下时枚举本线程的 `NPSPluginWindow`，以标题匹配并调用 `SetForegroundWindow`、`SetFocus`。不创建第二套可见窗口，也不替换宿主窗口实现。此处是按宿主与 WinForms 消息处理源码推断的修复，仍须在 Windows 宿主中验证输入法提交与焦点行为。

星期样式的持久化位 16 从“年内第几周”更正为“星期几全称”。关闭时显示“周四”，开启时显示“星期四”；默认仍是短写。

## v1.5.4 文本选区

`IPluginWindow.SetMouse` 的按下、移动、抬起回调驱动自绘文本的光标、拖选与选区；拖动期间对同一个宿主 HWND 使用 Win32 鼠标捕获，以便移出编辑框时仍收到抬起。插件 STA 消息循环在 `TranslateMessage` 前针对宿主创建的 `NPSPluginWindow` 接收方向键、Home、End、Delete 及 Ctrl+A/C/X/V，普通字符仍由宿主 `SetKey` 接收。编辑缓冲按 Unicode 文本元素移动边界，不再默认选中已有内容。没有创建原生子编辑框；宿主接口没有暴露选区 API。

## v1.5.5 版本与晚间默认值

宿主 `PluginManager` 从 `INotchPlugin.Version` 读取显示版本；先前该属性硬编码为 1.5.3，虽然 DLL 元数据及安装包是 1.5.4，仍会显示旧值。现从由项目 `<Version>` 生成的程序集版本读取，打包脚本也核对项目、程序集与发布文档。晚间默认标题改为 `晚上好 · {时间}`；已经保存过的自定义标题继续由宿主设置项读取。

## v1.5.6 展开态与后台工作

`IDetailPage` 公开 `Draw`、`HitTest`、`OnAction` 及鼠标事件，无字符／虚拟键回调；`IPluginWindow.SetKey` 则接收字符，插件的文字编辑仍在宿主创建的窗口中。宿主 `RequestRedraw` 当前是空实现，`ScheduleRefresh` 独立定时回调。插件保留每秒提醒调度，跳过关闭的提醒与非运行的计时器；窗口线程空闲时改为 1000ms 定时器，打开窗口后用 500ms，并通过 `PostThreadMessage` 立即处理新操作。静态窗口借助 `IsWindow` 识别关闭，不再靠重复重绘维持回调。月历静态标签只在月份变化时重新计算，节日列表跨帧缓存至下一自然日。

## v1.5.7 时间工具交互

`IDetailPage` 无滚轮事件。岛内倒计时第一页用 `OnAction` 处理三列上下箭头，第二页处理预设；“滚轮选择”调用 `IPluginHost.CreateWindow` 建立 `NPSPluginWindow`。插件自己的 STA 消息循环在 `DispatchMessageW` 之前截取该宿主 HWND 的 `WM_MOUSEWHEEL`，将屏幕坐标换算为客户区坐标，只对当前悬停的时／分／秒列调整；未被窗口消费的滚轮仍交还宿主。键盘入口继续使用宿主窗口的 `SetKey` 和已有文字编辑器。该 HWND 滚轮路径在 Linux 离屏检查中只验证处理函数，需 Windows 实机验证消息派发、窗口焦点和高 DPI 坐标。

秒表与城市时钟复用现有 `tools.json` 存储，不另开后台定时任务。秒表按开始时刻与累计秒数计算，世界时钟使用系统时区及夏令时规则，仅在对应展开页绘制时换算；已解析的时区对象缓存。月历的月标签及日程查询在时间工具／便签页不执行。原有 `ScheduleRefresh` 的提醒扫描门控仍适用。

## v1.5.8 岛内倒计时

宿主 `IDetailPage` 仍不暴露滚轮事件；不在插件中钩取宿主主窗口消息。已移除上一版专用 `CreateWindow` 滚轮选择器及其物理像素／逻辑像素坐标不一致路径。岛内三列现在通过 `OnMouseDown`、`OnMouseMove`、`OnMouseUp` 实现上下拖动，使用与 `HitTest` 一致的绘制缩放坐标变换；箭头、预设与运行态控制通过 `OnAction`。宿主更新接口后可增加真正的岛内滚轮。

秒表计次累计值与秒表状态一起写入 `tools.json`，读取旧版数据时默认空记录；只在用户按计次、暂停、开始或归零时落盘，不增加后台轮询。`ClipboardText` 使用 Win32 Unicode 剪贴板，`NativeSound` 使用系统 `MessageBeep`，取消对 WinForms 剪贴板与 `System.Media.SystemSounds` 的直接引用。

## v1.5.9 闹钟

岛内增加“闹钟”页签，使用 `IDetailPage.OnAction` 点击开关及宿主 `CreateWindow` 打开编辑页；时分与年、月、日拖动使用已有 `IPluginWindow.SetMouse` 回调，不依赖宿主滚轮或额外控件。共用设置页的提示音选择与 `SoundImportWindow`。闹钟列表只在其窗口可见时每秒更新当前时间；编辑页每分钟刷新下一次响铃估计。后台到时检查仍由 `HasActiveAlerts` 门控，官方调休表只做本地哈希查找。

`tools.json` 沿用 Schema 1 和旧枚举数值，新增字段带默认值：自定义周掩码、响铃日期是否显式选择、响铃时长、再响间隔和次数。旧版周一至周五及周末闹钟照原语义读取，不会被静默改为法定调休。显式响铃日期保存后不再重置为下一天；单次过期日期拒绝保存。每次重复响铃带独立持久去重键，暂停睡眠后的到期扫描只选择每个闹钟最近一次，避免把错过的再响逐个弹出。法定工作日与节假日需按国务院每年公布的调休计划更新；未知年度不按周末推测。

## v1.7.0 性能路径

继续使用相同的官方详情页、WidgetFrame 和实况窗接口。SKPicture、SKImage 只缓存插件前景，宿主仍绘制玻璃背景、管理 DPI 与岛体形状动画。稳定判定根据实际传入的内容矩形及 Alpha，不以固定 560×530 要求阻塞小屏。后台仅计算不可变日历数据，UI 状态在页面门控内更新，不在渲染线程等待后台任务。缓存字体借自 WidgetKit.Typeface，不 Dispose 宿主字体；自有本机资源在替换和卸载时释放。没有新增 PSE、窗口系统或私有宿主接口。

## v1.7.2 明暗适配与详情尺寸

折叠态时间使用宿主主文字色：白底黑字，黑底白字。日期／月份及星期在宿主提供纯黑主文字色时使用 RGB(55,55,55)，纯白主文字色时使用 RGB(200,200,200)，过渡期间随宿主文字色连续调整。展开态次级文字同样适配；天气与预警保留各自色系，浅底压暗、深底使用浅色，一言沿用暖色并按明暗调整。月历节日、节气标签也采用对应明暗色。选中按钮继续使用蓝底白字。

所有判断读取官方 WidgetFrame.Theme.TextColor；不额外截图、采样背景或启动轮询。静态缓存原有主文字色键保证颜色变化时刷新，按需加载及已有资源互斥修复保留。宿主本身若未更新 Theme.TextColor，插件无法单凭透明玻璃的名义 BackgroundColor 推断底下的实际像素。

“设置 → 岛上显示”新增详情页宽度控制：每次 ±40，范围480～960，默认560，可恢复默认。内容仍按原布局居中并受宿主可用范围限制。启动摘要按文字宽度选择520～900的宽度，长内容受上限限制后省略。新宿主的 InvalidateDetailPageSize 接口在设置改变后通知一次，不在每帧反射或通知；旧2.2宿主未提供接口时安全回退，宽度在重新展开后生效。实况窗小面板保留既有 ResizeWithContent 行为，城市数量及编辑面板的尺寸继续随内容更新。


接口核对：2026-11-17 获取官方 main 分支 Plugin/PluginApi.cs、Plugin/PluginHost.cs 与 Render/Renderer.Plugin.cs；快照与 SHA-256 保存在 tests/reference/host-current。新接口通过运行时接口方法的一次性绑定使用，生产 DLL仍引用真实2.2宿主构建，不依赖修改宿主 DLL。新接口语义通过官方接口源码编译的模拟宿主检查，真实宿主动画仍需Windows验收。
