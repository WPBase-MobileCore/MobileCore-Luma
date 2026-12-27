# 兼容性矩阵

本矩阵区分“源码/合约检查通过”和“设备/发布验收通过”。没有真实 Windows 构建或设备证据的项目一律标记为未验证。

## 运行时与包身份

| 项目 | WP8.1 Runtime | Windows 10 Mobile / UWP |
| --- | --- | --- |
| 显示名 | MobileCore Luma | MobileCore Luma |
| 程序集 | `LumiaLightroom` | `LumiaLightroom.Win10M` |
| Package Identity Name | `MobileCore.Luma.WP81` | `MobileCore.Luma` |
| Publisher | `CN=MegaApp-UwpProbe-Test` | `CN=MegaApp-UwpProbe-Test` |
| PhoneProductId | `b7e2a1f3-4c5d-6e7f-8a9b-0c1d2e3f4a5b`（保留） | 同左（保留） |
| 最低系统 | `6.3.1`（保留） | `10.0.15063.0`（保留） |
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
| Social 图片/预设卡片 | 协议适配层 + `DataTransferManager` 系统分享 | 正式 SDK + resumable upload + 系统分享 | 依赖开发者平台注册；未端到端验证 |
| 跨设备预设导入/成品图片解析 | `share_ref` 解析 + 共享页面 | `share_ref` 解析 + 共享页面 | 源码已实现；服务端/真机未验证 |
| CI APPX | 独立 `windows-2022` 探针 | `windows-2022` | UWP ARM/x86 已生成未签名 APPX；WP8.1 探针进行中 |

## UWP 最低系统评估

`TargetPlatformMinVersion=10.0.15063.0` 保持不变。目标 SDK `10.0.19041.0` 只是编译 SDK，不等于运行最低系统，但当前 XAML、Win2D 1.20.0、UWP 6.2.14、.NET Native 和 SDK 组合尚未在 15063/15254 上完成安装与冷启动验证，因此不宣称可进一步降低最低系统。

Hosted 编译已在 UAP 19041 + VS2022 + .NET Native 下通过 ARM/x86 Release，证明当前源码和包清单可被该工具链编译；这不等于 15063/15254 设备兼容性已经验收。

## 签名与升级

- PR 构建必须未签名，且不能获得生产 Secrets。
- Release 证书主题必须严格等于 `CN=MegaApp-UwpProbe-Test`（与 MobileCore Store、Social 使用同一张证书）；不匹配时构建失败。
- 本版本已将 Identity/Publisher 迁移到组织身份 `MobileCore.Luma` / `MobileCore.Luma.WP81` / `CN=MegaApp-UwpProbe-Test`，因此与旧 `CN=LumiaLightroom` 包不构成升级关系，需要先卸载旧版再安装；本地数据目录名未变，但旧包数据不会自动迁移。
- 包内 Win2D/VCLibs PE 架构、.NET Native Framework/Runtime 声明和所有非平台 PackageDependency 必须通过 CI 验证。
- UWP 的 .NET Native Framework/Runtime 与 VCLibs 是 Windows/Store 平台框架，Hosted CI 不将其重新打包为 sibling APPX；清单必须声明正确的最低版本，并由 `verification.json` 记录为平台提供。WP8.1 的 sibling 依赖仍按实际产物校验。

## 设备验证矩阵（待执行）

| 设备/系统 | WP8.1 ARM | WP8.1 x86 | W10M ARM | UWP x86 |
| --- | --- | --- | --- | --- |
| 冷启动 / 重复启动 | 未运行 | 未运行 | 未运行 | 未运行 |
| 无网络启动 | 未运行 | 未运行 | 未运行 | 未运行 |
| 拒绝图库权限 | 未运行 | 未运行 | 未运行 | 未运行 |
| 大图加载 | 未运行 | 未运行 | 未运行 | 未运行 |
| 纵向滚动不误触 | 未运行 | 未运行 | 未运行 | 未运行 |
| 水平拖动 / 撤销 / 重做 | 未运行 | 未运行 | 未运行 | 未运行 |
| OAuth / Social / 深链回跳 | 未运行 | 未运行 | 未运行 | 未运行 |
