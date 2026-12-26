using System.Security.Claims;
using System.Text.Encodings.Web;
using Circus.Api.Venues;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace Circus.Api.Security;

public sealed class ApiKeyAuthentication(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    VenueDirectory directory)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "ApiKey";

    private const string Prefix = "Bearer ";

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var header = Request.Headers.Authorization.ToString();
        if (!header.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase))
            return Task.FromResult(AuthenticateResult.NoResult());

        if (directory.Authenticate(header[Prefix.Length..].Trim()) is not { } participant)
            return Task.FromResult(AuthenticateResult.Fail("unknown API key"));

        Context.Features.Set(participant);

        var identity = new ClaimsIdentity(new[] {new Claim(ClaimTypes.Name, participant.CompanyId)}, Scheme.Name);
        return Task.FromResult(AuthenticateResult.Success(
            new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme.Name)));
    }

    protected override Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        Response.Headers.WWWAuthenticate = "Bearer";
        return base.HandleChallengeAsync(properties);
    }
}

public static class ParticipantAccess
{
    public static Participant Participant(this HttpContext context) =>
        context.Features.Get<Participant>() ??
        throw new InvalidOperationException("this endpoint must require authorization");
}
