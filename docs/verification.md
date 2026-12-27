# 验证记录

本文件只记录实际执行过的检查。静态解析、工作流检查和协议契约测试均不等同于 C# 编译、APPX 安装、设备或服务端端到端验收。

## 已执行：本地静态与契约检查

执行环境：Linux / proot，无 Windows SDK、MSBuild、.NET Native 工具链或设备。

| 命令 | 实际结果 |
| --- | --- |
| `python3 tests/validate_repository.py` | PASS：包身份未变、XAML 可解析、共享触摸合约存在、品牌 PNG 尺寸正确、未发现明显凭证 |
| `python3 tests/validate_csharp_syntax.py` | PASS：tree-sitter 解析 89 个 C# 文件，无语法错误或 C#7+ out 变量/throw 表达式/元组/本地函数构造；不是语义编译 |
| `python3 -m unittest discover -s tests -p 'test_*.py' -v` | PASS：18 项契约/参考校验测试 |
| `python3 scripts/ci/validate_workflows.py` | PASS：UWP/WP81 独立工作流、两架构矩阵、tag 解析、签名边界；PowerShell 未执行 |
| `actionlint 1.7.7` | PASS：CI、WP81 CI、共享包构建、Release 与 WP81 探针工作流无 lint 错误 |
| `git diff --check` | PASS：无空白错误 |
| `contracts/template_hash.py ... --compact --check` | PASS：photo `27d93e150349245b`、preset `5d18facfaac4ae2c` |

测试覆盖的重点包括：

- `luma.preset` v1 的严格字段、29 个标量、4×5 曲线、恶意文本、重复/未知字段、NaN/Infinity、大小限制和隐私字段拒绝。
- `luma.photo` 内容信封的 HTTPS/参考校验、私有地址拒绝、GUID 深链和可选预设。
- SDK dynamic card v2 四字段、动作策略、模板原始 UTF-8 compact 字节 SHA-256 前 8 字节哈希。
- 双端项目共享文件登记、清单 Identity/Publisher/PhoneProductId 保留、品牌资产尺寸和明显凭证扫描。
- WP8.1 `DataTransferManager` 系统分享接入、跨设备 `share_ref` 深链、只读 resolver、共享照片页面和 WP8.1 Symbol/字体兼容断言。

## SDK 修复

- MobileCore-SDK 分支 `fix-dynamic-card-contract`，提交 `eb189a7`。
- PR：https://github.com/WPBase-MobileCore/MobileCore-SDK/pull/8
- 已执行：schema JSON/本地 `$ref` 检查、新增 5 个 xUnit Fact 的源码审查、`git diff --check`。
- 未执行：`dotnet test`、UWP SDK 构建、设备 OAuth/卡片解析。本机没有 .NET/Windows 工具链。

## 已执行：GitHub Hosted Windows 构建

- UWP ARM/x86 已在 `windows-2022` 上完成 NuGet restore、C#/XAML 编译、.NET Native、APPX 打包和包校验。
- 成功 run：https://github.com/WPBase-MobileCore/MobileCore-Luma/actions/runs/52115947016 （提交 `e711404`）。
- ARM artifact：https://github.com/WPBase-MobileCore/MobileCore-Luma/actions/runs/52115947016/artifacts/17978628052 （SHA256 `F0A675430504FB4262C24E748BDC52C362AA07D9F8A562B737F0A4693AE4C902`）；x86 artifact：https://github.com/WPBase-MobileCore/MobileCore-Luma/actions/runs/52115947016/artifacts/17978402823 （SHA256 `FB4666A21F68D77B97816E46A127B9A2B2E79A138A9A07672EE0A4FF5017D9A3`）。
- 两个架构均生成 `LumiaLightroom.Win10M_0.3.18.2_<arch>.appx`，校验为未签名，Identity/Publisher/Version/最低系统保持不变，主程序和 Win2D 原生 DLL 的 PE 架构匹配。
- `.NET Native Framework/Runtime` 与 `VCLibs` 是平台框架；Hosted 镜像只带旧版 ExtensionSDK，不能据此重打包或伪造 1.7 框架。CI 明确记录 `platformFrameworkDependencies`，不把它们作为 sibling APPX 分发。
- WP8.1 官方 VS2015 Update 3 已在 `windows-2022` 探针中成功安装，Authenticode 校验通过，MSBuild 14、WindowsXaml v14.0\\8.1 targets 和 WindowsPhoneApp v8.1 SDK 均存在。第三次探针 https://github.com/WPBase-MobileCore/MobileCore-Luma/actions/runs/52076779408 暴露 NuGet 8 不接受旧 `-Properties`；第四次 https://github.com/WPBase-MobileCore/MobileCore-Luma/actions/runs/52079329864 暴露 MSBuild 14 无法评估 NuGet 8 的 `PackageReference` restore targets；第五次 https://github.com/WPBase-MobileCore/MobileCore-Luma/actions/runs/52081447073 暴露 MSBuild 选择回退问题；第六次 https://github.com/WPBase-MobileCore/MobileCore-Luma/actions/runs/52084673961 restore 成功但项目 Link 元数据不兼容；第七次 https://github.com/WPBase-MobileCore/MobileCore-Luma/actions/runs/52087626220 进入 C# 编译并报告缺失引用/命名空间；第八次 https://github.com/WPBase-MobileCore/MobileCore-Luma/actions/runs/52090501271 与第九次 https://github.com/WPBase-MobileCore/MobileCore-Luma/actions/runs/52093422256 暴露 WP8.1 WinRT 与 Silverlight/.NET API 差异；第十次 https://github.com/WPBase-MobileCore/MobileCore-Luma/actions/runs/52096782282 暴露条件编译括号问题；第十一次 https://github.com/WPBase-MobileCore/MobileCore-Luma/actions/runs/52100640053 暴露 Newtonsoft portable 路径和剩余 API 差异；第十二次 https://github.com/WPBase-MobileCore/MobileCore-Luma/actions/runs/52103706241 暴露 portable Newtonsoft API 差异。第十三次 https://github.com/WPBase-MobileCore/MobileCore-Luma/actions/runs/52106968293 已生成真实 WP81 ARM APPX，但主包识别失败；第十四次 https://github.com/WPBase-MobileCore/MobileCore-Luma/actions/runs/52109963836 已通过完整 ARM/x86 构建与包校验。
- WP8.1 artifact：https://github.com/WPBase-MobileCore/MobileCore-Luma/actions/runs/52109963836/artifacts/17977870705 。ARM APPX SHA256 `29538FEDE6B8D4E2EF61B00F752978D2D723587ADE3AE852CFCD0956AC677E02`；x86 APPX SHA256 `0F355BCB19813EF08F031D621C3CEA39E6AF3CC75BD153C62BAB7B0C8AB74909`。两架构均生成一个主未签名 APPX，Manifest/Identity/Publisher/Version、最低系统、Win2D 原生 DLL PE 架构和依赖校验通过。Hosted 组合仍属非官方兼容性尝试。
- 普通 WP81 CI 也已通过：https://github.com/WPBase-MobileCore/MobileCore-Luma/actions/runs/52115946996 （提交 `e711404`）。ARM artifact https://github.com/WPBase-MobileCore/MobileCore-Luma/actions/runs/52115946996/artifacts/17980106804 （SHA256 `D16365089F1577FC42DD1A5A2311CABACA6DB87ED37DA8F691A055022BF906E1`）；x86 artifact https://github.com/WPBase-MobileCore/MobileCore-Luma/actions/runs/52115946996/artifacts/17978963964 （SHA256 `7210004541EB080CE2607BF0316EFD8F7C4A6CC36F6E709B6FD53C91F2967CF6`）。

## 明确未执行

- APPX 安装、真机启动、Authenticode 签名、商店上传。
- 真机/模拟器冷启动、权限拒绝、大图、触摸手势、撤销/重做、后台恢复。
- WP8.1 启动根因的真机复验。首页 `FavoriteStar`/`Share` 枚举已改为 `Favorite`/`Sync`，WP8.1 XAML 编译已通过；尚未执行设备冷启动。参考：https://learn.microsoft.com/en-us/uwp/api/windows.ui.xaml.controls.symbol 。
- MobileCore OAuth PKCE、DurableTokenStore、账户中心、更新接口。
- Social 注册、模板登记、媒体 resumable upload、share_ref 解析、卡片渲染和发布。
- 跨设备卡片深链导入/打开的端到端验收。源码已通过 `system/public` 解析 share 把 `share_ref` 写入深链，并实现预设导入和成品图片解析页面；服务端 share 语义、模板登记和真机流程尚未验证。
- WP8.1 系统分享面板。此前“WP8.1 没有 `DataTransferManager`”的判断错误；微软官方文档确认 Phone 8.1 需通过按钮调用 `DataTransferManager.ShowShareUI()`。代码已修正，但尚未在 WP8.1 设备上验证。参考：https://learn.microsoft.com/en-us/previous-versions/windows/apps/hh465261(v=win.10) 。

## CI 状态

- 普通 CI 不读取签名 Secrets；UWP 与 WP8.1 使用独立工作流，WP8.1 失败不会影响 UWP 结果。
- Release 仅在精确 `wp81-v*` / `uwp-v*` tag 上运行，并在 protected `release` environment 中校验 Store 提供的签名 Secrets。
- 不得把 queued/failed/skipped 写成 build passed；最终 run 与 artifact 链接记录在 `HANDOFF.md`。

## 重新验证命令

```bash
python3 -m pip install 'PyYAML==6.0.3' 'tree-sitter==0.27.0' 'tree-sitter-c-sharp==0.25.1'
python3 tests/validate_repository.py
python3 tests/validate_csharp_syntax.py
python3 -m unittest discover -s tests -p 'test_*.py' -v
python3 scripts/ci/validate_workflows.py
git diff --check
```

在 GitHub Actions 手动触发 `Windows package CI` 或 `WP81 package CI`，下载对应架构的 `verification.json`、Markdown 报告、APPX 与 `SHA256SUMS`，再分别做 ARM/x86 安装与设备验收。
