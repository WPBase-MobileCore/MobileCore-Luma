# MobileCore Luma 交付交接

## 分支与 PR

- 续接 PR #3：https://github.com/WPBase-MobileCore/MobileCore-Luma/pull/3 （分支 `restore-mobilecore-luma`）。PR #2 已合并，GitHub 不允许重新打开。
- SDK PR #8 已合并：https://github.com/WPBase-MobileCore/MobileCore-SDK/pull/8 （merge commit `c2180c8`）；Luma submodule 已固定到 `c2180c84212c18f7a7ac77c1909b752bc61bb1f1`。
- 未修改 `main`，未创建或修改现有 Release，未修改证书、Publisher 或包身份。
- 已创建 Release tag `wp81-v0.3.18.6`、`uwp-v0.3.18.2`；此前因 Runner/Secrets 失败，未生成 Release 或签名包。
- 这两个 tag 当前仍指向较早提交 `4eb5677`；正式重跑 Release 前需由维护者确认后移动到最终验证提交，避免构建旧代码。

## 已实现

### 品牌、启动与触摸

- 双端显示名、Splash、商店/磁贴图标、关于页、程序集描述和导出文件名统一为 MobileCore Luma。
- 2026-12-28 为使用组织证书签名，包身份迁移为 `MobileCore.Luma.WP81`（0.3.18.7）与 `MobileCore.Luma`（0.3.18.3），Publisher 为 `CN=MegaApp-UwpProbe-Test`；保留 `PhoneProductId`。
- 旧 `CN=LumiaLightroom` 包不能直接升级，需要先卸载旧版再安装。
- 修复 UWP 在 15063/15254 上因 `Control.CornerRadius` 解析失败而无法启动的确定性问题。
- 异常日志提前订阅并串行写入；主题、图库权限、内层导航和在线配置失败均有隔离/回退。
- 共享 `TouchSlider` 实现按下不改值、10 DIP 主轴仲裁、垂直滚动、pointer id/捕获/取消/世代检查和单次撤销。
- 曲线、焦点/图层拖动加入同类手势契约；LUT/图层/焦点操作修正历史与异步失效处理。

### 预设、分享与跨设备

- 新增 `luma.preset` v1 模型、严格编解码、原子替换式本地存储和双端管理 UI。
- 新增 `luma.photo`、`luma.preset` dynamic card v2 模板、schema、compact 原文和哈希。
- 模板哈希：photo `27d93e150349245b`，preset `5d18facfaac4ae2c`。
- 分享照片只接受 Luma 重新渲染的 JPEG，默认剥离 EXIF/GPS；预览与明确确认后才创建唯一 `share_ref` 草稿，不自动发帖。
- UWP 使用正式 MobileCore SDK；WP8.1 使用同协议、C#6 兼容的本地适配层。
- WP8.1 Runtime 通过 `DataTransferManager.ShowShareUI()` 打开系统分享面板。
- 确认分享后创建 `system/public` 内容解析 share，并把 `share_ref` 写入 Luma 深链；接收端可跨设备导入预设或打开成品图片。

### Hosted CI 与 Release

- 移除 self-hosted 标签、Runner API 和 `Assert-Runner.ps1`；普通 CI 全部使用 GitHub Hosted Runner。
- UWP 与 WP8.1 拆为独立工作流，WP8.1 失败不会把 UWP CI 标红；两端共享 `windows-package.yml` 构建实现。
- UWP ARM/x86 已在 `windows-2022` 上实际完成 C#/XAML、.NET Native、APPX 打包和包校验。
- WP8.1 已在 `windows-2022` 上安装官方 VS2015 Update 3，验证 MSBuild 14、Phone 8.1 targets 和 SDK 注册，并生成 ARM/x86 未签名 APPX；Hosted 组合仍属非官方兼容性尝试。
- CI 校验 Manifest、Identity/Publisher/Version、最低系统、未签名状态、主程序与 Win2D 原生 DLL 的 PE 架构。UWP 的 .NET Native/VCLibs 平台框架记录为 `platformFrameworkDependencies`，不伪造或重打包框架 APPX。
- Release 仅在精确 `wp81-v*` / `uwp-v*` tag 上重建，并在 protected environment 中签名；PFX 临时写入后清理。

## 实际验证结果

完整命令和范围见 [`docs/verification.md`](docs/verification.md)。

- `python3 tests/validate_repository.py`：PASS。
- `python3 tests/validate_csharp_syntax.py`：PASS，91 个 C# 文件无语法错误或 C#7+ 构造；不是语义编译。
- `python3 -m unittest discover -s tests -p 'test_*.py' -v`：18 项，OK。
- `python3 scripts/ci/validate_workflows.py`：PASS。
- `actionlint 1.7.7`：PASS。
- `git diff --check`：PASS。
- SDK 桌面协议测试：156 项 PASS（Actions `52064408670`）。

## GitHub Actions 实际结果

### UWP 已通过

- 成功 run：https://github.com/WPBase-MobileCore/MobileCore-Luma/actions/runs/52115947016 （提交 `e711404`）。
- ARM artifact：https://github.com/WPBase-MobileCore/MobileCore-Luma/actions/runs/52115947016/artifacts/17978628052 （SHA256 `F0A675430504FB4262C24E748BDC52C362AA07D9F8A562B737F0A4693AE4C902`）
- x86 artifact：https://github.com/WPBase-MobileCore/MobileCore-Luma/actions/runs/52115947016/artifacts/17978402823 （SHA256 `FB4666A21F68D77B97816E46A127B9A2B2E79A138A9A07672EE0A4FF5017D9A3`）
- 两架构均生成 `LumiaLightroom.Win10M_0.3.18.2_<arch>.appx`，.NET Native Release 编译、Manifest/Identity/Publisher/Version、未签名状态和 PE 架构校验通过。
- 该产物未签名、未真机安装、未在 W10M 15254 上启动；不能记录为设备验收通过。

### WP8.1 探针

- 工具链探针：https://github.com/WPBase-MobileCore/MobileCore-Luma/actions/runs/52070590289 。官方 VS2015 Update 3 安装成功，Authenticode 有效，MSBuild 14 / WindowsXaml v14.0\\8.1 / WindowsPhoneApp v8.1 SDK 均存在。
- 第一次构建尝试停在 WP8.1 `PhoneIdentity` 的命名空间校验；已修复。
- 第二次探针：https://github.com/WPBase-MobileCore/MobileCore-Luma/actions/runs/52073119661 。已修复 PowerShell 7 下 `MSBuildExtensionsPath` 为空的路径回退。
- 第三次探针：https://github.com/WPBase-MobileCore/MobileCore-Luma/actions/runs/52076779408 。VS2015 安装、targets/SDK 校验均通过，构建在 NuGet restore 阶段因 NuGet 8 不接受 `-Properties` 而停止；已移除该参数。
- 第四次探针：https://github.com/WPBase-MobileCore/MobileCore-Luma/actions/runs/52079329864 。NuGet 8 已能启动 restore，但 MSBuild 14 无法识别其生成的 `PackageReference Version` 属性（MSB4066）。
- 第五次探针：https://github.com/WPBase-MobileCore/MobileCore-Luma/actions/runs/52081447073 暴露 `Find-MSBuild` 在 VS2015 安装后仍优先返回 MSBuild 14；已限制 legacy fallback 仅在显式请求 14.0 时使用。
- 第六次探针：https://github.com/WPBase-MobileCore/MobileCore-Luma/actions/runs/52084673961 的 NuGet restore 成功，构建在项目解析阶段失败于 MSBuild 14 不支持 attribute 形式 `<Content Link="...">`；已改为子元素。
- 第七次探针：https://github.com/WPBase-MobileCore/MobileCore-Luma/actions/runs/52087626220 进入 C# 编译，报告 Newtonsoft.Json、System.Security.Cryptography、`HttpResponseHeaders` 和 Phone picker continuation 类型/引用缺失；已补显式引用与命名空间。
- 第八次探针：https://github.com/WPBase-MobileCore/MobileCore-Luma/actions/runs/52090501271 进入 C# 编译，报告 WP8.1 WinRT 项目不支持 Silverlight `System.Security.Cryptography` / `Microsoft.Phone` 引用；已改为 WinRT 加密与 activation continuation API。
- 第九次探针：https://github.com/WPBase-MobileCore/MobileCore-Luma/actions/runs/52093422256 进一步报告 pointer capture、存储流、分享委托、更新 API 和协议重载差异；已按 WP8.1 WinRT 表面逐项修正。
- 第十次探针：https://github.com/WPBase-MobileCore/MobileCore-Luma/actions/runs/52096782282 进入 C# 编译，因 `PresetPage` 条件编译括号不平衡而停止；已修复，并改用 Newtonsoft.Json 12.0.3 的 WP81 portable 程序集。
- 第十一次探针：https://github.com/WPBase-MobileCore/MobileCore-Luma/actions/runs/52100640053 进入 C# 编译，暴露 Newtonsoft portable 路径写错及 `IJsonValue`、未赋值局部变量、`MessageDialog.Closed` 差异；已修复。
- 第十二次探针：https://github.com/WPBase-MobileCore/MobileCore-Luma/actions/runs/52103706241 进入 C# 编译，仅剩 portable Newtonsoft 不公开 `DuplicatePropertyNameHandling` / `JsonException`；已用读取时重复键检查替代。
- 第十三次探针：https://github.com/WPBase-MobileCore/MobileCore-Luma/actions/runs/52106968293 已完成 WP81 ARM C#/XAML 编译并生成 `LumiaLightroom_0.3.18.6_ARM.appx`；包校验阶段因主 APPX 文件名使用显示名而非 Identity 而停止。已改为读取 AppxManifest Identity 识别主包。
- 第十四次探针：https://github.com/WPBase-MobileCore/MobileCore-Luma/actions/runs/52109963836 已通过。ARM/x86 均生成一个主未签名 APPX，Manifest/Identity/Publisher/Version、最低系统、Win2D 原生 DLL PE 架构和依赖校验通过。
- WP8.1 artifact：https://github.com/WPBase-MobileCore/MobileCore-Luma/actions/runs/52109963836/artifacts/17977870705 。ARM APPX SHA256 `29538FEDE6B8D4E2EF61B00F752978D2D723587ADE3AE852CFCD0956AC677E02`；x86 APPX SHA256 `0F355BCB19813EF08F031D621C3CEA39E6AF3CC75BD153C62BAB7B0C8AB74909`。
- 普通 WP81 CI 已接入同一 VS2015 工具链安装，并已通过：https://github.com/WPBase-MobileCore/MobileCore-Luma/actions/runs/52115946996 （提交 `e711404`）。
- WP81 ARM artifact：https://github.com/WPBase-MobileCore/MobileCore-Luma/actions/runs/52115946996/artifacts/17980106804 （SHA256 `D16365089F1577FC42DD1A5A2311CABACA6DB87ED37DA8F691A055022BF906E1`）；x86 artifact：https://github.com/WPBase-MobileCore/MobileCore-Luma/actions/runs/52115946996/artifacts/17978963964 （SHA256 `7210004541EB080CE2607BF0316EFD8F7C4A6CC36F6E709B6FD53C91F2967CF6`）。

## Release 尝试结果

- WP8.1 tag `wp81-v0.3.18.6`：https://github.com/WPBase-MobileCore/MobileCore-Luma/actions/runs/52064712572 。tag 校验与 contracts PASS；runner 标签 FAIL；构建矩阵和签名发布 SKIPPED。
- UWP tag `uwp-v0.3.18.2`：https://github.com/WPBase-MobileCore/MobileCore-Luma/actions/runs/52064712252 。tag 校验与 contracts PASS；runner 标签 FAIL；构建矩阵和签名发布 SKIPPED。
- 增加 signing preflight 后重跑：WP8.1 https://github.com/WPBase-MobileCore/MobileCore-Luma/actions/runs/52065386833 与 UWP https://github.com/WPBase-MobileCore/MobileCore-Luma/actions/runs/52065386508 均在 `Validate signing secrets` FAIL，后续构建/签名 SKIPPED。
- 仓库仍只有旧 Release `v0.3.17.0`；本次没有产出签名包或新 GitHub Release。
- `release` environment 已限制仅允许 `wp81-v*` / `uwp-v*` tag 部署。
- `MobileCore-Store` 的签名 secret 是 repository scope，不能跨仓库读取或复制。需要维护者将同值 secret 提升为组织 secret 并授权 Luma，或手动复制到 Luma 的 `release` environment。

## 阻塞与未验证

1. **WP8.1 Hosted 组合非官方**：完整构建、ordinary CI 和包校验均已通过，但该组合不属于微软官方支持矩阵。
2. **设备验收未执行**：本地签名包已生成，但 UWP/WP8.1 APPX 未安装、未真机启动。冷启动、权限拒绝、大图、纵向滚动、撤销/重做、OAuth PKCE、媒体 resumable upload、Social 渲染/发布和更新接口都未在设备上运行。
3. **开发者平台登记缺失**：没有 Luma 独立 App ID、ClientId、回调/协议登记或服务端模板记录。`contracts/luma-app-registration.json` 是 `not_submitted` 草稿，不是登记证明。
4. **跨设备解析已实现但未验收**：依赖开发者平台登记、服务端 `system/public` share 语义和真机验证，尚未端到端运行。
5. **身份已迁移**：Identity 已改为 `MobileCore.Luma` / `MobileCore.Luma.WP81`，Publisher 改为 `CN=MegaApp-UwpProbe-Test`，与商店证书一致；旧包需卸载后重装。
6. **Store 签名 secret 不能由 API 直接复用**：需要维护者完成组织/环境级 secret 配置。

## 维护者下一步

1. 在开发者平台提交 `contracts/luma-app-registration.json`，核对服务端返回的模板 compact 原文、哈希、allowed domains 与 open/import/web 策略。
2. 将平台签发的 ClientId/RedirectUri 写入被 gitignore 的 `mobilecore.config.json`；不要提交凭证。
3. 查看最新 WP8.1 探针日志；若失败，按真实错误继续修复，不阻塞 UWP。
4. 将 Store 的 `UWP_PFX_BASE64` / `UWP_PFX_PASSWORD` 同值配置为组织 secret 并授权 Luma，或复制到 Luma `release` environment。
5. 重新触发两个已创建 tag 的 Release，下载对应架构的 `verification.json`、报告、APPX 和 SHA256。
6. 在 WP8.1 ARM/x86 与 W10M/UWP ARM/x86 上执行兼容性矩阵，重点验证 `system/public` 解析 share、跨设备预设导入、成品图片打开和 WP8.1 系统分享面板。
7. 证书主题匹配后才能进入 protected release 签名与商店发布流程。
