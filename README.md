# 聪音陪伴扩展 · Satone Companion Suite

面向 Windows Steam 版《放松时光：与你共享 Lo-Fi 故事》的非官方模组套件。首个公开预览版为 **v0.1.0**，其中触碰模组为 **0.7.0**。基础对话由 AIChat 提供，本套件把聪音的游戏状态、动作、通话和可选的手机私聊接入对话。

## 下载

从根目录下载 [Windows 发布包](satone-companion-suite-v0.1.0.zip)。解压后按照下文安装。可用 [SHA-256 校验文件](SHA256SUMS.txt) 检查 ZIP。

## 功能

| 功能 | 使用方式 |
| --- | --- |
| 游戏上下文 | 可以接着聪音刚才的原生发言聊天，询问番茄钟、剩余时长、当前景观等。景观信息在换景或谈及时使用。 |
| 房间互动 | 在头上按住约 1.15 秒，或按住左键在头部左右滑动。聪音会面向玩家、闭眼微笑。轻碰手时伸对应的手，轻碰上身时有缩身、低头和恢复的害羞过渡。剧情入口仍在原提示图标。 |
| 对话动作 | 在书桌空闲时可试「点点头」「思考一下」「摸摸我的头」。可在游戏按 `Ctrl+Shift+F8` 查编号、试播并记录结果。专注或剧情时部分动作暂停。 |
| 游戏内通话 | 支持麦克风识别、发送前查看识别文字、语音合成和近似口型。通话里可打开摄像头预览，手动发送画面。兼容的视觉端点还可处理周期画面和明显变化。 |
| 作息与记忆 | 有本地时间、作息、共度手记和可选星汐记忆。星汐按配置的时间汇总近期对话，有重要性和遗忘规则。 |
| 可选手机私聊 | 复用现有 Coopanion 手机框架，支持文字先到、语音后到、发送单张图片、识曲及切歌、换景、久未说话时的主动陪伴。 |

## 安装

已验证环境为 Windows x64、Steam build **26941692**、BepInEx **5.4.23.6** 和 AIChat **1.11.0**。参考 [Steam 游戏页](https://store.steampowered.com/app/3548580/)、[BepInEx 发布页](https://github.com/BepInEx/BepInEx/releases/tag/v5.4.23.6)、[AIChat 发布页](https://github.com/qzrs777/AIChat/releases/tag/1.11.0)。

1. 退出游戏，备份存档、游戏目录里的 `BepInEx/plugins` 和 `BepInEx/config`。在 Steam 的游戏属性里选「已安装文件 → 浏览」，定位到游戏根目录。
2. 根据上游说明安装 BepInEx x64 和 AIChat。AIChat 的 `AIChat.dll` 与随附的 `Newtonsoft.Json.dll` 放入 `BepInEx/plugins`，可放在该目录的 AIChat 子目录。有旧版时保留一份相同插件标识的 DLL。
3. 把发布包的 `BepInEx/plugins` 合并进游戏的同名目录。更新时移走同名旧 DLL 或已安装的重复副本。要复用已经验收的动作编号，可将 `examples/SatoneActionReviews.json` 复制进游戏的 `BepInEx/config`。若已有验收表，保留自己的表或按编号合并。
4. 启动游戏，在 AIChat 设置里填写你自己的 API 地址、密钥和模型名称。先关掉 `EnableTTS` 和 `LaunchTTSService` 做一轮文字对话，再试房间触碰及独立回复。可参考 `公开提示词模板`（见发布包）。密钥填写在本地配置。
5. 开语音前，先确认本地 TTS 服务已启动，AIChat 内的地址和参考音频可用。可选用 `GPT-SoVITS 项目](https://github.com/RVC-Boss/GPT-SoVITS)。游戏内进入 AIChat 持续通话后，再使用摄像头按钮。手机功能按 [手机与星汐接入说明`（见发布包） 配置。

`BepInEx/LogOutput.log` 可检查插件版本和启动结果。文字失败时先核对 API 地址和模型名。语音失败时先确认 TTS 服务和参考音频。摄像头可预览但识别失败时，检查实际端点的图像输入能力。能处理普通文字的端点仍可能需要另设视觉端点。

卸载时退出游戏，从 `BepInEx/plugins` 移走本套件的 DLL。需要回到原配置时，从备份恢复对应插件和配置。手记和聊天数据请先单独备份。

## 包内文件

- `BepInEx/plugins/` 中有 11 个本套件插件 DLL 和校验清单。
- `src/game/` 是插件 C# 源码和动作索引。
- `src/phone/` 是聪音的手机桥接、语音适配、星汐和识曲模块。需复用具备认证与配对的现有 Coopanion 主应用。
- `examples/` 提供公开版提示词、去掉备注和时间的动作验收结果，以及星汐配置样例。
- `docs/` 包含动作、手机、验证范围及免责声明。
- `tools/Build-Plugins.ps1` 可使用本机合法安装的游戏、BepInEx 和 AIChat 重编译全部插件。运行时指定 `-GameRoot`、`-AiChatDir` 和独立的 `-OutputDir`。

更多见 `动作一览`（见发布包）、`验证范围与已知限制`（见发布包） 和 [免责声明](DISCLAIMER.md)。


