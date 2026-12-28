# 零点之前 · 跨年演出 0.8.2

[下载 Windows 完整包 · 演出与更衣室](https://github.com/dasherboy1996-tech/satone-companion-suite/raw/refs/heads/midnight-demo/Satone-Midnight-Demo-0.8.2.zip) · [查看 SHA-256 校验值](https://github.com/dasherboy1996-tech/satone-companion-suite/blob/midnight-demo/SHA256SUMS)

适用于 Windows Steam 版《放松时光：与你共享 Lo-Fi 故事》。这是独立的非官方演出分支，包含中文对白、日语合成配音、金鱼浴衣、车内与夜海场景。

## 先看这里

本版同时更新演出和更衣室。**升级请替换下方列出的三个插件文件夹**，仅换演出 DLL 会沿用原来的衣服。F8 用于演出，日常换装请打开「切换心情」的换衣界面。

| 新增搭配 | 去哪里找 |
| --- | --- |
| 黑白女仆 | 上衣选泡袖衫，下装可选长裙或短裙。可配褶边发箍、花边白膝袜和漆黑玛丽珍。 |
| 夜白 | 上衣选斜肩衫，下装选斜裁裙。头饰区可选银耳坠。 |
| 绛梅 | 上衣页点「绛梅 · 旗袍」可搭配整套。盘扣衫和开衩长裙也能分选。鞋子页提供灰绿、深酒红和米杏三色宽跟鞋，袜子页可选花边短袜。 |
| 金鱼浴衣 | 保留浴衣上衣、腰带、浴衣长裙、樱花簪及桐木屐，演出时自动换装。 |

保留此前的日常服装、圣夜雪绒、冬森驯鹿和叛逆少女。更衣室版本为 0.23.4，鞋履插件为 1.1.2，演出版本为 0.8.2。鞋履插件版本号未变，配套模型和绑定数据已更新。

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

## 安装、升级和回退

1. 先安装 [BepInEx 5 x64](https://github.com/BepInEx/BepInEx/releases/tag/v5.4.23.6) 和 [Change of Pace 换衣前置 1.7.7](https://github.com/fragule-hub/Chill-with-You-Lo-Fi-Story---Change-of-Pace---Costume-Mod/releases)。
2. 退出游戏，备份 `BepInEx/plugins`、`BepInEx/config` 和游戏存档。单独保留自己添加的 `bgm.mp3`。
3. 在游戏的 `BepInEx/plugins` 目录中，将已有的 SatoneShorts、SatoneShoeFitting、MidnightOnce 三个文件夹移到游戏目录外备份。全新安装可跳过。请勿把旧版 DLL 的备份留在 plugins 的子目录里。
4. 将压缩包内的 BepInEx 文件夹合并到游戏根目录。检查 BepInEx/plugins/SatoneShorts/SatoneShorts.dll 等文件没有多嵌套一层。需要保留的自选配乐可以放回新版目录。
5. 重启游戏。若看不到新服装，可先在 BepInEx/LogOutput.log 中搜索 Satone shorts fitting 0.23.4，检查前置是否完整、是否仍加载旧版或出现同名插件冲突。
6. 回退时先退出游戏，移走上述三个新版插件文件夹，恢复备份的插件和配置。

## 背景音乐（可选）

压缩包包含 32 段日语对白和 3 个音效，不含背景音乐。没有配乐也可以完整观看，不用额外配置。需要配乐时，把自己有权使用的 MP3 命名为 **bgm.mp3**，在启动游戏前放到游戏目录下的：

    BepInEx/plugins/MidnightOnce/bgm.mp3

请检查文件扩展名，避免出现 bgm.mp3.mp3。中途选段会跳到配乐的对应位置，超过音频长度时该段无配乐。跨年倒数和烟花由电脑本地时间控制，不依赖 MP3。

**旧版提醒**　Windows Defender 曾对 0.7.3 下载包报警，原因尚未确认。请勿恢复已隔离的文件或关闭防护。如果新版也被拦截，请停止安装并反馈检测名称和文件名。

## 测试与反馈

已通过模拟时间、服装资源与鞋履绑定检查。尚未完成新版游戏内逐套试穿，也未在实际跨年时刻验证。反馈时请注明游戏版本、起始场景、播放方式和出问题时的台词。如需附上 `BepInEx/plugins/MidnightOnce/show.log`，请只截取相关时段并先检查个人信息。

## 音效

脚步与放镜声由本机游戏提供。以下公共领域录音经过剪辑和格式转换，来源为 Wikimedia Commons。

- ezwa · [Sliding door of veranda opening](https://commons.wikimedia.org/wiki/File:Sliding_door_of_veranda_opening.ogg)
- Stephan · [Starting a car and driving](https://commons.wikimedia.org/wiki/File:Starting_a_car_and_driving.ogg) · [Fireworks](https://commons.wikimedia.org/wiki/File:Fireworks.ogg)
