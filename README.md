# 🛡 NetGuard - Windows 应用一键断网工具

一个简洁、高效的 Windows 桌面应用，通过 Windows 防火墙实现一键禁止/恢复应用联网。

无需注册表、无需驱动、无需常驻服务——双击即用，点一下就断网。

![NetGuard 主界面](docs/screenshots/main.png)

---

## ✨ 功能特性

- **一键断网**：点击按钮即可禁止应用联网，再次点击恢复
- **自动发现应用**：扫描已安装程序和正在运行的进程，自动列出可管理的应用
- **多进程智能拦截**：自动识别应用的所有关联进程（如微信的 `WeChatAppEx.exe`、`crashpad_handler.exe`），一键全部拦截
- **应用图标展示**：从 exe 文件提取原生图标，界面直观
- **实时搜索**：输入关键词即时过滤应用列表
- **分类筛选**：全部 / 已安装 / 运行中 / 已断网 四个标签快速切换
- **手动添加**：支持浏览选择任意 exe 文件添加到管理列表
- **防火墙自动管理**：断网时自动检查并启用 Windows 防火墙
- **状态持久化**：防火墙规则持久生效，软件关闭后断网依然有效，下次启动自动恢复状态
- **深色主题**：现代深色 UI，圆角卡片，视觉舒适

## 📸 界面说明

### 主界面

| 区域 | 说明 |
|------|------|
| 顶部标题栏 | 应用名称 + 最小化/最大化/关闭按钮 |
| 搜索栏 | 输入应用名称或路径实时搜索；右侧刷新按钮重新扫描，加号按钮手动添加 exe |
| 筛选标签 | 全部 / 已安装 / 运行中 / 已断网 四个分类 |
| 应用列表 | 每个应用一张卡片，显示图标、名称、路径、来源、网络状态 |
| 卡片右侧按钮 | 绿色"网络正常"时显示**禁止联网**（红色按钮）；红色"已断网"时显示**恢复联网**（绿色按钮） |
| 底部状态栏 | 显示应用总数、已断网数量、操作状态消息 |

### 应用卡片

每张应用卡片包含：

- **应用图标**：从 exe 提取的原生图标
- **应用名称**：注册表中登记的名称或进程名
- **进程数标签**：当应用关联多个进程时显示（如"3 个进程"）
- **路径**：主 exe 所在目录（过长自动截断）
- **来源标签**：已安装 / 运行中 / 手动添加
- **状态指示**：🟢 网络正常 / 🔴 已断网
- **操作按钮**：禁止联网 / 恢复联网

## 🚀 快速开始

### 使用方式

1. 双击 `NetGuard.exe`
2. UAC 弹窗点击"是"（需要管理员权限操作防火墙）
3. 等待应用列表加载完成（约 1-2 秒）
4. 在列表中找到目标应用，点击"禁止联网"
5. 恢复时点击"恢复联网"即可

### 从源码构建

```bash
# 前提：已安装 .NET 8 SDK 或更高版本
cd NetGuard
dotnet build -c Release
```

生成的 exe 位于：
```
bin/Release/net8.0-windows/NetGuard.exe
```

### 发布为单文件

**方式一：framework-dependent（推荐，文件小 ~200KB）**

生成的单文件 exe 仅 200KB，但目标机器需要安装 [.NET 8 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/8.0)：

```bash
dotnet publish -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o publish
```

发布后 `publish/NetGuard.exe` 即可拷到任意 Windows 机器运行（前提：目标机器已装 .NET 8 Desktop Runtime）。

**方式二：self-contained（免安装运行时，文件大 ~150MB）**

内嵌完整 .NET 运行时，拷到任何 Windows 机器直接运行，无需安装任何东西：

```bash
dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o publish
```

### 拷贝到其他电脑运行

| 发布方式 | exe 大小 | 目标机器要求 |
|---------|---------|------------|
| framework-dependent | ~200KB | 需安装 .NET 8 Desktop Runtime |
| self-contained | ~150MB | 无需任何安装，直接运行 |

如果目标机器没有 .NET 8 Desktop Runtime 且不想安装，使用 self-contained 方式发布。

## 🔧 工作原理

NetGuard 通过 **Windows 防火墙出站规则** 实现断网，这是 Windows 原生提供的、最轻量的进程级网络控制机制：

```
禁止联网:  netsh advfirewall firewall add rule name="NetGuard_{应用名}" dir=out action=block program="{exe路径}" enable=yes
恢复联网:  netsh advfirewall firewall delete rule name="NetGuard_{应用名}"
```

### 为什么选择防火墙方案？

| 方案 | 权限需求 | 可靠性 | 复杂度 | NetGuard 采用 |
|------|---------|--------|--------|:----------:|
| **防火墙规则** | 管理员 | 高 | 低 | ✅ |
| WFP 驱动 | 驱动签名 | 高 | 极高 | ❌ |
| 代理劫持 | 无 | 低（仅 HTTP） | 中 | ❌ |
| Hosts 修改 | 无 | 低（仅域名） | 低 | ❌ |

### 关于 DLL 联网

Windows 防火墙的 `program=` 规则匹配的是**发起网络连接的进程**，而非哪个模块。DLL 没有独立网络身份，运行在宿主进程里，其网络调用归属宿主进程。因此拦截 `Weixin.exe` 等同于拦截它内部所有 DLL 的联网。

### 多进程处理

部分应用（如微信）运行多个进程，主程序之外还有辅助进程：

```
微信 (Weixin)
├── D:\Weixin\Weixin.exe                           ← 主程序
├── D:\Weixin\4.1.6.46\crashpad_handler.exe        ← 崩溃处理
└── C:\Users\...\Tencent\xwechat\...\WeChatAppEx.exe ← 小程序/内嵌浏览器
```

NetGuard 会自动发现这些关联进程，禁止联网时为每个进程添加防火墙规则，一键全部拦截。

### 规则命名

所有规则统一使用 `NetGuard_` 前缀，与应用名绑定：

- 单进程：`NetGuard_微信`
- 多进程：`NetGuard_微信_1`、`NetGuard_微信_2`、`NetGuard_微信_3`

恢复时按应用名删除所有匹配规则，不会误删其他应用的规则。

## ⚠️ 已知限制

1. **系统代理**：如果应用走系统代理（如 Clash/v2ray），流量经 `127.0.0.1` 转发，防火墙 program 规则可能失效。需要连代理软件一起拦截。

2. **已有连接**：防火墙规则只拦新连接，加规则前已建立的 TCP 连接不会被立即中断。重启目标应用可确保彻底断网。

3. **管理员权限**：操作防火墙必须管理员权限，这是 Windows 安全模型决定的，无法绕过。

4. **系统进程保护**：NetGuard 内置保护列表，阻止对 `explorer`、`svchost` 等关键系统进程的操作。

## 📁 项目结构

```
NetGuard/
├── NetGuard.csproj              # .NET 8 WPF 项目文件
├── app.manifest                 # 管理员权限清单
├── App.xaml / App.xaml.cs       # 应用入口 + 全局异常处理
├── MainWindow.xaml / .xaml.cs   # 主窗口界面 + 交互逻辑
├── Models/
│   └── AppItem.cs               # 应用数据模型
├── Services/
│   ├── FirewallService.cs       # 防火墙规则增删查
│   └── AppScannerService.cs     # 注册表+进程扫描，图标提取
├── ViewModels/
│   └── MainViewModel.cs         # MVVM 数据绑定
├── Converters/
│   └── Converters.cs            # 布尔/空值转可见性
└── Styles/
    └── ModernTheme.xaml         # 深色主题样式
```

## 🛠 技术栈

- **C# .NET 8 + WPF**：原生 Windows 体验，启动快
- **MVVM 模式**：数据绑定驱动界面
- **netsh 命令**：通过 Windows 防火墙 COM API 等价命令管理规则
- **无第三方 UI 库**：纯 WPF + XAML 实现现代深色主题

## 📄 许可证

MIT License - 可自由使用、修改、分发。

## 🤔 常见问题

**Q: 为什么双击后弹出了 UAC 窗口？**
A: 操作 Windows 防火墙需要管理员权限，UAC 是 Windows 的安全机制，点击"是"即可。

**Q: 软件关闭后断网还生效吗？**
A: 生效。防火墙规则是持久化的，写入后由 Windows 防火墙服务执行，与 NetGuard 进程无关。下次打开 NetGuard 会自动检测并显示已有规则的状态。

**Q: 为什么禁止联网后微信还能发消息？**
A: 两个可能原因：(1) 加规则前已建立的连接不会被中断，重启微信即可；(2) 如果微信走了系统代理，需要连代理软件一起断网。

**Q: 如何彻底清除所有 NetGuard 规则？**
A: 以管理员身份运行命令提示符，执行：
```
netsh advfirewall firewall delete rule name=all dir=out
```
然后筛选删除所有 `NetGuard_` 开头的规则。或在 NetGuard 中逐个点击"恢复联网"。
