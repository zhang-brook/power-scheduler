# 定时休眠 PowerSleeper

只做一件事：让电脑在 N 分钟后进入 **S4 休眠**（不是睡眠）。不写注册表、不注册计划任务、不装驱动，删掉 exe 就干净了。

## 用法

| 操作 | 说明 |
|---|---|
| 双击 exe | 打开小窗口，用"时 / 分 / 秒"三个框设置后点"开始" |
| `PowerSleeper.exe 30` | 30 分钟后休眠（纯数字按分钟算） |
| `PowerSleeper.exe 45s` | 45 秒后休眠 |
| `PowerSleeper.exe 5m30s` | 5 分 30 秒后休眠 |
| `PowerSleeper.exe 01:30:00` | 1 小时 30 分后休眠 |
| `PowerSleeper.exe 02:30` | 2 分 30 秒后休眠 |
| `PowerSleeper.exe --help` | 显示帮助 |
| `PowerSleeper.exe --selftest` | 无界面自检，结果写入 `%LOCALAPPDATA%\PowerSleeper\selftest.log` |

### 可选动作

窗口里"执行"下拉框，或命令行第二个参数：

| 动作 | 命令行 | 说明 |
|---|---|---|
| 休眠（S4） | `hibernate` | 默认动作；内存写入磁盘，断电不丢 |
| 睡眠 | `sleep` | S0 现代待机，程序留在内存，仍耗电 |
| 关机 | `shutdown` | `shutdown /s /f`，会强制关闭所有程序 |
| 重启 | `restart` | `shutdown /r /f` |
| 安装系统更新 | `update` | 通过 Windows Update COM 接口检查并安装，需要管理员权限；有更新且要求重启时自动重启 |

例如 `PowerSleeper.exe 30 shutdown` 表示 30 分钟后关机。

- 倒计时期间关闭窗口只是缩到托盘，计时继续；托盘图标悬停可看剩余时间，右键可取消。
- 退出码：`0` 启动成功 / `1` 参数错误 / `3` 已有实例在运行。

## 实现要点

- 倒计时用内核可唤醒定时器（`CreateWaitableTimerW` + `SetWaitableTimer(fResume = TRUE)`），不是 `Thread.Sleep`。系统中途自己睡了，定时器还在走，到点会唤醒系统。
- 到点调用 `shutdown /h`，不是 `SetSuspendState(hibernate)`。后者在休眠被禁用时会**静默降级成睡眠**，前者会明确失败。
- 开始前检查 `hiberfil.sys` 是否存在，缺失就直接拒绝并提示 `powercfg /hibernate on`。

## 依赖

- Windows 10 / 11，且系统已启用休眠（`C:\hiberfil.sys` 存在）
- .NET 8 Desktop Runtime（本机已安装）

## 构建

```powershell
dotnet build -c Release
dotnet publish -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o dist
```

## 已知边界

- 倒计时期间电脑被关机、重启或进程被结束，计时会丢失（常驻进程方案的固有代价）。
- 如果休眠被组策略或安全软件禁用，会在执行时报错，不会偷偷改成睡眠。
