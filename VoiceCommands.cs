using DSharpPlus;
using DSharpPlus.CommandsNext;
using DSharpPlus.CommandsNext.Attributes;
using DSharpPlus.Entities;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;

namespace CelestineNeko;

[RequireGuild]
public class VoiceCommands(UsersXPService xpService, BotConfig config) : BaseCommandModule
{
    private readonly ConcurrentDictionary<ulong, MusicService> _musicServices = new();

    [Command("command")]
    [Description("所有可用命令")]
    public async Task Help(CommandContext ctx)
    {
        var embed = new DiscordEmbedBuilder()
            .WithTitle("CelestineNeko - 命令列表")
            .WithDescription("以下是所有可用的命令：")
            .WithColor(DiscordColor.Purple)
            .WithThumbnail(ctx.Client.CurrentUser.AvatarUrl)
            .WithTimestamp(DateTimeOffset.UtcNow)
            .AddField($"{ctx.Prefix}command", "显示此帮助信息", true)
            .AddField($"{ctx.Prefix}签到", "进行每日签到", true)
            .AddField($"{ctx.Prefix}info", "显示服务器基本信息", true)
            .AddField($"{ctx.Prefix}server", "显示服务器详细统计", true)
            .AddField($"{ctx.Prefix}status", "显示机器人状态", true)
            .AddField($"{ctx.Prefix}xp", "查看你的XP", true)
            .AddField($"{ctx.Prefix}leaderboard", "查看XP排行榜", true)
            .AddField($"{ctx.Prefix}join", "加入语音频道", true)
            .AddField($"{ctx.Prefix}play", "播放音频URL", true)
            .AddField($"{ctx.Prefix}stop", "停止播放", true)
            .AddField($"{ctx.Prefix}leave", "离开语音频道", true)
            .WithFooter($"输入 {ctx.Prefix}命令名 来使用命令");

        await ctx.Channel.SendMessageAsync(embed);
    }

    [Command("join")]
    [Description("加入你所在的语音频道")]
    public async Task JoinCommand(CommandContext ctx)
    {
        var userVoiceState = ctx.Member?.VoiceState;
        if (userVoiceState?.Channel is null)
        {
            await ctx.RespondAsync("请先加入一个语音频道！");
            return;
        }

        var musicService = GetMusicService(ctx.Client, ctx.Guild.Id);

        if (musicService.IsConnected)
        {
            var currentChannel = musicService.GetCurrentChannel();
            if (currentChannel?.Id == userVoiceState.Channel.Id)
            {
                await ctx.RespondAsync("已经连接到这个语音频道");
                return;
            }
        }

        await ctx.RespondAsync("正在尝试加入语音频道...");

        var success = await musicService.JoinVoiceChannel(userVoiceState.Channel);

        if (success)
            await ctx.RespondAsync($"已加入语音频道: {userVoiceState.Channel.Name}");
        else
            await ctx.RespondAsync("加入语音频道失败");
    }

    [Command("voiceinfo")]
    [Description("检查语音连接状态")]
    public async Task VoiceInfoCommand(CommandContext ctx)
    {
        var musicService = GetMusicService(ctx.Client, ctx.Guild.Id);
        var userVoiceState = ctx.Member?.VoiceState;

        var embed = new DiscordEmbedBuilder()
            .WithTitle("语音连接状态")
            .WithColor(DiscordColor.Blue)
            .AddField("机器人连接状态", musicService.IsConnected ? "已连接" : "未连接", true)
            .AddField("你的语音状态", userVoiceState?.Channel?.Name ?? "未连接", true)
            .AddField("当前频道", ctx.Guild.Name, true);

        await ctx.RespondAsync(embed);
    }

    [Command("play")]
    [Description("播放网络音频 - 支持直接URL和YouTube")]
    public async Task PlayCommand(CommandContext ctx, [RemainingText] string url)
    {
        if (!MusicService.IsAudioUrl(url))
        {
            await ctx.RespondAsync($"请提供 HTTP(S) 音频链接。用法: `{ctx.Prefix}play https://example.com/audio.mp3`");
            return;
        }

        var musicService = GetMusicService(ctx.Client, ctx.Guild.Id);

        if (!musicService.IsConnected)
        {
            await JoinCommand(ctx);
            if (!musicService.IsConnected)
            {
                await ctx.RespondAsync("无法加入语音频道");
                return;
            }
        }

        var message = await ctx.RespondAsync("正在加载音频...");
        try
        {
            await musicService.PlayFromUrl(url);
            await message.ModifyAsync("播放完成");
        }
        catch (OperationCanceledException)
        {
            await message.ModifyAsync("播放已停止");
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"播放失败: {ex.GetType().Name}");
            await message.ModifyAsync(ex is InvalidOperationException ? ex.Message : "播放失败，请检查链接、FFmpeg 和 yt-dlp。");
        }
    }

    [Command("stop")]
    [Description("停止当前播放")]
    public async Task StopCommand(CommandContext ctx)
    {
        var musicService = GetMusicService(ctx.Client, ctx.Guild.Id);

        if (!musicService.IsPlaying)
        {
            await ctx.RespondAsync("当前没有在播放音频");
            return;
        }

        await musicService.StopPlaybackAsync();
        await ctx.RespondAsync("已停止播放");
    }

    [Command("leave")]
    [Description("离开语音频道")]
    public async Task LeaveCommand(CommandContext ctx)
    {
        var musicService = GetMusicService(ctx.Client, ctx.Guild.Id);

        if (!musicService.IsConnected)
        {
            await ctx.RespondAsync("机器人未连接至任何语音频道");
            return;
        }

        await musicService.LeaveVoiceChannel();
        await ctx.RespondAsync("已离开语音频道");
    }

    [Command("playing")]
    [Description("查看当前播放状态")]
    public async Task PlayingCommand(CommandContext ctx)
    {
        var musicService = GetMusicService(ctx.Client, ctx.Guild.Id);

        var embed = new DiscordEmbedBuilder()
            .WithTitle("播放状态")
            .WithColor(musicService.IsPlaying ? DiscordColor.Green : DiscordColor.Red)
            .AddField("连接状态", musicService.IsConnected ? "已连接" : "未连接", true)
            .AddField("播放状态", musicService.IsPlaying ? "播放中" : "未播放", true);

        await ctx.RespondAsync(embed);
    }

    private MusicService GetMusicService(DiscordClient client, ulong guildId) =>
        _musicServices.GetOrAdd(guildId, _ => new MusicService(client));

    [Command("签到")]
    [Description("每日签到")]
    public async Task SignIn(CommandContext ctx)
    {
        var userId = ctx.User.Id;
        var mention = ctx.Member?.Mention ?? ctx.User.Mention;
        var (awarded, xp) = xpService.CheckIn(userId);
        var result = awarded ? "签到成功！+10 XP 🌸" : "今天已经签到过了。";
        await ctx.RespondAsync($"{mention}，{result} 当前经验: {xp} XP");
    }

    [Command("xp")]
    [Description("查看你的XP")]
    public async Task CheckXP(CommandContext ctx)
    {
        var userId = ctx.User.Id;
        var (currentXP, rank) = xpService.GetStanding(userId);
        var totalUsers = xpService.GetTotalUsers();

        var embed = new DiscordEmbedBuilder()
            .WithTitle($"{ctx.User.Username} 的XP信息")
            .WithColor(DiscordColor.Green)
            .AddField("当前XP", currentXP.ToString(), true)
            .AddField("排名", rank == 0 ? "未上榜" : $"{rank}/{totalUsers}", true)
            .WithThumbnail(ctx.User.AvatarUrl);

        await ctx.RespondAsync(embed);
    }

    [Command("leaderboard")]
    [Description("查看XP排行榜")]
    public async Task Leaderboard(CommandContext ctx)
    {
        var leaderboard = xpService.GetLeaderboard(10);

        var embed = new DiscordEmbedBuilder()
            .WithTitle("XP排行榜")
            .WithColor(DiscordColor.Gold);

        if (leaderboard.Count == 0)
        {
            embed.WithDescription("还没有用户数据");
        }
        else
        {
            var description = new StringBuilder();
            int rank = 1;
            for (int i = 0; i < leaderboard.Count; i++)
            {
                var user = leaderboard[i];
                var userMention = $"<@{user.UserId}>";
                if (i > 0 && leaderboard[i - 1].XP != user.XP) rank = i + 1;
                description.AppendLine($"{rank}. {userMention} - {user.XP} XP");
            }
            embed.WithDescription(description.ToString());
        }

        await ctx.RespondAsync(embed);
    }

    [Command("info")]
    [Description("显示服务器信息和状态")]
    public async Task Info(CommandContext ctx)
    {
        var guild = ctx.Guild;
        var totalMembers = guild.MemberCount;
        var onlineMembers = guild.Members.Values.Count(m => m.Presence?.Status is UserStatus.Online or UserStatus.Idle or UserStatus.DoNotDisturb);
        var textChannels = guild.Channels.Values.Count(c => c.Type == ChannelType.Text);
        var voiceChannels = guild.Channels.Values.Count(c => c.Type == ChannelType.Voice);
        var rolesCount = guild.Roles.Count;
        var creationDate = guild.CreationTimestamp.UtcDateTime;
        var boostLevel = guild.PremiumTier;
        var boostCount = guild.PremiumSubscriptionCount;
        using var process = Process.GetCurrentProcess();
        var uptime = DateTime.UtcNow - process.StartTime.ToUniversalTime();
        var memoryUsage = process.WorkingSet64 / 1024 / 1024; // MB

        var embed = new DiscordEmbedBuilder()
            .WithTitle($"{guild.Name} - 服务器信息")
            .WithThumbnail(guild.IconUrl)
            .WithColor(DiscordColor.Blue)
            .WithTimestamp(DateTimeOffset.UtcNow)
            .WithFooter($"服务器ID: {guild.Id}")

            .AddField("服务器所有者", $"<@{guild.OwnerId}>", true)
            .AddField("创建时间", $"<t:{((DateTimeOffset)creationDate).ToUnixTimeSeconds()}:D>", true)
            .AddField("地区", guild.PreferredLocale ?? "未知", true)

            .AddField("成员统计", $"{totalMembers} 总成员\n{onlineMembers} 在线", true)

            .AddField("频道统计", $"{textChannels} 个文字频道\n{voiceChannels} 个语音频道", true)

            .AddField("角色数量", $"{rolesCount} 个角色", true)
            .AddField("Boost等级", $"等级 {boostLevel} ({boostCount} 个Boost)", true)

            .AddField("机器人状态",
                $"延迟: {ctx.Client.Ping}ms\n运行时间: {uptime:dd\\天\\ hh\\:mm\\:ss}\n内存使用: {memoryUsage}MB", true)

            .AddField("服务器功能", GetGuildFeatures(guild), true);

        await ctx.RespondAsync(embed);
    }

    [Command("server")]
    [Description("显示服务器详细统计信息")]
    public async Task ServerStats(CommandContext ctx)
    {
        var guild = ctx.Guild;
        var members = await guild.GetAllMembersAsync();
        int onlineCount = 0, idleCount = 0, dndCount = 0, offlineCount = 0, botCount = 0;
        foreach (var member in members)
        {
            if (member.IsBot) botCount++;
            switch (member.Presence?.Status)
            {
                case UserStatus.Online: onlineCount++; break;
                case UserStatus.Idle: idleCount++; break;
                case UserStatus.DoNotDisturb: dndCount++; break;
                default: offlineCount++; break;
            }
        }
        int humanCount = members.Count - botCount;

        var embed = new DiscordEmbedBuilder()
            .WithTitle($"{guild.Name} - 详细统计")
            .WithColor(DiscordColor.Green)
            .WithThumbnail(guild.IconUrl)
            .AddField("在线", onlineCount.ToString(), true)
            .AddField("闲置", idleCount.ToString(), true)
            .AddField("请勿打扰", dndCount.ToString(), true)
            .AddField("离线", offlineCount.ToString(), true)
            .AddField("用户", humanCount.ToString(), true)
            .AddField("机器人", botCount.ToString(), true)
            .AddField("验证等级", GetVerificationLevel(guild.VerificationLevel), true)
            .AddField("内容过滤", GetExplicitContentFilter(guild.ExplicitContentFilter), true);

        await ctx.RespondAsync(embed);
    }

    [Command("status")]
    [Description("检查机器人状态")]
    public async Task Status(CommandContext ctx)
    {
        var client = ctx.Client;
        using var process = Process.GetCurrentProcess();
        var uptime = DateTime.UtcNow - process.StartTime.ToUniversalTime();
        var prefixes = config.Prefix;

        var embed = new DiscordEmbedBuilder()
            .WithTitle("机器人状态")
            .WithColor(DiscordColor.Gold)
            .AddField("延迟", $"{client.Ping}ms", true)
            .AddField("运行时间", $"{uptime:dd\\天\\ hh\\:mm\\:ss}", true)
            .AddField("内存使用", $"{process.WorkingSet64 / 1024 / 1024}MB", true)
            .AddField("服务器数量", client.Guilds.Count.ToString(), true)
            .AddField("监听前缀", string.Join(", ", prefixes), true)
            .AddField(".NET版本", Environment.Version.ToString(), true)
            .AddField("XP系统用户数", xpService.GetTotalUsers().ToString(), true);

        await ctx.RespondAsync(embed);
    }

    private string GetGuildFeatures(DiscordGuild guild)
    {
        var features = new List<string>();

        if (guild.Features.Contains("ANIMATED_ICON")) features.Add("动态图标");
        if (guild.Features.Contains("BANNER")) features.Add("横幅");
        if (guild.Features.Contains("COMMUNITY")) features.Add("社区服务器");
        if (guild.Features.Contains("DISCOVERABLE")) features.Add("可被发现");
        if (guild.Features.Contains("FEATURABLE")) features.Add("可推荐");
        if (guild.Features.Contains("INVITE_SPLASH")) features.Add("邀请背景");
        if (guild.Features.Contains("VANITY_URL")) features.Add("自定义邀请链接");
        if (guild.Features.Contains("VERIFIED")) features.Add("已验证");
        if (guild.Features.Contains("PARTNERED")) features.Add("Discord伙伴");

        return features.Count > 0 ? string.Join(", ", features) : "基础功能";
    }

    private string GetVerificationLevel(VerificationLevel level)
    {
        return level switch
        {
            VerificationLevel.None => "无",
            VerificationLevel.Low => "低",
            VerificationLevel.Medium => "中",
            VerificationLevel.High => "高",
            _ => "未知"
        };
    }

    private string GetExplicitContentFilter(ExplicitContentFilter filter)
    {
        return filter switch
        {
            ExplicitContentFilter.Disabled => "禁用",
            ExplicitContentFilter.MembersWithoutRoles => "无角色成员",
            ExplicitContentFilter.AllMembers => "所有成员",
            _ => "未知"
        };
    }
}
