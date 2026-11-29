using AtelieMarylu.Domain.Payments;
using AtelieMarylu.Infrastructure;
using AtelieMarylu.Infrastructure.Integrations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace AtelieMarylu.Tests;

// Fora de Development, a loja só sobe com o PagBank configurado (AML-0050). Com o simulado em produção, a cliente
// fechava o pedido, ninguém conseguia pagar e o pedido expirava, sem nenhum erro no log.
public class PagBankRegistrationTests
{
    [Fact]
    public void Production_without_pagbank_fails_on_startup()
    {
        using var services = Build(Environments.Production, withToken: false);

        // É isto que o ValidateOnStart executa quando a aplicação sobe (e o --check-config do deploy)
        var ex = Assert.Throws<OptionsValidationException>(() => services.GetRequiredService<IOptions<PagBankOptions>>().Value);
        Assert.Contains("PagBank:Token", ex.Message);
    }

    [Fact]
    public void Production_with_pagbank_charges_for_real()
    {
        using var services = Build(Environments.Production, withToken: true);

        Assert.True(services.GetRequiredService<IOptions<PagBankOptions>>().Value.IsActive);
        Assert.IsType<PagBankPaymentGateway>(services.GetRequiredService<IPaymentGateway>());
    }

    // Em desenvolvimento, o simulado continua valendo: é ele que deixa testar a loja sem conta no PagBank
    [Fact]
    public void Development_without_pagbank_uses_the_simulated_gateway()
    {
        using var services = Build(Environments.Development, withToken: false);

        Assert.False(services.GetRequiredService<IOptions<PagBankOptions>>().Value.IsActive);
        Assert.IsNotType<PagBankPaymentGateway>(services.GetRequiredService<IPaymentGateway>());
    }

    // O espelho da trava de produção: com o token de produção na máquina e Sandbox=false, a loja local cobraria
    // dinheiro de verdade. Só passa com o sandbox
    [Fact]
    public void Development_refuses_to_charge_for_real()
    {
        using var services = Build(Environments.Development, withToken: true, sandbox: false);

        var ex = Assert.Throws<OptionsValidationException>(() => services.GetRequiredService<IOptions<PagBankOptions>>().Value);
        Assert.Contains("PagBank:Sandbox precisa ser true", ex.Message);
    }

    [Fact]
    public void Development_with_the_sandbox_token_uses_pagbank()
    {
        using var services = Build(Environments.Development, withToken: true, sandbox: true);

        Assert.True(services.GetRequiredService<IOptions<PagBankOptions>>().Value.Sandbox);
        Assert.IsType<PagBankPaymentGateway>(services.GetRequiredService<IPaymentGateway>());
    }

    // E a regra de sempre: o sandbox não move dinheiro, então em produção marcaria um pedido real como pago
    [Fact]
    public void Production_refuses_the_sandbox()
    {
        using var services = Build(Environments.Production, withToken: true, sandbox: true);

        var ex = Assert.Throws<OptionsValidationException>(() => services.GetRequiredService<IOptions<PagBankOptions>>().Value);
        Assert.Contains("PagBank:Sandbox precisa ser false", ex.Message);
    }

    private static ServiceProvider Build(string environment, bool withToken, bool sandbox = false)
    {
        var settings = new Dictionary<string, string?>
        {
            // Só para o registro do DbContext; nenhum teste aqui conecta no banco
            ["ConnectionStrings:DefaultConnection"] = "Host=localhost;Database=nao-usado",
            ["PagBank:Sandbox"] = sandbox ? "true" : "false",
            ["PagBank:PublicBaseUrl"] = "https://www.ateliemarylu.com.br",
        };
        if (withToken)
            settings["PagBank:Token"] = "token-de-teste";

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(TimeProvider.System);
        services.AddSingleton<IHostEnvironment>(new TestHostEnvironment(environment));
        services.AddInfrastructure(new ConfigurationBuilder().AddInMemoryCollection(settings).Build(), new TestHostEnvironment(environment));
        return services.BuildServiceProvider();
    }
}
