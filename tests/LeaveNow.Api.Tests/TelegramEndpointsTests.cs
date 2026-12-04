using System.Net;
using System.Net.Http.Json;
using LeaveNow.Api.Endpoints;
using LeaveNow.Tests;
using static LeaveNow.Api.Endpoints.TelegramEndpoints;

namespace LeaveNow.Api.Tests;

public class TelegramEndpointsTests
{
    private const string Token = "123456:not-a-real-token";

    private static async Task<TelegramStatus> StatusAsync(Dictionary<string, string?> settings)
    {
        using var factory = new ApiFactory(settings);
        using var client = factory.CreateAppClient();
        return (await client.GetFromJsonAsync<TelegramStatus>("/api/telegram", TestJson.Options))!;
    }

    [Fact]
    public async Task Without_a_bot_token_telegram_is_not_set_up()
    {
        Assert.Equal(new TelegramStatus(TelegramSetup.NotSetUp, null), await StatusAsync([]));
    }

    [Fact]
    public async Task With_a_token_but_no_chat_id_the_bot_waits_for_start()
    {
        Assert.Equal(
            new TelegramStatus(TelegramSetup.WaitingForStart, FakeTelegramClient.BotUsername),
            await StatusAsync(new() { ["Telegram:BotToken"] = Token }));
    }

    [Fact]
    public async Task With_a_token_and_a_chat_id_the_bot_is_connected()
    {
        Assert.Equal(
            new TelegramStatus(TelegramSetup.Connected, FakeTelegramClient.BotUsername),
            await StatusAsync(new() { ["Telegram:BotToken"] = Token, ["Telegram:ChatId"] = "4242" }));
    }
}

public sealed class ScanPauseEndpointsTests : IDisposable
{
    private readonly ApiFactory _factory = new();
    private readonly HttpClient _client;

    public ScanPauseEndpointsTests() => _client = _factory.CreateAppClient();

    public void Dispose() => _factory.Dispose();

    private async Task<DiscoveryEndpoints.DiscoveryStatus> PostAsync(string path)
    {
        var response = await _client.PostAsync(path, null);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<DiscoveryEndpoints.DiscoveryStatus>(TestJson.Options))!;
    }

    private async Task<bool> PausedAsync() =>
        (await _client.GetFromJsonAsync<DiscoveryEndpoints.DiscoveryStatus>("/api/discovery", TestJson.Options))!.Paused;

    [Fact]
    public async Task Pause_and_resume_round_trip()
    {
        Assert.False(await PausedAsync());

        Assert.True((await PostAsync("/api/discovery/pause")).Paused);
        Assert.True(await PausedAsync());

        Assert.False((await PostAsync("/api/discovery/resume")).Paused);
        Assert.False(await PausedAsync());
    }

    [Fact]
    public async Task Pause_needs_the_app_header()
    {
        var response = await _factory.CreateClient().PostAsync("/api/discovery/pause", null);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.False(await PausedAsync());
    }
}
