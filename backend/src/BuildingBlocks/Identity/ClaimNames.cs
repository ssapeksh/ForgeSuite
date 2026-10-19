namespace ForgeSuite.BuildingBlocks.Identity;

/// <summary>
/// Raw JWT claim names. The host turns off Microsoft's inbound claim renaming (MapInboundClaims = false),
/// so these are the names exactly as they appear in the token, whichever provider issued it.
/// </summary>
public static class ClaimNames
{
    public const string Subject = "sub";
    public const string Role = "role";
    public const string Name = "name";
    public const string UniqueName = "unique_name";
    public const string PreferredUsername = "preferred_username";
    public const string Email = "email";
}
