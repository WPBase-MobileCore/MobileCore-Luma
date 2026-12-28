# Changelog

## UWP 0.3.18.8 · 2026-12-28

- 针对打开导出面板时报错 0x802B000A 的反馈，填充尺寸列表后再选中原始尺寸，质量滑块在 XAML 加载后创建。
- 常规面板初始化失败时改用系统控件，保留格式、质量、尺寸和原有保存流程。
- 保持 Windows 10 Build 10240 最低版本。未运行应用或进行真机测试。

## UWP 0.3.18.7 · 2026-12-28

- 「关于 Luma」新增磁贴背景选择和宽磁贴预览。光圈保持白色，背景可选透明、深蓝、海蓝、青绿、紫色或珊瑚红。
- 可单独关闭作品统计轮换，保留所选底色。自定义颜色需要系统允许动态磁贴。
- 保持 Windows 10 Build 10240 最低版本。未运行应用或真机测试。

## UWP 0.3.18.6 · 2026-12-28

- 将应用图标、磁贴和启动画面字标改为透明底白色光圈，保留深色启动背景。
- 开始屏幕动态磁贴轮换展示光圈和本机作品统计。可在「关于 Luma」中关闭。
- 保持 Windows 10 Build 10240 最低版本，提供 ARM32 和 x86 包。未运行应用或真机测试。

## UWP 0.3.18.5 · 2026-12-28

- 重构 SplitView 导航、账户页、图库和编辑工具布局，更新 Luma 图标和启动画面。
- 滑块按起始方向锁定操作，纵滑只滚动。手指按住曲线节点约 0.2 秒后可调整曲线。
- 启用 MobileCore 生产客户端，分离基础登录与 Social 分享授权。卡片定义已发布，分享权限待审核。
- 支持 Windows 10 Build 10240 起的 ARM32 和 x86。未执行运行时或真机测试。

## UWP 0.3.18.4 · 2026-12-28

- 最低系统降至 Windows 10 Build 10240，保留原包身份、协议和签名证书。
- 修复启动主题资源查找、导航错误回退、图库异步切换及旧系统命令栏和对话框兼容问题。
- 额外提供 ARM32 和 x86 的微软签名依赖压缩包。桌面验证范围见 docs/compatibility.md。


本文件记录 MobileCore Luma 的可审查变更。条目描述源码能力，不等同于真机或发布验收。

## [Unreleased]

### 品牌与迁移

- 为统一使用组织发布证书，包身份迁移：UWP `MobileCore.Luma` 0.3.18.3，WP8.1 `MobileCore.Luma.WP81` 0.3.18.7，Publisher `CN=MegaApp-UwpProbe-Test`；旧 `CN=LumiaLightroom` 包需先卸载。
- 保留 `PhoneProductId`、本地数据目录和最低系统要求。
- 移除“保留 Identity/Publisher”与“未执行身份迁移”的旧说明。
- 其余品牌说明：

- 产品显示名称统一为 MobileCore Luma（Luma）。
- 更新双平台 Splash、商店/磁贴图标、关于页、程序集描述和导出文件名。
- 保留 Package Identity、Publisher、PhoneProductId、PhonePublisherId 和本地数据目录。

### 启动与稳定性

- 修复 UWP 在 Windows 10 Mobile 15254 上因 `Control.CornerRadius` 不支持而导致的 App 资源解析失败。
- 修复 WP8.1 首页 `FavoriteStar`/`Share` 符号枚举导致的 XAML 编译/导航阻断；UWP 最低 15063 同样避免使用 16299 才加入的 `Share`。
- 将 UWP 异常订阅和诊断日志初始化移到 `InitializeComponent` 之前。
- 崩溃日志改为串行追加；主题、图库和在线服务失败不再阻断首页。
- 移除 WP8.1 Runtime 项目中不适用的 .NET Native Release 标记。
- 图库权限失败提供文件选择器回退；首页内层导航失败提供错误与重试。

### 触摸与编辑

- 两平台共享新的 `TouchSlider` 手势仲裁：按下不改值、阈值后方向锁定、垂直滚动父容器、水平拖动改值。
- 增加 pointer id、捕获失败/丢失、取消、多指、卸载和编辑世代处理。
- 滑块、曲线、焦点和图层拖动合并为一次撤销历史。
- 预览拖动改为低分辨率代理图 leading + trailing 节流，停手后恢复完整效果链。
- 修复 LUT 强度、图层大小/颜色、效果页 Undo 同步和自动虚化异步结果过期写入。

### 预设与分享

- 新增 `luma.preset` v1 结构化预设模型、严格 JSON 编解码、本地存储、收藏和导入/导出。
- 新增 `luma.photo` / `luma.preset` JSON Schema 和 DynamicCardProtocol v2 契约。
- 新增 MobileCore 共享服务接口、UWP SDK 集成和 Social 分享代码；在线能力受独立 App ID / 回调注册配置保护。
- SDK 契约修复：`allowed_actions` 对象/字符串兼容、模板 schema 引用、canonical 2.1 严格校验。
- 修正 WP8.1 系统分享：使用 WP8.1 Runtime 支持的 `DataTransferManager.ShowShareUI()`，不再错误地放弃分享面板。
- 新增 `share_ref` 内容解析 share 与跨设备预设导入/成品图片解析页面。

### 工程与交付

- 新增 WP8.1 ARM/x86 与 UWP ARM/x86 独立 GitHub Actions 矩阵。
- 增加 Runner 标签预检、NuGet/AppX/身份/签名/依赖/PE 架构验证、SHA256、构建报告和受保护 Release 签名。
- 新增品牌资产生成脚本、仓库合约测试和工作流合约测试。
- 新增 README、兼容性矩阵、验证记录和 HANDOFF。

### 已知限制

- 尚未取得 Luma 独立 MobileCore App ID、OAuth 回调 / 协议注册；在线账户和 Social 分享不能宣称已端到端验收。
- 当前仓库没有注册 Runner；组织 Runner 列表受 `admin:org` 权限限制。
- 尚未执行 Windows 编译、APPX 安装、WP8.1/W10M 真机冷启动和真实触摸验收。
