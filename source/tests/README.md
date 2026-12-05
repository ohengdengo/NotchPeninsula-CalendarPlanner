# 检查

`dotnet run --project tests/CoreChecks.csproj -c Release`：日历核心103项。

`dotnet run --project tests/ProductivityChecks.csproj -c Release`：便签与时间工具84项。

Linux离屏界面检查（125项）：安装Skia Linux依赖，设置 `CALENDAR_TEST_FONT` 为本地中文字体路径，然后执行：

```
dotnet run --project tests/UiChecks.csproj -c Release -p:HostApiPath=/absolute/NotchPeninsula/Plugin/PluginApi.cs
```

输出图片在当前目录 `qa`。引用真实官方 PluginApi.cs；模拟宿主窗口、鼠标按下与抬起、字符回调、剪贴板与声音，直接运行插件的窗口及展开页绘制代码。不能代替 Windows 宿主真实键盘消息、输入法和声音实测。生产 DLL 不包含这些测试替身。

实况窗检查（53项）引用官方 2.2 的 `PluginApi.cs` 和 `LiveWindowApi.cs`：

```
dotnet run --project tests/LiveChecks.csproj -c Release -p:HostApiRoot=/absolute/NotchPeninsula/Plugin
```

该检查模拟宿主登记／注销与总开关，验证各气泡的生命周期、独立紧凑页的渲染及点击命中、世界时钟城市选择、闹钟小时／分钟提前显示、快照内容与零分配读取。完整 Windows 发布统一执行 `build.ps1 -HostProject /absolute/NotchPeninsula/NotchPeninsula.csproj`，同时检查 DLL 和 ZIP 清单、哈希、版本与大小。

## 性能与按需加载检查

```bash
dotnet run --project tests/UiChecks.csproj -c Release -p:HostApiPath=/absolute/NotchPeninsula/Plugin/PluginApi.cs -- --performance-checks
dotnet run --project tests/UiChecks.csproj -c Release -p:HostApiPath=/absolute/NotchPeninsula/Plugin/PluginApi.cs -- --benchmark --optimized qa/performance.json
```

33 项性能检查涵盖默认独立开关、展开等待、仅当前页查询、月历与节日翻页增量请求、缓存失效、主题、同步模式仍按页准备、快速取消旧请求、错误停止与手动重试、卸载取消。实况窗检查新增空闲更新和面板绘制的分配预算。总计 398 项功能检查，另有安装包门槛。原始测量在 tests/results，方法及限制见 PERFORMANCE.md。基线对应历史 1.6.9，当前兼容模式不是历史二进制。
