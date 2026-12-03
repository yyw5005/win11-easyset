<div align="center">

<img src="docs/logo.png" width="112" alt="Win11 EasySet logo" />

# Win11 EasySet

**原创、开源、免费的 Windows 11 系统设置与调优工具**

每一项修改都能预览、自动备份、一键撤销。

[![Build](https://github.com/yyw5005/win11-easyset/actions/workflows/build.yml/badge.svg)](https://github.com/yyw5005/win11-easyset/actions/workflows/build.yml)
[![Release](https://img.shields.io/github/v/release/yyw5005/win11-easyset?include_prereleases)](https://github.com/yyw5005/win11-easyset/releases)
[![License: MIT](https://img.shields.io/badge/License-MIT-blue.svg)](LICENSE)
![Platform](https://img.shields.io/badge/platform-Windows%2011%2023H2%20%7C%2024H2-0078D4)

</div>

---

## 截图

> 截图待补充：首次发布后请把截图放到 `docs/screenshots/` 目录，并替换下面的占位链接。

| 系统概览 | 设置项卡片 | 修改前对比清单 |
| :---: | :---: | :---: |
| `docs/screenshots/dashboard.png` | `docs/screenshots/tweaks.png` | `docs/screenshots/diff.png` |

| 启动项管理 | 磁盘清理 | 操作历史 / 回滚 |
| :---: | :---: | :---: |
| `docs/screenshots/startup.png` | `docs/screenshots/cleanup.png` | `docs/screenshots/history.png` |

## 亮点

- **安全第一**：修改前自动把涉及的注册表导出为 `.reg`（双击即可恢复），并记录快照；操作历史支持撤销单条、批量撤销、**回滚到任意一步之前**。
- **先看再改**：推荐方案、导入配置、批量还原都会先显示「当前 → 将改为」对比清单，可逐项取消勾选；还可设置为每次修改都显示对比清单。
- **风险透明**：每一项都带彩色风险标签（安全 / 需重启 / 有风险），有风险的项目必须二次确认，并写明对安全与性能的影响。
- **不绕过系统保护**：遇到 24H2 的 UCPD 保护或组策略锁定时给出友好提示并引导到系统设置；Defender 相关只提供官方入口与组策略开关，不捆绑任何提权工具。
- **Fluent 2 界面**：Mica / 亚克力背景、圆角卡片、8px 栅格、Segoe Fluent Icons、页面过渡动画、深浅色与强调色跟随系统、可折叠分组导航、骨架屏与空状态、Toast 通知。
- **全局搜索**：标题栏搜索框可搜索所有设置项、页面、工具、服务与软件，**支持拼音首字母**（如输入 `xswjkzm` 找到「显示文件扩展名」），回车直达并高亮对应卡片。

## 功能列表

### 系统概览（仪表盘）
CPU / 内存 / 显卡占用环形仪表与实时曲线、网络上下行速率、磁盘占用、系统版本与内部版本号、激活状态、开机时长、设备信息；一键推荐优化、创建还原点与常用入口。

### 设置项（共 71 项，集中定义在 `Tweaks/TweakCatalog.cs`）
| 分类 | 内容 |
| --- | --- |
| 资源管理器 | Win10 经典右键菜单、显示扩展名、显示隐藏文件、显示受保护系统文件、打开位置（此电脑 / 主文件夹 / 下载）、紧凑视图、复选框、最近使用的文件、快捷方式不加后缀、刷新图标缓存、重启资源管理器 |
| 任务栏与开始 | 对齐方式、搜索样式、任务视图、小组件按钮、禁用小组件（策略）、Copilot 按钮、关闭 Copilot（策略）、按钮合并方式、时钟显示秒、右键「结束任务」、开始菜单布局、推荐区最近项目 / 提示推荐 / 账户通知 |
| 外观 | 应用与 Windows 深浅色、透明效果、任务栏强调色、经典窗口护眼背景色（含记事本深色说明） |
| 隐私与通知 | 广告 ID、开始菜单 Web 搜索、云内容搜索、搜索要点、诊断数据（必需）、量身定制体验、反馈频率、活动历史、墨迹与键入个性化、Recall、锁屏广告、系统提示与建议、静默安装推广应用、安全中心通知（非关键 / 全部）、ms-gamingoverlay 弹窗 |
| 系统与电源 | 电源计划（平衡 / 高性能 / 卓越性能）、休眠、快速启动、开机磁盘检查（chkntfs）、VBS / 内存完整性（有风险 + 二次确认）、SmartScreen、应用后台运行（策略）、长路径、开关机详细状态、开机 NumLock |
| Windows 更新 | 延长暂停天数（FlightSettingsMaxPauseDays）、锁定功能更新版本（TargetReleaseVersion）、不含恶意软件删除工具、不含驱动、登录时不自动重启、关闭传递优化 P2P |
| 游戏与性能 | 硬件加速 GPU 计划、游戏模式、关闭鼠标加速（立即生效）、视觉效果最佳性能、菜单弹出速度、多媒体调度（MMCSS）优化 |
| Microsoft Defender | 安全中心入口、篡改防护说明、通过组策略临时关闭实时保护（有风险）、阻止潜在有害应用（PUA） |

每一项都会读取当前状态显示开关位置，可一键「还原为 Windows 默认值」，并在修改后提示是否需要重启资源管理器 / 注销 / 重启。

### 管理与工具
- **右键菜单管理**：列出菜单命令（shell）与外壳扩展（shellex），一键隐藏 / 恢复，系统基础项受保护。
- **启动项管理**：注册表 Run / RunOnce、启动文件夹、登录时触发的计划任务；禁用方式与任务管理器一致。
- **服务优化**：24 个常见可关闭服务，逐项说明影响，可改启动类型、应用建议、还原默认、撤销。
- **预装应用卸载**：Appx 列表、勾选常见预装、批量卸载，可选同时移除预配包；系统关键包置灰保护。
- **常用软件**：通过 winget 安装 / 卸载 27 款常用软件（微信、QQ、7-Zip、VS Code、Chrome、Edge、PotPlayer、Everything、Steam、VC++ 运行库等），自动检测是否已安装；没有 winget 时引导安装「应用安装程序」。
- **磁盘清理**：临时文件、Windows 更新缓存、回收站、缩略图缓存、传递优化缓存、错误报告、内存转储、浏览器缓存——先扫描显示可释放大小再清理。
- **网络工具**：刷新 DNS、重新获取 IP、重置 Winsock / TCP-IP、一键切换常用 DNS（阿里、腾讯、114、Cloudflare、Google）并测速、hosts 编辑 / 备份 / 还原 / 重置。
- **工具箱**：29 个系统工具入口（注册表、组策略、服务、设备管理器、磁盘管理、msconfig、计划任务、事件查看器、环境变量、上帝模式……）、17 个特殊文件夹（shell:startup、shell:sendto、AppData……）、浏览器强制深色网页指引。
- **操作历史**：可撤销的修改记录（撤销 / 批量撤销 / 回滚到此步之前）与操作日志。
- **设置**：主题与背景材质、对比清单与还原点偏好、导出 / 导入「我的配置」（JSON 方案）、检查更新（GitHub Releases）、关于与开源许可。

## 下载与使用

1. 前往 [Releases](https://github.com/yyw5005/win11-easyset/releases) 下载 `Win11EasySet-vX.Y.Z-win-x64.zip`，可用同目录的 `.sha256.txt` 校验完整性。
2. 解压后双击 `Win11EasySet.exe`。程序是单文件自包含版本，**无需安装 .NET**；启动时会请求管理员权限（修改系统设置所必需）。
3. 建议首次使用先点击右上角「创建还原点」，再从「系统概览 → 一键推荐优化」开始。

系统要求：Windows 11 23H2 / 24H2（x64）。Windows 10 可以运行，但部分 Win11 专属项目会显示「不适用」。

### 数据位置
| 内容 | 路径 |
| --- | --- |
| 注册表自动备份（.reg，双击可恢复） | `%LocalAppData%\Win11EasySet\backup\` |
| hosts 备份 | `%LocalAppData%\Win11EasySet\backup\hosts\` |
| 操作历史 | `%LocalAppData%\Win11EasySet\history.json` |
| 操作日志（按天） | `%LocalAppData%\Win11EasySet\logs\` |
| 导出的配置方案 | `%LocalAppData%\Win11EasySet\profiles\` |

## 从源码构建

```powershell
# 需要 .NET 8 SDK
dotnet build src/Win11EasySet/Win11EasySet.csproj -c Release
dotnet publish src/Win11EasySet/Win11EasySet.csproj -c Release -r win-x64 -o publish
```

在 Linux / macOS 上也可以编译（项目已设置 `EnableWindowsTargeting=true`），但只能在 Windows 上运行。推送到 `main` 会由 GitHub Actions 构建并上传产物；推送 `v*` 标签会自动发布 Release（附 zip 与 SHA256）。

应用图标由 `tools/make_icon.py`（Python + Pillow）生成。

## 风险提示

- 修改系统设置总有一定风险。请在操作前创建系统还原点，并阅读每一项的说明与风险标签。
- 标记为「有风险」的项目（关闭 VBS / 内存完整性、关闭 SmartScreen、关闭实时保护、隐藏全部安全通知、跳过开机磁盘检查等）会降低系统安全性或数据安全性，只建议在明确知道后果时使用，并及时还原。
- Windows 11 24H2 的 UCPD 会拒绝第三方程序修改少数键（如小组件按钮、默认应用）。本工具不会强行绕过，遇到时请按提示在系统设置中手动修改。
- 组策略类设置在家庭版上大多同样生效，但个别策略只在专业版 / 企业版有效。

## 免责声明

本工具修改的均为 Windows 公开的注册表键、组策略与系统命令，所有修改都会备份并可撤销。但因系统环境差异、第三方软件干扰或使用不当造成的任何数据丢失、系统故障或其它损失，作者与贡献者不承担任何责任。使用本软件即表示你已了解并接受上述风险。

本项目与 Microsoft 无关；Windows、Microsoft Defender 等为 Microsoft 公司的商标。

## 致谢

- 功能灵感来自开源笔记 [lhj1618GitHub/win-set](https://github.com/lhj1618GitHub/win-set)。本项目仅参考其中公开、通用的注册表与命令知识，所有代码、图标、文案均为原创。
- 界面基于 [WPF-UI](https://github.com/lepoco/wpfui)（MIT），MVVM 基于 [CommunityToolkit.Mvvm](https://github.com/CommunityToolkit/dotnet)（MIT）。
- 图标字体使用 Windows 自带的 Segoe Fluent Icons。

## 许可证

[MIT](LICENSE) © 2026 yyw5005
