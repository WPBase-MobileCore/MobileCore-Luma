# Luma 共享契约

本目录只定义可交换数据，不包含照片字节、文件路径、账户、凭证或设备标识。

## 文件

| 文件 | 用途 |
| --- | --- |
| `luma.preset.schema.json` | `luma.preset` v1：29 个 `AdjustmentSettings` 标量、4 条 5 结点 RGB/master 曲线、名称/描述/收藏 |
| `luma.photo.schema.json` | `luma.photo` v1 内容注册信封：尺寸、HTTPS 预览/完整 URL、Luma 深链、可选预设；不是图片本体 |
| `luma.card.v2.schema.json` | MegaApp SDK Dynamic Card Protocol v2 的严格节点/字段子集 |
| `luma.photo.card.v2.json` | 可读的协议 v2 模板原始 JSON |
| `luma.photo.card.v2.compact.json` | 与 builder 输出字段顺序相同的紧凑 JSON，供注册提交 |
| `luma.photo.card.v2.compact.hash` | **无尾随换行**的紧凑文本经 SDK 算法得到的 16 位 hash |
| `luma.preset.card.v2.json` | 预设卡片协议 v2 模板（无图片、无 web 动作） |
| `luma.preset.card.v2.compact.json` | 预设卡片紧凑注册 JSON |
| `luma.preset.card.v2.compact.hash` | 预设卡片无换行紧凑文本的 16 位 hash |
| `template_hash.py` | SDK `ComputeTemplateHash` 的 Python 参考实现 |

## 预设格式与限制

根字段必须精确为 `schemaVersion`、`kind`、`id`、`name`、`description`、`favorite`、`adjustments`、`curves`；任何对象都拒绝未知字段和重复字段。版本只接受整数 `1`，类型只接受 `luma.preset`。`id` 是非空标准 GUID，仅用作本地文件名，不是账户或设备 ID。

`adjustments` 必须一次提供全部 29 个标量，不能依赖旧文件缺省：

- `exposure`、`contrast`、`highlights`、`shadows`、`whites`、`blacks`、`temperature`、`tint`、`saturation`、`vibrance`、`hue`、`splitHighlights`、`splitShadows`、`clarity`、`sharpness`：`[-100,100]`。
- `grain`、`fade`、`blurStrength`、`mosaic`、`vignette`：`[0,100]`。
- `rotationSteps`、`blurMode`：JSON 整数 `[0,3]`；不接受 `1.0`、布尔值或数字字符串。
- `cropLeft/Top/Right/Bottom`：`[0,0.9]`，且左右之和、上下之和均不得超过 `0.95`。
- `focusRadius`：`[5,90]`；`focusX/Y`：`[0,1]`。

四条曲线为 `master/red/green/blue`，每条必须是 `{"points":[{"x":0,"y":0}, ...]}`，恰好 5 个结点。X 严格递增且固定为 `0,0.25,0.5,0.75,1`，Y 为 `[0,1]` 有限数。Y 不要求单调，允许 S 形曲线。

名称 `1..80` 字符且不能全为空白；描述最多 500 字符。文本不得包含控制字符、孤立 UTF-16 代理项、URL/URI scheme、绝对路径、邮箱样式账户或常见凭证键值。预设输入（含文件）最大 **256 KiB**，解析深度最大 16，数组最多 64 项。JSON 禁止 NaN、Infinity、尾随内容、尾逗号、前导零和重复字段。

## 共享 C# API

命名空间为 `LumiaLightroom.Models` / `LumiaLightroom.Services`，C# 6，无 Newtonsoft、无 `Windows.Data.Json`、无 UWP 专用解析 API。

```csharp
var preset = PresetDocument.FromAdjustments(
    PhotoSession.Current.Adjust, "暖阳", "柔和暖色", true);
await PresetStore.Current.SaveAsync(preset);
string json = await PresetStore.Current.ExportAsync(preset.Id);
var imported = PresetCodec.Deserialize(json); // 严格验证
imported.ApplyTo(PhotoSession.Current.Adjust);
```

- `PresetDocument.FromAdjustments` 深拷贝标量和曲线；`ApplyTo` 再次调用 `PresetCodec.Validate` 后应用并触发曲线通知。
- `PresetCodec.Serialize/Deserialize/Validate` 是唯一的编解码与规则入口；失败抛出 `PresetFormatException`，其 `Field` 只含字段路径，不回显敏感输入。
- `PresetStore.LoadAllAsync/FindAsync/SaveAsync/DeleteAsync/ImportAsync/ExportAsync` 均可在 UI 线程调用后 `await`。

## 本地保存与替换语义

文件位于 `ApplicationData.Current.LocalFolder/Presets/<guid>.luma.json`。保存前完成全部验证，然后写同目录唯一 `.tmp`，关闭后替换目标；失败时删除临时文件。进程内用 `SemaphoreSlim` 串行化库操作。损坏文件不会被静默吞掉，`LoadAllAsync` 会抛出契约异常。

- UWP 使用 `StorageFile.MoveAndReplaceAsync(destination)`。
- WP8.1 使用 `StorageFile.MoveAsync(folder, finalName, NameCollisionOption.ReplaceExisting)`；目标不存在时用 `FailIfExists` 移动。

这里依赖平台同目录移动/替换语义；**不承诺额外的断电持久化、跨设备同步或平台未说明的原子性等级**。API 存在性依据 Microsoft 的 [StorageFile.MoveAsync 文档](https://learn.microsoft.com/en-us/uwp/api/windows.storage.storagefile.moveasync?view=winrt-28000)、[MoveAndReplaceAsync 文档](https://learn.microsoft.com/en-us/uwp/api/windows.storage.storagefile.moveandreplaceasync?view=winrt-28000)，以及同时覆盖 Windows 8.1 / Phone 8.1 的 [MoveAsync 用法说明](https://atmarkit.itmedia.co.jp/ait/spv/1506/03/news021.html)。本机没有 Windows SDK，因此未执行 WP8.1/UWP 编译或设备测试；Python 测试只做源码/协议检查，不冒充 C# 测试。

## 照片注册信封

`previewUrl` 与 `fullUrl` 必须是无凭证的 HTTPS URL。参考校验器额外拒绝 localhost、`.local`、私有/回环/链路本地/保留 IP 和非默认端口。`deepLink` 必须为 `luma://photo/<id>`。可选 `preset` 使用同一份严格预设契约。禁止 `image`、`base64`、`path`、`filePath`、`account*`、`deviceId`、`email`、`token` 等字段。

## SDK 协议 v2 动态卡片

模板精确使用 SDK `DynamicCardTemplateBuilder.Build()` 的四个字段：`template_id`、`version`（`x.y.z` 字符串）、`protocol_version:2`、`nodes`。没有 `variables`、`card`、`template_hash` 或 `{{placeholder}}`。

运行时 payload 映射：

| 模板绑定/动作 | payload 来源 |
| --- | --- |
| image `field=preview_image_url` | `photo.previewUrl` |
| text `field=title` | `photo.title` |
| text `field=description` | `photo.description` |
| key_value `field=resolution` | `photo.width × photo.height` 的展示字符串 |
| text `来源：Luma` | 模板常量，不读取账户或设备信息 |
| action `open` | 注册策略中的 `open_app` → `photo.deepLink` |
| action `web` | 注册策略中的 `open_url` → `photo.fullUrl` |

模板只声明 `action_id`；URI 类型由服务端 `ActionPolicies` 与 payload 的 `MegaCardAction` 决定。注册 `luma://` 协议仍是运行时前置条件。

预设卡片 `luma.preset.card` 使用 `title/description/author/parameter_summary` 与 `open/import` 动作，不声明图片或 `web`，因为预设没有媒体 URL 或真实网站 fallback。`author` 应使用用户自定义显示名（例如“我”），`parameter_summary` 由已验证预设生成，不能包含路径或凭证。两个动作均使用 `luma://preset/<guid>`，由注册策略区分打开与导入。其无换行紧凑文本为 520 UTF-8 字节，hash 为 `5d18facfaac4ae2c`。照片卡片声明 `web`，但只有 payload 提供真实 HTTPS `fullUrl` 时才应添加 `web` 动作实例。

### Hash

SDK 算法是 `SHA256(原始 UTF-8 JSON)` 后取前 8 字节的 16 位小写 hex；**不排序、不规范化、不取整对象、不解析后重排**。注册时应保存服务端实际返回的同一份紧凑文本及其 hash。

```bash
# 对当前文件的实际字节计算（pretty 或 compact 均可）
python3 contracts/template_hash.py contracts/luma.photo.card.v2.compact.json
# 校验 --compact 生成的无换行 builder 文本 hash
python3 contracts/template_hash.py contracts/luma.photo.card.v2.compact.json --compact \
  --check contracts/luma.photo.card.v2.compact.hash
```

当前照片卡片无换行紧凑文本为 706 UTF-8 字节，hash 为 `27d93e150349245b`。若提交文件保留换行，实际字节 hash 会是另一个值，应使用第一条命令的结果。

## 测试

```bash
python3 -m unittest discover -s tests -v
```

`tests/reference_validator.py` 是可执行的纯 Python 参考校验器；`tests/test_contracts.py` 覆盖有效数据、全部标量范围、未知/缺失/重复字段、错误版本与类型、NaN/Infinity、超长输入、曲线长度/单调 X、裁剪余量、私有 URL/路径/凭证/身份字段，以及 SDK v2 节点、动作和原始字节 hash。测试不依赖第三方 Python 包。
