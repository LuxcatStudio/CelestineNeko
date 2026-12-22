using DSharpPlus;
using DSharpPlus.CommandsNext;
using DSharpPlus.Entities;
using DSharpPlus.VoiceNext;
using Microsoft.Extensions.Logging;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace CelestineNeko;

internal static class Program
{
    static async Task<int> Main(string[] args)
    {
        if (args is ["--version"])
        {
            Console.WriteLine(typeof(Program).Assembly.GetName().Version?.ToString(3));
            return 0;
        }
        if (args is not ([] or ["--check-config"]))
        {
            Console.Error.WriteLine("Usage: celestineneko [--check-config | --version]");
            return 2;
        }

        var path = Environment.GetEnvironmentVariable("CELESTINENEKO_CONFIG") ?? "config.json";
        BotConfig config;
        try
        {
            config = BotConfig.Load(path, Environment.GetEnvironmentVariable("DISCORD_TOKEN"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
        {
            Console.Error.WriteLine($"配置错误 ({path}): {ex.Message}");
            return 2;
        }
        if (args is ["--check-config"])
        {
            Console.WriteLine("配置格式正确（未连接 Discord）。");
            return 0;
        }

        using var shutdown = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) => { e.Cancel = true; shutdown.Cancel(); };
        using var term = OperatingSystem.IsWindows() ? null :
            PosixSignalRegistration.Create(PosixSignal.SIGTERM, ctx => { ctx.Cancel = true; shutdown.Cancel(); });
        try
        {
            await RunAsync(config, shutdown.Token);
            return 0;
        }
        catch (OperationCanceledException) when (shutdown.IsCancellationRequested) { return 0; }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"应用程序错误: {ex.Message}");
            return 1;
        }
    }

    private static async Task RunAsync(BotConfig config, CancellationToken stopping)
    {
        using var xp = new UsersXPService();
        using var discord = CreateClient(config, xp);
        await discord.ConnectAsync().WaitAsync(stopping);
        try { await Task.Delay(Timeout.Infinite, stopping); }
        finally { await discord.DisconnectAsync(); }
    }

    internal static DiscordClient CreateClient(BotConfig config, UsersXPService xp)
    {
        var discord = new DiscordClient(new DiscordConfiguration
        {
            Token = config.Token,
            TokenType = TokenType.Bot,
            Intents = DiscordIntents.Guilds | DiscordIntents.GuildMessages | DiscordIntents.MessageContents |
                      DiscordIntents.GuildVoiceStates | DiscordIntents.GuildMembers | DiscordIntents.GuildPresences,
            MinimumLogLevel = LogLevel.Information,
            AutoReconnect = true,
            ReconnectIndefinitely = true
        });
        var commands = discord.UseCommandsNext(new CommandsNextConfiguration
        {
            StringPrefixes = config.Prefix,
            Services = new BotServices(xp, config)
        });
        discord.UseVoiceNext(new VoiceNextConfiguration { EnableIncoming = false });
        commands.RegisterCommands<VoiceCommands>();
        discord.Ready += async (client, _) =>
        {
            Console.WriteLine($"机器人 {client.CurrentUser.Username} 已成功连接!");
            await client.UpdateStatusAsync(new DiscordActivity($"{config.Prefix[0]}command 显示所有命令", ActivityType.Playing));
        };
        return discord;
    }

    private sealed class BotServices(UsersXPService xp, BotConfig config) : IServiceProvider
    {
        public object? GetService(Type type) => type == typeof(UsersXPService) ? xp :
            type == typeof(BotConfig) ? config : null;
    }
}
