using AtelieMarylu.Infrastructure;
using AtelieMarylu.Infrastructure.Data;
using AtelieMarylu.Web.Extensions;

// Ponto de partida da aplicação. Os detalhes de cada assunto ficam na pasta Extensions.
var builder = WebApplication.CreateBuilder(args);

builder.AddStructuredLogging();

builder.Services
    .AddInfrastructure(builder.Configuration, builder.Environment)
    .AddWebInterface()
    .AddStoreAuthentication(builder.Configuration)
    .AddStoreAuthorization()
    .AddStoreRateLimiting()
    .AddReverseProxySupport(builder.Configuration)
    .AddStoreServices(builder.Configuration);

var app = builder.Build();

// Preflight do deploy (seção 4.3 do manual): só confere a configuração e sai, sem banco nem porta
if (args.Contains(ConfigurationCheckExtensions.Flag))
    return app.RunConfigurationCheck();

// A configuração é conferida antes das migrations: com um valor errado, a loja para aqui, sem mexer no banco
if (!await app.EnsureValidConfigurationAsync())
    return 1;

await DatabaseSeeder.RunAsync(app.Services, app.Environment.IsDevelopment());

app.UseStorePipeline();
app.MapStoreEndpoints();

app.Run();
return 0;
