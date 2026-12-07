# 一维PC工具箱 设计规范（v1.3）

本文件是界面的唯一规范。代码中的实现位置：

- 设计令牌（颜色、间距、圆角、字号、动效、焦点框）：`src/YiWeiPCToolbox/Themes/Tokens.xaml`
- 通用样式（卡片、标题、设置项卡片模板）：`src/YiWeiPCToolbox/Themes/Styles.xaml`
- 代码构建界面的工具与配色：`src/YiWeiPCToolbox/Views/UiKit.cs`（`UiKit`、`Palette`）

页面里不要随手写颜色、字号和间距，一律引用令牌或 WPF-UI 主题资源。

---

## 1. 定位与方向

- **产品类型**：Windows 桌面系统工具（调优、清理、检测、更新）。用户来是为了**快速看清状态、一键处理**，不是来欣赏界面。
- **风格**：Fluent 2 + 极简（Minimalism & Swiss Style）。清晰的层级、充足留白、高对比、网格对齐。
- **一句话原则**：**全局只有一种主题色（品牌蓝），层次靠表面与细边框，动效只用来回应操作。**

## 2. 颜色

### 2.1 全局单一主题色（v1.3 起）

整个程序只使用一种强调色：**品牌蓝 `#2563EB`**（取自程序图标）。

| 用途 | 规则 |
| --- | --- |
| 首页主视觉、页面标题图标块 | 品牌蓝实底（主视觉为 `#1D4ED8 → #2563EB` 同色系极轻渐变），上面放白字 |
| 主要按钮、开关、进度条、选中态、焦点框 | 品牌蓝（通过 WPF-UI 强调色统一设置，设置页可改为跟随系统强调色） |
| 导航图标 | 默认中性灰；**当前页实心 + 品牌蓝** |
| 分类图标块、列表首字母图标 | 品牌蓝 12% 不透明浅底 + 品牌蓝图标（所有分类同一种，不再一类一色） |
| 状态 | **只有状态才用语义色**：绿 `#16A34A` = 正常 / 成功，橙 `#D97706` = 警告，红 `#DC2626` = 危险 / 出错 |

禁止：一类一色的彩虹配色、紫色 / 薰衣草色渐变、装饰性光晕和大号背景图形。

### 2.2 对比度

- 正文与说明文字对比度 **≥ 4.5:1**；图标、边框等非文字元素 ≥ 3:1。
- 品牌蓝上的白字：`#FFFFFF` on `#2563EB` ≈ 5.2:1；次要白字使用 92% 不透明（约 4.6:1），不要再低。
- 不只靠颜色表达状态：风险、状态都同时有文字标签（如「有风险」「无法读取」）。

### 2.3 深浅色

- 跟随系统或手动切换。深色模式由 WPF-UI 自动生成更亮的强调色变体，保证文字可读。
- 层次靠「表面阶梯」：窗口背景（Mica）→ 卡片（`CardBackgroundFillColorDefaultBrush`）→ 卡片内控件。**不使用阴影**（深色下阴影看不见）。

## 3. 字体与字号

只使用系统自带字体（无需额外授权）：`Segoe UI Variable`（Win11），中文回退 `Microsoft YaHei UI`。

| 令牌 | 字号 | 用途 |
| --- | --- | --- |
| `FontCaption` | 12 | 说明、标签、时间（最小字号，不再使用 11） |
| `FontBody` | 14 | 正文、卡片标题 |
| `FontSubtitle` | 16 | 分组标题 |
| `FontTitle` | 20 | 关于页标题等 |
| `FontPageTitle` | 26 | 页面标题 |
| `FontDisplay` | 32 | 首页主视觉的大字 |

层级靠「字重 + 颜色」区分，而不是不断加大字号：标题 SemiBold；文字颜色分四级（主要 / 次要 / 第三级 / 禁用，对应 WPF-UI 的 `TextFillColor*Brush`）。

## 4. 间距、圆角、尺寸

- **间距基准 4px**：`Space1..7` = 4 / 8 / 12 / 16 / 24 / 32 / 48。
- 页面边距 `32,24,32,32`，内容最大宽度 1280，超宽屏居中。
- 卡片内边距 `16,12`（大卡片 `24,20`），卡片之间 8。分组标题上 24、下 8。
- **圆角**：控件 4、卡片 8、主视觉 / 大图标块 12；内层圆角不大于外层。
- **点击区域**：可点击元素不小于 24×24（图标按钮 32×32），首页主按钮高 44。
- 窗口最小 1000×680；窗口宽度小于 1100 时自动收起导航栏；首页卡片按宽度自动从 4 列变 3 列 / 1 列。
- 高 DPI：程序声明 Per-Monitor V2，所有尺寸都是与设备无关的像素。

## 5. 交互状态

| 状态 | 规则 |
| --- | --- |
| 悬停 | 可点击卡片只**加深边框为品牌蓝**，不上浮、不加阴影；交互态对比度高于静止态 |
| 按下 | 使用 WPF-UI 控件自带的按下效果 |
| 焦点 | 所有可操作元素都能用 Tab 聚焦，焦点框为 **2px 品牌蓝描边**（`BrandFocusVisual`）；可点击卡片支持 Enter / 空格 |
| 禁用 | 使用 WPF-UI 禁用色，并在旁边说明原因（如「需要 Windows 11」） |
| 加载 | 骨架屏（`Skeleton.CardList`），形状与最终内容一致，避免跳动 |
| 空状态 | `EmptyState`：图标 + 一句话 + 下一步该做什么 |
| 出错 | `EmptyState` 错误图标 + 原因 + 怎么解决（重试按钮或说明），不留死胡同 |
| 停止 / 取消 | 显示「已停止」和重新开始的提示，不留空白 |
| 长文本 | 单行截断加省略号，并用 ToolTip 显示完整内容 |

无障碍：只有图标的按钮必须有 `AutomationProperties.Name`（读屏软件读出）。

## 6. 动效

- 动效只用来**回应用户操作**或说明变化（打开、展开、确认），不做装饰。
- 时长：按下 100–160ms，悬停 / 小弹出 150ms，内容出现 150ms（只做透明度，不做位移），对话框 200–300ms。缓动一律 ease-out。
- v1.4 及以前：不做「每块卡片依次滑入」「滚动时淡入」这类效果；键盘高频操作不加动画。v1.5 起在「扫描 / 检测 / 测速」这类有过程的页面放开为下面的过程动效（只在用户点了开始之后播放，用来表达进度和结果）。
- **系统「动画效果」关闭时（`SystemParameters.ClientAreaAnimation = false`）所有动效直接显示最终状态**（`UiKit.MotionEnabled`）。

## 7. 图标

- 导航与分类：WPF-UI 自带的 Fluent System Icons（MIT）；其他位置：Windows 自带 Segoe Fluent Icons。
- **不使用表情符号当图标**；不使用任何第三方品牌图标或素材。
- 程序图标：原创蓝色圆角方块 + 白色显示器 + 「一」（`assets/icon.png`，`Assets/app.ico` 嵌入为程序图标与窗口 / 任务栏图标）。

## 8. 文案

- 全中文，技术词加中文说明（如「DNS（域名解析）」）。
- 使用中文标点：「」引号、，。：；省略号用「…」。数字与单位之间空一格（`10 MB`）。
- 按钮写清楚动作（「移入回收站」而不是「确定」）；会打开下一步的按钮以「…」结尾（「选择文件夹…」）。
- 错误信息说明原因 + 怎么解决。
- **数据真实**：读不到就显示「无法读取 / 不支持」，绝不填示例数字。

---

## 附录 A：生成依据

### ui-ux-pro-max-skill（MIT，nextlevelbuilder/ui-ux-pro-max-skill）

运行命令：

```
python3 src/ui-ux-pro-max/scripts/search.py "system utility toolbox desktop dashboard" --design-system -p "YiWeiPCToolbox"
python3 src/ui-ux-pro-max/scripts/search.py "<查询>" --stack wpf
```

设计系统输出（摘要）：

- 风格：**Minimalism & Swiss Style**——Clean, simple, spacious, functional, high contrast, grid-based；适合 dashboards / professional tools；无障碍要求：contrast-text-4.5、keyboard、visible-focus、reduced-motion。
- 颜色：Primary `#2563EB`、Secondary `#3B82F6`、Background `#F8FAFC`、Foreground `#1E293B`、Card `#FFFFFF`、Muted Foreground `#475569`、Border `#E2E8F0`、Destructive `#DC2626`、Ring `#2563EB`。（其中橙色 CTA `#EA580C` 未采用：v1.3 改为全局单一主题色，橙色只用于「警告」状态。）
- 关键效果：Subtle hover (200–250ms)、smooth transitions、clear type hierarchy。
- 交付检查：No emojis as icons；hover states 150–300ms；text contrast 4.5:1；visible focus；respect reduced motion。
- 字体建议 Inter：**未采用**（需要额外分发字体文件），改用系统自带的 Segoe UI Variable / 微软雅黑 UI。
- 页面模式「Hero + Features + CTA」是网页营销页模式，桌面程序只借用「首页主视觉 + 一个主要行动按钮」。

WPF 栈指南（`--stack wpf`）采用的条目：

- Use Resource Dictionaries（集中颜色、画刷、样式）→ `Tokens.xaml` / `Styles.xaml`
- Support keyboard navigation（所有功能可用键盘操作）→ 可点击卡片支持 Tab + Enter / 空格
- Set AutomationProperties（读屏名称）→ 图标按钮、键盘检测区、得分环
- Support high contrast / 不在页面里硬编码颜色 → 颜色全部走令牌与主题资源
- Avoid hardcoded sizes（用 * 和 Auto）、Use pack URIs for embedded resources
- 「dashboard density」「spacing typography tokens」两个查询**没有数据库匹配**，相应规则来自下面的参考资料。

### awesome-design-md（VoltAgent/awesome-design-md）

参考了 `design-md/linear.app/DESIGN.md`、`design-md/raycast/DESIGN.md`、`design-md/apple/DESIGN.md` 三份文件中的**通用原则**（未使用任何品牌名称、标志、字体或素材）：

- 单一强调色只用在主要操作、焦点和品牌位置（三份都强调「没有第二个品牌色」）。
- 层次靠「表面阶梯 + 1px 细边框」，不用阴影（Linear / Raycast）。
- 4px / 8px 间距基准，固定的间距阶梯；卡片圆角 8–12，不随意混用（Linear / Raycast）。
- 低密度、大留白、没有装饰性渐变和光晕（Apple / Linear）。

### 其他原则类资料（只读了 SKILL.md / README）

- **emilkowalski/skills**（`emil-design-eng`）：先问「该不该动」；高频操作不加动画；UI 动画 < 300ms；只用 ease-out；按下反馈 100–160ms。
- **Dammyjay93/interface-design**：文字四级层级；间距只用基准的倍数；深度策略「只选一种并坚持」（本程序选择「细边框 + 表面色」）；圆角成体系；深色模式靠边框不靠阴影。
- **anthropics/skills**（`frontend-design`）：克制，只在一处用力（首页主视觉）；不要每块卡片都加淡入和悬停动画；必须有可见焦点并尊重减少动态效果。
- **Leonxlnx/taste-skill**：不使用紫色 / 薰衣草色作为界面强调色或渐变；不做每块淡入。
- **Vercel Web Interface Guidelines**（vercel.com/design/guidelines）：可见焦点；点击区域 ≥ 24px；加载按钮保留原文字；危险操作需确认或可撤销；空 / 稀疏 / 密集 / 出错状态都要设计；不只靠颜色表达状态；图标按钮要有读屏名称；用「…」字符；数字与单位之间空格；错误信息要告诉用户怎么解决。

### v1.3 用户要求

「UI 我想要那种全局一种颜色的」：整个程序统一使用品牌蓝，取消 v1.2 的「每个分类一种颜色」。参考的只是国产电脑工具「全程一种主题色」的思路，**未复制任何其他软件的素材、图标、布局或文字**。


## v1.4 主窗口布局

- **顶部品牌区**：`HeaderBrush`（#1D4ED8 → #2563EB 横向渐变）与标题栏融为一体。第一行 44px：Logo + 名称 + 版本、居中搜索框、右侧菜单按钮与系统窗口按钮；第二行为模块按钮（白色 26px 图标 + 13px 文字，最小宽 92px，窄窗口 80px）。
- **模块按钮状态**：悬停白色 12% 底、按下 20%、选中 18% 底 + 底部 28×3 白色指示条；键盘焦点为品牌蓝焦点框。
- **二级导航**：宽 208px（窄窗口 176px），每项 40px 高、圆角 6；选中为品牌蓝 12% 浅底 + 左侧 3×16 蓝色指示条 + 蓝色加粗文字。
- **内容区**：页面切换 200ms 淡入 + 10px 上移（系统关闭动画时不播放），每次切换回到顶部。
- **状态栏**：30px 高，次要文字 12px，右侧为文字链接。
- **图标格子（ToolTileButton）**：卡片底 + 1px 细边框，悬停边框变品牌蓝。
- **自适应网格（AdaptiveGrid）**：按可用宽度决定列数（每列不小于 MinItemWidth），子项拉伸铺满整行。
- **网络页面**：所有联网请求必须有超时；失败显示原因 + 「重试」；单项失败只影响单项。
- 布局只参考常见电脑管家类软件的信息结构，图标、文案、配色、Logo 均为原创，不使用任何第三方素材。

## v1.5 过程动效组件（Controls/Motion.cs）

只用于「点击后有一段过程」的页面，用来表达进度和结果；静态浏览的页面不加。所有组件都检查 `Motion.Enabled`（即系统「动画效果」开关，`SystemParameters.ClientAreaAnimation`），关闭时直接显示最终状态、不转圈、不滚动数字。

| 组件 | 样子 | 用在哪里 |
|---|---|---|
| `ScanBadge` | 大圆形徽章：进度环 + 扫描中旋转光束 + 外圈波纹，结束后分数从当前值滚动到新值（≥90 品牌蓝、70–89 橙、<70 红） | 首页、一键体检、垃圾清理、C 盘瘦身、劫持检测、开机时间分析 |
| `Speedometer` | 240° 刻度弧 + 渐变进度弧 + 指针，刻度可换（网速 Mbps 对数刻度；磁盘 MB/s 0~7000） | 网络测速、磁盘测速 |
| `RadarScan` | 雷达扫描线 + 光点（光点只是装饰，不代表发现威胁；真正的威胁以红点表示） | 病毒查杀 |
| `StepMark` | 逐项状态：等待（灰点）→ 检测中（转圈）→ 完成（绿勾弹出）/ 警告（橙）/ 失败（红）/ 无法读取（灰问号） | 一键体检每一项、断网诊断链路、硬件信息每张卡片 |
| `Motion.CountUp` / `CountUpBytes` | 数字从 0 滚到实际值（约 900ms，ease-out） | 体检得分、可释放空间、磁盘测速结果 |
| `Motion.Rise` | 淡入 + 上移 8px，可错开 40–80ms | 结果列表逐项出现 |
| `Motion.Pop` | 0.6→1 倍弹出 | 打勾、键盘检测第一次按到的键 |

规则：
- 数字动画的终点永远是真实读数；读不到时不播放滚动，直接写「无法读取」。
- 过程动画（光束、雷达、转圈）在过程结束时必须停下，不能一直循环。
- 一屏最多一个「主动画」（徽章 / 仪表 / 雷达），其余只用打勾和淡入。
- 颜色仍然只用品牌蓝 + 状态色，不引入新的强调色。


## v1.5.1 视觉重做（字体 · 图标 · 令牌 · 版式模板）

### 字体
| 用途 | 字体 | 来源与许可 |
|---|---|---|
| 正文、按钮、列表、数字 | **HarmonyOS Sans SC**（Regular 400 / Medium 500） | 华为官方下载包，《HarmonyOS Sans Fonts License Agreement》允许随软件嵌入、捆绑、再分发**未修改**的字体文件；要求在软件中显著声明（设置 → 开源许可）、保留许可协议（`Assets/Fonts/HarmonyOS-Sans-LICENSE.txt`）、不得单独分发 |
| 页面大标题、首页主标题、标题栏品牌名 | **本机已装钉钉进步体时用它**，否则用 **得意黑 Smiley Sans** | 钉钉进步体法律声明禁止未经授权「上传、发布、转载」字体文件，**不能随程序分发**；得意黑是 SIL OFL 1.1，可随软件分发（`Assets/Fonts/SmileySans-OFL.txt`）。两者都是倾斜的标题字，只用于 ≥20px 的标题 |
| 回退 | Segoe UI Variable → Segoe UI → 微软雅黑 UI | 系统自带 |

- 运行时在 `Core/AppFonts.cs` 设为全局默认（TextBlock / TextElement / Window），并写入 `UiFont` / `DisplayFont` / `NumberFont` 资源；页面里引用字体一律用 `DynamicResource`。
- 主窗口 `TextOptions.TextFormattingMode=Display`、`ClearType`、`UseLayoutRounding`，避免中文发虚；≥20px 的标题单独用 `Ideal`。
- 字号阶梯只用 **12 / 13 / 14 / 16 / 20 / 28 / 36**；字重只用 Regular 与 SemiBold（落到 Medium 文件），不用 Bold（避免合成粗体）。

### 图标
- 功能图标（模块栏、二级导航、页面标题、图标块、统计块）统一用 **Fluent UI System Icons**（微软 MIT 开源，WPF-UI 已内置；`SymbolIcon`），线性 24px 规格、同一线宽，Win10 与 Win11 显示一致。
- 旧代码里的 Segoe 字形码经 `Core/FluentIcons.cs` 映射到同义的 Fluent 图标；没有映射的才用系统图标字体。按钮里的小图标仍可用 Segoe Fluent Icons。
- 图标块：浅品牌蓝底（12%）+ 品牌蓝线性图标，圆角 = 边长 × 0.28；页面标题图标块 52×52、圆角 16、图标 24（不再用实心蓝块）。

### 令牌补充
`FontBodySmall` 13、`FontPageTitle` 28、`FontDisplay` 36、`LineBody` 22、`LineCaption` 18、`ControlHeight` 32、`FormRowHeight` 40、`RadiusSmall` 6、`RadiusTile` 10。

### 四套版式模板（所有页面按其一组织）
1. **首页模板**（`DashboardPage`）：主视觉（徽章 + 大标题 + 胶囊按钮）→ 快捷入口行 → 待处理 → 实时指标。
2. **模块页模板**（`ToolPage` + `PageHeader`）：标题区（图标块 + 标题 + 一行副标题，超长省略并在悬停时显示全文）→ 操作条卡片（主按钮在左）→ 状态 / 结果区 → 说明文字。
3. **列表页模板**：统计卡片行（`Cols(4, Stat…)`）→ 操作条 → 搜索框 → 行卡片（左图标 34、中标题 + 一行说明、右操作按钮，行间距 6）。用于软件更新、启动项、服务、卸载等。
4. **卡片网格模板**（`UiKit.CardGrid` / `AdaptiveGrid`）：按宽度自动分列、铺满整行，不在右侧留空白；用于壁纸、装机必备、工具中心。

### 表单行
- 「标签 + 控件」横排统一用 `UiKit.FormField`：标签 13px 次要色，与控件垂直居中，间距 8px，控件最小高 32。不要再用空格对齐标签。

### 标题栏（v1.5.1）
- 品牌名（标题字体 15px）+ 版本号小胶囊（10px、白 14% 底、圆角 8），与搜索框之间至少 24px。
- 搜索框：自绘圆角胶囊（高 32、圆角 16），白 15% 底 + 白 20% 描边，白字白图标；聚焦时底色升到 30%、描边 70%；右侧淡色 `Ctrl+F` 提示；结果在下方弹出层显示，支持 ↑↓ 选择、回车打开、Esc 清空。
- 右上「菜单与设置」按钮与最小化 / 最大化 / 关闭同尺寸（44×44）、同悬停底色，图标为齿轮 12px。


## v1.8.0 精修（统一令牌、去掉「粗糙感」）

用户反馈「UI 太粗糙」。本版不改整体结构，逐项把散落的数值收回到令牌里，并修掉让界面显得不精致的细节。

### 字号（代码里用 `Fs`，XAML 里用 `Font*` 令牌）
| 代码常量 | XAML 令牌 | 字号 | 用途 |
|---|---|---|---|
| `Fs.Caption` | `FontCaption` | 12 | 说明、标签、时间（最小，不再出现 10 / 11） |
| `Fs.BodySmall` | `FontBodySmall` | 13 | 表单标签、副标题、次要正文 |
| `Fs.Body` | `FontBody` | 14 | 正文、卡片标题、列表行标题 |
| `Fs.Subtitle` | `FontSubtitle` | 16 | 分组标题、卡片里的重点值（原 15 / 18 统一到 16） |
| `Fs.Title` | `FontTitle` | 20 | 结果标题（原 22 统一到 20） |
| `Fs.Stat` | `FontStat` | 28 | 统计大数字（原 24 / 26 / 28 三种统一到 28） |
| `Fs.Display` | `FontDisplay` | 36 | 首页主视觉 / 清理结果大数字（原 40） |

- 行高：`UiKit.Text` 换行文字自动设行高（12 → 18、13 → 20、14 → 22，`BlockLineHeight`），单行文字不设，保证垂直居中。
- 单行截断的文字（`wrap: false`）超过 24 个字时自动带 ToolTip 显示全文。
- 静态检查结果：C# 页面里 `Text(…, 数字)` 与 `FontSize = 数字` 已全部换成 `Fs.*`（81 处）；XAML 里只剩标题栏版本胶囊 10 / 品牌名 15 / 首页主视觉 30 三处有意的特殊字号。

### 间距（`Sp.S1..S7` = 4 / 8 / 12 / 16 / 24 / 32 / 48）
- 不在 4/8 栅格上的值全部归位：行间距 6 → 8，卡片内边距 14,10 / 16,10 / 16,14 / 20,12 → 16,12，大卡片 20,16 → 24,16，图标与文字 6 / 10 / 14 → 8 / 12 / 16（共 57 处）。
- 不再用空格或全角空格对齐文字（`"  没有发现…"`、`"　　"`），改为 `UiKit.Gap()` 的 12px 间距；列表里的分隔用「 · 」。
- 结果单行（「驱动都是最新的」）统一用 `UiKit.ResultLine(图标, 颜色, 标题, 说明)`。

### 圆角与阴影
- 圆角体系：控件 6 → 图标块 10（`RadiusIconTile`，36px 图标块）→ 卡片 12 → 页面标题图标块 14（`RadiusHeaderTile`）→ 大块 16。图标块圆角统一 = 边长 × 0.28 取偶数（`UiKit.TileRadius`），以前同一页面里 8 / 10 / 12 混用。
- **含文字的卡片不加 DropShadowEffect**：WPF 的效果层会关闭 ClearType，在 125% / 150% 缩放下中文明显发虚。层次继续靠表面色 + 1px 描边；阴影只留给胶囊主按钮和悬停抬起的可点击卡片。
- **静态卡片不再有悬停变化**：以前所有卡片悬停都会加深边框，看起来能点其实点不了。现在只有 `UiKit.Clickable` / `HoverLift` 的卡片有悬停态（品牌蓝边框 + 抬起）。

### 按钮层级（`UiKit.Btn(…, BtnKind)`）
| 层级 | 外观 | 用在哪里 |
|---|---|---|
| `Primary` | 品牌蓝实底 | 每块区域最多一个：开始扫描、立即清理、安装 |
| `Secondary` | 卡片底 + 细边框 | 默认：刷新、导出、打开位置 |
| `Danger` | 红色实底 | 卸载、删除、结束进程、写盘（同时二次确认） |
| `Subtle` | 透明底，悬停才有底色 | 工具栏里的辅助操作 |
- 所有按钮最小高度 32、图标 14px；点击执行期间自动禁用，异常统一走 `Shell.ShowError`。

### 图标
- 设置项卡片（`TweakCardTemplate`）的图标改为 Fluent UI System Icons（`GlyphToIconConverter`），与代码页面一致；Win10 上不会因为缺 Segoe Fluent Icons 显示成方框。
- 搜索框图标统一为放大镜（以前是漏斗）。

### 空状态 / 加载 / 出错
- `EmptyState` 重做：64px 浅品牌蓝圆形底 + 28px Fluent 线性图标 + 标题 16 + 说明 13（最宽 420、居中、行高 20）；可用 `WithAction()` 在下面放「重试」等下一步按钮。
- 加载继续用 `Skeleton`；读不到的数据一律写「无法读取」（本版补了「最近使用时间无法读取」、悬浮窗「GPU 读取中…」等）。

### 深浅色与 DPI
- 颜色继续只用主题资源 + 品牌蓝 + 三个状态色；本版新增的页面没有写死前景色（任务栏预览里的示意桌面除外）。
- 卡片 `UseLayoutRounding=True`，配合主窗口 `TextFormattingMode=Display`，125% / 150% 下边框和文字不糊、不出现半像素线。
- 未在真机上截图验证（开发环境没有 Windows），以上为静态检查与编译验证。

### 任务栏透明页（v1.8.0 重做后的版式）
运行状态卡（图标 + 一句话 + 「恢复系统默认」）→ 只在有问题时出现的兼容提示 → 6 个效果卡片（自适应 3 列，带小预览条，选中 = 2px 品牌蓝边框）→ 颜色色板（圆形，选中 = 品牌蓝外圈，可键盘操作）+ 不透明度滑块 + 真实预览（示意桌面 + 模糊副本 + 实际颜色与透明度）→ 分状态规则（最大化 / 开始菜单）→ 保持频率与开机自启 → 系统透明效果开关。


## v1.9.0 液态玻璃（Liquid Glass）

用户要求「参考 Liquid Glass 设计系统，使用真实的玻璃折射、背景模糊、动态高光与细腻的交互动效，打造具有 Apple 原生美学、空间层次感和高级质感的现代 UI」。只借鉴公开 Liquid Glass 组件库（liquidglass.onemorethink.dev，React + WebGL2，MIT）的**视觉与交互理念**（玻璃材质、边缘折射、弹簧、选中项像透镜移动、开关旋钮鼓成玻璃、滑块拇指变宽透镜、对话框升起背景变暗、按钮组一体玻璃、静止不渲染），**没有使用它的代码、着色器或常量**，全部在 WPF 中原创实现。v1.8.0 的令牌（字号 12/13/14/16/20/28/36、4/8 间距、圆角 6/10/12/14、按钮四级）全部保留。

### 原则
1. **玻璃是材质，不是装饰**：大块玻璃只用在「需要层次」的地方——顶部模块透镜、二级导航透镜、首页主视觉、浮层（Toast、对话框、搜索结果）、分段按钮。普通卡片和列表行用轻量的「磨砂玻璃」画刷（两层），不放着色器。
2. **文字永远清晰**：文字不放进任何带 Effect 的元素（玻璃层与文字是兄弟元素，`GlassSurface` 先放玻璃层再放内容）；正文所在的玻璃底不透明度下限：浅色 78%、深色 72%；内容区氛围层底色约 94% 不透明。
3. **静止零开销**：没有常驻动画；弹簧停稳即退订帧事件；玻璃只在布局变化时重新对齐；氛围层快照只在尺寸 / 主题变化时重渲。
4. **能退就退**：不支持就退回，不崩溃、不黑屏（见「退回规则」）。

### 层次（从下到上）
| 层 | 内容 | 实现 |
|---|---|---|
| 系统背景 | Win11 云母 / 亚克力；Win10 亚克力模糊 | `Core/GlassBackdrop.cs` |
| 氛围层 | 顶部品牌蓝色带 + 内容区底色 + 3 块同色系大色斑 | `MainWindow.xaml` 的 `Ambience`，画刷 `Ambience*` |
| 卡片（磨砂玻璃） | `GlassCardFill` + `GlassCardStroke`（1px 渐变描边） | `CardBorder` 样式、`ToolTileButton` |
| 玻璃表面 | 外阴影 → 折射（着色器）或 XAML 多层 → 指针高光 → 1px 渐变描边 → 内容 | `Controls/Glass/GlassSurface.cs` |
| 浮层 | Toast、对话框、搜索结果：高不透明度磨砂（92–96%）+ 浮层阴影 | `GlassFlyoutFill`、`ContentDialogBackground` |

### 玻璃种类（`GlassKind`）
| 种类 | 底色（浅 / 深） | 用途 |
|---|---|---|
| `Clear` 清透 | 白 35% / 白 16% | 透镜、分段按钮、叠在磨砂上的小卡 |
| `Frosted` 磨砂 | 白 79% / #1A2232 74% | 放正文的大块：首页主视觉、Toast |
| `OnBrand` 品牌色上的白玻璃 | 白 18% | 顶部色带里的模块透镜 |

### 新增令牌（`Themes/Glass.xaml`，运行时由 `GlassFx.Apply()` 按深浅色整体替换）
- 圆角：`GlassRadiusControl` 6、`GlassRadiusCard` 12、`GlassRadiusFloating` 16、`GlassRadiusHero` 20（与 v1.8 体系一致，只是给玻璃起了名字）。
- 文字底线：`GlassTextFloorLight` 0.78、`GlassTextFloorDark` 0.72。
- 画刷：`GlassCardFill`、`GlassCardStroke`、`GlassTintClear / Frosted / OnBrand`、`GlassSheenBrush`（顶部光泽，上半部白 45% → 0）、`GlassRimBrush`（1px 描边：左上白 100% → 中间 40% → 右下 65%）、`GlassEdgeBrush`（XAML 方案的边缘「透镜」带）、`GlassFlyoutFill`、`GlassControlFill / Stroke`、`GlassTrackOff`、`GlassKnobBrush / Rim`、`GlassLensFill`、`GlassCapBrush`、`GlassSidebarFill`、`AmbienceContentBase / Header / Blob1–3`。
- 阴影：`GlassShadowColor`（浅色 #1E3A8A、深色黑）、`GlassShadowOpacity`（0.16 / 0.42）；卡片级 18px 模糊 4px 下移，浮层级 36px 模糊 10px 下移。阴影是单独一块被挖空中间的底板，透过半透明玻璃看不到。
- 简洁模式下：`GlassCardFill / Stroke` 指回 WPF-UI 卡片画刷，`GlassCapBrush` 透明，透镜隐藏，开关 / 复选框 / 滑块回到 WPF-UI 默认样式。

### 折射着色器（`Effects/GlassRefraction.fx`，ps_3_0）
- 输入：一张对齐到玻璃位置的「氛围层快照」（半分辨率位图，`GlassFx.Snapshot`），不是实时 VisualBrush。
- 计算：圆角矩形有符号距离场 → 边缘带（宽度随尺寸 6–22）里沿法线向内取样（边缘位移折射）+ 中心放大（磨砂 1.5%、清透 5%）+ 边缘色散（R/B 通道错开约 1.4px）→ 叠玻璃底色（边缘处变薄 55%，「中间磨砂、边缘清透」）→ 朝光（左上）一侧边缘亮、对侧弱反光 → 顶部光泽 → 1px 抗锯齿裁形。
- 编译：CI 在 Windows 构建机上用 Windows SDK 的 `fxc /T ps_3_0 /E main /O3`，产物 `GlassRefraction.ps` 作为资源嵌入（不入库，构建时校验已嵌入）。本地非 Windows 构建没有 .ps，运行时自动走 XAML 方案。
- 运行时：`ShaderRenderMode.HardwareOnly`；`RenderCapability.Tier < 2`、不支持 ps_3_0、远程桌面、`InvalidPixelShaderEncountered` 时全部改用 XAML 方案。

### 动效（`Controls/Glass/Spring.cs`、`GlassInteraction.cs`、`GlassControls.cs`、`GlassLens.cs`）
| 交互 | 动效 | 参数 |
|---|---|---|
| 按下按钮 / 模块 / 导航项 / 格子 | 弹簧缩小到 1 − 5/高度（0.94–0.985），松开回弹 | ζ 0.5，周期 0.28s |
| 可点击卡片悬停 | 上移 2px | ζ 0.6，周期 0.3s |
| 选中项切换 | 玻璃透镜滑到新位置；前进边周期 0.26s、后随边 0.42s，移动中拉长 | ζ 0.62 |
| 开关 | 旋钮横穿时变宽 1.42×、高 1.14×、实心底透明到 18%（透镜），到位回收 | 位置 ζ 0.52 / 0.34s；鼓起 ζ 0.48 / 0.26s |
| 复选框 | 对勾 0.4 → 1 弹出；按下方框 0.86 再回弹 | ζ 0.45 / 0.42 |
| 滑块 | 拇指按住时宽 1.75×、高 1.3×、实心底透明到 15% | ζ 0.5 |
| 对话框 | 从下 32px、0.92 倍升起，略超过再停稳；背后压暗（浅色 #590F172A、深色 #8C000000） | `SpringEase` ζ 0.6，600ms |
| Toast | 窗口底部居中，从下 40px、0.9 倍弹起；落下 24px 淡出 | ζ 0.58，600ms；落下 220ms |
| 页面切换 | 淡入 + 上移 12px + 0.985 → 1 | ζ 0.86，420ms |
| 指针高光 | 鼠标处径向渐变（浅色白 40%、深色白 18% → 0），半径约为元素尺寸一半（48–220） | 进入 160ms 淡入，离开 260ms 淡出 |
- 一屏最多一个「主动画」的规则不变；动效只回应操作。
- 系统「动画效果」关闭 → `GlassFx.MotionOn = false`：所有弹簧直接到终点，没有指针高光，玻璃为静态。

### 退回规则
| 条件 | 窗口背景 | 折射 | 动效 |
|---|---|---|---|
| 设置 → 界面效果 = 简洁 | 与 v1.8 相同 | 无 | 无 |
| 高对比度 | 不透明 | 无（简洁外观） | 无 |
| 系统「透明效果」关闭 / 节能模式 / 远程桌面 / 软件渲染 / 背景材质选「无」 | 不透明（氛围层铺满） | 远程 / 软件渲染时 XAML；其他情况着色器照常 | 照常 |
| 显卡不支持 ps_3_0 / 着色器出错 | 照常 | XAML 方案 | 照常 |
| 系统「动画效果」关闭 | 照常 | 照常 | 静态 |
设置页「界面效果」下面一行会如实显示当前的窗口背景和折射方式。

### 组件
- `GlassSurface`：玻璃表面（Kind / CornerRadius / Elevation / PointerGlow / Refraction）。
- `GlassLens`：选中透镜（四条边各一个弹簧）。
- `GlassSegmented`：一体玻璃分段选择器 / 操作按钮组（选择模式透镜跟随选中项，操作模式透镜跟随鼠标）。
- 玻璃开关（`GlassToggleSwitch`）、玻璃复选框（`GlassCheckBox`）、玻璃滑块（`GlassSlider`，只做了横向）：液态玻璃模式下注册为隐式样式，全程序生效。
- WPF-UI 按钮：在原样式基础上加按压弹簧；次要按钮底色换成半透明玻璃（`ButtonBackground*`）；主要 / 危险按钮保持实底（白字对比度）。

### 未在真机验证
开发环境没有 Windows，以上全部来自代码与编译（本地 0 错 0 警，CI 上 fxc 编译着色器通过）。示意图 `v190-preview-light/dark.png` 是 HTML/CSS 模拟，不是真机截图。


## v1.10.0 交互规范

参考主流电脑管理软件与系统设置的交互模式（只学模式，不用素材 / 代码），全文与逐条状态见仓库外的设计记录；落到代码里的部分：
- **修好就消失**：问题项修复成功后淡出 + 收起高度（`UiKit.RemoveAnimated`），计数 / 角标同步减少；需重启的改为「已修复，重启后生效」；失败的保留、标红写原因、按钮变「重试」；全部处理完显示空状态与下一步建议。
- **共享计数**：`Core/IssueCounts.cs`，角标、页面统计、首页只从这里读，执行操作的服务写回。
- **按钮反馈**：`UiKit.Btn` 执行超过 150ms 显示转圈并禁用。
- **可撤销提示**：可撤销操作完成后 Toast 带「撤销」。
- **全局**（`Views/InteractionKit.cs`）：悬停提示 500ms；嵌套滚动到头后交给外层；Tab 进入文本框全选。切页保留滚动位置（`MainWindow` 记忆）。
- **角标**：`Controls/CountBadge.cs`（高 16、最小宽 16、10.5 半粗、1.5px 描边、`BadgeFill` 浅 #E5484D / 深 #F2555A、99+、0 隐藏、弹簧轻弹）。
- **标题栏**：四个按钮自绘，46×44，10×10 线条图标，齿轮为矢量路径（`GearGeometry`）。
- **透镜对齐**：`GlassLens` 只按布局偏移（不含 RenderTransform）计算并按设备像素取整；停稳、窗口状态、DPI 变化时重贴。品牌色带上的透镜不加阴影。
- **按系统版本置灰**：不可用的选项置灰并写明原因（任务栏透明 `TaskbarCompat`）。
