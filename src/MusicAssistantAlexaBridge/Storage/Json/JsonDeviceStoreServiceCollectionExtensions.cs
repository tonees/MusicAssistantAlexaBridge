using MusicAssistantAlexaBridge.Abstractions;

namespace MusicAssistantAlexaBridge.Storage.Json;

public static class JsonDeviceStoreServiceCollectionExtensions
{
    extension(IServiceCollection services)
    {
        public IServiceCollection AddJsonDeviceStore()
        {
            services.AddSingleton<JsonDeviceStore>();
            services.AddSingleton<IDeviceStore>(static sp => sp.GetRequiredService<JsonDeviceStore>());
            services.AddSingleton<IDeviceStoreLifecycle>(static sp => sp.GetRequiredService<JsonDeviceStore>());
            return services;
        }
    }
}
