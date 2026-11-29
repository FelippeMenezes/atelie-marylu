using System.Text.RegularExpressions;

namespace AtelieMarylu.Tests;

// O deploy/Caddyfile não passa pelo build: apagar uma linha do filtro não quebra nada, mas volta a gravar o token
// do "esqueci minha senha" nos logs e deixa a Política de Privacidade falsa ("sem os parâmetros do endereço",
// "6 meses"). Estes testes amarram o Caddyfile ao que a política promete (AML-0047).
public partial class AccessLogTests
{
    private static readonly string Root = FindRoot();
    private static readonly string Caddyfile = File.ReadAllText(Path.Join(Root, "deploy", "Caddyfile"));

    // Os mesmos filtros precisam estar no log padrão (erros, ex.: 502 durante o deploy) e no de acesso
    private const string StripQueryString = "request>uri regexp [?#].*$ \"\"";
    private const string DeleteHeaders = "request>headers delete";

    [GeneratedRegex(@"roll_keep_for\s+(\d+)h")]
    private static partial Regex KeepFor();

    [GeneratedRegex(@"roll_keep\s+(\d+)\s")]
    private static partial Regex KeepCount();

    private static string FindRoot()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder is not null && !File.Exists(Path.Join(folder.FullName, "AtelieMarylu.slnx")))
            folder = folder.Parent;
        return folder!.FullName;
    }

    private static int Count(string text, string value) => text.Split(value).Length - 1;

    [Fact]
    public void Both_logs_drop_the_query_string_and_the_headers()
    {
        Assert.Contains("log default", Caddyfile);
        Assert.Equal(2, Count(Caddyfile, StripQueryString));
        Assert.Equal(2, Count(Caddyfile, DeleteHeaders));
    }

    [Fact]
    public void Access_records_rotate_daily_and_are_kept_for_six_months()
    {
        // Giro diário: sem ele, um arquivo que leva meses para encher guardaria acessos além dos 6 meses
        Assert.Contains("roll_interval 24h", Caddyfile);

        var days = int.Parse(KeepFor().Match(Caddyfile).Groups[1].Value) / 24.0;
        Assert.InRange(days, 183, 190);

        // Pelo menos uma parte por dia: senão o apagamento por quantidade venceria o por idade
        var parts = int.Parse(KeepCount().Match(Caddyfile).Groups[1].Value);
        Assert.True(parts >= 184, $"roll_keep {parts} guarda menos de 6 meses de arquivos diários");
    }

    [Fact]
    public void Privacy_policy_promises_what_the_caddyfile_does()
    {
        var policy = File.ReadAllText(Path.Join(Root, "src", "AtelieMarylu.Web", "Components", "Pages", "Legal", "PrivacyPolicy.razor"));

        Assert.Contains("sem os parâmetros do endereço", policy);
        Assert.Contains("guardados por 6 meses", policy);
        Assert.Contains("sin los parámetros de la dirección", policy);
        Assert.Contains("no URL parameters", policy);
    }
}
