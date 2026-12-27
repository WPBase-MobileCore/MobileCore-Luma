# 验证记录

本文件只记录实际执行过的检查。静态解析、工作流检查和协议契约测试均不等同于 C# 编译、APPX 安装、设备或服务端端到端验收。

## 已执行：本地静态与契约检查

执行环境：Linux / proot，无 Windows SDK、MSBuild、.NET Native 工具链或设备。

| 命令 | 实际结果 |
| --- | --- |
| `python3 tests/validate_repository.py` | PASS：包身份未变、XAML 可解析、共享触摸合约存在、品牌 PNG 尺寸正确、未发现明显凭证 |
| `python3 tests/validate_csharp_syntax.py` | PASS：tree-sitter 解析 89 个 C# 文件，无语法错误或 C#7+ out 变量/throw 表达式/元组/本地函数构造；不是语义编译 |
| `python3 -m unittest discover -s tests -p 'test_*.py' -v` | PASS：18 项契约/参考校验测试 |
| `python3 scripts/ci/validate_workflows.py` | PASS：四矩阵、runner 标签、tag 解析、签名边界；PowerShell 未执行 |
| `actionlint 1.7.7`（legacy/UWP-2017 标签配置） | PASS：两个工作流无 lint 错误 |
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

## 明确未执行

- WP8.1 ARM/x86 与 UWP ARM/x86 的 C# 语义编译、XAML 编译、NuGet restore、.NET Native/AOT。
- APPX 生成、PE 架构检查、PackageDependency 满足性、Authenticode 签名、商店上传。
- 真机/模拟器冷启动、权限拒绝、大图、触摸手势、撤销/重做、后台恢复。
- WP8.1 启动根因的真机复验。静态审查已确认首页 `FavoriteStar`/`Share` 枚举会在 WP8.1 XAML 编译或首页解析时阻断，代码已改为 `Favorite`/`Sync`；尚未执行 Windows XAML 编译或设备冷启动。参考：https://learn.microsoft.com/en-us/uwp/api/windows.ui.xaml.controls.symbol 。
- MobileCore OAuth PKCE、DurableTokenStore、账户中心、更新接口。
- Social 注册、模板登记、媒体 resumable upload、share_ref 解析、卡片渲染和发布。
- 跨设备卡片深链导入/打开的端到端验收。源码已通过 `system/public` 解析 share 把 `share_ref` 写入深链，并实现预设导入和成品图片解析页面；服务端 share 语义、模板登记和真机流程尚未验证。
- WP8.1 系统分享面板。此前“WP8.1 没有 `DataTransferManager`”的判断错误；微软官方文档确认 Phone 8.1 需通过按钮调用 `DataTransferManager.ShowShareUI()`。代码已修正，但尚未在 WP8.1 设备上验证。参考：https://learn.microsoft.com/en-us/previous-versions/windows/apps/hh465261(v=win.10) 。

## CI 状态

- `windows-ci.yml` 的 `contracts` job 可在 Ubuntu 执行上述可移植检查。
- Windows 构建 job 需要 `legacy` 与 `UWP-2017` 两个 self-hosted Windows 标签；没有 hosted fallback。
- 仓库 runner API 返回 `total_count: 0`，组织 runner API 需要 `admin:org`，因此在 runner 配置前无法完成真实 Windows 构建。
- 分支推送后的实际 Actions run URL 和结果记录在 `HANDOFF.md`；不得把 queued/failed/skipped 写成 build passed。

本分支提交 `f6241fa` 的 push run 为 https://github.com/WPBase-MobileCore/MobileCore-Luma/actions/runs/52057543390 ：contracts job PASS；runner 标签 job FAIL；matrix prepare 和四个 Windows build job SKIPPED。PR 同步 run 为 https://github.com/WPBase-MobileCore/MobileCore-Luma/actions/runs/52057574679 。
分享/跨设备修复提交 `69b9696` 的 push/PR run 为 https://github.com/WPBase-MobileCore/MobileCore-Luma/actions/runs/52063819740 和 https://github.com/WPBase-MobileCore/MobileCore-Luma/actions/runs/52063823193 ：contracts PASS；runner 标签 FAIL；矩阵 SKIPPED。

## 重新验证命令

```bash
python3 -m pip install 'PyYAML==6.0.3' 'tree-sitter==0.27.0' 'tree-sitter-c-sharp==0.25.1'
python3 tests/validate_repository.py
python3 tests/validate_csharp_syntax.py
python3 -m unittest discover -s tests -p 'test_*.py' -v
python3 scripts/ci/validate_workflows.py
git diff --check
```

Windows Runner 就绪后，以分支手动触发 `Windows package CI`，下载四个矩阵 job 的 `verification.json`、Markdown 报告、APPX 与 `SHA256SUMS`，再分别做 ARM/x86 安装与设备验收。
