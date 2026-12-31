# RanaPdfTool 第三方依赖声明（Third-Party Notices）

本文件适用于 **RanaPdfTool 5.0.0**。RanaPdfTool 自身按 AGPL-3.0-only 许可发布，见 [LICENSE.txt](LICENSE.txt)。

本文件列出发布包（`RanaPdfTool.5.0.0.nupkg`）中实际包含的每一个直接依赖与传递依赖及其许可证。
清单由 `dotnet list RanaPdfTool.csproj package --include-transitive` 在还原（`dotnet restore`）后的结果整理，同时与 `obj/project.assets.json` / `packages.lock.json` 核对。

## 随工具分发的依赖（直接与传递）

| 包 | 版本 | 依赖类型 | 许可证 | 许可证链接 |
| --- | --- | --- | --- | --- |
| itext | 9.8.0 | 直接 | AGPL-3.0（另提供商业许可） | [GNU AGPL v3](https://www.gnu.org/licenses/agpl-3.0.html) / [iText 许可](https://itextpdf.com/pricing) |
| itext.bouncy-castle-adapter | 9.8.0 | 直接 | AGPL-3.0 | [GNU AGPL v3](https://www.gnu.org/licenses/agpl-3.0.html) |
| Microsoft.Extensions.DependencyInjection | 10.0.14 | 直接 | MIT | [MIT](https://licenses.nuget.org/MIT) |
| Microsoft.IO.RecyclableMemoryStream | 4.0.1 | 直接 | MIT | [MIT](https://licenses.nuget.org/MIT) |
| NaturalSort.Extension | 4.4.1 | 直接 | MIT | [MIT](https://licenses.nuget.org/MIT) |
| SixLabors.ImageSharp | 4.1.3 | 直接 | Six Labors Split License 1.0（开源场景按 Apache-2.0） | [Six Labors 许可](https://github.com/SixLabors/ImageSharp/blob/main/LICENSE) / [许可与定价](https://sixlabors.com/pricing/) |
| Spectre.Console | 0.57.2 | 直接 | MIT | [MIT](https://licenses.nuget.org/MIT) |
| Spectre.Console.Cli | 0.57.2 | 直接 | MIT | [MIT](https://licenses.nuget.org/MIT) |
| BouncyCastle.Cryptography | 2.7.0 | 传递（经 itext.bouncy-castle-adapter） | MIT | [MIT](https://licenses.nuget.org/MIT) |
| itext.commons | 9.8.0 | 传递（经 itext） | AGPL-3.0 | [GNU AGPL v3](https://www.gnu.org/licenses/agpl-3.0.html) |
| Microsoft.DotNet.PlatformAbstractions | 1.1.0 | 传递 | MIT | [MIT（上游仓库 LICENSE.txt）](https://github.com/dotnet/platform-abstractions/blob/main/LICENSE.txt) |
| Microsoft.Extensions.DependencyInjection.Abstractions | 10.0.14 | 传递 | MIT | [MIT](https://licenses.nuget.org/MIT) |
| Microsoft.Extensions.DependencyModel | 10.0.2 | 传递 | MIT | [MIT](https://licenses.nuget.org/MIT) |
| Microsoft.Extensions.Logging | 5.0.0 | 传递 | MIT | [MIT](https://licenses.nuget.org/MIT) |
| Microsoft.Extensions.Logging.Abstractions | 5.0.0 | 传递 | MIT | [MIT](https://licenses.nuget.org/MIT) |
| Microsoft.Extensions.Options | 5.0.0 | 传递 | MIT | [MIT](https://licenses.nuget.org/MIT) |
| Microsoft.Extensions.Primitives | 5.0.0 | 传递 | MIT | [MIT](https://licenses.nuget.org/MIT) |
| Spectre.Console.Ansi | 0.57.2 | 传递（经 Spectre.Console） | MIT | [MIT](https://licenses.nuget.org/MIT) |
| System.IO.Hashing | 8.0.0 | 传递 | MIT | [MIT](https://licenses.nuget.org/MIT) |
| System.Security.Cryptography.Pkcs | 6.0.5 | 传递 | MIT | [MIT](https://licenses.nuget.org/MIT) |
| System.Security.Cryptography.Xml | 6.0.2 | 传递 | MIT | [MIT](https://licenses.nuget.org/MIT) |

说明：

- 以上 21 个包是 `RanaPdfTool.csproj` 的直接和传递依赖，也是发布 `.nupkg` 中 `RanaPdfTool.deps.json` 记录的运行时依赖。
- `Microsoft.DotNet.PlatformAbstractions` 1.1.0 的 NuGet 包元数据没有声明许可证；按其上游仓库（dotnet/platform-abstractions）的 `LICENSE.txt` 以 MIT 授权。
- `SixLabors.ImageSharp` 4.x 使用 **Six Labors Split License 1.0**：在开源/源代码可获得项目中使用，或作为传递依赖，或符合收入条件的直接依赖时，按 Apache License 2.0 获得许可；其他直接依赖场景需要 Six Labors 商业许可。RanaPdfTool 以 AGPL-3.0 开源发布，并保存了面向程序集范围的社区许可证 `sixlabors.lic`。该文件保留在受版本控制的仓库中，但**不会**被打进 NuGet 包。
- `itext`、`itext.commons` 与 `itext.bouncy-castle-adapter` 由 Apryse Group NV 以 AGPL-3.0（或商业许可）提供；本项目的 AGPL-3.0 许可选择即源于 iText 的许可条件。
- 5.0.0 已从 `RanaPdfTool.csproj` 移除未使用的直接依赖 `Newtonsoft.Json`；它不再是本工具的运行时依赖，也不会出现在发布包中。

## 仅测试项目使用的依赖（不随工具分发）

`tests/RanaPdfTool.Tests/RanaPdfTool.Tests.csproj` 仅用于仓库内的自动化测试，不会打包进 `RanaPdfTool.5.0.0.nupkg`，也不会随工具安装到用户机器上。
下表来自测试项目的 `dotnet list tests/RanaPdfTool.Tests/RanaPdfTool.Tests.csproj package --include-transitive` 结果（其中也包含上面已列出的项目运行时依赖，此处不再重复）。

| 包 | 版本 | 依赖类型 | 许可证 | 许可证链接 |
| --- | --- | --- | --- | --- |
| Microsoft.NET.Test.Sdk | 17.14.1 | 直接（测试） | MIT | [MIT](https://licenses.nuget.org/MIT) |
| xunit | 2.9.3 | 直接（测试） | Apache-2.0 | [Apache-2.0](https://licenses.nuget.org/Apache-2.0) |
| xunit.runner.visualstudio | 3.1.4 | 直接（测试） | Apache-2.0 | [Apache-2.0](https://licenses.nuget.org/Apache-2.0) |
| Microsoft.CodeCoverage | 17.14.1 | 传递（测试） | MIT | [MIT](https://licenses.nuget.org/MIT) |
| Microsoft.TestPlatform.ObjectModel | 17.14.1 | 传递（测试） | MIT | [MIT](https://licenses.nuget.org/MIT) |
| Microsoft.TestPlatform.TestHost | 17.14.1 | 传递（测试） | MIT | [MIT](https://licenses.nuget.org/MIT) |
| Newtonsoft.Json | 13.0.3 | 传递（测试，经 Microsoft.TestPlatform.ObjectModel） | MIT | [MIT](https://licenses.nuget.org/MIT) |
| xunit.abstractions | 2.0.3 | 传递（测试） | Apache-2.0 | [Apache-2.0](https://github.com/xunit/xunit/blob/main/LICENSE) |
| xunit.analyzers | 1.18.0 | 传递（测试） | Apache-2.0 | [Apache-2.0](https://licenses.nuget.org/Apache-2.0) |
| xunit.assert | 2.9.3 | 传递（测试） | Apache-2.0 | [Apache-2.0](https://licenses.nuget.org/Apache-2.0) |
| xunit.core | 2.9.3 | 传递（测试） | Apache-2.0 | [Apache-2.0](https://licenses.nuget.org/Apache-2.0) |
| xunit.extensibility.core | 2.9.3 | 传递（测试） | Apache-2.0 | [Apache-2.0](https://licenses.nuget.org/Apache-2.0) |
| xunit.extensibility.execution | 2.9.3 | 传递（测试） | Apache-2.0 | [Apache-2.0](https://licenses.nuget.org/Apache-2.0) |

## 维护方式

升级依赖后，请重新还原并执行以下命令，确认本文件与 README 的依赖章节同步更新：

```bash
dotnet restore
dotnet list RanaPdfTool.csproj package --include-transitive
dotnet list tests/RanaPdfTool.Tests/RanaPdfTool.Tests.csproj package --include-transitive
```

发布工作流中的 `scripts/verify-nupkg.sh` 会校验包根目录包含本文件，并校验 `RanaPdfTool.deps.json` 中的运行时期望依赖。
