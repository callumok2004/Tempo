using System.Text.Json;
using System.Text.Json.Serialization;

namespace Tempo.Protocol.Pathfinder;

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, NumberHandling = JsonNumberHandling.AllowReadingFromString, GenerationMode = JsonSourceGenerationMode.Metadata)]
[JsonSerializable(typeof(Dictionary<string, string>))]
[JsonSerializable(typeof(string))]
[JsonSerializable(typeof(Reply<HomeReply>), TypeInfoPropertyName = "Home")]
[JsonSerializable(typeof(Reply<BrowseReply>), TypeInfoPropertyName = "Browse")]
[JsonSerializable(typeof(Reply<MeReply>), TypeInfoPropertyName = "Mine")]
[JsonSerializable(typeof(Reply<CollectionReply>), TypeInfoPropertyName = "Collection")]
[JsonSerializable(typeof(Reply<SearchReply>), TypeInfoPropertyName = "Search")]
[JsonSerializable(typeof(Reply<UnionReply>), TypeInfoPropertyName = "Union")]
public sealed partial class PathfinderJson : JsonSerializerContext;
