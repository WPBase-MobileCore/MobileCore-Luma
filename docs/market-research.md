# 修图 App 市场调研（2026-07）

## 调研对象与核心发现

### 国际阵营

| App | 定位 | 核心竞争力 |
|---|---|---|
| **Lightroom Mobile** | 专业 RAW 编辑 | 一键预设 + 专业滑块调色、AI 主体蒙版（3 秒抠出人像发丝级边缘）、降噪、Adobe 云生态 |
| **Snapseed** | 免费快修 | 完全免费无水印、手势操作流、非破坏性编辑、局部选择性调整 |
| **VSCO** | 胶片美学 | 胶片模拟是行业标杆（Kodak Portra 级别的肤色还原）、艺术化预设 |

### 国内阵营（本项目交互重点参考）

| App | 最受欢迎功能 |
|---|---|
| **醒图** | 滤镜、**贴纸**（蝴蝶/复古爱心/像素风）、**文字**、涂鸦、翻转缩放、特色边框（复古电脑屏/CD 封面/车窗后视镜）；**工具平级化的底部菜单**：调色、滤镜、贴纸、文字各占一个独立入口 |
| **美图秀秀** | 贴纸+文字（素材库每日更新）、**马赛克遮挡隐私**、涂鸦笔、抠图，所有工具无需切换 App |

## 结论 → 本项目功能映射

| 市场验证的需求 | 本项目落地（本次已实现） |
|---|---|
| 工具平级入口（醒图 IA） | Pivot 六标签：图库 / 调色 / 效果 / 图层 / 滤镜 / 导出 |
| 滤镜 + 强度调节（全员标配） | 9 个内置 LUT 预设（调色参数近似）+ 0-100 强度实时混合 |
| 贴纸 + 文字（醒图/美图核心） | 文字/emoji 贴纸图层，画布直接拖动定位，大小/颜色可调，导出合成 |
| 马赛克遮隐私（美图秀秀） | 马赛克强度滑块（像素化） |
| 人像背景虚化（Lightroom AI 蒙版的平民版） | **自动对焦虚化**：U²-Net 轻量版主体分割（开源 Apache-2.0）+ WinML 本机推理，主体清晰背景虚化；另有圆形/移轴手动模式 |
| 一键增强（Lightroom 预设心智） | CommandBar「增强」一键调色 |
| 原图对比（全员标配） | 预览右上角「原图」开关 |
| 胶片感（VSCO） | 「胶片」「复古」预设含褪色（提黑压白）处理 + 暗角 |

## 技术选型说明：自动对焦虚化

- 模型：**U²-Net-P**（u2netp.onnx，4.4MB，[Apache-2.0](https://github.com/xuebinqin/U-2-Net)），取自 [rembg](https://github.com/danielgatis/rembg) 发布的标准转换版
- 推理：系统内置 **Windows.AI.MachineLearning (WinML)**，零额外依赖；CPU 推理（避免与 XAML 合成器抢 GPU）
- 流程：320×320 归一化输入 → 显著性掩膜 → min-max 归一化 → 羽化 → AlphaMask 合成（主体清晰 + 背景高斯虚化）
- 兜底：WinML 不可用 / 模型加载失败 / 推理异常 → 自动回退圆形虚化，不崩不卡

## 未来可做（按市场价值排序）

1. **特色边框**（醒图差异化：复古 CRT / CD 封面样式）— 纯 XAML/Win2D 绘制，成本低
2. **.cube LUT 真实解析**（Filters 页导入按钮已预留）— 3D LUT 通过 Win2D TableTransfer3DEffect 应用
3. 局部调整笔刷（Snapseed 核心）— 需要蒙版绘制交互，成本中
4. 涂鸦笔（美图）— InkCanvas 叠加即可，成本低
5. RAW/DNG 解码（App 定位所在）— Windows.Graphics.Imaging 原生支持部分 RAW，成本中

## 资料来源

- [Amateur Photographer: Best photo apps 2026](https://amateurphotographer.com/round-ups/best-photo-apps-for-phones/)
- [DroidLore: Lightroom, Snapseed, VSCO Compared](https://droidlore.com/photo-video/photo-video-apps-editing)
- [Snapseed vs Lightroom Mobile](https://en.androidguias.com/Editor-battle:-Snapseed-vs.-Lightroom-Mobile---which-is-the-best/)
- [Skylum: Snapseed vs Lightroom](https://skylum.com/blog/lightroom-vs-snapseed)
- [醒图 App 功能介绍](https://www.32r.com/app/104083.html)
- [美图秀秀官方功能页](https://pc.meitu.com/)
