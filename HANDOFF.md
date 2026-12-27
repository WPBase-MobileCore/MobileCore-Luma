# MobileCore Luma 交付交接

## 分支与 PR

- Luma PR #2 已合并：https://github.com/WPBase-MobileCore/MobileCore-Luma/pull/2 （merge commit `fa4a805`）。
- SDK PR #8 已合并：https://github.com/WPBase-MobileCore/MobileCore-SDK/pull/8 （merge commit `c2180c8`）。
- Luma `main` 的 submodule 已固定到 SDK merge commit `c2180c84212c18f7a7ac77c1909b752bc61bb1f1`。
- 已创建并推送 Release tag：`wp81-v0.3.18.6`、`uwp-v0.3.18.2`；两次受保护 Release 均因缺少 Runner 失败，未生成 Release 或安装包。

## 已实现

### 品牌与升级

- 双端显示名、Splash、商店/磁贴图标、关于页、程序集描述、导出文件名统一为 MobileCore Luma。
- 2026-12-28 为使用组织证书签名，包身份迁移为 `MobileCore.Luma.WP81`（0.3.18.7）与 `MobileCore.Luma`（0.3.18.3），Publisher 为 `CN=MegaApp-UwpProbe-Test`；保留 `PhoneProductId`。
- 旧 `CN=LumiaLightroom` 包不能直接升级，需要先卸载旧版再安装。

### 启动与触摸

- 修复 UWP 在 15063/15254 上因 `Control.CornerRadius` 解析失败而无法启动的确定性问题。
- 异常日志提前订阅并串行写入；主题、图库权限、内层导航和在线配置失败均有隔离/回退。
- 共享 `TouchSlider` 实现按下不改值、10 DIP 主轴仲裁、垂直滚动、pointer id/捕获/取消/世代检查和单次撤销。
- 曲线、焦点/图层拖动加入同类手势契约；LUT/图层/焦点操作修正历史与异步失效处理。

### 预设与卡片

- 新增 `luma.preset` v1 模型、严格编解码、原子替换式本地存储和双端管理 UI。
- 新增 `luma.photo`、`luma.preset` dynamic card v2 模板、schema、compact 原文和哈希。
- 模板哈希：photo `27d93e150349245b`，preset `5d18facfaac4ae2c`。
- 分享照片只接受 Luma 重新渲染的 JPEG，默认剥离 EXIF/GPS；预览与明确确认后才创建唯一 `share_ref` 草稿，不自动发帖。
- UWP 使用正式 MobileCore SDK；WP8.1 使用同协议、C#6 兼容的本地适配层。

### CI/Release

- WP8.1 ARM/x86 与 UWP ARM/x86 四独立矩阵，`legacy` / `UWP-2017` self-hosted Runner，无 hosted fallback。
- 校验 Manifest、Identity/Publisher/Version、最低系统、Win2D/VCLibs/.NET Native PE 架构、PackageDependency 满足性和未签名状态。
- Release 仅在精确 `wp81-v*` / `uwp-v*` tag 上重建，并在 protected environment 中签名；PFX 临时写入后清理。

## 实际验证结果

完整命令和范围见 [`docs/verification.md`](docs/verification.md)。

- `python3 tests/validate_repository.py`：PASS。
- `python3 tests/validate_csharp_syntax.py`：PASS，89 个 C# 文件无语法错误或 C#7+ out 变量/throw 表达式/元组/本地函数构造；不是语义编译。
- `python3 -m unittest discover -s tests -p 'test_*.py' -v`：18 项，OK。
- `python3 scripts/ci/validate_workflows.py`：PASS。
- `actionlint 1.7.7`：PASS。
- `git diff --check`：PASS。
- SDK 桌面协议测试：156 项 PASS（Actions `52064408670`）；UWP ARM/x86 因 Runner 缺失未执行。

## GitHub Actions 实际结果

- Push run：https://github.com/WPBase-MobileCore/MobileCore-Luma/actions/runs/52057543390 （提交 `f6241fa`）。
- `Validate CI contracts and workflow syntax`：PASS（含仓库检查、89 文件 C# 语法/C#6 构造检查、18 项契约测试、actionlint）。
- `Require self-hosted runner labels`：FAIL，原因是仓库 runner 标签 API 不可查询/没有可用标签；工作流按设计禁止 hosted fallback。
- `Prepare independent matrix` 与四架构 `Release unsigned`：SKIPPED，未产生 APPX，不能记录为构建通过。
- PR 同步 run：https://github.com/WPBase-MobileCore/MobileCore-Luma/actions/runs/52057574679 。
- 分享/跨设备修复提交 `69b9696`：push run https://github.com/WPBase-MobileCore/MobileCore-Luma/actions/runs/52063819740 与 PR run https://github.com/WPBase-MobileCore/MobileCore-Luma/actions/runs/52063823193 均为 contracts PASS、runner 标签 FAIL、矩阵 SKIPPED。

## Release 尝试结果

- WP8.1 tag `wp81-v0.3.18.6`：https://github.com/WPBase-MobileCore/MobileCore-Luma/actions/runs/52064712572 。tag 校验与 contracts PASS；runner 标签 FAIL；构建矩阵和签名发布 SKIPPED。
- UWP tag `uwp-v0.3.18.2`：https://github.com/WPBase-MobileCore/MobileCore-Luma/actions/runs/52064712252 。tag 校验与 contracts PASS；runner 标签 FAIL；构建矩阵和签名发布 SKIPPED。
- 增加 signing preflight 后，两个 tag 已移到 `4eb5677` 并重跑：WP8.1 https://github.com/WPBase-MobileCore/MobileCore-Luma/actions/runs/52065386833 与 UWP https://github.com/WPBase-MobileCore/MobileCore-Luma/actions/runs/52065386508 均在 `Validate signing secrets` FAIL，后续构建/签名 SKIPPED，确认 Luma 当前读不到 Store 的 repository secret。
- 仓库仍只有旧 Release `v0.3.17.0`；本次没有产出 APPX、签名包或新 GitHub Release。
- 已创建 `release` environment，并限制仅允许 `wp81-v*` / `uwp-v*` tag 部署；Release workflow 已在构建前检查签名 secret。
- `MobileCore-Store` 仓库有 `UWP_PFX_BASE64` / `UWP_PFX_PASSWORD` 两个 repository secret，但 GitHub 不允许跨仓库读取或复制 secret 值；Luma 当前没有可用的 repository/organization secret。需要维护者将同值 secret 提升为组织 secret 并授权 Luma，或手动复制到 Luma 的 `release` environment。

## 阻塞与未验证

1. **Windows Runner 缺失**：仓库 `actions/runners` 返回 0；组织 API 需要 `admin:org`。需要配置 `legacy` 与 `UWP-2017` 标签。四架构构建、APPX 检查、签名和设备测试均未执行。
2. **开发者平台登记缺失**：没有 Luma 独立 App ID、ClientId、回调/协议登记或服务端模板记录。`contracts/luma-app-registration.json` 是 `not_submitted` 草稿，不是登记证明。未配置时在线功能明确禁用，本地编辑不受影响。
3. **跨设备解析已实现但未验收**：确认分享后创建 `system/public` 内容解析 share，并将 `share_ref` 写入 Luma 深链；预设可解析后确认导入，照片可解析后预览并打开高清。该流程依赖开发者平台登记、服务端 `system/public` share 语义和真机验证，尚未端到端运行。
4. **WP8.1 系统分享已修正**：WP8.1 Runtime 支持 `DataTransferManager.ShowShareUI()`，微软官方文档明确要求 Phone 8.1 用按钮主动调起分享。此前“WP8.1 没有该 API”的判断错误；本分支已补 WP8.1 `MegaSystemShare` 投影并接入预设/照片分享。参考：https://learn.microsoft.com/en-us/previous-versions/windows/apps/hh465261(v=win.10) 。
5. **真机与协议验收未执行**：冷启动、权限拒绝、大图、纵向滚动、撤销/重做、OAuth PKCE、媒体 resumable upload、Social 渲染/发布、更新接口都未在 Windows/设备上运行。
6. **身份已迁移**：Identity 已改为 `MobileCore.Luma` / `MobileCore.Luma.WP81`，Publisher 改为 `CN=MegaApp-UwpProbe-Test`，与商店证书一致；旧包需卸载后重装。
7. **WP8.1 启动根因已静态定位但未真机复验**：首页导航使用不存在的 `FavoriteStar` 和 WP8.1 不支持的 `Share` 枚举，已改为 `Favorite`/`Sync`。仍需 Windows XAML 编译与设备冷启动确认。
8. **Store 签名 secret 不能由 API 直接复用**：Store 的两个签名 secret 是 repository scope；Luma 的组织 secret 列表为空，当前 token 也不能列组织 secret。GitHub 官方文档说明 repository secret 只在该仓库工作流可用，组织 secret 才会按授权跨仓库共享：https://docs.github.com/en/actions/concepts/security/secrets 。

## 维护者下一步

1. 在开发者平台提交 `contracts/luma-app-registration.json`，核对服务端返回的模板 compact 原文、哈希、allowed domains 与 open/import/web 策略。
2. 将平台签发的 ClientId/RedirectUri 写入被 gitignore 的 `mobilecore.config.json`；不要提交凭证。
3. 将 Store 的 `UWP_PFX_BASE64` / `UWP_PFX_PASSWORD` 同值配置为组织 secret 并授权 Luma，或复制到 Luma `release` environment；然后配置 `legacy` 与 `UWP-2017` self-hosted Runner。
4. 重新触发两个已创建 tag 的 Release，下载四个矩阵的 `verification.json`、报告、APPX 和 SHA256。
5. 在 WP8.1 ARM/x86 与 W10M/UWP ARM/x86 上执行兼容性矩阵，重点验证 `system/public` 解析 share、跨设备预设导入、成品图片打开和 WP8.1 系统分享面板。
6. 证书主题匹配后才能进入 protected release 签名与商店发布流程。
