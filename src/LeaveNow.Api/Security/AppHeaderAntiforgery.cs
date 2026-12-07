namespace LeaveNow.Api.Security;

public static class AppHeaderAntiforgery
{
    public static RouteHandlerBuilder DisableAntiforgeryBehindAppHeader(this RouteHandlerBuilder builder) =>
        builder.DisableAntiforgery();
}
