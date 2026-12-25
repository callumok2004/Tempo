using Microsoft.Extensions.DependencyInjection;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;

namespace Tempo.Common;

public sealed class TempoBuilder
{
	private const BindingFlags StaticMembers = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;
	private const DynamicallyAccessedMemberTypes ModuleMembers = DynamicallyAccessedMemberTypes.PublicMethods | DynamicallyAccessedMemberTypes.PublicFields | DynamicallyAccessedMemberTypes.NonPublicFields | DynamicallyAccessedMemberTypes.PublicProperties | DynamicallyAccessedMemberTypes.NonPublicProperties;

	private readonly ServiceCollection _services = [];
	private readonly List<Module> _modules = [];
	private readonly Dictionary<Type, object> _published = [];

	public TempoBuilder() => _services.AddSingleton(this);

	public IServiceProvider? Services { get; private set; }

	public TempoBuilder WithModule([DynamicallyAccessedMembers(ModuleMembers)] Type type) {
		_modules.Add(new Module(type));
		return this;
	}

	public TempoBuilder WithComponent<TService, [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TImplementation>()
		where TService : class
		where TImplementation : class, TService
		=> Then(() => _services.AddSingleton<TService, TImplementation>());

	public TempoBuilder WithComponent<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)] TImplementation>()
		where TImplementation : class
		=> Then(() => _services.AddSingleton<TImplementation>());

	public TempoBuilder WithInstance<TService>(TService instance)
		where TService : class
		=> Then(() => _services.AddSingleton(instance));

	public TempoBuilder WithInstance<TService, TImplementation>(TImplementation instance)
		where TService : class
		where TImplementation : class, TService
		=> Then(() => _services.AddSingleton(instance).AddSingleton<TService>(instance));

	public TempoBuilder WithResolvedComponent<TService, TImplementation>(Func<IServiceProvider, TImplementation> resolve)
		where TService : class
		where TImplementation : class, TService
		=> Then(() => _services.AddSingleton<TService>(resolve));

	public IServiceProvider Build() {
		foreach (Module module in _modules) module.Type.GetMethod("Link", BindingFlags.Public | BindingFlags.Static)?.Invoke(null, [_services]);

		Services = _services.BuildServiceProvider(new ServiceProviderOptions {
			ValidateOnBuild = false,
			ValidateScopes = false,
		});

		Inject();

		return Services;
	}

	public TempoBuilder Publish<TService>(TService instance)
		where TService : class
		=> Then(() => _published[typeof(TService)] = instance);

	public void Inject() {
		foreach (Module module in _modules) Inject(module.Type);
	}

	private object? Resolve(Type type) =>
		_published.TryGetValue(type, out object? published) ? published : Services?.GetService(type);

	private TempoBuilder Then(Action action) {
		action();
		return this;
	}

	private void Inject([DynamicallyAccessedMembers(ModuleMembers)] Type module) {
		foreach (FieldInfo field in module.GetFields(StaticMembers)) {
			if (field.GetCustomAttribute<DependencyAttribute>() is null) continue;

			if (Resolve(field.FieldType) is { } value) field.SetValue(null, value);
		}

		foreach (PropertyInfo property in module.GetProperties(StaticMembers)) {
			if (property.GetCustomAttribute<DependencyAttribute>() is null) continue;

			if (Resolve(property.PropertyType) is { } value) property.GetSetMethod(nonPublic: true)?.Invoke(null, [value]);
		}
	}

	private sealed class Module([DynamicallyAccessedMembers(ModuleMembers)] Type type)
	{
		[DynamicallyAccessedMembers(ModuleMembers)] public Type Type { get; } = type;
	}
}
