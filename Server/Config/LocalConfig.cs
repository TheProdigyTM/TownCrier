using System.Text.Json.Serialization;

namespace TownCrier.Server.Config;

public sealed class LocalConfig
{
    public bool Enabled { get; set; } = true;
    public List<WebhookDestination> Webhooks { get; set; } = [];
    public int RefreshIntervalMinutes { get; set; } = 30;
    public int RequestTimeoutSeconds { get; set; } = 15;
    public int MaxRetries { get; set; } = 3;
    // Name shown as the poster in Discord. Leave blank to use the webhook's own name from Discord.
    public string Username { get; set; } = "Town Crier";
    // Used when a webhook has no (working) configUrl. Lets admins tune events, loot minimum and filters right here.
    public RemoteSettings Settings { get; set; } = new();
}

public sealed class WebhookDestination
{
    public string Name { get; set; } = "Discord";
    public string Url { get; set; } = string.Empty;
    public string ConfigUrl { get; set; } = string.Empty;
}
