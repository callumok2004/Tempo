namespace Tempo.Common.Spotify;

public sealed record JamMember(string Id, string Username, string Name, string? ImageUrl, bool IsCurrentUser, bool ListenMode, bool IsAnonymous);

public sealed record JamRequest(string Username, string RequestType, string PlaybackControl);

public sealed record JamSession(string Id, string Token, string OwnerId, bool IsOwner, JamMember[] Members, bool QueueOnly, string VolumeControl, bool RedirectCommands, bool CanInvite, bool CanRemove, bool CanManage, bool CanAskUpgrade, string HostDeviceName)
{
	public string InviteLink => $"https://open.spotify.com/socialsession/{Token}";

	public JamMember? Owner => Array.Find(Members, member => member.Id == OwnerId);
}

public sealed record JamStatus(JamSession? Session, JamRequest[] Requests);
