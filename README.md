# CelestineNeko

LuxcatStudio 的 Discord 机器人，使用 .NET 10、DSharpPlus 和 LiteDB。支持前缀命令、每日签到、XP 排行榜、服务器统计和语音播放。

## 安装 Debian 包

在 GitHub Actions → CI 中选择成功的运行，下载与 `dpkg --print-architecture` 匹配的 `celestineneko-amd64` 或 `celestineneko-arm64` 构件，解压后执行：

```bash
sha256sum -c *.deb.sha256
sudo apt install ./celestineneko_*_$(dpkg --print-architecture).deb
sudoedit /etc/celestineneko/config.json
```

包面向 Debian 12/13 和 Ubuntu 24.04，已包含 .NET 运行时。APT 安装 FFmpeg、Opus 和 libsodium，推荐安装 `yt-dlp` 以解析 YouTube。安装不会自动启动机器人。请先在 Discord Developer Portal 的 Bot 页面启用 **Message Content、Server Members、Presence** 三项特权 Intent，在配置文件内填入自己的 Bot Token：

```json
{
  "Discord": {
    "token": "",
    "Prefix": ["!"]
  }
}
```

```bash
sudo env CELESTINENEKO_CONFIG=/etc/celestineneko/config.json celestineneko --check-config
sudo systemctl enable --now celestineneko
sudo journalctl -u celestineneko -f
```

`--check-config` 只校验本地格式，不验证 Discord 身份。修改配置后运行 `sudo systemctl restart celestineneko`。systemd 通过 `LoadCredential` 读取仅 root 可读的配置，服务以动态用户运行，工作目录为 `/var/lib/celestineneko`。备份或迁移 `usersxp.db` 前请先停止服务，并保留目录和文件的属主、权限。卸载不主动删除经验数据。自包含运行时随包更新，请定期用更新的 SDK 重新构建并升级。

不要提交 Token、数据库或构建目录。曾上传到公开仓库的真实 Token 应立即在 Discord Developer Portal 重置，删除文件不等于清除 Git 历史。

## 命令

- `!command`、`!info`、`!server`、`!status`：帮助、服务器信息、成员统计和运行状态。
- `!签到`：每个 Discord 账号每天首次签到获得 10 XP，以 UTC 00:00 为界，跨服务器共享。旧版 XP 余额保留。
- `!xp`、`!leaderboard`：个人排名和前十条记录，同分并列（1、1、3）。
- `!join`、`!play <URL>`、`!stop`、`!leave`、`!playing`、`!voiceinfo`：语音控制。需授予连接和发言权限。仅对可信用户开放网络播放，并在部署环境限制对内网的出站访问；URL 格式检查不是网络隔离。语音可用性取决于 VoiceNext 与 Discord 语音协议的兼容性。

## 开发和打包

安装 .NET 10 SDK，在仓库根目录运行：

```bash
cp config.example.json config.json
# 编辑 config.json，或通过环境变量 DISCORD_TOKEN 覆盖 token。
dotnet run -- --check-config
dotnet run
dotnet test tests -c Release
```

默认从当前目录读取 `config.json` 并保存 `usersxp.db`。可用 `CELESTINENEKO_CONFIG` 指定配置路径；只设置 `DISCORD_TOKEN` 也可使用默认前缀 `!`。从源码在 Linux 运行语音功能时需要 FFmpeg 及可加载的 `libopus.so`、`libsodium.so`，例如安装 `libopus-dev libsodium-dev`。

在 Debian/Ubuntu 上安装 `dpkg` 和 `xz-utils`，执行以下命令（第二个参数可指定 Debian 版本号，默认读取项目版本）：

```bash
bash packaging/build-deb.sh amd64
bash packaging/build-deb.sh arm64
```

输出位于 `artifacts/`。推送、PR 和手动触发 CI 时，在两种原生架构上构建、运行离线测试、校验 `.deb` 和 SHA-256，并上传构件。不需要 Discord Token。

许可证：[AGPL-3.0](LICENSE)。
