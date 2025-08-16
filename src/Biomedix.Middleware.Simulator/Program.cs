using System.CommandLine;
using System.CommandLine.Binding;
using System.CommandLine.Builder;
using System.CommandLine.Parsing;
using Biomedix.Middleware.Simulator.Commands;
using Biomedix.Middleware.Simulator.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Serilog;

namespace Biomedix.Middleware.Simulator;

class Program
{
    static async Task<int> Main(string[] args)
    {
        // Configure early logging
        Log.Logger = new LoggerConfiguration()
            .MinimumLevel.Debug()
            .Enrich.FromLogContext()
            .WriteTo.Console()
            .CreateLogger();

        try
        {
            Log.Information("Starting Biomedix Device Simulator");

            var parser = CreateCommandLineParser();
            return await parser.InvokeAsync(args);
        }
        catch (Exception ex)
        {
            Log.Fatal(ex, "Device Simulator terminated unexpectedly");
            return 1;
        }
        finally
        {
            await Log.CloseAndFlushAsync();
        }
    }

    static Parser CreateCommandLineParser()
    {
        var rootCommand = new RootCommand("Biomedix Device Simulator - Simulates laboratory analyzer devices for testing")
        {
            Name = "biomedix-simulator"
        };

        // Global options
        var verboseOption = new Option<bool>(
            aliases: new[] { "--verbose", "-v" },
            description: "Enable verbose logging");

        var delayOption = new Option<int>(
            aliases: new[] { "--delay", "-d" },
            description: "Delay between messages in milliseconds",
            getDefaultValue: () => 2000);

        var loopOption = new Option<bool>(
            aliases: new[] { "--loop", "-l" },
            description: "Loop the simulation continuously");

        rootCommand.AddGlobalOption(verboseOption);
        rootCommand.AddGlobalOption(delayOption);
        rootCommand.AddGlobalOption(loopOption);

        // ASTM simulation command
        var astmCommand = new Command("astm", "Simulate ASTM device (Maglumi 600 or Biossays 240 Plus)")
        {
            CreatePortOption(),
            CreateFileOption("ASTM"),
            CreateDeviceOption("ASTM"),
            CreateSampleCountOption(),
            CreateRandomizeOption()
        };

        astmCommand.SetHandler(async (context) =>
        {
            var options = new SimulationOptions
            {
                Protocol = "ASTM",
                Port = context.ParseResult.GetValueForOption<string>("--port")!,
                SampleFile = context.ParseResult.GetValueForOption<string>("--file"),
                DeviceModel = context.ParseResult.GetValueForOption<string>("--device") ?? "Maglumi600",
                SampleCount = context.ParseResult.GetValueForOption<int>("--samples"),
                DelayMs = context.ParseResult.GetValueForOption<int>("--delay"),
                Loop = context.ParseResult.GetValueForOption<bool>("--loop"),
                Randomize = context.ParseResult.GetValueForOption<bool>("--randomize"),
                Verbose = context.ParseResult.GetValueForOption<bool>("--verbose")
            };

            using var host = CreateHost(options);
            var simulator = host.Services.GetRequiredService<IDeviceSimulator>();
            await simulator.RunAsync(options, context.GetCancellationToken());
        });

        // HL7 simulation command
        var hl7Command = new Command("hl7", "Simulate HL7 device (Genrui KT 6600)")
        {
            CreatePortOption(),
            CreateFileOption("HL7"),
            CreateSampleCountOption(),
            CreateRandomizeOption()
        };

        hl7Command.SetHandler(async (context) =>
        {
            var options = new SimulationOptions
            {
                Protocol = "HL7",
                Port = context.ParseResult.GetValueForOption<string>("--port")!,
                SampleFile = context.ParseResult.GetValueForOption<string>("--file"),
                DeviceModel = "GenruiKT6600",
                SampleCount = context.ParseResult.GetValueForOption<int>("--samples"),
                DelayMs = context.ParseResult.GetValueForOption<int>("--delay"),
                Loop = context.ParseResult.GetValueForOption<bool>("--loop"),
                Randomize = context.ParseResult.GetValueForOption<bool>("--randomize"),
                Verbose = context.ParseResult.GetValueForOption<bool>("--verbose")
            };

            using var host = CreateHost(options);
            var simulator = host.Services.GetRequiredService<IDeviceSimulator>();
            await simulator.RunAsync(options, context.GetCancellationToken());
        });

        // List available samples command
        var listCommand = new Command("list", "List available sample files");
        listCommand.SetHandler(async (context) =>
        {
            using var host = CreateHost(new SimulationOptions { Protocol = "ASTM", Port = "COM1" });
            var simulator = host.Services.GetRequiredService<IDeviceSimulator>();
            await simulator.ListSamplesAsync();
        });

        // Validate sample file command
        var validateCommand = new Command("validate", "Validate sample file format")
        {
            new Argument<string>("file", "Path to sample file to validate")
        };

        validateCommand.SetHandler(async (context) =>
        {
            var file = context.ParseResult.GetValueForArgument<string>("file");
            using var host = CreateHost(new SimulationOptions { Protocol = "ASTM", Port = "COM1" });
            var simulator = host.Services.GetRequiredService<IDeviceSimulator>();
            await simulator.ValidateSampleFileAsync(file);
        });

        rootCommand.Add(astmCommand);
        rootCommand.Add(hl7Command);
        rootCommand.Add(listCommand);
        rootCommand.Add(validateCommand);

        return new CommandLineBuilder(rootCommand)
            .UseDefaults()
            .Build();
    }

    static Option CreatePortOption()
    {
        return new Option<string>(
            aliases: new[] { "--port", "-p" },
            description: "COM port (e.g., COM3) or TCP port (e.g., 5001)")
        {
            IsRequired = true
        };
    }

    static Option CreateFileOption(string protocol)
    {
        return new Option<string>(
            aliases: new[] { "--file", "-f" },
            description: $"Path to {protocol} sample file");
    }

    static Option CreateDeviceOption(string protocol)
    {
        var devices = protocol == "ASTM" 
            ? new[] { "Maglumi600", "Biossays240Plus" }
            : new[] { "GenruiKT6600" };

        return new Option<string>(
            aliases: new[] { "--device" },
            description: $"Device model to simulate ({string.Join(", ", devices)})");
    }

    static Option CreateSampleCountOption()
    {
        return new Option<int>(
            aliases: new[] { "--samples", "-n" },
            description: "Number of samples to generate (if no file specified)",
            getDefaultValue: () => 5);
    }

    static Option CreateRandomizeOption()
    {
        return new Option<bool>(
            aliases: new[] { "--randomize", "-r" },
            description: "Randomize sample values and timing");
    }

    static IHost CreateHost(SimulationOptions options)
    {
        var builder = Host.CreateDefaultBuilder()
            .ConfigureServices((context, services) =>
            {
                services.AddLogging(builder =>
                {
                    builder.ClearProviders();
                    builder.AddSerilog(Log.Logger);
                    if (options.Verbose)
                    {
                        builder.SetMinimumLevel(LogLevel.Debug);
                    }
                });

                services.AddSingleton<IDeviceSimulator, DeviceSimulator>();
                services.AddSingleton<IAstmMessageGenerator, AstmMessageGenerator>();
                services.AddSingleton<IHl7MessageGenerator, Hl7MessageGenerator>();
                services.AddSingleton<INetworkService, NetworkService>();
            })
            .UseSerilog();

        return builder.Build();
    }
}

public class SimulationOptions
{
    public required string Protocol { get; set; }
    public required string Port { get; set; }
    public string? SampleFile { get; set; }
    public string DeviceModel { get; set; } = "Unknown";
    public int SampleCount { get; set; } = 5;
    public int DelayMs { get; set; } = 2000;
    public bool Loop { get; set; }
    public bool Randomize { get; set; }
    public bool Verbose { get; set; }
}