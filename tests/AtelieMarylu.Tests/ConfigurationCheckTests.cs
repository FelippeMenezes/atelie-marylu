using AtelieMarylu.Web.Extensions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace AtelieMarylu.Tests;

// A configuração como fase própria, antes das migrations, e o preflight --check-config do deploy (AML-0048)
public class ConfigurationCheckTests
{
    private static readonly Dictionary<string, string?> ValidProduction = new()
    {
        ["AllowedHosts"] = "ateliemarylu.com.br",
        ["Store:PublicBaseUrl"] = "https://www.ateliemarylu.com.br",
        ["Store:ContactEmail"] = "contato@ateliemarylu.com.br",
    };

    [Fact]
    public void Valid_configuration_passes_with_exit_code_zero()
    {
        using var services = Build(ValidProduction);
        using var output = new StringWriter();

        Assert.Equal(0, services.WriteConfigurationReport(output));
        Assert.Contains("Configuração OK.", output.ToString());
        Assert.True(services.ValidateConfiguration(new RecordingLogger()));
    }

    // Quem corrige o .env precisa ver tudo de uma vez, e não descobrir um erro por deploy
    [Fact]
    public void Lists_every_broken_rule_and_exits_with_code_one()
    {
        using var services = Build(new Dictionary<string, string?>(ValidProduction)
        {
            ["AllowedHosts"] = "*",
            ["Store:ContactEmail"] = "contato@ateliemarylu",
        });
        using var output = new StringWriter();

        Assert.Equal(1, services.WriteConfigurationReport(output));
        Assert.Contains("Store:ContactEmail", output.ToString());
        Assert.Contains("AllowedHosts", output.ToString());
    }

    // Duas opções diferentes inválidas chegam como AggregateException (a documentação do Validate() só cita a
    // OptionsValidationException): sem tratar esse caso, o preflight quebraria em vez de listar os erros
    [Fact]
    public void Failures_in_more_than_one_options_type_are_all_listed()
    {
        using var services = Build(new Dictionary<string, string?>(ValidProduction) { ["Store:ContactEmail"] = "" },
            extra => extra.AddOptions<OtherOptions>().Validate(_ => false, "Outra:Opcao inválida").ValidateOnStart());

        var errors = services.ConfigurationErrors();

        Assert.Contains(errors, e => e.Contains("Store:ContactEmail"));
        Assert.Contains(errors, e => e.Contains("Outra:Opcao"));
    }

    // Na subida, o erro é falha esperada: vai para o log como Critical (o JSON sai com nível "Fatal", que o filtro do
    // deploy procura), com todas as mensagens. Uma exceção não tratada sairia em texto cru, invisível para o filtro
    [Fact]
    public void Startup_logs_every_message_as_critical_and_refuses_to_start()
    {
        using var services = Build(new Dictionary<string, string?>(ValidProduction) { ["AllowedHosts"] = "*", ["Store:ContactEmail"] = "" });
        var logger = new RecordingLogger();

        Assert.False(services.ValidateConfiguration(logger));
        var (level, message) = Assert.Single(logger.Entries);
        Assert.Equal(LogLevel.Critical, level);
        Assert.Contains("Store:ContactEmail", message);
        Assert.Contains("AllowedHosts", message);
    }

    // O comando de deploy da seção 4.3 do manual usa este nome: mudar aqui exige mudar lá
    [Fact]
    public void Flag_is_the_one_the_deploy_manual_uses() =>
        Assert.Equal("--check-config", ConfigurationCheckExtensions.Flag);

    private sealed class RecordingLogger : ILogger
    {
        public List<(LogLevel Level, string Message)> Entries { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Entries.Add((logLevel, formatter(state, exception)));
    }

    private static ServiceProvider Build(Dictionary<string, string?> settings, Action<IServiceCollection>? extra = null)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IConfiguration>(configuration);
        services.AddSingleton<IHostEnvironment>(new TestHostEnvironment(Environments.Production));
        services.AddStoreServices(configuration);
        extra?.Invoke(services);
        return services.BuildServiceProvider();
    }

    private sealed class OtherOptions;
}
