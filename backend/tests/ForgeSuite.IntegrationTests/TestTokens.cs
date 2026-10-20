using System.Security.Cryptography;
using ForgeSuite.BuildingBlocks.Identity;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace ForgeSuite.IntegrationTests;

/// <summary>
/// Issues real signed JWTs for tests (ADR-001), so tests exercise the same JwtBearer validation
/// as production. The key is random per test run and exists only in memory.
/// </summary>
public sealed class TestTokens
{
    public const string Issuer = "forgesuite-tests";
    public const string Audience = "forgesuite-api";

    private readonly byte[] _key = RandomNumberGenerator.GetBytes(32);

    /// <summary>Configuration the API needs to accept these tokens (same shape `dotnet user-jwts` writes).</summary>
    public IReadOnlyDictionary<string, string> ApiSettings => new Dictionary<string, string>
    {
        ["Authentication:Schemes:Bearer:ValidIssuer"] = Issuer,
        ["Authentication:Schemes:Bearer:ValidAudiences:0"] = Audience,
        ["Authentication:Schemes:Bearer:SigningKeys:0:Issuer"] = Issuer,
        ["Authentication:Schemes:Bearer:SigningKeys:0:Value"] = Convert.ToBase64String(_key),
    };

    public string Create(string subject, params string[] roles) => Create(subject, roles, email: null, _key);

    /// <summary>A token that also carries an "email" claim, as Keycloak's tokens do.</summary>
    public string CreateWithEmail(string subject, string email, params string[] roles) => Create(subject, roles, email, _key);

    /// <summary>A well-formed token signed with a key the API doesn't know.</summary>
    public static string CreateWithUnknownKey(string subject, params string[] roles) =>
        Create(subject, roles, email: null, RandomNumberGenerator.GetBytes(32));

    private static string Create(string subject, string[] roles, string? email, byte[] key)
    {
        var claims = new Dictionary<string, object> { [ClaimNames.Subject] = subject, [ClaimNames.Name] = subject };
        if (roles.Length > 0)
            claims[ClaimNames.Role] = roles;
        if (email is not null)
            claims[ClaimNames.Email] = email;

        return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = Issuer,
            Audience = Audience,
            Claims = claims,
            Expires = DateTime.UtcNow.AddMinutes(10),
            SigningCredentials = new SigningCredentials(new SymmetricSecurityKey(key), SecurityAlgorithms.HmacSha256),
        });
    }
}
