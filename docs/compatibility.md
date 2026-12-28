# 兼容性矩阵

本矩阵区分“源码/合约检查通过”和“设备/发布验收通过”。没有真实 Windows 构建或设备证据的项目一律标记为未验证。

## 运行时与包身份

| 项目 | WP8.1 Runtime | Windows 10 Mobile / UWP |
| --- | --- | --- |
| 显示名 | MobileCore Luma | MobileCore Luma |
| 程序集 | `MobileCore.Luma.WP81` | `MobileCore.Luma` |
| Package Identity Name | `MobileCore.Luma.WP81` | `MobileCore.Luma` |
| Publisher | `CN=MegaApp-UwpProbe-Test` | `CN=MegaApp-UwpProbe-Test` |
| PhoneProductId | `b7e2a1f3-4c5d-6e7f-8a9b-0c1d2e3f4a5b`（保留） | 同左（保留） |
| 最低系统 | `6.3.1`（保留） | `10.0.10240.0`（UWP 0.3.18.4 起） |
| 目标 SDK | Windows Phone 8.1 | UAP `10.0.19041.0`（保留） |
| 架构 | ARM32 / x86 | ARM32 / x86 |
| 图像库 | `Win2D.win81 1.21.0` | `Win2D.uwp 1.20.0` |
| Release AOT | 不适用；已移除错误标记 | .NET Native（保留） |

## 功能兼容

| 功能 | WP8.1 | UWP | 证据状态 |
| --- | --- | --- | --- |
| 本地图库、编辑、曲线、效果、导出 | 共享核心 + 客户端 UI | 共享核心 + 客户端 UI | 源码存在；真机未验证 |
| 方向锁定触摸滑块 | 共享 `TouchSlider` | 共享 `TouchSlider` | 合约检查通过；真机未验证 |
| 曲线 / 焦点 / 图层单指拖动 | pointer id + 阈值 + 历史 | pointer id + 阈值 + 历史 | 静态检查通过；真机未验证 |
| 用户预设 v1 | 共享模型/编解码/存储 | 共享模型/编解码/存储 | 17 项 Python 契约测试通过；UWP C#/XAML 已编译 |
| 关于页、品牌资源 | 共享实现 | 链接共享实现 | XML/PNG 尺寸检查通过 |
| MobileCore OAuth | WP81 协议适配层 | 正式 UAP SDK | 源码/静态审查；未端到端验证 |
| Social 图片/预设卡片 | 协议适配层 + `DataTransferManager` 系统分享 | 正式 SDK + resumable upload + 系统分享 | UWP 已登记，分享权限待审，未端到端验证 |
| 跨设备预设导入/成品图片解析 | `share_ref` 解析 + 共享页面 | `share_ref` 解析 + 共享页面 | 源码已实现；服务端/真机未验证 |
| CI APPX | 独立 `windows-2022` 探针 | `windows-2022` | UWP ARM/x86 已生成未签名 APPX；WP8.1 探针进行中 |

## UWP 0.3.18.5

在 Windows 10 19044 上，0.3.18.4 点击账户后进程退出。系统事件记录 SharedLibrary.dll 异常 0x00001007，托管日志未记录对应异常，无法确认唯一根因。0.3.18.5 移除中间宿主页和嵌套 Frame，改用 SplitView 加载内容，账户初始化、授权和回调错误在页内显示。此次只进行了 Release 构建与签名，未执行桌面、手机或 OAuth 登录测试。

## UWP 最低系统评估

UWP 0.3.18.4 使用 19041 编译 SDK，以 10240 为最低目标，还原 UAP 10.0.10240、Microsoft.NETCore.UniversalWindowsPlatform 5.4.4 和 .NET Native Compiler 1.7.1。发布包依赖 .NET Native Framework/Runtime 1.7（最低 1.7.25531.0）和 VCLibs 140（最低 14.0.22929.0）。同架构的微软签名框架随 Release 单独提供。

在 Windows 10 19044 上，旧版 0.3.18.3 空图库和样片图库均可启动，但每次启动都会记录缺少 EditorCommandBarBrush 的异常。该异常已被捕获，无法据此断定所有设备的闪退原因。旧版 CommandBar.DefaultLabelPosition 和 ContentDialog.CloseButtonText 分别依赖通用 API 合约 v3、v4，在 10240 不可用。新版移除了这些依赖，修复了资源作用域、导航失败处理和图库切换时的异步竞争。

2026-12-28 本地 VS2017 构建并签名 ARM/x86。桌面 x86 从 0.3.18.3 升级后可显示样片，连续切换图库来源五轮后成功打开编辑器。清理样片后三次冷启动进程均有响应，crash.log 无新增。尚未在 10240 或手机实机执行。

## 签名与升级

- PR 构建必须未签名，且不能获得生产 Secrets。
- Release 证书主题必须严格等于 `CN=MegaApp-UwpProbe-Test`（与 MobileCore Store、Social 使用同一张证书）；不匹配时构建失败。
- 本版本已将 Identity/Publisher 迁移到组织身份 `MobileCore.Luma` / `MobileCore.Luma.WP81` / `CN=MegaApp-UwpProbe-Test`，因此与旧 `CN=LumiaLightroom` 包不构成升级关系，需要先卸载旧版再安装；本地数据目录名未变，但旧包数据不会自动迁移。
- 包内 Win2D/VCLibs PE 架构、.NET Native Framework/Runtime 声明和所有非平台 PackageDependency 必须通过 CI 验证。
- UWP 的 .NET Native Framework/Runtime 与 VCLibs 是 Windows/Store 平台框架，Hosted CI 不将其重新打包为 sibling APPX；清单必须声明正确的最低版本，并由 `verification.json` 记录为平台提供。WP8.1 的 sibling 依赖仍按实际产物校验。

## 设备验证矩阵（待执行）

| 设备/系统 | WP8.1 ARM | WP8.1 x86 | W10M ARM | UWP x86 |
| --- | --- | --- | --- | --- |
| 冷启动 / 重复启动 | 未运行 | 未运行 | 未运行 | 19044 通过，10240 未运行 |
| 无网络启动 | 未运行 | 未运行 | 未运行 | 未运行 |
| 拒绝图库权限 | 未运行 | 未运行 | 未运行 | 未运行 |
| 大图加载 | 未运行 | 未运行 | 未运行 | 未运行 |
| 纵向滚动不误触 | 未运行 | 未运行 | 未运行 | 未运行 |
| 水平拖动 / 撤销 / 重做 | 未运行 | 未运行 | 未运行 | 未运行 |
| OAuth / Social / 深链回跳 | 未运行 | 未运行 | 未运行 | 未运行 |
