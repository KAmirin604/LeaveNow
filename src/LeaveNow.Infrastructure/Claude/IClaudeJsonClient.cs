namespace LeaveNow.Infrastructure.Claude;

/// <param name="JsonSchema">A JSON Schema object. Claude's reply is constrained to it (structured outputs).</param>
public sealed record ClaudeJsonRequest(string Model, string SystemPrompt, string UserMessage, string JsonSchema, int MaxTokens = 8000);

/// <summary>One Claude call that returns JSON text. The seam that keeps tests off the network.</summary>
public interface IClaudeJsonClient
{
    Task<string> CompleteAsync(ClaudeJsonRequest request, CancellationToken cancellationToken);
}
