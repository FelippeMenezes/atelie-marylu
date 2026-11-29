using AtelieMarylu.Infrastructure;
using AtelieMarylu.Infrastructure.Integrations;
using AtelieMarylu.Web.Configuration;
using AtelieMarylu.Web.Extensions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace AtelieMarylu.Tests;

// A Política de Privacidade aponta para "o contato de privacidade acima" (canal do encarregado de dados,
// Resolução CD/ANPD nº 2/2022, art. 11), e esse contato só aparece com o Store:ContactEmail preenchido.
// Fora de Development, sem um e-mail de contato utilizável, a loja não sobe (AML-0048). No servidor, a primeira
// trava é o ${LOJA_EMAIL:?} do docker-compose.prod.yml; esta confere o formato. A regra do formato em si
// fica no ContactEmailAddressTests; aqui, só quando ela é aplicada.
public class ContactEmailValidationTests
{
    [Theory]
    [InlineData("")]
    [InlineData(null)]                                    // "ContactEmail": null: mensagem clara, e não NullReferenceException
    [InlineData("contato@ateliemarylu")]
    [InlineData("Loja <contato@ateliemarylu.com.br>")]
    public void Production_without_a_usable_contact_email_fails_on_startup(string? contactEmail)
    {
        using var services = BuildStore(Environments.Production, contactEmail);

        // É isto que o ValidateOnStart executa quando a aplicação sobe
        var ex = Assert.Throws<OptionsValidationException>(() => services.GetRequiredService<IOptions<ShopOptions>>().Value);
        Assert.Contains("Store:ContactEmail", ex.Message);
    }

    [Fact]
    public void Production_with_a_contact_email_starts()
    {
        using var services = BuildStore(Environments.Production, "contato@ateliemarylu.com.br");

        Assert.Equal("contato@ateliemarylu.com.br", services.GetRequiredService<IOptions<ShopOptions>>().Value.ContactEmail);
    }

    // Mesmo padrão do Resend:From: em desenvolvimento a loja sobe sem, para não travar quem só quer rodar o projeto
    [Theory]
    [InlineData("")]
    [InlineData(null)]
    public void Development_without_contact_email_starts(string? contactEmail)
    {
        using var services = BuildStore(Environments.Development, contactEmail);

        Assert.True(string.IsNullOrEmpty(services.GetRequiredService<IOptions<ShopOptions>>().Value.ContactEmail));
    }

    // Vazio é "ainda não configurei"; preenchido errado é erro de quem configurou e precisa aparecer já na máquina dele.
    // Só espaços conta como preenchido errado: o rodapé e as políticas testam IsNullOrEmpty e mostrariam um mailto: vazio.
    [Theory]
    [InlineData("Loja <contato@ateliemarylu.com.br>")]
    [InlineData("   ")]
    public void Development_with_a_wrong_contact_email_fails_on_startup(string contactEmail)
    {
        using var services = BuildStore(Environments.Development, contactEmail);

        Assert.Throws<OptionsValidationException>(() => services.GetRequiredService<IOptions<ShopOptions>>().Value);
    }

    // O e-mail do Melhor Envio vai no User-Agent de cada cotação: antes só se exigia um "@", e uma quebra de linha
    // na configuração injetaria cabeçalhos HTTP
    [Theory]
    [InlineData("contato@ateliemarylu.com.br\r\nX-Injetado: 1")]
    [InlineData("contato@ateliemarylu")]
    public void Melhor_envio_contact_email_follows_the_same_rule(string contactEmail)
    {
        using var services = BuildMelhorEnvio(contactEmail);

        var ex = Assert.Throws<OptionsValidationException>(() => services.GetRequiredService<IOptions<MelhorEnvioOptions>>().Value);
        Assert.Contains("MelhorEnvio:ContactEmail", ex.Message);
    }

    [Fact]
    public void Melhor_envio_with_a_contact_email_starts()
    {
        using var services = BuildMelhorEnvio("contato@ateliemarylu.com.br");

        Assert.Equal("contato@ateliemarylu.com.br", services.GetRequiredService<IOptions<MelhorEnvioOptions>>().Value.ContactEmail);
    }

    private static ServiceProvider BuildStore(string environment, string? contactEmail)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Store:PublicBaseUrl"] = "https://loja.teste",   // a outra validação do ShopOptions
            ["Store:ContactEmail"] = contactEmail,
        }).Build();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IHostEnvironment>(new TestHostEnvironment(environment));
        services.AddStoreServices(configuration);
        return services.BuildServiceProvider();
    }

    // Development: dispensa o Resend e aceita o sandbox, para isolar a regra do e-mail
    private static ServiceProvider BuildMelhorEnvio(string contactEmail)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:DefaultConnection"] = "Host=localhost;Database=nao-usado",
            ["MelhorEnvio:Token"] = "token-de-teste",
            ["MelhorEnvio:OriginPostalCode"] = "20550-000",
            ["MelhorEnvio:ContactEmail"] = contactEmail,
        }).Build();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddInfrastructure(configuration, new TestHostEnvironment(Environments.Development));
        return services.BuildServiceProvider();
    }
}
