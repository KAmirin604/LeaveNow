using System.Text.Json;
using Anthropic;
using Anthropic.Models.Messages;
using LeaveNow.Infrastructure.Options;
using Microsoft.Extensions.Options;

namespace LeaveNow.Infrastructure.Claude;

public sealed class AnthropicJsonClient(IOptions<ClaudeOptions> options) : IClaudeJsonClient
{
    private readonly Lazy<AnthropicClient> _client = new(() => new AnthropicClient { ApiKey = options.Value.ApiKey });

    public async Task<string> CompleteAsync(ClaudeJsonRequest request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(options.Value.ApiKey))
        {
            throw new InvalidOperationException(
                "Claude API key is not set. Run: dotnet user-secrets set \"Claude:ApiKey\" \"<key>\" --project src/LeaveNow.Api");
        }

        var schema = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(request.JsonSchema)
            ?? throw new ArgumentException("JsonSchema must be a JSON object.", nameof(request));

        var message = await _client.Value.Messages.Create(new MessageCreateParams
        {
            Model = request.Model,
            MaxTokens = request.MaxTokens,
            System = request.SystemPrompt,
            Messages = [new UserMessageParam(request.UserMessage)],
            OutputConfig = new OutputConfig { Format = new JsonOutputFormat { Schema = schema } },
        }, cancellationToken);

        var text = string.Concat(message.Content.Select(block => block.TryPickText(out var textBlock) ? textBlock.Text : ""));
        if (text.Length == 0)
        {
            throw new InvalidOperationException($"Claude returned no text (stop reason: {message.StopReason}).");
        }
        return text;
    }
}
