using System.Text.Json.Serialization;

namespace Tempo.Protocol.Pathfinder;

[JsonSerializable(typeof(Dictionary<string, string>))]
[JsonSerializable(typeof(string))]
public sealed partial class PathfinderJson : JsonSerializerContext;
