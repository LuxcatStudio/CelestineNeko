using System.Text.Json.Serialization;   

namespace CelestineNeko
{
    public class BotConfig
    {
        [JsonPropertyName("token")]
        public string Token { get; set; } = string.Empty;

        [JsonPropertyName("Prefix")]
        public string[] Prefix { get; set; } = new[] { "!" };
    }

    public class DiscordConfig
    {
        [JsonPropertyName("Discord")]
        public BotConfig Discord { get; set; } = new BotConfig();
    }
}
