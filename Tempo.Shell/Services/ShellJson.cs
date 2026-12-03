using System.Text.Json.Serialization;

namespace Tempo.Shell.Services;

[JsonSerializable(typeof(List<Tempo.Common.Spotify.Entity>))]
[JsonSerializable(typeof(Dictionary<string, float>))]
[JsonSerializable(typeof(Dictionary<string, string>))]
public sealed partial class ShellJson : JsonSerializerContext;
