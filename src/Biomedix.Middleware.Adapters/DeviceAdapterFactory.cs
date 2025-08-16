using Biomedix.Middleware.Adapters.Devices;
using Biomedix.Middleware.Core.Constants;
using Biomedix.Middleware.Core.Interfaces;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Biomedix.Middleware.Adapters;

/// <summary>
/// Factory for creating device adapters based on device model
/// </summary>
public interface IDeviceAdapterFactory
{
    /// <summary>
    /// Create a device adapter for the specified device model
    /// </summary>
    /// <param name="deviceModel">Device model name</param>
    /// <returns>Device adapter instance</returns>
    IDeviceAdapter CreateAdapter(string deviceModel);

    /// <summary>
    /// Get supported device models
    /// </summary>
    /// <returns>Collection of supported device model names</returns>
    IEnumerable<string> GetSupportedDeviceModels();
}

/// <summary>
/// Implementation of device adapter factory
/// </summary>
public class DeviceAdapterFactory : IDeviceAdapterFactory
{
    private readonly IServiceProvider _serviceProvider;
    private readonly ILoggerFactory _loggerFactory;
    private readonly IProtocolParserFactory _protocolParserFactory;
    private readonly ITestCodeMapper _testCodeMapper;

    public DeviceAdapterFactory(
        IServiceProvider serviceProvider,
        ILoggerFactory loggerFactory,
        IProtocolParserFactory protocolParserFactory,
        ITestCodeMapper testCodeMapper)
    {
        _serviceProvider = serviceProvider ?? throw new ArgumentNullException(nameof(serviceProvider));
        _loggerFactory = loggerFactory ?? throw new ArgumentNullException(nameof(loggerFactory));
        _protocolParserFactory = protocolParserFactory ?? throw new ArgumentNullException(nameof(protocolParserFactory));
        _testCodeMapper = testCodeMapper ?? throw new ArgumentNullException(nameof(testCodeMapper));
    }

    public IDeviceAdapter CreateAdapter(string deviceModel)
    {
        if (string.IsNullOrWhiteSpace(deviceModel))
            throw new ArgumentException("Device model cannot be null or empty", nameof(deviceModel));

        if (!DeviceModels.IsSupported(deviceModel))
            throw new ArgumentException($"Unsupported device model: {deviceModel}", nameof(deviceModel));

        return deviceModel switch
        {
            DeviceModels.Maglumi600 => new Maglumi600Adapter(
                _loggerFactory.CreateLogger<Maglumi600Adapter>(),
                _protocolParserFactory,
                _testCodeMapper),

            DeviceModels.Biossays240Plus => new Biossays240PlusAdapter(
                _loggerFactory.CreateLogger<Biossays240PlusAdapter>(),
                _protocolParserFactory,
                _testCodeMapper),

            DeviceModels.GenruiKT6600 => new GenruiKT6600Adapter(
                _loggerFactory.CreateLogger<GenruiKT6600Adapter>(),
                _protocolParserFactory,
                _testCodeMapper),

            _ => throw new ArgumentException($"No adapter implementation found for device model: {deviceModel}", nameof(deviceModel))
        };
    }

    public IEnumerable<string> GetSupportedDeviceModels()
    {
        return DeviceModels.All;
    }
}

/// <summary>
/// Extension methods for dependency injection registration
/// </summary>
public static class DeviceAdapterServiceExtensions
{
    /// <summary>
    /// Register device adapter services with dependency injection
    /// </summary>
    /// <param name="services">Service collection</param>
    /// <returns>Service collection for chaining</returns>
    public static IServiceCollection AddDeviceAdapters(this IServiceCollection services)
    {
        services.AddSingleton<IDeviceAdapterFactory, DeviceAdapterFactory>();
        
        // Register individual adapters for dependency injection (optional)
        services.AddTransient<Maglumi600Adapter>();
        services.AddTransient<Biossays240PlusAdapter>();
        services.AddTransient<GenruiKT6600Adapter>();
        
        return services;
    }

    /// <summary>
    /// Register device adapter as singleton based on configuration
    /// </summary>
    /// <param name="services">Service collection</param>
    /// <param name="deviceModel">Device model to register</param>
    /// <returns>Service collection for chaining</returns>
    public static IServiceCollection AddDeviceAdapter(this IServiceCollection services, string deviceModel)
    {
        services.AddSingleton<IDeviceAdapter>(serviceProvider =>
        {
            var factory = serviceProvider.GetRequiredService<IDeviceAdapterFactory>();
            return factory.CreateAdapter(deviceModel);
        });

        return services;
    }
}