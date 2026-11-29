using Microsoft.Extensions.Options;

namespace AtelieMarylu.Web.Extensions;

// A configuração é conferida como uma fase própria, ANTES de qualquer efeito colateral (AML-0048).
//
// O problema: o ValidateOnStart só roda no app.Run(), e antes dele o Program.cs aplica as migrations no banco
// (DatabaseSeeder). Com um valor errado no .env, o container novo migrava o banco de produção e só depois caía,
// reiniciando sem parar; e, com migration no meio, voltar o código não basta (seção 4.4 do manual).
//
// Duas formas de uso no Program.cs, com a mesma regra:
// - EnsureValidConfigurationAsync: logo depois do builder.Build(), antes das migrations. Erro de configuração é
//   falha ESPERADA: vai para o log como Critical (JSON com nível "Fatal", que o filtro do deploy procura) e a loja
//   sai com código 1. Uma exceção não tratada sairia em texto cru, fora do JSON, e o filtro diria que está tudo bem;
// - RunConfigurationCheck (com --check-config): só confere e sai (0 = ok, 1 = erro), sem migrations, workers nem
//   porta aberta. É o preflight do deploy (seção 4.3): roda num container avulso com a imagem nova, enquanto a loja
//   antiga continua no ar.
// As extensões de WebApplication só ligam o Program.cs ao miolo em IServiceProvider, que é o que os testes usam.
//
// Limite: confere o FORMATO da configuração, e não se ela funciona (conexão com o banco, migrations, chaves do
// Resend, do PagBank e do Melhor Envio válidas). Isso só aparece quando a loja sobe de verdade.
public static class ConfigurationCheckExtensions
{
    // O manual (seção 4.3) usa este nome no comando de deploy
    public const string Flag = "--check-config";

    // Falso = a loja não pode subir: os erros já estão no log, e a aplicação foi descartada para o log sair inteiro
    public static async Task<bool> EnsureValidConfigurationAsync(this WebApplication app)
    {
        if (app.Services.ValidateConfiguration(app.Logger))
            return true;

        await app.DisposeAsync();
        return false;
    }

    public static int RunConfigurationCheck(this WebApplication app) => app.Services.WriteConfigurationReport(Console.Out);

    // Todas as regras quebradas de uma vez (e não só a primeira): quem corrige o .env vê a lista inteira.
    // Um validador que lança outra exceção (um bug, e não um valor errado) escapa daqui de propósito: o preflight
    // quebra com código diferente de zero, e o deploy continua bloqueado.
    public static IReadOnlyList<string> ConfigurationErrors(this IServiceProvider services)
    {
        var errors = new List<string>();
        try
        {
            // Roda os validadores registrados com ValidateOnStart (ShopOptions, ResendOptions, MelhorEnvioOptions...)
            services.GetRequiredService<IStartupValidator>().Validate();
        }
        catch (OptionsValidationException ex)
        {
            errors.AddRange(ex.Failures);
        }
        catch (AggregateException ex) when (ex.InnerExceptions.All(inner => inner is OptionsValidationException))
        {
            // Mais de uma opção inválida chega assim, embora a documentação do Validate() cite só a OptionsValidationException
            errors.AddRange(ex.InnerExceptions.Cast<OptionsValidationException>().SelectMany(inner => inner.Failures));
        }

        if (AllowedHostsError(services.GetRequiredService<IConfiguration>(), services.GetRequiredService<IHostEnvironment>()) is { } hostsError)
            errors.Add(hostsError);
        return errors;
    }

    // Verdadeiro = configuração válida. Falso = os erros foram para o log como Critical
    public static bool ValidateConfiguration(this IServiceProvider services, ILogger logger)
    {
        var errors = services.ConfigurationErrors();
        if (errors.Count == 0)
            return true;

        logger.LogCritical("Configuração inválida: a loja não sobe e o banco não foi mexido. Corrija o .env.producao:{Erros:l}",
            string.Concat(errors.Select(e => Environment.NewLine + "- " + e)));
        return false;
    }

    // O relatório do --check-config. Devolve o código de saída: 0 = ok, 1 = erro
    public static int WriteConfigurationReport(this IServiceProvider services, TextWriter output)
    {
        var errors = services.ConfigurationErrors();
        if (errors.Count == 0)
        {
            output.WriteLine("Configuração OK.");
            return 0;
        }

        output.WriteLine("Configuração inválida. Corrija o .env.producao antes de publicar:");
        foreach (var error in errors)
            output.WriteLine("- " + error);
        return 1;
    }

    // Em produção, AllowedHosts=* aceitaria qualquer cabeçalho Host (ex.: links de "esqueci minha senha" com outro domínio)
    private static string? AllowedHostsError(IConfiguration configuration, IHostEnvironment environment) =>
        !environment.IsDevelopment() && configuration["AllowedHosts"] is null or "*"
            ? "Defina AllowedHosts com o domínio da loja (ex.: ateliemarylu.com.br) antes de rodar em produção."
            : null;
}
