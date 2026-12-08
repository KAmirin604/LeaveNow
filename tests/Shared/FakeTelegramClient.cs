using Telegram.Bot;
using Telegram.Bot.Args;
using Telegram.Bot.Exceptions;
using Telegram.Bot.Requests;
using Telegram.Bot.Requests.Abstractions;
using Telegram.Bot.Types;

namespace LeaveNow.Tests;

/// <summary>Telegram.Bot 22 sends every call through <see cref="SendRequest{TResponse}"/>.</summary>
public sealed class FakeTelegramClient : ITelegramBotClient
{
    public const string BotUsername = "leavenow_test_bot";

    private readonly object _gate = new();
    private readonly List<object> _requests = [];
    private readonly List<Update> _updates = [];
    private int _messageId;

    public bool Unreachable { get; set; }

    /// <summary>Requests that fail as if Telegram were unreachable, while others go through.</summary>
    public Func<object, bool>? Refuses { get; set; }

    public IReadOnlyList<object> Requests
    {
        get
        {
            lock (_gate)
            {
                return [.. _requests];
            }
        }
    }

    public List<SendMessageRequest> Sent => Requests.OfType<SendMessageRequest>().ToList();

    public List<EditMessageTextRequest> Edits => Requests.OfType<EditMessageTextRequest>().ToList();

    public List<SendDocumentRequest> Documents => Requests.OfType<SendDocumentRequest>().ToList();

    public List<SendPhotoRequest> Photos => Requests.OfType<SendPhotoRequest>().ToList();

    public List<EditMessageCaptionRequest> CaptionEdits => Requests.OfType<EditMessageCaptionRequest>().ToList();

    public List<EditMessageReplyMarkupRequest> MarkupEdits => Requests.OfType<EditMessageReplyMarkupRequest>().ToList();

    public List<AnswerCallbackQueryRequest> Answers => Requests.OfType<AnswerCallbackQueryRequest>().ToList();

    public void Push(Update update)
    {
        lock (_gate)
        {
            _updates.Add(update);
        }
    }

    public async Task<TResponse> SendRequest<TResponse>(IRequest<TResponse> request, CancellationToken cancellationToken = default)
    {
        if (request is GetUpdatesRequest getUpdates)
        {
            return (TResponse)(object)await NextUpdatesAsync(getUpdates.Offset ?? 0, cancellationToken);
        }

        lock (_gate)
        {
            _requests.Add(request);
        }

        if (Unreachable || Refuses?.Invoke(request) == true)
        {
            throw new RequestException("Telegram is unreachable (fake)");
        }

        object response = request switch
        {
            SendMessageRequest send => new Message { Id = Interlocked.Increment(ref _messageId), Chat = new Chat { Id = send.ChatId.Identifier ?? 0 }, Text = send.Text },
            EditMessageTextRequest edit => new Message { Id = edit.MessageId, Chat = new Chat { Id = edit.ChatId.Identifier ?? 0 }, Text = edit.Text },
            SendDocumentRequest document => new Message { Id = Interlocked.Increment(ref _messageId), Chat = new Chat { Id = document.ChatId.Identifier ?? 0 }, Caption = document.Caption },
            SendPhotoRequest photo => new Message { Id = Interlocked.Increment(ref _messageId), Chat = new Chat { Id = photo.ChatId.Identifier ?? 0 }, Caption = photo.Caption },
            EditMessageCaptionRequest caption => new Message { Id = caption.MessageId, Chat = new Chat { Id = caption.ChatId.Identifier ?? 0 }, Caption = caption.Caption },
            EditMessageReplyMarkupRequest markup => new Message { Id = markup.MessageId, Chat = new Chat { Id = markup.ChatId.Identifier ?? 0 } },
            AnswerCallbackQueryRequest => true,
            GetMeRequest => new BotFullInfo { Id = BotId, IsBot = true, FirstName = "LeaveNow", Username = BotUsername },
            _ => throw new NotSupportedException($"The fake Telegram client doesn't handle {request.GetType().Name}."),
        };
        return (TResponse)response;
    }

    private async Task<Update[]> NextUpdatesAsync(int offset, CancellationToken cancellationToken)
    {
        while (true)
        {
            lock (_gate)
            {
                var ready = _updates.Where(update => update.Id >= offset).ToArray();
                if (ready.Length > 0)
                {
                    return ready;
                }
            }

            await Task.Delay(20, cancellationToken);
        }
    }

    public bool LocalBotServer => false;

    public long BotId => 1;

    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(100);

    public IExceptionParser ExceptionsParser { get; set; } = null!;

    public event AsyncEventHandler<ApiRequestEventArgs>? OnMakingApiRequest
    {
        add { }
        remove { }
    }

    public event AsyncEventHandler<ApiResponseEventArgs>? OnApiResponseReceived
    {
        add { }
        remove { }
    }

    public Task<bool> TestApi(CancellationToken cancellationToken = default) => Task.FromResult(true);

    public Task DownloadFile(string filePath, Stream destination, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();

    public Task DownloadFile(TGFile file, Stream destination, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();
}
