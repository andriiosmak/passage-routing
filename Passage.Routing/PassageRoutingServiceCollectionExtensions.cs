using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Passage.Routing;

// Starts a single indexed calculator before the host begins accepting requests.
public static class PassageRoutingServiceCollectionExtensions
{
    public static IServiceCollection AddPassageRouting(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        if (services.Any(entry => entry.ServiceType == typeof(RouterStartup))) return services;
        services.AddSingleton<RouterStartup>();
        services.AddHostedService(provider => provider.GetRequiredService<RouterStartup>());
        services.AddSingleton(provider => provider.GetRequiredService<RouterStartup>().Router);
        services.AddSingleton<IMaritimeRouteService>(provider => provider.GetRequiredService<MaritimeRouteService>());
        return services;
    }

    private sealed class RouterStartup : IHostedLifecycleService
    {
        private MaritimeRouteService? router;
        public MaritimeRouteService Router => router ??
            throw new InvalidOperationException("Resolve the router after host startup.");

        public async Task StartingAsync(CancellationToken cancellationToken) =>
            router = await MaritimeRouteService.CreateAsync(cancellationToken);

        public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public Task StartedAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public Task StoppingAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public Task StoppedAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
