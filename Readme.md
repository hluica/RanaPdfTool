# RanaPdfTool

[![.NET 10.0](https://img.shields.io/badge/.NET-10.0-512BD4)](https://dotnet.microsoft.com/en-us/download/dotnet/10.0)
[![License: AGPL-3.0](https://img.shields.io/badge/License-AGPL--3.0-blue.svg)](LICENSE.txt)
[![GitHub Release](https://img.shields.io/badge/release-v5.1.2-2ea44f)](https://github.com/hluica/RanaPdfTool/releases/latest)
[![Ask DeepWiki](https://deepwiki.com/badge.svg)](https://deepwiki.com/hluica/RanaPdfTool)

RanaPdfTool 是一个基于 .NET 10 的命令行工具，用于：

- `merge`：递归读取目录中的 JPEG/PNG 图片，合并为带书签的 PDF；
- `resize`：把 PDF 页面的可见宽度统一为 595.276 pt（A4 纸宽），同时保持各页比例；
- `extract`：按页面内容流顺序提取 PDF 中实际绘制的图片。

> **5.0.0 引入了一次包含破坏性变更的主版本更新（当前版本为 5.1.2，包含 5.0.0 的全部变更、依赖维护、交互式终端阶段进度、代码风格/CI 校验维护与新增分析器规则修复）。** 默认冲突策略、退出码、DPI/EXIF 处理、提取顺序与命名、透明通道、取消行为和 PowerShell 脚本均有变化。从 4.x 升级前请阅读[5.0.0 迁移与破坏性变更](#500-迁移与破坏性变更)。

支持平台：**Windows、macOS、Linux**。自动化 CI 测试当前覆盖 **Windows 与 Linux**；macOS 不在当前 CI 矩阵中。

## 安装与运行

### 前置条件

| 场景 | 需要 |
| --- | --- |
| 运行预编译工具 | **.NET 10 运行时**（Microsoft.NETCore.App 10） |
| 从源码构建、测试或打包 | **.NET SDK 10.0.404**（由 `global.json` 固定，`rollForward` 为 `disable`） |
| 使用辅助 PowerShell 脚本 | **PowerShell 7**（`pwsh`）或更高版本；Windows、macOS、Linux 均可 |
| 发布/打包 | 有效的 Six Labors 许可证（见[许可证](#许可证)） |

### 安装预编译工具

发布资产只通过 GitHub Release 提供：`RanaPdfTool.5.1.2.nupkg` 与 `RanaPdfTool.5.1.2.nupkg.sha256`（不发布到 NuGet.org）。下载后先校验 SHA-256，再安装：

```powershell
# 在下载目录中
# Windows PowerShell：比对 Get-FileHash 与 .sha256 文件中的哈希
Get-FileHash .\RanaPdfTool.5.1.2.nupkg -Algorithm SHA256
Get-Content .\RanaPdfTool.5.1.2.nupkg.sha256

dotnet tool install --global RanaPdfTool --add-source . --version 5.1.2
RanaPdfTool --version
```

```bash
# Linux
sha256sum -c RanaPdfTool.5.1.2.nupkg.sha256
dotnet tool install --global RanaPdfTool --add-source . --version 5.1.2

# macOS
shasum -a 256 -c RanaPdfTool.5.1.2.nupkg.sha256
dotnet tool install --global RanaPdfTool --add-source . --version 5.1.2
```

- 安装需要 .NET SDK 提供的 `dotnet tool` 命令；运行工具本身只需要 .NET 10 运行时。
- 工具命令名为 `RanaPdfTool`；全局工具默认安装到 `~/.dotnet/tools`（Windows 为 `%USERPROFILE%\.dotnet\tools`），请确保该目录在 `PATH` 中。
- `--version` 输出 `5.1.2`；由 Git 工作区或 CI 构建且包含 `SourceRevisionId` 时输出 `5.1.2+<40 位小写十六进制提交哈希>`。`--version` 不访问网络、不读取配置文件。

### 从源码构建与运行

```bash
git clone https://github.com/hluica/RanaPdfTool.git
cd RanaPdfTool
git checkout v5.1.2

dotnet --version                       # global.json 固定为 10.0.404
dotnet restore --locked-mode           # 使用已提交的 packages.lock.json
dotnet format RanaPdfTool.slnx --no-restore --verify-no-changes
dotnet build -c Release --no-restore -p:ContinuousIntegrationBuild=true
dotnet test tests/RanaPdfTool.Tests/RanaPdfTool.Tests.csproj -c Release --no-build --filter "Category!=Rendering&Category!=Performance"
dotnet pack RanaPdfTool.csproj -c Release -p:ContinuousIntegrationBuild=true

# 直接运行源码
dotnet run --project RanaPdfTool.csproj -- merge --help
```

- `global.json` 将 SDK 固定为 **10.0.404** 且 `rollForward = disable`；安装其他 SDK 版本会直接失败。CI 使用 `dotnet restore --locked-mode` 与 `-p:ContinuousIntegrationBuild=true`，并在 Linux 作业中执行 `dotnet format RanaPdfTool.slnx --no-restore --verify-no-changes` 校验代码格式；`.editorconfig` 与 `Directory.Build.props` 的 `EnforceCodeStyleInBuild` 会在本地构建时报告风格问题。
- Release 构建或 `dotnet pack` 需要有效的 Six Labors 许可证（仓库根目录的 `sixlabors.lic`，或 MSBuild 属性 `SixLaborsLicenseKey`）。本地旧 `nupkg/` 目录不再用于交付，发布包只由 CI 从干净 checkout 构建。
- `dotnet pack` 默认输出到仓库的 `nupkg/` 目录（已被 `.gitignore` 忽略）。

## 命令总览与通用规则

| 命令 | 作用 |
| --- | --- |
| `merge` | 把目录中的 JPEG/PNG 图片合并为一个带书签的 PDF |
| `resize` | 重设 PDF 每一页的缩放与页面框，使可见宽度为 595.276 pt |
| `extract` | 按内容流绘制顺序提取 PDF 页面中的图片 |

通用规则（所有命令一致）：

- 命令名、长选项和短选项**区分大小写**；`MERGE`、`--Raw` 等属于未知命令/选项，退出 2。
- 长选项支持 `--name value` 与 `--name=value`；短选项支持 `-x value` 与 `-x=value`。缺少选项值退出 2。
- 未知命令、未知选项、多余的位置参数、缺少必填项、类型转换失败、数值越界、互斥选项同时出现、非法 `--suffix` 等一律退出 2，并且在参数解析阶段结束：不扫描输入，不创建任何输出或临时文件。
- `--verbose` 与 `--quiet` 互斥，同时出现退出 2。
- `-h`/`--help` 与 `-v`/`--version` 输出到 stdout 并返回 0；每个命令的 `--help` 列出该命令全部选项、默认值、取值范围和互斥关系。
- 发布/CI 构建的 `--version` 输出 `5.1.2+<40 位提交哈希>`；非 CI 构建可以只输出 `5.1.2`。

## merge

### 选项

| 选项 | 必填 | 默认值 | 说明 |
| --- | --- | --- | --- |
| `-s`, `--source <PATH>` | 是 | 无 | 已存在的源目录。不存在、不是目录或根目录不可枚举：退出 1。 |
| `-d`, `--destination <PATH>` | 是 | 无 | 以 `.pdf`（不区分大小写）结尾时视为 PDF 文件目标；其他值视为目录。非 `.pdf` 扩展名按目录处理并输出警告；目录位置若是既有文件则退出 1。 |
| `-q`, `--quality <INT>` | 否 | 90 | JPEG 质量，1–100（含端点）。与 `--raw` 同时显式给出时退出 2；未显式给出的默认 90 不与 `--raw` 冲突。只影响需要重新编码为 JPEG 的图片（默认模式下的 PNG）。 |
| `--raw` | 否 | 关闭 | PNG 不转 JPEG，保留 alpha；JPEG 保持原始编码。`--quality` 被忽略。 |
| `-r`, `--resize` | 否 | 关闭 | 页面宽度统一为 595.276 pt，高度按定向后的图片宽高比。 |
| `--dpi <INT>` | 否 | 自动 | 1–2400（含端点）。显式值覆盖所有图片的 DPI；未给出时读取图片元数据，无效或缺失回退 72。 |
| `--on-conflict <MODE>` | 否 | `fail` | 只接受小写 `fail`、`rename`、`overwrite`。语义见[输出、冲突策略与事务](#输出冲突策略与事务)。 |
| `--memory-budget <MIB>` | 否 | 1024 | 并发解码/编码的内存预算，单位 MiB，范围 64–16384（含端点）。 |
| `--verbose` | 否 | 关闭 | 向 stderr 输出逐项开始/成功/失败诊断；不显示动态进度；只有非预期内部异常才额外输出堆栈。与 `--quiet` 互斥。 |
| `--quiet` | 否 | 关闭 | 抑制 stdout 的 `[INFO]`/`[SUCCESS]`/动态进度与 stderr 的 `[WARNING]`；仍输出错误、失败列表、`[PARTIAL]` 与 `[CANCELLED]`。与 `--verbose` 互斥。 |

### 输入发现与页面顺序

- 只接受扩展名为 `.jpg`、`.jpeg`、`.png`（不区分大小写）的常规文件；其他文件被忽略。
- 递归扫描。每一层目录内先按**自然排序**处理文件，再按同一规则处理子目录并递归输出其内容（即同一层内文件先于子目录）。自然排序按数字段的数值比较，例如 `1`、`2`、`10`。
- 没有图片的空目录不会产生页面或书签。
- **符号链接与目录联接（junction）始终跳过**：递归枚举中只要条目满足 `LinkTarget` 非空，或目录属性包含 `ReparsePoint`（Windows 联接），无论目录还是图片都跳过，并各输出一条 `[WARNING]`。不提供跟随选项。`--source` 根路径本身按用户给出的路径跟随一次。
- 子目录枚举遇到 `UnauthorizedAccessException` 或 `IOException` 时，该目录记为失败项并跳过其子树，继续处理其他目录。根目录枚举失败属于输入环境失败（退出 1）。
- 只有成功解码/校验的图片才会创建页面；若页面创建后绘制失败，会删除该页并把该图片计为失败，不留下空白页。
- 部分成功与全部失败的退出码、输出行为见[退出码](#退出码)与[输出、冲突策略与事务](#输出冲突策略与事务)。

### 书签

- 只为最终至少包含一个成功页面的非根目录创建书签；书签目标是该目录自身（或其首个有成功页面的子目录）的第一页。
- 根目录不创建书签；没有任何成功页面的目录不创建书签。书签顺序与目录递归顺序一致，可重复。

### 图像方向、DPI 与页面尺寸

- 所有图片先读取方向与分辨率元数据，再确定页面尺寸。EXIF `Orientation`（JPEG 的 IFD0、PNG 的 eXIf）支持 1–8；`Orientation` 2–8 会改变显示方向且不会重复应用；缺失或非法值按 1 处理。
- **DPI 规则**：`--dpi N` 显式给出时所有图片使用 N。未给出时读取图片的水平分辨率 X（JPEG 读取 JFIF 密度/EXIF `XResolution`；PNG 读取 `pHYs` 并换算为每英寸像素）；有效值为有限正数时使用 X，否则回退 **72**。无效、0、负数、NaN 或不可解析的元数据一律回退 72。X/Y 不一致时以 X 为准，并保持像素长宽比。
- **未给 `--resize`**：页面宽 = 定向后像素宽 × 72 / DPI pt；页面高 = 定向后像素高 × 72 / DPI pt。页面无额外边距、裁切或旋转（`/Rotate` 为 0）。例如 300 DPI 的 400×300 JPEG 得到 96×72 pt 页面。
- **给出 `--resize`**：页面宽固定为 **595.276 pt**；页面高 = 595.276 × 定向后像素高 / 定向后像素宽 pt。DPI 不影响比例，图像完整适配页面，不裁切、不拉伸。
- **JPEG 不重编码**：无论默认模式还是 `--raw`，JPEG 输入都不解码后重新压缩，保留原始 DCT 数据流；EXIF Orientation 2–8 通过 PDF 页面/放置变换实现，页面尺寸按定向后的宽高计算。`--quality` 不适用于 JPEG。
- **PNG 默认模式**：解码 PNG，执行 AutoOrient（含 eXIf 方向），把透明像素按 straight alpha 公式合成到**白色**背景：`out = round(alpha * color + (1 - alpha) * 255)`，alpha 归一化为 0–1；然后以 `--quality` 编码为 JPEG。不能只丢弃 alpha 通道。
- **PNG `--raw`**：不转换为 JPEG，在 PDF 图像 XObject 中通过 `/SMask` 等保留 alpha；需要处理方向时使用 PDF 放置变换，不进行有损重编码。
- 所有页面的实际渲染内容与按 EXIF 方向校正后的源图一致；这些处理不改变原始图片文件的字节。

### 内存预算、临时文件与清理

- `--memory-budget` 默认 1024 MiB，允许 64–16384 MiB；非法值退出 2。只影响 `merge`。
- 完整解码前用头部/元数据读取定向前的像素宽高；每张图片的计费字节为 `宽 × 高 × 4`。从开始解码前到对应 JPEG 完整写入临时文件且输入/输出流释放后，始终持有该字节数；任意时刻所有并发解码的计费字节总和不超过预算。
- 单张图片的计费字节大于当前预算时不会开始完整解码；该图片记为失败项（消息包含源路径、所需字节与预算），其他图片继续处理。
- `RecyclableMemoryStreamManager` 的空闲池上限为 `MaximumSmallPoolFreeBytes = 64 MiB`、`MaximumLargePoolFreeBytes = 128 MiB`。
- 每次运行在系统临时目录下创建仅当前用户可访问的 `RanaPdfTool/<GUID>` 目录：Unix 上目录权限 0700、文件权限 0600；Windows 上位于当前用户临时目录且不添加宽泛 ACL。临时 JPEG 使用 `.jpg` 后缀。
- 每个转换后的临时 JPEG 在对应页面成功嵌入 PDF 后立即删除；失败或取消时在命令结束前清理；临时目录在成功、失败、取消和未预期异常路径都必须删除。清理失败只记录 `[WARNING]`，不改变主结果或退出码。
- 错误信息显示原始源文件路径，不显示 GUID 临时文件名。
- 标准内存验收：Linux 上 80 张 1400×1400 PNG、默认预算 1024 MiB，`/usr/bin/time -v` 的最大常驻集 ≤ 1,048,576 KiB（1 GiB）。

## extract

### 选项

| 选项 | 必填 | 默认值 | 说明 |
| --- | --- | --- | --- |
| `-f`, `--file <PATH>` | 是 | 无 | 已存在且扩展名为 `.pdf`（不区分大小写）的文件。 |
| `-d`, `--destination <PATH>` | 否 | 输入 PDF 所在目录 | 输出目录。指向既有文件或无法创建：退出 1。只在产生输出时创建。 |
| `--subfolder` | 否 | 关闭 | 输出目录为 `<destination>/<输入 PDF 文件名去掉扩展名>`；只在产生输出时创建。 |
| `-q`, `--quality <INT>` | 否 | 90 | 1–100；与 `--raw` 同时显式给出时退出 2。只影响需要重新编码为 JPEG 的图片。 |
| `--raw` | 否 | 关闭 | 保留原始编码；带 alpha 或非恒等 `/Decode` 的图片输出 PNG。 |
| `-p`, `--password <PASSWORD>` | 否 | 无 | 非空字符串；用于解密 PDF，接受用户密码或所有者密码。 |
| `--on-conflict <MODE>` | 否 | `fail` | 对每个输出图片文件分别生效：`fail`、`rename`、`overwrite`。 |
| `--verbose` | 否 | 关闭 | 同通用规则。与 `--quiet` 互斥。 |
| `--quiet` | 否 | 关闭 | 同通用规则。与 `--verbose` 互斥。 |

### 内容流遍历、顺序、去重与命名

- 只导出页面上**实际被绘制**的内容流图片。使用内容流解析按页面内容流拼接顺序遍历绘制操作；未出现在内容流中的孤立资源图片不导出。
- 遇到 Form XObject 的绘制操作时递归遍历其内容与资源，并用当前递归栈阻止环；检测到环时跳过继续递归并记录警告。
- 内联图片（`BI ... ID ... EI`）按每次出现导出；同一页内重复绘制同一内联图片不去重。
- 每页内，同一个 Image XObject（按 PDF 间接对象引用识别；直接对象按对象身份）最多导出一次，以首次绘制位置为准；同一 XObject 在另一页首次绘制时再导出一次。
- `/ImageMask true` 的模板蒙版不导出；`/SMask` 作为 alpha 应用，不单独导出。
- 每页独立编号：页号从 1 开始；序号只对按内容流顺序选中的图片项从 1 连续分配。同一 XObject 的后续绘制、ImageMask 和未绘制资源不占序号；被选中但随后解码/提取失败的项占用序号，因此最终文件名可能出现空缺。
- 文件名固定为 `page_<页号>_img_<序号>.<最终扩展名>`，页号和序号使用十进制、无前导零。
- 输出目录不存在时只在产生首个成功输出时创建；`--subfolder` 同理。零图片、全部失败、仅含被跳过的 ImageMask、纯文本 PDF 时不创建最终输出目录，也不留下文件。

### 原始/非原始模式、透明、`/Decode` 与 `.dat`

- **透明合成**：任何输出 JPEG 的透明像素都按 `out = round(alpha * color + (1 - alpha) * 255)` 合成到白色背景；alpha 来自 `/SMask`（灰度 alpha）或 `/Mask`（模板/颜色键）。默认模式输出扩展名固定为 `.jpg`。
- **原始模式**必须保留 `/SMask` 与 `/Mask` 的 alpha。若图片含 alpha 遮罩，或 `/Decode` 不是逐通道恒等映射，必须解码应用遮罩/映射并输出 **PNG**（`.png`），不得输出会丢失/错置颜色或 alpha 的原始字节。
- `/Decode` 缺省，或每个分量均为 `[0 1]` 时视为恒等；非恒等 `/Decode` 必须按 PDF 语义应用后再导出，原始与非原始模式都不得直接复制颜色错误的 DCT 字节。
- **非原始模式**：对 DCT JPEG 且 `/Decode` 恒等、无 alpha 遮罩的图片，直接复制原始 JPEG 字节为 `.jpg`（`--quality` 不适用）；其他图片解码、应用 `/Decode` 与遮罩、合成到白色背景，再以 `--quality`（默认 90）编码为 JPEG。
- **原始模式**：对无 alpha 遮罩且 `/Decode` 恒等的图片，优先按 iText 识别出的原始格式扩展名写出原始字节（DCT → `.jpg`、JPX → `.jp2`/`.jpx`、带像素预测的 Flate 经 iText 产出的 PNG → `.png` 等）；若 iText 无扩展名，则用 ImageSharp 检测实际格式扩展名；若两者都无法识别，写出原始字节为 **`.dat`** 并记录 `[WARNING]`。带 alpha 遮罩或非恒等 `/Decode` 的图片直接输出 `.png`。
- 输出扩展名必须与实际文件内容一致；无法解码以实现所需 alpha/`/Decode` 转换的编码记为失败项，不输出错误颜色/alpha 或错误扩展名的文件。
- `.dat` 兜底属于警告，不改变成功/空结果判定；写出 `.dat` 仍计入成功输出。

### 加密 PDF 与权限位

- `--password` 接受用户密码或所有者密码。缺失密码、错误密码或无法打开加密 PDF：退出 1，stderr 输出可操作的 `[ERROR]`（说明需要或密码错误），不输出 iText 内部类名/堆栈，不留下 0 字节或临时最终文件。
- **本工具不检查或执行 PDF 权限位**（复制、修改、提取等限制），不把权限位作为访问控制。是否能用已有密码打开文档由 PDF 加密层与 iText 的读取能力决定；若写入需要所有者密码而调用未提供，则退出 1 并提示 `--password`。使用者须自行确保有权处理相关文件并遵守适用法律。

## resize

### 选项

| 选项 | 必填 | 默认值 | 说明 |
| --- | --- | --- | --- |
| `-f`, `--file <PATH>` | 是 | 无 | 已存在且扩展名为 `.pdf`（不区分大小写）的文件；可以是符号链接。 |
| `-s`, `--suffix <STRING>` | 否 | `resized` | 新文件名后缀。长度 1–64 个字符；不得为空或纯空白；不得为 `.` 或 `..`；不得包含 `/`、`\`、控制字符或 `< > : " \| ? *`；不得以空格或句点结尾。与 `--overwrite` 同用时仍执行此校验，但该值不参与输出路径。 |
| `-o`, `--overwrite` | 否 | 关闭 | 输出目标为原 PDF 解析符号链接后的最终真实文件；成功后原子替换并保持符号链接关系。与 `--on-conflict` 同时出现退出 2。 |
| `--on-conflict <MODE>` | 否 | `fail` | 仅在不带 `--overwrite` 时有效，针对 `<名称>_<suffix>.pdf`。 |
| `-p`, `--password <PASSWORD>` | 否 | 无 | 非空字符串；用于解密 PDF，接受用户密码或所有者密码。 |
| `--verbose` | 否 | 关闭 | 同通用规则。与 `--quiet` 互斥。 |
| `--quiet` | 否 | 关闭 | 同通用规则。与 `--verbose` 互斥。 |

### 页面几何与变换语义

对每一页执行：

1. 读取有效 MediaBox（必须存在、有限且四边合法）；读取有效 CropBox（缺省为 MediaBox）。可见框 `V = CropBox ∩ MediaBox`；交集必须是非空、有限、宽高均大于 0 的矩形，否则该页无效。
2. 读取 `/Rotate` 并规范到 0/90/180/270；不是 90 的整数倍或不是有限数值时该页无效。读取 `/UserUnit`（缺省 1）；必须是有限正数，否则该页无效。
3. 以可见框在旋转后的显示宽度为准：`D = (Rotate ∈ {0,180} ? V.Width : V.Height) × UserUnit`（单位 pt）；缩放系数 `s = 595.276 / D`；若 `s` 不是有限正数则该页无效。`/Rotate` 与 `/UserUnit` 保持原值。
4. 定义平移缩放矩阵 `T(x,y) = (s × (x − V.Left), s × (y − V.Bottom))`，把可见框左下角移到 (0,0)。对所有页面框坐标应用 T；只更新原页面实际存在的 MediaBox、CropBox、TrimBox、BleedBox、ArtBox，不为不存在的框创建值。MediaBox/CropBox 变换后仍分别为页面框和可见框。
5. 用 `q` + `T` 矩阵 + 现有全部内容 + `Q` 包裹页面内容：外层 `q` 位于所有原内容流之前，`Q` 位于所有原内容流之后；不只修改某个单独内容流。
6. 对页面 `/Annots` 中每个注释的所有坐标数组应用 T：`/Rect`、`/QuadPoints`、`/InkList`、`/L`、`/Vertices`、`/CL`；Popup 等独立注释按其自身 `/Rect` 同样处理。保留注释类型、外观流与标志位；表单字段的控件注释适用同一规则。
7. 对文档中所有 GoTo 目标应用 T：`/Outlines` 中每个条目的 `/Dest` 或 `/A` 且 `/S /GoTo`、页面 `/Dests` 字典、目录 `/Names`/`/Dests` 名称树。坐标型目标 `/XYZ`（左/上）、`/FitR`（四边）、`/FitH`/`/FitBH`（顶边）、`/FitV`/`/FitBV`（左边）必须变换对应坐标；纯页面适配型 `/Fit`、`/FitB` 不变；非 GoTo（外部 URI、GoToR 等）不变。
8. 变换后页面在应用 `/Rotate` 和 `/UserUnit` 后的可见宽度必须为 **595.276 pt**，允许误差 ±0.01 pt；高度按可见框比例确定，允许误差 ±0.01 pt；源/结果宽高比保持（同一 `s`）。
9. 变换前可见框宽高（乘 `UserUnit` 后）与变换后页面长宽（乘 `UserUnit` 后）都必须 ≤ 14,400 pt；超过阈值的页面无效。
10. 不把旋转页面的 MediaBox 与 CropBox 重置为全页可见区域；不扩大 CropBox 暴露原裁切外的内容；不丢失 TrimBox/BleedBox/ArtBox（存在时必须随 T 更新）。

### 输出、覆盖与失败

- 不带 `--overwrite` 时输出为 `<输入路径所在目录>/<名称>_<suffix>.pdf`（默认 `book_resized.pdf`），并按 `--on-conflict` 处理同名文件。
- 带 `--overwrite` 时，输出目标是输入路径经符号链接解析后的**最终真实文件**；成功后原子替换该目标并保留符号链接关系；失败时原目标与链接均不变，不生成 `_resized.pdf` 中间文件。
- 页面处理在内存或暂存 PDF 中进行；全部页面成功后才提交输出。任何一页无效：若存在至少一个有效页，退出 1 且不提交任何 PDF；若全部页面无效或 0 页，退出 0、stderr 警告且不提交文件。
- 输出 PDF 能被 iText 重新打开，页数与输入相同，所有页面按显示方向的宽度为 595.276 pt（±0.01）。
- `merge --resize` 使用 3.6 的固定宽度/定向尺寸规则，不涉及裁切框、注释或页面旋转。

## 输出、冲突策略与事务

### 输出名

- `merge`：显式 `.pdf` 文件目标使用该绝对路径；目录目标使用 `<目标目录>/<源目录名>.pdf`；源为根目录（名称为空）时源目录名使用 `output`。
- `extract`：`page_<页号>_img_<序号>.<扩展名>`；默认输出目录为输入 PDF 所在目录，`--subfolder` 使用输入文件名（去扩展名）。只在产生输出时创建目录。
- `resize`：不带 `--overwrite` 时为 `<原文件名去掉扩展名>_<suffix>.pdf`；带 `--overwrite` 时为解析符号链接后的最终真实目标文件，链接本身保持不变。
- 只有至少一个最终输出即将产生时，才解析目标存在性并应用冲突策略；若本次没有任何有效输出，不执行冲突判定、不创建最终文件、不保留本次新建的空目录。

### `--on-conflict` 模式

| 模式 | 目标已存在（文件、目录或符号链接） | 目标不存在 |
| --- | --- | --- |
| `fail`（默认） | 退出 1；不修改目标；不提交任何其他文件；清理暂存。 | 提交到该路径。 |
| `rename` | 按 `<主名> (<n>)<扩展名>` 从 n=1 开始寻找第一个既不是文件、目录也不是符号链接的路径；只创建新路径，不改动任何既有文件。 | 使用原路径。 |
| `overwrite` | 目标为文件：先备份到同文件系统暂存位置，再提交新文件，成功后删除备份。目标为符号链接：只替换链接条目本身，不写穿链接。目标为目录：退出 1，不修改目录，事务回滚。 | 提交到该路径。 |

- 重命名示例：`book.pdf` 已存在时为 `book (1).pdf`；`page_1_img_1.jpg` 已存在时为 `page_1_img_1 (1).jpg`。扩展名是最终文件的扩展名。
- `extract` 的多文件输出对每个文件分别应用冲突策略；`fail` 模式下只要任一计划目标已存在，就不提交任何文件并退出 1；`rename` 只对存在的目标改名；`overwrite` 只替换已存在的文件/链接。扩展名在解码完成前未知时，仍在首次写入最终路径前完成全部目标的冲突判定。
- `resize --overwrite` 不使用 `--on-conflict`：输出始终是原文件真实目标，不生成 `_resized.pdf` 中间文件；若同时指定 `--on-conflict`，在参数解析阶段退出 2。

### 统一提交事务与部分成功

1. 产生首批有效输出后，在最终目标所在文件系统创建带随机标识的隐藏暂存目录/文件；服务只写暂存位置，不直接写最终路径。最终未提交任何文件时清理，本次新建的空输出目录也被删除。
2. 全部处理结束后，基于成功项计算最终目标集合，并按 `--on-conflict` 一次性完成冲突判定。`fail` 冲突或 `overwrite` 目标为目录时，清理暂存并退出 1。
3. `overwrite` 先把每个已存在目标移到同文件系统的备份位置（符号链接只移动链接条目），再放置新文件；既有文件保留到新文件完整就绪。
4. 新文件放置使用同文件系统重命名；任何一步失败时删除本次已放置的新文件、把备份移回原路径、清理暂存并退出 1。
5. 全部新文件放置成功后才删除备份与暂存，之后才打印 `[SUCCESS]` 并返回 0。部分成功（退出 1）时只提交成功项的完整文件，在 stderr 标明 `[PARTIAL]` 与实际已提交路径，stdout 不出现 `[SUCCESS]`。
6. 最终输出文件经过校验：PDF 能用 iText 打开且页数大于 0；图片能由 ImageSharp 识别；校验失败视为该输出失败并回滚或移除该失败项。
7. 取消信号只在提交开始前检查；提交一旦开始（包括备份、移动、回滚）必须在有限步骤内完成，不再响应取消。
8. 除 `resize --overwrite` 外，输入文件不被修改、截断或删除。最终输出路径上不会出现 0 字节、截断、无法打开或缺少页面的文件。

## 退出码

所有命令只使用以下退出码：

| 退出码 | 场景 |
| --- | --- |
| `0` | 全部成功；或仅有非阻断警告（跳过符号链接、`.dat` 兜底、非 `.pdf` 后缀按目录处理等）；`--help`/`--version`；或没有候选输入/全部候选失败（此时无最终输出、stderr 至少一条 `[WARNING]`、stdout 不出现 `[SUCCESS]`）。 |
| `1` | 运行失败：源目录不存在/不是目录、PDF 无法打开或不是 PDF、输出路径无法创建或写入、缺少或错误密码、`fail` 冲突、`overwrite` 目标为目录；`merge`/`extract` 部分成功；`resize` 存在有效页但至少一页失败；未预期内部异常。 |
| `2` | 用法/参数错误：未知命令/选项、缺少必填项、缺少值、类型转换失败、数值越界、互斥选项、大小写错误、非法 `--suffix` 等；不进入扫描/处理，stderr 一行 `[ERROR]`，无堆栈。 |
| `130` | 提交开始前的用户取消（SIGINT/Ctrl+C 或已取消 token）：清理暂存与临时文件，不改变最终输出，stderr 一行 `[CANCELLED]`，无堆栈。 |

补充判定：

- 输入容器已成功打开/扫描后所有图片或页面处理都失败，属于“全部候选失败”（退出 0、警告、无输出）；输入 PDF 无法打开、缺少密码、源目录不可枚举属于运行失败（退出 1）。
- `merge` 存在不可读子目录时记为失败项：若其余图片成功则部分成功退出 1；若没有任何图片成功则按全部候选失败退出 0 警告。跳过符号链接属于非阻断警告。
- `.dat` 兜底属于警告而非失败，仍可退出 0 并在有输出时打印 `[SUCCESS]`。
- 提交开始后收到取消：不中断提交，提交成功返回 0，提交失败返回 1。
- 不提供强制终止路径：每次 Ctrl+C 只设置同一个协作取消令牌；强制结束（如任务管理器/kill -9）不属于本工具取消路径，不保证事务完成或清理。

## 标准输出、标准错误与诊断

- **stdout**：`[INFO]`、`[SUCCESS]`、交互终端上的阶段进度。`[SUCCESS]` 只在退出码为 0 且至少提交了一个最终输出文件时打印；零输出和部分成功不打印。
- **stderr**：`[WARNING]`、`[ERROR]`、`[PARTIAL]`、`[CANCELLED]`、失败项列表与异常详情。
- 用法错误和业务错误向 stderr 输出一行简洁的 `[ERROR] ...`，默认不包含异常类型、堆栈、内部源码路径或绑定器名称；只有 `--verbose` 下的非预期内部异常才额外输出完整堆栈。
- 颜色只在对应标准流是 TTY、`NO_COLOR` 未设置或为空且 `TERM` 不为 `dumb` 时启用；stdout 重定向时无 ANSI 控制序列，也不输出进度帧。每个阶段结束在 stdout 至少输出一行带数量统计的 `[INFO]`（`--quiet` 除外）。
- `--verbose`：在 stderr 逐项输出 `filename: start`、`filename: ok`、`filename: failed`；不显示动态进度；非预期内部异常额外输出完整堆栈。
- `--quiet`：抑制 stdout 的 INFO/SUCCESS/动态进度和 stderr 的 WARNING；仍输出 ERROR、PARTIAL、CANCELLED 与失败项/异常摘要；不改变退出码，也不改变输出文件。
- 成功消息中的最终输出路径是提交成功后的绝对路径，且在提交成功之后打印；不显示暂存路径、旧计划路径或未提交文件。
- 路径和文件名显示前会把 Unicode 控制字符（Cc）逐个替换为 `\uXXXX`，再经过 Markup 转义；文件链接使用完整绝对路径按 URI 规则生成的 `FileLink`（Windows 本地路径为 `file:///C:/...`，UNC 为 `file://server/share/...`，Unix 为 `file:///...`）。

### 进度显示

满足以下全部条件时，命令在 v5 稳定输出之上**叠加**阶段级进度；进度只写 stdout，不替换、不删除、不合并任何稳定日志、警告、错误、汇总或失败列表：

1. stdout 是交互式终端（不是重定向）；
2. stdout 允许 ANSI/颜色（`NO_COLOR` 为空且 `TERM` 不为 `dumb`）；
3. 未使用 `--quiet` 且未使用 `--verbose`；
4. 阶段有可展示进度（确定阶段总数大于 0；不确定阶段在开始时显示 spinner）。

`merge` 显示 `Scanning`（扫描阶段，不确定）、`Preparing images`、`Composing PDF`；`extract` 显示 `Extracting images`、`Validating images`、`Committing`；`resize` 显示 `Inspecting pages`、`Resizing pages`。失败项也推进计数；提交阶段按实际放置的输出文件推进。

进度以阶段为粒度，使用阶段级临时 live 区域，并在阶段结束、异常或取消时清除（`AutoClear(true)`）；最终屏幕只保留原有稳定日志，不保留 v4 式完成进度条。进度期间不写稳定日志，不嵌套进度；实时 stderr 诊断（`--verbose`）与动态进度互斥。进度只使用标准 16 色（处理中黄、完成绿、余量灰），不使用真彩色/256 色或 Windows 主题色；ETA 仅近似值，不作为业务判断依据；不做单文件内部字节/像素级进度。

进度是表现层：启动或刷新失败不会计入候选失败，也不会改变文件事务、失败列表或退出码；`[CANCELLED]` 之前会先清理 live 区域并恢复光标。重定向、`NO_COLOR`、`TERM=dumb`、`--quiet`、`--verbose`、help/version 和参数错误不产生进度帧或额外控制序列。

启用动态进度的交互原始流会包含进度帧和光标控制序列，因此不能将带帧的原始流做 ANSI 剥离后与纯文本输出逐字比较；稳定日志的内容、顺序和通道不变。重定向/未启用进度时输出与纯文本一致。

v4 的完成进度条不再保留：v5.1.0 起交互终端恢复的是阶段级临时进度，且只在上述条件下显示；脚本不应解析进度帧。

## PowerShell 辅助脚本 Merge-Pdf.ps1

仓库根目录的 [Merge-Pdf.ps1](Merge-Pdf.ps1) 会对 `-Source` 下的**直接子目录**逐个调用 RanaPdfTool 合并，固定附加 `--resize`，把 PDF 输出到 `-Target`。

- 支持 **Windows、macOS、Linux**，最低需要 **PowerShell 7**（`pwsh`）；使用 `#Requires -Version 7.0`。
- 可执行文件名按平台选择：Windows 为 `RanaPdfTool.exe`，其他平台为 `RanaPdfTool`；从 `PATH` 查找。找不到时直接调用退出 1，点源调用抛出可捕获异常。
- 参数：`-Source` 默认 `.`，必须存在且为目录（`Test-Path -LiteralPath -PathType Container`）；`-Target` 必填，若存在必须是目录，若不存在则创建。源是文件、目标是文件、`-Target` 缺失/为空等参数/类型错误在直接调用时退出 2。
- 直接子目录通过 `Get-ChildItem -LiteralPath $absSource -Directory`（不递归）枚举；`LinkTarget` 非空或目录属性含 `ReparsePoint` 的符号链接/目录联接条目被跳过，每个被跳过条目输出一条 `[WARNING]`。
- 对每个子目录的调用使用参数数组：`& $exe 'merge' '--source' $folder.FullName '--destination' $absTarget '--resize'`，不手工拼接带引号的命令字符串。子命令的 stdout/stderr 原样展示（不吞掉输出）。
- 子命令退出码非 0 视为该目录失败，继续处理其余目录。全部完成后：全部成功直接调用退出 0；存在失败项直接调用退出 1，并打印包含序号（Index）、名称（Name）、路径（Path）和子进程退出码（ExitCode）的失败表。
- **点源调用**（`. ./Merge-Pdf.ps1` 后调用 `Merge-Pdf`）不会调用 `exit`，也不终止宿主 PowerShell；返回一个结果对象：

  | 属性 | 含义 |
  | --- | --- |
  | `Status` | `Success` 或 `Failed` |
  | `Succeeded` | 是否全部成功（bool） |
  | `ExitCode` | 0（全部成功）或 1（存在失败） |
  | `Total` | 实际处理的子目录数量（不含被跳过的链接） |
  | `SucceededCount` | 成功的子目录数量 |
  | `FailedCount` | 失败的子目录数量 |
  | `FailedItems` | 失败项集合，每项含 `Index`、`Name`、`Path`、`ExitCode` |

直接调用示例：

```powershell
pwsh ./Merge-Pdf.ps1 -Source ./books -Target ./out
if ($LASTEXITCODE -ne 0) { throw "merge failed" }
```

点源示例：

```powershell
. ./Merge-Pdf.ps1
$result = Merge-Pdf -Source ./books -Target ./out
if (-not $result.Succeeded) {
    $result.FailedItems | Format-Table
}
```

参数错误时直接调用退出 2；找不到工具或子命令失败退出 1。没有子目录时输出警告并返回成功结果。

## 依赖项

以下为 5.1.2 工具项目的全部直接与传递运行时依赖，与最终 `RanaPdfTool.csproj` 及还原后 `dotnet list RanaPdfTool.csproj package --include-transitive` 的结果一致（21 个包）。许可证链接详见 [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md)。

### 直接依赖

| 包 | 版本 | 用途 |
| --- | --- | --- |
| itext | 9.8.2 | 读写 PDF、内容流解析、页面变换 |
| itext.bouncy-castle-adapter | 9.8.2 | iText 的 Bouncy Castle 加密适配 |
| Microsoft.Extensions.DependencyInjection | 11.0.1 | 依赖注入 |
| Microsoft.IO.RecyclableMemoryStream | 4.0.1 | 池化内存流 |
| NaturalSort.Extension | 4.4.1 | 自然排序比较器 |
| SixLabors.ImageSharp | 4.1.4 | 图片编解码、方向与格式检测 |
| Spectre.Console | 0.58.0 | 终端渲染 |
| Spectre.Console.Cli | 0.58.0 | 命令行解析 |

### 传递依赖

| 包 | 版本 |
| --- | --- |
| BouncyCastle.Cryptography | 2.7.0 |
| itext.commons | 9.8.2 |
| Microsoft.DotNet.PlatformAbstractions | 1.1.0 |
| Microsoft.Extensions.DependencyInjection.Abstractions | 11.0.1 |
| Microsoft.Extensions.DependencyModel | 10.0.2 |
| Microsoft.Extensions.Logging | 5.0.0 |
| Microsoft.Extensions.Logging.Abstractions | 5.0.0 |
| Microsoft.Extensions.Options | 5.0.0 |
| Microsoft.Extensions.Primitives | 5.0.0 |
| Spectre.Console.Ansi | 0.58.0 |
| System.IO.Hashing | 8.0.0 |
| System.Security.Cryptography.Pkcs | 6.0.5 |
| System.Security.Cryptography.Xml | 6.0.2 |

测试项目另有仅用于测试的依赖（xUnit 等），不随工具分发，见 [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md)。升级依赖后请重新执行 `dotnet restore` 并核对本清单与锁文件。

## 版本历史

发布日期取对应 Git 标签日期。v5.0.0 未单独发布，因此标注为“未发布”；首个公开发布版本为 v5.0.1（2026-12-31）。

| 版本号 | 发布日期 | 更新内容 |
| --- | --- | --- |
| v5.1.2 | 2027-01-02 | 代码分析规则维护：按更新后的 `.editorconfig` 启用 IDE0005、IDE0330、SYSLIB1054 与 CA1507–CA1517、CA2101 等规则检查；清理未使用 using，将锁对象改为 `System.Threading.Lock`，改用 `ArgumentOutOfRangeException.ThrowIfNegative` 与 `ObjectDisposedException.ThrowIf`；构建启用 `GenerateDocumentationFile` 以在编译时执行 IDE0005 并抑制 CS1591 缺少文档注释噪音。无功能或行为变更。 |
| v5.1.1 | 2027-01-02 | 代码风格与 CI 维护版本：引入根目录 `.editorconfig` 与 `EnforceCodeStyleInBuild`，按规则对全仓执行 `dotnet format`（whitespace/style/analyzers）并手动修正常量命名、测试夹具命名空间与目标类型解析写法；CI 与 Release 工作流在 Linux 测试作业构建前执行 `dotnet format --verify-no-changes` 校验格式。无功能或行为变更。 |
| v5.1.0 | 2027-01-01 | 交互式终端阶段进度：在保留 v5 全部稳定输出的基础上，`merge` 增加扫描 spinner、准备图片与合成 PDF 进度；`extract` 增加提取页面、校验暂存图片与提交进度；`resize` 增加检查页面与变换页面进度；仅在交互 stdout、允许 ANSI/颜色且未使用 `--quiet`/`--verbose` 时显示，阶段结束即清除。`NO_COLOR` 或 `TERM=dumb` 时关闭 ANSI/颜色与进度；重定向输出保持纯文本。 |
| v5.0.1 | 2026-12-31 | 首个公开发布版本：包含 v5.0.0 的全部主版本变更；升级 itext / itext.bouncy-castle-adapter 至 9.8.2、SixLabors.ImageSharp 至 4.1.4、Microsoft.Extensions.DependencyInjection 至 11.0.1、Spectre.Console / Spectre.Console.Cli 至 0.58.0、Microsoft.NET.Test.Sdk 至 18.13.0、xunit.runner.visualstudio 至 4.0.2；升级 actions/checkout 至 7.0.1；CI 调整为 Windows 与 Linux；修复 ImageSharp 4.1.4 测试兼容性并更新依赖声明。 |
| v5.0.0 | 未发布 | 主版本更新：默认冲突策略改为 `fail` 并新增 `--on-conflict fail\|rename\|overwrite`；退出码统一为 0/1/2/130；`merge` 按 EXIF 自动定向、按图片 DPI（缺省 72）换算页面尺寸并支持 `--dpi`；PNG 默认合成白色背景、`--raw` 保留 alpha；JPEG 不重编码；新增 `--memory-budget`；`extract` 改为按内容流顺序遍历页面/Form/内联图片、页内去重、跳过 ImageMask，新增 `--raw` alpha/`/Decode` 语义与 `.dat` 兜底；`resize` 完整变换页面框、注释与 GoTo 目标并新增 `--password`；三个命令统一事务提交与部分成功语义、支持取消退出 130；新增 `--verbose`/`--quiet`；`extract`/`resize` 支持 `--password`；跨平台 PowerShell 7 脚本；新增 `global.json`（SDK 10.0.404）、Windows 与 Linux CI、按 `v*` 标签发布、提交哈希版本与第三方许可声明。**包含破坏性变更，见下节。** |
| v4.2.7 | 2026-10-29 | 更新依赖至最新版本；适配 Spectre.Console.Cli 0.57.2 的 API 变更；升级 SixLabors.ImageSharp 至 4.1.3 并补充许可证说明；更新 Readme。 |
| v4.2.6 | 2026-04-12 | 更新依赖并更新主 CommandExecute 方法；更新 Readme。 |
| v4.2.5 | 2026-04-05 | 优化 AnsiConsole 扩展类；改进辅助脚本。 |
| v4.2.4 | 2026-03-09 | 优化错误信息输出后端；调整输出信息细节。 |
| v4.2.3 | 2026-03-07 | 将错误信息输出到 stderr；优化 Windows 上获取系统颜色的逻辑。 |
| v4.2.2 | 2026-03-05 | 修复路径解析中潜在的错误；优化终端输出信息的显示效果，支持在 Windows 平台上显示系统主题色。 |
| v4.2.1 | 2026-02-28 | 更新 TUI 进度条组件的显示效果。 |
| v4.2.0 | 2026-02-26 | 为 `resize` 命令添加 `--suffix` 和 `--overwrite` 参数；更新 `resize` 命令生成文件的默认后缀。 |
| v4.1.4 | 2026-02-19 | 更新依赖：Microsoft.Extensions.DependencyInjection 10.0.2 → 10.0.3。 |
| v4.1.3 | 2026-02-11 | 为 RecyclableMemoryStream 提供自定义配置；使用 Server GC 和 Concurrent GC。 |
| v4.1.2 | 2026-02-09 | 继续改进并行代码。 |
| v4.1.1 | 2026-02-09 | 使用 Microsoft.IO.RecyclableMemoryStream 替换标准 MemoryStream。 |
| v4.1.0 | 2026-02-09 | 修复并行代码中的性能问题。 |
| v4.0.2 | 2026-02-06 | 修复并行代码中的性能问题。 |
| v4.0.1 | 2026-02-06 | 修复 MergeCommand.cs 中的潜在性能问题。 |
| v4.0.0 | 2026-02-06 | 使用生产者-消费者模型优化并行代码。 |
| v3.2.4 | 2026-02-05 | 优化代码。 |
| v3.2.3 | 2026-02-04 | 优化 TUI 进度条组件的显示效果，调整后台代码的进度回调方式。 |
| v3.2.2 | 2026-02-04 | 更新 MergeCommand.cs 中的 AnsiConsole.Progress() 方法，优化 TUI 显示效果。 |
| v3.2.1 | 2026-02-03 | 使用模式匹配替代嵌套 if-else 和三目运算符，提升可读性；更新 Readme。 |
| v3.2.0 | 2026-02-02 | 为终端路径信息增加超链接；更改进度条显示信息；更改命令名称。 |
| v3.1.0 | 2026-02-02 | 更新后端图片处理逻辑，使用并行处理提升速度。 |
| v3.0.4 | 2026-01-17 | 更新后端计算逻辑，提高 PDF 页面大小计算精度；更新依赖版本；更新 Readme。 |
| v3.0.3 | 2026-01-17 | 提高计算精度；更新依赖。 |
| v3.0.2 | 2026-01-09 | 修复错误信息显示方式；为部分方法和接口提供 XML 注释。 |
| v3.0.1 | 2026-01-09 | 更新后端合并文件逻辑，增加 PDF 书签支持；更改错误信息显示逻辑；更新依赖版本。 |
| v2.5.2 | 2026-01-07 | 更改后端服务中存储页面相关数据的结构，提升性能与内存使用效率。 |
| v2.5.0 | 2025-12-25 | 为 `merge` 和 `extract` 命令增加 `-q \| --quality` 参数。 |
| v2.4.0 | 2025-12-24 | 使用更细致的错误处理方式，收集运行时的所有错误并在操作完成后集中展示；更新后端方法。 |
| v2.3.0 | 2025-12-24 | 更改 `merge --destination` 路径验证逻辑，使用更严格的验证方式。 |
| v2.2.3 | 2025-12-23 | 最初稳定可用版本。 |

## 5.0.0 迁移与破坏性变更

### 行为对照

| 旧行为（4.2.7） | 新行为（5.0.0 起） | 用户/脚本迁移动作 |
| --- | --- | --- |
| 未知选项被忽略；命令/长选项大小写策略不统一；`--Raw` 被接受。 | 命令和选项大小写敏感；未知/多余参数退出 2。 | 修正全部拼写和大小写；不要把未知选项当作无操作。 |
| 缺必填项输出空路径并以 1 退出。 | 缺必填项退出 2 并指明缺失选项。 | 脚本按缺参分支处理 2，不要当作运行时失败。 |
| 参数/校验错误打印内部堆栈、退出 255。 | 默认只输出单行错误，退出 2；仅内部异常在 `--verbose` 下有堆栈。 | 依据稳定退出码和 stderr 分类，不解析堆栈。 |
| `merge` 遇到已有目标自动改名为 `name (1).pdf`；`extract`/`resize` 静默覆盖。 | 默认 `--on-conflict fail`。 | 保留 merge 旧改名：加 `--on-conflict rename`；保留 extract 覆盖：加 `--on-conflict overwrite`；替换 resize 输入：加 `--overwrite`；覆盖 resize 的 `_resized.pdf`：加 `--on-conflict overwrite`。 |
| merge 页面尺寸把像素当点（72 DPI），忽略 DPI/EXIF。 | 按元数据 DPI 换算（缺省 72），EXIF 自动定向。 | 恢复旧页面尺寸：加 `--dpi 72`（仍会自动定向）；不提供关闭 EXIF 的选项。 |
| 默认 PNG→JPEG 透明区域为黑。 | 默认 JPEG 透明区域合成到白色；无背景选项。 | 需要保留透明用 `merge --raw` 或 `extract --raw`。 |
| extract 只按资源字典枚举，忽略 Form/内联，ImageMask 当图片，`.dat` 承诺未实现。 | 按内容流顺序递归、页内去重、跳过 ImageMask、实现 `.dat` 兜底；输出文件集合与序号改变。 | 更新按文件名匹配的脚本；需要原始 alpha 用 `--raw`；未知原始格式写出 `.dat`。 |
| 零提取仍打印成功；全部图片失败会生成空白 PDF；部分失败有半成品残留。 | 空结果/全部失败退出 0 警告且无最终输出；部分成功退出 1、只提交完整成功项；无空白 PDF。 | 自动化不能只看退出码确认有输出（零/全失败也返回 0）；检查 stderr 与目标文件。 |
| 页面错误时 resize 仍写出残缺或部分结果。 | resize 任一页失败（且至少一个有效页）不提交文件并退出 1；全失败/0 页退出 0 警告无文件。 | 根据 stderr 与输出存在性判断；不要依赖部分输出。 |
| extract/resize 无密码支持；错误暴露 iText 异常；resize 覆盖会删除既有 suffix 文件。 | 有 `--password`；错误简洁；覆盖使用唯一暂存、备份和回滚，绝不使用 suffix 文件作中间文件。 | 加密 PDF 传入 `-p`/`--password`；删除针对 suffix 文件被删除的依赖。 |
| 覆盖旋转/裁切/链接页面时几何结果错误。 | 按页面几何语义完整变换，结果会与 4.2.7 不同。 | 重新生成历史产物并验证页面显示/链接；不要把旧 resize 输出当作参考基线。 |
| Ctrl+C 直接终止并残留临时文件/0 字节输出；无取消退出码。 | 首次 Ctrl+C 协作取消，提交前退出 130 且无最终变更；提交开始后完成提交。 | 清理/调度脚本为 130 定义取消分支；不要重复发送信号期待旧行为。 |
| `--version` 仅 `4.2.7`；无 `--dpi`/`--password`/`--on-conflict`/`--memory-budget`/`--verbose`/`--quiet`。 | 5.0.0 起（当前 5.1.2）；版本含提交哈希；提供上述全部选项。 | 更新脚本与依赖版本；按各命令的选项表传参。 |
| PowerShell 脚本仅 Windows、失败仍退出 0、手工拼接引号。 | 三平台可用、参数数组调用、按 0/1/2 退出并保留子命令输出。 | 直接用 `pwsh` 运行；检查退出码；点源调用读取返回状态。 |

### 迁移命令示例

```bash
# 保留旧 merge 的自动改名
RanaPdfTool merge -s images -d out/book.pdf --on-conflict rename

# 保留旧 merge 的“像素=点”页面尺寸（方向仍会自动校正）
RanaPdfTool merge -s images -d out/book.pdf --dpi 72

# 保留旧 extract 的覆盖行为
RanaPdfTool extract -f document.pdf -d images --on-conflict overwrite

# 覆盖原 PDF（不是 _resized.pdf）
RanaPdfTool resize -f document.pdf --overwrite

# 覆盖已存在的 document_resized.pdf
RanaPdfTool resize -f document.pdf --on-conflict overwrite

# 保留透明 PNG 的 alpha
RanaPdfTool merge -s images -d out/book.pdf --raw

# 显式输出为 PDF 文件并覆盖已有目标（默认 fail 会退出 1）
RanaPdfTool merge -s images -d out/book.pdf --on-conflict overwrite

# 加密 PDF 使用密码
RanaPdfTool extract -f secret.pdf -d images -p '<password>'
RanaPdfTool resize -f secret.pdf -p '<password>' --on-conflict rename
```

### 升级检查清单

1. 检查脚本中所有命令调用的拼写和大小写；把退出码 2（参数错误）与 1（运行失败）分开处理，并为 130（取消）增加分支。
2. 明确每个命令需要的冲突策略；自动化默认使用 `fail`，需要覆盖时显式传 `--on-conflict overwrite` 或 `resize --overwrite`。
3. 不要仅凭退出码 0 判断“已产生输出”：零输入/全部失败同样返回 0 且没有输出；同时检查 stderr 是否含 `[WARNING]` 以及目标文件是否存在。
4. 若依赖旧的页面尺寸或提取文件集合，重新生成并核对输出；可先用 `--raw` 保留透明，或按需传 `--dpi`。
5. 更新 PowerShell 脚本调用环境到 PowerShell 7 并检查退出码；点源调用读取 `Status`/`FailedItems`。
6. 加密 PDF 传入 `--password`；注意本工具不执行 PDF 权限位，请自行确认处理权限。

## 许可证

由于 iText 的许可证限制，本项目使用 [AGPLv3（AGPL-3.0-only）](LICENSE.txt) 发布。

- **对应源代码位置**：AGPL 要求的对应源码即本仓库 **v5.1.2** 标签：<https://github.com/hluica/RanaPdfTool/tree/v5.1.2>。发布包中的版本与 tag `v5.1.2` 一致。
- **第三方通知索引**：[THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md) 逐项列出所有直接和传递依赖的实际名称、版本、许可证标识与链接（含仅测试使用的依赖）。发布包中同时包含 `LICENSE.txt`、`Readme.md` 与本文件。
- **不执行 PDF 权限位**：本工具不把 PDF 的复制、修改、提取等权限位当作访问控制，也不检查这些限制；是否能打开或写入由 PDF 加密层与 iText 的读取能力决定。使用者须确保自己有权处理相关文件。
- **Six Labors 许可说明**：[SixLabors.ImageSharp](https://github.com/SixLabors/ImageSharp) 4.x 采用 **Six Labors Split License**。自 4.x 起，直接依赖该库的项目在构建 Release 版本或执行 `dotnet pack` 时需要有效的 Six Labors 许可证：可将 `sixlabors.lic` 放在项目根目录，或通过 MSBuild 属性 `SixLaborsLicenseKey` 提供。Debug 构建在缺少许可证时仍可完成，但会输出警告。`sixlabors.lic` 是面向程序集范围的社区许可证密钥，保留在受版本控制的公开仓库中，但**不会**打进 NuGet 包。当前密钥的 `ExpiryDateUtc` 为 **2028-01-27**（UTC）；发布工作流在 `dotnet pack` 前调用 `scripts/check-sixlabors-license.sh` 校验到期时间：无法解析或已到期则失败，距到期不足 180 天时输出警告。许可证资格与免费社区许可证的申请方式请参阅 [Six Labors 许可页面](https://sixlabors.com/pricing/)。

## 开发与测试

- 测试项目位于 `tests/RanaPdfTool.Tests`（xUnit，`net10.0`），覆盖 CLI、输出事务、merge、extract、resize、PowerShell 脚本、打包与静态检查、Linux 渲染与性能。
- 本地常规测试：`dotnet test tests/RanaPdfTool.Tests/RanaPdfTool.Tests.csproj -c Release --filter "Category!=Rendering&Category!=Performance"`。
- 渲染测试（Linux，需要 Ghostscript）：`--filter "Category=Rendering"`；性能测试（Linux，需要 `/usr/bin/time -v`）：`--filter "Category=Performance"`。
- CI 在每次 push 与 pull_request 上运行 Windows 与 Linux 的常规测试，并运行 Linux Rendering 与 Linux Performance 作业（macOS 不在当前 CI 矩阵中）；Linux 常规测试作业在构建前执行 `dotnet format --verify-no-changes`，格式不符合 `.editorconfig` 时直接失败。发布仅由 `v*` 标签触发；发布前同样执行格式校验，并校验 tag 与 `<Version>` 一致、Six Labors 许可到期、打包内容、`RanaPdfTool.deps.json` 与 SHA-256。
