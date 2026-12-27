# MobileCore Luma 交付交接

## 分支与 PR

- Luma 分支：`restore-mobilecore-luma`
- Luma PR：https://github.com/WPBase-MobileCore/MobileCore-Luma/pull/2
- SDK 修复分支：`fix-dynamic-card-contract`，提交 `eb189a7`
- SDK PR：https://github.com/WPBase-MobileCore/MobileCore-SDK/pull/8
- Luma submodule 固定到 SDK 提交 `eb189a7`；合并 SDK PR 后应更新 submodule 到合并后的 main 提交并重新跑契约检查。

## 已实现

### 品牌与升级

- 双端显示名、Splash、商店/磁贴图标、关于页、程序集描述、导出文件名统一为 MobileCore Luma。
- 保留 `LumiaLightroom.WP81`、`LumiaLightroom.Win10M`、`CN=LumiaLightroom`、版本号和 `PhoneProductId`。
- 未执行证书、Publisher 或包身份迁移。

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
- `python3 tests/validate_csharp_syntax.py`：PASS，84 个 C# 文件无语法错误；不是语义编译。
- `python3 -m unittest discover -s tests -p 'test_*.py' -v`：18 项，OK。
- `python3 scripts/ci/validate_workflows.py`：PASS。
- `actionlint 1.7.7`：PASS。
- `git diff --check`：PASS。
- SDK schema/`$ref` 静态检查与新增测试源码审查：PASS；未运行 .NET 测试。

## GitHub Actions 实际结果

- Push run：https://github.com/WPBase-MobileCore/MobileCore-Luma/actions/runs/52057543390 （提交 `f6241fa`）。
- `Validate CI contracts and workflow syntax`：PASS（含仓库检查、84 文件 C# 语法/C#6 构造检查、18 项契约测试、actionlint）。
- `Require self-hosted runner labels`：FAIL，原因是仓库 runner 标签 API 不可查询/没有可用标签；工作流按设计禁止 hosted fallback。
- `Prepare independent matrix` 与四架构 `Release unsigned`：SKIPPED，未产生 APPX，不能记录为构建通过。
- PR 同步 run：https://github.com/WPBase-MobileCore/MobileCore-Luma/actions/runs/52057574679 。

## 阻塞与未验证

1. **Windows Runner 缺失**：仓库 `actions/runners` 返回 0；组织 API 需要 `admin:org`。需要配置 `legacy` 与 `UWP-2017` 标签。四架构构建、APPX 检查、签名和设备测试均未执行。
2. **开发者平台登记缺失**：没有 Luma 独立 App ID、ClientId、回调/协议登记或服务端模板记录。`contracts/luma-app-registration.json` 是 `not_submitted` 草稿，不是登记证明。未配置时在线功能明确禁用，本地编辑不受影响。
3. **跨设备深链内容解析未完成**：当前 SDK 没有按 `clientContentId` 读取内容的公开 API，`open_app` 动作也不携带服务端 `share_ref`。当前深链只实现本机按类型回到预设/图库；不能宣称跨设备打开高清照片或导入预设已经完成。
4. **WP8.1 分享面板缺失**：WP8.1 没有 UWP `DataTransferManager`。WP8.1 可创建 `share_ref` 草稿并显示引用，但发布入口依赖 MobileCore Social 客户端。
5. **真机与协议验收未执行**：冷启动、权限拒绝、大图、纵向滚动、撤销/重做、OAuth PKCE、媒体 resumable upload、Social 渲染/发布、更新接口都未在 Windows/设备上运行。
6. **身份迁移未执行**：若组织证书主题不等于 `CN=LumiaLightroom`，必须停止发布并设计迁移；不能临时改 Identity/Publisher。

## 维护者下一步

1. 审查并合并 SDK PR，更新 Luma submodule 指向合并提交。
2. 在开发者平台提交 `contracts/luma-app-registration.json`，核对服务端返回的模板 compact 原文、哈希、allowed domains 与 open/import/web 策略。
3. 将平台签发的 ClientId/RedirectUri 写入被 gitignore 的 `mobilecore.config.json`；不要提交凭证。
4. 配置两个 self-hosted Runner，手动触发分支 CI，下载四个矩阵的 `verification.json`、报告、APPX 和 SHA256。
5. 在 WP8.1 ARM/x86 与 W10M/UWP ARM/x86 上执行兼容性矩阵，补齐跨设备深链解析契约后再声称该能力完成。
6. 证书主题匹配后才能进入 protected release 签名与商店发布流程。
