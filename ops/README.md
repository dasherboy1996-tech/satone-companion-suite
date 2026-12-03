# Windows 登录自检与恢复

安装并验收游戏模组后，在 PowerShell 运行以下命令，路径换成本机的游戏目录。

```powershell
.\ops\Install-Supervisor.ps1 -GameRoot 'D:\Games\Chill with You Lo-Fi Story'
```

可选传入 `-VoiceRoot`，指向已配置且含 `Supervise-SatoneVoice.ps1` 的本地语音目录。手机桥接使用已有的本机配对配置。

登录后约每 20 秒更新 `%LOCALAPPDATA%\SatoneSuiteSupervisor\health.json`，同目录保存日志和恢复副本。移除 Windows 用户启动文件夹的「Satone Suite Supervisor」快捷方式可停用下一次登录启动。安装器以当时已安装的组件为恢复基准，更新并实测通过后可重新运行一次。

检查反映接口、配置和模组加载情况。它不会打开摄像头、录音或发送聊天文本。游戏异常退出时会尝试重开一次，用户手动关闭后本次登录期间保持关闭。
