using System.Text.Json;
using System.Text.Json.Serialization;

namespace CelestineNeko;

public sealed class BotConfig
{
    [JsonPropertyName("token")]
    public string Token { get; set; } = string.Empty;
    public string[] Prefix { get; set; } = ["!"];

    public static BotConfig Load(string path, string? tokenOverride)
    {
        var config = new BotConfig();
        try
        {
            using var file = File.OpenRead(path);
            var root = JsonSerializer.Deserialize<DiscordConfig>(file, new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true
            });
            config = root?.Discord ?? throw new InvalidDataException("配置缺少 Discord 节点。");
        }
        catch (FileNotFoundException) when (!string.IsNullOrWhiteSpace(tokenOverride)) { }

        if (!string.IsNullOrWhiteSpace(tokenOverride)) config.Token = tokenOverride;
        config.Token = config.Token?.Trim() ?? string.Empty;
        if (config.Token is "" or "你的bot_token_在这里")
            throw new InvalidDataException("请设置 DISCORD_TOKEN 或填写配置文件中的 Discord.token。");
        if (config.Prefix is not { Length: > 0 } || config.Prefix.Any(string.IsNullOrWhiteSpace))
            throw new InvalidDataException("Discord.Prefix 必须包含非空的命令前缀。");
        config.Prefix = config.Prefix.Distinct().ToArray();
        return config;
    }

    private sealed class DiscordConfig
    {
        public BotConfig? Discord { get; set; }
    }
}
