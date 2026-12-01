namespace LeaveNow.Api.Security;

/// <summary>
/// Blocks cross-site requests: another website open in the same browser can send a form POST to localhost,
/// but it can't add a custom header without a CORS preflight, which this API never allows.
/// </summary>
public sealed class RequireAppHeaderFilter : IEndpointFilter
{
    public const string HeaderName = "X-LeaveNow";
    public const string HeaderValue = "1";

    public ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var request = context.HttpContext.Request;
        if (HttpMethods.IsGet(request.Method) || HttpMethods.IsHead(request.Method) || request.Headers[HeaderName] == HeaderValue)
        {
            return next(context);
        }

        return ValueTask.FromResult<object?>(Results.Problem(
            statusCode: StatusCodes.Status403Forbidden,
            title: $"Missing {HeaderName} header.",
            detail: "Requests that change data must come from the LeaveNow app."));
    }
}
