# 零点之前 · 跨年演出试玩版 0.7.4

[下载 Windows 试玩包](https://github.com/dasherboy1996-tech/satone-companion-suite/raw/refs/heads/midnight-demo/Satone-Midnight-Demo-0.7.4.zip)

适用于 Windows Steam 版《放松时光：与你共享 Lo-Fi 故事》。这是独立的非官方测试分支，含中文对白、日语合成配音、金鱼浴衣、车内与夜海场景。无需等到跨年当天。

## 这一版改了什么

- 普通对白音量下调约 27%，告白时保持音乐音量。
- 调整室内扶镜前的前倾和目光过渡，看烟花时加入肩颈、呼吸和视线变化。
- 重建海滩人群、营火、岸边灯串和坐石。
- 追问优先使用游戏原生选项，六秒内不点就静静看完烟花。

**旧版提醒**　Windows Defender 曾对 0.7.3 下载包报警，原因尚未确认。请勿恢复已隔离的文件或关闭防护。如果新版也被拦截，请停止安装并反馈检测名称和文件名。

## 安装与回退

升级前请单独保留自己的 `bgm.mp3`。新版不需要一次性标记，也不会自动播放或保存演出截图。


1. 先安装 [BepInEx 5 x64](https://github.com/BepInEx/BepInEx/releases/tag/v5.4.23.6) 和 [Change of Pace 换衣前置 1.7.7](https://github.com/fragule-hub/Chill-with-You-Lo-Fi-Story---Change-of-Pace---Costume-Mod/releases)。已经装好圣诞更衣室的玩家可沿用原前置。
2. 退出游戏，备份 BepInEx/plugins、BepInEx/config 及游戏存档。若已装更新的更衣室，请先把旧的 SatoneShorts、SatoneShoeFitting、MidnightOnce 文件夹移到游戏目录外。测试包包含浴衣版更衣室 0.15.1 和鞋履 1.1.2，避免同一插件重复加载。
3. 解压试玩包，将其中的 BepInEx 文件夹合并到游戏根目录。确认 BepInEx/plugins/MidnightOnce/MidnightOnce.dll 存在。
4. 可选配乐。将自己有权使用的本地 MP3 复制到 BepInEx/plugins/MidnightOnce/ 并命名为 bgm.mp3。烟花按 DAOKO × 米津玄師《打上花火》合唱版约 03:27 对齐。包内不含歌曲，无配乐也能走完整流程。
5. 回退时先退出游戏，移走上述三个测试文件夹，恢复之前备份的插件和配置。

## 开始试玩

进入房间，等聪音在书桌前坐稳后单按 **F8**，选择「从头开始」。启动后至少等 14 秒。笔记本可能需要 Fn + F8。建议在没有专注计时、通话或其他剧情时观看，并先换回默认鞋袜、关闭自主更衣。

- 只看转场可选「车转海」。黑屏约四秒，听到脚步和放下摄像头的声音后进入夜海。
- 演出中按 F8 会中断当前段并返回选段，再按一次关闭菜单。短暂离开请用「暂停」。
- 结尾有六秒选择时间，保持不操作也能看完。

## 反馈

请记录游戏版本、分辨率、起始段落、出问题时的台词和复现步骤。尤其想知道车内对视、黑屏脚步声、海边裙摆和烟花节奏是否自然。遇到加载失败，可附 MidnightOnce/show.log 对应时段，分享前请检查个人信息。

## 音效

脚步与放镜声由本机游戏提供。以下公共领域录音经过剪辑和格式转换，来源为 Wikimedia Commons。

- ezwa · [Sliding door of veranda opening](https://commons.wikimedia.org/wiki/File:Sliding_door_of_veranda_opening.ogg)
- Stephan · [Starting a car and driving](https://commons.wikimedia.org/wiki/File:Starting_a_car_and_driving.ogg) · [Fireworks](https://commons.wikimedia.org/wiki/File:Fireworks.ogg)
