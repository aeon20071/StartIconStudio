# 开始菜单图标工作室（StartIconStudio）

一个用 **WinUI 3（Windows App SDK 1.8）+ C# / .NET 8** 写的开始菜单管理工具：把开始菜单里桌面程序的图标换掉、名字改掉、生成 Windows 推荐尺寸的多尺寸 `.ico`，顺手清理重复与卸载残留快捷方式，并支持整套**图标包一键替换**。

界面按 [设计 Windows 应用](https://learn.microsoft.com/zh-cn/windows/apps/design/) 与 WinUI 3 设计规范实现：Mica 材质、NavigationView 导航、Fluent 主题令牌、SelectorBar 分段筛选、ContentDialog 确认、Composition 实现的缓动动画、深色/浅色/跟随系统，全应用统一使用内嵌的 **HarmonyOS Sans SC** 字体（12/16 · 14/20 · 20/28 · 28/36 四档字阶）。

---

## 快速开始

不想编译的话，直接到 [Releases](https://github.com/aeon20071/StartIconStudio/releases) 下载 `StartIconStudio-<版本>-win-x64.zip`，解压后双击 `StartIconStudio.exe` 即可（自包含运行时，不需要装 .NET）。

双击仓库根目录的 **「开始菜单图标工作室.lnk」** 就能启动，不用进 `App\` 找 exe。

> 刚克隆下来时没有 `App\` 和这个 `.lnk`（都在 `.gitignore` 里），先构建一次：
> `pwsh -NoProfile -File .\tools\build.ps1`（需要 .NET 8 SDK），脚本会发布到 `App\` 并生成根目录快捷方式。

- 启动时会请求管理员权限（UAC）。要改「所有用户」开始菜单条目必须有管理员权限，与其每次手动右键「以管理员身份运行」，不如启动时一次到位。
- `App\` —— 自包含运行时（含 .NET 与 Windows App SDK，换机器直接拷走就能跑）
- 窗口尺寸按当前显示器工作区自动选一个够大的默认值，并记住上次的大小与最大化状态

## 功能

| 能力 | 说明 |
| --- | --- |
| 扫描开始菜单 | 当前用户 + 所有用户的 `.lnk`，实测 224 项（隐藏卸载/帮助类条目后显示 204 项） |
| 替换图标 | 支持 PNG / ICO / SVG / JPG / BMP / GIF / WebP，自动生成 **16/20/24/32/40/48/64/96/128/256** 十种尺寸的 `.ico` |
| 在线查找图标 | 八个源直接在应用里出结果：App Store 真实应用大图（macOS/iPad/iPhone 三个商店）、macOSicons（需填免费 Key）、VectorLogoZone、Svgl、SVG Logos、LobeHub Icons、Dashboard Icons、selfh.st，Iconify 只在一屏凑不满时补位。可在下拉框切换单个源，点一下就能换；中文名会自动翻成英文关键词（微信→wechat、剪映→capcut…）；图标统一裁掉多余留白，列表里大小一致 |
| 在线图标页 | 「在线图标」一页搞定找图 + 换图：左边搜图标，右边搜应用，各选一个点「替换图标」即可，不用先进编辑器；图标同样自动裁剪、自动去重、渐进加载 |
| AI 制图 | 设置页可配多个制图服务（OpenAI 官方、硅基流动、任意 OpenAI 兼容接口、Stability AI、本机 Stable Diffusion WebUI），每家独立存地址 / Key / 模型；「AI 制图」页按已配好的服务选模型、选风格（Fluent 2 / Material You / One UI / Liquid Glass / macOS / 霓虹 / 极简），对选中应用或全部应用重画图标并直接落到开始菜单 |
| 修改名称 | 就地重命名 `.lnk` 文件名，开始菜单立即显示新名字 |
| 图标包一键替换 | 选一个文件夹或 `.zip`，按 `pack.json` 规则或文件名自动匹配，一次换一整套 |
| 整理 | 自动找出不同位置重复的快捷方式与卸载残留入口，可逐条删除或一键清理（进回收站，可还原） |
| 真实像素预览 | 编辑器里按实际像素绘制 16/24/32/48/64 与 256（50%）效果，避免小尺寸糊成一团 |
| 内容安全区 | 可按原图比例居中适配或铺满画布，控制图标在系统网格里的留白 |
| 备份与还原 | 每次修改前备份原始 `.lnk` 字节，支持逐条还原 / 全部还原，并清理生成的图标文件 |
| 图标工坊 | 独立的图片 → 多尺寸 `.ico` 转换器，可勾选尺寸后导出 |
| 自定义数据目录 | 设置页可把图标 / 备份 / 记录整体迁到任意位置，留空恢复默认；路径可直接粘贴 |
| 命令行 | `--list` / `--apply` / `--revert` / `--pack`，便于批量处理与脚本化 |
| 单实例 | 重复启动只把已有窗口唤到前台 |

## 为什么只支持桌面程序（.lnk）

| 类型 | 能否原地替换 | 说明 |
| --- | --- | --- |
| 桌面 / Win32 / x86 / x64 程序 | 能 | 用 `IShellLink` + `IPersistFile` **就地改写原 `.lnk`**：改名 = 改文件名，换图标 = `SetIconLocation` 指向生成的 `.ico`。开始菜单仍是原来那一项，不会多出重复项 |
| 应用商店 / MSIX / UWP（AUMID） | 不能 | 图标与名称写在受包签名保护的清单里，位于 `C:\Program Files\WindowsApps`（TrustedInstaller 所有权 + 签名）。第三方程序无法原地改写；原条目也删不掉，只能额外建一个代理快捷方式，结果是**开始菜单出现同名两项** |

按使用要求（“不要出现重复两项，解决不了就不要显示”），本工具**不列出**应用商店 / MSIX / AUMID 条目，只管理桌面程序，因此列表里任何一个图标与名称的替换都是原地生效、不会产生重复。

## 图标包格式

图标包 = 一个文件夹（也可以直接打包成 `.zip`），里面放图片，根目录可选一个 `pack.json`：

```
我的图标包\
├── pack.json      # 可选
├── wechat.png
├── adobe.svg
└── code.png
```

```json
{
  "name": "我的图标包",
  "contentScale": 0.95,
  "sizes": [16, 20, 24, 32, 40, 48, 64, 96, 128, 256],
  "icons": [
    { "name": "微信", "file": "wechat.png" },
    { "name": "Adobe *", "file": "adobe.svg" },
    { "target": "WeChat.exe", "file": "wechat.png" },
    { "target": "C:\\Program Files\\App\\App.exe", "file": "code.png" }
  ]
}
```

匹配规则：

- `name` —— 匹配当前显示名或原始名，支持 `*` 与 `?` 通配（`Adobe *` 命中所有以 “Adobe ” 开头的条目）。
- `target` —— 可写完整路径，也可只写 exe 文件名；同一条规则里 `name` 与 `target` 同时存在时两者都要匹配。
- `folder` —— 可选，用于区分开始菜单里同名的多个条目（填所在文件夹名）。
- 一个应用只取第一条命中的规则；没被任何图片命中的条目保持原样。
- **没有 `pack.json` 时按文件名自动匹配**：`微信.png` 对应名为「微信」的条目，`WeChat.exe.png` 或 `WeChat.png` 对应目标为 `WeChat.exe` 的条目。

替换走的是和单条编辑完全相同的流程：每个快捷方式先备份，随时可在「备份与还原」里撤回；名称保持不变。

## 整理

「整理」页自动扫描当前用户与所有用户开始菜单下的全部 `.lnk`，给出两类可清理项：

- **重复快捷方式** —— 按 `目标 + 参数` 分组，同一程序出现多份时保留路径最短的一项，其余列为可删。文档类目标（`.txt` / `.chm` / `.pdf` / `.url` / `.md` 等）视为说明文件，不算重复。
- **卸载入口** —— 名称或目标 exe 命中 `卸载 / uninstall / unins / unwise / remove program / 添加或删除程序` 的条目，平时用不到，需要卸载时从「设置 → 应用」也能进。

删除前必须过一次醒目确认（红色警示 + 危险按钮 + 完整文件清单），删除走 `SHFileOperation` 进**回收站**，可直接还原；正在被自定义记录引用的快捷方式会被跳过并提示，避免破坏还原链。程序本体不受影响。

## 在线查找图标

两个入口，用的是同一套搜索、取图、裁剪和去重逻辑：

- **编辑条目里的「在线查找图标」**：面板会先用目标 exe 名自动搜一次（例如 `chrome.exe` → `chrome`），没命中就换「发行方」「显示名」再试，并且会提示“已自动改用哪个关键词”。
- **左侧导航的「在线图标」页**：左边搜图标、右边搜应用，两边各点一个再点「替换图标」，直接在页内完成替换；右侧只列桌面程序（`.lnk`），商店条目本来就不在可替换范围内。

- **八个图标源，都能在应用里直接出结果**（搜索框右侧下拉框可切换，默认「全部来源」）：

  | 源 | 规模 | 特点 | 需要配置 |
  | --- | --- | --- | --- |
  | App Store 应用图标 | 真实上架应用 1024px PNG | 就是那个软件的商店大图；macOS / iPad / iPhone 三个商店一起搜，国产软件也有 | — |
  | macOSicons | 25000+ macOS 应用图标，高质量 PNG | 手绘/重制风格的整套图标，找“好看版”最好用 | 设置里填 API Key |
  | VectorLogoZone | 约 1700 个方形品牌标志 SVG | 官方矢量 logo，大厂齐全、线条干净 | — |
  | Svgl | 约 680 个精选品牌 SVG | 手工挑选的品牌标志，彩色版质量很高 | — |
  | SVG Logos | 约 500 个方形品牌标志 SVG | 全球大厂全套，只取 `*-icon` 方图，不收横版字标 | — |
  | LobeHub Icons | 约 1000 个 AI/科技品牌 SVG | AI 与新锐软件覆盖最好，优先取彩色版 | — |
  | Dashboard Icons | 约 4000 个应用/服务 SVG | 真实应用彩色 logo，国内外桌面软件基本都有 | — |
  | selfh.st 图标库 | 约 7700 个应用 SVG | 应用覆盖最全，含大量国内软件与自托管服务 | — |
  | Iconify | 200+ 开源图标集 | 单色/线稿矢量，只在上面几源凑不满一屏时补位 | — |

- **搜索词会自动清洗和翻译**：`Adobe Photoshop 2026 (x64).exe` 会清成 `adobe photoshop`；中文名会补上英文关键词再搜（微信→wechat、钉钉→dingtalk、剪映→capcut、PS→photoshop、CAD→autocad…共 90 多条），所以直接搜中文也能出结果。
- **macOSicons 要填 Key**：设置 → 在线图标 → 「macOSicons API Key」，去 [开发者面板](https://macosicons.com/zh/developers/dashboard) 登录后复制 `x-api-key` 粘上，点「保存」或先「测试连接」。不填这个 Key 时该源不会出现在下拉框里，其余源照常能用。官方免费额度是 50 次/月，所以本应用对同一个关键词的结果落盘缓存 7 天，并且每天最多真正请求 6 次，额度用完后只吃缓存并在面板顶部提示。
- **用多少、还剩多少都看得见**：设置页那张卡片直接写「今天 X / 6 次，本月 Y / 50 次，还剩 Z 次」；「测试连接」后面标了「消耗 1 次」，点之前还会弹窗确认，免得手滑把免费额度试掉。旁边还有一个「在在线查找里使用 macOSicons」开关，关掉后这个源不参与搜索、也不消耗额度，其余源照常。
- **「全部来源」怎么合并**：各源并行搜索，按名次交错排列（每个源都能进第一屏）；同名条目只留一条，优先 App Store 的真实大图，其次 macOSicons、VectorLogoZone、Svgl、SVG Logos、LobeHub、Dashboard、selfh.st，最后 Iconify。
- **名字只按单词匹配**：不会再出现搜 `chrome` 冒出 “Whatsapp Monochrome”、搜 `cad` 冒出 “Mercado” 这种子串误命中。
- **取图与缓存**：Iconify 走 `/prefix.json?icons=a,b,c` 批量取；其余源并发 8 张直接取 CDN 文件。取回来的内容按「图标 + 尺寸」缓存在内存，同一批不重复下载。
- **统一裁剪**：每个图标先按不透明像素的包围盒裁掉四周多余留白，再让内容占画布 92%、四周留一样的边距。原始图标里留白多少不一样，进列表和落到开始菜单后都是同样大小、同样留白（`ImagePipeline.NormalizeContent`，缩略图与最终 ICO 用同一套规则）。
- **网格对齐**：瓦片宽度按可用宽度均分（列数取整），内容从左边第一列开始排，右边留出约 20 px 给滚动条，最后一列的图标名不会被压在滚动条上；图标和文字都在各自的瓦片里居中。
- **图标清单**：几个仓库源的几千个文件名只下载一次（落盘 `cache\index\{源}.json`，7 天过期后后台静默刷新）。优先走 GitHub API 的“子目录树”（约 2 个请求、1~2 秒）；匿名额度被限流时自动切到 ungh.cc 的免 token 文件清单，所以不会因为 403 就整源消失。
- **jsDelivr 多镜像**：`cdn.jsdelivr.net` 在国内网络会被重置（图标看起来“很少”其实全挂在这里），所以取图按 fastly → gcore → testingcf → jsd.onmicrosoft.cn → cdn.jsdelivr.net → raw 的顺序轮询，并记住上次成功的镜像。
- **渐进显示**：命中的条目按顺序先摆上屏（每格显示进度圈），缩略图每 12 张一批补进来，不用等所有图都下完。
- **去重**：先按名字（`chrome-fill` / `Chrome Fill` 视为同名）去重，再按渲染出的像素哈希去重，一屏不出现“长得一样”的两项；渲染结果是空白的（个别 SVG 用了 Skia 不支持的写法）直接不显示，不留空方块。
- **单色可换色**：原色 / 白色 / 黑色 / 冰蓝 / 暖橙；单色图标的 `currentColor` 在本地替换，缩略图按当前主题正文色渲染，深色主题下也看得清。
- **igoutu.cn**：这个站没有可用的开放接口（实测一律 403/404/405），所以做成「在网站中搜索」——在「粘贴链接」面板里有按钮把当前关键词带过去打开站点；看中的图复制图片地址，回到面板粘上就能拉进来替换。
- 系统代理自动生效（读 `HTTPS_PROXY`，再读 Internet 选项里的注册表设置），公司/校园网走代理也能用。

## AI 制图

「AI 制图」是可选功能：不配任何服务也能正常用其它页面，配好了就多一条“从零画一套风格统一图标”的路子。

1. **配置服务**：设置 → AI 制图 → 选服务商，填接口地址 / API Key / 模型，点「保存」。每家的配置分开存，切换服务商不会互相覆盖；「测试连接」只探一次可用性接口，不消耗生成额度（Stable Diffusion WebUI 走 `/sdapi/v1/options`，Stability 走 `/v1/user/account`，其余走 `/models`）。

   | 服务商 | 协议 | 说明 |
   | --- | --- | --- |
   | OpenAI 官方 | OpenAI 兼容 | `gpt-image-1` / `dall-e-3` |
   | 硅基流动 SiliconFlow | OpenAI 兼容 | `Kwai-Kolors/Kolors`、`Qwen/Qwen-Image`、`stabilityai/stable-diffusion-3-5-large` |
   | 自定义兼容接口 | OpenAI 兼容 | 任何给出 `{base}/images/generations` 的服务（中转站、自建网关） |
   | Stability AI | Stability 原生 | `core` / `sd3`，走 `v2beta/stable-image/generate` |
   | 本机 Stable Diffusion | WebUI API | 默认 `http://127.0.0.1:7860`，不需要 Key，需要 WebUI 带 `--api` 启动 |

2. **挑风格**：Fluent 2、Material You、One UI、Liquid Glass、macOS、霓虹、极简，每种都有自己的配色和提示词，提示词里固定要求“单个主体、居中、四周留 10% 边距、32 px 下仍可辨识、不要文字”。
3. **挑应用**：左边列表支持多选和搜索，「全选 / 清空」一次点完；右边是这一轮的结果，瓦片底色用该风格的代表色渐变，所以这一页的图标是彩色的，跟别的页面区分开。
4. **生成并落地**：点「生成选中」或「生成全部」。每张图画完先按内容包围盒裁剪、统一留白，再走和手动替换完全相同的 ICO 生成与备份流程，直接写进开始菜单；不满意可以到「备份与还原」撤回。批量生成前会弹窗确认可能产生的费用，过程中可随时「停止」。

## GitHub Actions

`.github/workflows/build.yml`：

- 推 `main` / 开 PR：只构建 + 上传工件（zip 保留 14 天），用来先看结果。
- 推 `v*` 标签：构建完成后自动 `gh release create`，把 `StartIconStudio-<版本>-win-x64.zip` 和 SHA256 一起发到 Release。

```powershell
git tag v1.1.0
git push origin v1.1.0     # 触发流水线，产出 Release
```

## 数据与安全

默认写入用户目录，删除即完全还原，也可以在设置页整体迁走：

```
%LOCALAPPDATA%\StartIconStudio\
├── settings.json   # 设置（主题、数据目录、窗口尺寸、上次的图标包、macOSicons Key…）
├── state.json      # 自定义记录（原名、原图标、当前路径、备份路径）
├── icons\          # 生成的 .ico
├── backups\        # 原始 .lnk 字节备份
├── cache\          # 图标解析缓存、在线源清单与 macOSicons 结果缓存（可在设置里清空）
└── error.log       # 诊断日志（含 PERF 启动耗时）
```

设置数据目录后，只有 `settings.json` 和 `error.log` 留在上面这个引导目录，其余数据全部位于新位置；迁移是一次移动（旧位置不保留副本），被其它程序占用的文件会留在原处。

## 使用

1. 双击根目录的 `开始菜单图标工作室.lnk`，UAC 确认后启动（首次扫描约 3–9 秒，之后走缓存约 2–3 秒）。
2. 在「应用」页用搜索框或「全部 / 当前用户 / 所有用户 / 已自定义」定位程序 → 点「编辑」。
3. 填新名称、选一张图（或只改其中一项）→「应用」。已自定义的条目会在对话框里多出「还原为系统默认」。
4. 想反悔：「备份与还原」页 →「还原」，或一次「全部还原」。

### 命令行

```powershell
# 列出所有条目（* 表示已自定义）
App\StartIconStudio.exe --list

# 换图标 + 改名（--match 支持 .lnk 完整路径或唯一名称）
App\StartIconStudio.exe --apply --match "C:\Users\me\AppData\Roaming\Microsoft\Windows\Start Menu\Programs\Foo.lnk" `
    --icon "D:\art\foo.png" --name "Foo 图标版" --scale 0.9 --sizes 16,24,32,48,64,256

# 还原
App\StartIconStudio.exe --revert --match "C:\Users\me\AppData\Roaming\Microsoft\Windows\Start Menu\Programs\Foo 图标版.lnk"

# 图标包：先干跑看命中，再真正替换
App\StartIconStudio.exe --pack "D:\Icons\MyPack" --dry-run
App\StartIconStudio.exe --pack "D:\Icons\MyPack.zip"
```

退出码：`0` 成功，`1` 失败，`2` 未找到条目 / 图标包路径无效，`3` 需要管理员权限。

程序清单里声明了 `requireAdministrator`，所以在普通终端里执行上面这些命令也会先弹 UAC；批量处理建议直接在“以管理员身份运行”的终端里跑。

## 构建

需要 .NET SDK 8（或更高）与 Windows 10 1809+ 的 x64 环境：

```powershell
cd X:\Coder\C#\StartIconStudio
dotnet build src\StartIconStudio\StartIconStudio.csproj -c Debug
# 发布自包含版本到 App\ 并刷新根目录快捷方式
pwsh tools\build.ps1
```

依赖：`Microsoft.WindowsAppSDK 1.8`、`SkiaSharp`（PNG 编解码）、`Svg.Skia`（SVG 光栅化）。
缩放与 `.ico` 编解码（面积平均下采样、双线性放大、多帧 PNG/DIB 读写）为自行实现，避免第三方库在 alpha 预乘上的歧义。

字体：`Assets\Fonts\HarmonyOS_Sans_SC_{Regular,Medium,Bold,Light}.ttf`（HarmonyOS Sans，许可见同目录 `HarmonyOS_Sans_LICENSE.txt`）。
非打包 WinUI 应用里通过 `ms-appx:///Assets/Fonts/...#HarmonyOS Sans SC` 引用，并在 `Styles\Theme.xaml` 的 ThemeDictionaries 里覆盖 `ContentControlThemeFontFamily`，所以按钮、输入框、下拉框、导航等控件一并换字体。

## 项目结构

```
src\StartIconStudio\
├── App.xaml(.cs)              启动、主题、CLI 分发、单实例、诊断日志
├── MainWindow.xaml(.cs)       Mica、自绘标题栏、NavigationView、自适应窗口尺寸
├── app.manifest               requireAdministrator（启动即提权）
├── Styles\Theme.xaml          字体、间距、文字/卡片/胶囊/搜索框/危险按钮样式
├── Assets\Fonts\              HarmonyOS Sans SC（内嵌字体）
├── Helpers\                   Fluent 动画、转换器、BitmapImage 辅助、危险对话框着色
│   ├── OnlineThumb.cs         在线图标的统一缩略图（裁白边 + 方图 + 主题换色）
│   └── TileGridLayout.cs      图标网格的均分瓦片宽度与滚动条间隙
├── Models\                    StartApp / BackupRow / CleanupItem
├── Services\
│   ├── StartMenuScanner.cs    扫描用户/公共 .lnk（不含商店条目）
│   ├── ShortcutFile.cs        IShellLink 读写
│   ├── IconExtractor.cs       SHCreateItemFromParsingName + 磁盘缓存
│   ├── ImagePipeline.cs       主图解码、SVG 光栅化、统一裁剪、缩放、PNG/ICO 编码
│   ├── IcoCodec.cs            多尺寸 ICO 读写
│   ├── CustomizationStore.cs  state.json、备份、图标落盘
│   ├── CustomizeService.cs    应用到开始菜单 / 还原
│   ├── CleanupService.cs      重复与卸载入口扫描、回收站删除
│   ├── IconPackService.cs     图标包解析（文件夹 / .zip / pack.json）与匹配
│   ├── IconSearchService.cs  在线图标总调度（多源合并、去重、缓存、换色、落盘）
│   ├── IconSources\          图标源实现：Iconify / GitHub 仓库源 / App Store / macOSicons
│   ├── Ai\                   AI 制图：服务商与协议、风格预设、取图客户端、绘制并应用
│   ├── NetClient.cs           代理感知的 HttpClient
│   ├── AppPaths.cs            引导目录与可切换数据目录
│   ├── AppSettings.cs         设置持久化
│   ├── DataRootService.cs     数据目录迁移
│   ├── AppEvents.cs           跨页面“内容变了”通知
│   ├── CommandLine.cs         --list / --apply / --revert / --pack
│   └── ShellInterop.cs        窗口句柄、文件/文件夹选择器、提权、回收站、Shell 刷新
├── Views\                     AppsPage / OnlinePage / AiPage / CleanupPage / IconPackPage / IconStudioPage / BackupsPage / SettingsPage
└── Dialogs\
    ├── AppEditorDialog         编辑对话框（含在线查找图标面板）
    └── OnlineIconPicker        在线图标结果网格、换色、粘贴链接
tools\
├── build.ps1                  构建 + 发布到 App\ + 生成根目录快捷方式
└── make-ico.ps1               生成 app.ico（应用自身图标）
```

## 已知限制

- 只管理桌面程序；应用商店 / MSIX / AUMID 条目不显示（原因见上）。
- 在线图标搜索的四个源都免注册、无 key，但都需要联网（走系统代理）；两个仓库源的图标清单首次使用要下载一次（1~5 秒，之后本地缓存 7 天）。macOSicons 需要自己在设置里填免费 Key，且受官方 50 次/月的额度限制（本应用每天最多用 6 次、同关键词缓存 7 天）；igoutu.cn 没有开放 API，只能“在网站中搜索 + 粘贴图片链接”。
- 国内应用的 exe 名（如 `WXWork`）在各图标库里查不到时，会自动改用发行方 / 显示名再搜一次并提示，所以中文名软件也能搜到。
- 开始菜单里真实存在的同名 `.lnk`（例如同一程序在用户目录和它的子文件夹下各一份）会如实列出，第二行说明里附上所在文件夹以便区分。
- 修改图标后如果开始菜单仍显示旧图，可在设置页「刷新开始菜单显示」广播一次 Shell 通知。
- 图标包一键替换按“全部命中项”执行，暂不支持只应用选中行。
- AI 制图需要自备可用的制图服务（在线 Key 或本机 Stable Diffusion WebUI）；生成质量取决于所选模型与提示词，出图不理想时换模型或换风格重画即可，原始条目随时可从「备份与还原」撤回。
- 仅支持 x64 Windows；ARM64 需要在 csproj 改 `RuntimeIdentifier`。
