using System.Reflection;
using System.Text.Json;

namespace SystemLens.Core.Services;

/// <summary>What a service of Windows does in plain words, and what is missing while it does not run.</summary>
public sealed record KnownService(string Name, string What, string Without);

/// <summary>Everything that is not in here is explained with the words of its maker.</summary>
public sealed class ServiceCatalog(IEnumerable<KnownService> services)
{
    private readonly Dictionary<string, KnownService> _services = services.ToDictionary(s => s.Name, StringComparer.OrdinalIgnoreCase);

    public IReadOnlyCollection<KnownService> Services => _services.Values;

    public KnownService? Find(ServiceEntry service) => _services.GetValueOrDefault(service.BaseName);

    public static ServiceCatalog Load()
    {
        using Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("services.json") ?? throw new InvalidOperationException("The list of services is missing.");
        return new ServiceCatalog(JsonSerializer.Deserialize<KnownService[]>(stream, JsonSerializerOptions.Web) ?? []);
    }
}
