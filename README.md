# 零点之前 · 跨年演出 0.8.1

[下载 Windows 演出包](https://github.com/dasherboy1996-tech/satone-companion-suite/raw/refs/heads/midnight-demo/Satone-Midnight-Demo-0.8.1.zip) · [查看 SHA-256 校验值](https://github.com/dasherboy1996-tech/satone-companion-suite/blob/midnight-demo/SHA256SUMS)

适用于 Windows Steam 版《放松时光：与你共享 Lo-Fi 故事》。这是独立的非官方演出分支，包含中文对白、日语合成配音、金鱼浴衣、车内与夜海场景。

## 跨年当天怎么看

**每年公历元旦自动对时，默认开启。** 请在 12 月 31 日 23:55 前进入游戏，确认电脑的日期、时区和时间正确。让聪音在书桌、床边或楼梯间坐稳，关闭 F8 菜单，保持游戏运行和电脑唤醒。建议避开计时、通话和其他剧情。

| 电脑本地时间 | 演出 |
| --- | --- |
| 12 月 31 日约 23:56:33 | 从当前房间开始，随后转入车内和夜海 |
| 23:59:50 | 十秒倒数 |
| 1 月 1 日 00:00:00 | 第一朵烟花绽放，聪音送上新年祝福 |

- 晚进入游戏时，会尝试从后续段落接入。游戏准备就绪时距零点已不足 30 秒，就交由游戏本身处理倒数。
- 自动演出每年仅触发一次。零点前按 **F8** 可退出本次演出，本次不会自动重启。若希望以后只手动播放，请在 F8 菜单底部关闭「元旦自动对时」。开关会记住你的选择。
- 自动对时期间，零点前暂停和重播暂不可用。演出已进入夜海时，会避开原版倒数。卡顿、系统休眠或调整电脑时间可能影响同步。

## 平时如何观看

进入房间，等角色加载完成后单按 **F8**（部分笔记本需按 Fn + F8），选择「从头开始」或「十秒倒数」。启动后至少等 14 秒。手动播放不会消耗自动演出次数。

- 「车转海」有约四秒黑屏，伴随脚步和放下摄像头的声音。
- 手动播放时，把鼠标移到画面顶部可暂停、继续或重播。按 F8 返回选段，再按一次关闭菜单。
- 结尾有六秒追问时间，保持不操作也能看完。

## 本次更新

- F8 面板采用深紫圆角背景和青粉色描边。可以从头观看，也可以从扶镜头、车内、车转海、海边、十秒倒数和谢幕六个片段开始。
- 面板显示电脑本地时间、自动开演状态和预计开场时间。用右下角开关设置自动对时，按 F8、Esc 或点击右上角的关闭按钮返回。
- 播放时自动收起章节和控制按钮。保留原来的零点同步、金鱼浴衣、木屐与房间穿搭恢复逻辑。

## 安装、升级和回退

1. 先安装 [BepInEx 5 x64](https://github.com/BepInEx/BepInEx/releases/tag/v5.4.23.6) 和 [Change of Pace 换衣前置 1.7.7](https://github.com/fragule-hub/Chill-with-You-Lo-Fi-Story---Change-of-Pace---Costume-Mod/releases)。
2. 退出游戏，备份 `BepInEx/plugins`、`BepInEx/config` 和游戏存档。单独保留自己添加的 `bgm.mp3`。
3. **从 0.7.4 或 0.8.0 演出包升级**，若配套更衣室和鞋履均未改动，只需替换 `BepInEx/plugins/MidnightOnce/MidnightOnce.dll`。
4. **全新安装或已有其他版本的更衣室**，请先将已有的 `SatoneShorts`、`SatoneShoeFitting` 和 `MidnightOnce` 插件文件夹移至游戏目录外，再将压缩包内的 `BepInEx` 文件夹合并到游戏根目录。演出包沿用浴衣版更衣室 0.15.1 和鞋履 1.1.2，避免同时加载多份同名插件。
5. 配乐可选。将自己有权使用的本地 MP3 命名为 `bgm.mp3`，放在 `BepInEx/plugins/MidnightOnce/`。包内不含背景音乐，无配乐也能播放。
6. 回退时先退出游戏，移走上述三个插件文件夹，恢复备份的插件和配置。

**旧版提醒**　Windows Defender 曾对 0.7.3 下载包报警，原因尚未确认。请勿恢复已隔离的文件或关闭防护。如果新版也被拦截，请停止安装并反馈检测名称和文件名。

## 测试与反馈

已通过模拟时间测试，尚未在实际跨年时刻验证。反馈时请注明游戏版本、起始场景、播放方式和出问题时的台词。如需附上 `BepInEx/plugins/MidnightOnce/show.log`，请只截取相关时段并先检查个人信息。

## 音效

脚步与放镜声由本机游戏提供。以下公共领域录音经过剪辑和格式转换，来源为 Wikimedia Commons。

- ezwa · [Sliding door of veranda opening](https://commons.wikimedia.org/wiki/File:Sliding_door_of_veranda_opening.ogg)
- Stephan · [Starting a car and driving](https://commons.wikimedia.org/wiki/File:Starting_a_car_and_driving.ogg) · [Fireworks](https://commons.wikimedia.org/wiki/File:Fireworks.ogg)
