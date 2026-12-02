namespace Tempo.Protocol.Ap;

public static class PacketType
{
	public const byte SecretBlock = 0x02;
	public const byte Ping = 0x04;
	public const byte StreamChunk = 0x08;
	public const byte StreamChunkResponse = 0x09;
	public const byte RequestKey = 0x0c;
	public const byte AesKey = 0x0d;
	public const byte AesKeyError = 0x0e;
	public const byte CountryCode = 0x1b;
	public const byte Pong = 0x49;
	public const byte PongAck = 0x4a;
	public const byte Pause = 0x4b;
	public const byte ProductInfo = 0x50;
	public const byte LegacyWelcome = 0x69;
	public const byte LicenseVersion = 0x76;
	public const byte Login = 0xab;
	public const byte ApWelcome = 0xac;
	public const byte AuthFailure = 0xad;
	public const byte MercuryReq = 0xb2;
	public const byte MercurySub = 0xb3;
	public const byte MercuryUnsub = 0xb4;
	public const byte MercuryEvent = 0xb5;
}
