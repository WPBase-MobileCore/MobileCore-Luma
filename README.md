# MobileCore Luma（Luma）

MobileCore Luma 是面向 **Windows Phone 8.1 Runtime AppX** 与 **Windows 10 Mobile/UWP** 的离线优先照片编辑器。两个客户端共享图像处理引擎，支持非破坏性编辑。

## UWP 0.3.18.8

导出面板默认选择 JPG、质量 92 和原始尺寸。若常规面板初始化失败，应用会显示简易导出面板，改用下拉列表选择 JPG 质量。

在「关于 Luma → 磁贴背景」预览并选择透明、深蓝、海蓝、青绿、紫色或珊瑚红。光圈始终为白色。默认透明，由系统绘制底色或壁纸。预览方格仅表示透明。

将 Luma 固定到开始屏幕并允许系统动态磁贴，选中号、宽或大磁贴即可轮换查看作品数量和最近导出日期。小磁贴只显示光圈。在应用内关闭「轮换显示作品统计」会保留底色。若在系统中关闭动态磁贴，则恢复安装包的透明底图标。磁贴不展示照片或文件名，也无需登录。

手机通过左上角菜单展开导航，宽屏可固定侧栏。图库右上角可直接导入照片，空图库可打开样片。编辑工具在窄屏显示于预览下方，在宽屏显示于右侧。点选当前工具或按返回键可收起面板。

## 功能

- 相机胶卷 / 全部图片浏览、排序、缩略图与本地作品库
- 曝光、对比度、光线、色温、色调、饱和度、清晰度、锐化、颗粒和褪色
- RGB / 红 / 绿 / 蓝曲线、LUT、虚化、自动主体虚化、马赛克和暗角
- 裁剪、旋转、文字与贴纸图层、撤销 / 重做
- JPEG / PNG / TIFF 导出和本地作品库
- 版本化用户预设：保存、编辑、收藏、导入、导出和应用
- MobileCore 账户、服务发现、更新检查和 Social 卡片分享为可选在线能力；未登录、离线或服务不可用时不影响本地编辑与导出

## 双平台架构

| 项目 | 运行时 | 架构 | 图像库 |
| --- | --- | --- | --- |
| `LumiaLightroom.Core` | 共享 `.shproj` | — | 模型、编解码、历史、缓存、处理和预设 |
| `LumiaLightroom` | Windows Phone 8.1 Runtime AppX | ARM / x86 | `Win2D.win81 1.21.0` |
| `LumiaLightroom.Win10M` | Windows 10 Mobile / UWP | ARM / x86 | `Win2D.uwp 1.20.0` |

两个客户端保留各自的 XAML 树；共享 `TouchSlider` 和关于页通过链接文件复用。WP8.1 Runtime 与 UWP 是不同运行时，不能混用 Manifest 或 AppX。

## 品牌与升级兼容性

- 显示名称统一为 **MobileCore Luma**，简称为 **Luma**。
- 已更新 Splash、商店/磁贴图标、关于页、程序集描述和导出文件名。
- 为使用组织商店证书签名，包身份已迁移到 `MobileCore.Luma`（UWP）与 `MobileCore.Luma.WP81`（WP8.1），Publisher 统一为 `CN=MegaApp-UwpProbe-Test`。
- 保留 `PhoneProductId`、`PhonePublisherId` 和本地数据目录；旧 `CN=LumiaLightroom` 包不能直接升级，需要先卸载旧版再安装。

- 签名证书主题必须严格等于 `CN=MegaApp-UwpProbe-Test`（与 MobileCore Store、Social 相同）。

## 启动与稳定性

0.3.18.4 将 UWP 最低版本降至 10240。首次安装若提示缺少框架，请从同版 Release 下载对应架构的 Dependencies 压缩包，解压安装缺失的微软签名框架，再安装主 APPX。已装更高版本的框架无需降级。

本分支修复了以下可定位问题：

- UWP 全局按钮样式使用 `Control.CornerRadius`，该 API 自 Windows 10 17763 才存在，会导致 W10M 最终版 15254 在 App 资源解析阶段失败。现改用 `Border.CornerRadius` 模板。
- WP8.1 首页新增导航使用了 `FavoriteStar`（枚举不存在）和 `Share`（SDK 16299 才加入），会在 WP8.1 XAML 编译/首页解析时阻断启动；现改为 `Favorite` 和 `Sync`。这是静态可确认的根因，仍需真机复验。
- WP8.1 导航按钮字体从 Windows 10 的 `Segoe MDL2 Assets` 改为 WP8.1 可用的 `Segoe UI Symbol`，避免缺字。
- UWP 在 `InitializeComponent` 前订阅异常和诊断日志；主题、缓存、图库和在线服务失败不会阻断首页。
- 崩溃日志串行追加，避免并发写丢失。
- WP8.1 项目移除不适用的 .NET Native Release 标记。
- 图库权限被拒绝时显示可直接点按的文件导入回退。
- UWP 首页由 SplitView 直接承载内容。创建页面失败时显示重试入口。

启动日志写入 `LocalState\crash.log`，可通过设备门户取回。日志不得包含令牌、密码或完整授权 URL。

## 触摸交互契约

`Controls/TouchSlider.cs` 是两平台共享实现：

1. 按下只记录手势，不修改数值。
2. 触摸横移至少 8 DIP、鼠标横移至少 3 DIP，且横移超过纵移的 1.5 倍才进入调节。其余手势纵移达到 6 DIP 时锁定滚动，抬手前不再切轴。
3. 水平拖动才修改参数，垂直手势路由到父级 `ScrollViewer`。
4. 轨道点击不跳值；鼠标拖动和键盘方向键 / Home / End / PageUp / PageDown 可用。
5. 跟踪 pointer id、捕获失败、捕获丢失、取消、卸载、多指和编辑世代；撤销或换图后旧手势不能继续写入。
6. 修改图片参数的拖动首次改变数值时记录一次撤销。导出质量不写入图片历史。
7. 拖动期间使用 720px（虚化 480px）代理图做 leading + trailing 节流预览，停手后恢复完整效果链。

触控编辑曲线需先按住节点约 0.2 秒再拖动。直接上下滑动可滚动面板。真机连续纵向滚动验收仍需在 WP8.1 / W10M 设备上执行。

## 用户预设

预设契约位于 [`contracts/luma.preset.schema.json`](contracts/luma.preset.schema.json)，当前为 `schemaVersion=1`：

- 全部支持的标量编辑参数、效果和 4×5 结点 RGB 曲线
- 名称、描述、收藏和本地 GUID
- 不包含原图、私人路径、账户凭证或设备标识
- 严格拒绝未知字段、重复字段、非有限数、越界参数、非法曲线、超限 JSON 和敏感文本
- 本地存储使用临时文件 + 平台替换 API；导入先验证再保存

## MobileCore 与 Social

运行时通过共享接口隔离平台能力：

- UWP 使用正式 `MobileCore-SDK` 的 OAuth、服务发现、更新和动态卡片接口。
- WP8.1 不能直接引用 UAP SDK；必须使用兼容协议适配器，不能借用其他应用身份。
- UWP 基础登录仅申请 `profile.read`、`offline_access`。在分享页单独申请 `content.share`。
- 照片和预设卡片使用 DynamicCardProtocol v2、服务端 `share_ref` 和用户确认后的 Social 草稿流程。
- 确认后创建 `system/public` 内容解析 share，并把 `share_ref` 写入 Luma 深链；接收端可跨设备导入预设或打开成品图片。
- 图片通过正式媒体上传服务处理，不把完整图片 Base64 放入卡片 JSON。
- 分享图片通过重新渲染和 JPEG 编码移除敏感 EXIF，尤其是 GPS；本分支未实现元数据保留选项，未来若提供必须显式 opt-in。
- WP8.1 Runtime 通过 `DataTransferManager.ShowShareUI()` 打开系统分享面板；该 API 不是 UWP 专属。

UWP 生产客户端和 `luma://auth/callback` 已在开发者中心登记。注册表 1.0.1 已发布照片和预设卡片，分享权限在发版时仍待审核。构建 UWP 发布包时使用平台签发的 Client ID 填写本地 `mobilecore.config.json`，参见 [配置示例](mobilecore.config.example.json) 和 [登记记录](contracts/luma-app-registration.json)。WP8.1 单独读取本地 `mobilecore.wp81.config.json`。请勿提交配置或跨平台复用客户端身份。

## 构建

推荐使用 GitHub Actions，普通 CI 不需要签名 Secrets：

- [`.github/workflows/windows-ci.yml`](.github/workflows/windows-ci.yml)：W10M/UWP ARM / x86 未签名 Release。
- [`.github/workflows/windows-wp81-ci.yml`](.github/workflows/windows-wp81-ci.yml)：WP8.1 ARM / x86 独立尝试，失败不会把 UWP CI 标红。
- [`.github/workflows/windows-package.yml`](.github/workflows/windows-package.yml)：两端共享的 Hosted 构建与包校验实现。
- [`.github/workflows/windows-wp81-probe.yml`](.github/workflows/windows-wp81-probe.yml)：在 `windows-2022` 上安装官方 VS2015 Update 3 并验证 WP8.1 targets/SDK 的手动诊断探针。
- [`.github/workflows/windows-release.yml`](.github/workflows/windows-release.yml)：精确 tag + protected environment 的签名发布。

矩阵：

| Runtime | 架构 | Runner | 工具链 |
| --- | --- | --- | --- |
| Windows 10 Mobile / UWP | ARM / x86 | `windows-2022` | VS2022 MSBuild、UAP 10.0.19041.0、.NET Native |
| WP8.1 | ARM / x86 | `windows-2022` | 官方 VS2015 Update 3、MSBuild 14、Phone 8.1 targets |

UWP 与 WP8.1 Hosted 构建均已实际生成 ARM/x86 未签名 APPX。WP8.1 的 Hosted 组合不属于微软官方支持矩阵，因此保留独立工作流、诊断探针和真实日志，不与 UWP 成功状态绑定。

CI 验证 NuGet 还原、AppX Manifest、包身份、签名状态、主程序与 Win2D 原生 DLL 的 PE 架构，以及 UWP Release 的 .NET Native Framework/Runtime 依赖声明。.NET Native 与 VCLibs 属于 Windows/Store 平台框架，不复制为 sibling APPX；`verification.json` 会将它们记录为 `platformFrameworkDependencies`。产物包含主 APPX、`SHA256SUMS.txt`、`verification.json` 和构建报告。

本地 Windows 示例：

```powershell
MSBuild src\LumiaLightroom.Win10M\LumiaLightroom.Win10M.csproj /t:Rebuild /p:Configuration=Release /p:Platform=ARM /p:AppxPackageSigningEnabled=false
```

WP8.1 必须使用 VS2015 / MSBuild 14 的 Phone 8.1 targets；普通 Hosted 镜像不预装，CI 会自动下载并校验官方 VS2015 Update 3 ISO 后安装所需组件，无需手动运行探针。签名证书和密码只通过受保护的 CI Secrets 注入，不得提交到仓库。

## 测试

可在 Linux 执行的轻量检查：

```bash
python3 tests/validate_repository.py
python3 tests/validate_csharp_syntax.py
python3 scripts/ci/validate_workflows.py
python3 -m unittest discover -s tests -p 'test_*.py'
```

这些检查**不代表** Windows 编译、APPX 安装、真机启动、OAuth 或 Social 端到端测试已经通过。真实结果与未验证项见 [`HANDOFF.md`](HANDOFF.md) 和 [`docs/verification.md`](docs/verification.md)。

## 兼容性说明

- WP8.1 最低系统保持 `6.3.1`。
- UWP 0.3.18.4 的 `TargetPlatformMinVersion` 已降至 `10.0.10240.0`，目标 SDK 保持 `10.0.19041.0`。
- 已在 Windows 10 19044 桌面验证 x86 升级和启动。10240 与 W10M ARM 真机尚未验证。
- 详见 [`docs/compatibility.md`](docs/compatibility.md)。

## License

项目尚未选择开源许可证。第三方组件遵循各自许可证。
