namespace BL.Microsoft365
{
    /// <summary>What must be kept to get new access tokens for one person: a secret, stored encrypted only.</summary>
    public sealed record MicrosoftTokens(string AccountId, byte[] Cache);

    /// <param name="DirectoryId">The firm's Microsoft directory ("tenant").</param>
    /// <param name="UserId">The person in it: an id that never changes, unlike their address.</param>
    public sealed record MicrosoftAccount(Guid DirectoryId, Guid UserId, string Name, MicrosoftTokens Tokens);

    public sealed record MicrosoftSignIn(string Url, string State, string CodeVerifier);

    public sealed record MicrosoftAccess(string AccessToken, MicrosoftTokens Tokens);

    /// <summary>Signing in at Microsoft. Asks for two read-only permissions and refuses a token that can do more.</summary>
    public interface IMicrosoftIdentity
    {
        /// <summary>This installation has an app registration at Microsoft.</summary>
        bool IsConfigured { get; }

        /// <summary>Where the firm's IT approves Midiora, once, for the people of the firm.</summary>
        string ApprovalUrl(Guid directoryId);

        /// <summary>Where one person signs in to connect their own account.</summary>
        Task<MicrosoftSignIn> StartAsync(Guid directoryId, CancellationToken ct = default);

        /// <summary>Exchanges the code Microsoft sent back. Fails with a DomainException that says why.</summary>
        Task<MicrosoftAccount> RedeemAsync(Guid directoryId, string code, string codeVerifier, CancellationToken ct = default);

        /// <summary>An access token, or null when Microsoft wants the person to connect again.</summary>
        /// <param name="renew">Asks Microsoft for a new one, also when the last one has not run out.</param>
        Task<MicrosoftAccess?> RefreshAsync(Guid directoryId, MicrosoftTokens tokens, bool renew, CancellationToken ct = default);
    }
}
