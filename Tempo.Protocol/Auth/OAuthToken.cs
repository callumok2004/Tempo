namespace Tempo.Protocol.Auth;

public sealed record OAuthToken(string AccessToken, string RefreshToken, DateTimeOffset Expires);
