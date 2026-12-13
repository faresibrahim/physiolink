using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using PhysioLink.API.BackgroundServices;
using PhysioLink.API.Support;

namespace PhysioLink.Tests;

// The whole API in memory (routing, authentication, rate limiting), on the TestDb
// database. Environment "Testing": no seeding and no push notifications, and the
// reminder timer is removed so it can't touch other tests' patients. Starting it
// applies pending migrations, as starting the API does.
internal sealed class ApiFactory : WebApplicationFactory<Program>
{
    private readonly string? _supportKey;

    // Everything the API logged, with the exception text.
    public LogCapture Logs { get; } = new();

    static ApiFactory()
    {
        // Program.cs reads these before any test hook runs. The same for every test.
        Environment.SetEnvironmentVariable("CONNECTION_STRING", TestDb.ConnectionString);
        Environment.SetEnvironmentVariable("JWT_SECRET", "test-only-signing-key-not-used-anywhere-else");
        Environment.SetEnvironmentVariable("INTERNAL_API_KEY", InternalApiKey);
    }

    public const string InternalApiKey = "test-internal-key";

    public ApiFactory(string? supportKey = null)
    {
        _supportKey = supportKey;
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.ConfigureLogging(logging => logging.AddProvider(Logs));
        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<SupportKey>();
            services.AddSingleton(new SupportKey(_supportKey));
            services.Remove(services.Single(s =>
                s.ServiceType == typeof(IHostedService) && s.ImplementationType == typeof(ExerciseReminderBackgroundService)));
        });
    }

    internal sealed class LogCapture : ILoggerProvider, ILogger
    {
        private readonly List<string> _lines = [];

        public string Text
        {
            get { lock (_lines) return string.Join('\n', _lines); }
        }

        public ILogger CreateLogger(string categoryName) => this;
        public bool IsEnabled(LogLevel logLevel) => true;
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public void Dispose() { }

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            lock (_lines) _lines.Add($"{logLevel}: {formatter(state, exception)} {exception}");
        }
    }
}
