namespace Tempo.Common;

[AttributeUsage(AttributeTargets.Class)]
public sealed class TempoComponentAttribute : Attribute
{
}

[AttributeUsage(AttributeTargets.Field | AttributeTargets.Property)]
public sealed class DependencyAttribute : Attribute
{
}
