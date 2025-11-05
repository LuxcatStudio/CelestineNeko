using DSharpPlus;
using DSharpPlus.CommandsNext;
using DSharpPlus.CommandsNext.Attributes;
using DSharpPlus.Entities;
using DSharpPlus.VoiceNext;
using LiteDB;
using Microsoft.Extensions.Logging;
using System.Diagnostics;
using System.Text.Json;

namespace CelestineNeko
{
    class Program
    {
        private static DiscordConfig? _config;
        private static UsersXPService? _xpService;


        static async Task Main(string[] args)
        {
            try
            {
                await MainAsync();
            }
            catch (Exception ex)
            {
                Console.WriteLine($"应用程序错误: {ex.Message}");
                Console.WriteLine("按任意键退出...");
                Console.ReadKey();
            }
        }

        static async Task MainAsync()
        {
            _config = LoadConfig();

            if (_config?.Discord == null || string.IsNullOrEmpty(_config.Discord.Token))
            {
                Console.WriteLine("错误: 无法加载配置文件或 token 为空");
                Console.WriteLine("请确保 config.json 文件存在且包含有效的 Discord token");
                return;
            }

            _xpService = new UsersXPService();

            var discord = new DiscordClient(new DiscordConfiguration()
            {
                Token = _config.Discord.Token,
                TokenType = TokenType.Bot,
                Intents = DiscordIntents.All,
                MinimumLogLevel = LogLevel.Information,
                AutoReconnect = true,
                ReconnectIndefinitely = true
            });

            var commands = discord.UseCommandsNext(new CommandsNextConfiguration()
            {
                StringPrefixes = _config.Discord.Prefix,
                Services = new SimpleServiceProvider(_xpService)
            });

            discord.UseVoiceNext(new VoiceNextConfiguration()
            {
                EnableIncoming = true
            });

            commands.RegisterCommands<VoiceCommands>();

            discord.Ready += async (client, e) =>
            {
                Console.WriteLine($"机器人 {client.CurrentUser.Username} 已成功连接!");
                Console.WriteLine($"前缀命令: {string.Join(", ", _config.Discord.Prefix)}");
                await client.UpdateStatusAsync(new DiscordActivity("!command 显示所有命令", ActivityType.Playing), UserStatus.Online);
                await Task.CompletedTask;
            };

            discord.SocketErrored += async (client, e) =>
            {
                Console.WriteLine($"Socket错误: {e.Exception.Message}");
                await Task.CompletedTask;
            };

            discord.ClientErrored += async (client, e) =>
            {
                Console.WriteLine($"客户端错误: {e.Exception.Message}");
                await Task.CompletedTask;
            };

            discord.GuildAvailable += async (client, e) =>
            {
                Console.WriteLine($"服务器可用: {e.Guild.Name} (成员数: {e.Guild.MemberCount})");
                await Task.CompletedTask;
            };

            try
            {
                Console.WriteLine("正在连接 Discord...");
                await discord.ConnectAsync();
                Console.WriteLine("连接成功! 按 Ctrl+C 退出");

                await Task.Delay(-1);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"连接失败: {ex.Message}");
            }
            finally
            {
                await discord.DisconnectAsync();
                _xpService?.Dispose();
                Console.WriteLine("已断开连接");
            }
        }

        private static DiscordConfig LoadConfig()
        {
            var configPath = "config.json";

            if (!File.Exists(configPath))
            {
                CreateSampleConfig(configPath);
                Console.WriteLine("已创建示例配置文件 config.json");
                Console.WriteLine("请编辑 config.json 文件并填入你的 bot token");
                return new DiscordConfig();
            }

            try
            {
                var json = File.ReadAllText(configPath);
                var config = System.Text.Json.JsonSerializer.Deserialize<DiscordConfig>(json);

                if (config?.Discord?.Token == "你的bot_token_在这里" || string.IsNullOrWhiteSpace(config?.Discord?.Token))
                {
                    Console.WriteLine("请先在 config.json 文件中配置你的 Discord bot token");
                }

                return config ?? new DiscordConfig();
            }
            catch (Exception ex)
            {
                Console.WriteLine($"读取配置文件失败: {ex.Message}");
                return new DiscordConfig();
            }
        }

        private static void CreateSampleConfig(string path)
        {
            var sampleConfig = new DiscordConfig
            {
                Discord = new BotConfig
                {
                    Token = "你的bot_token_在这里",
                    Prefix = new[] { "!" }
                }
            };

            var options = new JsonSerializerOptions
            {
                WriteIndented = true,
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase
            };

            var json = System.Text.Json.JsonSerializer.Serialize(sampleConfig, options);
            File.WriteAllText(path, json);
        }
    }

    public class SimpleServiceProvider : IServiceProvider
    {
        private readonly UsersXPService _xpService;

        public SimpleServiceProvider(UsersXPService xpService)
        {
            _xpService = xpService;
        }

        public object? GetService(Type serviceType)
        {
            if (serviceType == typeof(UsersXPService))
                return _xpService;

            return null;
        }
    }

    public class VoiceCommands : BaseCommandModule
    {
        private readonly UsersXPService _xpService;
        private readonly Dictionary<ulong, MusicService> _musicServices;

        public VoiceCommands(UsersXPService xpService)
        {
            _xpService = xpService;
            _musicServices = new Dictionary<ulong, MusicService>();
        }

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
                .AddField("!command", "显示此帮助信息", true)
                .AddField("!签到", "进行每日签到", true)
                .AddField("!info", "显示服务器基本信息", true)
                .AddField("!server", "显示服务器详细统计", true)
                .AddField("!status", "显示机器人状态", true)
                .AddField("!xp", "查看你的XP", true)
                .AddField("!leaderboard", "查看XP排行榜", true)
                .AddField("!join", "加入语音频道", true)
                .AddField("!play", "播放音频URL", true)
                .AddField("!stop", "停止播放", true)
                .AddField("!leave", "离开语音频道", true)
                .WithFooter($"输入 {ctx.Prefix}命令名 来使用命令");

            await ctx.Channel.SendMessageAsync(embed);
        }

        [Command("join")]
        [Description("加入你所在的语音频道")]
        public async Task JoinCommand(CommandContext ctx)
        {
            var userVoiceState = ctx.Member?.VoiceState;
            if (userVoiceState?.Channel == null)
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
            if (string.IsNullOrWhiteSpace(url))
            {
                await ctx.RespondAsync("请提供音频URL\n用法: `!play https://example.com/audio.mp3`");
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

            try
            {
                var loadingMessage = await ctx.RespondAsync("正在加载音频...");

                bool isYouTube = url.Contains("youtube.com") || url.Contains("youtu.be");

                if (isYouTube)
                {
                    await loadingMessage.ModifyAsync("检测到YouTube链接，正在处理...");
                    try
                    {
                        var testProcess = Process.Start(new ProcessStartInfo
                        {
                            FileName = "yt-dlp",
                            Arguments = "--version",
                            RedirectStandardOutput = true,
                            UseShellExecute = false,
                            CreateNoWindow = true
                        });

                        if (testProcess == null)
                        {
                            throw new Exception("yt-dlp 启动失败，未找到可执行文件");
                        }

                        await testProcess.WaitForExitAsync();
                        if (testProcess.ExitCode != 0)
                        {
                            throw new Exception("yt-dlp 不可用");
                        }
                    }
                    catch (Exception ex)
                    {
                        await loadingMessage.ModifyAsync($"yt-dlp 不可用: {ex.Message}");
                        return;
                    }
                }

                await loadingMessage.ModifyAsync("开始播放...");

                if (isYouTube)
                {
                    await musicService.PlayYouTube(url);
                }
                else if (Uri.IsWellFormedUriString(url, UriKind.Absolute))
                {
                    await musicService.PlayFromUrl(url);
                }
                else
                {
                    await loadingMessage.ModifyAsync("无效的URL格式");
                    return;
                }

                await loadingMessage.ModifyAsync("播放完成");
            }
            catch (Exception ex)
            {
                await ctx.RespondAsync($"播放失败: {ex.Message}");

                if (ex.Message.Contains("yt-dlp") || ex.Message.Contains("command not found"))
                {
                    await ctx.RespondAsync("请确保已安装 yt-dlp");
                }
                else if (ex.Message.Contains("FFmpeg"))
                {
                    await ctx.RespondAsync("请确保已安装 FFmpeg");
                }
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

            musicService.StopPlayback();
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

            _musicServices.Remove(ctx.Guild.Id);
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

        private MusicService GetMusicService(DiscordClient client, ulong guildId)
        {
            if (!_musicServices.ContainsKey(guildId))
            {
                _musicServices[guildId] = new MusicService(client);
            }
            return _musicServices[guildId];
        }
        [Command("签到")]
        [Description("每日签到")]
        public async Task SignIn(CommandContext ctx)
        {
            var userId = ctx.User.Id;
            var mention = ctx.Member?.Mention ?? ctx.User.Mention;
            _xpService.AddOrUpdateUser(userId, 10);

            var currentXP = _xpService.GetUserXP(userId);

            await ctx.RespondAsync($"{mention}，签到成功！+10 XP 🌸");
            await ctx.RespondAsync($"{mention}，当前经验: {currentXP} XP");
        }

        [Command("xp")]
        [Description("查看你的XP")]
        public async Task CheckXP(CommandContext ctx)
        {
            var userId = ctx.User.Id;
            var currentXP = _xpService.GetUserXP(userId);
            var rank = _xpService.GetUserRank(userId);
            var totalUsers = _xpService.GetTotalUsers();

            var embed = new DiscordEmbedBuilder()
                .WithTitle($"{ctx.User.Username} 的XP信息")
                .WithColor(DiscordColor.Green)
                .AddField("当前XP", currentXP.ToString(), true)
                .AddField("排名", $"{rank}/{totalUsers}", true)
                .WithThumbnail(ctx.User.AvatarUrl);

            await ctx.RespondAsync(embed);
        }

        [Command("leaderboard")]
        [Description("查看XP排行榜")]
        public async Task Leaderboard(CommandContext ctx)
        {
            var leaderboard = _xpService.GetLeaderboard(10);

            var embed = new DiscordEmbedBuilder()
                .WithTitle("XP排行榜")
                .WithColor(DiscordColor.Gold);

            if (leaderboard.Count == 0)
            {
                embed.WithDescription("还没有用户数据");
            }
            else
            {
                var description = "";
                for (int i = 0; i < leaderboard.Count; i++)
                {
                    var user = leaderboard[i];
                    var userMention = $"<@{user.UserId}>";
                    description += $"{i + 1}. {userMention} - {user.XP} XP\n";
                }
                embed.WithDescription(description);
            }

            await ctx.RespondAsync(embed);
        }

        [Command("info")]
        [Description("显示服务器信息和状态")]
        public async Task Info(CommandContext ctx)
        {
            var guild = ctx.Guild;
            var bot = ctx.Client.CurrentUser;
            var totalMembers = guild.MemberCount;
            var onlineMembers = guild.Members.Values.Count(m => m.Presence?.Status != UserStatus.Offline);
            var textChannels = guild.Channels.Values.Count(c => c.Type == ChannelType.Text);
            var voiceChannels = guild.Channels.Values.Count(c => c.Type == ChannelType.Voice);
            var rolesCount = guild.Roles.Count;
            var creationDate = guild.CreationTimestamp.UtcDateTime;
            var owner = await guild.GetMemberAsync(guild.OwnerId);
            var boostLevel = guild.PremiumTier;
            var boostCount = guild.PremiumSubscriptionCount;
            var uptime = DateTime.UtcNow - System.Diagnostics.Process.GetCurrentProcess().StartTime.ToUniversalTime();
            var memoryUsage = System.Diagnostics.Process.GetCurrentProcess().WorkingSet64 / 1024 / 1024; // MB

            var embed = new DiscordEmbedBuilder()
                .WithTitle($"{guild.Name} - 服务器信息")
                .WithThumbnail(guild.IconUrl)
                .WithColor(DiscordColor.Blue)
                .WithTimestamp(DateTimeOffset.UtcNow)
                .WithFooter($"服务器ID: {guild.Id}")

                .AddField("服务器所有者", owner?.Mention ?? "未知", true)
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
            var onlineCount = members.Count(m => m.Presence?.Status == UserStatus.Online);
            var idleCount = members.Count(m => m.Presence?.Status == UserStatus.Idle);
            var dndCount = members.Count(m => m.Presence?.Status == UserStatus.DoNotDisturb);
            var offlineCount = members.Count(m => m.Presence?.Status == UserStatus.Offline);
            var botCount = members.Count(m => m.IsBot);
            var humanCount = members.Count(m => !m.IsBot);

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
            var process = System.Diagnostics.Process.GetCurrentProcess();
            var uptime = DateTime.UtcNow - process.StartTime.ToUniversalTime();
            var prefixes = new[] { "!" };

            var embed = new DiscordEmbedBuilder()
                .WithTitle("机器人状态")
                .WithColor(DiscordColor.Gold)
                .AddField("延迟", $"{client.Ping}ms", true)
                .AddField("运行时间", $"{uptime:dd\\天\\ hh\\:mm\\:ss}", true)
                .AddField("内存使用", $"{process.WorkingSet64 / 1024 / 1024}MB", true)
                .AddField("服务器数量", client.Guilds.Count.ToString(), true)
                .AddField("监听前缀", string.Join(", ", prefixes), true)
                .AddField(".NET版本", Environment.Version.ToString(), true)
                .AddField("XP系统用户数", _xpService.GetTotalUsers().ToString(), true);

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

    public class UsersXP
    {
        [BsonId]
        public ulong UserId { get; set; }
        public int XP { get; set; }

        public void AddXP(int amount)
        {
            XP += amount;
        }
    }

    public class UsersXPService : IDisposable
    {
        private readonly LiteDatabase _db;
        private readonly ILiteCollection<UsersXP> _collection;

        public UsersXPService(string connectionString = "usersxp.db")
        {
            _db = new LiteDatabase(connectionString);
            _collection = _db.GetCollection<UsersXP>("usersxp");
            _collection.EnsureIndex(x => x.UserId);
        }

        public void AddOrUpdateUser(ulong userId, int xpToAdd = 0)
        {
            var user = _collection.FindOne(x => x.UserId == userId);

            if (user == null)
            {
                user = new UsersXP { UserId = userId, XP = xpToAdd };
                _collection.Insert(user);
            }
            else
            {
                user.XP += xpToAdd;
                _collection.Update(user);
            }
        }

        public UsersXP? GetUser(ulong userId)
        {
            return _collection.FindOne(x => x.UserId == userId);
        }

        public int GetUserXP(ulong userId)
        {
            var user = GetUser(userId);
            return user?.XP ?? 0;
        }

        public void SetUserXP(ulong userId, int xp)
        {
            var user = _collection.FindOne(x => x.UserId == userId);

            if (user == null)
            {
                user = new UsersXP { UserId = userId, XP = xp };
                _collection.Insert(user);
            }
            else
            {
                user.XP = xp;
                _collection.Update(user);
            }
        }

        public List<UsersXP> GetLeaderboard(int limit = 10)
        {
            return _collection.Query()
                .OrderByDescending(x => x.XP)
                .Limit(limit)
                .ToList();
        }

        public int GetUserRank(ulong userId)
        {
            var allUsers = _collection.Query()
                .OrderByDescending(x => x.XP)
                .ToList();

            var index = allUsers.FindIndex(x => x.UserId == userId);
            return index >= 0 ? index + 1 : 0;
        }

        public bool DeleteUser(ulong userId)
        {
            return _collection.DeleteMany(x => x.UserId == userId) > 0;
        }

        public int GetTotalUsers()
        {
            return _collection.Count();
        }

        public void Dispose()
        {
            _db?.Dispose();
        }
    }
}