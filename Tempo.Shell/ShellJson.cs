using System.Text.Json.Serialization;

namespace Tempo.Shell;

[JsonSerializable(typeof(List<Tempo.Common.Spotify.Entity>))]
[JsonSerializable(typeof(Dictionary<string, float>))]
public sealed partial class ShellJson : JsonSerializerContext;
