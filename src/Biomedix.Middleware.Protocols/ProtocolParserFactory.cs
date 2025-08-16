using Biomedix.Middleware.Core.Interfaces;
using Biomedix.Middleware.Protocols.ASTM;
using Biomedix.Middleware.Protocols.HL7;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Biomedix.Middleware.Protocols;

/// <summary>
/// Factory for creating protocol parsers
/// </summary>
public class ProtocolParserFactory : IProtocolParserFactory
{
    private readonly ILoggerFactory _loggerFactory;

    public ProtocolParserFactory(ILoggerFactory loggerFactory)
    {
        _loggerFactory = loggerFactory ?? throw new ArgumentNullException(nameof(loggerFactory));
    }

    public IProtocolParser CreateParser(string protocolType)
    {
        return protocolType.ToUpperInvariant() switch
        {
            "ASTM" => new ASTMParser(_loggerFactory.CreateLogger<ASTMParser>()),
            "HL7" => new HL7Parser(_loggerFactory.CreateLogger<HL7Parser>()),
            _ => throw new ArgumentException($"Unsupported protocol type: {protocolType}", nameof(protocolType))
        };
    }

    public IEnumerable<string> GetSupportedProtocols()
    {
        return new[] { "ASTM", "HL7" };
    }
}

/// <summary>
/// Extension methods for dependency injection registration
/// </summary>
public static class ProtocolServiceExtensions
{
    /// <summary>
    /// Register protocol services with dependency injection
    /// </summary>
    /// <param name="services">Service collection</param>
    /// <returns>Service collection for chaining</returns>
    public static IServiceCollection AddProtocolServices(this IServiceCollection services)
    {
        services.AddSingleton<IProtocolParserFactory, ProtocolParserFactory>();
        return services;
    }
}